using MacroCull.Core.Imaging;

namespace MacroCull.Core.Analysis;

/// <summary>Everything measured from one photo's pixels.</summary>
public sealed record ShotAnalysis
{
    /// <summary>Bumped when scoring changes, so cached results are redone.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public required SharpnessResult Sharpness { get; init; }

    public required ExposureStats Exposure { get; init; }

    /// <summary>16x16 brightness thumbnail (0-255), used to tell whether two frames show the same scene.</summary>
    public required byte[] Signature { get; init; }

    /// <summary>Upright width and height of the analysed picture.</summary>
    public int Width { get; init; }

    public int Height { get; init; }

    public bool IsPortrait => Height > Width;

    /// <summary>Pearson correlation of two signatures (-1..1); 1 = same scene.</summary>
    public static double Similarity(byte[] a, byte[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
        {
            return 0;
        }

        double ma = 0, mb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            ma += a[i];
            mb += b[i];
        }

        ma /= a.Length;
        mb /= b.Length;
        double cov = 0, va = 0, vb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            var da = a[i] - ma;
            var db = b[i] - mb;
            cov += da * db;
            va += da * da;
            vb += db * db;
        }

        if (va < 1e-6 && vb < 1e-6)
        {
            // Two flat frames (both black, both white) count as the same scene only if equally bright.
            return Math.Abs(ma - mb) < 8 ? 1 : 0;
        }

        if (va < 1e-6 || vb < 1e-6)
        {
            // A flat frame and a detailed one are not the same scene, whatever their brightness.
            return 0;
        }

        return cov / Math.Sqrt(va * vb);
    }
}

/// <summary>Runs the pixel measurements on a decoded picture.</summary>
public sealed class PhotoAnalyzer
{
    /// <summary>Long side of the picture the scores are measured on.</summary>
    public const int AnalysisLongEdge = 3000;

    private readonly SharpnessAnalyzer _sharpness;

    public PhotoAnalyzer(SharpnessAnalyzer? sharpness = null)
    {
        _sharpness = sharpness ?? new SharpnessAnalyzer();
    }

    public ShotAnalysis Analyze(GrayImage gray, ExposureStats exposure)
    {
        var sig = gray.ResizeArea(16, 16);
        var bytes = new byte[sig.Length];
        for (var i = 0; i < sig.Length; i++)
        {
            bytes[i] = (byte)Math.Clamp((int)Math.Round(sig[i]), 0, 255);
        }

        return new ShotAnalysis
        {
            Sharpness = _sharpness.Analyze(gray),
            Exposure = exposure,
            Signature = bytes,
            Width = gray.Width,
            Height = gray.Height,
        };
    }
}
