using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Pack;

/// <summary>
/// Projects that consume an asm package by version, mirroring dotnet/sdk's package consumption
/// tests (GivenThatWeWantToReferenceAPackage-style classes, Microsoft.NET.Build.Tests): what a
/// package without the consumer's RID says to an asm project, and what C#, F# and Visual Basic
/// apps and libraries get from one.
/// </summary>
/// <remarks>
/// <para>
/// The ASM0060 test packs into the suite's local feed (the copies' Directory.Build.props sends
/// packages there, and nuget.config maps Test.* ids to it). Its id is this test's alone, and the
/// fixture deletes Test.*.nupkg and the NuGet cache when a run starts, so no other test or run
/// sees it.
/// </para>
/// <para>
/// The language rows are package chains (<see cref="ChainAsset"/>, the dotnet-integration plan's
/// phase 3): each packs into a feed of its own, under a version of its own, so the rows run in
/// parallel without meeting in the NuGet cache.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToConsumeAnAsmPackage(SdkUnderTest sdk)
{
    /// <summary>
    /// A static library packed for linux-x64 only, referenced by a program built for win-x64:
    /// the package's own props stop the build with ASM0060, which names the RIDs it was packed for.
    /// </summary>
    [Fact]
    public void It_stops_with_ASM0060_for_a_runtime_identifier_the_package_lacks()
    {
        const string id = "Test.Mirror.Asm0060";
        var library = new TestAsmProject { Name = "Lib", AssemblyName = "mirror0060", OutputType = "StaticLibrary", RuntimeIdentifiers = "linux-x64" };
        library.Properties["PackageId"] = id;
        library.Properties["Version"] = "1.0.0";
        library.Properties["Authors"] = "AsmFoundation tests";
        library.Properties["Description"] = "A static library packed for linux-x64 only (GivenThatWeWantToConsumeAnAsmPackage).";
        TestAsset asset = sdk.CreateTestProject(library);
        new PackCommand(sdk, asset).Execute("-c", "Release").ShouldPass();

        new TestAsmProject { Name = "Program", OutputType = "Exe", RuntimeIdentifiers = "win-x64" }.WriteTo(Path.GetDirectoryName(asset.ProjectFolder)!);
        asset.WithProjectChanges("../Program/Program.asmproj", project => project.Root!.Add(new XElement("ItemGroup",
            new XElement("PackageReference", new XAttribute("Include", id), new XAttribute("Version", "1.0.0")))));

        new BuildCommand(sdk, asset, "../Program/Program.asmproj").Execute()
            .ShouldFail()
            .ShouldReport("ASM0060")
            .ShouldHaveStdOutContaining($"The package {id} 1.0.0 has no build for win-x64")
            .ShouldHaveStdOutContaining("it was packed for linux-x64");
    }

    /// <summary>
    /// A C#, F# or Visual Basic app takes an asm package by version (a chain of two levels, the
    /// package packed into the test's own feed). Its portable build carries every RID's library
    /// under <c>runtimes/&lt;rid&gt;/native/</c>, its deps.json names each one under the package,
    /// and the program runs on this machine's build. The C# and F# apps have the package's
    /// generated bindings compiled in: NuGet hands <c>contentFiles/cs</c> to C# projects and
    /// <c>contentFiles/fs</c> to F# ones; the VB app declares the import with <c>DllImport</c>.
    /// </summary>
    /// <remarks>
    /// Measured on 2026-11-28 before it was written: an F# project's assets file lists the C#
    /// bindings (<c>codeLanguage: cs</c>) and its build leaves them out (plan log M4). Since the
    /// plan's phase 9 the package carries an F# baseline too, which the F# app compiles.
    /// </remarks>
    /// <param name="language">The app's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp)]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_runs_an_app_of_any_language_that_takes_an_asm_package_by_version(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddApp("App", language, [new("Asm")]);
        chain.PackRequired();
        chain.Build("App").ShouldPass();

        string output = chain.OutputFolder("App");
        IReadOnlyList<string> expected = chain.NativePaths("Asm", "runtimes/{rid}/native");
        Assert.Equal(expected, BuildOutput.NativeFiles(output, "chainadd"));
        Assert.Equal(expected.Select(path => "runtimeTargets:" + path), BuildOutput.DepsNativeAssets(Path.Combine(output, "App.deps.json"), chain.DepsLibrary("Asm")).Keys);
        Assert.Equal(language != DotnetLanguage.VisualBasic, BuildOutput.TypeNames(chain.AssemblyFile("App")).Contains(chain.BindingsType("Asm")));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// A C#, F# or Visual Basic library takes an asm package by version and builds: its deps.json
    /// names every RID's library under the package (what a test host or an app's build reads to
    /// find them), and the C# and F# libraries have the generated bindings compiled in (VB has none).
    /// </summary>
    /// <param name="language">The library's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp)]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_builds_a_library_of_any_language_that_takes_an_asm_package_by_version(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddLibrary("Lib", language, [new("Asm")]);
        chain.PackRequired();
        chain.Build("Lib").ShouldPass();

        IReadOnlyList<string> expected = chain.NativePaths("Asm", "runtimes/{rid}/native");
        Assert.Equal(expected.Select(path => "runtimeTargets:" + path), BuildOutput.DepsNativeAssets(Path.Combine(chain.OutputFolder("Lib"), "Lib.deps.json"), chain.DepsLibrary("Asm")).Keys);
        Assert.Equal(language != DotnetLanguage.VisualBasic, BuildOutput.TypeNames(chain.AssemblyFile("Lib")).Contains(chain.BindingsType("Asm")));
    }
}
