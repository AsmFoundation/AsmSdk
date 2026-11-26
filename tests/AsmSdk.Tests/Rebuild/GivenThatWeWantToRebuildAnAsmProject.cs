using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;
using static AsmSdk.Tests.TestFrameworkTests.GivenThatWeWantToCopyTestAssets;

namespace AsmSdk.Tests.Rebuild;

/// <summary>
/// MSBuild's Rebuild target on an .asmproj (dotnet msbuild -t:Rebuild, what an IDE's Rebuild
/// runs), mirroring dotnet/sdk's GivenThatWeWantToRebuildAProject (Microsoft.NET.Rebuild.Tests):
/// a rebuild links again although nothing changed, and leaves the project incremental after.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToRebuildAnAsmProject(SdkUnderTest sdk)
{
    /// <summary>
    /// After a build, Rebuild writes the library again (its timestamp, set back by the test,
    /// moves forward), and a plain build right after it leaves the library as it is.
    /// </summary>
    [Fact]
    public void It_links_again_then_stays_incremental()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "lib" });
        new BuildCommand(sdk, asset).Execute().ShouldPass();
        string library = Path.Combine(asset.OutputFolder("Debug", "freestanding", Repo.HostRid).FullName, Library(Repo.HostRid, "lib"));
        var old = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(library, old);

        new RebuildCommand(sdk, asset).Execute().ShouldPass();
        DateTime rebuilt = File.GetLastWriteTimeUtc(library);
        Assert.True(rebuilt > old, "Rebuild did not write the library again");

        new BuildCommand(sdk, asset).Execute().ShouldPass();
        Assert.Equal(rebuilt, File.GetLastWriteTimeUtc(library));
    }
}
