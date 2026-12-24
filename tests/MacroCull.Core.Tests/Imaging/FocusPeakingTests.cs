using MacroCull.Core.Imaging;

namespace MacroCull.Core.Tests.Imaging;

[TestClass]
public class FocusPeakingTests
{
    [TestMethod]
    public void SceneSharpOnTheLeft_Marked_PeaksSitOnTheLeft()
    {
        var scene = Synth.DepthScene(Synth.Texture(600, 400, 5), focusDepth: 0.15);

        var mask = FocusPeaking.Mask(scene);

        var (left, right) = CountHalves(mask, scene.Width, scene.Height);
        Assert.IsGreaterThan(0, left);
        Assert.IsGreaterThan(right * 4, left);
    }

    [TestMethod]
    public void FlatGreyPicture_Marked_NothingIsMarked()
    {
        var flat = new GrayImage(300, 200);
        Array.Fill(flat.Pixels, 128f);

        var mask = FocusPeaking.Mask(flat);

        Assert.IsTrue(mask.All(b => b == 0));
    }

    [TestMethod]
    public void BlurredEverywhere_Marked_FarFewerPeaksThanSharp()
    {
        var sharp = Synth.Texture(500, 400, 9);
        var soft = Synth.Blur(sharp, 3);

        var sharpCount = FocusPeaking.Mask(sharp).Count(b => b != 0);
        var softCount = FocusPeaking.Mask(soft).Count(b => b != 0);

        Assert.IsGreaterThan(softCount * 5, sharpCount);
    }

    [TestMethod]
    public void AnyPicture_Marked_MaskHasOneBytePerPixelAndOnlyZeroOr255()
    {
        var img = Synth.Texture(123, 77, 3);

        var mask = FocusPeaking.Mask(img);

        Assert.HasCount(123 * 77, mask);
        Assert.IsTrue(mask.All(b => b is 0 or 255));
    }

    private static (int Left, int Right) CountHalves(byte[] mask, int width, int height)
    {
        int left = 0, right = 0;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (mask[(y * width) + x] != 0)
                {
                    if (x < width / 2)
                    {
                        left++;
                    }
                    else
                    {
                        right++;
                    }
                }
            }
        }

        return (left, right);
    }
}
