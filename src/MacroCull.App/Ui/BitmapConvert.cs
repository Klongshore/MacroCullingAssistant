using System.Drawing.Imaging;
using SkiaSharp;

namespace MacroCull.App.Ui;

internal static class BitmapConvert
{
    /// <summary>Copies a BGRA premultiplied Skia bitmap into a GDI+ bitmap.</summary>
    public static unsafe Bitmap ToBitmap(SKBitmap source)
    {
        if (source.ColorType != SKColorType.Bgra8888)
        {
            using var converted = source.Copy(SKColorType.Bgra8888);
            return ToBitmap(converted);
        }

        var bitmap = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, source.Width, source.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var src = (byte*)source.GetPixels();
            var dst = (byte*)data.Scan0;
            var rowBytes = source.Width * 4;
            for (var y = 0; y < source.Height; y++)
            {
                Buffer.MemoryCopy(src + ((long)y * source.RowBytes), dst + ((long)y * data.Stride), rowBytes, rowBytes);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    /// <summary>Turns a 0/255 mask into a see-through red overlay.</summary>
    public static unsafe Bitmap MaskToOverlay(byte[] mask, int width, int height, Color color)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var dst = (byte*)data.Scan0;
            for (var y = 0; y < height; y++)
            {
                var row = (uint*)(dst + ((long)y * data.Stride));
                for (var x = 0; x < width; x++)
                {
                    row[x] = mask[(y * width) + x] != 0 ? (uint)color.ToArgb() : 0u;
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return bitmap;
    }

    public static Image? FromJpeg(byte[]? jpeg)
    {
        if (jpeg is null || jpeg.Length == 0)
        {
            return null;
        }

        try
        {
            using var ms = new MemoryStream(jpeg);
            using var img = Image.FromStream(ms);
            return new Bitmap(img);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
