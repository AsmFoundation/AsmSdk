using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// A <c>netstandard2.0</c> C# library that names the C# bindings of an asm library (by package or
/// by project) gets none, since they need .NET 7, and its build says so with ASM0151 at the name,
/// beside the compiler's own error, which names neither the cause nor a fix. A library that
/// declares the import itself builds as before. It guards the message a user of an older target
/// framework meets first.
/// </summary>
/// <remarks>
/// <para>
/// A regression test since 2026-11-28. Before, it was OpenBugs OB-6 of the catalog plan
/// <c>asmsdk/plans/dotnet-integration.md</c> (found that day, phase 5): <c>error CS0400: The type
/// or namespace name 'Chainadd' could not be found in the global namespace</c>, no ASM code. The
/// bindings need .NET 7 and C# 11 (their string wrappers use Utf8StringMarshaller), a package
/// carries them as <c>contentFiles/cs/net7.0</c>, which NuGet gives no older framework, and the
/// SDK writes none below .NET 7. The fix: the SDK's and the asm packages' targets add the bindings
/// assembly where the sources name a bindings namespace, and its UnavailableBindingsAnalyzer
/// reports ASM0151 at each such name that binds to nothing (GivenAnUnavailableBindingsAnalyzer in
/// AsmSdk.Bindings.Tests has its cases).
/// </para>
/// <para>
/// The chain's sources write <c>global::Chainadd.Add.AddInts</c>, so the compiler's error is
/// CS0400; by hand, <c>Chainadd.Add.AddInts</c> gives CS0103, and ASM0151 stands beside either.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantTheBindingsInANetStandardWrapper(SdkUnderTest sdk)
{
    /// <summary>
    /// The netstandard2.0 wrapper of the asm package fails with ASM0151, which names the name, the
    /// library, the package and the framework, and says what to do.
    /// </summary>
    [Fact]
    public void It_compiles_the_bindings_or_says_why_it_cannot()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")], configure: wrap => wrap.TargetFramework = "netstandard2.0");
        chain.PackRequired();

        CommandResult build = chain.Build("Wrap");

        Assert.NotEqual(0, build.ExitCode);
        Assert.Contains($"error ASM0151: Chainadd is in the C# bindings of the asm library chainadd (the package {ChainAsset.PackageId("Asm")}), and this project targets netstandard2.0", build.StdOut, StringComparison.Ordinal);
        Assert.Contains("Target .NET 7 or later (net8.0), or declare the functions yourself with [DllImport(\"chainadd\")]", build.StdOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// The same through a ProjectReference to the asm project: ASM0151 names the project the
    /// library comes from (the SDK's own targets, _AsmBindingsUnavailable).
    /// </summary>
    [Fact]
    public void It_says_why_through_a_project_reference_too()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm", Hop.Project)], configure: wrap => wrap.TargetFramework = "netstandard2.0");

        CommandResult build = chain.Build("Wrap");

        Assert.NotEqual(0, build.ExitCode);
        Assert.Contains("error ASM0151: Chainadd is in the C# bindings of the asm library chainadd (the project Asm.asmproj), and this project targets netstandard2.0", build.StdOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// The negative control: a netstandard2.0 wrapper that declares the names itself (a namespace
    /// Chainadd with its own DllImport of add_ints, which opens the word search, so the analyzer
    /// runs) builds as before: every name binds, so nothing is reported, and the bindings
    /// generator that shares the assembly writes no bindings there.
    /// </summary>
    [Fact]
    public void It_builds_a_wrapper_that_declares_the_names_itself()
    {
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")], configure: wrap =>
            {
                wrap.TargetFramework = "netstandard2.0";
                wrap.Sources.Add(("OwnImport.cs", """
                    namespace Chainadd
                    {
                        /// <summary>The wrapper's own import, in the namespace and class the bindings would have.</summary>
                        internal static class Add
                        {
                            /// <summary>add_ints, imported by hand.</summary>
                            /// <param name="a">The first addend.</param>
                            /// <param name="b">The second addend.</param>
                            /// <returns>The sum.</returns>
                            [System.Runtime.InteropServices.DllImport("chainadd", EntryPoint = "add_ints", ExactSpelling = true)]
                            internal static extern int AddInts(int a, int b);
                        }
                    }
                    """));
            });
        chain.PackRequired();

        chain.Build("Wrap").ShouldPass().ShouldNotHaveStdOutContaining("ASM0151");
    }
}
