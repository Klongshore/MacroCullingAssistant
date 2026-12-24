using MacroCull.Core.Imaging;

namespace MacroCull.Core.Analysis;

/// <summary>
/// Scores focus on the sharpest part of the picture, not the whole frame, because macro shots have very little in focus.
/// <para>
/// For every tile it compares edge energy after a light blur with edge energy after a heavier blur. Detail that is
/// in focus loses much of its energy under the heavier blur; detail that is already soft barely changes. The ratio does
/// not depend on subject contrast, so a pale wing and a black beetle are scored on the same scale. Sensor noise is
/// estimated from the flattest tiles and taken out first.
/// </para>
/// </summary>
public sealed class SharpnessAnalyzer
{
    public const double FineSigma = 0.7;
    public const double CoarseSigma = 2.0;

    /// <summary>Fine/coarse energy ratio of a crisp edge at the analysis size, used as the 100 mark.</summary>
    public double CrispRatio { get; init; } = 6.0;

    /// <summary>Tiles across the long side of the picture.</summary>
    public int TilesAcrossLongEdge { get; init; } = 24;

    /// <summary>Mean squared coarse gradient (in 0-255 units) a tile needs to count as having detail.</summary>
    public double MinDetailEnergy { get; init; } = 1.5;

    /// <summary>Edge one-sidedness beyond the picture's own that is tolerated before the score is lowered.</summary>
    public double MotionTolerance { get; init; } = 0.08;

    /// <summary>How many of the sharpest tiles are averaged for the score.</summary>
    public int PeakTiles { get; init; } = 4;

    public SharpnessResult Analyze(GrayImage image)
    {
        var w = image.Width;
        var h = image.Height;
        var cols = w >= h ? TilesAcrossLongEdge : Math.Max(1, (int)Math.Round(TilesAcrossLongEdge * (double)w / h));
        var rows = h > w ? TilesAcrossLongEdge : Math.Max(1, (int)Math.Round(TilesAcrossLongEdge * (double)h / w));
        cols = Math.Min(cols, Math.Max(1, w / 8));
        rows = Math.Min(rows, Math.Max(1, h / 8));

        var fine = image.GaussianBlur(FineSigma);
        var coarse = image.GaussianBlur(CoarseSigma);
        var n = cols * rows;
        var ef = new double[n];
        var ec = new double[n];
        var jxx = new double[n];
        var jyy = new double[n];
        var jxy = new double[n];
        var count = new int[n];

        // Each tile row is handled by one thread, so no two threads add into the same tile.
        var tileOfX = new int[w];
        for (var tx = 0; tx < cols; tx++)
        {
            for (var x = tx * w / cols; x < (tx + 1) * w / cols; x++)
            {
                tileOfX[x] = tx;
            }
        }

        Parallel.For(0, rows, ty =>
        {
            var y0 = Math.Max(1, ty * h / rows);
            var y1 = Math.Min(h - 1, (ty + 1) * h / rows);
            var fp = fine.Pixels;
            var cp = coarse.Pixels;
            for (var y = y0; y < y1; y++)
            {
                var row = y * w;
                for (var x = 1; x < w - 1; x++)
                {
                    var t = (ty * cols) + tileOfX[x];
                    var i = row + x;
                    var fx = (fp[i + 1] - fp[i - 1]) * 0.5;
                    var fy = (fp[i + w] - fp[i - w]) * 0.5;
                    var cx = (cp[i + 1] - cp[i - 1]) * 0.5;
                    var cy = (cp[i + w] - cp[i - w]) * 0.5;
                    ef[t] += (fx * fx) + (fy * fy);
                    ec[t] += (cx * cx) + (cy * cy);
                    jxx[t] += fx * fx;
                    jyy[t] += fy * fy;
                    jxy[t] += fx * fy;
                    count[t]++;
                }
            }
        });

        for (var t = 0; t < n; t++)
        {
            if (count[t] > 0)
            {
                ef[t] /= count[t];
                ec[t] /= count[t];
            }
        }

        // Noise floor: the flattest tenth of tiles is mostly noise (or smooth bokeh, which is noise-like here).
        var sortedCoarse = ec.Where((_, t) => count[t] > 0).Order().ToArray();
        var flatCount = Math.Max(1, sortedCoarse.Length / 10);
        var flatLimit = sortedCoarse.Length > 0 ? sortedCoarse[flatCount - 1] : 0;
        double noiseFine = 0, noiseCoarse = 0;
        var flatTiles = 0;
        for (var t = 0; t < n; t++)
        {
            if (count[t] > 0 && ec[t] <= flatLimit)
            {
                noiseFine += ef[t];
                noiseCoarse += ec[t];
                flatTiles++;
            }
        }

        if (flatTiles > 0)
        {
            noiseFine /= flatTiles;
            noiseCoarse /= flatTiles;
        }

        var tileScores = new float[n];
        var detail = new bool[n];
        var detailCount = 0;
        for (var t = 0; t < n; t++)
        {
            var c = ec[t] - Math.Min(noiseCoarse, 0.5 * ec[t]);
            var f = ef[t] - Math.Min(noiseFine, 0.5 * ef[t]);
            if (count[t] == 0 || c < MinDetailEnergy)
            {
                continue;
            }

            detail[t] = true;
            detailCount++;
            tileScores[t] = (float)RatioToScore(f / c);
        }

        if (detailCount == 0)
        {
            return new SharpnessResult
            {
                Score = 0,
                PeakRegion = new RegionF(0.25, 0.25, 0.5, 0.5),
                GridColumns = cols,
                GridRows = rows,
                TileScores = tileScores,
            };
        }

        var ranked = Enumerable.Range(0, n).Where(t => detail[t]).OrderByDescending(t => tileScores[t]).ToArray();
        var k = Math.Min(PeakTiles, ranked.Length);
        var peak = ranked.Take(k).Average(t => tileScores[t]);
        var inFocus = ranked.Count(t => tileScores[t] >= 0.6 * peak);

        // Motion check: natural detail points every way, a smear leaves edges pointing one way only. Compare how
        // one-sided the fine edges are with how one-sided the picture's large shapes are, so a field of grass
        // stems (one-sided at every scale) is not taken for shake.
        var detailTiles = Enumerable.Range(0, n).Where(t => detail[t]).ToArray();
        var (fineCoherence, gradientAngle) = Coherence(detailTiles, jxx, jyy, jxy);
        var (rxx, ryy, rxy) = LargeScaleTensor(coarse, cols, rows);
        var (referenceCoherence, _) = Coherence(detailTiles, rxx, ryy, rxy);
        var motion = Math.Clamp(fineCoherence - referenceCoherence, 0, 1);
        var smearAngle = (((gradientAngle + 90) % 180) + 180) % 180;
        double score = peak * (1 - Math.Clamp((motion - MotionTolerance) / 0.4, 0, 0.6));

        return new SharpnessResult
        {
            Score = Math.Clamp(score, 0, 100),
            PeakRegion = PeakRegion(tileScores, cols, rows),
            GridColumns = cols,
            GridRows = rows,
            TileScores = tileScores,
            DetailFraction = (double)detailCount / n,
            InFocusFraction = (double)inFocus / detailCount,
            MotionCoherence = motion,
            MotionAngle = smearAngle,
        };
    }

    private double RatioToScore(double ratio) => ratio <= 1 ? 0 : Math.Clamp(100 * Math.Log(ratio) / Math.Log(CrispRatio), 0, 100);

    /// <summary>
    /// Average of each tile's dominant gradient direction as doubled-angle vectors (each tile counts equally).
    /// Returns 0 when directions are spread evenly, 1 when every tile has edges facing the same way.
    /// </summary>
    private static (double Coherence, double GradientAngle) Coherence(int[] tiles, double[] xx, double[] yy, double[] xy)
    {
        if (tiles.Length < 3)
        {
            return (0, 0);
        }

        double sx = 0, sy = 0;
        var used = 0;
        foreach (var t in tiles)
        {
            var trace = xx[t] + yy[t];
            if (trace <= 0)
            {
                continue;
            }

            sx += (xx[t] - yy[t]) / trace;
            sy += 2 * xy[t] / trace;
            used++;
        }

        if (used < 3)
        {
            return (0, 0);
        }

        sx /= used;
        sy /= used;
        var angle = 0.5 * Math.Atan2(sy, sx) * 180 / Math.PI;
        return (Math.Min(1, Math.Sqrt((sx * sx) + (sy * sy))), angle);
    }

    /// <summary>Gradient tensors per tile of a quarter-size copy (shapes larger than a typical shake).</summary>
    private static (double[] Xx, double[] Yy, double[] Xy) LargeScaleTensor(GrayImage coarse, int cols, int rows)
    {
        const int factor = 4;
        var w = Math.Max(3, coarse.Width / factor);
        var h = Math.Max(3, coarse.Height / factor);
        var small = new GrayImage(w, h, coarse.ResizeArea(w, h)).GaussianBlur(1.0);
        var n = cols * rows;
        var xx = new double[n];
        var yy = new double[n];
        var xy = new double[n];
        for (var y = 1; y < h - 1; y++)
        {
            var ty = Math.Min(rows - 1, y * rows / h);
            for (var x = 1; x < w - 1; x++)
            {
                var tx = Math.Min(cols - 1, x * cols / w);
                var t = (ty * cols) + tx;
                var gx = (small[x + 1, y] - small[x - 1, y]) * 0.5;
                var gy = (small[x, y + 1] - small[x, y - 1]) * 0.5;
                xx[t] += gx * gx;
                yy[t] += gy * gy;
                xy[t] += gx * gy;
            }
        }

        return (xx, yy, xy);
    }

    /// <summary>The 3x3-tile window with the highest total sharpness.</summary>
    private static RegionF PeakRegion(float[] scores, int cols, int rows)
    {
        var wx = Math.Min(3, cols);
        var wy = Math.Min(3, rows);
        double best = -1;
        int bx = 0, by = 0;
        for (var y = 0; y + wy <= rows; y++)
        {
            for (var x = 0; x + wx <= cols; x++)
            {
                double s = 0;
                for (var dy = 0; dy < wy; dy++)
                {
                    for (var dx = 0; dx < wx; dx++)
                    {
                        s += scores[((y + dy) * cols) + x + dx];
                    }
                }

                if (s > best)
                {
                    best = s;
                    bx = x;
                    by = y;
                }
            }
        }

        return new RegionF((double)bx / cols, (double)by / rows, (double)wx / cols, (double)wy / rows);
    }
}
