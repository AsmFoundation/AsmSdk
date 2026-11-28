using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A .NET library that wraps an asm library and is packed in turn, in C#, F# and Visual Basic:
/// what its package says and carries in each of the two shapes, and what an app that takes only
/// the wrapper's package gets. Mirrors dotnet/sdk's GivenThatWeWantToPackASimpleLibrary
/// (Microsoft.NET.Pack.Tests), for a library over native code.
/// </summary>
/// <remarks>
/// <para>
/// The two shapes, as the references guide names them: the wrapper depends on the asm package
/// (NuGet brings the asm package to the wrapper's users), or the asm library is inside the
/// wrapper's package (<c>PrivateAssets="all"</c> on a ProjectReference to the asm project; the
/// wrapper's package then depends on nothing and carries every RID's library and a
/// <c>buildTransitive</c> targets file).
/// </para>
/// <para>
/// The same private reference on a <em>PackageReference</em> to the asm package loses the
/// libraries instead: that is OB-3 (<c>OpenBugs.Integration.cs</c>), not a row here.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToPackAWrapperOfAnAsmPackage(SdkUnderTest sdk)
{
    /// <summary>
    /// A wrapper that takes the asm package by version is packed with a dependency on it, for
    /// its framework and at the chain's version, with NuGet's default exclude for a
    /// PackageReference (<c>Build,Analyzers</c>), and with no native file of its own. A C# or F#
    /// wrapper has the generated bindings compiled in (a VB one has none). A C# app that takes just the wrapper gets
    /// every RID's library from the asm package (the only library its deps.json lists them
    /// under), gets the asm package's <c>buildTransitive</c> targets two levels up, gets no
    /// bindings of its own (NuGet hands a package's content files to its direct users only),
    /// and runs.
    /// </summary>
    /// <param name="language">The wrapper's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp)]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_packs_a_wrapper_that_depends_on_the_asm_package(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddLibrary("Wrap", language, [new("Asm")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        NuGetPackage wrap = chain.Package("Wrap");
        Assert.Contains(new NuGetDependency("net10.0", ChainAsset.PackageId("Asm"), chain.Version, "Build,Analyzers"), wrap.Dependencies);
        Assert.Contains("lib/net10.0/Wrap.dll", wrap.Entries);
        Assert.Empty(wrap.EntriesUnder("runtimes/"));
        Assert.Equal(language != DotnetLanguage.VisualBasic, BuildOutput.TypeNames(chain.AssemblyFile("Wrap", "Release")).Contains(chain.BindingsType("Asm")));

        chain.Build("App").ShouldPass();
        string output = chain.OutputFolder("App");
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), BuildOutput.NativeFiles(output, "chainadd"));
        Assert.Equal([chain.DepsLibrary("Asm")], BuildOutput.DepsLibrariesWithNative(Path.Combine(output, "App.deps.json"), "chainadd"));
        Assert.Contains(BuildOutput.ImportedPackageBuildFiles(chain.ProjectFile("App"), ChainAsset.PackageId("Asm")), file => file.StartsWith("buildTransitive/", StringComparison.Ordinal));
        Assert.DoesNotContain(chain.BindingsType("Asm"), BuildOutput.TypeNames(chain.AssemblyFile("App")));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// A wrapper whose ProjectReference to the asm project is private (<c>PrivateAssets="all"</c>)
    /// is packed with every RID's library inside it (<c>runtimes/&lt;rid&gt;/native/</c>), a
    /// <c>buildTransitive</c> targets file for its users, and no dependency on an asm package;
    /// the asm project is never packed on its own. A C# app that takes the wrapper by version
    /// gets the libraries from the wrapper's package (the only library its deps.json lists them
    /// under) and runs.
    /// </summary>
    /// <param name="language">The wrapper's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp)]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_packs_a_wrapper_that_embeds_the_asm_project(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddLibrary("Wrap", language, [new("Asm", Hop.Project, Shape.Embedded)])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        NuGetPackage wrap = chain.Package("Wrap");
        Assert.DoesNotContain(wrap.Dependencies, dependency => dependency.Id == ChainAsset.PackageId("Asm"));
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), wrap.EntriesUnder("runtimes/").Order(StringComparer.Ordinal));
        Assert.Contains($"buildTransitive/net10.0/{ChainAsset.PackageId("Wrap")}.targets", wrap.Entries);
        Assert.False(File.Exists(Path.Combine(chain.Feed, $"{ChainAsset.PackageId("Asm")}.{chain.Version}.nupkg")), "the embedded asm project was packed on its own");

        chain.Build("App").ShouldPass();
        string output = chain.OutputFolder("App");
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), BuildOutput.NativeFiles(output, "chainadd"));
        Assert.Equal([chain.DepsLibrary("Wrap")], BuildOutput.DepsLibrariesWithNative(Path.Combine(output, "App.deps.json"), "chainadd"));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// Two wrappers (C# and F#) that both embed the same asm library, taken together by an app:
    /// the plan's "one copy, or an error that says why". Both packages carry the library at the
    /// same paths, and the app ends with one copy: one file per RID in the portable build, one
    /// package that its deps.json lists them under, the program runs through both wrappers, and
    /// a publish for this machine leaves one library beside the app, which runs too.
    /// </summary>
    /// <remarks>
    /// Measured (plan log M3, and the first run of this test, 2026-11-28): the SDK's conflict
    /// resolution keeps one of the two identical files, without a warning; the deps.json then
    /// lists the files under the first wrapper only. Which of the two keeps them is the SDK's
    /// tie-break, so the test asks only that one does.
    /// </remarks>
    [Fact]
    public void It_gives_an_app_one_copy_of_a_library_two_wrappers_embed()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("CsWrap", DotnetLanguage.CSharp, [new("Asm", Hop.Project, Shape.Embedded)])
            .AddLibrary("FsWrap", DotnetLanguage.FSharp, [new("Asm", Hop.Project, Shape.Embedded)])
            .AddApp("App", DotnetLanguage.CSharp, [new("CsWrap"), new("FsWrap")]);
        chain.PackRequired();

        chain.Build("App").ShouldPass();
        string output = chain.OutputFolder("App");
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), BuildOutput.NativeFiles(output, "chainadd"));
        string owner = Assert.Single(BuildOutput.DepsLibrariesWithNative(Path.Combine(output, "App.deps.json"), "chainadd"));
        Assert.Contains(owner, new[] { chain.DepsLibrary("CsWrap"), chain.DepsLibrary("FsWrap") });
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));

        chain.Publish("App", PublishForm.Rid).ShouldPass();
        Assert.Equal([BuildOutput.NativeFileName("chainadd", Repo.HostRid)], BuildOutput.NativeFiles(chain.PublishFolder("App", PublishForm.Rid), "chainadd"));
        chain.RunPublished("App", PublishForm.Rid).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}
