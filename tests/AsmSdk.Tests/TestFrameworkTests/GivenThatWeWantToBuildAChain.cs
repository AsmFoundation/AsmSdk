using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.TestFrameworkTests;

/// <summary>
/// The package-chain builder of the test framework (<see cref="ChainAsset"/>), proven before the
/// Integration tests stand on it: a chain in three languages packs and runs, and two chains that
/// pack the same package ids never see each other's packages, although every copy shares the
/// run's NuGet cache.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToBuildAChain(SdkUnderTest sdk)
{
    /// <summary>
    /// The chain measured by hand on 2026-11-27, now in the suite. Chain.Asm sits at the bottom.
    /// Above it are a C# wrapper (through the package's bindings) and an F# wrapper (DllImport),
    /// then a C# third level that uses both, then a C#, an F# and a VB app that take only the
    /// third level, by version. Each app prints 84 (42 through each wrapper). Every level is
    /// packed under the chain's version and depends on the level below at that version.
    /// </summary>
    [Fact]
    public void It_packs_and_runs_a_three_level_chain_in_three_languages()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("CsWrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddLibrary("FsWrap", DotnetLanguage.FSharp, [new("Asm")])
            .AddLibrary("L3", DotnetLanguage.CSharp, [new("CsWrap"), new("FsWrap")])
            .AddApp("AppCs", DotnetLanguage.CSharp, [new("L3")])
            .AddApp("AppFs", DotnetLanguage.FSharp, [new("L3")])
            .AddApp("AppVb", DotnetLanguage.VisualBasic, [new("L3")])
            .PackAll();

        Assert.Equal("chain: 84", chain.ExpectedLine("AppCs"));
        foreach (string app in new[] { "AppCs", "AppFs", "AppVb" })
        {
            chain.Build(app).ShouldPass();
            chain.RunBuilt(app).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine(app));
        }

        Assert.Equal(chain.Version, chain.Package("L3").Version);
        Assert.Equal(
            [("Chain.CsWrap", chain.Version), ("Chain.FsWrap", chain.Version)],
            chain.Package("L3").Dependencies.Select(d => (d.Id, d.Version)).Order());
    }

    /// <summary>
    /// Two chains in one test pack the same id, Chain.Asm, with different code: one adds 0, the
    /// other 1. Both share the run's NuGet cache, so the second app would get the first chain's
    /// package if the versions were alike. Each chain's version is its own, so each app prints its
    /// own answer: 42, then 43.
    /// </summary>
    [Fact]
    public void It_keeps_two_chains_that_pack_the_same_ids_apart()
    {
        ChainAsset plain = sdk.CreateChain("plain").AddAsm().AddApp("App", DotnetLanguage.CSharp, [new("Asm")]).PackAll();
        ChainAsset plusOne = sdk.CreateChain("plus-one").AddAsm(offset: 1).AddApp("App", DotnetLanguage.CSharp, [new("Asm")]).PackAll();

        // The behavior first: plain's restore fills the shared cache, so with one version for both
        // chains, plus-one's app would restore plain's package from the cache and print 42.
        // Measured as the negative control on 2026-11-28 (the version pinned to 1.0.0).
        Assert.Equal(["chain: 42", "chain: 43"], new[] { plain.ExpectedLine("App"), plusOne.ExpectedLine("App") });
        foreach (ChainAsset chain in new[] { plain, plusOne })
        {
            chain.Build("App").ShouldPass();
            chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
        }

        Assert.NotEqual(plain.Version, plusOne.Version);
    }
}
