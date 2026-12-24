namespace MacroCull.Core.Imaging;

/// <summary>Marks the crispest edges of a picture, like a camera's focus-peaking display.</summary>
public static class FocusPeaking
{
    /// <summary>Squared-gradient ratio between the fine and coarse scales that counts as crisp.</summary>
    private const float FineToCoarse = 3.0f;

    /// <summary>Squared gradient (grey levels) below which an edge is too faint to mark: noise and texture.</summary>
    private const float MinStrength = 60f;

    /// <summary>How far above the picture's median fine-scale energy an edge must be.</summary>
    private const float NoiseMultiple = 8f;

    /// <summary>
    /// Returns one byte per pixel: 255 where fine-scale edge strength is in the top <paramref name="topFraction"/>
    /// of the picture's detail (and clearly above noise), else 0.
    /// </summary>
    public static byte[] Mask(GrayImage gray, double topFraction = 0.03)
    {
        var w = gray.Width;
        var h = gray.Height;
        var fine = gray.GaussianBlur(0.7);
        var coarse = gray.GaussianBlur(2.0);
        var strength = new float[w * h];
        var fineEnergy = new float[w * h];
        Parallel.For(1, h - 1, y =>
        {
            var row = y * w;
            for (var x = 1; x < w - 1; x++)
            {
                var i = row + x;
                // Fine detail that survives a light blur but not a heavier one: in-focus edges.
                var fx = fine.Pixels[i + 1] - fine.Pixels[i - 1];
                var fy = fine.Pixels[i + w] - fine.Pixels[i - w];
                var cx = coarse.Pixels[i + 1] - coarse.Pixels[i - 1];
                var cy = coarse.Pixels[i + w] - coarse.Pixels[i - w];
                var f = (fx * fx) + (fy * fy);
                var c = (cx * cx) + (cy * cy);
                // Ratio test: a crisp edge keeps far more gradient at the fine scale than at the coarse one,
                // whatever its contrast. Blurred edges keep about the same at both.
                fineEnergy[i] = f;
                strength[i] = f > FineToCoarse * c ? f : 0;
            }
        });

        // Threshold from a sample of the strengths.
        var sample = new List<float>(65536);
        var energy = new List<float>(65536);
        var step = Math.Max(1, strength.Length / 65536);
        for (var i = 0; i < strength.Length; i += step)
        {
            sample.Add(strength[i]);
            energy.Add(fineEnergy[i]);
        }

        // Most of a macro frame is background; its typical fine-scale energy is the noise level.
        energy.Sort();
        var noiseFloor = NoiseMultiple * energy[energy.Count / 2];

        var mask = new byte[w * h];
        sample.Sort();
        var cut = sample[Math.Clamp((int)(sample.Count * (1 - topFraction)), 0, sample.Count - 1)];
        cut = Math.Max(cut, Math.Max(MinStrength, noiseFloor));
        for (var i = 0; i < strength.Length; i++)
        {
            if (strength[i] >= cut)
            {
                mask[i] = 255;
            }
        }

        return mask;
    }
}
