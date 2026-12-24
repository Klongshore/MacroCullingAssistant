using System.Text.Json;
using MacroCull.Core.Decisions;
using MacroCull.Core.Library;

namespace MacroCull.Core.FileOps;

/// <summary>
/// Moves rejected shots (RAW, JPEG and sidecars together) into a "_rejects" folder beside them.
/// Nothing is deleted. Every run writes a journal so it can be moved back.
/// </summary>
public sealed class RejectMover
{
    private readonly string _journalFolder;

    public RejectMover(string journalFolder)
    {
        _journalFolder = journalFolder;
    }

    /// <summary>Lists the moves for the given shots without touching anything.</summary>
    public static List<FileMove> Plan(IEnumerable<Shot> shots)
    {
        var moves = new List<FileMove>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var shot in shots)
        {
            var target = Path.Combine(shot.Folder, FolderScanner.RejectsFolderName);
            var files = shot.Files.ToList();
            foreach (var photo in shot.Files)
            {
                files.AddRange(XmpSidecar.ExistingSidecars(photo));
            }

            foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var to = FreeName.For(Path.Combine(target, Path.GetFileName(file)), reserved);
                reserved.Add(to);
                moves.Add(new FileMove(file, to));
            }
        }

        return moves;
    }

    /// <summary>Carries out the moves and saves a journal for <see cref="Undo"/>.</summary>
    public FileOpResult Execute(IReadOnlyList<FileMove> moves)
    {
        var done = new List<FileMove>();
        var failed = new List<(FileMove, string)>();
        foreach (var move in moves)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
                if (File.Exists(move.To))
                {
                    throw new IOException("A file with that name is already there.");
                }

                File.Move(move.From, move.To);
                done.Add(move);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add((move, ex.Message));
            }
        }

        if (done.Count > 0)
        {
            Directory.CreateDirectory(_journalFolder);
            var journal = Path.Combine(_journalFolder, $"moved-{DateTime.Now:yyyy-MM-dd_HHmmss_fff}.json");
            File.WriteAllText(journal, JsonSerializer.Serialize(done));
        }

        return new FileOpResult(done, failed);
    }

    /// <summary>The journal of the most recent move that has not been undone, if any.</summary>
    public string? LatestJournal() =>
        Directory.Exists(_journalFolder)
            ? Directory.GetFiles(_journalFolder, "moved-*.json").OrderDescending(StringComparer.Ordinal).FirstOrDefault()
            : null;

    /// <summary>Moves files back to where they were. Files whose old place is taken stay where they are.</summary>
    public FileOpResult Undo(string journalPath)
    {
        var moves = JsonSerializer.Deserialize<List<FileMove>>(File.ReadAllText(journalPath)) ?? [];
        var done = new List<FileMove>();
        var failed = new List<(FileMove, string)>();
        foreach (var move in moves)
        {
            var back = new FileMove(move.To, move.From);
            try
            {
                if (!File.Exists(back.From))
                {
                    throw new FileNotFoundException("The file is no longer in the rejects folder.");
                }

                if (File.Exists(back.To))
                {
                    throw new IOException("A file with that name is already back in its old place.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(back.To)!);
                File.Move(back.From, back.To);
                done.Add(back);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add((back, ex.Message));
            }
        }

        if (failed.Count == 0)
        {
            File.Move(journalPath, journalPath + ".undone");
            foreach (var dir in moves.Select(m => Path.GetDirectoryName(m.To)!).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir);
                }
            }
        }

        return new FileOpResult(done, failed);
    }
}
