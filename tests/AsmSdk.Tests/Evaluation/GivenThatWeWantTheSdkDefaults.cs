using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Evaluation;

/// <summary>
/// The properties an .asmproj gets without setting them, read from the evaluated project
/// (MSBuild's -getProperty) as dotnet/sdk reads them with its GetValuesCommand: no target runs,
/// nothing is assembled, so a changed default fails here before any build would show it.
/// </summary>
/// <remarks>
/// The project is the asmlib template's (TestAsmProject's defaults), written by the test. The
/// defaults checked are the ones AsmFoundation.Properties.targets documents at its top.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantTheSdkDefaults(SdkUnderTest sdk)
{
    /// <summary>A project that names no framework targets freestanding (no C library), the SDK's default runtime.</summary>
    [Fact]
    public void It_targets_freestanding_by_default()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib" });

        Assert.Equal(["freestanding"], new GetValuesCommand(sdk, asset, "TargetFramework").GetValues());
    }

    /// <summary>The bundled toolchain and the platform layer (ImplicitUsings) are on unless the project turns them off.</summary>
    [Fact]
    public void It_uses_the_bundled_toolchain_and_implicit_usings()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib" });

        Assert.Equal(["Bundled"], new GetValuesCommand(sdk, asset, "AsmToolchain").GetValues());
        Assert.Equal(["enable"], new GetValuesCommand(sdk, asset, "ImplicitUsings").GetValues());
    }

    /// <summary>
    /// The assembler gets DEBUG or RELEASE, FREESTANDING or LIBC, and the RID's platform symbols
    /// (WINDOWS / LINUX / MACOS, MUSL, X64 / ARM64) on top of the project's own: what the
    /// sources' <c>%ifdef</c> and <c>.ifdef</c> branch on.
    /// </summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="framework">The framework.</param>
    /// <param name="rid">The RID.</param>
    /// <param name="expected">The symbols that must be defined, ';'-separated.</param>
    /// <param name="absent">Symbols that must not be, ';'-separated.</param>
    [Theory]
    [InlineData("Debug", "freestanding", "linux-x64", "DEBUG;FREESTANDING;LINUX;X64", "RELEASE;LIBC;MUSL;WINDOWS;ARM64")]
    [InlineData("Release", "libc", "win-arm64", "RELEASE;LIBC;WINDOWS;ARM64", "DEBUG;FREESTANDING;LINUX;X64")]
    [InlineData("Release", "libc", "linux-musl-x64", "RELEASE;LIBC;LINUX;MUSL;X64", "WINDOWS;MACOS;ARM64")]
    [InlineData("Debug", "freestanding", "osx-arm64", "DEBUG;FREESTANDING;MACOS;ARM64", "LINUX;WINDOWS;X64")]
    public void It_defines_the_configuration_framework_and_platform_symbols(string configuration, string framework, string rid, string expected, string absent)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", Properties = { ["DefineConstants"] = "MINE" } }, $"{configuration}-{framework}-{rid}");

        IReadOnlyList<string> symbols = new GetValuesCommand(sdk, asset, "DefineConstants")
            .GetValues($"-p:Configuration={configuration}", $"-p:TargetFramework={framework}", $"-p:RuntimeIdentifier={rid}");

        Assert.Superset(expected.Split(';').Append("MINE").ToHashSet(), symbols.ToHashSet());
        Assert.Empty(absent.Split(';').Intersect(symbols));
    }

    /// <summary>
    /// An executable is never an executable to the managed SDK: OutputType=Exe is captured as the
    /// SDK's own output kind and OutputType becomes Library, so .NET writes no apphost or
    /// runtimeconfig.json for a managed entry point that does not exist.
    /// </summary>
    [Fact]
    public void It_hides_an_executable_from_the_managed_sdk()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Prog", OutputType = "Exe" });

        Assert.Equal(["Library"], new GetValuesCommand(sdk, asset, "OutputType").GetValues());
        Assert.Equal(["Executable"], new GetValuesCommand(sdk, asset, "_AsmOutputKind").GetValues());
    }
}
