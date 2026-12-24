using System.Collections.Concurrent;
using MacroCull.Core.Analysis;
using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;
using MacroCull.Core.Library;
using MacroCull.Core.Metadata;
using MacroCull.Core.Session;
using MacroCull.Core.Tests.Helpers;
using Moq;

namespace MacroCull.Core.Tests.Session;

[TestClass]
public sealed class CullSessionTests : IDisposable
{
    private static readonly PhotoMetadata Base = new() { FocalLength = 100, ExposureTime = 0.005, FNumber = 8, Iso = 100, FlashFired = true };

    private readonly TempDir _dir = TempDir.Create();
    private readonly Mock<IPhotoReader> _reader = new();
    private readonly Mock<IAnalysisCache> _cache = new();
    private readonly Dictionary<string, (PhotoMetadata Metadata, ShotAnalysis Analysis)> _photos = [];

    public CullSessionTests()
    {
        // IMG_0001 was taken last; the rest are in file order. Capture order: 2 3 4 | 5 6 | 7 | 1.
        Add("IMG_0001", 60, score: 60, scene: 9);
        Add("IMG_0002", 0, score: 80, scene: 1);
        Add("IMG_0003", 0.3, score: 50, scene: 1);
        Add("IMG_0004", 0.6, score: 78, scene: 1);
        Add("IMG_0005", 20, score: 70, scene: 2);
        Add("IMG_0006", 20.4, score: 69, scene: 2);
        Add("IMG_0007", 40, score: 10, scene: 3);

        _reader.Setup(r => r.ReadMetadata(It.IsAny<Shot>())).Returns((Shot s) => _photos[s.BaseName].Metadata);
        _reader.Setup(r => r.Analyze(It.IsAny<Shot>())).Returns((Shot s) => (_photos[s.BaseName].Analysis, new byte[] { 0xFF, 0xD8 }));
    }

    private static readonly string[] CaptureOrder = ["IMG_0002", "IMG_0003", "IMG_0004", "IMG_0005", "IMG_0006", "IMG_0007", "IMG_0001"];

    public void Dispose() => _dir.Dispose();

    private void Add(string name, double seconds, double score, int scene, PhotoMetadata? metadata = null)
    {
        _dir.File(name + ".JPG");
        _photos[name] = ((metadata ?? Base) with { CaptureTime = Shots.T0.AddSeconds(seconds) }, Shots.Analysis(score, signatureSeed: scene));
    }

    private CullSession NewSession(SidecarOptions? options = null) =>
        new(_dir.Path, false, _reader.Object, _cache.Object, new GroupingSettings(), options ?? new SidecarOptions());

    private async Task<CullSession> LoadedSession(int maxParallel = 1)
    {
        var session = NewSession();
        await session.LoadAsync(null, CancellationToken.None, maxParallel);
        return session;
    }

    private static Shot ShotNamed(CullSession session, string name) => session.Shots.Single(s => s.BaseName == name);

    [TestMethod]
    public async Task FolderOfShots_LoadedOneAtATime_GroupsPublishedProgressivelyInCaptureOrder()
    {
        var session = NewSession();
        var batches = new List<IReadOnlyList<ShotGroup>>();
        session.GroupsAdded += batch => batches.Add(batch);

        await session.LoadAsync(null, CancellationToken.None, maxParallel: 1);

        Assert.IsGreaterThan(1, batches.Count);
        var published = batches.SelectMany(b => b).SelectMany(g => g.Shots).Select(s => s.BaseName).ToList();
        CollectionAssert.AreEqual(CaptureOrder, published);
        CollectionAssert.AreEqual(new[] { 3, 2, 1, 1 }, session.Groups.Select(g => g.Shots.Count).ToArray());
    }

    [TestMethod]
    public async Task FolderOfShots_LoadedInParallel_EveryShotPublishedExactlyOnceInOrder()
    {
        var session = NewSession();
        var groups = new ConcurrentQueue<ShotGroup>();
        session.GroupsAdded += batch =>
        {
            foreach (var g in batch)
            {
                groups.Enqueue(g);
            }
        };

        await session.LoadAsync(null, CancellationToken.None, maxParallel: 4);

        CollectionAssert.AreEqual(CaptureOrder, groups.SelectMany(g => g.Shots).Select(s => s.BaseName).ToList());
        CollectionAssert.AreEqual(CaptureOrder, session.Shots.Select(s => s.BaseName).ToList());
    }

    [TestMethod]
    public async Task FolderOfShots_Loaded_SuggestionsSetPerGroup()
    {
        var session = await LoadedSession();

        var verdicts = CaptureOrder.Select(n => ShotNamed(session, n).Suggestion.Verdict).ToArray();

        CollectionAssert.AreEqual(
            new[] { Verdict.Keeper, Verdict.Blurry, Verdict.Alternate, Verdict.Keeper, Verdict.Alternate, Verdict.Blurry, Verdict.Keeper },
            verdicts);
    }

    [TestMethod]
    public async Task ShotWithSidecarFromEarlierSession_Loaded_DecisionRestored()
    {
        XmpSidecar.Write(Path.Combine(_dir.Path, "IMG_0005.JPG"), Decision.Keep(2), new SidecarOptions());

        var session = await LoadedSession();

        Assert.AreEqual(Decision.Keep(2), ShotNamed(session, "IMG_0005").Decision);
        Assert.AreEqual(Decision.None, ShotNamed(session, "IMG_0006").Decision);
    }

    [TestMethod]
    public async Task LoadedShot_Decided_SidecarWrittenAndReadable()
    {
        var session = await LoadedSession();
        var shot = ShotNamed(session, "IMG_0002");

        var errors = session.Decide(shot, Decision.Keep(3));

        Assert.IsEmpty(errors);
        Assert.AreEqual(Decision.Keep(3), shot.Decision);
        Assert.AreEqual(Decision.Keep(3), XmpSidecar.Read(shot.PrimaryPath, new SidecarOptions()));
        StringAssert.Contains(File.ReadAllText(Path.Combine(_dir.Path, "IMG_0002.xmp")), "Keeper");
    }

    [TestMethod]
    public async Task TwoDecisionsInOneStep_Undone_BothSidecarsBackToBefore()
    {
        var session = await LoadedSession();
        var a = ShotNamed(session, "IMG_0002");
        var b = ShotNamed(session, "IMG_0003");
        session.Decide(a, Decision.Keep(1));
        session.Decide([(a, Decision.Keep(4)), (b, Decision.Reject())]);

        var errors = session.Undo();

        Assert.IsEmpty(errors);
        Assert.AreEqual(Decision.Keep(1), a.Decision);
        Assert.AreEqual(Decision.None, b.Decision);
        Assert.AreEqual(Decision.Keep(1), XmpSidecar.Read(a.PrimaryPath, new SidecarOptions()));
        Assert.AreEqual(Decision.None, XmpSidecar.Read(b.PrimaryPath, new SidecarOptions()));
        Assert.IsTrue(session.CanUndo);
        session.Undo();
        Assert.IsFalse(session.CanUndo);
        Assert.AreEqual(Decision.None, XmpSidecar.Read(a.PrimaryPath, new SidecarOptions()));
    }

    [TestMethod]
    public async Task SameDecisionAgain_Decided_NothingWrittenAndNoUndoStep()
    {
        var session = await LoadedSession();
        var shot = ShotNamed(session, "IMG_0002");

        session.Decide(shot, Decision.None);

        Assert.IsFalse(session.CanUndo);
        Assert.IsFalse(File.Exists(Path.Combine(_dir.Path, "IMG_0002.xmp")));
    }

    [TestMethod]
    public async Task SomeShotsAlreadyDecided_SuggestedDecisions_OnlyUndecidedTouched()
    {
        var session = await LoadedSession();
        session.Decide(ShotNamed(session, "IMG_0003"), Decision.Keep(2));

        var suggested = CullSession.SuggestedDecisions(session.Groups).ToDictionary(x => x.Shot.BaseName, x => x.Decision);

        CollectionAssert.AreEquivalent(new[] { "IMG_0002", "IMG_0005", "IMG_0007", "IMG_0001" }, suggested.Keys.ToArray());
        Assert.AreEqual(Decision.Keep(), suggested["IMG_0002"]);
        Assert.AreEqual(Decision.Reject(), suggested["IMG_0007"]);
    }

    [TestMethod]
    public async Task DecidedShot_SuggestedDecisionsIncludingDecided_OverridesIt()
    {
        var session = await LoadedSession();
        session.Decide(ShotNamed(session, "IMG_0003"), Decision.Keep(2));

        var suggested = CullSession.SuggestedDecisions(session.Groups, onlyUndecided: false).ToDictionary(x => x.Shot.BaseName, x => x.Decision);

        Assert.AreEqual(Decision.Reject(), suggested["IMG_0003"]);
    }

    [TestMethod]
    public async Task CachedAnalysisWithThumbnail_Loaded_ReaderNeverAnalyses()
    {
        var cached = Shots.Analysis(66);
        byte[]? thumb = [1, 2, 3];
        _cache.Setup(c => c.TryGet(It.IsAny<Shot>(), out cached, out thumb)).Returns(true);

        var session = await LoadedSession();

        _reader.Verify(r => r.Analyze(It.IsAny<Shot>()), Times.Never);
        _cache.Verify(c => c.Put(It.IsAny<Shot>(), It.IsAny<ShotAnalysis>(), It.IsAny<byte[]>()), Times.Never);
        _cache.Verify(c => c.Save(), Times.Once);
        Assert.IsTrue(session.Shots.All(s => s.Analysis == cached && s.Thumbnail == thumb));
    }

    [TestMethod]
    public async Task CachedAnalysisWithoutThumbnail_Loaded_ReaderAnalysesAgain()
    {
        var cached = Shots.Analysis(66);
        byte[]? thumb = null;
        _cache.Setup(c => c.TryGet(It.IsAny<Shot>(), out cached, out thumb)).Returns(true);

        await LoadedSession();

        _reader.Verify(r => r.Analyze(It.IsAny<Shot>()), Times.Exactly(7));
    }

    [TestMethod]
    public async Task NothingCached_Loaded_EveryAnalysisStoredInCache()
    {
        await LoadedSession();

        _cache.Verify(c => c.Put(It.IsAny<Shot>(), It.IsAny<ShotAnalysis>(), It.IsAny<byte[]>()), Times.Exactly(7));
        _cache.Verify(c => c.Save(), Times.Once);
    }

    [TestMethod]
    public async Task SidecarPathBlockedByAFolder_Decided_ErrorReturnedNotThrown()
    {
        var session = await LoadedSession();
        var shot = ShotNamed(session, "IMG_0002");
        Directory.CreateDirectory(Path.Combine(_dir.Path, "IMG_0002.xmp"));

        var errors = session.Decide(shot, Decision.Keep(3));

        Assert.HasCount(1, errors);
        StringAssert.StartsWith(errors[0], "IMG_0002.JPG: ");
        Assert.AreEqual(Decision.None, shot.Decision);
        Assert.HasCount(0, Directory.GetFiles(_dir.Path, "*.tmp"), "no temp file left behind");
    }

    [TestMethod]
    public async Task UnreadableAndUnanalysableShots_Loaded_ErrorsRecordedAndLoadFinishes()
    {
        _reader.Setup(r => r.ReadMetadata(It.Is<Shot>(s => s.BaseName == "IMG_0001"))).Throws(new IOException("card removed"));
        _reader.Setup(r => r.Analyze(It.Is<Shot>(s => s.BaseName == "IMG_0007"))).Throws(new InvalidDataException("No preview picture found in the file."));

        var session = await LoadedSession(maxParallel: 3);

        Assert.AreEqual("card removed", ShotNamed(session, "IMG_0001").AnalysisError);
        var broken = ShotNamed(session, "IMG_0007");
        Assert.AreEqual(Verdict.None, broken.Suggestion.Verdict);
        Assert.AreEqual("Could not be analysed: No preview picture found in the file.", broken.Suggestion.Reasons[0]);
        Assert.AreEqual(7, session.Groups.Sum(g => g.Shots.Count));
    }

    [TestMethod]
    public async Task StackFrame_KeptThenRejected_StackKeywordWrittenThenRemoved()
    {
        var bracketed = Base with { FocusBracketing = true };
        Add("IMG_0011", 100, score: 70, scene: 4, bracketed);
        Add("IMG_0012", 101, score: 70, scene: 4, bracketed);
        Add("IMG_0013", 102, score: 70, scene: 4, bracketed);
        var session = await LoadedSession();
        var shot = ShotNamed(session, "IMG_0012");
        var sidecar = Path.Combine(_dir.Path, "IMG_0012.xmp");

        session.Decide(shot, Decision.Keep());
        var kept = File.ReadAllText(sidecar);
        session.Decide(shot, Decision.Reject());
        var rejected = File.ReadAllText(sidecar);

        Assert.AreEqual(GroupKind.FocusStack, session.GroupOf(shot)!.Kind);
        StringAssert.Contains(kept, "focus stack 2026-12-14 09:32:45");
        Assert.DoesNotContain("focus stack", rejected);
    }
}
