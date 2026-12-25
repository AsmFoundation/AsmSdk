// generate.cs - turns instructions.txt into WebAssembly: two functions an instruction, each a loop.
//
//   dotnet run --file generate.cs -- instructions.txt loops.inc
//
// CyclesPage.asmproj runs it before the assembler, and again only when the list or this file changes. ../Probes has the
// same for the processor's own instructions.
using System.Text;

if (args is not [string list, string output])
{
    Console.Error.WriteLine("usage: generate.cs <instructions.txt> <the file to write>");
    return 2;
}

// Long enough that the loop's own instructions disappear in the time, and short enough for the first-level cache.
const int Chained = 32, Rounds = 6;
var text = new StringBuilder($"// loops.inc - written by generate.cs from {Path.GetFileName(list)}; edits here are lost at the next build.\n");
int number = 0, count = 0;
foreach (string line in File.ReadLines(list))
{
    number++;
    if (line.Trim() is "" || line.StartsWith('#')) continue;
    string[] part = line.Split('|', StringSplitOptions.TrimEntries);
    if (part is not [string name, "i32" or "i64" or "f64" or "v128", "k" or "other" or ""])
    {
        // MSBuild reads this form: the build stops with the line's place, as for a C# error.
        Console.Error.WriteLine($"{Path.GetFullPath(list)}({number}): error PROBE001: a line is instruction | i32, i64, f64 or v128 | k, other or nothing");
        return 1;
    }

    // One value that goes through every copy, or two that go through it by turns. And then several, so that none waits
    // for another. A processor starts at most two vector instructions a cycle and finishes them after four, so ten are
    // enough; whole numbers have fewer registers, and are quicker.
    Function($"chained.{name}", part[1], values: part[2] == "other" ? 2 : 1, copies: Chained, name, part[2]);
    int values = part[1][0] == 'i' ? 8 : 10;
    Function($"alone.{name}", part[1], values, copies: values * Rounds, name, part[2]);
    count++;
}

File.WriteAllText(output, text.ToString());
Console.WriteLine($"generate.cs: {count} instructions became {text.Length:N0} bytes of WebAssembly");
return 0;

// One function: (times around) -> a number that depends on every result, so that a compiler cannot leave any out.
// Local 0 counts, local 1 is k, and the values are the ones after it. All begin as numbers from memory: a compiler
// would do something quicker with a number that it knows. "other" is the value whose turn comes next. With two values
// it is the result of the copy before, and with eight one that has been ready for a while.
void Function(string symbol, string type, int values, int copies, string instruction, string second)
{
    (string load, int stride, string toNumber) = type switch
    {
        "i32" => ("i32.load", 4, ""),
        "i64" => ("i64.load", 8, "i32.wrap_i64"),
        "f64" => ("f64.load", 8, "i32.trunc_sat_f64_s"),
        _ => ("v128.load", 16, "i32x4.extract_lane 0"),
    };
    text.Append($"\nFUNCTION {symbol}, (i32) -> (i32)\n    .local {string.Join(", ", Enumerable.Repeat(type, values + 1))}\n");
    for (int i = 0; i <= values; i++) text.Append($"    ADDRESS {(i == 0 ? "k_" : "start_")}{type}\n    {load} {(i == 0 ? 0 : (i - 1) * stride)}\n    local.set {i + 1}\n");
    text.Append("    loop\n");
    for (int i = 0; i < copies; i++)
    {
        int value = 2 + i % values, with = second == "k" ? 1 : 2 + (i + 1) % values;
        text.Append($"        local.get {value}\n{(second == "" ? "" : $"        local.get {with}\n")}        {instruction}\n        local.set {value}\n");
    }

    text.Append("        local.get 0\n        i32.const -1\n        i32.add\n        local.tee 0\n        br_if 0\n    end_loop\n");
    for (int i = 0; i < values; i++) text.Append($"    local.get {i + 2}\n{(toNumber == "" ? "" : $"    {toNumber}\n")}{(i == 0 ? "" : "    i32.xor\n")}");
    text.Append($"ENDFUNCTION {symbol}\n");
}
