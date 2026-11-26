using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// An asm library that targets both runtimes, freestanding and libc, as one project
/// (TargetFrameworks), mirroring dotnet/sdk's GivenThatWeWantToBuildACrossTargetedLibrary
/// (Microsoft.NET.Build.Tests), which builds a netstandard and a netcoreapp library from one
/// project and pins the whole output tree.
/// </summary>
/// <remarks>
/// tests/projects/MultiRefSingle: TargetFrameworks freestanding;libc for linux-x64, linking the
/// static library samples/Hello.Static. The copy brings that sample with it
/// (TestAssetsManager), so its build never touches the original.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToBuildACrossTargetedLibrary(SdkUnderTest sdk)
{
    /// <summary>
    /// One build gives each runtime its own folder and its own library, and nothing else:
    /// <c>bin/Release/&lt;framework&gt;/linux-x64/</c> for both frameworks (a stray or missing
    /// file fails, as OnlyHaveFiles does in the dotnet/sdk test).
    /// </summary>
    [Fact]
    public void It_builds_each_runtime_side_by_side()
    {
        TestAsset asset = sdk.CopyTestAsset("MultiRefSingle");

        new BuildCommand(sdk, asset).Execute("-c", "Release").ShouldPass();

        asset.Folder("bin", "Release").ShouldOnlyHaveFiles(
            "freestanding/linux-x64/libmultisquare.so",
            "libc/linux-x64/libmultisquare.so");
    }

    /// <summary>
    /// <c>-f</c> builds the one framework asked for, as it does for a multi-targeting .NET
    /// project: the other framework's folder is not created.
    /// </summary>
    /// <param name="framework">The framework built.</param>
    /// <param name="other">The framework that must not be built.</param>
    [Theory]
    [InlineData("freestanding", "libc")]
    [InlineData("libc", "freestanding")]
    public void It_builds_only_the_framework_asked_for(string framework, string other)
    {
        TestAsset asset = sdk.CopyTestAsset("MultiRefSingle", framework);

        new BuildCommand(sdk, asset).Execute("-c", "Release", "-f", framework).ShouldPass();

        asset.OutputFolder("Release", framework, "linux-x64").ShouldHaveFiles("libmultisquare.so");
        Assert.False(asset.OutputFolder("Release", other).Exists, $"-f {framework} also built {other}");
    }
}
