#:project Orbit/Orbit.asmproj
#:property AllowUnsafeBlocks=true

// silk.cs - draws a billion points with an assembly engine, from one C# file.
//
//   dotnet run silk.cs                                  silk.png, 1920 x 1080, a billion points
//   dotnet run silk.cs -- veil 4000 3840                another look, four billion points, in 4K
//   dotnet run silk.cs -- 1.5,-1.8,1.6,0.9 1000 1920    a shape of your own: four numbers from -3 to 3
//
// The first line above is all it takes to call assembly from a script: `dotnet run` builds
// Orbit.asmproj, and its function is there as Orbit.Orbit.OrbitRun.
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.Intrinsics.X86;

const int Walks = 8;                                    // a fixed number, so every machine draws the same picture
var looks = new Dictionary<string, (float[] Shape, int[] Inks)>
{
    ["silk"] = ([-2.04f, 1.57f, 1.07f, 0.39f], [0x04100f, 0x0a4a45, 0x1fae94, 0x9ff5c9, 0xffffff]),
    ["veil"] = ([1.98f, 1.95f, 1.55f, -0.41f], [0x05060f, 0x2a2f7a, 0x8a5bd6, 0xf7b3c8, 0xfffbe9]),
    ["ember"] = ([1.7f, 1.7f, 0.6f, 1.2f], [0x0b0504, 0x5a1a0e, 0xd2571c, 0xffc065, 0xfffdf0]),
    ["reef"] = ([-1.8f, -2.0f, -0.5f, -0.9f], [0x020b16, 0x08415c, 0x18a0a0, 0xb6f0c0, 0xffffff]),
};
string name = args.ElementAtOrDefault(0) ?? "silk";
long points = long.Parse(args.ElementAtOrDefault(1) ?? "1000") * 1_000_000;
int width = int.Parse(args.ElementAtOrDefault(2) ?? "1920"), height = width * 9 / 16;
if (!looks.TryGetValue(name, out var look))
{
    look = ([.. name.Split(',').Select(n => float.Parse(n, CultureInfo.InvariantCulture))], looks["silk"].Inks);
    name = "own";
}

if (!Avx2.IsSupported || !Fma.IsSupported)
{
    Console.Error.WriteLine("silk: the engine needs a processor with AVX2 and FMA, and an x64 .NET");
    return 1;
}

// A short walk in C# finds the shape's edges, so that it fills the picture. A tall one lies down.
float[] s = look.Shape;
(double Low, double High) h = (9, -9), v = (9, -9);
for ((int i, double x, double y) = (0, 0.1, 0.1); i < 400_000; i++)
{
    (x, y) = (Math.Sin(s[0] * y) + s[2] * Math.Cos(s[0] * x), Math.Sin(s[1] * x) + s[3] * Math.Cos(s[1] * y));
    if (i < 100) continue;                              // it starts beside the shape and falls onto it
    h = (Math.Min(h.Low, x), Math.Max(h.High, x));
    v = (Math.Min(v.Low, y), Math.Max(v.High, y));
}

if (v.High - v.Low > h.High - h.Low) (s, h, v) = ([s[1], s[0], s[3], s[2]], v, h);
double scale = 0.92 * Math.Min(width / (h.High - h.Low), height / (v.High - v.Low));
float[] shape = [.. s, (float)scale, (float)((width - scale * (h.Low + h.High)) / 2), (float)((height - scale * (v.Low + v.High)) / 2)];

// The engine: eight walks of eight points each, on as many cores as there are up to eight.
var counts = new uint[Walks][];
var watch = Stopwatch.StartNew();
Parallel.For(0, Walks, walk =>
{
    var density = counts[walk] = new uint[width * height];
    var random = new Random(walk + 1);
    float[] start = [.. Enumerable.Range(0, 16).Select(_ => random.NextSingle() - 0.5f)];
    unsafe
    {
        fixed (uint* d = density)
        fixed (float* form = shape, p = start)
        {
            Orbit.Orbit.OrbitRun(d, form, p, (ulong)Math.Max(points / Walks / 8, 1), width, height);
        }
    }
});
double seconds = watch.Elapsed.TotalSeconds;

// How often a pixel was hit becomes light: a logarithm, or a few bright lines would drown the rest.
uint[] total = counts[0];
foreach (uint[] other in counts.Skip(1)) for (int i = 0; i < total.Length; i++) total[i] += other[i];
double mean = total.Average(c => (double)c);
var rows = new byte[height * (1 + 3 * width)];          // PNG's layout: a zero, then the row's pixels
Parallel.For(0, height, y =>
{
    for (int x = 0, o = y * (1 + 3 * width) + 1; x < width; x++)
    {
        double light = Math.Log(1 + 2.2 * total[y * width + x] / mean) / Math.Log(1 + 2.2 * 70);
        light = Math.Clamp(Math.Pow(light, 1.15), 0, 1) * (look.Inks.Length - 1);
        int ink = Math.Min((int)light, look.Inks.Length - 2);
        for (int shift = 16; shift >= 0; shift -= 8)
        {
            int from = look.Inks[ink] >> shift & 255, to = look.Inks[ink + 1] >> shift & 255;
            rows[o++] = (byte)(from + (to - from) * (light - ink));
        }
    }
});
WritePng($"{name}.png", rows, width, height);
Console.WriteLine($"{name}.png: {width} x {height}, {points / 1e9:0.##} billion points in {seconds:0.00} s, {points / seconds / 1e6:N0} million a second");
return 0;

// The smallest PNG writer that every viewer reads: three chunks, each with its length, name and checksum.
static void WritePng(string path, byte[] rows, int width, int height)
{
    using var packed = new MemoryStream();
    using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(rows);
    using FileStream file = File.Create(path);
    file.Write([0x89, .. "PNG\r\n\u001a\n"u8]);
    Chunk("IHDR"u8, [.. Big(width), .. Big(height), 8, 2, 0, 0, 0]);
    Chunk("IDAT"u8, packed.ToArray());
    Chunk("IEND"u8, []);

    void Chunk(ReadOnlySpan<byte> type, byte[] data)
    {
        byte[] body = [.. type, .. data];
        uint crc = uint.MaxValue;
        foreach (byte b in body)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = crc >> 1 ^ ((crc & 1) != 0 ? 0xEDB88320 : 0);
        }

        file.Write([.. Big(data.Length), .. body, .. Big((int)~crc)]);
    }

    static byte[] Big(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
}
