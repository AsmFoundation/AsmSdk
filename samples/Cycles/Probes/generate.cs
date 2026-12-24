// generate.cs - turns instructions.txt into assembly: two loops an instruction.
//
//   dotnet run --file generate.cs -- instructions.txt loops.inc
//
// Probes.asmproj runs it before the assembler, and again only when the list or this file changes.
using System.Text;

if (args is not [string list, string output])
{
    Console.Error.WriteLine("usage: generate.cs <instructions.txt> <the file to write>");
    return 2;
}

// Long enough that the loop's own two instructions disappear in the count, and short enough to
// stay in the first-level instruction cache.
const int Chained = 32, Alone = 60;
string[] general = ["rax", "rdx", "r8", "r9", "r10", "r11"];

var text = new StringBuilder($"; loops.inc - written by generate.cs from {Path.GetFileName(list)}; edits here are lost at the next build.\n%define CHAINED {Chained}\n%define ALONE {Alone}\nsection .text\n");
var names = new List<string>();
int number = 0;
foreach (string line in File.ReadLines(list))
{
    number++;
    if (line.Trim() is "" || line.StartsWith('#')) continue;
    string[] part = line.Split('|', StringSplitOptions.TrimEntries);
    if (part.Length != 3)
    {
        // MSBuild reads this form: the build stops with the line's place, as for a C# error.
        Console.Error.WriteLine($"{Path.GetFullPath(list)}({number}): error PROBE001: a line is name | chained | on its own");
        return 1;
    }

    Loop($"chained_{names.Count}", Chained, _ => part[1]);
    Loop($"alone_{names.Count}", Alone, i => part[2].Replace("{r}", general[i % general.Length]).Replace("{x}", $"xmm{i % 12}").Replace("{y}", $"ymm{i % 12}"));
    names.Add(part[0]);
}

text.Append("section .rodata\nprobe_names:\n");
foreach (string name in names) text.Append($"    db `{name}`, 0\n");

// Distances instead of addresses, which a library could only hold with help from the loader.
text.Append("align 4\nprobe_loops:\n");
for (int i = 0; i < names.Count; i++) text.Append($"    dd chained_{i} - probe_loops, alone_{i} - probe_loops\n");
text.Append($"probe_total equ {names.Count}\n");
File.WriteAllText(output, text.ToString());
Console.WriteLine($"generate.cs: {names.Count} instructions became {text.Length:N0} bytes of assembly");
return 0;

// One loop: the same form over and over, rcx times around.
void Loop(string label, int copies, Func<int, string> form)
{
    text.Append($"align 32\n{label}:\n");
    for (int i = 0; i < copies; i++)
        foreach (string instruction in form(i).Split('/')) text.Append($"    {instruction.Trim()}\n");
    text.Append($"    dec rcx\n    jnz {label}\n    ret\n");
}
