using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;
using static AsmSdk.Tests.TestFrameworkTests.GivenThatWeWantToCopyTestAssets;

namespace AsmSdk.Tests.Build;

/// <summary>
/// The ways a project names AsmFoundation.Sdk and its version, all resolved by NuGet's MSBuild
/// SDK resolver, mirroring dotnet/sdk's GivenThatWeWantToBuildWithGlobalJson
/// (Microsoft.NET.Build.Tests) and Microsoft.DotNet.MSBuildSdkResolver.Tests: each form builds
/// the same library, and a project that gives no version anywhere fails with MSBuild's own
/// message.
/// </summary>
/// <remarks>
/// The copies' root global.json pins the version under test (msbuild-sdks), as
/// tests/projects/global.json does; the forms that carry their own version get a global.json
/// without the pin, so the version in the project is the only one there is.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToBuildWithGlobalJson(SdkUnderTest sdk)
{
    /// <summary>What the project XML of a row says where the version under test goes (replaced before writing).</summary>
    private const string Placeholder = "VERSION";

    /// <summary>
    /// Each way of naming the SDK and its version builds the library: the global.json pin (the
    /// repository's own form), the version in the Sdk attribute (the templates' form), an Sdk
    /// element, and explicit Sdk.props and Sdk.targets imports.
    /// </summary>
    /// <param name="form">The form's name, for the test's folder.</param>
    /// <param name="projectXml">The project file, with VERSION for the version under test.</param>
    /// <param name="pinInGlobalJson">Whether global.json keeps its msbuild-sdks pin.</param>
    [Theory]
    [InlineData("global-json", "<Project Sdk=\"AsmFoundation.Sdk\"><PropertyGroup><AssemblyName>lib</AssemblyName></PropertyGroup></Project>", true)]
    [InlineData("sdk-attribute", "<Project Sdk=\"AsmFoundation.Sdk/VERSION\"><PropertyGroup><AssemblyName>lib</AssemblyName></PropertyGroup></Project>", false)]
    [InlineData("sdk-element", "<Project><Sdk Name=\"AsmFoundation.Sdk\" Version=\"VERSION\" /><PropertyGroup><AssemblyName>lib</AssemblyName></PropertyGroup></Project>", false)]
    [InlineData("imports", "<Project><Import Project=\"Sdk.props\" Sdk=\"AsmFoundation.Sdk\" Version=\"VERSION\" /><PropertyGroup><AssemblyName>lib</AssemblyName></PropertyGroup><Import Project=\"Sdk.targets\" Sdk=\"AsmFoundation.Sdk\" Version=\"VERSION\" /></Project>", false)]
    public void It_builds_with_each_way_of_naming_the_sdk(string form, string projectXml, bool pinInGlobalJson)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib" }, form)
            .WithFile("Lib.asmproj", projectXml.Replace(Placeholder, sdk.Version, StringComparison.Ordinal));
        if (!pinInGlobalJson)
        {
            asset.WithFile("../global.json", "{ }\n");
        }

        new BuildCommand(sdk, asset).Execute().ShouldPass();

        asset.OutputFolder("Debug", "freestanding", Repo.HostRid).ShouldHaveFiles(Library(Repo.HostRid, "lib"));
    }

    /// <summary>
    /// A project that names the SDK without a version, with no global.json pin either, fails
    /// with MSBuild's MSB4236 (the SDK could not be found), not with an error of the SDK's own.
    /// </summary>
    [Fact]
    public void It_fails_when_no_version_is_given_anywhere()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib" })
            .WithFile("../global.json", "{ }\n");

        new BuildCommand(sdk, asset).Execute().ShouldFail().ShouldReport("MSB4236");
    }
}
