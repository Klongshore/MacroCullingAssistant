namespace MacroCull.Core.Imaging;

/// <summary>Brightness and clipping of a picture.</summary>
public sealed record ExposureStats
{
    /// <summary>Mean brightness 0-255.</summary>
    public double MeanLuma { get; init; }

    /// <summary>Share of pixels with a channel at 250 or more (0-1).</summary>
    public double HighlightClip { get; init; }

    /// <summary>Share of pixels at brightness 3 or less (0-1).</summary>
    public double ShadowClip { get; init; }
}
