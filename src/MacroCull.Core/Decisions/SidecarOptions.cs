namespace MacroCull.Core.Decisions;

/// <summary>How decisions are written next to the photos.</summary>
public sealed record SidecarOptions
{
    /// <summary>Colour label written for kept frames (Lightroom/Bridge "Green"). Empty writes no label.</summary>
    public string KeepLabel { get; init; } = "Green";

    /// <summary>Stars given to a kept frame that has no stars yet. 0 leaves the rating empty.</summary>
    public int DefaultKeepStars { get; init; } = 0;

    /// <summary>Also write IMG_1234.CR3.xmp, the name darktable and digiKam look for.</summary>
    public bool WriteDarktableSidecar { get; init; }

    /// <summary>Tag focus-stack frames with "focus stack" and a per-stack keyword.</summary>
    public bool TagFocusStacks { get; init; } = true;

    /// <summary>Where a copy of a sidecar is kept before this app first changes it. Null keeps no copies.</summary>
    public string? BackupFolder { get; init; }
}
