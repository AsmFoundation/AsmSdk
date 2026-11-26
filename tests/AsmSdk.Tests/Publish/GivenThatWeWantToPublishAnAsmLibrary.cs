using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;
using static AsmSdk.Tests.TestFrameworkTests.GivenThatWeWantToCopyTestAssets;

namespace AsmSdk.Tests.Publish;

/// <summary>
/// dotnet publish of an asm library, mirroring three dotnet/sdk classes of
/// Microsoft.NET.Publish.Tests: GivenThatWeWantToPublishAHelloWorldProject (what one publish
/// writes, pinned file by file, in Release by default), GivenThatWeWantToCrossPublish (a RID
/// other than the machine's) and FilesCopiedToPublishDirTests (which items publish copies).
/// </summary>
/// <remarks>
/// An asm project has no portable output: without <c>-r</c>, publish publishes each RID into
/// <c>publish/&lt;rid&gt;/</c> (_AsmPublishEachRuntimeIdentifier). What a library publishes is
/// what a program loads at run time: the library itself, not the import library, the C header
/// or the API file, which are for building against it.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPublishAnAsmLibrary(SdkUnderTest sdk)
{
    /// <summary>The four RIDs of these projects: both object formats' x64 and ARM64 builds, from either syntax.</summary>
    private const string FourRids = "linux-x64;win-x64;osx-arm64;linux-arm64";

    /// <summary>
    /// <c>dotnet publish -r &lt;rid&gt;</c> writes the library alone into the RID's publish
    /// folder, in Release (the CLI's default for publish since .NET 8, which an asm project
    /// follows); no Debug folder is created. Every RID builds on any machine, so each row is
    /// also a cross publish.
    /// </summary>
    /// <param name="rid">The RID to publish.</param>
    [Theory]
    [InlineData("linux-x64")]
    [InlineData("win-x64")]
    [InlineData("osx-arm64")]
    [InlineData("linux-arm64")]
    public void It_publishes_only_the_library_for_a_runtime_identifier(string rid)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = FourRids }, identifier: rid);

        new PublishCommand(sdk, asset).Execute("-r", rid).ShouldPass();

        asset.Folder("bin", "Release", "freestanding", rid, "publish").ShouldOnlyHaveFiles(Library(rid, "add"));
        Assert.False(asset.Folder("bin", "Debug").Exists, "publish built Debug, not its default Release");
    }

    /// <summary>
    /// Without <c>-r</c>, one publish gives every RID its own folder under
    /// <c>publish/</c>, each with that RID's library only.
    /// </summary>
    [Fact]
    public void It_publishes_each_runtime_identifier_into_its_own_folder()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = FourRids });

        new PublishCommand(sdk, asset).Execute().ShouldPass();

        asset.Folder("bin", "Release", "freestanding", "publish").ShouldOnlyHaveFiles(
            "linux-arm64/" + Library("linux-arm64", "add"),
            "linux-x64/" + Library("linux-x64", "add"),
            "osx-arm64/" + Library("osx-arm64", "add"),
            "win-x64/" + Library("win-x64", "add"));
    }

    /// <summary>
    /// The project's own files follow .NET's rules: CopyToPublishDirectory publishes a file;
    /// CopyToOutputDirectory alone publishes it too (DefaultCopyToPublishDirectoryMetadata);
    /// CopyToPublishDirectory="Never" keeps a file the build copies out of publish; a file with
    /// neither is not published.
    /// </summary>
    [Fact]
    public void It_publishes_the_files_marked_for_publish()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" })
            .WithFile("pub.txt", "published")
            .WithFile("out.txt", "copied, so published")
            .WithFile("never.txt", "copied, not published")
            .WithFile("plain.txt", "neither")
            .WithProjectChanges(project => project.Root!.Add(new XElement("ItemGroup",
                new XElement("None", new XAttribute("Update", "pub.txt"), new XAttribute("CopyToPublishDirectory", "PreserveNewest")),
                new XElement("None", new XAttribute("Update", "out.txt"), new XAttribute("CopyToOutputDirectory", "PreserveNewest")),
                new XElement("None", new XAttribute("Update", "never.txt"), new XAttribute("CopyToOutputDirectory", "PreserveNewest"), new XAttribute("CopyToPublishDirectory", "Never")))));

        new PublishCommand(sdk, asset).Execute("-r", "linux-x64").ShouldPass();

        asset.Folder("bin", "Release", "freestanding", "linux-x64", "publish").ShouldOnlyHaveFiles("libadd.so", "out.txt", "pub.txt");
        asset.OutputFolder("Release", "freestanding", "linux-x64").ShouldHaveFiles("never.txt", "out.txt");
    }

    /// <summary>
    /// A Debug publish for Windows carries the library's PDB, as .NET publishes its own, and
    /// CopyOutputSymbolsToPublishDirectory=false leaves it out; the build folder keeps it either
    /// way.
    /// </summary>
    /// <param name="copySymbols">The property's value, or null to leave the default.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public void It_publishes_the_pdb_of_a_debug_build_unless_told_not_to(string? copySymbols)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "win-x64" }, identifier: copySymbols ?? "default");
        List<string> arguments = ["-r", "win-x64", "-c", "Debug"];
        if (copySymbols is not null)
        {
            arguments.Add($"-p:CopyOutputSymbolsToPublishDirectory={copySymbols}");
        }

        new PublishCommand(sdk, asset).Execute([.. arguments]).ShouldPass();

        DirectoryInfo publish = asset.Folder("bin", "Debug", "freestanding", "win-x64", "publish");
        if (copySymbols is null)
        {
            publish.ShouldOnlyHaveFiles("add.dll", "add.pdb");
        }
        else
        {
            publish.ShouldOnlyHaveFiles("add.dll");
        }

        asset.OutputFolder("Debug", "freestanding", "win-x64").ShouldHaveFiles("add.dll", "add.pdb");
    }
}
