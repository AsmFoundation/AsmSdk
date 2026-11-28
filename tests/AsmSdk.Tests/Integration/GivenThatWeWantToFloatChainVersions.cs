using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A wrapper that takes the asm package by a version range or a floating version, and what that
/// gives an app two levels up, with two asm packages of one id in the feed: the chain's version
/// (add_ints answers 42) and one above it (43). NuGet resolves a range to the lowest version it
/// allows, keeps the range in the wrapper's package, and so gives the app the oldest asm package
/// in range; it resolves a floating version to the highest, and packs the version it resolved,
/// so the app gets that one. dotnet/sdk has no such test to mirror (NuGet.Client owns version
/// resolution).
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToFloatChainVersions(SdkUnderTest sdk)
{
    /// <summary>
    /// <c>[1.0.0-t…, 2.0.0)</c> on the wrapper's reference: the wrapper's package keeps the range
    /// in its dependency, and the app resolves the range's lowest version, the chain's own (42),
    /// although a newer package is in the feed.
    /// </summary>
    [Fact]
    public void It_resolves_a_range_to_the_lowest_asm_package_two_levels_down()
    {
        ChainAsset chain = ChainWithTwoAsmPackages(range: true);
        string range = $"[{chain.Version}, 2.0.0)";

        Assert.Contains(chain.Package("Wrap").Dependencies, dependency => dependency.Id == ChainAsset.PackageId("Asm") && dependency.Version == range);
        chain.Build("App").ShouldPass();
        Assert.Equal(chain.Version, GivenThatWeWantToManageChainVersionsCentrally.ResolvedVersion(AssetsFile(chain, "App"), ChainAsset.PackageId("Asm")));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining("chain: 42");
    }

    /// <summary>
    /// <c>1.0.*-*</c> on the wrapper's reference: the wrapper resolves the newest asm package
    /// (43), and its package depends on the version it resolved, so the app, which resolves the
    /// lowest version that dependency allows, gets the newest asm package too (43).
    /// </summary>
    /// <remarks>
    /// Measured 2026-11-28 (the first run of this test, which expected NuGet to pack the floating
    /// version's lower bound): pack writes the resolved version (<c>1.0.1-t…</c>), so the wrapper's
    /// users start from the asm package the wrapper was built with.
    /// </remarks>
    [Fact]
    public void It_floats_the_wrapper_to_the_newest_asm_package_and_packs_that_version()
    {
        ChainAsset chain = ChainWithTwoAsmPackages(range: false);

        Assert.Equal(chain.NextVersion(), GivenThatWeWantToManageChainVersionsCentrally.ResolvedVersion(AssetsFile(chain, "Wrap"), ChainAsset.PackageId("Asm")));
        NuGetDependency dependency = Assert.Single(chain.Package("Wrap").Dependencies, d => d.Id == ChainAsset.PackageId("Asm"));
        Assert.Equal(chain.NextVersion(), dependency.Version);
        chain.Build("App").ShouldPass();
        Assert.Equal(chain.NextVersion(), GivenThatWeWantToManageChainVersionsCentrally.ResolvedVersion(AssetsFile(chain, "App"), ChainAsset.PackageId("Asm")));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining("chain: 43");
    }

    /// <summary>
    /// Both tests' chain: the asm package at the chain's version and a second one of the same id
    /// one version up (answering 43), a C# wrapper whose reference asks for a range or a floating
    /// version, and an app over the wrapper. Everything but the app is packed.
    /// </summary>
    /// <param name="range">The range <c>[chain version, 2.0.0)</c> (true) or the floating <c>1.0.*-*</c> (false).</param>
    /// <param name="testMethod">The calling test (filled in by the compiler), which names the copy and its version.</param>
    /// <returns>The chain.</returns>
    /// <exception cref="Xunit.Sdk.XunitException">A pack failed.</exception>
    private ChainAsset ChainWithTwoAsmPackages(bool range, [System.Runtime.CompilerServices.CallerMemberName] string testMethod = "")
    {
        ChainAsset chain = TestAssetsManager.CreateChain(sdk, nameof(GivenThatWeWantToFloatChainVersions), testMethod, null);
        string next = chain.NextVersion();
        chain.AddAsm()
            .AddAsm("AsmNext", offset: 1, configure: asm =>
            {
                asm.Properties["PackageId"] = ChainAsset.PackageId("Asm");
                asm.Properties["Version"] = next;
            })
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Version: range ? $"[{chain.Version}, 2.0.0)" : "1.0.*-*")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.Pack("AsmNext").ShouldPass();
        chain.PackRequired();
        return chain;
    }

    /// <summary>A level's assets file (obj/project.assets.json).</summary>
    /// <param name="chain">The chain.</param>
    /// <param name="name">The level's name.</param>
    /// <returns>The file's path.</returns>
    private static string AssetsFile(ChainAsset chain, string name) => Path.Combine(chain.ProjectFolder(name), "obj", "project.assets.json");
}
