// cycles - what each instruction costs on this processor, in core clock cycles.
//
//   dotnet run --project samples/Cycles/App             on the third logical processor
//   dotnet run --project samples/Cycles/App -- 16       on another one: an efficiency core, say
//
// To time another instruction, add a line to samples/Cycles/Probes/instructions.txt and run again:
// the build writes the assembly for it.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;

if (!(Avx2.IsSupported && Fma.IsSupported && Bmi2.X64.IsSupported && Aes.IsSupported && Pclmulqdq.IsSupported && Sse42.IsSupported && Popcnt.IsSupported))
{
    Console.Error.WriteLine("cycles: needs an x64 processor with AVX2, FMA, BMI2 and AES (2013 or later), and an x64 .NET");
    return 1;
}

int cpu = args.Length > 0 ? int.Parse(args[0]) : Math.Min(2, Environment.ProcessorCount - 1);
if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
{
    // One core for the whole run: cores differ, and moving between them would mix two answers.
    using Process self = Process.GetCurrentProcess();
    self.ProcessorAffinity = (nint)(1L << cpu);
}

// The first probe is the clock: each add waits for the one before it, which takes one cycle.
const int Clock = 0, Chained = 0, Alone = 1, ClockRounds = 400;
Probes.Probes.ProbeRun(Clock, Chained, 20_000_000);          // wakes the core up to its speed
string[] names = Names();

// A terminal that is wide enough gets a picture beside the numbers: four characters a cycle, up to 15.
const int Scale = 4, Longest = 15;
bool draw = !Console.IsOutputRedirected && Console.WindowWidth > 24 + 9 + 9 + 4 + Longest * Scale;
if (draw) Console.OutputEncoding = Encoding.UTF8;
Console.WriteLine($"{"instruction",-24}{"chained",9}{"alone",9}{(draw ? "   " + string.Concat(Enumerable.Range(0, 6).Select(n => $"{n * 3,-3 * Scale}")) : "")}");
for (int i = 0; i < names.Length; i++)
{
    double? chained = Measure(i, Chained), alone = Measure(i, Alone);
    Console.WriteLine($"{names[i],-24}{Show(chained),9}{Show(alone),9}{(draw ? "   " + Line(chained, alone) : "")}");
}

Console.WriteLine($"\nCore clock cycles each, on logical processor {cpu}.");
Console.WriteLine($"{(draw ? "\e[33m●\e[0m " : "")}chained: each waits for the result of the one before   {(draw ? "\e[32m●\e[0m " : "")}alone: none waits");
return 0;

static string Show(double? cycles) => cycles is { } c ? c.ToString(c < 100 ? "0.00" : "0") : "-";

/// <summary>One instruction's two costs as dots on a line: green alone, orange chained.</summary>
/// <param name="chained">The first number of its row.</param>
/// <param name="alone">The second.</param>
/// <returns>Text with the terminal's color sequences; empty when a number is missing.</returns>
/// <remarks>What the line has no room for is an arrow at its end.</remarks>
static string Line(double? chained, double? alone)
{
    if (chained is not { } far || alone is not { } near) return "";
    int from = Place(near), to = Place(far);
    if (from == Longest * Scale) return new string(' ', from) + "\e[33m▸\e[0m";
    string line = new string(' ', from) + "\e[32m●";
    return (to > from ? $"{line}\e[90m{new string('─', to - from - 1)}\e[33m{(to == Longest * Scale ? '▸' : '●')}" : line) + "\e[0m";

    static int Place(double cycles) => (int)Math.Round(Math.Min(cycles, Longest) * Scale);
}

/// <summary>
/// The cycles one instruction takes: the median of 41 short runs, each held against the clock
/// loop right before and right after it.
/// </summary>
/// <param name="probe">The instruction's place in the list.</param>
/// <param name="kind">0: chained, its latency. 1: alone, its share of a core that has only this to do.</param>
/// <returns>The cycles, or null when the machine was too busy to say.</returns>
/// <remarks>
/// A run counts only when the two clock readings agree within half a percent. If they do, the core's
/// speed held and nobody interrupted; if they do not, the reading is thrown away instead of
/// averaged in, because interruptions only ever make a time longer.
/// </remarks>
static double? Measure(int probe, int kind)
{
    ulong rounds = 32;
    while (Probes.Probes.ProbeRun(probe, kind, rounds) < 20_000) rounds *= 2;        // some microseconds
    double copies = (double)rounds * Probes.Probes.ProbeCopies(kind), clockCopies = (double)ClockRounds * Probes.Probes.ProbeCopies(Chained);
    var good = new List<double>();
    double before = Probes.Probes.ProbeRun(Clock, Chained, ClockRounds);
    for (int run = 0; run < 20_000 && good.Count < 41; run++)
    {
        double time = Probes.Probes.ProbeRun(probe, kind, rounds), after = Probes.Probes.ProbeRun(Clock, Chained, ClockRounds);
        if (Math.Abs(after - before) < before * 0.005) good.Add(time / copies / ((before + after) / 2 / clockCopies));
        before = after;
    }

    good.Sort();
    return good.Count < 11 ? null : good[good.Count / 2];
}

/// <summary>The instructions' names, from the table that generate.cs put into the library.</summary>
/// <returns>One name a probe, in the order of instructions.txt.</returns>
static unsafe string[] Names()
{
    var names = new string[Probes.Probes.ProbeCount()];
    byte* at = Probes.Probes.ProbeNameList();
    for (int i = 0; i < names.Length; i++)
    {
        names[i] = Marshal.PtrToStringUTF8((nint)at)!;
        at += Encoding.UTF8.GetByteCount(names[i]) + 1;
    }

    return names;
}
