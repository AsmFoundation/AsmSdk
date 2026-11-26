using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;
using static AsmSdk.Tests.TestFrameworkTests.GivenThatWeWantToCopyTestAssets;

namespace AsmSdk.Tests.Build;

/// <summary>
/// The SDK's settings given from Directory.Build.props and Directory.Build.targets rather than
/// the project, as a repository with many projects gives them, mirroring dotnet/sdk's
/// GivenThatWeWantToSetPropertiesInDirectoryBuildProps (Microsoft.NET.Build.Tests).
/// </summary>
/// <remarks>
/// Directory.Build.props is imported at the very start (before the project body), and
/// Directory.Build.targets at the end (by Microsoft.Common.targets, inside the .NET SDK's
/// targets): the second case checks the SDK still sees a setting made that late.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToSetPropertiesInDirectoryBuildProps(SdkUnderTest sdk)
{
    /// <summary>
    /// RIDs and assembler symbols from Directory.Build.props reach the build: both RIDs are
    /// built, and the symbol is defined.
    /// </summary>
    [Fact]
    public void It_takes_rids_and_symbols_from_directory_build_props()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "lib" })
            .WithFile("Directory.Build.props", """
                <Project>
                  <!-- The copy's root props (TreatWarningsAsErrors, the package folder) still apply. -->
                  <Import Project="$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))" />
                  <PropertyGroup>
                    <RuntimeIdentifiers>linux-x64;win-x64</RuntimeIdentifiers>
                    <DefineConstants>$(DefineConstants);FROM_PROPS</DefineConstants>
                  </PropertyGroup>
                </Project>
                """);

        new BuildCommand(sdk, asset).Execute().ShouldPass();

        asset.OutputFolder("Debug", "freestanding", "linux-x64").ShouldHaveFiles(Library("linux-x64", "lib"));
        asset.OutputFolder("Debug", "freestanding", "win-x64").ShouldHaveFiles(Library("win-x64", "lib"));
        Assert.Contains("FROM_PROPS", new GetValuesCommand(sdk, asset, "DefineConstants").GetValues("-p:RuntimeIdentifier=linux-x64"));
    }

    /// <summary>
    /// An AssemblyName set in Directory.Build.targets comes after the output's name is fixed
    /// (TargetName), as in .NET, where it renames nothing either: every output keeps the one
    /// name, the binary, its import library, the C header and the API file alike. Until
    /// 2026-11-26 the last three took the late name while the binary kept the first, so the
    /// import library and the bindings named a library that did not exist.
    /// </summary>
    [Fact]
    public void It_names_every_output_alike_when_directory_build_targets_sets_the_assembly_name()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "lib" })
            .WithFile("Directory.Build.targets", """
                <Project>
                  <PropertyGroup>
                    <AssemblyName>fromtargets</AssemblyName>
                  </PropertyGroup>
                </Project>
                """);

        new BuildCommand(sdk, asset).Execute().ShouldPass();

        DirectoryInfo output = asset.OutputFolder("Debug", "freestanding", Repo.HostRid);
        output.ShouldHaveFiles(Library(Repo.HostRid, "lib"), "lib.h", "lib.api.json");
        Assert.Empty(output.GetFiles("fromtargets*"));
    }
}
