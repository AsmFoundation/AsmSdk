using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A wrapper that takes the asm <em>package</em> with <c>PrivateAssets="all"</c> carries every
/// RID's library in its own package, under <c>runtimes/&lt;rid&gt;/native/</c>, with no dependency
/// on the asm package, so its users get the libraries from it and run: what a private
/// ProjectReference to the asm project does too
/// (<see cref="GivenThatWeWantToPackAWrapperOfAnAsmPackage"/>). It guards the one way a private
/// reference to the package can work, since such a reference flows to none of the wrapper's
/// users.
/// </summary>
/// <remarks>
/// <para>
/// A regression test since 2026-11-28. Before, it was OpenBugs OB-3 of the catalog plan
/// <c>asmsdk/plans/dotnet-integration.md</c> (found that day, measurement M1): the package held
/// only <c>lib/net10.0/Wrap.dll</c>, the pack was silent, and the app threw
/// <c>DllNotFoundException</c>. The fix is in the asm package's own targets
/// (AsmWritePackageConsumerTargets.AppendEmbedding), since a wrapper that only takes packages never
/// imports AsmFoundation.Sdk's: in the wrapper's pack they add the files NuGet resolved for the
/// wrapper's own build, at the paths they have in the asm package.
/// </para>
/// <para>
/// The wrapper's package carries none of our targets, so its users have NuGet's layout:
/// <c>BinariesCopyPath</c> on their reference to the wrapper does not move the files (the layout
/// question of OB-5).
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToEmbedAnAsmPackageInAWrapper(SdkUnderTest sdk)
{
    /// <summary>The private PackageReference packs every RID's library into the wrapper, and the wrapper's user runs.</summary>
    [Fact]
    public void It_packs_the_asm_packages_libraries_into_a_wrapper_that_takes_it_privately()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Hop.Package, Shape.Embedded)])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        NuGetPackage wrap = chain.Package("Wrap");
        Assert.DoesNotContain(wrap.Dependencies, dependency => dependency.Id == ChainAsset.PackageId("Asm"));
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), wrap.EntriesUnder("runtimes/").Order(StringComparer.Ordinal));

        chain.Build("App").ShouldPass();
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// A wrapper for two frameworks (net8.0 and net10.0) packs each library once, and its pack
    /// passes: each framework's build packs its own content, and the same file from both would be
    /// NuGet's NU5118, an error under the chain's TreatWarningsAsErrors (measured 2026-11-28 with
    /// the embedding written by hand before the fix took the first framework only). The package
    /// has an assembly per framework, no dependency on the asm package, and a net10.0 app over it
    /// runs.
    /// </summary>
    [Fact]
    public void It_packs_the_libraries_once_into_a_wrapper_for_two_frameworks()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Hop.Package, Shape.Embedded)], configure: wrap =>
            {
                wrap.TargetFramework = null;
                wrap.TargetFrameworks = "net8.0;net10.0";
            })
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        NuGetPackage wrap = chain.Package("Wrap");
        Assert.Contains("lib/net8.0/Wrap.dll", wrap.Entries);
        Assert.Contains("lib/net10.0/Wrap.dll", wrap.Entries);
        Assert.DoesNotContain(wrap.Dependencies, dependency => dependency.Id == ChainAsset.PackageId("Asm"));
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), wrap.EntriesUnder("runtimes/").Order(StringComparer.Ordinal));

        chain.Build("App").ShouldPass();
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}
