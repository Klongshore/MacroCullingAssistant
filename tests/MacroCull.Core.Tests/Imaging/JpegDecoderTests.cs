using MacroCull.Core.Imaging;
using SkiaSharp;

namespace MacroCull.Core.Tests.Imaging;

[TestClass]
public class JpegDecoderTests
{
    private static readonly Lazy<byte[]> Landscape = new(() => Synth.ToJpeg(Synth.Texture(1200, 800, 11), 85));

    [TestMethod]
    [DataRow(400, 400, 267)]
    [DataRow(600, 600, 400)]
    [DataRow(1000, 1000, 667)]
    [DataRow(0, 1200, 800)]
    [DataRow(5000, 1200, 800)]
    public void LandscapeJpeg_DecodedWithMaxLongEdge_LongEdgeFitsAndAspectKept(int maxLongEdge, int width, int height)
    {
        using var bmp = JpegDecoder.Decode(Landscape.Value, 1, maxLongEdge)!;

        Assert.AreEqual(width, bmp.Width);
        Assert.AreEqual(height, bmp.Height, 1);
    }

    [TestMethod]
    [DataRow(6)]
    [DataRow(8)]
    [DataRow(5)]
    [DataRow(7)]
    public void LandscapeJpeg_DecodedWithRotatingOrientation_WidthAndHeightSwapped(int orientation)
    {
        using var bmp = JpegDecoder.Decode(Landscape.Value, orientation, 600)!;

        Assert.AreEqual(400, bmp.Width);
        Assert.AreEqual(600, bmp.Height);
    }

    [TestMethod]
    public void LeftHalfDarkPicture_DecodedWithOrientation6_DarkHalfEndsOnTop()
    {
        // Orientation 6 means "turn 90° clockwise to view": the stored left edge becomes the top.
        var img = new GrayImage(200, 100);
        for (var y = 0; y < 100; y++)
        {
            for (var x = 0; x < 200; x++)
            {
                img[x, y] = x < 100 ? 20 : 230;
            }
        }

        using var bmp = JpegDecoder.Decode(Synth.ToJpeg(img), 6)!;
        var (gray, _) = JpegDecoder.ToGray(bmp);

        Assert.AreEqual(100, gray.Width);
        Assert.AreEqual(200, gray.Height);
        Assert.IsLessThan(60f, gray[50, 20]);
        Assert.IsGreaterThan(190f, gray[50, 180]);
    }

    [TestMethod]
    public void GarbageBytes_Decoded_ReturnsNull()
    {
        Assert.IsNull(JpegDecoder.Decode([1, 2, 3, 4, 5, 6, 7, 8], 1));
    }

    [TestMethod]
    public void AllWhiteBitmap_ToGray_EverythingClippedAndBright()
    {
        using var bmp = new SKBitmap(new SKImageInfo(64, 48, SKColorType.Bgra8888, SKAlphaType.Premul));
        bmp.Erase(SKColors.White);

        var (gray, exposure) = JpegDecoder.ToGray(bmp);

        Assert.AreEqual(1.0, exposure.HighlightClip, 1e-9);
        Assert.AreEqual(0.0, exposure.ShadowClip, 1e-9);
        Assert.AreEqual(255.0, exposure.MeanLuma, 0.5);
        Assert.AreEqual(64, gray.Width);
        Assert.AreEqual(48, gray.Height);
    }

    [TestMethod]
    public void AllBlackBitmap_ToGray_EverythingInShadow()
    {
        using var bmp = new SKBitmap(new SKImageInfo(64, 48, SKColorType.Bgra8888, SKAlphaType.Premul));
        bmp.Erase(SKColors.Black);

        var (_, exposure) = JpegDecoder.ToGray(bmp);

        Assert.AreEqual(1.0, exposure.ShadowClip, 1e-9);
        Assert.AreEqual(0.0, exposure.HighlightClip, 1e-9);
        Assert.AreEqual(0.0, exposure.MeanLuma, 1e-9);
    }

    [TestMethod]
    public void PureRedBitmap_ToGray_ChannelClipCountsAndLumaWeighted()
    {
        using var bmp = new SKBitmap(new SKImageInfo(10, 10, SKColorType.Bgra8888, SKAlphaType.Premul));
        bmp.Erase(new SKColor(255, 0, 0));

        var (_, exposure) = JpegDecoder.ToGray(bmp);

        Assert.AreEqual(0.299 * 255, exposure.MeanLuma, 0.5);
        Assert.AreEqual(1.0, exposure.HighlightClip, 1e-9);
    }

    [TestMethod]
    public void LargeBitmap_EncodeThumbnail_LongEdge320Jpeg()
    {
        using var bmp = JpegDecoder.Decode(Landscape.Value, 1)!;

        var thumb = JpegDecoder.EncodeThumbnail(bmp);
        using var decoded = SKBitmap.Decode(thumb);

        Assert.AreEqual(320, decoded.Width);
        Assert.AreEqual(213, decoded.Height, 1);
    }
}
