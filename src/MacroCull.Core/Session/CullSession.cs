using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;
using MacroCull.Core.Library;

namespace MacroCull.Core.Session;

/// <summary>Progress of loading a folder.</summary>
public sealed record LoadProgress(string Stage, int Done, int Total);

/// <summary>
/// One folder being culled: finds the shots, analyses them in capture order, hands out groups as soon as they are
/// complete, and records decisions in XMP sidecars.
/// </summary>
public sealed class CullSession
{
    private readonly IPhotoReader _reader;
    private readonly IAnalysisCache _cache;
    private readonly Grouper _grouper;
    private readonly Suggester _suggester;
    private readonly List<ShotGroup> _groups = [];
    private readonly Stack<(Shot Shot, Decision Before)[]> _undo = new();
    private readonly Lock _lock = new();

    public CullSession(string folder, bool includeSubfolders, IPhotoReader reader, IAnalysisCache cache, GroupingSettings settings, SidecarOptions sidecarOptions)
    {
        Folder = folder;
        IncludeSubfolders = includeSubfolders;
        _reader = reader;
        _cache = cache;
        Settings = settings;
        SidecarOptions = sidecarOptions;
        _grouper = new Grouper(settings);
        _suggester = new Suggester(settings);
    }

    public string Folder { get; }

    public bool IncludeSubfolders { get; }

    public GroupingSettings Settings { get; }

    public SidecarOptions SidecarOptions { get; set; }

    /// <summary>All shots in capture order (filled by <see cref="LoadAsync"/>).</summary>
    public IReadOnlyList<Shot> Shots { get; private set; } = [];

    /// <summary>Groups found so far, in capture order.</summary>
    public IReadOnlyList<ShotGroup> Groups
    {
        get
        {
            lock (_lock)
            {
                return _groups.ToList();
            }
        }
    }

    /// <summary>Raised (on a worker thread) when new complete groups are available.</summary>
    public event Action<IReadOnlyList<ShotGroup>>? GroupsAdded;

    public async Task LoadAsync(IProgress<LoadProgress>? progress, CancellationToken cancellationToken, int maxParallel = 0)
    {
        progress?.Report(new LoadProgress("Looking for photos", 0, 0));
        var found = await Task.Run(() => FolderScanner.Scan(Folder, IncludeSubfolders, cancellationToken), cancellationToken).ConfigureAwait(false);
        var parallel = maxParallel > 0 ? maxParallel : Math.Clamp(Environment.ProcessorCount - 1, 1, 6);
        var options = new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = cancellationToken };

        var done = 0;
        await Parallel.ForEachAsync(found, options, (shot, ct) =>
        {
            try
            {
                shot.Metadata = _reader.ReadMetadata(shot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException)
            {
                shot.AnalysisError = ex.Message;
            }

            shot.SortTime = shot.Metadata.CaptureTime ?? File.GetLastWriteTime(shot.PrimaryPath);
            shot.Decision = XmpSidecar.Read(shot.PrimaryPath, SidecarOptions);
            progress?.Report(new LoadProgress("Reading photo details", Interlocked.Increment(ref done), found.Count));
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        var ordered = Grouper.Order(found);
        Shots = ordered;

        try
        {
            await AnalyzeAllAsync(ordered, progress, options).ConfigureAwait(false);
        }
        finally
        {
            // Keep whatever was analysed, so reopening a folder after a cancel is quick.
            _cache.Save();
        }
    }

    private async Task AnalyzeAllAsync(List<Shot> ordered, IProgress<LoadProgress>? progress, ParallelOptions options)
    {

        // Analyse in capture order; a group is handed out once every shot up to the first shot after it is done.
        var finished = new bool[ordered.Count];
        var index = ordered.Select((s, i) => (s, i)).ToDictionary(x => x.s, x => x.i);
        var prefix = 0;
        var published = 0;
        var done = 0;

        await Parallel.ForEachAsync(ordered, options, (shot, ct) =>
        {
            AnalyzeOne(shot);
            progress?.Report(new LoadProgress("Checking sharpness", Interlocked.Increment(ref done), ordered.Count));
            lock (_lock)
            {
                finished[index[shot]] = true;
                while (prefix < ordered.Count && finished[prefix])
                {
                    prefix++;
                }

                PublishClosedGroups(ordered, prefix, ref published, complete: prefix == ordered.Count);
            }

            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        lock (_lock)
        {
            PublishClosedGroups(ordered, ordered.Count, ref published, complete: true);
        }
    }

    private void AnalyzeOne(Shot shot)
    {
        if (_cache.TryGet(shot, out var cached, out var thumb))
        {
            shot.Analysis = cached;
            shot.Thumbnail = thumb;
            if (thumb is not null)
            {
                return;
            }
        }

        try
        {
            var (analysis, thumbnail) = _reader.Analyze(shot);
            shot.Analysis = analysis;
            shot.Thumbnail = thumbnail;
            _cache.Put(shot, analysis, thumbnail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException or ArgumentException)
        {
            shot.AnalysisError ??= ex.Message;
        }
    }

    /// <summary>Must be called under the lock. Groups ending before the analysed prefix's last group are final.</summary>
    private void PublishClosedGroups(List<Shot> ordered, int prefix, ref int published, bool complete)
    {
        var shotsInPublished = _groups.Sum(g => g.Shots.Count);
        if (prefix <= shotsInPublished)
        {
            return;
        }

        var pending = ordered.Skip(shotsInPublished).Take(prefix - shotsInPublished).ToList();
        var split = _grouper.Split(pending);
        if (!complete)
        {
            // The last group may still grow when the next shot is analysed.
            split.RemoveAt(split.Count - 1);
        }

        if (split.Count == 0)
        {
            return;
        }

        var added = split.Select(_suggester.Build).ToList();
        _groups.AddRange(added);
        published = _groups.Count;
        GroupsAdded?.Invoke(added);
    }

    /// <summary>Sets decisions and writes them beside the photos. Returns error messages for files that failed.</summary>
    public IReadOnlyList<string> Decide(IEnumerable<(Shot Shot, Decision Decision)> changes)
    {
        var list = changes.Where(c => c.Shot.Decision != c.Decision).ToList();
        if (list.Count == 0)
        {
            return [];
        }

        var before = list.Select(c => (c.Shot, c.Shot.Decision)).ToArray();
        var errors = new List<string>();
        foreach (var (shot, decision) in list)
        {
            var error = Write(shot, decision);
            if (error is null)
            {
                shot.Decision = decision;
            }
            else
            {
                errors.Add($"{shot.DisplayName}: {error}");
            }
        }

        _undo.Push(before);
        return errors;
    }

    public IReadOnlyList<string> Decide(Shot shot, Decision decision) => Decide([(shot, decision)]);

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Puts back the decisions changed by the last <see cref="Decide(IEnumerable{ValueTuple{Shot, Decision}})"/>.</summary>
    public IReadOnlyList<string> Undo()
    {
        if (_undo.Count == 0)
        {
            return [];
        }

        var errors = new List<string>();
        foreach (var (shot, decision) in _undo.Pop())
        {
            var error = Write(shot, decision);
            if (error is null)
            {
                shot.Decision = decision;
            }
            else
            {
                errors.Add($"{shot.DisplayName}: {error}");
            }
        }

        return errors;
    }

    /// <summary>Decisions that "accept suggestions" would make for these groups.</summary>
    public static IEnumerable<(Shot Shot, Decision Decision)> SuggestedDecisions(IEnumerable<ShotGroup> groups, bool onlyUndecided = true)
    {
        foreach (var shot in groups.SelectMany(g => g.Shots))
        {
            if (onlyUndecided && shot.Decision.Pick != Pick.None)
            {
                continue;
            }

            switch (shot.Suggestion.SuggestedPick)
            {
                case Pick.Keep:
                    yield return (shot, Decision.Keep(shot.Decision.Stars));
                    break;
                case Pick.Reject:
                    yield return (shot, Decision.Reject());
                    break;
            }
        }
    }

    public ShotGroup? GroupOf(Shot shot)
    {
        lock (_lock)
        {
            return _groups.FirstOrDefault(g => g.Shots.Contains(shot));
        }
    }

    private string? Write(Shot shot, Decision decision)
    {
        var group = GroupOf(shot);
        var extras = new SidecarExtras(
            shot.Analysis?.Sharpness.Score,
            shot.Suggestion.Verdict == Verdict.None ? null : shot.Suggestion.Verdict.ToString(),
            group?.Kind == GroupKind.FocusStack && decision.Pick != Pick.Reject ? group.StackKeyword : null);
        try
        {
            XmpSidecar.Write(shot.PrimaryPath, decision, SidecarOptions, extras);
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return "the folder can't be written to (is the card locked or read-only?)";
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException)
        {
            return ex.Message;
        }
    }
}
