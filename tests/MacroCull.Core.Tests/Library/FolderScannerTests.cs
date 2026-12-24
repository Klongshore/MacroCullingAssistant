using MacroCull.Core.Library;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Library;

[TestClass]
public class FolderScannerTests
{
    private static List<string> Describe(TempDir dir, IEnumerable<Shot> shots) =>
        shots.Select(s => $"{Path.GetRelativePath(dir.Path, Path.Combine(s.Folder, s.BaseName)).Replace('\\', '/')}:{(s.RawPath is null ? "-" : "R")}{(s.JpegPath is null ? "-" : "J")}")
            .Order(StringComparer.Ordinal)
            .ToList();

    [TestMethod]
    public void RawAndJpegWithSameName_Scanned_PairedIntoOneShot()
    {
        using var dir = TempDir.Create();
        dir.File("IMG_1.CR3");
        dir.File("IMG_1.JPG");
        dir.File("IMG_2.CR3");
        dir.File("IMG_3.jpeg");

        var shots = FolderScanner.Scan(dir.Path, includeSubfolders: false);

        CollectionAssert.AreEqual(new[] { "IMG_1:RJ", "IMG_2:R-", "IMG_3:-J" }, Describe(dir, shots));
        var paired = shots.Single(s => s.BaseName == "IMG_1");
        Assert.AreEqual(paired.RawPath, paired.PrimaryPath);
        Assert.AreEqual("IMG_1.CR3 + JPG", paired.DisplayName);
    }

    [TestMethod]
    public void OtherFilesAndMacResourceForks_Scanned_Skipped()
    {
        using var dir = TempDir.Create();
        dir.File("IMG_1.CR3");
        dir.File("._IMG_1.CR3");
        dir.File("IMG_1.xmp");
        dir.File("notes.txt");
        dir.File("IMG_2.MOV");

        CollectionAssert.AreEqual(new[] { "IMG_1:R-" }, Describe(dir, FolderScanner.Scan(dir.Path, includeSubfolders: false)));
    }

    [TestMethod]
    public void NestedFolders_ScannedRecursively_SkipsRejectsAndDotFolders()
    {
        using var dir = TempDir.Create();
        dir.File("IMG_1.CR3");
        dir.File("day2/IMG_2.CR3");
        dir.File("day2/deeper/IMG_3.JPG");
        dir.File("_rejects/IMG_4.CR3");
        dir.File("day2/_rejects/IMG_5.CR3");
        dir.File(".thumbnails/IMG_6.JPG");

        var shots = FolderScanner.Scan(dir.Path, includeSubfolders: true);

        CollectionAssert.AreEqual(new[] { "IMG_1:R-", "day2/IMG_2:R-", "day2/deeper/IMG_3:-J" }, Describe(dir, shots));
    }

    [TestMethod]
    public void NestedFolders_ScannedWithoutRecursion_OnlyTopFolder()
    {
        using var dir = TempDir.Create();
        dir.File("IMG_1.CR3");
        dir.File("day2/IMG_2.CR3");

        CollectionAssert.AreEqual(new[] { "IMG_1:R-" }, Describe(dir, FolderScanner.Scan(dir.Path, includeSubfolders: false)));
    }

    [TestMethod]
    public void SameNameInTwoFolders_ScannedRecursively_TwoSeparateShots()
    {
        using var dir = TempDir.Create();
        dir.File("a/IMG_1.CR3");
        dir.File("b/IMG_1.JPG");

        CollectionAssert.AreEqual(new[] { "a/IMG_1:R-", "b/IMG_1:-J" }, Describe(dir, FolderScanner.Scan(dir.Path, includeSubfolders: true)));
    }

    [TestMethod]
    [DataRow("IMG_1.CR3", true)]
    [DataRow("IMG_1.cr3", true)]
    [DataRow("IMG_1.JPEG", true)]
    [DataRow("IMG_1.CR2", false)]
    [DataRow("IMG_1.xmp", false)]
    public void FileName_IsSupported_OnlyCr3AndJpeg(string name, bool expected)
    {
        Assert.AreEqual(expected, FolderScanner.IsSupported(name));
    }

    [TestMethod]
    [DataRow("IMG_1234", 1234)]
    [DataRow("_MG_0042", 42)]
    [DataRow("beetle", 0)]
    public void BaseName_FileNumber_TrailingDigits(string baseName, int expected)
    {
        Assert.AreEqual(expected, new Shot("/x", baseName).FileNumber);
    }
}
