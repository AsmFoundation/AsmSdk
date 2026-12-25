using System.Runtime.InteropServices;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// samples/Tracer: a function stepped through from inside its own process, and a picture of where its numbers went.
public sealed partial class ExampleGalleryTests
{
    /// <summary>Skips the calling test where the tracer does not run: it needs x64 .NET on Windows or Linux.</summary>
    private static void NeedTracer()
    {
        NeedX64Dotnet("Tracer");
        if (OperatingSystem.IsMacOS()) Assert.Skip("Tracer runs on Windows and Linux");
    }

    /// <summary>
    /// The sample's two runs. All sixteen numbers arrive in the right routine. In the one with a wrong digit
    /// four are lost, and the line named is the only one in which the two sources differ. Both pictures
    /// are written.
    /// </summary>
    [Fact]
    public void Tracer_names_the_line_with_the_wrong_digit()
    {
        RequireSamples();
        NeedTracer();
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "tracer")).FullName;
        CommandResult run = Command.Run("dotnet", [Repo.Sample("Tracer", "App", "bin", "Release", "net10.0", "trace.dll")], folder);
        Assert.True(run.ExitCode == 0, run.Output);

        string[] right = Code("Sort"), wrong = Code("Slip");
        int line = Assert.Single(Enumerable.Range(0, right.Length), i => right[i] != wrong[i]) + 1;
        string count = OperatingSystem.IsWindows() ? "136" : "130";     // Windows wants xmm6 and xmm7 back: six instructions more
        Assert.Equal(
            [$"sort: {count} instructions, 16 of 16 numbers arrived: sort.html",
             $"slip: {count} instructions, 12 of 16 numbers arrived: slip.html",
             $"      line {line}: {string.Join(' ', wrong[line - 1].Split(' ', StringSplitOptions.RemoveEmptyEntries))} wrote over 655, 968, 599, 460, at movdqa xmm5, xmm0"],
            run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(text => text.TrimEnd('\r')));
        Assert.DoesNotContain("wrote over", File.ReadAllText(Path.Combine(folder, "sort.html")));
        Assert.Contains($"Line {line} wrote over 4 numbers", File.ReadAllText(Path.Combine(folder, "slip.html")));

        // The source without its comments, which do tell the two apart.
        static string[] Code(string sample) => [.. File.ReadLines(Repo.Sample("Tracer", sample, "sort16.asm")).Select(text => text.Split(';')[0].TrimEnd())];
    }

    /// <summary>
    /// What the tracer saw is what the processor does: the registers after each of the 272 instructions are the
    /// ones that plain C# works out from those before it (TraceCheck).
    /// </summary>
    [Fact]
    public void Tracer_sees_what_the_processor_does()
    {
        RequireSamples();
        NeedTracer();
        CommandResult build = sdk.Once("build TraceCheck", () => sdk.Dotnet("build", "tests/projects/TraceCheck/TraceCheck.csproj", "-c", "Release"));
        Assert.True(build.ExitCode == 0, build.Tail());
        CommandResult run = Command.Run("dotnet", [Repo.TestProjectPath("TraceCheck", "bin", "Release", "net10.0", "TraceCheck.dll")], Repo.Root);
        Assert.True(run.ExitCode == 0, $"exit {run.ExitCode}: {run.Output}");
        int ran = OperatingSystem.IsWindows() ? 272 : 260;
        Assert.Equal($"{ran} instructions, {80 * ran:N0} values right", run.StdOut.Trim());
    }
}
