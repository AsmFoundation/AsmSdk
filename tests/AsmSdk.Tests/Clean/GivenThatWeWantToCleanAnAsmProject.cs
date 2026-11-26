using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;
using static AsmSdk.Tests.TestFrameworkTests.GivenThatWeWantToCopyTestAssets;

namespace AsmSdk.Tests.Clean;

/// <summary>
/// dotnet clean of an .asmproj, mirroring dotnet/sdk's GivenThatWeWantToCleanAProject
/// (Microsoft.NET.Clean.Tests): what a build wrote, clean removes, for every RID the build
/// built, including the files the SDK writes beside the libraries (the C header and the API
/// file, which clean once left behind; fixed in the dotnet CLI round of 2026-11-26).
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToCleanAnAsmProject(SdkUnderTest sdk)
{
    /// <summary>Two RIDs built, both cleaned: no library is left in either RID's output folder.</summary>
    [Fact]
    public void It_cleans_every_rid_build()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "lib", RuntimeIdentifiers = "linux-x64;win-x64" });
        new BuildCommand(sdk, asset).Execute().ShouldPass();
        asset.OutputFolder("Debug", "freestanding", "linux-x64").ShouldHaveFiles(Library("linux-x64", "lib"));
        asset.OutputFolder("Debug", "freestanding", "win-x64").ShouldHaveFiles(Library("win-x64", "lib"));

        new CleanCommand(sdk, asset).Execute().ShouldPass();

        asset.OutputFolder("Debug", "freestanding", "linux-x64").ShouldNotHaveFiles(Library("linux-x64", "lib"));
        asset.OutputFolder("Debug", "freestanding", "win-x64").ShouldNotHaveFiles(Library("win-x64", "lib"));
    }

    /// <summary>
    /// The C header and the API file the SDK writes for a library with PROTO lines go with the
    /// library: after clean, no <c>.h</c> or <c>.api.json</c> is left in the output.
    /// </summary>
    [Fact]
    public void It_cleans_the_header_and_api_file_beside_the_library()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "lib" });
        new BuildCommand(sdk, asset).Execute().ShouldPass();
        Assert.NotEmpty(GeneratedBesideLibraries(asset));

        new CleanCommand(sdk, asset).Execute().ShouldPass();

        Assert.Empty(GeneratedBesideLibraries(asset));
    }

    /// <summary>The C headers and API files under the project's bin/ folder.</summary>
    /// <param name="asset">The project.</param>
    /// <returns>Their paths relative to bin/.</returns>
    private static string[] GeneratedBesideLibraries(TestAsset asset)
    {
        string bin = asset.Path("bin");
        return Directory.Exists(bin)
            ? Directory.GetFiles(bin, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".h", StringComparison.Ordinal) || f.EndsWith(".api.json", StringComparison.Ordinal))
                .Select(f => Path.GetRelativePath(bin, f)).ToArray()
            : [];
    }
}
