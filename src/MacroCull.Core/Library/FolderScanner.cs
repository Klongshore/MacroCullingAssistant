namespace MacroCull.Core.Library;

/// <summary>Finds photos in a folder (and optionally its subfolders) and pairs RAW+JPEG files.</summary>
public static class FolderScanner
{
    public const string RejectsFolderName = "_rejects";

    private static readonly string[] RawExtensions = [".cr3"];
    private static readonly string[] JpegExtensions = [".jpg", ".jpeg"];

    public static bool IsSupported(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return RawExtensions.Contains(ext) || JpegExtensions.Contains(ext);
    }

    public static List<Shot> Scan(string root, bool includeSubfolders, CancellationToken cancellationToken = default)
    {
        var shots = new List<Shot>();
        foreach (var folder in Folders(root, includeSubfolders))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var byName = new Dictionary<string, Shot>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("._", StringComparison.Ordinal))
                {
                    // macOS resource-fork leftovers on memory cards.
                    continue;
                }

                var ext = Path.GetExtension(file).ToLowerInvariant();
                var isRaw = RawExtensions.Contains(ext);
                var isJpeg = JpegExtensions.Contains(ext);
                if (!isRaw && !isJpeg)
                {
                    continue;
                }

                var baseName = Path.GetFileNameWithoutExtension(file);
                if (!byName.TryGetValue(baseName, out var shot))
                {
                    shot = new Shot(folder, baseName);
                    byName[baseName] = shot;
                    shots.Add(shot);
                }

                if (isRaw)
                {
                    shot.RawPath ??= file;
                }
                else
                {
                    shot.JpegPath ??= file;
                }
            }
        }

        return shots;
    }

    private static IEnumerable<string> Folders(string root, bool recursive)
    {
        yield return root;
        if (!recursive)
        {
            yield break;
        }

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            string[] children;
            try
            {
                children = Directory.GetDirectories(current);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var child in children.OrderDescending(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(child);
                if (name.Equals(RejectsFolderName, StringComparison.OrdinalIgnoreCase) || name.StartsWith('.') ||
                    name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                pending.Push(child);
            }

            if (current != root)
            {
                yield return current;
            }
        }
    }
}
