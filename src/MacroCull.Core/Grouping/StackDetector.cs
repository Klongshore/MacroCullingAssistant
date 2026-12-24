using MacroCull.Core.Library;

namespace MacroCull.Core.Grouping;

/// <summary>Tells a focus stack (focus moves through the subject) from a burst (focus stays put).</summary>
public static class StackDetector
{
    /// <summary>Returns the reason the frames look like a focus stack, or null for a burst.</summary>
    public static string? Detect(IReadOnlyList<Shot> shots)
    {
        if (shots.Count < 3)
        {
            return null;
        }

        var bracketed = shots.Count(s => s.Metadata.FocusBracketing == true);
        if (bracketed >= Math.Ceiling(shots.Count * 0.6))
        {
            return "The camera's focus bracketing was on.";
        }

        if (FocusDistanceMoves(shots))
        {
            return "The recorded focus distance moves steadily from frame to frame.";
        }

        if (SharpAreaMoves(shots))
        {
            return "The sharp part of the picture moves steadily from frame to frame.";
        }

        return null;
    }

    private static bool FocusDistanceMoves(IReadOnlyList<Shot> shots)
    {
        var d = shots.Select(s => s.Metadata.FocusDistanceUpper).ToList();
        if (d.Any(x => x is null))
        {
            return false;
        }

        var values = d.Select(x => x!.Value).ToList();
        if (values.Distinct().Count() < 3)
        {
            return false;
        }

        var steps = values.Zip(values.Skip(1), (a, b) => Math.Sign(b - a)).Where(s => s != 0).ToList();
        if (steps.Count < 2)
        {
            return false;
        }

        var dominant = Math.Max(steps.Count(s => s > 0), steps.Count(s => s < 0));
        return dominant >= steps.Count * 0.8;
    }

    /// <summary>
    /// Compares the per-tile sharpness maps: in a stack, neighbours look alike but the first and last frames
    /// are sharp in different places. Needs at least four frames shot with the same exposure settings.
    /// </summary>
    internal static bool SharpAreaMoves(IReadOnlyList<Shot> shots)
    {
        if (shots.Count < 4 || shots.Any(s => s.Analysis is null))
        {
            return false;
        }

        var first = shots[0].Metadata;
        var sameSettings = shots.Count(s => s.Metadata.SameExposureSettings(first));
        if (sameSettings < shots.Count * 0.9)
        {
            return false;
        }

        var maps = shots.Select(s => s.Analysis!.Sharpness.TileScores).ToList();
        if (maps[0].Length == 0 || maps.Any(m => m.Length != maps[0].Length))
        {
            return false;
        }

        var adjacent = new List<double>();
        for (var i = 1; i < maps.Count; i++)
        {
            adjacent.Add(Correlation(maps[i - 1], maps[i]));
        }

        var ends = Correlation(maps[0], maps[^1]);
        return ends < 0.35 && adjacent.Average() > ends + 0.25;
    }

    internal static double Correlation(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            return 0;
        }

        double ma = a.Average(x => (double)x), mb = b.Average(x => (double)x);
        double cov = 0, va = 0, vb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var da = a[i] - ma;
            var db = b[i] - mb;
            cov += da * db;
            va += da * da;
            vb += db * db;
        }

        return va < 1e-9 || vb < 1e-9 ? 0 : cov / Math.Sqrt(va * vb);
    }

    /// <summary>Mean absolute difference between two sharpness maps.</summary>
    internal static double Distance(float[] a, float[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++)
        {
            sum += Math.Abs(a[i] - b[i]);
        }

        return a.Length == 0 ? 0 : sum / a.Length;
    }
}
