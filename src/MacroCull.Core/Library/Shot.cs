using MacroCull.Core.Analysis;
using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;
using MacroCull.Core.Metadata;

namespace MacroCull.Core.Library;

/// <summary>One photo as taken: a CR3, a JPEG, or both with the same name in the same folder.</summary>
public sealed class Shot
{
    public Shot(string folder, string baseName)
    {
        Folder = folder;
        BaseName = baseName;
    }

    /// <summary>Full path of the containing folder.</summary>
    public string Folder { get; }

    /// <summary>File name without extension, e.g. IMG_1234.</summary>
    public string BaseName { get; }

    public string? RawPath { get; set; }

    public string? JpegPath { get; set; }

    /// <summary>The file people think of as "the photo": the raw when there is one.</summary>
    public string PrimaryPath => RawPath ?? JpegPath ?? Path.Combine(Folder, BaseName);

    public string Id => PrimaryPath;

    public string DisplayName => Path.GetFileName(PrimaryPath) + (RawPath is not null && JpegPath is not null ? " + JPG" : string.Empty);

    public IEnumerable<string> Files
    {
        get
        {
            if (RawPath is not null)
            {
                yield return RawPath;
            }

            if (JpegPath is not null)
            {
                yield return JpegPath;
            }
        }
    }

    public PhotoMetadata Metadata { get; set; } = PhotoMetadata.Empty;

    /// <summary>Capture time from Exif, or the file's last-write time when Exif has none.</summary>
    public DateTime SortTime { get; set; }

    /// <summary>Number in the file name (1234 for IMG_1234), used to order shots taken in the same instant.</summary>
    public int FileNumber
    {
        get
        {
            var digits = new string(BaseName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            return int.TryParse(digits, out var n) ? n : 0;
        }
    }

    public ShotAnalysis? Analysis { get; set; }

    /// <summary>Why the photo could not be analysed, if it could not.</summary>
    public string? AnalysisError { get; set; }

    public Suggestion Suggestion { get; set; } = Suggestion.None;

    public Decision Decision { get; set; } = Decision.None;

    /// <summary>Small JPEG for lists, filled by the analysis.</summary>
    public byte[]? Thumbnail { get; set; }

    public override string ToString() => DisplayName;
}
