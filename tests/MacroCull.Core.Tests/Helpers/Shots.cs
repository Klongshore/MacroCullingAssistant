using MacroCull.Core.Analysis;
using MacroCull.Core.Imaging;
using MacroCull.Core.Library;
using MacroCull.Core.Metadata;

namespace MacroCull.Core.Tests.Helpers;

/// <summary>Builds shots with chosen metadata and analysis, without any files or pixels.</summary>
internal static class Shots
{
    public static readonly DateTime T0 = new(2026, 12, 14, 9, 31, 5);

    public static Shot Make(string name, double secondsAfterT0, PhotoMetadata? metadata = null, ShotAnalysis? analysis = null, string folder = "/photos/day1")
    {
        var shot = new Shot(folder, name)
        {
            RawPath = Path.Combine(folder, name + ".CR3"),
            Metadata = metadata ?? new PhotoMetadata { FocalLength = 100, ExposureTime = 0.005, FNumber = 8, Iso = 100 },
            Analysis = analysis,
        };
        shot.SortTime = T0.AddSeconds(secondsAfterT0);
        return shot;
    }

    /// <summary>A pseudo-random 16x16 signature; the same seed gives the same scene.</summary>
    public static byte[] Signature(int seed)
    {
        var rng = new Random(seed);
        var bytes = new byte[256];
        rng.NextBytes(bytes);
        return bytes;
    }

    /// <summary>A tile map (12 tiles) that is sharp only around tile <paramref name="peak"/>.</summary>
    public static float[] Tiles(int peak, float value = 80)
    {
        var tiles = new float[12];
        tiles[peak] = value;
        if (peak + 1 < tiles.Length)
        {
            tiles[peak + 1] = value;
        }

        return tiles;
    }

    public static ShotAnalysis Analysis(
        double score,
        int signatureSeed = 1,
        float[]? tiles = null,
        double meanLuma = 120,
        double highlightClip = 0,
        double motion = 0,
        double detailFraction = 0.5,
        int width = 1500,
        int height = 1000) => new()
    {
        Sharpness = new SharpnessResult
        {
            Score = score,
            TileScores = tiles ?? [10, 20, 30, 40, 50, 60, 70, 80, 70, 60, 50, 40],
            GridColumns = 4,
            GridRows = 3,
            DetailFraction = detailFraction,
            InFocusFraction = 0.3,
            MotionCoherence = motion,
            MotionAngle = 30,
            PeakRegion = new RegionF(0.25, 0.25, 0.5, 0.5),
        },
        Exposure = new ExposureStats { MeanLuma = meanLuma, HighlightClip = highlightClip },
        Signature = Signature(signatureSeed),
        Width = width,
        Height = height,
    };
}
