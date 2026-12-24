// OrbitCheck - orbit_run, eight points an instruction, against the same steps one point at a time.
//
// The reference below follows orbit.asm operation by operation in 32-bit floats. IEEE 754 says how
// each of them rounds, so the two must agree in every bit: in every pixel's count and in where the
// walks end. Prints one line and exits 0 when they do; 3 when this processor lacks AVX2 or FMA.
using System.Runtime.Intrinsics.X86;

if (!Avx2.IsSupported || !Fma.IsSupported)
{
    Console.Error.WriteLine("orbit_run needs a processor with AVX2 and FMA, and an x64 .NET");
    return 3;
}

const ulong Steps = 20_000;
var random = new Random(7);
long landed = 0, missed = 0;
var pictures = new List<(float[] Shape, int Width, int Height)>
{
    ([-2.04f, 1.57f, 1.07f, 0.39f, 100, 240, 135], 480, 270),       // silk's own shapes
    ([1.98f, 1.95f, 1.55f, -0.41f, 100, 240, 135], 480, 270),
    ([1.7f, 1.7f, 0.6f, 1.2f, 100, 240, 135], 480, 270),
    ([-1.8f, -2.0f, -0.5f, -0.9f, 100, 240, 135], 480, 270),
    ([1.5f, -1.8f, 1.6f, 0.9f, 60, 40, 30], 80, 60),                // and one that leaves the picture on every side
};
for (int i = 0; i < 12; i++)
{
    float[] shape = [.. Enumerable.Range(0, 4).Select(_ => random.NextSingle() * 6 - 3), random.Next(20, 200), random.Next(0, 300), random.Next(0, 200)];
    pictures.Add((shape, random.Next(1, 300), random.Next(1, 200)));
}

foreach ((float[] shape, int width, int height) in pictures)
{
    float[] start = [.. Enumerable.Range(0, 16).Select(_ => random.NextSingle() - 0.5f)], fast = [.. start], slow = [.. start];
    // Counted on top of what is there already, which is the contract, and with guards around it.
    uint[] fastCounts = [.. Enumerable.Range(0, width * height + 16).Select(n => (uint)n)], slowCounts = [.. fastCounts];
    unsafe
    {
        fixed (uint* counts = fastCounts)
        fixed (float* form = shape, points = fast)
        {
            Orbit.Orbit.OrbitRun(counts + 8, form, points, Steps, width, height);
        }
    }

    Reference(slowCounts, shape, slow, width, height);
    string name = $"{string.Join(" ", shape)} in {width} x {height}";
    if (!fast.Select(BitConverter.SingleToUInt32Bits).SequenceEqual(slow.Select(BitConverter.SingleToUInt32Bits)))
    {
        Console.Error.WriteLine($"FAILED: {name}: the walks end elsewhere");
        return 1;
    }

    for (int n = 0; n < fastCounts.Length; n++)
    {
        if (fastCounts[n] == slowCounts[n]) continue;
        Console.Error.WriteLine($"FAILED: {name}: counter {n - 8} is {fastCounts[n]}, not {slowCounts[n]}");
        return 1;
    }
}

Console.WriteLine($"{pictures.Count} pictures, {landed:N0} landings counted and {missed:N0} outside: every counter and every last bit the same");
return 0;

// orbit_run in C#: the same operations in the same order, for one point after another.
void Reference(uint[] counts, float[] shape, float[] points, int width, int height)
{
    uint[] seeds = [0x9e3779b9, 0x3c6ef372, 0xdaa66d2b, 0x78dde6e4, 0x1715609d, 0xb54cda56, 0x5384540f, 0xf1bbcdc8];
    (float a, float b, float c, float d, float scale, float across, float down) = (shape[0], shape[1], shape[2], shape[3], shape[4], shape[5], shape[6]);
    for (int lane = 0; lane < 8; lane++)
    {
        float x = points[lane], y = points[lane + 8];
        uint state = BitConverter.SingleToUInt32Bits(x) ^ seeds[lane];
        for (ulong step = 0; step < Steps; step++)
        {
            float nextX = MathF.FusedMultiplyAdd(Cosine(Turn(x * a)), c, Sine(Turn(y * a)));
            float nextY = MathF.FusedMultiplyAdd(Cosine(Turn(y * b)), d, Sine(Turn(x * b)));
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            float nudge = BitConverter.UInt32BitsToSingle(state >> 9 | 0x3f800000) - 1.5f;
            x = MathF.FusedMultiplyAdd(nudge, 1f / (1 << 18), nextX);
            y = nextY;
            int column = Whole(MathF.FusedMultiplyAdd(x, scale, across)), row = Whole(MathF.FusedMultiplyAdd(y, scale, down));
            if ((uint)column < (uint)width && (uint)row < (uint)height)
            {
                counts[8 + row * width + column]++;
                landed++;
            }
            else
            {
                missed++;
            }
        }

        (points[lane], points[lane + 8]) = (x, y);
    }
}

static float Turn(float angle)
{
    float t = angle * 0.15915494309189535f;
    return t - MathF.Round(t, MidpointRounding.ToEven);
}

static float Sine(float t)
{
    float size = MathF.Abs(t);
    size = Math.Min(size, 0.5f - size);
    float square = size * size, sum = 42.058693945f;
    sum = MathF.FusedMultiplyAdd(sum, square, -76.705859753f);
    sum = MathF.FusedMultiplyAdd(sum, square, 81.605249276f);
    sum = MathF.FusedMultiplyAdd(sum, square, -41.341702240f);
    sum = MathF.FusedMultiplyAdd(sum, square, 6.283185307f);
    return BitConverter.UInt32BitsToSingle(BitConverter.SingleToUInt32Bits(size * sum) ^ BitConverter.SingleToUInt32Bits(t) & 0x80000000);
}

static float Cosine(float t)
{
    t += 0.25f;
    return Sine(t - MathF.Round(t, MidpointRounding.ToEven));
}

// cvttps2dq: toward zero, and the smallest number for what does not fit.
static int Whole(float value) => value is > -2147483648f and < 2147483648f ? (int)value : int.MinValue;
