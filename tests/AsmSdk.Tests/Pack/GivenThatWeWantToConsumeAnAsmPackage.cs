using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Pack;

/// <summary>
/// An asm project that consumes an asm package by version, mirroring dotnet/sdk's package
/// consumption tests (GivenThatWeWantToReferenceAPackage-style classes, Microsoft.NET.Build.Tests):
/// what a package without the consumer's RID says.
/// </summary>
/// <remarks>
/// The package is packed into the suite's local feed (the copies' Directory.Build.props sends
/// packages there, and nuget.config maps Test.* ids to it). Its id is this test's alone, and the
/// fixture deletes Test.*.nupkg and the NuGet cache when a run starts, so no other test or run
/// sees it.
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
}
