using MacroCull.Core.Analysis;
using MacroCull.Core.Imaging;
using MacroCull.Core.Metadata;
using SkiaSharp;

namespace MacroCull.Core.Library;

/// <summary>Reads what the app needs from a shot's files. Never writes to them.</summary>
public interface IPhotoReader
{
    PhotoMetadata ReadMetadata(Shot shot);

    /// <summary>The largest JPEG available for the shot: the CR3's full-size preview, or the JPEG file.</summary>
    byte[]? ReadFullJpeg(Shot shot);

    /// <summary>Measures the photo and returns its analysis and a small thumbnail.</summary>
    (ShotAnalysis Analysis, byte[] Thumbnail) Analyze(Shot shot);
}

public sealed class PhotoReader : IPhotoReader
{
    private readonly PhotoAnalyzer _analyzer;

    public PhotoReader(PhotoAnalyzer? analyzer = null)
    {
        _analyzer = analyzer ?? new PhotoAnalyzer();
    }

    public PhotoMetadata ReadMetadata(Shot shot)
    {
        if (shot.RawPath is not null)
        {
            using var fs = OpenRead(shot.RawPath);
            if (Cr3Reader.Read(fs) is { } cr3 && cr3.Metadata.CaptureTime is not null)
            {
                return cr3.Metadata;
            }
        }

        if (shot.JpegPath is not null)
        {
            using var fs = OpenRead(shot.JpegPath);
            return JpegMetadataReader.Read(fs);
        }

        return PhotoMetadata.Empty;
    }

    public byte[]? ReadFullJpeg(Shot shot)
    {
        if (shot.RawPath is not null)
        {
            using var fs = OpenRead(shot.RawPath);
            if (Cr3Reader.Read(fs) is { } cr3)
            {
                if (cr3.FullJpeg is { } full)
                {
                    return Cr3Reader.ReadRange(fs, full);
                }

                if (shot.JpegPath is null && cr3.PreviewJpeg is { } prvw)
                {
                    return Cr3Reader.ReadRange(fs, prvw);
                }
            }
        }

        return shot.JpegPath is not null ? File.ReadAllBytes(shot.JpegPath) : null;
    }

    public (ShotAnalysis Analysis, byte[] Thumbnail) Analyze(Shot shot)
    {
        var jpeg = ReadFullJpeg(shot) ?? throw new InvalidDataException("No preview picture found in the file.");
        using var bitmap = JpegDecoder.Decode(jpeg, shot.Metadata.Orientation, PhotoAnalyzer.AnalysisLongEdge)
            ?? throw new InvalidDataException("The preview picture could not be decoded.");
        var (gray, exposure) = JpegDecoder.ToGray(bitmap);
        var analysis = _analyzer.Analyze(gray, exposure);
        var thumb = JpegDecoder.EncodeThumbnail(bitmap);
        return (analysis, thumb);
    }

    /// <summary>Decodes the full-size preview for display.</summary>
    public SKBitmap? DecodeForDisplay(Shot shot, int maxLongEdge = 0)
    {
        var jpeg = ReadFullJpeg(shot);
        return jpeg is null ? null : JpegDecoder.Decode(jpeg, shot.Metadata.Orientation, maxLongEdge);
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.RandomAccess);
}
