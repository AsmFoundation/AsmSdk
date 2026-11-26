using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.TestFrameworkTests;

/// <summary>
/// The test framework's copies (TestFramework/TestAssetsManager), checked on their own as
/// dotnet/sdk checks its test infrastructure (Microsoft.NET.Infrastructure.Tests): a mirrored
/// test is only as isolated as its copy, so the copy's closure, root files and folder names are
/// tests' business too.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture); its packed SDK builds the written project.</param>
public sealed class GivenThatWeWantToCopyTestAssets(SdkUnderTest sdk)
{
    /// <summary>
    /// A copy holds the project and every project it references, at the same relative places
    /// (NetConsumer references Everywhere, which references EverywhereStatic), without the
    /// originals' build outputs.
    /// </summary>
    [Fact]
    public void It_copies_the_project_and_its_references_without_build_outputs()
    {
        TestAsset asset = sdk.CopyTestAsset("NetConsumer");

        string projects = Path.Combine(asset.Root, "tests", "projects");
        Assert.Equal(["Everywhere", "EverywhereStatic", "NetConsumer"],
            Directory.GetDirectories(projects).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(projects, "Everywhere", "Everywhere.asmproj")));
        Assert.Empty(Directory.GetDirectories(asset.Root, "bin", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetDirectories(asset.Root, "obj", SearchOption.AllDirectories));
        Assert.Equal(Path.Combine(projects, "NetConsumer", "NetConsumer.csproj"), asset.ProjectFile);
    }

    /// <summary>
    /// A project that points into samples/ three levels up (MultiRefSingle references
    /// Hello.Static) gets that sample beside it, at the place the path names, with the samples'
    /// own root files: building the copy never builds the original sample in place.
    /// </summary>
    [Fact]
    public void It_mirrors_a_sample_the_project_points_into()
    {
        TestAsset asset = sdk.CopyTestAsset("MultiRefSingle");

        Assert.True(File.Exists(Path.Combine(asset.Root, "samples", "Hello.Static", "Hello.Static.asmproj")));
        Assert.True(File.Exists(Path.Combine(asset.Root, "samples", "global.json")));
        Assert.True(File.Exists(Path.Combine(asset.Root, "samples", "Directory.Build.props")));
    }

    /// <summary>
    /// The root files keep their meaning in the copy, which sits deeper than the originals: the
    /// relative local feed of tests/projects/nuget.config becomes the absolute artifacts/packages,
    /// and global.json still pins the SDK version under test.
    /// </summary>
    [Fact]
    public void It_makes_the_root_files_paths_absolute()
    {
        TestAsset asset = sdk.CopyTestAsset("Everywhere");

        string root = Path.Combine(asset.Root, "tests", "projects");
        string nuget = File.ReadAllText(Path.Combine(root, "nuget.config"));
        Assert.Contains($"value=\"{Path.Combine(Repo.Artifacts, "packages").Replace('\\', '/')}\"", nuget, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("../", nuget, StringComparison.Ordinal);
        Assert.Contains(sdk.Version, File.ReadAllText(Path.Combine(root, "global.json")), StringComparison.Ordinal);
        Assert.DoesNotContain("MSBuildThisFileDirectory)../", File.ReadAllText(Path.Combine(root, "Directory.Build.props")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Each theory row gets a folder of its own, and a folder name stays short (MAX_PATH) and
    /// says which test owns it (test.txt).
    /// </summary>
    /// <param name="identifier">The row's identifier.</param>
    [Theory]
    [InlineData("freestanding")]
    [InlineData("libc")]
    public void It_gives_each_row_a_folder_of_its_own(string identifier)
    {
        TestAsset asset = sdk.CopyTestAsset("Everywhere", identifier);

        string name = Path.GetFileName(asset.Root);
        Assert.True(name.Length <= 41, $"{name} is longer than 41 characters");
        // The method's name cut to the room the hash leaves (41 - 8 - 1 = 32 characters).
        Assert.Matches("^It_gives_each_row_a_folder_of_it-[0-9a-f]{8}$", name);
        Assert.Equal($"GivenThatWeWantToCopyTestAssets.It_gives_each_row_a_folder_of_its_own({identifier})",
            File.ReadAllText(Path.Combine(asset.Root, "test.txt")).Trim());
        string other = identifier == "libc" ? "freestanding" : "libc";
        Assert.NotEqual(asset.Root, sdk.CopyTestAsset("Everywhere", other).Root);
    }

    /// <summary>
    /// A project written by a test (TestAsmProject, the asmlib template's add_ints) builds with
    /// the packed SDK for this machine, from the root files written beside it.
    /// </summary>
    [Fact]
    public void It_builds_a_project_written_by_the_test()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Written", AssemblyName = "written" });

        new BuildCommand(sdk, asset).Execute().ShouldPass();

        asset.OutputFolder("Debug", "freestanding", Repo.HostRid).ShouldHaveFiles(Library(Repo.HostRid, "written"));
    }

    /// <summary>The shared library's file name an asm project builds for a RID.</summary>
    /// <param name="rid">The RID.</param>
    /// <param name="name">The AssemblyName.</param>
    /// <returns>name.dll, libname.so or libname.dylib.</returns>
    internal static string Library(string rid, string name) =>
        rid.StartsWith("win", StringComparison.Ordinal) ? $"{name}.dll"
        : rid.StartsWith("osx", StringComparison.Ordinal) ? $"lib{name}.dylib"
        : $"lib{name}.so";
}
