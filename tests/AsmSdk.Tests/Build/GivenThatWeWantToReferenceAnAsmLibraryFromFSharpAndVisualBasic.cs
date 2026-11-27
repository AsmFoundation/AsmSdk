using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// F# and Visual Basic programs that reference an asm library, mirroring dotnet/sdk's builds of
/// F# and VB projects (Microsoft.NET.Build.Tests): the library's delivery and the .NET host's
/// lookup are language-neutral, so both get every RID's build and load this machine's.
/// </summary>
/// <remarks>
/// Neither language gets the generated C# bindings or the generated loader (both are C#), so
/// each declares its import with DllImport, as the interop guide says. Measured by hand on
/// 2026-11-27 before this class: both built without a warning and ran.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToReferenceAnAsmLibraryFromFSharpAndVisualBasic(SdkUnderTest sdk)
{
    /// <summary>The asmlib template's six RIDs: every CI machine finds its own build among them.</summary>
    private const string Rids = "win-x64;win-arm64;linux-x64;linux-arm64;osx-x64;osx-arm64";

    /// <summary>
    /// The program builds without a warning, its output carries every RID's library in
    /// runtimes/&lt;rid&gt;/native/, and it runs and prints the sum the asm code computed.
    /// </summary>
    /// <param name="language">"FSharp" or "VisualBasic".</param>
    [Theory]
    [InlineData("FSharp")]
    [InlineData("VisualBasic")]
    public void It_builds_and_runs_a_program_that_calls_the_library(string language)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = Rids }, identifier: language);
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        string project = language == "FSharp"
            ? ConsumerProjects.WriteFSharp(projects, "App", "net10.0", "../Lib/Lib.asmproj")
            : ConsumerProjects.WriteVisualBasic(projects, "App", "net10.0", "../Lib/Lib.asmproj");

        CommandResult build = new BuildCommand(sdk, asset, Path.GetRelativePath(asset.ProjectFolder, project)).Execute("-c", "Release").ShouldPass();

        Assert.DoesNotContain(" warning ", build.StdOut);
        string output = Path.Combine(projects, "App", "bin", "Release", "net10.0");
        Assert.Equal(Rids.Split(';').Order(StringComparer.Ordinal), GivenThatWeWantToBuildASolutionWithPlatforms.DeliveredRids(output));
        Command.Run("dotnet", [Path.Combine(output, "App.dll")], output).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
    }
}
