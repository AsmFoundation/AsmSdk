using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// OpenBugs: an F# or Visual Basic wrapper with a private ProjectReference to an asm project
/// (<c>PrivateAssets="all"</c>) breaks an app that references the wrapper in the same solution.
/// The app gets every RID's file under <c>runtimes/&lt;rid&gt;/native/</c>, but no deps.json entry
/// for them (the reference does not flow), and the generated loader the interop guide says it
/// "loads the library through" is compiled into C# wrappers only.
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-28 (dotnet-integration plan, phase 3, measurement M2, with an F# wrapper).
/// Ledger: OB-4 in the catalog plan <c>asmsdk/plans/dotnet-integration.md</c>. The chain matrix
/// leaves the combination out
/// (<see cref="GivenThatWeWantToConsumeAnAsmPackageThroughAChain.IsKnownBug"/>). A C# wrapper in
/// the same place works (NativeLayoutTests.A_private_asm_reference_loads_through_the_library_loader),
/// and so does the F# wrapper's package (<see cref="GivenThatWeWantToPackAWrapperOfAnAsmPackage"/>).
/// </para>
/// <para>
/// Reproduction: an asm project; an F# (or VB) library with
/// <c>&lt;ProjectReference Include="../Asm/Asm.asmproj" PrivateAssets="all" /&gt;</c> and a
/// <c>DllImport</c> of its export; a C# app with a ProjectReference to the library, built and run.
/// Expected: the app runs, as it does over a C# wrapper. Actual (2026-11-28, a6af505 + this
/// branch): <c>DllNotFoundException: Unable to load DLL 'chainadd'</c>, with the files present
/// under <c>runtimes/</c>.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed class GivenThatWeWantAPrivateAsmReferenceInAnFSharpOrVisualBasicWrapper(SdkUnderTest sdk)
{
    /// <summary>The app of the same solution runs through the F# or VB wrapper.</summary>
    /// <param name="language">The wrapper's language.</param>
    [Theory]
    [InlineData(DotnetLanguage.FSharp)]
    [InlineData(DotnetLanguage.VisualBasic)]
    public void It_runs_an_app_that_references_the_wrapper_in_the_same_solution(DotnetLanguage language)
    {
        ChainAsset chain = sdk.CreateChain(language.ToString())
            .AddAsm()
            .AddLibrary("Wrap", language, [new("Asm", Hop.Project, Shape.Embedded)])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap", Hop.Project)]);
        chain.Build("App").ShouldPass();

        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}

/// <summary>
/// OpenBugs: a wrapper's <c>BinariesCopyPath</c> on its PackageReference to the asm package
/// shapes only the wrapper's own output: an app that takes the wrapper's package gets NuGet's
/// default layout. The interop guide says a value comes from "the reference's own attribute,
/// then the project's property, then the choice of a .NET library the asm library comes
/// through", and in one solution the wrapper's choice does reach the app
/// (<see cref="GivenThatWeWantToMoveBinariesThroughAChain"/>).
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-28 (dotnet-integration plan, phase 3, measurement M5). Ledger: OB-5 in the
/// catalog plan <c>asmsdk/plans/dotnet-integration.md</c>. Whether a package wrapper's choice
/// should reach its users, or the guide should say it stops at the package, is the owner's call
/// (OB-1 was such a call too, and the owner's answer was the fix 9f328d7). The app still runs
/// from the default layout.
/// </para>
/// <para>
/// Reproduction: an asm package; a C# library with
/// <c>&lt;PackageReference Include="Chain.Asm" Version="…" BinariesCopyPath="native/{rid}" /&gt;</c>,
/// packed; a C# app that takes the library by version, built.
/// Expected: the app's output has each RID's library in <c>native/&lt;rid&gt;/</c>, as an app
/// that references the wrapper by project gets. Actual (2026-11-28, a6af505 + this branch):
/// <c>runtimes/&lt;rid&gt;/native/</c>; the wrapper's package carries no trace of the choice
/// (only <c>lib/net10.0/Wrap.dll</c>).
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed class GivenThatWeWantAWrappersLayoutToReachItsPackageUsers(SdkUnderTest sdk)
{
    /// <summary>The app of the wrapper's package gets the asm library where the wrapper's reference put it, and runs.</summary>
    [Fact]
    public void It_lays_out_the_asm_library_where_the_wrappers_package_reference_says()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Hop.Package, Shape.Dependency, "native/{rid}")])
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();
        chain.Build("App").ShouldPass();

        Assert.Equal(chain.NativePaths("Asm", "native/{rid}"), BuildOutput.NativeFiles(chain.OutputFolder("App"), "chainadd"));
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}

/// <summary>
/// OpenBugs: a wrapper for several target frameworks that embeds the asm <em>project</em>
/// (<c>PrivateAssets="all"</c> on its ProjectReference) cannot be packed under
/// TreatWarningsAsErrors: each framework's build packs every RID's library again, and NuGet
/// reports each second copy as NU5118. The private PackageReference's embedding (OB-3's fix) packs
/// them once, from the first framework.
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-28, while fixing OB-3, whose embedding written by hand failed the same way for
/// a wrapper of net8.0 and net10.0. Ledger: OB-8 in the catalog plan
/// <c>asmsdk/plans/dotnet-integration.md</c>. The SDK's _AsmEmbedNativeAssetsInPackage runs per
/// framework (TargetsForTfmSpecificContentInPackage), as the package's did before its fix.
/// </para>
/// <para>
/// Reproduction: an asm project; a C# library for <c>net8.0;net10.0</c> with
/// <c>&lt;ProjectReference Include="../Asm/Asm.asmproj" PrivateAssets="all" /&gt;</c>, packed (the
/// chain's projects make warnings errors). Expected: the package carries each RID's library once,
/// under <c>runtimes/&lt;rid&gt;/native/</c>, and the pack passes. Actual: the pack's own result.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed class GivenThatWeWantToEmbedAnAsmProjectInAWrapperForTwoFrameworks(SdkUnderTest sdk)
{
    /// <summary>The two-framework wrapper that embeds the asm project packs, with each library once, and its user runs.</summary>
    [Fact]
    public void It_packs_the_libraries_once()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Hop.Project, Shape.Embedded)], configure: wrap =>
            {
                wrap.TargetFramework = null;
                wrap.TargetFrameworks = "net8.0;net10.0";
            })
            .AddApp("App", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        NuGetPackage wrap = chain.Package("Wrap");
        Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), wrap.EntriesUnder("runtimes/").Order(StringComparer.Ordinal));
        chain.Build("App").ShouldPass();
        chain.RunBuilt("App").ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine("App"));
    }
}

/// <summary>
/// OpenBugs: a <c>netstandard2.0</c> F# library that takes an asm package and names its bindings
/// gets none (the F# bindings need .NET 7 too, and ship as <c>contentFiles/fs/net7.0</c>), and its
/// build fails with F#'s own <c>FS0039: The namespace or module 'Chainadd' is not defined</c>,
/// which names neither the cause nor a fix. The C# twin was OB-6, fixed by ASM0151 from a Roslyn
/// analyzer, which F#'s compiler does not run.
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-28, while fixing OB-6 (the fix's own note that F# keeps FS0039). Ledger: OB-7
/// in the catalog plan <c>asmsdk/plans/dotnet-integration.md</c>.
/// </para>
/// <para>
/// Reproduction: an asm package; an F# library for <c>netstandard2.0</c> whose module calls
/// <c>Chainadd.Add.AddInts</c> (the chain's F# levels call the generated bindings), built.
/// Expected, the fix's choice: the build compiles F# bindings for that framework, or it stops
/// with an ASM code that says why there are none and what to do (a newer framework, or a
/// <c>DllImport</c> of its own). Actual: FS0039 and no ASM code.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed partial class GivenThatWeWantTheFSharpBindingsInANetStandardWrapper(SdkUnderTest sdk)
{
    /// <summary>The netstandard2.0 F# wrapper either compiles the bindings, or its build names the cause with an ASM code.</summary>
    [Fact]
    public void It_compiles_the_bindings_or_says_why_it_cannot()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.FSharp, [new("Asm")], configure: wrap => wrap.TargetFramework = "netstandard2.0");
        chain.PackRequired();

        CommandResult build = chain.Build("Wrap");
        bool compiled = build.ExitCode == 0 && BuildOutput.TypeNames(chain.AssemblyFile("Wrap")).Contains(chain.BindingsType("Asm"));
        bool explained = build.ExitCode != 0 && AsmError().IsMatch(build.StdOut);
        Assert.True(compiled || explained, "a netstandard2.0 F# wrapper got neither the bindings nor an ASM code saying why:\n" + build.Tail());
    }

    /// <summary>An error with an ASM code, as MSBuild prints it: <c>error ASMnnnn:</c>.</summary>
    /// <returns>The regex.</returns>
    [System.Text.RegularExpressions.GeneratedRegex(@"error ASM\d{4}:")]
    private static partial System.Text.RegularExpressions.Regex AsmError();
}
