using System.Numerics;
using SkiaSharp;

namespace Night;

/// <summary>A painting, as the words need it: how much light falls on each spot, and which way the brush went there.</summary>
sealed class Painting
{
    /// <summary>The picture's width, in pixels. Its height follows from the painting's shape.</summary>
    public const int Width = 2800;
    /// <summary>The height, in pixels.</summary>
    public int Height { get; }

    // The direction of the strokes changes slowly: every second pixel is enough to find it, and takes a quarter of the time.
    const int Coarse = 2;
    readonly int wide, high;
    readonly Vector3[] light;
    readonly Vector2[] stroke;

    /// <summary>Reads a painting, or any other picture.</summary>
    /// <param name="path">A JPEG, PNG or WebP file.</param>
    /// <param name="edge">How much is cut off on the left, on the right and at the top, as a part of the width.</param>
    /// <param name="part">How much of its height is taken, from there: 1 for all of it.</param>
    /// <param name="letter">How high a letter is, in pixels: light is averaged over as much.</param>
    /// <exception cref="InvalidDataException">The file is no picture that SkiaSharp can read.</exception>
    public Painting(string path, float edge, float part, int letter)
    {
        using SKBitmap file = SKBitmap.Decode(path) ?? throw new InvalidDataException($"{path} is not a picture.");
        float cut = file.Width * edge, across = file.Width - 2 * cut, rows = (file.Height - 2 * cut) * part;
        Height = (int)(Width * rows / across);
        (wide, high) = (Width / Coarse, Height / Coarse);

        using var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        using (SKImage image = SKImage.FromBitmap(file))
            canvas.DrawImage(image, new SKRect(cut, cut, cut + across, cut + rows), new SKRect(0, 0, Width, Height), new SKSamplingOptions(SKCubicResampler.Mitchell));

        // Light adds up, the numbers of a picture do not: they are made for the eye. So averages are taken of the light behind them.
        float[] linear = [.. Enumerable.Range(0, 256).Select(number => Linear((byte)number))];
        ReadOnlySpan<byte> bytes = bitmap.GetPixelSpan();
        float[][] colors = [new float[Width * Height], new float[Width * Height], new float[Width * Height]];
        for (int i = 0; i < Width * Height; i++)
            for (int c = 0; c < 3; c++) colors[c][i] = linear[bytes[i * 4 + c]];

        var gray = new float[wide * high];
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                int at = (y * Width + x) * Coarse;
                gray[y * wide + x] = MathF.Cbrt(.2126f * colors[0][at] + .7152f * colors[1][at] + .0722f * colors[2][at]);
            }
        stroke = Strokes(gray);

        Parallel.ForEach(colors, color => Blur(color, Width, Height, letter / 2, 1));
        light = new Vector3[Width * Height];
        for (int i = 0; i < light.Length; i++) light[i] = new(colors[0][i], colors[1][i], colors[2][i]);
    }

    /// <summary>Turns one of a picture's numbers into light: 128 is not half as bright as 255, but a fifth.</summary>
    /// <param name="number">Red, green or blue, as a picture has it (sRGB).</param>
    /// <returns>Light from 0 to 1.</returns>
    public static float Linear(byte number) => number / 255f is var v && v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f);

    /// <summary>The light around a spot, averaged over a letter: red, green and blue, each from 0 to 1.</summary>
    /// <param name="spot">The spot, in pixels; it has to lie in the picture.</param>
    public Vector3 Light(Vector2 spot) => light[(int)spot.Y * Width + (int)spot.X];

    /// <summary>Which way the brush went at a spot, as a vector of the length 1. A stroke has no beginning: the opposite way is as true.</summary>
    /// <param name="spot">The spot, in pixels; it has to lie in the picture.</param>
    public Vector2 Stroke(Vector2 spot) => stroke[Math.Min(high - 1, (int)spot.Y / Coarse) * wide + Math.Min(wide - 1, (int)spot.X / Coarse)];

    /// <summary>Does a spot lie in the picture?</summary>
    /// <param name="spot">The spot, in pixels.</param>
    public bool Has(Vector2 spot) => spot.X >= 0 && spot.Y >= 0 && spot.X < Width && spot.Y < Height;

    /// <summary>
    /// Finds the direction of the brushstrokes. Along a stroke the paint hardly changes, and across it changes fast. So at every pixel the
    /// steepest way is taken, all of them around a spot are averaged as doubled angles, because a stroke and its opposite are the same, and
    /// the strokes run across the result. Where the paint shows no direction of its own, a wider surrounding decides.
    /// </summary>
    /// <param name="gray">The lightness, a number for every second pixel in both directions.</param>
    /// <returns>A direction for each of them.</returns>
    Vector2[] Strokes(float[] gray)
    {
        Blur(gray, wide, high, 1, 2);
        var size = new float[gray.Length];
        float[] cosine = new float[gray.Length], sine = new float[gray.Length];
        for (int y = 1; y < high - 1; y++)
            for (int x = 1; x < wide - 1; x++)
            {
                int at = y * wide + x;
                float across = gray[at + 1] - gray[at - 1], down = gray[at + wide] - gray[at - wide];
                size[at] = across * across + down * down;
                cosine[at] = down * down - across * across;
                sine[at] = -2 * across * down;
            }
        // About as far as two strokes lie side by side: nearer, every hair of the brush would count.
        float[][] near = [size, cosine, sine];
        Parallel.ForEach(near, field => Blur(field, wide, high, 8, 3));
        float[][] far = [.. near.Select(field => (float[])field.Clone())];
        Parallel.ForEach(far, field => Blur(field, wide, high, 30, 3));

        var directions = new Vector2[gray.Length];
        for (int at = 0; at < directions.Length; at++)
        {
            Vector2 here = new Vector2(cosine[at], sine[at]) / (size[at] + 1e-12f), around = new Vector2(far[1][at], far[2][at]) / (far[0][at] + 1e-12f);
            float sure = Math.Min(1, here.Length() * 1.6f);
            Vector2 doubled = Vector2.Lerp(around, here, sure);
            float angle = MathF.Atan2(doubled.Y, doubled.X) / 2;
            directions[at] = new(MathF.Cos(angle), MathF.Sin(angle));
        }
        return directions;
    }

    /// <summary>Smooths a field: each number becomes the mean of a square around it. Done several times, it is as soft as a lens out of focus.</summary>
    /// <param name="field">The numbers, row after row; changed in place.</param>
    /// <param name="columns">Numbers in a row.</param>
    /// <param name="rows">Rows.</param>
    /// <param name="radius">How far the square goes to each side.</param>
    /// <param name="times">How often.</param>
    static void Blur(float[] field, int columns, int rows, int radius, int times)
    {
        var line = new float[Math.Max(columns, rows)];
        for (int n = 0; n < times; n++)
        {
            for (int y = 0; y < rows; y++) Smooth(y * columns, 1, columns);
            for (int x = 0; x < columns; x++) Smooth(x, columns, rows);
        }

        // A sum that moves along takes one number in and lets one go, so a wide square costs no more than a narrow one.
        void Smooth(int first, int step, int count)
        {
            for (int i = 0; i < count; i++) line[i] = field[first + i * step];
            double sum = line[0] * (radius + 1.0);
            for (int i = 1; i <= radius; i++) sum += line[Math.Min(i, count - 1)];
            for (int i = 0; i < count; i++)
            {
                field[first + i * step] = (float)(sum / (2 * radius + 1));
                sum += line[Math.Min(i + radius + 1, count - 1)] - line[Math.Max(i - radius, 0)];
            }
        }
    }
}
