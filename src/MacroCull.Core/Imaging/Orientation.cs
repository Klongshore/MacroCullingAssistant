using SkiaSharp;

namespace MacroCull.Core.Imaging;

/// <summary>Applies Exif orientation (1-8) to decoded pictures.</summary>
public static class Orientation
{
    public static bool SwapsAxes(int orientation) => orientation is 5 or 6 or 7 or 8;

    /// <summary>Returns a new bitmap turned upright, or the same instance when no change is needed.</summary>
    public static SKBitmap Apply(SKBitmap source, int orientation)
    {
        if (orientation is < 2 or > 8)
        {
            return source;
        }

        var swap = SwapsAxes(orientation);
        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;
        var result = new SKBitmap(new SKImageInfo(w, h, source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(result);
        var m = orientation switch
        {
            2 => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            3 => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            4 => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            5 => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            6 => new SKMatrix(0, -1, w, 1, 0, 0, 0, 0, 1),
            7 => new SKMatrix(0, -1, w, -1, 0, h, 0, 0, 1),
            8 => new SKMatrix(0, 1, 0, -1, 0, h, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
        canvas.SetMatrix(m);
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        canvas.Flush();
        return result;
    }
}
