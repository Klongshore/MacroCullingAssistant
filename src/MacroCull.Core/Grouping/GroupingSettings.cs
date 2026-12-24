namespace MacroCull.Core.Grouping;

/// <summary>Thresholds for grouping and for marking keepers and blurry frames.</summary>
public sealed record GroupingSettings
{
    /// <summary>Frames this close together always belong together (continuous shooting).</summary>
    public double BurstGapSeconds { get; init; } = 1.0;

    /// <summary>Frames up to this far apart belong together when they show the same scene.</summary>
    public double SameSceneGapSeconds { get; init; } = 10;

    /// <summary>Frames with in-camera focus bracketing on belong together up to this far apart (flash recycling).</summary>
    public double BracketingGapSeconds { get; init; } = 30;

    /// <summary>How alike two frames must look (0-1) to count as the same scene.</summary>
    public double SameSceneSimilarity { get; init; } = 0.80;

    /// <summary>Score a single shot needs to be suggested as a keeper.</summary>
    public double SharpScore { get; init; } = 45;

    /// <summary>Below this score a frame is called blurry whatever else is in its group.</summary>
    public double BlurryScore { get; init; } = 22;

    /// <summary>In a burst, frames below this share of the best frame's quality are called blurry.</summary>
    public double BurstBlurryShare { get; init; } = 0.65;

    /// <summary>In a burst, frames at or above this share of the best are marked as nearly as good.</summary>
    public double BurstAlternateShare { get; init; } = 0.92;

    /// <summary>Highlight clipping (0-1) above which a frame gets a note and a small penalty.</summary>
    public double HighlightClipWarning { get; init; } = 0.03;

    /// <summary>Edge one-sidedness (see SharpnessResult.MotionCoherence) that earns a shake note.</summary>
    public double MotionWarning { get; init; } = 0.15;
}
