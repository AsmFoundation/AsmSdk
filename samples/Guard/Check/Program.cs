// check - puts the functions of ../Suspects under the guard and prints what each one broke.
//
//   dotnet run --project samples/Guard/Check
//
// Every one of them counts a byte in a buffer and gets the count right, so an ordinary test passes them
// all. ../Guard.Tests says the same as unit tests.
using System.Runtime.InteropServices;
using Samples.Guarding;

if (args is [AbiGuard.Probe, string library, string function, .. string[] more])
{
    AbiGuard.RunProbe(library, function, [.. more.Select(ulong.Parse)]);
    return 0;
}

byte[] data = Suspects.Data();
uint expected = Suspects.Count(data);
int caught = 0;
IReadOnlyList<string> here = Suspects.Here();
foreach (string name in here)
{
    (uint plain, IReadOnlyList<string> broken) = Suspects.Examine(name, data);
    if (broken.Count > 0) caught++;
    Console.WriteLine($"{(broken.Count > 0 ? Color("CAUGHT", "1;32") : "ok    ")} {name,-28} counted {plain}{(plain == expected ? ", right" : ", WRONG")}");
    foreach (string rule in broken) Console.WriteLine($"         {Color(rule, "33")}");
}

Console.WriteLine($"{here.Count} functions with the right answer, {caught} with a mistake on {RuntimeInformation.RuntimeIdentifier}");
return 0;

/// <summary>Colors a text in a terminal and leaves it as it is in a file.</summary>
/// <param name="text">The text.</param>
/// <param name="code">What stands between <c>\e[</c> and <c>m</c>: 33 is yellow, 1;32 bold green.</param>
/// <returns>The text to print.</returns>
static string Color(string text, string code) => Console.IsOutputRedirected ? text : $"\e[{code}m{text}\e[0m";
