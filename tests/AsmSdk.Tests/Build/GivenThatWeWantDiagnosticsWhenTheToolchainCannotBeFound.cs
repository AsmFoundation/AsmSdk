using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// What a build says when its toolchain is not there or not named right, mirroring dotnet/sdk's
/// GivenThatWeWantDiagnosticsWhenPackageCannotBeFound (Microsoft.NET.Build.Tests): the
/// toolchain is AsmSdk's own package that a project cannot build without, and these errors
/// name the fix. None of these codes was raised by the end-to-end suite (2026-11-26 coverage
/// report); ASM0004 and ASM0006 came in the round of 2026-11-27.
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

    /// <summary>
    /// A toolchain without llvm-mc (the 0.1.0 packages had none) cannot assemble a GNU-syntax
    /// source: an ARM64 build of the asmlib pair, whose add.s is the only source it compiles,
    /// fails with ASM0004, which names the source and the toolchain version that has llvm-mc.
    /// </summary>
    /// <remarks>
    /// The folder holds empty files named like the three tools ASM0001 checks for, so the build
    /// gets past that check; ASM0004 stops it before any tool would run, so their content never
    /// matters.
    /// </remarks>
    [Fact]
    public void It_reports_ASM0004_for_a_gnu_source_without_llvm_mc()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", RuntimeIdentifiers = "linux-arm64" });
        string tools = Directory.CreateDirectory(Path.Combine(asset.Root, "no-llvm-mc")).FullName;
        string exe = OperatingSystem.IsWindows() ? ".exe" : "";
        foreach (string tool in new[] { "nasm", "lld", "llvm-ar" })
        {
            File.WriteAllBytes(Path.Combine(tools, tool + exe), []);
        }

        asset.WithProperty("AsmToolchainDirectory", tools + Path.DirectorySeparatorChar);

        new BuildCommand(sdk, asset).Execute().ShouldFail()
            .ShouldReport("ASM0004")
            .ShouldHaveStdOutContaining("add.s is GNU-syntax assembly for llvm-mc");
    }

    /// <summary>
    /// A build machine the toolchain packages do not cover (an Intel Mac, a musl Linux: AsmHostRid
    /// names one here) fails at once with ASM0006, which names the machine and the two ways out:
    /// the system's own tools, or a supported machine's tools that run here.
    /// </summary>
    [Fact]
    public void It_reports_ASM0006_on_a_machine_without_a_bundled_toolchain()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib" });

        new BuildCommand(sdk, asset).Execute("-p:AsmHostRid=osx-x64").ShouldFail()
            .ShouldReport("ASM0006")
            .ShouldHaveStdOutContaining("There is no bundled toolchain for osx-x64 build machines");
    }
}
