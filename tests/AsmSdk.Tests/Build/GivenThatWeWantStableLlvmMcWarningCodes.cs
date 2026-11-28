using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// llvm-mc's warnings (the GNU-syntax <c>.s</c> sources of ARM64 and WebAssembly) have stable
/// codes, which .NET's warning properties and the command line's switches name, as NASM's
/// warning names are for <c>.asm</c> sources (WarningSwitchTests). Mirrors dotnet/sdk's
/// warning-switch tests, for the second assembler.
/// </summary>
/// <remarks>
/// <para>
/// The regression test of the bug the OpenBugs reproduction of 2026-11-28 pinned (OB-2 of the
/// dotnet-integration plan): MSBuild 18 read llvm-mc's "file:line:col: warning:" lines itself and
/// gave each a code it made up anew in every build ("G" and eight hex digits), so no switch could
/// name one. Now AsmLogLlvmMcMessages names each warning llvm-mc is known to give (here
/// <c>mc-fill-size-truncated</c>) and applies the properties itself, as NASM applies them. That
/// reproduction is a regression test too, <see cref="GivenThatWeWantToSilenceAnLlvmMcWarning"/>,
/// which reads the code from the build instead of naming it.
/// </para>
/// <para>
/// The project: a linux-arm64 library whose <c>.s</c> source holds <c>.fill 1, 9, 0</c>, which
/// llvm-mc assembles with "warning: '.fill' directive with size greater than 8 has been truncated
/// to 8". The test projects make warnings errors (their Directory.Build.props); this one turns
/// that off in its project file, and the cases set it back on the command line where they mean
/// it. Every case of the switches assembles again (<c>--no-incremental</c>): the command line's
/// <c>-nowarn:</c> and <c>-warnaserror:</c> act on MSBuild's side and change no assemble option,
/// so an up-to-date object would show no warning at all (WarningSwitchTests' remark).
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed partial class GivenThatWeWantStableLlvmMcWarningCodes(SdkUnderTest sdk)
{
    /// <summary>The code of llvm-mc's warning for a <c>.fill</c> wider than 8 bytes.</summary>
    private const string Code = "mc-fill-size-truncated";

    /// <summary>llvm-mc's text for it.</summary>
    private const string FillMessage = "'.fill' directive with size greater than 8 has been truncated to 8";

    /// <summary>The source line that makes llvm-mc warn: one <c>.fill</c> 9 bytes wide, truncated to 8.</summary>
    private const string FillLine = "    .fill 1, 9, 0";

    /// <summary>
    /// The warning has its name as its code in every build (two builds, the same code), at the
    /// source's own file, line and column (the line of the <c>.fill</c>, the column llvm-mc gives,
    /// at its size), although ImplicitUsings has llvm-mc assemble the source through a wrapper.
    /// </summary>
    [Fact]
    public void It_gives_the_warning_its_name_in_every_build()
    {
        (TestAsset asset, int line, int column) = Create();

        Match first = FillWarning().Match(new BuildCommand(sdk, asset).Execute().ShouldPass().StdOut);
        Match second = FillWarning().Match(new BuildCommand(sdk, asset).Execute("--no-incremental").ShouldPass().StdOut);

        Assert.True(first.Success && second.Success, "llvm-mc's '.fill' warning did not reach MSBuild in MSBuild's form");
        Assert.Equal(Code, first.Groups["code"].Value);
        Assert.Equal(Code, second.Groups["code"].Value);
        Assert.Equal((line, column), (int.Parse(first.Groups["line"].Value), int.Parse(first.Groups["column"].Value)));
    }

    /// <summary>
    /// The properties and the command line's switches name the warning by its code: NoWarn and
    /// <c>-nowarn:</c> silence it; TreatWarningsAsErrors, WarningsAsErrors and
    /// <c>-warnaserror:</c> make it an error that fails the build; WarningsNotAsErrors keeps it a
    /// warning under TreatWarningsAsErrors.
    /// </summary>
    /// <param name="switches">The build's switches, separated by spaces.</param>
    /// <param name="expected">warning, error, or none.</param>
    [Theory]
    [InlineData("-p:NoWarn=" + Code, "none")]
    [InlineData("-nowarn:" + Code, "none")]
    [InlineData("-p:TreatWarningsAsErrors=true", "error")]
    [InlineData("-p:WarningsAsErrors=" + Code, "error")]
    [InlineData("-warnaserror:" + Code, "error")]
    [InlineData("-p:TreatWarningsAsErrors=true -p:WarningsNotAsErrors=" + Code, "warning")]
    [InlineData("-p:TreatWarningsAsErrors=true -p:NoWarn=" + Code, "none")]
    public void It_applies_the_warning_switches_to_its_code(string switches, string expected)
    {
        (TestAsset asset, _, _) = Create(identifier: switches);

        CommandResult build = new BuildCommand(sdk, asset).Execute(["--no-incremental", .. switches.Split(' ')]);

        if (expected == "error")
        {
            build.ShouldFail().ShouldHaveStdOutContaining($"error {Code}: {FillMessage}");
        }
        else
        {
            build.ShouldPass();
            if (expected == "warning")
            {
                build.ShouldHaveStdOutContaining($"warning {Code}: {FillMessage}");
            }
            else
            {
                build.ShouldNotHaveStdOutContaining(FillMessage);
            }
        }
    }

    /// <summary>
    /// A warning made an error deletes the object llvm-mc wrote anyway, and the warning settings
    /// are assemble options: after a passing build, TreatWarningsAsErrors on an incremental build
    /// assembles again and fails; the next incremental build fails again (the object is gone, not
    /// up to date); and back without it, the build passes with the warning.
    /// </summary>
    /// <remarks>
    /// The failure this guards: llvm-mc exits 0 and writes the object while the SDK reports its
    /// warning as an error, so an object left in place would be newer than its source, and the
    /// next build would skip the source and pass. And without the settings among the assemble
    /// options, the second build here would find the object up to date and pass.
    /// </remarks>
    [Fact]
    public void It_assembles_again_after_the_warning_was_made_an_error()
    {
        (TestAsset asset, _, _) = Create();
        var build = new BuildCommand(sdk, asset);

        build.Execute().ShouldPass().ShouldHaveStdOutContaining($"warning {Code}:");
        build.Execute("-p:TreatWarningsAsErrors=true").ShouldFail().ShouldHaveStdOutContaining($"error {Code}:");
        build.Execute("-p:TreatWarningsAsErrors=true").ShouldFail().ShouldHaveStdOutContaining($"error {Code}:");
        build.Execute().ShouldPass().ShouldHaveStdOutContaining($"warning {Code}:");
    }

    /// <summary>
    /// The library with the warning, its warnings not errors, and where the <c>.fill</c> is.
    /// </summary>
    /// <param name="identifier">Tells a theory's rows apart, so that each gets a copy of its own; null for a fact.</param>
    /// <param name="testMethod">The calling test (filled in by the compiler), which names the copy's folder.</param>
    /// <returns>The copy, and the 1-based line and column llvm-mc reports for the <c>.fill</c> (its size, the 9).</returns>
    private (TestAsset Asset, int Line, int Column) Create(string? identifier = null,
        [System.Runtime.CompilerServices.CallerMemberName] string testMethod = "")
    {
        var project = new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-arm64" };
        project.Properties["TreatWarningsAsErrors"] = "false";
        string source = TestAsmProject.AddIntsGnu + $"\n    .data\nwide:\n{FillLine}\n";
        project.Files["add.s"] = source;
        TestAsset asset = sdk.CreateTestProject(project, identifier: identifier, testMethod: testMethod);

        string[] lines = source.Split('\n');
        int line = Array.FindIndex(lines, l => l.TrimEnd('\r') == FillLine) + 1;
        return (asset, line, FillLine.IndexOf('9', StringComparison.Ordinal) + 1);
    }

    /// <summary>MSBuild's form of the warning at the source: <c>add.s(line,column): warning code: text</c>.</summary>
    /// <returns>The regex, with the groups line, column and code.</returns>
    [GeneratedRegex(@"add\.s\((?<line>\d+),(?<column>\d+)\): warning (?<code>[^\s:]+): '\.fill' directive with size greater than 8 has been truncated to 8")]
    private static partial Regex FillWarning();
}
