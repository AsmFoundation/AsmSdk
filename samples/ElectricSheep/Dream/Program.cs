using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.Intrinsics.X86;
using Dream;

// Does C# dream of electric sheep? C# invents the mirrors and develops the film, assembly does the jumping.
//
//   dotnet run -c Release                          a flock: 35 dreams on one sheet, flock.bmp, and their numbers
//   dotnet run -c Release -- 24                    dream number 24, large: sheep-24.bmp, and its film before it is developed: film-24.bmp
//   dotnet run -c Release -- 24 slowly             the same dream after a thousand jumps, ten thousand and so on: slowly-24.bmp
//   dotnet run -c Release -- 24 41                 their lambs, on the way from one sheep to the other: lambs-24-41.bmp
//   dotnet run -c Release -- check                 the three versions of the jumps, compared cell for cell
//   dotnet run -c Release -- race 61 4             the three versions, timed on dream 61 and four cores (then: rounds, width, height)
const int Width = 1400, Height = 800;
// Numbers look the same in every country, and the lines of a race keep their commas for the columns.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string what = args.Length > 0 ? args[0] : "flock";
// Without these instructions the processor would stop the program at the first jump, and on ARM there is no library to call.
if (!Avx2.IsSupported || !Fma.IsSupported) Refuse("The sheep need an x64 processor with AVX2 and FMA.");
else if (what == "flock") Flock(Number(1, 1), 7, 5);
else if (what == "check") Check();
else if (what == "race") Race(Number(1, 61), Number(2, 1), 470_000_000, Number(3, 9), Number(4, Width), Number(5, Height));
else if (!int.TryParse(what, out int number)) Refuse($"'{what}' is no number of a dream. Try one such as 61; README.md has all the commands.");
else if (args.Length == 1) Portrait(number);
else if (args[1] == "slowly") Slowly(number, 3, 2);
else if (int.TryParse(args[1], out int father)) Lambs(number, father, 4, 2);
else Refuse($"'{args[1]}' is no number of a dream. Two numbers such as 61 45 have lambs.");

/// <summary>Says in one line why the program does nothing, and lets it end with an error.</summary>
/// <param name="why">The line.</param>
static void Refuse(string why)
{
    Console.Error.WriteLine(why);
    Environment.ExitCode = 1;
}

/// <summary>One of the command line's numbers.</summary>
/// <param name="at">Which argument.</param>
/// <param name="otherwise">What it is when it was left out.</param>
/// <returns>The number.</returns>
/// <exception cref="FormatException">The argument is no number.</exception>
int Number(int at, int otherwise) => args.Length > at ? int.Parse(args[at]) : otherwise;

/// <summary>Draws dreams in the order of their numbers until the sheet is full, and says what became of the others.</summary>
/// <param name="first">The first number.</param>
/// <param name="columns">Pictures side by side.</param>
/// <param name="rows">Rows of them.</param>
static void Flock(int first, int columns, int rows)
{
    const int W = 280, H = 160;
    var sheet = new Vector3[W * columns * H * rows];
    var thrown = new Dictionary<string, int>();
    int kept = 0;
    var clock = Stopwatch.StartNew();
    for (int number = first; kept < columns * rows; number++)
    {
        float[] dream = Dreamer.Invent(number);
        if (Dreamer.Frame(dream, W * 2, H * 2) is string why) { thrown[why] = thrown.GetValueOrDefault(why) + 1; continue; }
        Vector3[] picture = Darkroom.Halve(Darkroom.Develop(Expose(dream, W * 2, H * 2, 40_000_000), W * 2, H * 2, number), W * 2, H * 2);
        Hang(sheet, columns, kept, picture, W);
        Console.Write($"{number,6}{(++kept % columns == 0 ? "\n" : "")}");
    }
    Darkroom.Save("flock.bmp", sheet, W * columns);
    Console.WriteLine($"kept {kept}, thrown away {thrown.Values.Sum()}: {string.Join(", ", thrown.Select(t => $"{t.Value} {t.Key}"))}; {clock.Elapsed.TotalSeconds:F1} s");
}

/// <summary>Draws one dream large.</summary>
/// <param name="number">The dream.</param>
static void Portrait(int number)
{
    float[] dream = Dreamer.Invent(number);
    Console.WriteLine(Dreamer.Frame(dream, Width * 2, Height * 2) ?? "worth drawing");
    var clock = Stopwatch.StartNew();
    ulong[] film = Expose(dream, Width * 2, Height * 2, 2_000_000_000);
    Console.WriteLine($"2 billion jumps in {clock.Elapsed.TotalSeconds:F1} s");
    uint[] visits = [.. film.SkipLast(1).Select(cell => (uint)(cell >> 32)).Where(v => v > 0).Order()];
    Console.WriteLine($"{visits.Length:N0} of {film.Length - 1:N0} cells have light: the brightest was visited {visits[^1]:N0} times, the middle one {visits[visits.Length / 2]:N0} times, and {visits.Count(v => v == 1):N0} cells once");
    Darkroom.Save($"film-{number}.bmp", Darkroom.Halve(Darkroom.Look(film), Width * 2, Height * 2), Width);
    Darkroom.Save($"sheep-{number}.bmp", Darkroom.Halve(Darkroom.Develop(film, Width * 2, Height * 2, number), Width * 2, Height * 2), Width);
}

/// <summary>Shows how a sheep comes out of single grains of light: the same dream again and again, each time with ten times the jumps.</summary>
/// <param name="number">The dream.</param>
/// <param name="columns">Pictures side by side.</param>
/// <param name="rows">Rows of them.</param>
static void Slowly(int number, int columns, int rows)
{
    const int W = 466, H = 266;
    float[] dream = Dreamer.Invent(number);
    Dreamer.Frame(dream, W, H);
    var sheet = new Vector3[W * columns * H * rows];
    long jumps = 1000;
    for (int k = 0; k < columns * rows; k++, jumps *= 10)
        // The film is as small as the picture here, or a single grain would be too faint to see.
        Hang(sheet, columns, k, Darkroom.Develop(Expose(dream, W, H, jumps), W, H, number), W);
    Darkroom.Save($"slowly-{number}.bmp", sheet, W * columns);
}

/// <summary>Draws the way from one sheep to another: every number of the table moves in a straight line.</summary>
/// <param name="mother">The first dream.</param>
/// <param name="father">The last one.</param>
/// <param name="columns">Pictures side by side; the parents are the first and the last picture.</param>
/// <param name="rows">Rows of them.</param>
static void Lambs(int mother, int father, int columns, int rows)
{
    const int W = 350, H = 300;
    float[] from = Dreamer.Invent(mother), to = Dreamer.Invent(father);
    var sheet = new Vector3[W * columns * H * rows];
    for (int k = 0; k < columns * rows; k++)
    {
        float t = k / (columns * rows - 1f);
        float[] lamb = [.. from.Zip(to, (a, b) => a + (b - a) * t)];
        Dreamer.Frame(lamb, W * 2, H * 2);
        Hang(sheet, columns, k, Darkroom.Halve(Darkroom.Develop(Expose(lamb, W * 2, H * 2, 100_000_000), W * 2, H * 2, mother), W * 2, H * 2), W);
    }
    Darkroom.Save($"lambs-{mother}-{father}.bmp", sheet, W * columns);
}

/// <summary>Hangs a small picture on a sheet, in rows from the top left.</summary>
/// <param name="sheet">The sheet.</param>
/// <param name="columns">How many pictures fit side by side.</param>
/// <param name="at">The picture's place, counted from 0.</param>
/// <param name="picture">Its pixels.</param>
/// <param name="width">Its width.</param>
static void Hang(Vector3[] sheet, int columns, int at, Vector3[] picture, int width)
{
    int height = picture.Length / width;
    for (int y = 0; y < height; y++)
        Array.Copy(picture, y * width, sheet, (at / columns * height + y) * width * columns + at % columns * width, width);
}

/// <summary>Lets the points jump on every core, each core on a film of its own, and adds the films up.</summary>
/// <param name="dream">The mirrors and the camera.</param>
/// <param name="width">The film's width.</param>
/// <param name="height">The film's height.</param>
/// <param name="jumps">Jumps of all points together.</param>
/// <returns>The film: visits and colours of every cell, and the bin at the end.</returns>
static unsafe ulong[] Expose(float[] dream, int width, int height, long jumps)
{
    int cores = Math.Min(8, Environment.ProcessorCount);
    var films = new ulong[cores][];
    Parallel.For(0, cores, core =>
    {
        films[core] = new ulong[width * height + 1];
        fixed (float* mirrors = dream, points = Dreamer.Points(core + 1))
        fixed (ulong* film = films[core])
        {
            // The first jumps only bring the points to the flame, so their light is wiped away.
            Sheep.Flame.Jump(mirrors, points, film, width, height, 20);
            Array.Clear(films[core]);
            Sheep.Flame.Jump(mirrors, points, film, width, height, jumps / 8 / cores);
        }
    });
    for (int core = 1; core < cores; core++)
        for (int i = 0; i < films[0].Length; i++) films[0][i] += films[core][i];
    return films[0];
}

/// <summary>Compares the three versions of the jumps on a hundred dreams: every cell of the film and every point must be equal.</summary>
/// <exception cref="InvalidOperationException">Two versions disagree; the message says where.</exception>
static unsafe void Check()
{
    long cells = 0;
    for (int number = 1; number <= 100; number++)
    {
        int width = 200 + number % 7 * 2, height = 120 + number % 5 * 2;
        float[] dream = Dreamer.Invent(number);
        Dreamer.Frame(dream, width, height);
        var films = new[] { new ulong[width * height + 1], new ulong[width * height + 1], new ulong[width * height + 1] };
        var points = new[] { Dreamer.Points(number), Dreamer.Points(number), Dreamer.Points(number) };
        // Two calls: the second has to go on exactly where the first one stopped.
        foreach (int throws in new[] { 1 + number * 13, 4000 })
        {
            Rivals.Loop(dream, points[0], films[0], width, height, throws);
            Rivals.Simd(dream, points[1], films[1], width, height, throws);
            fixed (float* d = dream, p = points[2]) fixed (ulong* f = films[2]) Sheep.Flame.Jump(d, p, f, width, height, throws);
        }
        for (int v = 1; v < 3; v++)
        {
            if (!films[0].AsSpan().SequenceEqual(films[v])) throw new InvalidOperationException($"dream {number}: film {v} differs");
            for (int i = 0; i < 32; i++)
                if (BitConverter.SingleToInt32Bits(points[0][i]) != BitConverter.SingleToInt32Bits(points[v][i])) throw new InvalidOperationException($"dream {number}: point {i} of version {v} differs");
        }
        cells += films[0].Length;
    }
    Console.WriteLine($"equal: 3 versions, 100 dreams, {cells:N0} cells and every point");
}

/// <summary>Times the versions in turns on the same dream and film size, and prints one line a round.</summary>
/// <param name="number">The dream.</param>
/// <param name="cores">Threads, each with a film of its own.</param>
/// <param name="jumps">Jumps of all points together, rounded down to what the cores can share evenly.</param>
/// <param name="rounds">Rounds after the warm-up.</param>
/// <param name="width">The film's width.</param>
/// <param name="height">The film's height.</param>
static unsafe void Race(int number, int cores, long jumps, int rounds, int width, int height)
{
    float[] dream = Dreamer.Invent(number);
    Dreamer.Frame(dream, width, height);
    long Jumps = jumps / 8 / cores * 8 * cores;
    float[] warm = Dreamer.Points(7);
    var small = new ulong[64 * 64 + 1];
    string[] names = ["loop", "simd", "asm"];
    // .NET compiles a method again once it has been called often, and only then knows how it is used: three batches of short calls,
    // each with a pause for the compiler's own thread, so that the C# versions are timed at their best.
    for (int batch = 0; batch < 3; batch++, Thread.Sleep(700))
        for (int call = 0; call < 200; call++)
        {
            Rivals.Loop(dream, warm, small, 64, 64, 300);
            Rivals.Simd(dream, warm, small, 64, 64, 300);
        }
    Console.WriteLine($"{Jumps:N0} jumps of dream {number}, film {width} x {height}, {cores} core(s); seconds");
    Console.WriteLine("round," + string.Join(",", names));
    for (int round = 0; round <= rounds; round++)
    {
        var seconds = new double[names.Length];
        for (int turn = 0; turn < names.Length; turn++)
        {
            int which = (turn + round) % names.Length;                 // who goes first changes from round to round
            var films = Enumerable.Range(0, cores).Select(_ => new ulong[width * height + 1]).ToArray();
            float[][] points = [.. Enumerable.Range(1, cores).Select(core => Dreamer.Points(core))];
            foreach (ulong[] film in films) film.AsSpan().Fill(0);        // touched before the clock starts
            var clock = Stopwatch.StartNew();
            var threads = Enumerable.Range(0, cores).Select(core => new Thread(() =>
            {
                long throws = Jumps / 8 / cores;
                fixed (float* d = dream, p = points[core])
                fixed (ulong* f = films[core])
                    switch (names[which])
                    {
                        case "loop": Rivals.Loop(dream, points[core], films[core], width, height, throws); break;
                        case "simd": Rivals.Simd(dream, points[core], films[core], width, height, throws); break;
                        default: Sheep.Flame.Jump(d, p, f, width, height, throws); break;
                    }
            })).ToArray();
            foreach (Thread t in threads) t.Start();
            foreach (Thread t in threads) t.Join();
            seconds[which] = clock.Elapsed.TotalSeconds;
        }
        // Round 0 is .NET's warm-up: its compiler replaces a method's first version while it runs.
        if (round > 0) Console.WriteLine($"{round},{string.Join(",", seconds.Select(s => s.ToString("F3")))}");
    }
}
