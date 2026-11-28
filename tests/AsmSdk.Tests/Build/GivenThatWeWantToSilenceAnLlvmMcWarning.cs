using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// An llvm-mc warning, from the GNU-syntax <c>.s</c> sources of ARM64 and WebAssembly, has the same
/// code in every build, and <c>NoWarn</c> with that code silences it, whichever code the SDK gives
/// it. It guards what the warning switches promise for the second assembler: NASM's warnings carry
/// their names as codes (<c>label-orphan</c>), and a code that changed from build to build could
/// never be named by <c>NoWarn</c>, <c>-nowarn:</c>, <c>WarningsAsErrors</c> or
/// <c>-warnaserror:</c>. Mirrors dotnet/sdk's warning-switch tests, for the second assembler.
/// </summary>
/// <remarks>
/// <para>
/// A regression test since 2026-11-28. Before, it was OpenBugs OB-2 of the catalog plan
/// <c>asmsdk/plans/dotnet-integration.md</c>: found 2026-11-26 (dotnet CLI coverage round) and
/// filed 2026-11-28. Then (main a6af505) the SDK ran llvm-mc through <c>Exec</c>, and MSBuild 18
/// (SDK 10.0.101 and 11.0.100) gave such a code-less "file:line:col: warning:" line a code of its
/// own, "G" and eight hex digits, that differed from build to build ("add.s(10,14): warning
/// G3F9627EA: ..." in one build, another G-code in the next; a bare <c>Exec</c> that echoed the
/// line gave six codes in six builds, most likely from .NET's per-process string hashing). The
/// fix, 3b2829e, logs llvm-mc's messages with AsmLogLlvmMcMessages, which calls this warning
/// <c>mc-fill-size-truncated</c>.
/// </para>
/// <para>
/// This test reads the code from the build instead of naming it, so it holds for any stable code.
/// The fix's own test, <see cref="GivenThatWeWantStableLlvmMcWarningCodes"/>, pins the name, the
/// place and every warning switch.
/// </para>
/// <para>
/// The project: a linux-arm64 library whose <c>.s</c> source holds <c>.fill 1, 9, 0</c>, which
/// llvm-mc assembles with "warning: '.fill' directive with size greater than 8 has been truncated
/// to 8".
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed partial class GivenThatWeWantToSilenceAnLlvmMcWarning(SdkUnderTest sdk)
{
    /// <summary>The start of llvm-mc's message for a <c>.fill</c> wider than 8 bytes.</summary>
    private const string FillMessage = "'.fill' directive with size greater than 8";

    /// <summary>A data section with one <c>.fill</c> 9 bytes wide: llvm-mc warns and truncates it to 8.</summary>
    private const string FillTooWide = """

            .data
        wide:
            .fill 1, 9, 0

        """;

    /// <summary>
    /// The llvm-mc warning has the same code in two builds, and <c>NoWarn</c> with that code
    /// silences it in a third.
    /// </summary>
    [Fact]
    public void It_gives_the_warning_a_code_that_nowarn_can_name()
    {
        var project = new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-arm64" };
        // tests/projects' Directory.Build.props makes warnings errors; this test reads the warning.
        project.Properties["TreatWarningsAsErrors"] = "false";
        project.Files["add.s"] = TestAsmProject.AddIntsGnu + FillTooWide;
        TestAsset asset = sdk.CreateTestProject(project);

        string first = WarningCode(new BuildCommand(sdk, asset).Execute().ShouldPass());
        // --no-incremental: llvm-mc runs (and warns) again.
        string second = WarningCode(new BuildCommand(sdk, asset).Execute("--no-incremental").ShouldPass());
        Assert.True(first.Length > 0 && first == second,
            $"llvm-mc's '.fill' warning had code \"{first}\" in one build and \"{second}\" in the next: no switch can name a code that changes");

        new BuildCommand(sdk, asset).Execute("--no-incremental", $"-p:NoWarn={first}")
            .ShouldPass()
            .ShouldNotHaveStdOutContaining(FillMessage);
    }

    /// <summary>The code MSBuild shows for llvm-mc's '.fill' warning in one build's output.</summary>
    /// <param name="build">The build's result.</param>
    /// <returns>The code, empty when the warning has none.</returns>
    private static string WarningCode(CommandResult build)
    {
        Match warning = FillWarning().Match(build.StdOut);
        Assert.True(warning.Success, "llvm-mc's '.fill' warning did not reach MSBuild:\n" + build.Tail());
        return warning.Groups["code"].Value;
    }

    /// <summary>MSBuild's form of the warning, "warning CODE: text"; group "code" is empty when it has none.</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"warning (?<code>[^\s:]*): '\.fill' directive with size greater than 8")]
    private static partial Regex FillWarning();
}
