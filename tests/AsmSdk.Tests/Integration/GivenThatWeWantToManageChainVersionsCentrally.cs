using System.Text.Json;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A package chain in a repository that manages its versions centrally
/// (<c>Directory.Packages.props</c>): the asm project, a C# and an F# wrapper and an app restore
/// and run with no version on any reference, and transitive pinning lifts the asm package two
/// levels down to a newer version than the wrapper asks for. dotnet/sdk has no central package
/// management test to mirror (NuGet.Client owns those); this follows NuGet's documented
/// behavior, with native code at the bottom.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToManageChainVersionsCentrally(SdkUnderTest sdk)
{
    /// <summary>
    /// Every level restores from central versions: the asm project, a C# wrapper (through its
    /// bindings), an F# wrapper (with FSharp.Core named, which central management requires), and
    /// a C# app over both; the app runs through both paths.
    /// </summary>
    [Fact]
    public void It_restores_and_runs_a_chain_whose_versions_are_central()
    {
        ChainAsset chain = sdk.CreateChain()
            .ManageVersionsCentrally()
            .AddAsm()
            .AddLibrary("CsWrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddLibrary("FsWrap", DotnetLanguage.FSharp, [new("Asm")])
            .AddApp("App", DotnetLanguage.CSharp, [new("CsWrap"), new("FsWrap")]);
        chain.PackRequired();

        Assert.DoesNotContain("Version=", File.ReadAllText(chain.ProjectFile("App")), StringComparison.Ordinal);
        chain.Build("App").ShouldPass();
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// Transitive pinning: the wrapper was packed against the asm package at the chain's version
    /// (add_ints answers 42), and the app, which names only the wrapper, pins the asm package at a
    /// newer version (a second asm project packed under the same id, answering 43). The app
    /// restores the pinned version two levels down, its assets file says so, and it prints 43.
    /// </summary>
    [Fact]
    public void It_lifts_the_asm_package_two_levels_down_by_transitive_pinning()
    {
        ChainAsset chain = sdk.CreateChain().ManageVersionsCentrally(transitivePinning: true);
        string next = chain.NextVersion();
        chain.AddAsm()
            .AddAsm("AsmNext", offset: 1, configure: asm =>
            {
                // The same package id, one version up: the asm code that the pin brings in.
                asm.Properties["PackageId"] = ChainAsset.PackageId("Asm");
                asm.Properties["Version"] = next;
            })
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.Pack("AsmNext").ShouldPass();
        chain.PackRequired();

        // The wrapper is packed: now the repository pins the asm package one version up.
        chain.PinVersion(ChainAsset.PackageId("Asm"), next);
        chain.Build("App").ShouldPass();

        Assert.Equal(next, ResolvedVersion(Path.Combine(chain.ProjectFolder("App"), "obj", "project.assets.json"), ChainAsset.PackageId("Asm")));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining("chain: 43");
    }

    /// <summary>The version of a package that a restore resolved, from its assets file.</summary>
    /// <param name="assetsFile">obj/project.assets.json.</param>
    /// <param name="id">The package id.</param>
    /// <returns>The version in the first target's key for the package (<c>Chain.Asm/1.0.1-t…</c>).</returns>
    /// <exception cref="InvalidOperationException">The restore did not resolve the package.</exception>
    internal static string ResolvedVersion(string assetsFile, string id)
    {
        using JsonDocument assets = JsonDocument.Parse(File.ReadAllText(assetsFile));
        foreach (JsonProperty target in assets.RootElement.GetProperty("targets").EnumerateObject())
        {
            foreach (JsonProperty library in target.Value.EnumerateObject())
            {
                if (library.Name.StartsWith(id + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return library.Name[(id.Length + 1)..];
                }
            }
        }

        throw new InvalidOperationException($"{assetsFile} resolves no {id}");
    }
}
