using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MacroCull.Core.Analysis;
using MacroCull.Core.Library;

namespace MacroCull.Core.Session;

/// <summary>Remembers analysis results per folder so reopening a card or folder is quick.</summary>
public interface IAnalysisCache
{
    bool TryGet(Shot shot, out ShotAnalysis analysis, out byte[]? thumbnail);

    void Put(Shot shot, ShotAnalysis analysis, byte[] thumbnail);

    void Save();
}

/// <summary>JSON file per folder plus a thumbnail file per shot, under the app's data folder.</summary>
public sealed class AnalysisCache : IAnalysisCache
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = false };

    private readonly string _folder;
    private readonly string _indexPath;
    private readonly Dictionary<string, Entry> _entries;
    private readonly Lock _lock = new();
    private bool _dirty;

    public AnalysisCache(string cacheRoot, string photoFolder)
    {
        var key = Hash(Path.GetFullPath(photoFolder).ToLowerInvariant());
        _folder = Path.Combine(cacheRoot, key);
        _indexPath = Path.Combine(_folder, "analysis.json");
        _entries = Load(_indexPath);
    }

    public bool TryGet(Shot shot, out ShotAnalysis analysis, out byte[]? thumbnail)
    {
        analysis = null!;
        thumbnail = null;
        Entry? entry;
        lock (_lock)
        {
            _entries.TryGetValue(Key(shot), out entry);
        }

        if (entry is null || entry.Stamp != Stamp(shot) || entry.Analysis.Version != ShotAnalysis.CurrentVersion)
        {
            return false;
        }

        analysis = entry.Analysis;
        var thumbPath = ThumbPath(shot);
        thumbnail = File.Exists(thumbPath) ? File.ReadAllBytes(thumbPath) : null;
        return true;
    }

    public void Put(Shot shot, ShotAnalysis analysis, byte[] thumbnail)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(ThumbPath(shot), thumbnail);
        lock (_lock)
        {
            _entries[Key(shot)] = new Entry(Stamp(shot), analysis);
            _dirty = true;
        }
    }

    public void Save()
    {
        string json;
        lock (_lock)
        {
            if (!_dirty)
            {
                return;
            }

            json = JsonSerializer.Serialize(_entries, Json);
            _dirty = false;
        }

        Directory.CreateDirectory(_folder);
        var temp = _indexPath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, _indexPath, overwrite: true);
    }

    private static Dictionary<string, Entry> Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path), Json) ?? [];
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            // A damaged cache only costs a re-analysis.
        }

        return [];
    }

    private string ThumbPath(Shot shot) => Path.Combine(_folder, Hash(Key(shot)) + ".jpg");

    private static string Key(Shot shot) => Path.GetFullPath(shot.PrimaryPath).ToLowerInvariant();

    private static string Stamp(Shot shot)
    {
        var parts = shot.Files.Select(f =>
        {
            var info = new FileInfo(f);
            return info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "missing";
        });
        return string.Join('|', parts);
    }

    private static string Hash(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    public sealed record Entry(string Stamp, ShotAnalysis Analysis);
}

/// <summary>A cache that remembers nothing.</summary>
public sealed class NoCache : IAnalysisCache
{
    public bool TryGet(Shot shot, out ShotAnalysis analysis, out byte[]? thumbnail)
    {
        analysis = null!;
        thumbnail = null;
        return false;
    }

    public void Put(Shot shot, ShotAnalysis analysis, byte[] thumbnail)
    {
    }

    public void Save()
    {
    }
}
