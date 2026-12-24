using MacroCull.Core.Analysis;
using MacroCull.Core.Library;
using MacroCull.Core.Session;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Session;

[TestClass]
public class AnalysisCacheTests
{
    private static Shot ShotIn(TempDir dir, string name, byte[] content) =>
        new(dir.Path, name) { RawPath = dir.File(name + ".CR3", content) };

    [TestMethod]
    public void SavedAnalysis_ReadByNewInstance_RoundTripsAllFields()
    {
        using var photos = TempDir.Create();
        using var cacheRoot = TempDir.Create();
        var shot = ShotIn(photos, "IMG_1", [1, 2, 3]);
        var analysis = Shots.Analysis(71.5, signatureSeed: 4, meanLuma: 123.25, highlightClip: 0.04, motion: 0.2, width: 1000, height: 1500);
        var cache = new AnalysisCache(cacheRoot.Path, photos.Path);
        cache.Put(shot, analysis, [9, 8, 7]);
        cache.Save();

        var found = new AnalysisCache(cacheRoot.Path, photos.Path).TryGet(shot, out var read, out var thumb);

        Assert.IsTrue(found);
        CollectionAssert.AreEqual(new byte[] { 9, 8, 7 }, thumb);
        Assert.AreEqual(analysis.Sharpness.Score, read.Sharpness.Score);
        Assert.AreEqual(analysis.Sharpness.PeakRegion, read.Sharpness.PeakRegion);
        Assert.AreEqual(analysis.Sharpness.MotionCoherence, read.Sharpness.MotionCoherence);
        Assert.AreEqual(analysis.Sharpness.GridColumns, read.Sharpness.GridColumns);
        CollectionAssert.AreEqual(analysis.Sharpness.TileScores, read.Sharpness.TileScores);
        CollectionAssert.AreEqual(analysis.Signature, read.Signature);
        Assert.AreEqual(analysis.Exposure, read.Exposure);
        Assert.AreEqual(1000, read.Width);
        Assert.AreEqual(1500, read.Height);
    }

    [TestMethod]
    public void CachedShot_FileSizeChanged_CacheMissed()
    {
        using var photos = TempDir.Create();
        using var cacheRoot = TempDir.Create();
        var shot = ShotIn(photos, "IMG_1", [1, 2, 3]);
        var cache = new AnalysisCache(cacheRoot.Path, photos.Path);
        cache.Put(shot, Shots.Analysis(50), [1]);
        cache.Save();
        var lastWrite = File.GetLastWriteTimeUtc(shot.RawPath!);

        File.WriteAllBytes(shot.RawPath!, [1, 2, 3, 4]);
        File.SetLastWriteTimeUtc(shot.RawPath!, lastWrite);

        Assert.IsFalse(new AnalysisCache(cacheRoot.Path, photos.Path).TryGet(shot, out _, out _));
        Assert.IsFalse(cache.TryGet(shot, out _, out _));
    }

    [TestMethod]
    public void AnalysisFromOlderScoringVersion_TryGet_CacheMissed()
    {
        using var photos = TempDir.Create();
        using var cacheRoot = TempDir.Create();
        var shot = ShotIn(photos, "IMG_1", [1]);
        var cache = new AnalysisCache(cacheRoot.Path, photos.Path);

        cache.Put(shot, Shots.Analysis(50) with { Version = ShotAnalysis.CurrentVersion - 1 }, [1]);

        Assert.IsFalse(cache.TryGet(shot, out _, out _));
    }

    [TestMethod]
    public void UnsavedCache_ReadByNewInstance_Empty()
    {
        using var photos = TempDir.Create();
        using var cacheRoot = TempDir.Create();
        var shot = ShotIn(photos, "IMG_1", [1]);
        new AnalysisCache(cacheRoot.Path, photos.Path).Put(shot, Shots.Analysis(50), [1]);

        Assert.IsFalse(new AnalysisCache(cacheRoot.Path, photos.Path).TryGet(shot, out _, out _));
    }

    [TestMethod]
    public void DamagedIndexFile_Opened_StartsEmptyWithoutThrowing()
    {
        using var photos = TempDir.Create();
        using var cacheRoot = TempDir.Create();
        var shot = ShotIn(photos, "IMG_1", [1]);
        var cache = new AnalysisCache(cacheRoot.Path, photos.Path);
        cache.Put(shot, Shots.Analysis(50), [1]);
        cache.Save();
        var index = Directory.GetFiles(cacheRoot.Path, "analysis.json", SearchOption.AllDirectories).Single();
        File.WriteAllText(index, "{ not json");

        Assert.IsFalse(new AnalysisCache(cacheRoot.Path, photos.Path).TryGet(shot, out _, out _));
    }

    [TestMethod]
    public void TwoPhotoFolders_SharingCacheRoot_KeptApart()
    {
        using var a = TempDir.Create();
        using var b = TempDir.Create();
        using var cacheRoot = TempDir.Create();
        var shotA = ShotIn(a, "IMG_1", [1]);
        var cacheA = new AnalysisCache(cacheRoot.Path, a.Path);
        cacheA.Put(shotA, Shots.Analysis(50), [1]);
        cacheA.Save();

        Assert.IsFalse(new AnalysisCache(cacheRoot.Path, b.Path).TryGet(shotA, out _, out _));
    }
}
