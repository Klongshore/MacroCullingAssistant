using MacroCull.Core.Imaging;
using SkiaSharp;

namespace MacroCull.Core.Tests;

/// <summary>Synthetic test pictures: textured scenes, blur, noise and smears.</summary>
internal static class Synth
{
    /// <summary>A busy scene of random discs and bars with hard edges (like insect hairs and leaf veins).</summary>
    public static GrayImage Texture(int width, int height, int seed, int shapes = 400)
    {
        var rng = new Random(seed);
        var img = new GrayImage(width, height);
        Array.Fill(img.Pixels, 110f);
        for (var s = 0; s < shapes; s++)
        {
            var value = (float)rng.Next(20, 235);
            var cx = rng.Next(width);
            var cy = rng.Next(height);
            if (rng.Next(2) == 0)
            {
                var r = rng.Next(3, Math.Max(4, width / 30));
                for (var y = Math.Max(0, cy - r); y < Math.Min(height, cy + r); y++)
                {
                    for (var x = Math.Max(0, cx - r); x < Math.Min(width, cx + r); x++)
                    {
                        if (((x - cx) * (x - cx)) + ((y - cy) * (y - cy)) <= r * r)
                        {
                            img[x, y] = value;
                        }
                    }
                }
            }
            else
            {
                var len = rng.Next(10, Math.Max(11, width / 6));
                var thick = rng.Next(1, 4);
                var angle = rng.NextDouble() * Math.PI;
                var dx = Math.Cos(angle);
                var dy = Math.Sin(angle);
                for (var i = -len / 2; i < len / 2; i++)
                {
                    for (var t = -thick; t <= thick; t++)
                    {
                        var x = (int)Math.Round(cx + (i * dx) - (t * dy));
                        var y = (int)Math.Round(cy + (i * dy) + (t * dx));
                        if (x >= 0 && y >= 0 && x < width && y < height)
                        {
                            img[x, y] = value;
                        }
                    }
                }
            }
        }

        return img;
    }

    public static GrayImage Blur(GrayImage img, double sigma) => img.GaussianBlur(sigma);

    public static GrayImage AddNoise(GrayImage img, double stdDev, int seed)
    {
        var rng = new Random(seed);
        var result = new GrayImage(img.Width, img.Height, (float[])img.Pixels.Clone());
        for (var i = 0; i < result.Pixels.Length; i++)
        {
            var u1 = 1.0 - rng.NextDouble();
            var u2 = rng.NextDouble();
            var g = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            result.Pixels[i] = (float)Math.Clamp(result.Pixels[i] + (g * stdDev), 0, 255);
        }

        return result;
    }

    /// <summary>Linear motion smear of <paramref name="length"/> pixels at <paramref name="angleDegrees"/>.</summary>
    public static GrayImage Smear(GrayImage img, int length, double angleDegrees)
    {
        var result = new GrayImage(img.Width, img.Height);
        var a = angleDegrees * Math.PI / 180;
        var dx = Math.Cos(a);
        var dy = Math.Sin(a);
        for (var y = 0; y < img.Height; y++)
        {
            for (var x = 0; x < img.Width; x++)
            {
                double acc = 0;
                for (var i = 0; i < length; i++)
                {
                    var t = i - ((length - 1) / 2.0);
                    var sx = Math.Clamp((int)Math.Round(x + (t * dx)), 0, img.Width - 1);
                    var sy = Math.Clamp((int)Math.Round(y + (t * dy)), 0, img.Height - 1);
                    acc += img[sx, sy];
                }

                result[x, y] = (float)(acc / length);
            }
        }

        return result;
    }

    /// <summary>
    /// A macro-like frame: the scene is sharp only near depth <paramref name="focusDepth"/> (0-1, left to right)
    /// and blurs with distance from it, like a shallow depth of field across a subject.
    /// </summary>
    public static GrayImage DepthScene(GrayImage scene, double focusDepth, double maxSigma = 6)
    {
        var levels = new[] { 0.0, 0.8, 1.6, 2.6, 4.0, maxSigma };
        var blurred = levels.Select(s => scene.GaussianBlur(s)).ToArray();
        var result = new GrayImage(scene.Width, scene.Height);
        for (var x = 0; x < scene.Width; x++)
        {
            var depth = (double)x / (scene.Width - 1);
            var sigma = Math.Abs(depth - focusDepth) * maxSigma * 3;
            var idx = 0;
            while (idx < levels.Length - 1 && levels[idx + 1] <= sigma)
            {
                idx++;
            }

            for (var y = 0; y < scene.Height; y++)
            {
                result[x, y] = blurred[idx][x, y];
            }
        }

        return result;
    }

    /// <summary>Darkens a picture (a frame where the flash did not fire).</summary>
    public static GrayImage Scale(GrayImage img, float factor) =>
        new(img.Width, img.Height, img.Pixels.Select(p => Math.Clamp(p * factor, 0, 255)).ToArray());

    /// <summary>Grey picture as an opaque BGRA bitmap.</summary>
    public static SKBitmap ToBitmap(GrayImage img)
    {
        var bmp = new SKBitmap(new SKImageInfo(img.Width, img.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var bytes = new byte[img.Width * img.Height * 4];
        for (var i = 0; i < img.Pixels.Length; i++)
        {
            var v = (byte)Math.Clamp((int)Math.Round(img.Pixels[i]), 0, 255);
            bytes[(i * 4) + 0] = v;
            bytes[(i * 4) + 1] = v;
            bytes[(i * 4) + 2] = v;
            bytes[(i * 4) + 3] = 255;
        }

        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bmp.GetPixels(), bytes.Length);
        return bmp;
    }

    /// <summary>Encodes a grey picture as a baseline JPEG.</summary>
    public static byte[] ToJpeg(GrayImage img, int quality = 90)
    {
        using var bmp = ToBitmap(img);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data.ToArray();
    }
}
