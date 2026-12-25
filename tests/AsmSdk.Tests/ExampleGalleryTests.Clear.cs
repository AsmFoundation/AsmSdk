using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// samples/Clear: a video effect that ffmpeg loads.
public sealed partial class ExampleGalleryTests
{
    /// <summary>The effect's file for a platform. Its name has no "lib" in front, because ffmpeg looks for clear.so.</summary>
    /// <param name="rid">The platform.</param>
    private static string ClearFile(string rid) => Repo.Sample("Clear", "bin", "Release", "libc", rid, rid.StartsWith("win-", StringComparison.Ordinal) ? "clear.dll" : "clear.so");

    /// <summary>Each platform's file offers the nine functions that a frei0r effect has, and nothing else.</summary>
    /// <param name="rid">The platform.</param>
    [Theory]
    [InlineData("win-x64")]
    [InlineData("linux-x64")]
    [InlineData("linux-musl-x64")]
    public void Clear_offers_the_functions_of_an_effect(string rid)
    {
        RequireSamples();
        string[] names = rid.StartsWith("win-", StringComparison.Ordinal)
            ? [.. Regex.Matches(sdk.ReadObj(ClearFile(rid), "--coff-exports"), @"Name: (f0r_\S+|\S+)").Select(match => match.Groups[1].Value).Where(name => name != "clear.dll")]
            : [.. Regex.Matches(sdk.ReadElf(ClearFile(rid), "--dyn-syms"), @"(?:FUNC|OBJECT|NOTYPE)\s+GLOBAL\s+\S+\s+\d+\s+(\S+)").Select(match => match.Groups[1].Value)];
        Assert.Equal(
            ["f0r_construct", "f0r_deinit", "f0r_destruct", "f0r_get_param_info", "f0r_get_param_value", "f0r_get_plugin_info", "f0r_init", "f0r_set_param_value", "f0r_update"],
            names.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The effect's pictures against plain C#, byte for byte: 160 of them in eight sizes, several at the same
    /// time, each between two pages that may not be touched (ClearCheck).
    /// </summary>
    [Fact]
    public void Clear_agrees_with_csharp_byte_for_byte()
    {
        RequireSamples();
        NeedX64Dotnet("Clear");
        CommandResult run = Command.Run("dotnet", [BuildClearCheck()], Repo.Root);
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Output}");
        Assert.StartsWith("160 pictures, ", run.StdOut);
    }

    /// <summary>
    /// ffmpeg itself runs the effect on the sample's film, as the page's command does. Its first picture is
    /// the one that plain C# makes of the same moment. Skipped where ffmpeg is missing or was built without
    /// frei0r, which is so on the build machines.
    /// </summary>
    [Fact]
    public void Clear_is_an_effect_in_ffmpeg()
    {
        RequireSamples();
        NeedX64Dotnet("Clear");
        if (!Command.OnPath("ffmpeg") || !Command.Run("ffmpeg", ["-hide_banner", "-filters"]).StdOut.Contains(" frei0r ", StringComparison.Ordinal))
        {
            Assert.Skip("No ffmpeg with frei0r here");
        }

        string check = BuildClearCheck(), folder = Directory.CreateDirectory(Path.Combine(RunFolder, "clear")).FullName;
        string given = Path.Combine(folder, "given.bgra"), made = Path.Combine(folder, "made.bgra"), expected = Path.Combine(folder, "expected.bgra");
        var environment = new Dictionary<string, string?> { ["FREI0R_PATH"] = Path.GetDirectoryName(ClearFile(OperatingSystem.IsWindows() ? "win-x64" : "linux-x64")) };
        foreach ((string filter, string file) in new[] { ("format=bgra", given), ("format=bgra,frei0r=clear", made) })
        {
            CommandResult run = Command.Run("ffmpeg", ["-loglevel", "error", "-nostdin", "-y", "-i", Repo.Sample("Clear", "dive.mp4"), "-vf", filter, "-frames:v", "1", "-f", "rawvideo", file], folder, environment);
            Assert.True(run.ExitCode == 0, run.Output);
        }

        CommandResult work = Command.Run("dotnet", [check, given, expected], folder);
        Assert.True(work.ExitCode == 0, work.Output);
        byte[] before = File.ReadAllBytes(given), after = File.ReadAllBytes(made);
        Assert.Equal(File.ReadAllBytes(expected), after);
        Assert.True(before.Zip(after).Count(pair => pair.First != pair.Second) > before.Length / 2, "the effect hardly changed the picture");
    }

    /// <summary>Builds tests/projects/ClearCheck, once.</summary>
    /// <returns>Its program.</returns>
    private string BuildClearCheck()
    {
        CommandResult build = sdk.Once("build ClearCheck", () => sdk.Dotnet("build", "tests/projects/ClearCheck/ClearCheck.csproj", "-c", "Release"));
        Assert.True(build.ExitCode == 0, build.Tail());
        return Repo.TestProjectPath("ClearCheck", "bin", "Release", "net10.0", "ClearCheck.dll");
    }
}
