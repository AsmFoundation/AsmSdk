using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace AsmSdk.Bindings.Tests;

/// <summary>
/// The bindings generator in a CSharpGeneratorDriver: the attribute it always adds, the
/// baseline and the copies it writes (compared with approved files), and each of its diagnostics
/// provoked on its own. Named as dotnet/sdk names its task tests (GivenA&lt;Thing&gt;); the
/// generator is the SDK's Roslyn component, as the tasks are its MSBuild components.
/// </summary>
/// <remarks>
/// The library is the asmlib template's: <c>add</c>, one file add.asm with
/// <c>int32_t add_ints(int32_t a, int32_t b)</c>. Its namespace is the library's name in
/// PascalCase (Add), and its class is the file's (Add), as the template's comment says
/// (a library named calc gives Calc.Add.AddInts).
/// </remarks>
public sealed class GivenABindingsGenerator
{
    /// <summary>The API file of the library "add", as AsmMergeApi writes it (no per-RID fields).</summary>
    private const string AddApi = """
        {
          "format": 1,
          "library": "add",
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
            }
          ]
        }
        """;

    /// <summary>The library's API file as the SDK hands it to the generator.</summary>
    private static readonly ApiInput Add = new("obj/asm/add.api.json", AddApi);

    /// <summary>
    /// Every compilation the generator runs in gets [AsmLibrary] and its enums, which compile
    /// (internal and conditional, so nothing reaches the assembly), even with no asm library.
    /// </summary>
    [Fact]
    public void It_adds_the_AsmLibrary_attribute_to_every_compilation()
    {
        GeneratorResult result = GeneratorHarness.Run("", []);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["AsmFoundation.Interop.AsmLibraryAttribute.g.cs"], result.Sources.Keys);
        Assert.Empty(result.CompilerErrors);
    }

    /// <summary>
    /// A library with PROTO lines gets its baseline: every function, in the library's namespace,
    /// a class per file. The generated C# is the approved file's, and it compiles.
    /// </summary>
    [Fact]
    public void It_writes_the_baseline_of_a_library()
    {
        GeneratorResult result = GeneratorHarness.Run("", [Add]);

        Assert.Empty(result.Diagnostics);
        string baseline = Assert.Single(result.Sources.Keys, name => name != "AsmFoundation.Interop.AsmLibraryAttribute.g.cs");
        Approval.Verify(baseline, result.Sources[baseline]);
        Assert.Empty(result.CompilerErrors);
    }

    /// <summary>An attributed partial class gets copies of the library's functions, as the approved file shows, and it compiles.</summary>
    [Fact]
    public void It_writes_the_copies_into_an_attributed_class()
    {
        GeneratorResult result = GeneratorHarness.Run("""
            [AsmFoundation.Interop.AsmLibrary("add")]
            internal static partial class Native { }
            """, [Add]);

        Assert.Empty(result.Diagnostics);
        string copies = Assert.Single(result.Sources.Keys, name => name.Contains("Native", StringComparison.Ordinal));
        Approval.Verify(copies, result.Sources[copies]);
        Assert.Empty(result.CompilerErrors);
    }

    /// <summary>
    /// Below C# 11 the generator writes no bindings and warns ASM0147 (the bindings need scoped
    /// locals and Utf8StringMarshaller); the attribute still compiles there. Never raised by the
    /// end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_warns_ASM0147_and_writes_no_bindings_below_CSharp_11()
    {
        GeneratorResult result = GeneratorHarness.Run("", [Add], LanguageVersion.CSharp10);

        Diagnostic warning = Assert.Single(result.Diagnostics);
        Assert.Equal("ASM0147", warning.Id);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(["AsmFoundation.Interop.AsmLibraryAttribute.g.cs"], result.Sources.Keys);
        Assert.Empty(result.CompilerErrors);
    }

    /// <summary>An API file that is not JSON gives ASM0144, which names the file.</summary>
    [Fact]
    public void It_reports_ASM0144_for_an_unreadable_api_file()
    {
        GeneratorResult result = GeneratorHarness.Run("", [new ApiInput("obj/asm/add.api.json", "{ not json")]);

        Diagnostic error = Assert.Single(result.Diagnostics);
        Assert.Equal("ASM0144", error.Id);
        Assert.Contains("add.api.json", error.GetMessage(), StringComparison.Ordinal);
    }

    /// <summary>[AsmLibrary] naming no referenced library gives ASM0140, which lists the libraries there are.</summary>
    [Fact]
    public void It_reports_ASM0140_for_an_unknown_library()
    {
        GeneratorResult result = GeneratorHarness.Run("""
            [AsmFoundation.Interop.AsmLibrary("nope")]
            internal static partial class Native { }
            """, [Add]);

        Diagnostic error = Assert.Single(result.Diagnostics);
        Assert.Equal("ASM0140", error.Id);
        Assert.Contains("add", error.GetMessage(), StringComparison.Ordinal);
    }

    /// <summary>A Files entry that is no file of the library gives ASM0141, which lists the library's files.</summary>
    [Fact]
    public void It_reports_ASM0141_for_an_unknown_file()
    {
        GeneratorResult result = GeneratorHarness.Run("""
            [AsmFoundation.Interop.AsmLibrary("add", Files = new[] { "missing" })]
            internal static partial class Native { }
            """, [Add]);

        Assert.Equal("ASM0141", Assert.Single(result.Diagnostics).Id);
    }

    /// <summary>
    /// Two of the app's classes copying one function give ASM0142 on the second; AliasBinding on
    /// the second allows it.
    /// </summary>
    /// <param name="alias">Whether the second class says AliasBinding = true.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_reports_ASM0142_when_two_classes_bind_a_function_unless_aliased(bool alias)
    {
        GeneratorResult result = GeneratorHarness.Run($$"""
            [AsmFoundation.Interop.AsmLibrary("add")]
            internal static partial class First { }

            [AsmFoundation.Interop.AsmLibrary("add", AliasBinding = {{(alias ? "true" : "false")}})]
            internal static partial class Second { }
            """, [Add]);

        if (alias)
        {
            Assert.Empty(result.Diagnostics);
        }
        else
        {
            Assert.Equal("ASM0142", Assert.Single(result.Diagnostics).Id);
        }
    }

    /// <summary>A class that cannot hold generated members (it is not partial) gives ASM0143.</summary>
    [Fact]
    public void It_reports_ASM0143_for_a_class_that_is_not_partial()
    {
        GeneratorResult result = GeneratorHarness.Run("""
            [AsmFoundation.Interop.AsmLibrary("add")]
            internal static class Native { }
            """, [Add]);

        Assert.Equal("ASM0143", Assert.Single(result.Diagnostics).Id);
    }

    /// <summary>
    /// Options C# cannot follow together give ASM0146: ProtectedInternal members in a static
    /// class (a static class holds no protected member).
    /// </summary>
    [Fact]
    public void It_reports_ASM0146_for_protected_internal_in_a_static_class()
    {
        GeneratorResult result = GeneratorHarness.Run("""
            /// <summary>The app's class asking for copies a static class cannot hold.</summary>
            [AsmFoundation.Interop.AsmLibrary("add", Visibility = AsmFoundation.Interop.AsmVisibility.ProtectedInternal)]
            public static partial class Native { }
            """, [Add]);

        Assert.Equal("ASM0146", Assert.Single(result.Diagnostics).Id);
    }
}
