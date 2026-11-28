using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// <c>BinariesCopyPath</c> along a chain: where the asm library lands in an app that gets it
/// two levels down, by package or by project, in C#, F# and Visual Basic, and how each app then
/// finds it (a deps.json entry with <c>localPath</c>, or the generated loader, which only C#
/// gets). Mirrors dotnet/sdk's GivenThatWeWantToPublishAnAppWithLibrariesAndRid
/// (Microsoft.NET.Publish.Tests) for native files placed by a property.
/// </summary>
/// <remarks>
/// <para>
/// Where a value applies, per the interop guide: the reference's own attribute, then the
/// project's property, then the choice of a .NET library the asm library comes through, then
/// <c>Auto</c>. NativeLayoutTests covers the C# cases one level deep; these cover a level more,
/// the other two languages, and package hops.
/// </para>
/// <para>
/// A wrapper's choice does not reach the users of the wrapper's package (only of its project):
/// that is OB-5 (<c>OpenBugs.Integration.cs</c>), not a row here.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToMoveBinariesThroughAChain(SdkUnderTest sdk)
{
    /// <summary>
    /// An app whose own <c>BinariesCopyPath</c> property says <c>native/{rid}</c> gets the asm
    /// library there, although it arrives two packages down (the asm package's
    /// <c>buildTransitive</c> targets run in the app). Its deps.json names each RID's file with
    /// that <c>localPath</c>, which is how F# and VB find it; C# also gets the generated loader.
    /// The app runs, and runs again after a publish for this machine, with its RID's file in
    /// <c>native/&lt;rid&gt;/</c>.
    /// </summary>
    /// <remarks>Measured before it was written (plan log M6, 2026-11-28), for C# and F#.</remarks>
    /// <param name="language">The app's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp)]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_lays_out_a_library_two_packages_down_by_the_apps_property(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")])
            .AddApp("App", language, [new("Wrap")], configure: app => app.Properties["BinariesCopyPath"] = "native/{rid}");
        chain.PackRequired();
        chain.Build("App").ShouldPass();

        string output = chain.OutputFolder("App");
        Assert.Equal(chain.NativePaths("Asm", "native/{rid}"), BuildOutput.NativeFiles(output, "chainadd"));
        // runtimeTargets keep the package's own paths; localPath says where the file was put.
        var expectedDeps = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string rid in chain.AsmRids("Asm"))
        {
            string file = BuildOutput.NativeFileName("chainadd", rid);
            expectedDeps[$"runtimeTargets:runtimes/{rid}/native/{file}"] = $"native/{rid}/{file}";
        }

        Assert.Equal(expectedDeps, BuildOutput.DepsNativeAssets(Path.Combine(output, "App.deps.json"), chain.DepsLibrary("Asm")));
        Assert.Equal(language == DotnetLanguage.CSharp, LoaderSources(chain, "App").Count > 0);
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));

        chain.Publish("App", PublishForm.Rid).ShouldPass();
        Assert.Equal([$"native/{Repo.HostRid}/{BuildOutput.NativeFileName("chainadd", Repo.HostRid)}"], BuildOutput.NativeFiles(chain.PublishFolder("App", PublishForm.Rid), "chainadd"));
        chain.RunPublished("App", PublishForm.Rid).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// In one solution, a C# wrapper's <c>BinariesCopyPath</c> on its ProjectReference to the
    /// asm project shapes the output of an app that references the wrapper by project and says
    /// nothing itself ("the choice of a .NET library the asm library comes through"), for C#, F#
    /// and VB apps alike, and each app runs from there.
    /// </summary>
    /// <param name="language">The app's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.CSharp)]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_lays_out_a_library_where_the_wrappers_reference_says_in_one_solution(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Hop.Project, Shape.Dependency, "native/{rid}")])
            .AddApp("App", language, [new("Wrap", Hop.Project)]);
        chain.Build("App").ShouldPass();

        Assert.Equal(chain.NativePaths("Asm", "native/{rid}"), BuildOutput.NativeFiles(chain.OutputFolder("App"), "chainadd"));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }

    /// <summary>
    /// The documented limit, pinned: an F# app published with NativeAOT cannot load an asm library
    /// a layout put in a subfolder. NativeAOT reads no deps.json, and the generated loader, which
    /// is what finds such a file without one, is C# only (interop guide, "How the app finds
    /// them"). The same app without the layout runs, the library beside the executable. Both
    /// publish without a warning (the copies' TreatWarningsAsErrors). Skipped where NativeAOT has
    /// no platform linker.
    /// </summary>
    /// <remarks>
    /// Measured before it was written (plan log M7, 2026-11-28): the laid-out app throws
    /// <c>DllNotFoundException</c>; the plain one prints the sum. A change here means F# gained a
    /// way to find the file (or the SDK started to refuse the combination), and the guide's
    /// sentence on it must change with the test. The chain's F# app prints with
    /// <c>Console.WriteLine</c>: FSharp.Core's printf is not NativeAOT-safe (ChainAsset says what
    /// it does).
    /// </remarks>
    [Fact]
    public void It_cannot_load_a_laid_out_library_from_an_FSharp_NativeAOT_app()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.FSharp, [new("Asm")])
            .AddApp("Laid", DotnetLanguage.FSharp, [new("Wrap")], configure: app => app.Properties["BinariesCopyPath"] = "native/{rid}")
            .AddApp("Plain", DotnetLanguage.FSharp, [new("Wrap")]);
        chain.PackRequired();

        CommandResult laid = chain.Publish("Laid", PublishForm.NativeAot);
        NativeLayoutTests.SkipWithoutNativeAotLinker(laid);
        laid.ShouldPass();
        Assert.Equal([$"native/{Repo.HostRid}/{BuildOutput.NativeFileName("chainadd", Repo.HostRid)}"], BuildOutput.NativeFiles(chain.PublishFolder("Laid", PublishForm.NativeAot), "chainadd"));
        CommandResult run = chain.RunPublished("Laid", PublishForm.NativeAot);
        Assert.True(run.ExitCode != 0 && run.Output.Contains("DllNotFoundException", StringComparison.Ordinal),
            $"the laid-out F# NativeAOT app was expected to miss its library (the documented limit), but it exited {run.ExitCode}:\n{run.Output}");

        chain.Publish("Plain", PublishForm.NativeAot).ShouldPass();
        Assert.Equal([BuildOutput.NativeFileName("chainadd", Repo.HostRid)], BuildOutput.NativeFiles(chain.PublishFolder("Plain", PublishForm.NativeAot), "chainadd"));
        chain.RunPublished("Plain", PublishForm.NativeAot).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("Plain"));
    }

    /// <summary>The generated loader sources in a level's obj/ folder (<c>AsmNativeLibraryLoader*.g.cs</c>, one per asm library it lays out).</summary>
    /// <param name="chain">The chain.</param>
    /// <param name="name">The level's name.</param>
    /// <returns>The files' names; empty when the level got no loader.</returns>
    private static IReadOnlyList<string> LoaderSources(ChainAsset chain, string name)
    {
        string obj = Path.Combine(chain.ProjectFolder(name), "obj");
        return Directory.Exists(obj)
            ? Directory.GetFiles(obj, "AsmNativeLibraryLoader*.g.cs", SearchOption.AllDirectories).Select(file => Path.GetFileName(file)).ToList()
            : [];
    }
}
