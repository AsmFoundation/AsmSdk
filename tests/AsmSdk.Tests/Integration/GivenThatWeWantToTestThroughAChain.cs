using System.Text.Json.Nodes;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// <c>dotnet test</c> of an xunit v3 test project that calls asm code two packages down (the
/// asm package, a C# wrapper package), on both test platforms: Microsoft.Testing.Platform and
/// VSTest. The test host finds the asm library the way the app does, through the test project's
/// deps.json. Mirrors dotnet/sdk's GivenDotnetTestBuildsAndRunsTestfromCsproj (dotnet.Tests),
/// with native code under the tests.
/// </summary>
/// <remarks>
/// The packages are the asmnet template's own pins (src/AsmFoundation.Templates, the tests
/// project): <c>xunit.v3.mtp-v2</c> 4.0.3 for the testing platform; <c>xunit.v3.mtp-off</c>
/// 4.0.3, <c>xunit.runner.visualstudio</c> 4.0.1 and <c>Microsoft.NET.Test.Sdk</c> 18.11.0 for
/// VSTest. The testing platform's <c>dotnet test</c> needs <c>"test": { "runner":
/// "Microsoft.Testing.Platform" }</c> in global.json from the .NET 10 SDK on, which the copy's
/// global.json gets for that test only.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToTestThroughAChain(SdkUnderTest sdk)
{
    /// <summary>The test that calls the chain: 40 + 2 through the wrapper package, computed by the asm library.</summary>
    private const string TestSource = """
        // Written by GivenThatWeWantToTestThroughAChain: one test through the wrapper package.
        namespace Chain.Tests
        {
            /// <summary>The chain's one test.</summary>
            public class ChainTests
            {
                /// <summary>The asm code two packages down adds.</summary>
                [Xunit.Fact]
                public void The_asm_code_two_packages_down_adds()
                {
                    Xunit.Assert.Equal(42, global::Chain.Wrap.Api.Add(40, 2));
                }
            }
        }

        """;

    /// <summary>
    /// On Microsoft.Testing.Platform (<c>xunit.v3.mtp-v2</c>), <c>dotnet test --project</c> runs
    /// the one test, which passes: the test executable loaded this machine's build of the asm
    /// library.
    /// </summary>
    [Fact]
    public void It_runs_tests_on_the_testing_platform_that_call_the_asm_code_two_packages_down()
    {
        ChainAsset chain = ChainWithTests(["xunit.v3.mtp-v2/4.0.3"]);
        UseTestingPlatform(chain);
        chain.PackRequired();

        sdk.DotnetCommandIn(chain.ProjectFolder("Tests"), ["test", "--project", chain.ProjectFile("Tests")])
            .ShouldPass()
            .ShouldHaveStdOutContaining("succeeded: 1");
    }

    /// <summary>
    /// On VSTest (<c>xunit.v3.mtp-off</c> with <c>xunit.runner.visualstudio</c> and
    /// <c>Microsoft.NET.Test.Sdk</c>), a plain <c>dotnet test</c> runs the one test, which passes:
    /// the test host loaded this machine's build of the asm library.
    /// </summary>
    [Fact]
    public void It_runs_tests_on_vstest_that_call_the_asm_code_two_packages_down()
    {
        ChainAsset chain = ChainWithTests(["Microsoft.NET.Test.Sdk/18.11.0", "xunit.runner.visualstudio/4.0.1", "xunit.v3.mtp-off/4.0.3"]);
        chain.PackRequired();

        CommandResult test = sdk.DotnetIn(chain.ProjectFolder("Tests"), ["test", chain.ProjectFile("Tests")]).ShouldPass();
        Assert.Matches(@"Passed:\s+1\b", test.StdOut);
    }

    /// <summary>
    /// The chain both tests share: an asm package, a C# wrapper package, and a test project in
    /// place of an app, which references the wrapper by version and the test packages given.
    /// </summary>
    /// <param name="packages">The test packages, each "id/version".</param>
    /// <param name="testMethod">The calling test (filled in by the compiler), which names the copy and its version, as <see cref="SdkUnderTest.CreateChain"/> would from inside the test.</param>
    /// <returns>The chain, not packed yet.</returns>
    /// <exception cref="IOException">The copy cannot be written.</exception>
    private ChainAsset ChainWithTests(string[] packages, [System.Runtime.CompilerServices.CallerMemberName] string testMethod = "") =>
        TestAssetsManager.CreateChain(sdk, nameof(GivenThatWeWantToTestThroughAChain), testMethod, null)
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("Tests", DotnetLanguage.CSharp, [new("Wrap")], configure: tests =>
            {
                // xunit v3 writes the entry point itself: the chain's Program.cs goes.
                tests.Sources.Clear();
                tests.Sources.Add(("ChainTests.cs", TestSource));
                foreach (string package in packages)
                {
                    string[] parts = package.Split('/');
                    tests.References.Add(TestReference.Package(parts[0], parts[1]));
                }
            });

    /// <summary>Opts the copy's dotnet test into Microsoft.Testing.Platform: <c>"test": { "runner": "Microsoft.Testing.Platform" }</c> in its root global.json.</summary>
    /// <param name="chain">The chain whose copy it is.</param>
    /// <exception cref="IOException">The global.json cannot be read or written.</exception>
    private static void UseTestingPlatform(ChainAsset chain)
    {
        string file = Path.Combine(chain.ProjectsFolder, "global.json");
        JsonNode json = JsonNode.Parse(File.ReadAllText(file))!;
        json["test"] = new JsonObject { ["runner"] = "Microsoft.Testing.Platform" };
        File.WriteAllText(file, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
