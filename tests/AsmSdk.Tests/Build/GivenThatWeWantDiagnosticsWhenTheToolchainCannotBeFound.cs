using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// What a build says when its toolchain is not there or not named right, mirroring dotnet/sdk's
/// GivenThatWeWantDiagnosticsWhenPackageCannotBeFound (Microsoft.NET.Build.Tests): the
/// toolchain is AsmSdk's own package that a project cannot build without, and these errors
/// name the fix. Neither code was raised by the end-to-end suite (2026-11-26 coverage report).
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantDiagnosticsWhenTheToolchainCannotBeFound(SdkUnderTest sdk)
{
    /// <summary>
    /// An AsmToolchain value that is neither Bundled nor System (a typo) fails with ASM0002,
    /// which names both values and the one given, before any tool runs.
    /// </summary>
    [Fact]
    public void It_reports_ASM0002_for_an_unknown_toolchain_kind()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", Properties = { ["AsmToolchain"] = "Bundeled" } });

        new BuildCommand(sdk, asset).Execute().ShouldFail()
            .ShouldReport("ASM0002")
            .ShouldHaveStdOutContaining("AsmToolchain must be 'Bundled' or 'System', not 'Bundeled'");
    }

    /// <summary>
    /// A bundled toolchain folder without the tools (AsmToolchainDirectory pointing at an empty
    /// folder, as a cache cleaned under a build would leave it) fails with ASM0001, which says
    /// how to get them back.
    /// </summary>
    [Fact]
    public void It_reports_ASM0001_when_the_bundled_tools_are_missing()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib" });
        string empty = Directory.CreateDirectory(Path.Combine(asset.Root, "no-tools")).FullName;
        // A trailing separator, as the SDK's own value has: the targets append the tools' names.
        asset.WithProperty("AsmToolchainDirectory", empty + Path.DirectorySeparatorChar);

        new BuildCommand(sdk, asset).Execute().ShouldFail()
            .ShouldReport("ASM0001")
            .ShouldHaveStdOutContaining("Run 'dotnet restore'");
    }
}
