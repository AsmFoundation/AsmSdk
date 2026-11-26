using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Pack;

/// <summary>
/// dotnet pack of a solution of asm projects, mirroring dotnet/sdk's SolutionPackTests
/// (Microsoft.NET.Pack.Tests): every packable project gives one package, and a project with
/// IsPackable=false gives none, in one command.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class SolutionPackTests(SdkUnderTest sdk)
{
    /// <summary>
    /// A .slnx of three libraries, one of them IsPackable=false, packed into one folder: exactly
    /// the two packable ones' packages, each with its own library.
    /// </summary>
    [Fact]
    public void It_packs_every_packable_project_of_a_solution()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Alpha", AssemblyName = "alpha", RuntimeIdentifiers = "linux-x64" });
        // The other two projects beside the first, in the same projects folder of the copy.
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        new TestAsmProject { Name = "Beta", AssemblyName = "beta", RuntimeIdentifiers = "linux-x64" }.WriteTo(projects);
        var internalOnly = new TestAsmProject { Name = "Gamma", AssemblyName = "gamma", RuntimeIdentifiers = "linux-x64" };
        internalOnly.Properties["IsPackable"] = "false";
        internalOnly.WriteTo(projects);
        // An .slnx entry for an .asmproj names its project type, the generic MSBuild ("Common
        // Project System") one, as samples/Samples.slnx does: without it, the solution parser
        // fails ("ProjectType '' not found"), as it would for any extension it does not know.
        File.WriteAllText(Path.Combine(projects, "All.slnx"), """
            <Solution>
              <Project Path="Alpha/Alpha.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129" />
              <Project Path="Beta/Beta.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129" />
              <Project Path="Gamma/Gamma.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129" />
            </Solution>
            """);
        string output = Path.Combine(asset.Root, "packages");

        sdk.DotnetIn(projects, ["pack", "All.slnx", "-o", output]).ShouldPass();

        // PackageId defaults to AssemblyName, as in .NET.
        Assert.Equal(["alpha.1.0.0.nupkg", "beta.1.0.0.nupkg"], Directory.GetFiles(output).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
        Assert.Contains("runtimes/linux-x64/native/libalpha.so", GivenThatWeWantToPackAnAsmLibrary.Entries(Path.Combine(output, "alpha.1.0.0.nupkg")));
        Assert.Contains("runtimes/linux-x64/native/libbeta.so", GivenThatWeWantToPackAnAsmLibrary.Entries(Path.Combine(output, "beta.1.0.0.nupkg")));
    }
}
