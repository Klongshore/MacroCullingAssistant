using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;
using MacroCull.Core.Library;
using MacroCull.Core.Metadata;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Grouping;

[TestClass]
public class SuggesterTests
{
    private static readonly PhotoMetadata Flash = new() { FocalLength = 100, ExposureTime = 0.005, FNumber = 8, Iso = 100, FlashFired = true };
    private static readonly PhotoMetadata Bracketed = Flash with { FocusBracketing = true };

    private static Shot[] Burst(params double[] scores) =>
        scores.Select((s, i) => Shots.Make($"IMG_{i + 1}", i * 0.2, Flash, Shots.Analysis(s))).ToArray();

    private static Shot[] Stack(double[] scores, float[][]? tiles = null) =>
        scores.Select((s, i) => Shots.Make($"IMG_{i + 1}", i, Bracketed, Shots.Analysis(s, tiles: tiles?[i] ?? Shots.Tiles(i)))).ToArray();

    private static Verdict[] Verdicts(IEnumerable<Shot> shots) => shots.Select(s => s.Suggestion.Verdict).ToArray();

    [TestMethod]
    public void BurstOfMixedSharpness_Build_SharpestKeeperSofterBlurryCloseAlternate()
    {
        var shots = Burst(80, 50, 78, 70);

        var group = new Suggester().Build(shots);

        Assert.AreEqual(GroupKind.Burst, group.Kind);
        CollectionAssert.AreEqual(new[] { Verdict.Keeper, Verdict.Blurry, Verdict.Alternate, Verdict.Neutral }, Verdicts(shots));
        StringAssert.StartsWith(shots[1].Suggestion.Reasons[0], "Much softer than the best frame");
        Assert.AreSame(shots[0], group.Cover);
    }

    [TestMethod]
    public void BurstWhereEveryFrameIsSoft_Build_NoKeeper()
    {
        var shots = Burst(15, 12, 18);

        new Suggester().Build(shots);

        CollectionAssert.AreEqual(new[] { Verdict.Blurry, Verdict.Blurry, Verdict.Blurry }, Verdicts(shots));
    }

    [TestMethod]
    public void BurstWithBlownOutSharpestFrame_Build_CleanNearEqualFrameWins()
    {
        var shots = Burst(80, 79);
        shots[0].Analysis = Shots.Analysis(80, highlightClip: 0.2);

        new Suggester().Build(shots);

        Assert.AreEqual(Verdict.Keeper, shots[1].Suggestion.Verdict);
        Assert.AreEqual(Verdict.Alternate, shots[0].Suggestion.Verdict);
        Assert.IsTrue(shots[0].Suggestion.Reasons.Any(r => r.Contains("blown out", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void FlashGroupWithOneUnlitDarkFrame_Build_MisfireBecauseFlashDidNotFire()
    {
        var shots = Burst(80, 78, 75, 79);
        shots[2].Metadata = Flash with { FlashFired = false };
        shots[2].Analysis = Shots.Analysis(75, meanLuma: 40);

        new Suggester().Build(shots);

        Assert.AreEqual(Verdict.Misfire, shots[2].Suggestion.Verdict);
        Assert.AreEqual("The flash did not fire for this frame.", shots[2].Suggestion.Reasons[0]);
        Assert.AreEqual(Verdict.Keeper, shots[0].Suggestion.Verdict);
    }

    [TestMethod]
    public void DarkFrameWithoutFlashInfo_Build_MisfireWithDarkerReason()
    {
        var shots = Burst(80, 78, 75);
        foreach (var s in shots)
        {
            s.Metadata = Flash with { FlashFired = null };
        }

        shots[1].Analysis = Shots.Analysis(90, meanLuma: 30);

        new Suggester().Build(shots);

        Assert.AreEqual(Verdict.Misfire, shots[1].Suggestion.Verdict);
        StringAssert.StartsWith(shots[1].Suggestion.Reasons[0], "Much darker than the rest of the group");
        Assert.AreEqual(Verdict.Keeper, shots[0].Suggestion.Verdict, "a misfire is never the keeper even when sharpest");
    }

    [TestMethod]
    public void VeryBrightFrame_Build_MisfireWithBrighterReason()
    {
        var shots = Burst(80, 78, 75);
        shots[2].Analysis = Shots.Analysis(75, meanLuma: 250);

        new Suggester().Build(shots);

        Assert.AreEqual(Verdict.Misfire, shots[2].Suggestion.Verdict);
        Assert.AreEqual("Much brighter than the rest of the group.", shots[2].Suggestion.Reasons[0]);
    }

    [TestMethod]
    public void StackWithSoftFramesAtBothEnds_Build_EndsMarkedOutsideSubject()
    {
        var shots = Stack([10, 70, 72, 75, 71, 12]);

        var group = new Suggester().Build(shots);

        Assert.AreEqual(GroupKind.FocusStack, group.Kind);
        CollectionAssert.AreEqual(
            new[] { Verdict.OutsideSubject, Verdict.StackFrame, Verdict.StackFrame, Verdict.StackFrame, Verdict.StackFrame, Verdict.OutsideSubject },
            Verdicts(shots));
    }

    [TestMethod]
    public void StackWithRepeatedFrame_Build_RepeatMarkedDuplicate()
    {
        var tiles = new[] { Shots.Tiles(0), Shots.Tiles(2), Shots.Tiles(4), Shots.Tiles(4), Shots.Tiles(6), Shots.Tiles(8) };
        var shots = Stack([70, 70, 70, 70, 70, 70], tiles);

        new Suggester().Build(shots);

        CollectionAssert.AreEqual(
            new[] { Verdict.StackFrame, Verdict.StackFrame, Verdict.StackFrame, Verdict.Duplicate, Verdict.StackFrame, Verdict.StackFrame },
            Verdicts(shots));
    }

    [TestMethod]
    public void StackWithRepeatedMapButFocusMoved_Build_NotADuplicate()
    {
        var tiles = new[] { Shots.Tiles(0), Shots.Tiles(2), Shots.Tiles(4), Shots.Tiles(4), Shots.Tiles(6), Shots.Tiles(8) };
        var shots = Stack([70, 70, 70, 70, 70, 70], tiles);
        for (var i = 0; i < shots.Length; i++)
        {
            shots[i].Metadata = Bracketed with { FocusDistanceUpper = 0.20 + (i * 0.01) };
        }

        new Suggester().Build(shots);

        Assert.AreEqual(Verdict.StackFrame, shots[3].Suggestion.Verdict);
    }

    [TestMethod]
    public void StackWithOneMuchSofterMiddleFrame_Build_FrameMarkedCheck()
    {
        var shots = Stack([70, 72, 30, 75, 71, 73]);

        new Suggester().Build(shots);

        Assert.AreEqual(Verdict.Check, shots[2].Suggestion.Verdict);
        Assert.AreEqual(Verdict.StackFrame, shots[1].Suggestion.Verdict);
    }

    [TestMethod]
    [DataRow(60.0, Verdict.Keeper)]
    [DataRow(45.0, Verdict.Keeper)]
    [DataRow(30.0, Verdict.Check)]
    [DataRow(10.0, Verdict.Blurry)]
    public void SingleShot_Build_VerdictFollowsScore(double score, Verdict expected)
    {
        var shot = Shots.Make("IMG_1", 0, Flash, Shots.Analysis(score));

        var group = new Suggester().Build([shot]);

        Assert.AreEqual(GroupKind.Single, group.Kind);
        Assert.AreEqual(expected, shot.Suggestion.Verdict);
    }

    [TestMethod]
    public void SingleShotWithoutAnyDetail_Build_BlurryNoDetailReason()
    {
        var shot = Shots.Make("IMG_1", 0, Flash, Shots.Analysis(0, detailFraction: 0));

        new Suggester().Build([shot]);

        Assert.AreEqual(Verdict.Blurry, shot.Suggestion.Verdict);
        Assert.AreEqual("No sharp detail found anywhere in the frame.", shot.Suggestion.Reasons[0]);
    }

    [TestMethod]
    public void SoftSingleShotWithSmear_Build_ShakeMentioned()
    {
        var shot = Shots.Make("IMG_1", 0, Flash, Shots.Analysis(15, motion: 0.3));

        new Suggester().Build([shot]);

        StringAssert.Contains(shot.Suggestion.Reasons[0], "shake or motion");
        Assert.IsTrue(shot.Suggestion.Reasons.Any(r => r.StartsWith("Edges are smeared one way", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ShotThatFailedToAnalyse_Build_NoVerdictWithError()
    {
        var shot = Shots.Make("IMG_1", 0, Flash);
        shot.AnalysisError = "bad file";

        new Suggester().Build([shot]);

        Assert.AreEqual(Verdict.None, shot.Suggestion.Verdict);
        Assert.AreEqual("Could not be analysed: bad file", shot.Suggestion.Reasons[0]);
    }

    [TestMethod]
    [DataRow(Verdict.Keeper, Pick.Keep)]
    [DataRow(Verdict.StackFrame, Pick.Keep)]
    [DataRow(Verdict.Blurry, Pick.Reject)]
    [DataRow(Verdict.Misfire, Pick.Reject)]
    [DataRow(Verdict.Duplicate, Pick.Reject)]
    [DataRow(Verdict.OutsideSubject, Pick.Reject)]
    public void DecisiveVerdict_SuggestedPick_MapsToPick(Verdict verdict, Pick pick)
    {
        Assert.AreEqual(pick, new Suggestion(verdict, []).SuggestedPick);
    }

    [TestMethod]
    [DataRow(Verdict.None)]
    [DataRow(Verdict.Alternate)]
    [DataRow(Verdict.Neutral)]
    [DataRow(Verdict.Check)]
    public void UndecidedVerdict_SuggestedPick_IsNull(Verdict verdict)
    {
        Assert.IsNull(new Suggestion(verdict, []).SuggestedPick);
    }

    [TestMethod]
    public void StackGroup_StackKeywordAndTitle_NameTheStartAndSize()
    {
        var group = new Suggester().Build(Stack([70, 70, 70]));

        Assert.AreEqual("focus stack 2026-12-14 09:31:05", group.StackKeyword);
        Assert.AreEqual("Focus stack, 3 frames", group.Title);
        Assert.AreEqual(TimeSpan.FromSeconds(2), group.Duration);
    }
}
