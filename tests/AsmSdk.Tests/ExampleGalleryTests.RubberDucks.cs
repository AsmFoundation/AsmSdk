using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// RubberDucks (samples/RubberDucks): a million bath toys in all oceans at once. It has no page among the Examples; its README takes the
// page's place here. What the README says about the sea itself needs gigabytes from other people's servers, so no test asks for it.
public sealed partial class ExampleGalleryTests
{
    /// <summary>The sample's program, as <see cref="RunSample"/> wants it.</summary>
    private static readonly string[] Ducks = ["RubberDucks", "Ducks", "bin", "Release", "net10.0", "Ducks.dll"];

    /// <summary>
    /// The assembly, .NET's SIMD types and a plain C# loop leave every toy on the same spot, bit for bit, after a hundred days on a
    /// made-up ocean full of islands, across the North Pole and around the world. The program compares them itself and ends with an
    /// error at the first difference.
    /// </summary>
    [Fact]
    public void RubberDucks_drift_the_same_in_assembly_and_csharp()
    {
        NeedX64Dotnet("RubberDucks", avx2: true);
        RequireSamples();
        CommandResult run = RunSample(Ducks, "check");
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Output}");
        Assert.Equal("equal: 3 versions, 8,000 toys for 100 days, 32,000,000 numbers; 1,155 toys came ashore", run.StdOut.Trim());
    }

    /// <summary>A command the program does not know is answered in one line, without a stack trace and before anything is fetched.</summary>
    [Fact]
    public void RubberDucks_explain_a_command_they_do_not_know()
    {
        NeedX64Dotnet("RubberDucks", avx2: true);
        RequireSamples();
        CommandResult run = RunSample(Ducks, "geese");
        Assert.Equal(1, run.ExitCode);
        Assert.Equal("There is no 'geese'. README.md has all the commands.", run.StdErr.Trim());
        Assert.Empty(run.StdOut);
    }

    /// <summary>Every command in the README's table is one that the program's source knows, and no command of the program is missing there.</summary>
    [Fact]
    public void RubberDucks_have_every_command_in_their_readme()
    {
        string source = File.ReadAllText(Repo.Sample("RubberDucks", "Ducks", "Program.cs")), readme = File.ReadAllText(Repo.Sample("RubberDucks", "README.md"));
        // The source names all that need the sea in one list, and "check" in front of it.
        string list = Regex.Match(source, @"what is (""\w+""(?: or ""\w+"")+)\)").Groups[1].Value;
        string[] known = [.. Regex.Matches(list, @"""(\w+)""").Select(m => m.Groups[1].Value).Append("check").Order()];
        string[] shown = [.. Regex.Matches(readme, @"^\| `dotnet run -c Release -- ([a-z]+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Distinct().Order()];
        Assert.True(known.Length > 5, "the source's list of commands was not found");
        Assert.Equal(known, shown);
    }
}
