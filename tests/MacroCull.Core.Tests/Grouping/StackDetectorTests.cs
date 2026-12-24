using MacroCull.Core.Analysis;
using MacroCull.Core.Grouping;
using MacroCull.Core.Imaging;
using MacroCull.Core.Library;
using MacroCull.Core.Metadata;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Grouping;

[TestClass]
public class StackDetectorTests
{
    private static readonly Lazy<GrayImage> Scene = new(() => Synth.Texture(900, 600, 1));
    private static readonly PhotoAnalyzer Analyzer = new();
    private static readonly PhotoMetadata Exposure = new() { FocalLength = 100, ExposureTime = 0.005, FNumber = 8, Iso = 100 };

    private static Shot Analysed(int i, GrayImage img) =>
        Shots.Make($"IMG_{i + 1}", i * 0.4, Exposure, Analyzer.Analyze(img, new ExposureStats { MeanLuma = 110 }));

    [TestMethod]
    public void MostFramesFocusBracketed_Detect_FocusStack()
    {
        var m = Exposure with { FocusBracketing = true };
        var shots = new[] { Shots.Make("IMG_1", 0, m), Shots.Make("IMG_2", 1, m), Shots.Make("IMG_3", 2, Exposure) };

        var group = new Suggester().Build(shots);

        Assert.AreEqual(GroupKind.FocusStack, group.Kind);
        Assert.AreEqual("The camera's focus bracketing was on.", group.StackReason);
    }

    [TestMethod]
    public void FocusDistanceRisingFrameByFrame_Detect_FocusStack()
    {
        var shots = new[] { 0.20, 0.21, 0.22, 0.24 }
            .Select((d, i) => Shots.Make($"IMG_{i + 1}", i * 0.4, Exposure with { FocusDistanceUpper = d }))
            .ToArray();

        Assert.AreEqual("The recorded focus distance moves steadily from frame to frame.", StackDetector.Detect(shots));
    }

    [TestMethod]
    public void BurstWithConstantFocusDistance_Detect_Burst()
    {
        var shots = Enumerable.Range(0, 5)
            .Select(i => Shots.Make($"IMG_{i + 1}", i * 0.2, Exposure with { FocusDistanceUpper = 0.25 }, Shots.Analysis(60)))
            .ToArray();

        var group = new Suggester().Build(shots);

        Assert.AreEqual(GroupKind.Burst, group.Kind);
        Assert.IsNull(group.StackReason);
    }

    [TestMethod]
    public void FocusDistanceGoingBackAndForth_Detect_NotAStack()
    {
        var shots = new[] { 0.20, 0.25, 0.20, 0.25, 0.20 }
            .Select((d, i) => Shots.Make($"IMG_{i + 1}", i * 0.4, Exposure with { FocusDistanceUpper = d }))
            .ToArray();

        Assert.IsNull(StackDetector.Detect(shots));
    }

    [TestMethod]
    public void TwoFrames_Detect_NeverAStack()
    {
        var m = Exposure with { FocusBracketing = true };

        Assert.IsNull(StackDetector.Detect([Shots.Make("IMG_1", 0, m), Shots.Make("IMG_2", 1, m)]));
    }

    [TestMethod]
    public void FocusSweepingAcrossSubject_Detect_StackFromSharpAreaMoving()
    {
        var shots = Enumerable.Range(0, 6).Select(i => Analysed(i, Synth.DepthScene(Scene.Value, 0.1 + (i * 0.16)))).ToArray();

        var group = new Suggester().Build(shots);

        Assert.AreEqual(GroupKind.FocusStack, group.Kind);
        Assert.AreEqual("The sharp part of the picture moves steadily from frame to frame.", group.StackReason);
    }

    [TestMethod]
    public void SameFrameWithDifferentNoise_Detect_Burst()
    {
        var frame = Synth.DepthScene(Scene.Value, 0.5);
        var shots = Enumerable.Range(0, 6).Select(i => Analysed(i, Synth.AddNoise(frame, 3, 10 + i))).ToArray();

        var group = new Suggester().Build(shots);

        Assert.AreEqual(GroupKind.Burst, group.Kind);
    }

    [TestMethod]
    public void SharpAreaMovingButExposureChanged_SharpAreaMoves_IsFalse()
    {
        var shots = Enumerable.Range(0, 4)
            .Select(i => Shots.Make($"IMG_{i + 1}", i, Exposure with { Iso = 100 * (i + 1) }, Shots.Analysis(60, tiles: Shots.Tiles(i * 3))))
            .ToArray();

        Assert.IsFalse(StackDetector.SharpAreaMoves(shots));
    }

    [TestMethod]
    public void SharpBandSlidingSmoothlyAcrossTiles_SharpAreaMoves_IsTrue()
    {
        var shots = Enumerable.Range(0, 6)
            .Select(i => Shots.Make($"IMG_{i + 1}", i, Exposure, Shots.Analysis(60, tiles: Band(24, 2 + (4 * i)))))
            .ToArray();

        Assert.IsTrue(StackDetector.SharpAreaMoves(shots));
    }

    [TestMethod]
    public void OnlyThreeFrames_SharpAreaMoves_IsFalse()
    {
        var shots = Enumerable.Range(0, 3)
            .Select(i => Shots.Make($"IMG_{i + 1}", i, Exposure, Shots.Analysis(60, tiles: Band(24, 2 + (10 * i)))))
            .ToArray();

        Assert.IsFalse(StackDetector.SharpAreaMoves(shots));
    }

    private static float[] Band(int length, double centre) =>
        Enumerable.Range(0, length).Select(t => (float)(80 * Math.Exp(-((t - centre) * (t - centre)) / 18.0))).ToArray();
}
