using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static Dream.Dreamer;

namespace Dream;

/// <summary>
/// The same jumps as flame.asm, written twice in C#: as a plain loop and with .NET's SIMD types. All three do the same operations in
/// the same order, fused multiply-adds included, so their films must be equal cell for cell; the checks compare them.
/// </summary>
static unsafe class Rivals
{
    /// <summary>The path of a single point, without a film: what the camera is set from.</summary>
    /// <param name="dream">The mirrors.</param>
    /// <param name="jumps">How many places to return.</param>
    /// <returns>The places, after the first twenty jumps, which only bring the point to the flame.</returns>
    public static (float X, float Y)[] Walk(float[] dream, int jumps)
    {
        var places = new (float X, float Y)[jumps];
        float x = .3f, y = -.2f, colour = 0;
        uint die = 2463534242;
        fixed (float* d = dream)
            for (int n = -20; n < jumps; n++)
            {
                Bounce(d, ref x, ref y, ref colour, ref die);
                if (n >= 0) places[n] = (x, y);
            }
        return places;
    }

    /// <summary>One point's jump: throw the die, go to its mirror, come out somewhere else.</summary>
    /// <param name="d">The mirrors.</param>
    /// <param name="x">The point; replaced by where it lands.</param>
    /// <param name="y">The point; replaced by where it lands.</param>
    /// <param name="colour">Its colour, 0 to 255.</param>
    /// <param name="die">Its die, never zero.</param>
    static void Bounce(float* d, ref float x, ref float y, ref float colour, ref uint die)
    {
        die ^= die << 13;
        die ^= die >> 17;
        die ^= die << 5;
        float* m = d + (die & 7);
        float a = MathF.FusedMultiplyAdd(m[8], y, MathF.FusedMultiplyAdd(m[0], x, m[16]));
        float b = MathF.FusedMultiplyAdd(m[32], y, MathF.FusedMultiplyAdd(m[24], x, m[40]));
        float aa = a * a, bb = b * b, rr = aa + bb + 1e-9f, r = MathF.Sqrt(rr), over = 1 / rr;
        float straight = MathF.FusedMultiplyAdd(m[56], over, m[48]), shoe = m[64] * r * over, ab = a * b;
        x = MathF.FusedMultiplyAdd(shoe, aa - bb, straight * a);
        y = MathF.FusedMultiplyAdd(shoe, ab + ab, straight * b);
        colour = MathF.FusedMultiplyAdd(colour, m[72], m[80]);
    }

    /// <summary>The jumps as a plain C# loop: eight points, one after the other.</summary>
    /// <param name="dream">The mirrors and the camera.</param>
    /// <param name="points">Eight x, y, colours and dice; replaced by where they are at the end.</param>
    /// <param name="film">One cell a pixel and the bin; visits in the high half, colour in the low one.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="throws">How often all eight dice are thrown.</param>
    public static void Loop(float[] dream, float[] points, ulong[] film, int width, int height, long throws)
    {
        fixed (float* d = dream, p = points)
        fixed (ulong* f = film)
        {
            float zoom = d[(int)Row.Zoom * 8], left = d[(int)Row.Left * 8], top = d[(int)Row.Top * 8];
            uint* dice = (uint*)(p + 24);
            for (long n = 0; n < throws; n++)
                for (int i = 0; i < 8; i++)
                {
                    Bounce(d, ref p[i], ref p[8 + i], ref p[16 + i], ref dice[i]);
                    float column = MathF.FusedMultiplyAdd(zoom, p[i], left), row = MathF.FusedMultiplyAdd(zoom, p[8 + i], top);
                    // The same edges as rounding to the nearest pixel, for the even sizes used here.
                    int cell = column >= -.5f && column < width - .5f && row >= -.5f && row < height - .5f
                        ? (int)MathF.Round(row) * width + (int)MathF.Round(column) : width * height;
                    f[cell] += (1UL << 32) + (uint)MathF.Round(p[16 + i]);
                }
        }
    }

    /// <summary>The jumps with .NET's SIMD types: eight points at once, instruction for instruction what flame.asm does.</summary>
    /// <param name="dream">As in <see cref="Loop"/>.</param>
    /// <param name="points">As in <see cref="Loop"/>.</param>
    /// <param name="film">As in <see cref="Loop"/>.</param>
    /// <param name="width">As in <see cref="Loop"/>.</param>
    /// <param name="height">As in <see cref="Loop"/>.</param>
    /// <param name="throws">As in <see cref="Loop"/>.</param>
    /// <exception cref="PlatformNotSupportedException">The processor has no AVX2 or no fused multiply-add.</exception>
    public static void Simd(float[] dream, float[] points, ulong[] film, int width, int height, long throws)
    {
        fixed (float* d = dream, p = points)
        fixed (ulong* f = film)
        {
            var x = Vector256.Load(p);
            var y = Vector256.Load(p + 8);
            var colour = Vector256.Load(p + 16);
            var dice = Vector256.Load((uint*)(p + 24));
            var wide = Vector256.Create(width);
            var bin = Vector256.Create(width * height);
            var lastColumn = Vector256.Create((uint)width - 1);
            var lastRow = Vector256.Create((uint)height - 1);
            var tiny = Vector256.Create(1e-9f);
            uint* cells = stackalloc uint[8], tones = stackalloc uint[8];
            for (long n = 0; n < throws; n++)
            {
                dice ^= dice << 13;
                dice ^= dice >>> 17;
                dice ^= dice << 5;
                var face = dice.AsInt32();
                var a = Fma.MultiplyAdd(Pick(d, 1, face), y, Fma.MultiplyAdd(Pick(d, 0, face), x, Pick(d, 2, face)));
                var b = Fma.MultiplyAdd(Pick(d, 4, face), y, Fma.MultiplyAdd(Pick(d, 3, face), x, Pick(d, 5, face)));
                Vector256<float> aa = a * a, bb = b * b, rr = aa + bb + tiny;
                var r = Vector256.Sqrt(rr);
                var over = Vector256<float>.One / rr;
                var straight = Fma.MultiplyAdd(Pick(d, 7, face), over, Pick(d, 6, face));
                var shoe = Pick(d, 8, face) * r * over;
                var ab = a * b;
                x = Fma.MultiplyAdd(shoe, aa - bb, straight * a);
                y = Fma.MultiplyAdd(shoe, ab + ab, straight * b);
                colour = Fma.MultiplyAdd(colour, Pick(d, 9, face), Pick(d, 10, face));

                var column = Avx.ConvertToVector256Int32(Fma.MultiplyAdd(Vector256.Load(d + 88), x, Vector256.Load(d + 96)));
                var row = Avx.ConvertToVector256Int32(Fma.MultiplyAdd(Vector256.Load(d + 88), y, Vector256.Load(d + 104)));
                var inside = Vector256.Equals(Vector256.Min(column.AsUInt32(), lastColumn), column.AsUInt32())
                           & Vector256.Equals(Vector256.Min(row.AsUInt32(), lastRow), row.AsUInt32());
                Vector256.ConditionalSelect(inside.AsInt32(), row * wide + column, bin).AsUInt32().Store(cells);
                Avx.ConvertToVector256Int32(colour).AsUInt32().Store(tones);
                f[cells[0]] += (1UL << 32) + tones[0]; f[cells[1]] += (1UL << 32) + tones[1];
                f[cells[2]] += (1UL << 32) + tones[2]; f[cells[3]] += (1UL << 32) + tones[3];
                f[cells[4]] += (1UL << 32) + tones[4]; f[cells[5]] += (1UL << 32) + tones[5];
                f[cells[6]] += (1UL << 32) + tones[6]; f[cells[7]] += (1UL << 32) + tones[7];
            }
            x.Store(p); y.Store(p + 8); colour.Store(p + 16); dice.Store((uint*)(p + 24));
        }
    }

    /// <summary>Eight numbers of a row, each the one on the face its point has thrown.</summary>
    /// <param name="d">The table.</param>
    /// <param name="row">The row.</param>
    /// <param name="face">The dice; only their lowest three bits count.</param>
    /// <returns>The eight numbers.</returns>
    static Vector256<float> Pick(float* d, int row, Vector256<int> face) => Avx2.PermuteVar8x32(Vector256.Load(d + row * 8), face);
}
