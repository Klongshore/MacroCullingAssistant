using MacroCull.Core.FileOps;
using MacroCull.Core.Library;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.FileOps;

[TestClass]
public class RejectMoverTests
{
    private static Shot PairedShot(TempDir dir, string name = "IMG_1")
    {
        return new Shot(dir.Path, name)
        {
            RawPath = dir.File(name + ".CR3", [1, 2, 3]),
            JpegPath = dir.File(name + ".JPG", [4, 5]),
        };
    }

    [TestMethod]
    public void RawJpegAndBothSidecars_Plan_AllFourGoToRejectsFolder()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        dir.File("IMG_1.xmp");
        dir.File("IMG_1.CR3.xmp");

        var moves = RejectMover.Plan([shot]);

        var targets = moves.Select(m => Path.GetRelativePath(dir.Path, m.To).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(new[] { "_rejects/IMG_1.CR3", "_rejects/IMG_1.CR3.xmp", "_rejects/IMG_1.JPG", "_rejects/IMG_1.xmp" }, targets);
        Assert.IsFalse(Directory.Exists(Path.Combine(dir.Path, "_rejects")), "planning touches nothing");
    }

    [TestMethod]
    public void NameAlreadyInRejects_Plan_GetsNumberedName()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        dir.File("_rejects/IMG_1.CR3", [9]);

        var moves = RejectMover.Plan([shot]);

        Assert.AreEqual(Path.Combine(dir.Path, "_rejects", "IMG_1 (2).CR3"), moves.Single(m => m.From == shot.RawPath).To);
    }

    [TestMethod]
    public void TwoShotsWithSameNameInOnePlan_Plan_SecondGetsNumberedName()
    {
        using var dir = TempDir.Create();
        var a = new Shot(dir.Path, "IMG_1") { RawPath = dir.File("IMG_1.CR3") };
        var b = new Shot(dir.Path, "IMG_1") { RawPath = dir.File("elsewhere/IMG_1.CR3") };

        var moves = RejectMover.Plan([a, b]);

        CollectionAssert.AreEqual(
            new[] { Path.Combine(dir.Path, "_rejects", "IMG_1.CR3"), Path.Combine(dir.Path, "_rejects", "IMG_1 (2).CR3") },
            moves.Select(m => m.To).ToArray());
    }

    [TestMethod]
    public void PlannedMoves_Executed_FilesMovedAndJournalWritten()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        dir.File("IMG_1.xmp", [7]);
        var mover = new RejectMover(Path.Combine(dir.Path, ".journal"));

        var result = mover.Execute(RejectMover.Plan([shot]));

        Assert.HasCount(3, result.Done);
        Assert.IsEmpty(result.Failed);
        CollectionAssert.AreEqual(new[] { "_rejects/IMG_1.CR3", "_rejects/IMG_1.JPG", "_rejects/IMG_1.xmp" }, dir.AllFiles().Where(f => !f.StartsWith(".journal", StringComparison.Ordinal)).ToList());
        Assert.IsNotNull(mover.LatestJournal());
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(dir.Path, "_rejects", "IMG_1.CR3")));
    }

    [TestMethod]
    public void MovedRejects_Undone_FilesBackAndEmptyRejectsFolderRemoved()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        dir.File("IMG_1.xmp", [7]);
        var before = dir.AllFiles();
        var mover = new RejectMover(Path.Combine(dir.Path, ".journal"));
        mover.Execute(RejectMover.Plan([shot]));

        var result = mover.Undo(mover.LatestJournal()!);

        Assert.HasCount(3, result.Done);
        Assert.IsEmpty(result.Failed);
        CollectionAssert.AreEqual(before, dir.AllFiles().Where(f => !f.StartsWith(".journal", StringComparison.Ordinal)).ToList());
        Assert.IsFalse(Directory.Exists(Path.Combine(dir.Path, "_rejects")));
        Assert.IsNull(mover.LatestJournal(), "an undone journal is not offered again");
    }

    [TestMethod]
    public void RejectsFolderHoldingOlderFile_Undone_FolderAndOlderFileKept()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        dir.File("_rejects/IMG_1.CR3", [9]);
        var mover = new RejectMover(Path.Combine(dir.Path, ".journal"));
        mover.Execute(RejectMover.Plan([shot]));

        mover.Undo(mover.LatestJournal()!);

        CollectionAssert.AreEqual(new[] { "IMG_1.CR3", "IMG_1.JPG", "_rejects/IMG_1.CR3" }, dir.AllFiles().Where(f => !f.StartsWith(".journal", StringComparison.Ordinal)).ToList());
        CollectionAssert.AreEqual(new byte[] { 9 }, File.ReadAllBytes(Path.Combine(dir.Path, "_rejects", "IMG_1.CR3")));
    }

    [TestMethod]
    public void OriginalPlaceTakenAgain_Undone_FileStaysInRejectsAndNothingOverwritten()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        var mover = new RejectMover(Path.Combine(dir.Path, ".journal"));
        mover.Execute(RejectMover.Plan([shot]));
        dir.File("IMG_1.CR3", [42]);

        var result = mover.Undo(mover.LatestJournal()!);

        Assert.HasCount(1, result.Failed);
        CollectionAssert.AreEqual(new byte[] { 42 }, File.ReadAllBytes(Path.Combine(dir.Path, "IMG_1.CR3")));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(dir.Path, "_rejects", "IMG_1.CR3")));
        Assert.IsNotNull(mover.LatestJournal(), "a partly failed undo can be tried again");
    }

    [TestMethod]
    public void MoveWhoseSourceVanished_Executed_ReportedAsFailedOthersDone()
    {
        using var dir = TempDir.Create();
        var shot = PairedShot(dir);
        var moves = RejectMover.Plan([shot]);
        File.Delete(shot.JpegPath!);

        var result = new RejectMover(Path.Combine(dir.Path, ".journal")).Execute(moves);

        Assert.HasCount(1, result.Done);
        Assert.HasCount(1, result.Failed);
    }

    [TestMethod]
    public void NothingMoved_Executed_NoJournal()
    {
        using var dir = TempDir.Create();
        var mover = new RejectMover(Path.Combine(dir.Path, ".journal"));

        mover.Execute([]);

        Assert.IsNull(mover.LatestJournal());
    }
}
