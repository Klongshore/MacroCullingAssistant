using MacroCull.Core.Grouping;
using MacroCull.Core.Library;
using MacroCull.Core.Metadata;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Grouping;

[TestClass]
public class GrouperTests
{
    private static readonly Grouper Grouper = new();

    private static readonly PhotoMetadata Bracketed = new()
    {
        FocalLength = 100,
        ExposureTime = 0.005,
        FNumber = 8,
        Iso = 100,
        FocusBracketing = true,
        FocusBracketingImageCount = 3,
    };

    private static List<int> Sizes(params Shot[] shots) => Grouper.Split(Grouper.Order(shots)).Select(g => g.Count).ToList();

    [TestMethod]
    public void FramesUnderASecondApart_Split_OneGroup()
    {
        var sizes = Sizes(Shots.Make("IMG_1", 0), Shots.Make("IMG_2", 0.3), Shots.Make("IMG_3", 0.9), Shots.Make("IMG_4", 1.8));

        CollectionAssert.AreEqual(new[] { 4 }, sizes);
    }

    [TestMethod]
    public void TwoSecondGapAndNoAnalysis_Split_TwoGroups()
    {
        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(Shots.Make("IMG_1", 0), Shots.Make("IMG_2", 2)));
    }

    [TestMethod]
    public void BurstGapButSceneChangedCompletely_Split_TwoGroups()
    {
        var a = Shots.Make("IMG_1", 0, analysis: Shots.Analysis(60, signatureSeed: 1));
        var b = Shots.Make("IMG_2", 0.2, analysis: Shots.Analysis(60, signatureSeed: 2));

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void SameInstantInDifferentFolders_Split_TwoGroups()
    {
        var a = Shots.Make("IMG_1", 0, folder: "/photos/a");
        var b = Shots.Make("IMG_2", 0.1, folder: "/photos/b");

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void SameSceneFiveSecondsApart_Split_OneGroup()
    {
        var a = Shots.Make("IMG_1", 0, analysis: Shots.Analysis(60, signatureSeed: 5));
        var b = Shots.Make("IMG_2", 5, analysis: Shots.Analysis(55, signatureSeed: 5));

        CollectionAssert.AreEqual(new[] { 2 }, Sizes(a, b));
    }

    [TestMethod]
    public void DifferentSceneFiveSecondsApart_Split_TwoGroups()
    {
        var a = Shots.Make("IMG_1", 0, analysis: Shots.Analysis(60, signatureSeed: 5));
        var b = Shots.Make("IMG_2", 5, analysis: Shots.Analysis(60, signatureSeed: 6));

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void SameSceneTwelveSecondsApart_Split_TwoGroups()
    {
        var a = Shots.Make("IMG_1", 0, analysis: Shots.Analysis(60, signatureSeed: 5));
        var b = Shots.Make("IMG_2", 12, analysis: Shots.Analysis(60, signatureSeed: 5));

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void FocusBracketedFramesTwentySecondsApart_Split_OneGroup()
    {
        var a = Shots.Make("IMG_1", 0, Bracketed with { FocusBracketingImageCount = 10 }, Shots.Analysis(60, signatureSeed: 5));
        var b = Shots.Make("IMG_2", 20, Bracketed with { FocusBracketingImageCount = 10 }, Shots.Analysis(60, signatureSeed: 5));

        CollectionAssert.AreEqual(new[] { 2 }, Sizes(a, b));
    }

    [TestMethod]
    public void FocusBracketedFramesFortySecondsApart_Split_TwoGroups()
    {
        var a = Shots.Make("IMG_1", 0, Bracketed);
        var b = Shots.Make("IMG_2", 40, Bracketed);

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void TwoBracketingRunsOfThreeBackToBack_Split_StopsEachSetAtImageCount()
    {
        var shots = Enumerable.Range(0, 5).Select(i => Shots.Make($"IMG_{i + 1}", i * 0.5, Bracketed)).ToArray();

        CollectionAssert.AreEqual(new[] { 3, 2 }, Sizes(shots));
    }

    [TestMethod]
    public void FocalLengthChangedWithinBurst_Split_TwoGroups()
    {
        var m = new PhotoMetadata { FocalLength = 100 };
        var a = Shots.Make("IMG_1", 0, m);
        var b = Shots.Make("IMG_2", 0.3, m with { FocalLength = 60 });

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void CameraTurnedToPortraitWithinBurst_Split_TwoGroups()
    {
        var a = Shots.Make("IMG_1", 0, analysis: Shots.Analysis(60, signatureSeed: 5));
        var b = Shots.Make("IMG_2", 0.3, analysis: Shots.Analysis(60, signatureSeed: 5, width: 1000, height: 1500));

        CollectionAssert.AreEqual(new[] { 1, 1 }, Sizes(a, b));
    }

    [TestMethod]
    public void ShotsInMixedOrder_Order_ByFolderThenTimeThenFileNumber()
    {
        var shots = new[]
        {
            Shots.Make("IMG_9", 5, folder: "/b"),
            Shots.Make("IMG_10", 1),
            Shots.Make("IMG_9", 1),
            Shots.Make("IMG_3", 0, folder: "/b"),
            Shots.Make("IMG_2", 0),
        };

        var names = Grouper.Order(shots).Select(s => s.Folder + "/" + s.BaseName).ToList();

        CollectionAssert.AreEqual(new[] { "/b/IMG_3", "/b/IMG_9", "/photos/day1/IMG_2", "/photos/day1/IMG_9", "/photos/day1/IMG_10" }, names);
    }
}
