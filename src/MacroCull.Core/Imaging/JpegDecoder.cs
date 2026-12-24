using SkiaSharp;

namespace MacroCull.Core.Imaging;

/// <summary>Decodes JPEG previews with SkiaSharp (libjpeg-turbo), using its fast scaled decoding.</summary>
public static class JpegDecoder
{
    /// <summary>
    /// Decodes to roughly <paramref name="maxLongEdge"/> pixels on the long side (never upscaled), turned upright.
    /// Pass 0 for full size. The result is BGRA premultiplied, ready for Windows bitmaps.
    /// </summary>
    public static SKBitmap? Decode(byte[] jpeg, int orientation, int maxLongEdge = 0)
    {
        using var data = SKData.CreateCopy(jpeg);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        var size = codec.Info.Size;
        var longEdge = Math.Max(size.Width, size.Height);
        var scale = maxLongEdge > 0 && longEdge > maxLongEdge ? (float)maxLongEdge / longEdge : 1f;

        // libjpeg can only scale by n/8, so ask for the nearest size at or above the target, then resize.
        var dims = codec.GetScaledDimensions(scale);
        if (Math.Max(dims.Width, dims.Height) < maxLongEdge && scale < 1f)
        {
            dims = codec.GetScaledDimensions(Math.Min(1f, scale * 1.25f));
        }

        var info = new SKImageInfo(dims.Width, dims.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            return null;
        }

        if (maxLongEdge > 0 && Math.Max(dims.Width, dims.Height) > maxLongEdge)
        {
            var f = (double)maxLongEdge / Math.Max(dims.Width, dims.Height);
            var target = new SKImageInfo(Math.Max(1, (int)Math.Round(dims.Width * f)), Math.Max(1, (int)Math.Round(dims.Height * f)), SKColorType.Bgra8888, SKAlphaType.Premul);
            var resized = bitmap.Resize(target, new SKSamplingOptions(SKCubicResampler.Mitchell));
            if (resized is not null)
            {
                bitmap.Dispose();
                bitmap = resized;
            }
        }

        var upright = Orientation.Apply(bitmap, orientation);
        if (!ReferenceEquals(upright, bitmap))
        {
            bitmap.Dispose();
        }

        return upright;
    }

    /// <summary>Converts a BGRA bitmap to brightness values and measures exposure.</summary>
    public static (GrayImage Gray, ExposureStats Exposure) ToGray(SKBitmap bitmap)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var gray = new float[w * h];
        var pixels = bitmap.Bytes;
        var rowBytes = bitmap.RowBytes;
        long highlight = 0;
        long shadow = 0;
        double sum = 0;
        var bgra = bitmap.ColorType == SKColorType.Bgra8888;
        for (var y = 0; y < h; y++)
        {
            var row = y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var i = row + (x * 4);
                int r = bgra ? pixels[i + 2] : pixels[i];
                int g = pixels[i + 1];
                int b = bgra ? pixels[i] : pixels[i + 2];
                var l = (0.299f * r) + (0.587f * g) + (0.114f * b);
                gray[(y * w) + x] = l;
                sum += l;
                if (r >= 250 || g >= 250 || b >= 250)
                {
                    highlight++;
                }

                if (l <= 3)
                {
                    shadow++;
                }
            }
        }

        double n = (double)w * h;
        return (new GrayImage(w, h, gray), new ExposureStats { MeanLuma = sum / n, HighlightClip = highlight / n, ShadowClip = shadow / n });
    }

    /// <summary>Small JPEG for the group list and filmstrip.</summary>
    public static byte[] EncodeThumbnail(SKBitmap bitmap, int longEdge = 320, int quality = 80)
    {
        var f = (double)longEdge / Math.Max(bitmap.Width, bitmap.Height);
        SKBitmap? resized = null;
        try
        {
            var source = bitmap;
            if (f < 1)
            {
                var info = new SKImageInfo(Math.Max(1, (int)Math.Round(bitmap.Width * f)), Math.Max(1, (int)Math.Round(bitmap.Height * f)), SKColorType.Bgra8888, SKAlphaType.Premul);
                resized = bitmap.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                source = resized ?? bitmap;
            }

            using var image = SKImage.FromBitmap(source);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
            return data.ToArray();
        }
        finally
        {
            resized?.Dispose();
        }
    }
}
