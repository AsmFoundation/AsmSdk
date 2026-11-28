using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// Package sources and what NuGet's commands say about a chain: package source mapping keeps
/// the asm package to the source its prefix maps to, with a decoy package of the same id and
/// version on another source, and <c>dotnet package list --include-transitive</c> and
/// <c>dotnet nuget why</c> show the asm package's path to the app, two packages down. Mirrors
/// dotnet/sdk's GivenDotnetListPackage (dotnet.Tests) with a native package at the bottom.
/// </summary>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToMapChainSources(SdkUnderTest sdk)
{
    /// <summary>
    /// A second source, listed first and mapped to nothing, holds a decoy <c>Chain.Asm</c> of the
    /// chain's own version whose add_ints answers 47. Source mapping (<c>Chain.*</c> to the chain's
    /// feed) keeps the restore to the real one: the app prints 42.
    /// </summary>
    [Fact]
    public void It_restores_the_asm_package_only_from_the_source_its_prefix_maps_to()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddAsm("Decoy", offset: 5, configure: decoy => decoy.Properties["PackageId"] = ChainAsset.PackageId("Asm"))
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);

        // The decoy goes to a feed of its own (the chain's Pack would write it into the chain's
        // feed, over the real package of the same name), which nuget.config lists first.
        string decoyFeed = Path.Combine(chain.Root, "decoy-feed");
        sdk.DotnetIn(chain.ProjectFolder("Decoy"), ["pack", chain.ProjectFile("Decoy"), "-c", "Release", "-o", decoyFeed]).ShouldPass();
        string config = Path.Combine(chain.ProjectsFolder, "nuget.config");
        XDocument document = XDocument.Load(config);
        XElement sources = document.Root!.Element("packageSources")!;
        XElement? clear = sources.Element("clear");
        var decoySource = new XElement("add", new XAttribute("key", "decoy"), new XAttribute("value", decoyFeed));
        if (clear is null)
        {
            sources.AddFirst(decoySource);
        }
        else
        {
            clear.AddAfterSelf(decoySource);
        }

        document.Save(config);
        chain.PackRequired();

        chain.Build("App").ShouldPass();
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// A four-level chain (asm, wrapper, library, app): <c>dotnet package list --include-transitive</c>
    /// lists the library as the app's top-level package and the wrapper and the asm package as
    /// transitive ones, and <c>dotnet nuget why</c> traces the asm package through both levels.
    /// </summary>
    [Fact]
    public void It_shows_the_asm_packages_path_to_the_app()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddLibrary("L3", DotnetLanguage.CSharp, [new("Wrap")])
            .AddApp("App", DotnetLanguage.CSharp, [new("L3")]);
        chain.PackRequired();
        chain.Build("App").ShouldPass();

        CommandResult list = sdk.DotnetCommandIn(chain.ProjectFolder("App"), ["package", "list", "--project", chain.ProjectFile("App"), "--include-transitive"]).ShouldPass();
        int topLevel = list.StdOut.IndexOf("Top-level Package", StringComparison.Ordinal);
        int transitive = list.StdOut.IndexOf("Transitive Package", StringComparison.Ordinal);
        Assert.True(topLevel >= 0 && transitive > topLevel, "dotnet package list printed no top-level and transitive sections:\n" + list.StdOut);
        Assert.Contains(ChainAsset.PackageId("L3"), list.StdOut[topLevel..transitive], StringComparison.Ordinal);
        Assert.Contains(ChainAsset.PackageId("Wrap"), list.StdOut[transitive..], StringComparison.Ordinal);
        Assert.Contains(ChainAsset.PackageId("Asm"), list.StdOut[transitive..], StringComparison.Ordinal);

        sdk.DotnetCommandIn(chain.ProjectFolder("App"), ["nuget", "why", chain.ProjectFile("App"), ChainAsset.PackageId("Asm")])
            .ShouldPass()
            .ShouldHaveStdOutContaining(ChainAsset.PackageId("L3"))
            .ShouldHaveStdOutContaining(ChainAsset.PackageId("Wrap"));
    }
}
