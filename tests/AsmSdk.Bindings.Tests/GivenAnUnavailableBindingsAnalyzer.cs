using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace AsmSdk.Bindings.Tests;

/// <summary>
/// UnavailableBindingsAnalyzer (ASM0151) on compilations whose API file the SDK's targets marked
/// unavailable, as they mark it in a C# project below .NET 7, which gets no bindings: each use of
/// the bindings' names is reported where the compiler fails with CS0103, CS0246 or CS0400, and
/// nothing else is (OpenBugs OB-6, fixed 2026-11-28). Named as dotnet/sdk names its task tests.
/// </summary>
/// <remarks>
/// The library is calc, with add.asm (<c>add_ints</c>) and simd/crc.asm (<c>crc32</c>), so its
/// baseline has the namespaces Calc and Calc.Simd and the classes Calc.Add and Calc.Simd.Crc (the
/// Files nesting). The metadata names are spelled out here, not taken from the SDK's constants:
/// they are the contract between the targets that set them and the analyzer that reads them.
/// </remarks>
public sealed class GivenAnUnavailableBindingsAnalyzer
{
    /// <summary>The API file of calc, as AsmMergeApi writes it.</summary>
    private const string CalcApi = """
        {
          "format": 1,
          "library": "calc",
          "functions": [
            {
              "name": "add_ints",
              "file": "add",
              "fast": false,
              "prototype": "int32_t add_ints(int32_t a, int32_t b)",
              "returns": { "base": "int32_t", "const": false, "pointers": 0 },
              "parameters": [
                { "name": "a", "type": { "base": "int32_t", "const": false, "pointers": 0 } },
                { "name": "b", "type": { "base": "int32_t", "const": false, "pointers": 0 } }
              ]
            },
            {
              "name": "crc32",
              "file": "simd/crc",
              "fast": false,
              "prototype": "uint32_t crc32(uint32_t seed)",
              "returns": { "base": "uint32_t", "const": false, "pointers": 0 },
              "parameters": [
                { "name": "seed", "type": { "base": "uint32_t", "const": false, "pointers": 0 } }
              ]
            }
          ]
        }
        """;

    /// <summary>The marks a below-.NET-7 project's targets put on the API file.</summary>
    private static readonly IReadOnlyDictionary<string, string> Marks = new Dictionary<string, string>
    {
        ["AsmBindingsUnavailable"] = "netstandard2.0",
        ["AsmBindingsOrigin"] = "the package Test.Calc",
    };

    /// <summary>calc's API file, marked unavailable.</summary>
    private static readonly ApiInput Calc = new("obj/asm/calc.api.json", CalcApi, Marks);

    /// <summary>
    /// Every way a project names the bindings is reported once, at the bindings name, where the
    /// compiler reports its own error: a using directive (CS0246), a using of a sub-namespace (at
    /// its first part), a qualified call (CS0103) and a global:: call (CS0400). The message says
    /// the library, where it comes from, the framework, and the two ways out.
    /// </summary>
    [Fact]
    public async Task It_reports_ASM0151_at_each_use_of_the_bindings()
    {
        (ImmutableArray<Diagnostic> analyzer, IReadOnlyList<Diagnostic> errors) = await GeneratorHarness.Analyze("""
            using Calc;
            using Calc.Simd;

            /// <summary>A netstandard2.0 wrapper that calls the bindings it does not get.</summary>
            public static class App
            {
                /// <summary>Calls add_ints twice, qualified and through global::.</summary>
                /// <returns>The sum.</returns>
                public static int Sum() => Calc.Add.AddInts(40, 2) + global::Calc.Add.AddInts(1, 1);
            }
            """, [Calc], TestContext.Current.CancellationToken);

        Assert.Equal(4, analyzer.Length);
        Assert.All(analyzer, diagnostic =>
        {
            Assert.Equal("ASM0151", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Equal("Calc", Text(diagnostic));
            // Beside the compiler's own error at the same name: ASM0151 explains it, never adds a failure.
            Assert.Contains(errors, error => error.Location.SourceSpan.Start == diagnostic.Location.SourceSpan.Start);
        });
        Assert.Equal(
            "Calc is in the C# bindings of the asm library calc (the package Test.Calc), and this project targets netstandard2.0: the bindings need .NET 7 or later (their string wrappers use Utf8StringMarshaller), so it gets none. Target .NET 7 or later (net8.0), or declare the functions yourself with [DllImport(\"calc\")].",
            analyzer[0].GetMessage());
    }

    /// <summary>
    /// A project that declares the names itself (its own import, in a namespace and class named as
    /// the bindings would be) compiles, and the analyzer says nothing: every name binds. This is
    /// the netstandard2.0 wrapper the chains test with a DllImport of its own.
    /// </summary>
    [Fact]
    public async Task It_reports_nothing_where_the_project_declares_the_names_itself()
    {
        (ImmutableArray<Diagnostic> analyzer, IReadOnlyList<Diagnostic> errors) = await GeneratorHarness.Analyze("""
            namespace Calc
            {
                /// <summary>The project's own import, named as the bindings' class would be.</summary>
                internal static class Add
                {
                    /// <summary>add_ints, imported by hand.</summary>
                    /// <param name="a">The first addend.</param>
                    /// <param name="b">The second addend.</param>
                    /// <returns>The sum.</returns>
                    [System.Runtime.InteropServices.DllImport("calc", EntryPoint = "add_ints", ExactSpelling = true)]
                    internal static extern int AddInts(int a, int b);
                }
            }

            /// <summary>A netstandard2.0 wrapper over its own import.</summary>
            public static class App
            {
                /// <summary>Calls the project's own import.</summary>
                /// <returns>The sum.</returns>
                public static int Sum() => Calc.Add.AddInts(40, 2);
            }
            """, [Calc], TestContext.Current.CancellationToken);

        Assert.Empty(analyzer);
        Assert.Empty(errors);
    }

    /// <summary>
    /// With a namespace of the project's choosing (the AsmBindings item's Acme.Native), and Acme a
    /// namespace of the project's own, the report is at the first part that binds to nothing
    /// (Native), named in full.
    /// </summary>
    [Fact]
    public async Task It_reports_the_first_part_of_the_namespace_that_binds_to_nothing()
    {
        ApiInput acme = Calc with { Metadata = new Dictionary<string, string>(Marks) { ["AsmBindingsNamespace"] = "Acme.Native" } };

        (ImmutableArray<Diagnostic> analyzer, _) = await GeneratorHarness.Analyze("""
            namespace Acme
            {
                /// <summary>Makes Acme a namespace of the project's own.</summary>
                internal static class Other { }
            }

            /// <summary>A wrapper that calls the bindings under the namespace it chose.</summary>
            public static class App
            {
                /// <summary>Calls add_ints in Acme.Native.</summary>
                /// <returns>The sum.</returns>
                public static int Sum() => Acme.Native.Add.AddInts(40, 2);
            }
            """, [acme], TestContext.Current.CancellationToken);

        Diagnostic diagnostic = Assert.Single(analyzer);
        Assert.Equal("Native", Text(diagnostic));
        Assert.StartsWith("Acme.Native is in the C# bindings of the asm library calc", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    /// <summary>A bindings class named alone (no using, the project's own namespace) is reported by its name.</summary>
    [Fact]
    public async Task It_reports_a_class_of_the_bindings_named_alone()
    {
        (ImmutableArray<Diagnostic> analyzer, _) = await GeneratorHarness.Analyze("""
            /// <summary>A wrapper that names a bindings class without its namespace.</summary>
            public static class App
            {
                /// <summary>Calls crc32 through its class alone.</summary>
                /// <returns>The checksum.</returns>
                public static uint Seed() => Crc.Crc32(0);
            }
            """, [Calc], TestContext.Current.CancellationToken);

        Diagnostic diagnostic = Assert.Single(analyzer);
        Assert.Equal("Crc", Text(diagnostic));
    }

    /// <summary>
    /// A bindings name as the member of a type or a value (Math.Add, list.Calc) is the compiler's
    /// alone (CS0117, CS1061): it was never the bindings'.
    /// </summary>
    [Fact]
    public async Task It_leaves_a_member_of_a_type_or_a_value_to_the_compiler()
    {
        (ImmutableArray<Diagnostic> analyzer, IReadOnlyList<Diagnostic> errors) = await GeneratorHarness.Analyze("""
            /// <summary>Code whose bindings-like names are members of other things.</summary>
            public static class App
            {
                /// <summary>Calls members that do not exist on a list and on Math.</summary>
                /// <param name="list">A list.</param>
                public static void Run(System.Collections.Generic.List<int> list)
                {
                    list.Calc();
                    System.Math.Add(1, 2);
                }
            }
            """, [Calc], TestContext.Current.CancellationToken);

        Assert.Empty(analyzer);
        Assert.Equal(2, errors.Count);
    }

    /// <summary>An API file without the mark (a project that gets the bindings) makes the analyzer do nothing.</summary>
    [Fact]
    public async Task It_does_nothing_without_a_marked_api_file()
    {
        (ImmutableArray<Diagnostic> analyzer, IReadOnlyList<Diagnostic> errors) = await GeneratorHarness.Analyze("""
            /// <summary>A wrapper whose API file is not marked: the analyzer has nothing to say.</summary>
            public static class App
            {
                /// <summary>Calls the bindings it does not have.</summary>
                /// <returns>The sum.</returns>
                public static int Sum() => Calc.Add.AddInts(40, 2);
            }
            """, [Calc with { Metadata = null }], TestContext.Current.CancellationToken);

        Assert.Empty(analyzer);
        Assert.NotEmpty(errors);
    }

    /// <summary>
    /// The generator, which shares the assembly and so runs beside the analyzer, leaves a marked
    /// API file alone: no bindings, and no ASM0147 for the old C# of a netstandard2.0 project; only
    /// its attribute.
    /// </summary>
    [Fact]
    public void It_keeps_the_generator_away_from_a_marked_api_file()
    {
        GeneratorResult result = GeneratorHarness.Run("", [Calc], LanguageVersion.CSharp7_3);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["AsmFoundation.Interop.AsmLibraryAttribute.g.cs"], result.Sources.Keys);
    }

    /// <summary>The source text a diagnostic points at.</summary>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <returns>The text of its span.</returns>
    private static string Text(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan);
}
