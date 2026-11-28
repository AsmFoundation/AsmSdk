using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// OpenBugs: a wrapper that takes the asm <em>package</em> with <c>PrivateAssets="all"</c> is
/// packed without the asm libraries, and without a dependency that would bring them, so every
/// user of the wrapper's package fails at the first call. A private ProjectReference to the asm
/// project packs the libraries into the wrapper instead (documented, and passing in
/// <see cref="GivenThatWeWantToPackAWrapperOfAnAsmPackage"/>).
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-28 (dotnet-integration plan, phase 3, measurement M1). Ledger: OB-3 in the
/// catalog plan <c>asmsdk/plans/dotnet-integration.md</c>. The chain matrix leaves this
/// combination out (<see cref="GivenThatWeWantToConsumeAnAsmPackageThroughAChain.IsKnownBug"/>).
/// </para>
/// <para>
/// Reproduction: an asm package; a C# library with
/// <c>&lt;PackageReference Include="Chain.Asm" Version="…" PrivateAssets="all" /&gt;</c>, packed;
/// a C# app that takes the library by version, built and run.
/// Expected: as with a private ProjectReference, the wrapper's package carries every RID's
/// library under <c>runtimes/&lt;rid&gt;/native/</c> and depends on nothing, and the app runs
/// (or the pack says that the libraries will be missing). Actual (2026-11-28, a6af505 + this
/// branch): the package holds only <c>lib/net10.0/Wrap.dll</c>, the pack is silent, the app's
/// output has no library, and the call throws <c>DllNotFoundException</c>.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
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
}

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
/// OpenBugs: a <c>netstandard2.0</c> C# library that takes an asm package gets none of the
/// package's generated bindings, and its first use of them fails with C#'s own error
/// (<c>CS0103: The name 'Chainadd' does not exist</c>, or <c>CS0400</c> for
/// <c>global::Chainadd</c>), which names neither the cause nor a fix.
/// The bindings ship as <c>contentFiles/cs/net7.0</c>, a folder NuGet does not give a
/// netstandard2.0 project, whatever its <c>LangVersion</c>.
/// </summary>
/// <remarks>
/// <para>
/// Found: 2026-11-28 (dotnet-integration plan, phase 5, measured before the tests were
/// written). Ledger: OB-6 in the catalog plan <c>asmsdk/plans/dotnet-integration.md</c>. The
/// plan's expectation: the wrapper "compiles the package's bindings, or fails with a code that
/// says what to set". A wrapper that declares the import itself works
/// (<see cref="GivenThatWeWantToConsumeAChainFromEveryTargetFramework"/>).
/// </para>
/// <para>
/// Reproduction: an asm package; a C# library for <c>netstandard2.0</c> that calls
/// <c>Chainadd.Add.AddInts</c>, built (also with <c>-p:LangVersion=latest</c>).
/// Expected, the fix's choice: the build compiles the bindings, or it stops with an ASM code
/// that says why there are none and what to do (a newer framework, or a <c>DllImport</c>).
/// Actual (2026-11-28, a6af505 + this branch): <c>error CS0103</c> by hand and <c>error
/// CS0400</c> in this test (the chain's sources write <c>global::</c>), and no ASM code; the
/// assets file lists no content files for the package.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
[OpenBugs]
public sealed partial class GivenThatWeWantTheBindingsInANetStandardWrapper(SdkUnderTest sdk)
{
    /// <summary>The netstandard2.0 wrapper either compiles the bindings, or its build names the cause with an ASM code.</summary>
    [Fact]
    public void It_compiles_the_bindings_or_says_why_it_cannot()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")], configure: wrap => wrap.TargetFramework = "netstandard2.0");
        chain.PackRequired();

        CommandResult build = chain.Build("Wrap");
        bool compiled = build.ExitCode == 0 && BuildOutput.TypeNames(chain.AssemblyFile("Wrap")).Contains(chain.BindingsType("Asm"));
        bool explained = build.ExitCode != 0 && AsmError().IsMatch(build.StdOut);
        Assert.True(compiled || explained, "a netstandard2.0 wrapper got neither the bindings nor an ASM code saying why:\n" + build.Tail());
    }

    /// <summary>An error with an ASM code, as MSBuild prints it: <c>error ASMnnnn:</c>.</summary>
    /// <returns>The regex.</returns>
    [System.Text.RegularExpressions.GeneratedRegex(@"error ASM\d{4}:")]
    private static partial System.Text.RegularExpressions.Regex AsmError();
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
