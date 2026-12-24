namespace MacroCull.Core.Analysis;

/// <summary>How sharp a picture is where it is sharpest, and where that is.</summary>
public sealed record SharpnessResult
{
    /// <summary>0-100: about 100 is crisp at pixel level at the analysis size, under 25 is clearly soft.</summary>
    public double Score { get; init; }

    /// <summary>Sharpest area as fractions of the upright picture (x, y, width, height).</summary>
    public RegionF PeakRegion { get; init; }

    /// <summary>Tile grid size used for <see cref="TileScores"/>.</summary>
    public int GridColumns { get; init; }

    public int GridRows { get; init; }

    /// <summary>Per-tile sharpness 0-100, row-major; 0 for tiles without detail.</summary>
    public float[] TileScores { get; init; } = [];

    /// <summary>Share of tiles that hold real detail (0-1).</summary>
    public double DetailFraction { get; init; }

    /// <summary>Share of detailed tiles that are at least 60% as sharp as the peak (0-1).</summary>
    public double InFocusFraction { get; init; }

    /// <summary>
    /// How strongly edge directions line up across the sharpest detailed areas (0-1).
    /// High values on a soft picture suggest motion blur or camera shake.
    /// </summary>
    public double MotionCoherence { get; init; }

    /// <summary>Direction of the suspected smear in degrees (0 = horizontal), meaningful when coherence is high.</summary>
    public double MotionAngle { get; init; }
}

/// <summary>A rectangle in fractions of the picture size.</summary>
public readonly record struct RegionF(double X, double Y, double Width, double Height)
{
    public double CenterX => X + (Width / 2);

    public double CenterY => Y + (Height / 2);
}
