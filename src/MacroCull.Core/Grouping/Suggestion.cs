namespace MacroCull.Core.Grouping;

/// <summary>What the app thinks of a frame, before the user decides.</summary>
public enum Verdict
{
    /// <summary>Not analysed yet.</summary>
    None,

    /// <summary>Best of its burst, or a sharp single shot.</summary>
    Keeper,

    /// <summary>Part of a focus stack worth keeping.</summary>
    StackFrame,

    /// <summary>Nearly as sharp as the best in its burst.</summary>
    Alternate,

    /// <summary>Nothing wrong, nothing special.</summary>
    Neutral,

    /// <summary>Worth a look: softer than its neighbours in a stack, or slightly soft single shot.</summary>
    Check,

    Blurry,

    /// <summary>Much darker or brighter than the rest of its group, often a flash that did not fire.</summary>
    Misfire,

    /// <summary>In a stack, looks like a repeat of the previous frame.</summary>
    Duplicate,

    /// <summary>At the start or end of a stack with the focus past the subject.</summary>
    OutsideSubject,
}

/// <summary>A verdict and the plain-language reasons behind it.</summary>
public sealed record Suggestion(Verdict Verdict, IReadOnlyList<string> Reasons)
{
    public static readonly Suggestion None = new(Verdict.None, []);

    /// <summary>The decision that "accept suggestions" applies, if any.</summary>
    public Decisions.Pick? SuggestedPick => Verdict switch
    {
        Verdict.Keeper or Verdict.StackFrame => Decisions.Pick.Keep,
        Verdict.Blurry or Verdict.Misfire or Verdict.Duplicate or Verdict.OutsideSubject => Decisions.Pick.Reject,
        _ => null,
    };

    public bool IsWarning => Verdict is Verdict.Blurry or Verdict.Misfire or Verdict.Duplicate or Verdict.OutsideSubject or Verdict.Check;
}
