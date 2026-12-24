using MacroCull.Core.Decisions;
using MacroCull.Core.FileOps;
using MacroCull.Core.Grouping;
using MacroCull.Core.Library;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.FileOps;

[TestClass]
public class KeeperExporterTests
{
    private static Shot Shot(TempDir dir, string name, Decision decision, int secondsAfter = 0)
    {
        var shot = new Shot(Path.Combine(dir.Path, "card"), name)
        {
            RawPath = dir.File($"card/{name}.CR3", [1, 2, 3]),
            JpegPath = dir.File($"card/{name}.JPG", [4, 5]),
            Decision = decision,
        };
        shot.SortTime = Shots.T0.AddSeconds(secondsAfter);
        return shot;
    }

    private static List<string> Exported(TempDir dir) =>
        dir.AllFiles().Where(f => f.StartsWith("out/", StringComparison.Ordinal)).Select(f => f[4..]).ToList();

    [TestMethod]
    public void BurstWithOneKeeper_Exported_OnlyKeeperFilesAndSidecarCopied()
    {
        using var dir = TempDir.Create();
        var keep = Shot(dir, "IMG_1", Decision.Keep(3));
        var reject = Shot(dir, "IMG_2", Decision.Reject(), 1);
        var undecided = Shot(dir, "IMG_3", Decision.None, 2);
        dir.File("card/IMG_1.xmp", [7]);
        var group = new ShotGroup([keep, reject, undecided], GroupKind.Burst);
        var dest = Path.Combine(dir.Path, "out");

        var result = KeeperExporter.Execute(KeeperExporter.Plan([group], dest, new ExportOptions()));

        Assert.IsEmpty(result.Failed);
        CollectionAssert.AreEqual(new[] { "IMG_1.CR3", "IMG_1.JPG", "IMG_1.xmp" }, Exported(dir));
        Assert.IsTrue(File.Exists(keep.RawPath), "originals stay where they are");
    }

    [TestMethod]
    public void KeptStackFrames_Exported_IntoStackSubfolder()
    {
        using var dir = TempDir.Create();
        var shots = new[] { Shot(dir, "IMG_1", Decision.Keep(), 0), Shot(dir, "IMG_2", Decision.Keep(), 1), Shot(dir, "IMG_3", Decision.Reject(), 2) };
        var group = new ShotGroup(shots, GroupKind.FocusStack);

        KeeperExporter.Execute(KeeperExporter.Plan([group], Path.Combine(dir.Path, "out"), new ExportOptions { IncludeJpeg = false }));

        CollectionAssert.AreEqual(new[] { "Stack 2026-12-14 093105/IMG_1.CR3", "Stack 2026-12-14 093105/IMG_2.CR3" }, Exported(dir));
    }

    [TestMethod]
    public void KeptStackFramesWithSubfoldersOff_Exported_StraightIntoDestination()
    {
        using var dir = TempDir.Create();
        var group = new ShotGroup([Shot(dir, "IMG_1", Decision.Keep())], GroupKind.FocusStack);

        KeeperExporter.Execute(KeeperExporter.Plan([group], Path.Combine(dir.Path, "out"), new ExportOptions { IncludeJpeg = false, StackSubfolders = false }));

        CollectionAssert.AreEqual(new[] { "IMG_1.CR3" }, Exported(dir));
    }

    [TestMethod]
    public void AlreadyExported_PlannedAgain_NothingToCopy()
    {
        using var dir = TempDir.Create();
        var group = new ShotGroup([Shot(dir, "IMG_1", Decision.Keep())], GroupKind.Single);
        var dest = Path.Combine(dir.Path, "out");
        KeeperExporter.Execute(KeeperExporter.Plan([group], dest, new ExportOptions()));

        var again = KeeperExporter.Plan([group], dest, new ExportOptions());

        Assert.IsEmpty(again);
    }

    [TestMethod]
    public void DifferentFileWithSameNameAtDestination_Exported_NumberedCopyAndExistingUntouched()
    {
        using var dir = TempDir.Create();
        var group = new ShotGroup([Shot(dir, "IMG_1", Decision.Keep())], GroupKind.Single);
        dir.File("out/IMG_1.CR3", [9, 9, 9, 9, 9]);

        KeeperExporter.Execute(KeeperExporter.Plan([group], Path.Combine(dir.Path, "out"), new ExportOptions { IncludeJpeg = false }));

        CollectionAssert.AreEqual(new[] { "IMG_1 (2).CR3", "IMG_1.CR3" }, Exported(dir));
        CollectionAssert.AreEqual(new byte[] { 9, 9, 9, 9, 9 }, File.ReadAllBytes(Path.Combine(dir.Path, "out", "IMG_1.CR3")));
    }

    [TestMethod]
    public void TargetAppearsBetweenPlanAndExecute_Executed_FailsInsteadOfOverwriting()
    {
        using var dir = TempDir.Create();
        var group = new ShotGroup([Shot(dir, "IMG_1", Decision.Keep())], GroupKind.Single);
        var plan = KeeperExporter.Plan([group], Path.Combine(dir.Path, "out"), new ExportOptions { IncludeJpeg = false });
        dir.File("out/IMG_1.CR3", [8]);

        var result = KeeperExporter.Execute(plan);

        Assert.HasCount(1, result.Failed);
        CollectionAssert.AreEqual(new byte[] { 8 }, File.ReadAllBytes(Path.Combine(dir.Path, "out", "IMG_1.CR3")));
    }

    [TestMethod]
    public void RawOnlyOption_Exported_NoJpegOrSidecars()
    {
        using var dir = TempDir.Create();
        var group = new ShotGroup([Shot(dir, "IMG_1", Decision.Keep())], GroupKind.Single);
        dir.File("card/IMG_1.xmp", [7]);

        KeeperExporter.Execute(KeeperExporter.Plan([group], Path.Combine(dir.Path, "out"), new ExportOptions { IncludeJpeg = false, IncludeSidecars = false }));

        CollectionAssert.AreEqual(new[] { "IMG_1.CR3" }, Exported(dir));
    }
}
