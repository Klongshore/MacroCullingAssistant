using MacroCull.Core.Analysis;
using MacroCull.Core.Imaging;

namespace MacroCull.Core.Tests.Analysis;

[TestClass]
public class SharpnessAnalyzerTests
{
    private static readonly Lazy<GrayImage> Scene = new(() => Synth.Texture(900, 600, 1));
    private static readonly SharpnessAnalyzer Analyzer = new();

    private static double Score(GrayImage img) => Analyzer.Analyze(img).Score;

    [TestMethod]
    public void SharpTexture_BlurredMoreAndMore_ScoresFallSteadily()
    {
        var scores = new[] { 0.0, 1, 2, 4 }.Select(s => Score(Synth.Blur(Scene.Value, s))).ToArray();

        for (var i = 1; i < scores.Length; i++)
        {
            Assert.IsLessThan(scores[i - 1] - 5, scores[i], $"sigma step {i}: {string.Join(", ", scores)}");
        }

        Assert.IsGreaterThan(90.0, scores[0]);
        Assert.IsLessThan(25.0, scores[3]);
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(1.0)]
    [DataRow(2.0)]
    public void SameTexture_ContrastScaledDown_ScoresAboutTheSame(double sigma)
    {
        var img = Synth.Blur(Scene.Value, sigma);

        Assert.AreEqual(Score(img), Score(Synth.Scale(img, 0.3f)), 15);
    }

    [TestMethod]
    public void BlurredTexture_NoiseAdded_StillScoresWellBelowSharp()
    {
        var sharp = Score(Scene.Value);
        var noisyBlur = Score(Synth.AddNoise(Synth.Blur(Scene.Value, 3), 4, 5));

        Assert.IsLessThan(sharp * 0.5, noisyBlur);
    }

    [TestMethod]
    public void SharpTexture_NoiseAdded_StaysSharp()
    {
        Assert.IsGreaterThan(85.0, Score(Synth.AddNoise(Scene.Value, 4, 9)));
    }

    [TestMethod]
    public void FlatGreyWithNoise_Analyzed_ScoresZeroWithNoDetail()
    {
        var flat = new GrayImage(600, 400);
        Array.Fill(flat.Pixels, 90f);

        var r = Analyzer.Analyze(Synth.AddNoise(flat, 4, 3));

        Assert.AreEqual(0.0, r.Score);
        Assert.AreEqual(0.0, r.DetailFraction);
    }

    [TestMethod]
    [DataRow(0.1)]
    [DataRow(0.5)]
    [DataRow(0.9)]
    public void ShallowFocusAtDepth_Analyzed_PeakRegionCentredThere(double focusDepth)
    {
        var r = Analyzer.Analyze(Synth.DepthScene(Scene.Value, focusDepth));

        Assert.AreEqual(focusDepth, r.PeakRegion.CenterX, 0.1);
        Assert.IsLessThan(0.5, r.InFocusFraction);
    }

    [TestMethod]
    public void AnyPicture_Analyzed_TileGridMatchesScores()
    {
        var r = Analyzer.Analyze(Scene.Value);

        Assert.AreEqual(24, r.GridColumns);
        Assert.AreEqual(16, r.GridRows);
        Assert.HasCount(24 * 16, r.TileScores);
    }

    [TestMethod]
    [DataRow(0.0)]
    [DataRow(90.0)]
    public void MotionSmear12Px_Analyzed_CoherentEdgesInSmearDirection(double angle)
    {
        var r = Analyzer.Analyze(Synth.Smear(Scene.Value, 12, angle));

        Assert.IsGreaterThanOrEqualTo(0.15, r.MotionCoherence);
        var diff = Math.Abs(r.MotionAngle - angle) % 180;
        Assert.IsLessThanOrEqualTo(15.0, Math.Min(diff, 180 - diff), $"angle {r.MotionAngle:0}");
    }

    [TestMethod]
    public void GaussianBlur_Analyzed_NoMotionCoherence()
    {
        Assert.IsLessThan(0.1, Analyzer.Analyze(Synth.Blur(Scene.Value, 2)).MotionCoherence);
    }

    [TestMethod]
    public void SharpTexture_MotionSmeared_ScoresLower()
    {
        var sharp = Score(Scene.Value);
        var smeared = Score(Synth.Smear(Scene.Value, 12, 30));

        Assert.IsLessThan(sharp - 30, smeared);
    }

    [TestMethod]
    public void PortraitPicture_Analyzed_GridRunsDownTheLongSide()
    {
        var portrait = Synth.Texture(400, 600, 4);

        var r = Analyzer.Analyze(portrait);

        Assert.AreEqual(24, r.GridRows);
        Assert.AreEqual(16, r.GridColumns);
    }

    [TestMethod]
    public void TinyPicture_Analyzed_DoesNotThrow()
    {
        var r = Analyzer.Analyze(Synth.Texture(9, 5, 2, shapes: 5));

        Assert.IsGreaterThanOrEqualTo(0.0, r.Score);
        Assert.HasCount(r.GridColumns * r.GridRows, r.TileScores);
    }
}
