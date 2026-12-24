namespace MacroCull.Core.Imaging;

/// <summary>A single-channel image with values 0-255 stored as floats, row-major.</summary>
public sealed class GrayImage
{
    public GrayImage(int width, int height, float[]? pixels = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Width = width;
        Height = height;
        Pixels = pixels ?? new float[width * height];
        if (Pixels.Length != width * height)
        {
            throw new ArgumentException("Pixel buffer does not match the size.", nameof(pixels));
        }
    }

    public int Width { get; }

    public int Height { get; }

    public float[] Pixels { get; }

    public float this[int x, int y]
    {
        get => Pixels[(y * Width) + x];
        set => Pixels[(y * Width) + x] = value;
    }

    /// <summary>Separable Gaussian blur with clamped edges.</summary>
    public GrayImage GaussianBlur(double sigma)
    {
        if (sigma <= 0.01)
        {
            return new GrayImage(Width, Height, (float[])Pixels.Clone());
        }

        var radius = Math.Max(1, (int)Math.Ceiling(sigma * 3));
        var kernel = new float[(radius * 2) + 1];
        double sum = 0;
        for (var i = -radius; i <= radius; i++)
        {
            var v = Math.Exp(-(i * i) / (2 * sigma * sigma));
            kernel[i + radius] = (float)v;
            sum += v;
        }

        for (var i = 0; i < kernel.Length; i++)
        {
            kernel[i] /= (float)sum;
        }

        var tmp = new float[Pixels.Length];
        var outp = new float[Pixels.Length];
        var w = Width;
        var h = Height;
        var src = Pixels;

        Parallel.For(0, h, y =>
        {
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                float acc = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    var xx = x + k;
                    xx = xx < 0 ? 0 : (xx >= w ? w - 1 : xx);
                    acc += src[row + xx] * kernel[k + radius];
                }

                tmp[row + x] = acc;
            }
        });

        Parallel.For(0, h, y =>
        {
            var row = y * w;
            for (var x = 0; x < w; x++)
            {
                float acc = 0;
                for (var k = -radius; k <= radius; k++)
                {
                    var yy = y + k;
                    yy = yy < 0 ? 0 : (yy >= h ? h - 1 : yy);
                    acc += tmp[(yy * w) + x] * kernel[k + radius];
                }

                outp[row + x] = acc;
            }
        });

        return new GrayImage(w, h, outp);
    }

    /// <summary>Box-filter resize to an exact size (used for small signatures).</summary>
    public float[] ResizeArea(int outW, int outH)
    {
        var result = new float[outW * outH];
        for (var oy = 0; oy < outH; oy++)
        {
            var y0 = oy * Height / outH;
            var y1 = Math.Max(y0 + 1, (oy + 1) * Height / outH);
            for (var ox = 0; ox < outW; ox++)
            {
                var x0 = ox * Width / outW;
                var x1 = Math.Max(x0 + 1, (ox + 1) * Width / outW);
                double acc = 0;
                for (var y = y0; y < y1; y++)
                {
                    var row = y * Width;
                    for (var x = x0; x < x1; x++)
                    {
                        acc += Pixels[row + x];
                    }
                }

                result[(oy * outW) + ox] = (float)(acc / ((y1 - y0) * (x1 - x0)));
            }
        }

        return result;
    }
}
