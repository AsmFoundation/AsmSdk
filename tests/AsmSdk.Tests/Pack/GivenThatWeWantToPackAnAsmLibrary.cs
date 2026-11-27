using System.IO.Compression;
using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Pack;

/// <summary>
/// dotnet pack of an asm library, mirroring dotnet/sdk's GivenThatWeWantToPackASimpleLibrary and
/// GivenThatWeWantToPackAHelloWorldProject (Microsoft.NET.Pack.Tests): the package's metadata,
/// IsPackable, the default configuration, pack --no-build, and GeneratePackageOnBuild. The
/// package layouts themselves (runtimes/, include/, build/) are PackageTests' subject.
/// </summary>
/// <remarks>
/// Each test packs into its own folder (<c>-o</c>, or PackageOutputPath) inside its copy, and
/// reads the .nupkg as a zip: no package reaches the local feed or the NuGet cache, which the
/// tests running in parallel share.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPackAnAsmLibrary(SdkUnderTest sdk)
{
    /// <summary>The four RIDs of these projects: both object formats' x64 and ARM64 builds, from either syntax.</summary>
    private const string FourRids = "linux-x64;win-x64;osx-arm64;linux-arm64";

    /// <summary>The library's file of each of <see cref="FourRids"/> in a package, sorted.</summary>
    private static readonly string[] FourRidLibraries =
    [
        "runtimes/linux-arm64/native/libadd.so",
        "runtimes/linux-x64/native/libadd.so",
        "runtimes/osx-arm64/native/libadd.dylib",
        "runtimes/win-x64/native/add.dll",
    ];

    /// <summary>
    /// The NuGet metadata properties reach the .nuspec as in any .NET package: id, version,
    /// authors, description, license expression, tags, project and repository URLs, copyright,
    /// and a readme the package carries.
    /// </summary>
    [Fact]
    public void It_packs_the_package_metadata()
    {
        var project = new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" };
        project.Properties["PackageId"] = "Test.Mirror.Metadata";
        project.Properties["Version"] = "2.3.4";
        project.Properties["Authors"] = "AsmFoundation tests";
        project.Properties["Description"] = "A library packed by the mirrored pack tests.";
        project.Properties["PackageLicenseExpression"] = "MIT";
        project.Properties["PackageTags"] = "asm;nasm";
        project.Properties["PackageProjectUrl"] = "https://asmfoundation.github.io/AsmSdk/";
        project.Properties["RepositoryUrl"] = "https://github.com/AsmFoundation/AsmSdk";
        project.Properties["RepositoryType"] = "git";
        project.Properties["Copyright"] = "Copyright AsmFoundation";
        project.Properties["PackageReadmeFile"] = "README.md";
        TestAsset asset = sdk.CreateTestProject(project)
            .WithFile("README.md", "# Test.Mirror.Metadata\n")
            .WithProjectChanges(xml => xml.Root!.Add(new XElement("ItemGroup",
                new XElement("None", new XAttribute("Update", "README.md"), new XAttribute("Pack", "true"), new XAttribute("PackagePath", "\\")))));
        string output = Path.Combine(asset.Root, "packages");

        new PackCommand(sdk, asset).Execute("-o", output).ShouldPass();

        string package = Path.Combine(output, "Test.Mirror.Metadata.2.3.4.nupkg");
        XElement metadata = Nuspec(package).Elements().Single(e => e.Name.LocalName == "metadata");
        Assert.Equal("Test.Mirror.Metadata", Value(metadata, "id"));
        Assert.Equal("2.3.4", Value(metadata, "version"));
        Assert.Equal("AsmFoundation tests", Value(metadata, "authors"));
        Assert.Equal("A library packed by the mirrored pack tests.", Value(metadata, "description"));
        Assert.Equal("MIT", Value(metadata, "license"));
        Assert.Equal("expression", Child(metadata, "license").Attribute("type")?.Value);
        Assert.Equal("asm nasm", Value(metadata, "tags"));
        Assert.Equal("https://asmfoundation.github.io/AsmSdk/", Value(metadata, "projectUrl"));
        Assert.Equal("https://github.com/AsmFoundation/AsmSdk", Child(metadata, "repository").Attribute("url")?.Value);
        Assert.Equal("git", Child(metadata, "repository").Attribute("type")?.Value);
        Assert.Equal("Copyright AsmFoundation", Value(metadata, "copyright"));
        Assert.Equal("README.md", Value(metadata, "readme"));
        Assert.Contains("README.md", Entries(package));
    }

    /// <summary>IsPackable=false: dotnet pack succeeds and writes no package, as for a .NET project.</summary>
    [Fact]
    public void It_packs_nothing_when_IsPackable_is_false()
    {
        var project = new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" };
        project.Properties["IsPackable"] = "false";
        TestAsset asset = sdk.CreateTestProject(project);
        string output = Path.Combine(asset.Root, "packages");

        new PackCommand(sdk, asset).Execute("-o", output).ShouldPass();

        Assert.False(Directory.Exists(output) && Directory.EnumerateFiles(output, "*.nupkg").Any(), "a package was written");
    }

    /// <summary>
    /// dotnet pack without -c packs a Release build (the CLI's default for pack since .NET 8,
    /// which an asm project follows), and builds no Debug.
    /// </summary>
    [Fact]
    public void It_packs_in_release_by_default()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" });

        new PackCommand(sdk, asset).Execute("-o", Path.Combine(asset.Root, "packages")).ShouldPass();

        asset.OutputFolder("Release", "freestanding", "linux-x64").ShouldHaveFiles("libadd.so");
        Assert.False(asset.Folder("bin", "Debug").Exists, "pack built Debug, not its default Release");
    }

    /// <summary>
    /// dotnet pack --no-build packs what a build wrote, for every RID (the shape CI uses: build
    /// and test once, then pack exactly that; docs/guide/ci-and-release.md).
    /// </summary>
    [Fact]
    public void It_packs_without_building_what_a_build_wrote()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = FourRids });
        new BuildCommand(sdk, asset).Execute("-c", "Release").ShouldPass();
        string output = Path.Combine(asset.Root, "packages");

        new PackCommand(sdk, asset).Execute("--no-build", "-c", "Release", "-o", output).ShouldPass();

        // PackageId defaults to AssemblyName ("add"), as in .NET.
        Assert.Equal(FourRidLibraries, Entries(Path.Combine(output, "add.1.0.0.nupkg")).Where(e => e.StartsWith("runtimes/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// dotnet pack --no-build before any build fails with ASM0057, which names the RID, the
    /// missing file and the fix (build with the same configuration first), as ASM0092 does for
    /// dotnet run --no-build. Until the round of 2026-11-27 the message was NuGet's own "Could not
    /// find a part of the path", without a code (.NET says NU5026 for its missing assembly).
    /// </summary>
    [Fact]
    public void It_fails_to_pack_without_building_before_any_build()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64" });
        new RestoreCommand(sdk, asset).Execute().ShouldPass();
        string output = Path.Combine(asset.Root, "packages");

        new PackCommand(sdk, asset).Execute("--no-build", "-o", output)
            .ShouldFail()
            .ShouldReport("ASM0057")
            .ShouldHaveStdOutContaining("Lib has no Release build of linux-x64 to pack (libadd.so missing")
            .ShouldHaveStdOutContaining("dotnet build -c Release");

        Assert.False(Directory.Exists(output) && Directory.EnumerateFiles(output, "*.nupkg").Any(), "a package was written");
    }

    /// <summary>
    /// GeneratePackageOnBuild=true packs once, after every RID was built: one package with each
    /// RID's library. Until this test, each RID's inner build packed too, all at once, and the
    /// build failed with "The process cannot access the file" (CHANGELOG, Fixed).
    /// </summary>
    [Fact]
    public void It_packs_once_on_build_with_GeneratePackageOnBuild()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = FourRids });
        string output = Path.Combine(asset.Root, "packages") + Path.DirectorySeparatorChar;

        new BuildCommand(sdk, asset).Execute("-c", "Release", "-p:GeneratePackageOnBuild=true", $"-p:PackageOutputPath={output}").ShouldPass();

        // One package (PackageId defaults to AssemblyName, "add"), with every RID's library.
        Assert.Equal(["add.1.0.0.nupkg"], Directory.GetFiles(output).Select(f => Path.GetFileName(f)));
        Assert.Equal(FourRidLibraries, Entries(Path.Combine(output, "add.1.0.0.nupkg")).Where(e => e.StartsWith("runtimes/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A build for one RID (<c>-r</c>) with GeneratePackageOnBuild=true builds that RID and
    /// writes no package, as <c>dotnet build -f</c> of a multi-targeted .NET project does: a
    /// package holds every RID, and only the build without a RID builds them all.
    /// </summary>
    [Fact]
    public void It_writes_no_package_on_a_build_for_one_runtime_identifier()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = FourRids });
        string output = Path.Combine(asset.Root, "packages") + Path.DirectorySeparatorChar;

        new BuildCommand(sdk, asset).Execute("-c", "Release", "-r", "linux-x64", "-p:GeneratePackageOnBuild=true", $"-p:PackageOutputPath={output}").ShouldPass();

        asset.OutputFolder("Release", "freestanding", "linux-x64").ShouldHaveFiles("libadd.so");
        Assert.False(Directory.Exists(output) && Directory.EnumerateFiles(output, "*.nupkg").Any(), "a package was written");
    }

    /// <summary>The entries of a package, with "/" separators.</summary>
    /// <param name="package">The .nupkg file.</param>
    /// <returns>Every entry's full name.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is not a zip archive.</exception>
    internal static List<string> Entries(string package)
    {
        using ZipArchive zip = ZipFile.OpenRead(package);
        return zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
    }

    /// <summary>The root element of a package's .nuspec.</summary>
    /// <param name="package">The .nupkg file.</param>
    /// <returns>The &lt;package&gt; element.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The file is not a zip archive.</exception>
    /// <exception cref="InvalidOperationException">The package has no .nuspec at its root, or more than one.</exception>
    private static XElement Nuspec(string package)
    {
        using ZipArchive zip = ZipFile.OpenRead(package);
        ZipArchiveEntry nuspec = zip.Entries.Single(e => !e.FullName.Contains('/') && e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        using Stream stream = nuspec.Open();
        return XDocument.Load(stream).Root!;
    }

    /// <summary>One child element of the nuspec's metadata, by local name (the nuspec's namespace varies by schema version).</summary>
    /// <param name="metadata">The &lt;metadata&gt; element.</param>
    /// <param name="name">The child's local name.</param>
    /// <returns>The element.</returns>
    /// <exception cref="InvalidOperationException">No such element, or more than one.</exception>
    private static XElement Child(XElement metadata, string name) => metadata.Elements().Single(e => e.Name.LocalName == name);

    /// <summary>The text of one child element of the nuspec's metadata.</summary>
    /// <param name="metadata">The &lt;metadata&gt; element.</param>
    /// <param name="name">The child's local name.</param>
    /// <returns>Its value.</returns>
    /// <exception cref="InvalidOperationException">No such element, or more than one.</exception>
    private static string Value(XElement metadata, string name) => Child(metadata, name).Value;
}
