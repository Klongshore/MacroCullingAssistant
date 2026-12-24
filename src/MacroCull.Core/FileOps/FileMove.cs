namespace MacroCull.Core.FileOps;

/// <summary>One file move or copy, from and to full paths.</summary>
public sealed record FileMove(string From, string To);

/// <summary>What happened when moves or copies were carried out.</summary>
public sealed record FileOpResult(IReadOnlyList<FileMove> Done, IReadOnlyList<(FileMove Move, string Error)> Failed, int Skipped = 0);

/// <summary>Picks a free file name by adding " (2)", " (3)" and so on.</summary>
internal static class FreeName
{
    public static string For(string path, ISet<string>? reserved = null)
    {
        bool Taken(string p) => File.Exists(p) || Directory.Exists(p) || (reserved?.Contains(p) ?? false);
        if (!Taken(path))
        {
            return path;
        }

        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!Taken(candidate))
            {
                return candidate;
            }
        }
    }
}
