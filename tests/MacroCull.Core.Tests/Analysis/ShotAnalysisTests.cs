using MacroCull.Core.Analysis;
using MacroCull.Core.Imaging;

namespace MacroCull.Core.Tests.Analysis;

[TestClass]
public class ShotAnalysisTests
{
    private static byte[] Gradient(int offset = 0) => Enumerable.Range(0, 256).Select(i => (byte)Math.Clamp(i + offset, 0, 255)).ToArray();

    [TestMethod]
    public void IdenticalSignatures_Similarity_IsOne()
    {
        Assert.AreEqual(1.0, ShotAnalysis.Similarity(Gradient(), Gradient()), 1e-9);
    }

    [TestMethod]
    public void BrighterCopyOfSameScene_Similarity_IsOne()
    {
        var a = Gradient();
        var b = a.Select(v => (byte)((v / 2) + 60)).ToArray();

        Assert.AreEqual(1.0, ShotAnalysis.Similarity(a, b), 0.01);
    }

    [TestMethod]
    public void InvertedScene_Similarity_IsMinusOne()
    {
        var a = Gradient();

        Assert.AreEqual(-1.0, ShotAnalysis.Similarity(a, a.Select(v => (byte)(255 - v)).ToArray()), 1e-9);
    }

    [TestMethod]
    public void DifferentLengths_Similarity_IsZero()
    {
        Assert.AreEqual(0.0, ShotAnalysis.Similarity(new byte[256], new byte[16]));
    }

    [TestMethod]
    public void EmptySignatures_Similarity_IsZero()
    {
        Assert.AreEqual(0.0, ShotAnalysis.Similarity([], []));
    }

    [TestMethod]
    [DataRow((byte)0, (byte)0, 1.0)]
    [DataRow((byte)250, (byte)255, 1.0)]
    [DataRow((byte)10, (byte)30, 0.0)]
    public void TwoFlatFrames_Similarity_SameOnlyWhenEquallyBright(byte a, byte b, double expected)
    {
        Assert.AreEqual(expected, ShotAnalysis.Similarity(Enumerable.Repeat(a, 256).ToArray(), Enumerable.Repeat(b, 256).ToArray()));
    }

    [TestMethod]
    public void FlatFrameAndDetailedFrameOfSameMeanBrightness_Similarity_IsZero()
    {
        var detailed = Enumerable.Range(0, 256).Select(i => (byte)(i % 2 == 0 ? 100 : 156)).ToArray();
        var flat = Enumerable.Repeat((byte)128, 256).ToArray();

        Assert.AreEqual(0.0, ShotAnalysis.Similarity(flat, detailed));
        Assert.AreEqual(0.0, ShotAnalysis.Similarity(detailed, flat));
    }

    [TestMethod]
    public void TexturedPicture_PhotoAnalyzerAnalyze_SignatureAndSizeFilled()
    {
        var gray = Synth.Texture(320, 480, 8);
        var exposure = new ExposureStats { MeanLuma = 110 };

        var a = new PhotoAnalyzer().Analyze(gray, exposure);

        Assert.HasCount(256, a.Signature);
        Assert.AreEqual(320, a.Width);
        Assert.AreEqual(480, a.Height);
        Assert.IsTrue(a.IsPortrait);
        Assert.AreSame(exposure, a.Exposure);
        Assert.AreEqual(ShotAnalysis.CurrentVersion, a.Version);
    }
}
