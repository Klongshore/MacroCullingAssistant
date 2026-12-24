namespace MacroCull.Core.Decisions;

public enum Pick
{
    None,
    Keep,
    Reject,
}

/// <summary>The user's call on a frame: keep or reject, plus 0-5 stars.</summary>
public readonly record struct Decision(Pick Pick, int Stars)
{
    public static readonly Decision None = new(Pick.None, 0);

    public static Decision Keep(int stars = 0) => new(Pick.Keep, Math.Clamp(stars, 0, 5));

    public static Decision Reject() => new(Pick.Reject, 0);
}
