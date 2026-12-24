using MacroCull.Core.Analysis;
using MacroCull.Core.Library;

namespace MacroCull.Core.Grouping;

/// <summary>
/// Splits a time-ordered list of shots into groups. Each shot joins the one before it or starts a new group,
/// judged only on that pair, so groups found early never change as more shots are analysed.
/// </summary>
public sealed class Grouper
{
    private readonly GroupingSettings _settings;

    public Grouper(GroupingSettings? settings = null)
    {
        _settings = settings ?? new GroupingSettings();
    }

    /// <summary>Orders shots by capture time, then folder, then file number.</summary>
    public static List<Shot> Order(IEnumerable<Shot> shots) =>
        shots.OrderBy(s => s.Folder, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.SortTime)
            .ThenBy(s => s.FileNumber)
            .ThenBy(s => s.BaseName, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>True when <paramref name="next"/> belongs in the same group as <paramref name="previous"/>.</summary>
    public bool BelongTogether(Shot previous, Shot next)
    {
        if (!string.Equals(previous.Folder, next.Folder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var gap = Math.Abs((next.SortTime - previous.SortTime).TotalSeconds);
        if (previous.Analysis is { } pa && next.Analysis is { } na && pa.IsPortrait != na.IsPortrait)
        {
            return false;
        }

        if (previous.Metadata.FocalLength is { } f1 && next.Metadata.FocalLength is { } f2 && Math.Abs(f1 - f2) > 1.5)
        {
            return false;
        }

        var similarity = previous.Analysis is { } a && next.Analysis is { } b
            ? ShotAnalysis.Similarity(a.Signature, b.Signature)
            : (double?)null;

        if (gap <= _settings.BurstGapSeconds)
        {
            // Fast continuous shooting, unless the scene plainly changed (a quick swing to a new subject).
            return similarity is null || similarity >= 0.3;
        }

        if (previous.Metadata.FocusBracketing == true && next.Metadata.FocusBracketing == true && gap <= _settings.BracketingGapSeconds)
        {
            return similarity is null || similarity >= 0.5;
        }

        return gap <= _settings.SameSceneGapSeconds && similarity >= _settings.SameSceneSimilarity;
    }

    /// <summary>Groups an ordered list. Shots must already be in <see cref="Order"/> order.</summary>
    public List<List<Shot>> Split(IReadOnlyList<Shot> ordered)
    {
        var groups = new List<List<Shot>>();
        List<Shot>? current = null;
        foreach (var shot in ordered)
        {
            if (current is not null && BelongTogether(current[^1], shot) && !BracketSetComplete(current))
            {
                current.Add(shot);
            }
            else
            {
                current = [shot];
                groups.Add(current);
            }
        }

        return groups;
    }

    /// <summary>A camera focus-bracketing run stops at the image count it was set to.</summary>
    private static bool BracketSetComplete(List<Shot> group)
    {
        var count = group[0].Metadata.FocusBracketingImageCount;
        return count is > 1 && group[0].Metadata.FocusBracketing == true && group.Count >= count
            && group.All(s => s.Metadata.FocusBracketing == true);
    }
}
