using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// A build in MSBuild 18's experimental multithreaded mode (<c>-mt</c>), where projects build on
/// threads of one process instead of separate nodes, mirroring the intent of dotnet/sdk's
/// *MultiThreading task tests (Microsoft.NET.Build.Tasks.Tests): the SDK's targets and tasks
/// must work there too, as .NET's own do.
/// </summary>
/// <remarks>
/// The .NET app NetConsumer references the asm library Everywhere (eight RIDs), which links
/// EverywhereStatic: many projects building at once, the case the mode exists for. Skipped with
/// the reason on an SDK whose MSBuild has no -mt.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToBuildWithMultithreadedMSBuild(SdkUnderTest sdk)
{
    /// <summary>The app and its asm references build with -mt, and the app's output carries the library for this machine.</summary>
    [Fact]
    public void It_builds_an_app_with_asm_references()
    {
        if (sdk.SdkVersion().Major < 11)
        {
            Assert.Skip($"SDK {sdk.SdkVersion()}'s MSBuild has no multithreaded mode (-mt is MSBuild 18's, the .NET 11 SDK's)");
        }

        TestAsset asset = sdk.CopyTestAsset("NetConsumer");

        new BuildCommand(sdk, asset).Execute("-mt").ShouldPass();

        Assert.NotEmpty(Directory.GetFiles(asset.Path("bin"), "*everywhere*", SearchOption.AllDirectories));
    }
}
