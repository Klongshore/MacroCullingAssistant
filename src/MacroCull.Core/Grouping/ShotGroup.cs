using MacroCull.Core.Library;

namespace MacroCull.Core.Grouping;

public enum GroupKind
{
    Single,
    Burst,
    FocusStack,
}

/// <summary>Frames taken together: a single shot, a burst of the same moment, or a focus stack.</summary>
public sealed class ShotGroup
{
    public ShotGroup(IReadOnlyList<Shot> shots, GroupKind kind, string? stackReason = null)
    {
        if (shots.Count == 0)
        {
            throw new ArgumentException("A group needs at least one shot.", nameof(shots));
        }

        Shots = shots;
        Kind = kind;
        StackReason = stackReason;
    }

    public IReadOnlyList<Shot> Shots { get; }

    public GroupKind Kind { get; }

    /// <summary>Why the group was taken for a focus stack.</summary>
    public string? StackReason { get; }

    public string Id => Shots[0].Id;

    public DateTime StartTime => Shots[0].SortTime;

    public TimeSpan Duration => Shots[^1].SortTime - Shots[0].SortTime;

    /// <summary>Keyword written into the sidecars of a focus stack, e.g. "focus stack 2026-12-14 09:31:05".</summary>
    public string StackKeyword => "focus stack " + StartTime.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The frame shown for the group: the suggested keeper, else the sharpest.</summary>
    public Shot Cover =>
        Shots.FirstOrDefault(s => s.Suggestion.Verdict == Verdict.Keeper)
        ?? Shots.OrderByDescending(s => s.Analysis?.Sharpness.Score ?? -1).First();

    public string Title => Kind switch
    {
        GroupKind.FocusStack => $"Focus stack, {Shots.Count} frames",
        GroupKind.Burst => $"Burst, {Shots.Count} frames",
        _ => "Single shot",
    };

    public int CountDecided => Shots.Count(s => s.Decision.Pick != Decisions.Pick.None);

    public bool HasUndecided => Shots.Any(s => s.Decision.Pick == Decisions.Pick.None);
}
