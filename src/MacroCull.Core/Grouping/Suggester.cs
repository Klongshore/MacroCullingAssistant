using MacroCull.Core.Library;

namespace MacroCull.Core.Grouping;

/// <summary>Builds groups and marks keepers, blurry frames, misfires and repeats.</summary>
public sealed class Suggester
{
    private readonly GroupingSettings _s;

    public Suggester(GroupingSettings? settings = null)
    {
        _s = settings ?? new GroupingSettings();
    }

    /// <summary>Classifies the frames as single, burst or focus stack and sets each frame's suggestion.</summary>
    public ShotGroup Build(IReadOnlyList<Shot> shots)
    {
        ShotGroup group;
        if (shots.Count == 1)
        {
            group = new ShotGroup(shots, GroupKind.Single);
        }
        else if (StackDetector.Detect(shots) is { } reason)
        {
            group = new ShotGroup(shots, GroupKind.FocusStack, reason);
        }
        else
        {
            group = new ShotGroup(shots, GroupKind.Burst);
        }

        Suggest(group);
        return group;
    }

    public void Suggest(ShotGroup group)
    {
        var misfires = FindMisfires(group.Shots);
        switch (group.Kind)
        {
            case GroupKind.FocusStack:
                SuggestStack(group.Shots, misfires);
                break;
            case GroupKind.Burst:
                SuggestBurst(group.Shots, misfires);
                break;
            default:
                SuggestSingle(group.Shots[0]);
                break;
        }
    }

    private void SuggestSingle(Shot shot)
    {
        if (shot.Analysis is not { } a)
        {
            shot.Suggestion = Unreadable(shot);
            return;
        }

        var notes = Notes(shot);
        var score = a.Sharpness.Score;
        if (score < _s.BlurryScore || a.Sharpness.DetailFraction == 0)
        {
            shot.Suggestion = new Suggestion(Verdict.Blurry, [BlurryReason(shot), .. notes]);
        }
        else if (score >= _s.SharpScore)
        {
            shot.Suggestion = new Suggestion(Verdict.Keeper, [$"Sharp (score {score:0}).", .. notes]);
        }
        else
        {
            shot.Suggestion = new Suggestion(Verdict.Check, [$"A little soft (score {score:0}); worth a look at 100%.", .. notes]);
        }
    }

    private void SuggestBurst(IReadOnlyList<Shot> shots, HashSet<Shot> misfires)
    {
        var candidates = shots.Where(s => s.Analysis is not null && !misfires.Contains(s)).ToList();
        var best = candidates.OrderByDescending(Quality).FirstOrDefault();
        var bestQuality = best is null ? 0 : Quality(best);
        foreach (var shot in shots)
        {
            if (shot.Analysis is not { } a)
            {
                shot.Suggestion = Unreadable(shot);
                continue;
            }

            var notes = Notes(shot);
            if (misfires.Contains(shot))
            {
                shot.Suggestion = new Suggestion(Verdict.Misfire, [MisfireReason(shot, shots), .. notes]);
                continue;
            }

            var score = a.Sharpness.Score;
            var share = bestQuality > 0 ? Quality(shot) / bestQuality : 0;
            if (shot == best && score >= _s.BlurryScore)
            {
                shot.Suggestion = new Suggestion(Verdict.Keeper, [$"Sharpest of the {shots.Count} frames (score {score:0}).", .. notes]);
            }
            else if (score < _s.BlurryScore || a.Sharpness.DetailFraction == 0)
            {
                shot.Suggestion = new Suggestion(Verdict.Blurry, [BlurryReason(shot), .. notes]);
            }
            else if (share < _s.BurstBlurryShare)
            {
                shot.Suggestion = new Suggestion(Verdict.Blurry, [$"Much softer than the best frame ({share:P0} of its sharpness).", .. notes]);
            }
            else if (share >= _s.BurstAlternateShare)
            {
                shot.Suggestion = new Suggestion(Verdict.Alternate, [$"Almost as sharp as the best ({share:P0}).", .. notes]);
            }
            else
            {
                shot.Suggestion = new Suggestion(Verdict.Neutral, [$"{share:P0} as sharp as the best frame.", .. notes]);
            }
        }
    }

    private void SuggestStack(IReadOnlyList<Shot> shots, HashSet<Shot> misfires)
    {
        var scores = shots.Select(s => s.Analysis?.Sharpness.Score ?? 0).ToArray();
        var median = Median(scores.Where((_, i) => !misfires.Contains(shots[i])));

        // Frames at either end whose sharpest spot is far below the rest: focus has run past the subject.
        var outside = new HashSet<int>();
        for (var i = 0; i < shots.Count && scores[i] < 0.4 * median && !misfires.Contains(shots[i]); i++)
        {
            outside.Add(i);
        }

        for (var i = shots.Count - 1; i >= 0 && scores[i] < 0.4 * median && !misfires.Contains(shots[i]) && !outside.Contains(i); i--)
        {
            outside.Add(i);
        }

        // Repeats: the sharp area barely moved compared with how far it usually moves between frames.
        var steps = new double[shots.Count];
        for (var i = 1; i < shots.Count; i++)
        {
            steps[i] = shots[i - 1].Analysis is { } p && shots[i].Analysis is { } c
                ? StackDetector.Distance(p.Sharpness.TileScores, c.Sharpness.TileScores)
                : double.NaN;
        }

        var typicalStep = Median(steps.Skip(1).Where(d => !double.IsNaN(d)));

        for (var i = 0; i < shots.Count; i++)
        {
            var shot = shots[i];
            if (shot.Analysis is null)
            {
                shot.Suggestion = Unreadable(shot);
                continue;
            }

            var notes = Notes(shot);
            if (misfires.Contains(shot))
            {
                shot.Suggestion = new Suggestion(Verdict.Misfire, [MisfireReason(shot, shots), .. notes]);
            }
            else if (outside.Contains(i))
            {
                shot.Suggestion = new Suggestion(Verdict.OutsideSubject, ["Focus is past the subject here; the stack likely works without this frame.", .. notes]);
            }
            else if (i > 0 && typicalStep > 1.0 && steps[i] < 0.25 * typicalStep && !misfires.Contains(shots[i - 1])
                     && SameFocus(shots[i - 1], shot))
            {
                shot.Suggestion = new Suggestion(Verdict.Duplicate, ["Looks like a repeat of the frame before it (the sharp area did not move).", .. notes]);
            }
            else if (i > 0 && i < shots.Count - 1 && scores[i] < 0.5 * Math.Min(scores[i - 1], scores[i + 1]))
            {
                shot.Suggestion = new Suggestion(Verdict.Check, ["Much softer than the frames either side; possibly shake or a subject that moved.", .. notes]);
            }
            else
            {
                shot.Suggestion = new Suggestion(Verdict.StackFrame, [$"Frame {i + 1} of {shots.Count} in the stack.", .. notes]);
            }
        }
    }

    private static bool SameFocus(Shot a, Shot b) =>
        a.Metadata.FocusDistanceUpper is null || b.Metadata.FocusDistanceUpper is null
        || Math.Abs(a.Metadata.FocusDistanceUpper.Value - b.Metadata.FocusDistanceUpper.Value) < 1e-9;

    /// <summary>Frames far darker or brighter than the group, or without flash when the rest had it.</summary>
    private static HashSet<Shot> FindMisfires(IReadOnlyList<Shot> shots)
    {
        var result = new HashSet<Shot>();
        if (shots.Count < 3)
        {
            return result;
        }

        var lumas = shots.Where(s => s.Analysis is not null).Select(s => s.Analysis!.Exposure.MeanLuma).ToList();
        var median = Median(lumas);
        var fired = shots.Count(s => s.Metadata.FlashFired == true);
        foreach (var shot in shots)
        {
            if (shot.Analysis is not { } a)
            {
                continue;
            }

            var luma = a.Exposure.MeanLuma;
            var dark = median > 8 && luma < 0.55 * median;
            var bright = luma > Math.Max(1.8 * median, median + 40);
            var flashMissing = shot.Metadata.FlashFired == false && fired >= Math.Ceiling(shots.Count * 2 / 3.0) && luma < 0.85 * median;
            if (dark || bright || flashMissing)
            {
                result.Add(shot);
            }
        }

        return result;
    }

    private static string MisfireReason(Shot shot, IReadOnlyList<Shot> shots)
    {
        var luma = shot.Analysis!.Exposure.MeanLuma;
        var median = Median(shots.Where(s => s.Analysis is not null).Select(s => s.Analysis!.Exposure.MeanLuma));
        if (shot.Metadata.FlashFired == false && shots.Any(s => s.Metadata.FlashFired == true))
        {
            return "The flash did not fire for this frame.";
        }

        return luma < median
            ? "Much darker than the rest of the group; the flash may not have fired or recycled in time."
            : "Much brighter than the rest of the group.";
    }

    private string BlurryReason(Shot shot)
    {
        var a = shot.Analysis!;
        if (a.Sharpness.DetailFraction == 0)
        {
            return "No sharp detail found anywhere in the frame.";
        }

        return a.Sharpness.MotionCoherence >= _s.MotionWarning
            ? $"Blurry (score {a.Sharpness.Score:0}), with signs of shake or motion."
            : $"Blurry (score {a.Sharpness.Score:0}); nothing is in focus.";
    }

    private List<string> Notes(Shot shot)
    {
        var a = shot.Analysis!;
        var notes = new List<string>();
        if (a.Sharpness.MotionCoherence >= _s.MotionWarning)
        {
            notes.Add($"Edges are smeared one way (about {a.Sharpness.MotionAngle:0}°): possible shake or subject movement.");
        }

        if (a.Exposure.HighlightClip >= _s.HighlightClipWarning)
        {
            notes.Add($"{a.Exposure.HighlightClip:P0} of the picture is blown out.");
        }

        return notes;
    }

    private double Quality(Shot shot)
    {
        var a = shot.Analysis!;
        var q = a.Sharpness.Score;
        if (a.Exposure.HighlightClip >= _s.HighlightClipWarning)
        {
            q *= 0.95;
        }

        return q;
    }

    private static Suggestion Unreadable(Shot shot) =>
        new(Verdict.None, [shot.AnalysisError is null ? "Not analysed yet." : $"Could not be analysed: {shot.AnalysisError}"]);

    internal static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
        {
            return 0;
        }

        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
