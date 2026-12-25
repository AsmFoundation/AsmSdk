// TraceCheck - holds the tracer of samples/Tracer against a second opinion.
//
// The routine it records uses nine kinds of vector instruction. Each is written down below in C#, as the
// processor's manual describes it. So the registers after every instruction can be worked out from the ones
// before it, and the tracer has to have seen exactly those. Prints one line and exits 0 when it did.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Samples.Tracing;

int[] numbers = [391, 827, 104, 655, 512, 230, 968, 47, 743, 318, 86, 599, 902, 175, 460, 281];
int compared = 0, ran = 0;
foreach (string library in (string[])["sort", "slip"])
{
    Recording recording = Trace.Of(library, "sort16", numbers).Recording;
    var saved = new Dictionary<string, int[]>();            // what the function put on the stack, by the operand's text
    for (int step = 0; step < recording.Length; step++, ran++)
    {
        int[] expected = Next(recording, step, saved), seen = State(recording, step + 1);
        for (int i = 0; i < expected.Length; i++, compared++)
        {
            if (expected[i] == seen[i]) continue;
            Console.Error.WriteLine($"FAILED: {library}, after instruction {step + 1}, {recording.Text(step)}: value {i} is {expected[i]}, and the tracer says {seen[i]}");
            return 1;
        }
    }
}

// The routine itself: a network of comparisons sorts everything when it sorts every pattern of zeros and ones.
nint address = NativeLibrary.GetExport(NativeLibrary.Load("sort", typeof(Trace).Assembly, null), "sort16");
var random = new Random(16);
for (int i = 0; i < (1 << 16) + 20_000; i++)
{
    int[] given = [.. Enumerable.Range(0, 16).Select(bit => i < 1 << 16 ? i >> bit & 1 : random.Next(int.MinValue, int.MaxValue))], sorted = [.. given.Order()];
    unsafe
    {
        fixed (int* p = given) ((delegate* unmanaged<int*, void>)address)(p);
    }

    if (given.SequenceEqual(sorted)) continue;
    Console.Error.WriteLine($"FAILED: input {i} came back as {string.Join(' ', given)}");
    return 1;
}

// With too little room for records the function still runs to its end, and the caller hears about it.
int[] memory = [.. numbers];
try
{
    _ = new Recording(address, memory, most: 10);
    Console.Error.WriteLine("FAILED: ten records were enough for 136 instructions");
    return 1;
}
catch (InvalidOperationException) when (memory.SequenceEqual(numbers.Order()))
{
}

// And afterwards nothing is left behind: .NET gets its own exceptions again.
try
{
    Console.WriteLine(((string?)null)!.Length);
    return 1;
}
catch (NullReferenceException)
{
}

Console.WriteLine($"{ran} instructions, {compared:N0} values right");
return 0;

// The sixteen registers of four numbers each, then the numbers in memory, just before an instruction.
static int[] State(Recording recording, int step) => [.. recording.Places().OrderBy(place => place.Register < 0).Select(place => recording.Value(step, place))];

// What an instruction makes of that state.
static int[] Next(Recording recording, int step, Dictionary<string, int[]> saved)
{
    int[] state = State(recording, step);
    string text = recording.Text(step);
    Match m = Regex.Match(text, @"^(?<name>\w+) (?<to>[^,]+)(, (?<from>[^,]+)(, (?<order>[0-9A-F]+)h)?)?$");
    string name = m.Groups["name"].Value, to = m.Groups["to"].Value, from = m.Groups["from"].Value;
    if (to == "rsp" || text == "ret") return state;         // the stack pointer moves, and no vector register with it

    int[] a = Read(to), b = Read(from);
    int order = m.Groups["order"].Success ? int.Parse(m.Groups["order"].Value, NumberStyles.HexNumber) : 0;
    int[] result = name switch
    {
        "movdqa" or "movdqu" => b,
        "pminsd" => [.. a.Zip(b, Math.Min)],
        "pmaxsd" => [.. a.Zip(b, Math.Max)],
        "punpckldq" => [a[0], b[0], a[1], b[1]],
        "punpckhdq" => [a[2], b[2], a[3], b[3]],
        "punpcklqdq" => [a[0], a[1], b[0], b[1]],
        "punpckhqdq" => [a[2], a[3], b[2], b[3]],
        "pshufd" => [.. Enumerable.Range(0, 4).Select(lane => b[order >> 2 * lane & 3])],
        _ => throw new NotSupportedException($"the routine has an instruction that this check does not know: {text}"),
    };
    if (to.StartsWith("[rsp", StringComparison.Ordinal)) saved[to] = result;
    else result.CopyTo(state, At(to));
    return state;

    // Where an operand's four numbers are in the state: a register, or a row of the function's sixteen numbers.
    int At(string operand)
    {
        if (operand.StartsWith("xmm", StringComparison.Ordinal)) return 4 * int.Parse(operand.AsSpan(3), CultureInfo.InvariantCulture);
        Match place = Regex.Match(operand, @"^\[(rcx|rdi)(\+(?<offset>[0-9A-F]+)h)?\]$");
        if (!place.Success) throw new NotSupportedException($"an operand that this check does not know: {operand}");
        return 64 + (place.Groups["offset"].Success ? int.Parse(place.Groups["offset"].Value, NumberStyles.HexNumber) / 4 : 0);
    }

    int[] Read(string operand) => operand.StartsWith("[rsp", StringComparison.Ordinal) ? saved.GetValueOrDefault(operand, new int[4]) : state[At(operand)..(At(operand) + 4)];
}
