using System.Buffers.Binary;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// ElectricSheep (samples/ElectricSheep): fractal flames, invented by C# and jumped by assembly. It has no page among the
// Examples; its README takes the page's place here.
public sealed partial class ExampleGalleryTests
{
    /// <summary>The sample's program, as <see cref="RunSample"/> wants it.</summary>
    private static readonly string[] Dream = ["ElectricSheep", "Dream", "bin", "Release", "net10.0", "Dream.dll"];

    /// <summary>
    /// The assembly, .NET's SIMD types and a plain C# loop leave the same films and the same points, bit for bit, on a hundred
    /// flames. The program compares them itself and ends with an error at the first difference.
    /// </summary>
    [Fact]
    public void ElectricSheep_jumps_are_the_same_in_assembly_and_csharp()
    {
        NeedX64Dotnet("ElectricSheep", avx2: true);
        RequireSamples();
        CommandResult run = RunSample(Dream, "check");
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Output}");
        Assert.Equal("equal: 3 versions, 100 dreams, 2,553,700 cells and every point", run.StdOut.Trim());
    }

    /// <summary>
    /// The README lists the numbers of a flock, and readers type them in: the program still finds the same 35 dreams worth
    /// drawing, and the sheet it writes is a bitmap of seven by five pictures with something on it.
    /// </summary>
    [Fact]
    public void ElectricSheep_finds_the_flock_of_its_readme()
    {
        NeedX64Dotnet("ElectricSheep", avx2: true);
        RequireSamples();
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "sheep")).FullName;
        CommandResult run = Command.Run("dotnet", [Repo.Sample(Dream)], folder);
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Output}");
        string[] lines = run.StdOut.ReplaceLineEndings("\n").TrimEnd().Split('\n');

        string readme = File.ReadAllText(Repo.Sample("ElectricSheep", "README.md")).ReplaceLineEndings("\n");
        string shown = Regex.Match(readme, @"```text\n(.*?)\n```", RegexOptions.Singleline).Groups[1].Value;
        Assert.Equal(shown.Split('\n'), lines[..5]);
        Assert.StartsWith("kept 35, thrown away 87: 87 a scratch; ", lines[5]);

        byte[] bitmap = File.ReadAllBytes(Path.Combine(folder, "flock.bmp"));
        Assert.Equal("BM"u8.ToArray(), bitmap[..2]);
        Assert.Equal((7 * 280, 5 * 160), (BinaryPrimitives.ReadInt32LittleEndian(bitmap.AsSpan(18)), BinaryPrimitives.ReadInt32LittleEndian(bitmap.AsSpan(22))));
        Assert.Equal(54 + 7 * 280 * 5 * 160 * 3, bitmap.Length);
        Assert.True(bitmap.Skip(54).Distinct().Count() > 200, "the sheet is nearly empty");
    }

    /// <summary>A word the program does not know is no number of a dream: it says so in one line, without a stack trace.</summary>
    [Fact]
    public void ElectricSheep_explains_a_command_it_does_not_know()
    {
        NeedX64Dotnet("ElectricSheep", avx2: true);
        RequireSamples();
        CommandResult run = RunSample(Dream, "wolf");
        Assert.Equal(1, run.ExitCode);
        Assert.StartsWith("'wolf' is no number of a dream", run.StdErr.Trim());
        Assert.DoesNotContain("   at ", run.Output);
    }
}
