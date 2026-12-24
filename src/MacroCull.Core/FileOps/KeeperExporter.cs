using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;
using MacroCull.Core.Library;

namespace MacroCull.Core.FileOps;

public sealed record ExportOptions
{
    public bool IncludeRaw { get; init; } = true;

    public bool IncludeJpeg { get; init; } = true;

    public bool IncludeSidecars { get; init; } = true;

    /// <summary>Put each focus stack in its own subfolder, ready for stacking software.</summary>
    public bool StackSubfolders { get; init; } = true;
}

/// <summary>Copies kept shots to another folder. Originals stay where they are; nothing is overwritten.</summary>
public static class KeeperExporter
{
    public static List<FileMove> Plan(IEnumerable<ShotGroup> groups, string destination, ExportOptions options)
    {
        var copies = new List<FileMove>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var kept = group.Shots.Where(s => s.Decision.Pick == Pick.Keep).ToList();
            if (kept.Count == 0)
            {
                continue;
            }

            var folder = group.Kind == GroupKind.FocusStack && options.StackSubfolders
                ? Path.Combine(destination, $"Stack {group.StartTime:yyyy-MM-dd HHmmss}")
                : destination;

            foreach (var shot in kept)
            {
                var files = new List<string>();
                if (options.IncludeRaw && shot.RawPath is not null)
                {
                    files.Add(shot.RawPath);
                }

                if (options.IncludeJpeg && shot.JpegPath is not null)
                {
                    files.Add(shot.JpegPath);
                }

                if (options.IncludeSidecars)
                {
                    foreach (var photo in shot.Files)
                    {
                        files.AddRange(XmpSidecar.ExistingSidecars(photo));
                    }
                }

                foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var target = Path.Combine(folder, Path.GetFileName(file));
                    if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(file).Length)
                    {
                        // Already copied by an earlier export.
                        continue;
                    }

                    target = FreeName.For(target, reserved);
                    reserved.Add(target);
                    copies.Add(new FileMove(file, target));
                }
            }
        }

        return copies;
    }

    public static FileOpResult Execute(IReadOnlyList<FileMove> copies, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var done = new List<FileMove>();
        var failed = new List<(FileMove, string)>();
        for (var i = 0; i < copies.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var copy = copies[i];
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copy.To)!);
                File.Copy(copy.From, copy.To, overwrite: false);
                File.SetLastWriteTime(copy.To, File.GetLastWriteTime(copy.From));
                done.Add(copy);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add((copy, ex.Message));
            }

            progress?.Report(i + 1);
        }

        return new FileOpResult(done, failed);
    }
}
