using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>What the compiler and the analyzers of other packages say about a file with assembly while it is edited. To them a text is a string like any other.</summary>
public sealed class GivenOtherAnalyzers
{
    /// <summary>A warning that is wrong only because its author does not know what a text does goes. The same warning about C# alone stays.</summary>
    /// <remarks>
    /// In this order: variables that only a text uses; variables that a text changes, but not those that it only reads, which can be constant; advice about the string itself;
    /// and a rule that is none of this package's business.
    /// </remarks>
    /// <param name="rule">The rule.</param>
    /// <param name="body">A method's body. The rule marks what stands between &lt;&lt; and &gt;&gt;.</param>
    /// <param name="heard">Whether the warning has to stay.</param>
    /// <returns>A task that fails when the answer is another one.</returns>
    [Theory]
    [InlineData("S1481", "int <<n>> = 1; asm = \"nop; mov eax, n\";", false)]
    [InlineData("S1481", "int <<n>> = 1; asm = \"nop; mov eax, a\";", true)]
    [InlineData("S1854", "int n; <<n = 1>>; asm = \"mov eax, n\";", false)]
    [InlineData("IDE0059", "int <<n>> = 1; void Inner() { asm = \"mov eax, n\"; }", false)]
    [InlineData("RCS1118", "<<int n = 1;>> asm = \"inc n\"; b = n;", false)]
    [InlineData("RCS1118", "<<int n = 1;>> asm = $\"inc {n}\"; b = n;", false)]
    [InlineData("RCS1118", "<<int n = 1;>> asm = \"add b, n\";", true)]
    [InlineData("CA1508", "a = 1; asm = \"inc a\"; if (<<a == 1>>) b = 2;", false)]
    [InlineData("CA1508", "a = 1; asm = \"inc b\"; if (<<a == 1>>) b = 2;", true)]
    [InlineData("MA0165", "asm = <<\"inc a\">>;", false)]
    [InlineData("MA0136", "asm.arm64 = <<\"add a, a, 1\">>;", false)]
    [InlineData("S1192", "b = asm[<<\"mov eax, a\">>] ?? a;", false)]
    [InlineData("S1192", "string s = <<\"inc a\">>; asm = \"inc a\";", true)]
    [InlineData("S9999", "int <<n>> = 1; asm = \"mov eax, n\";", true)]
    public async Task They_are_silent_where_only_the_text_knows_better(string rule, string body, bool heard)
    {
        string source = $"class C {{ int M(int a, int b) {{ {body} return a + b; }} }}";
        Assert.Equal(heard, await IsHeard(rule, source));
    }

    /// <summary>The same for parameters and for fields, which the compiler itself believes to have no value, and for which others want a readonly.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="source">A file. The rule marks what stands between &lt;&lt; and &gt;&gt;.</param>
    /// <param name="heard">Whether the warning has to stay.</param>
    /// <returns>A task that fails when the answer is another one.</returns>
    [Theory]
    [InlineData("S1172", "class C { int M(<<int a>>) => asm[\"mov eax, a\"] ?? 0; }", false)]
    [InlineData("RCS1163", "class C { int M(int <<a>>, int b) => asm[\"mov eax, b\"] ?? 0; }", true)]
    [InlineData("S2933", "class C { int <<_n>>; void M() => asm = $\"inc {_n}\"; }", false)]
    [InlineData("RCS1169", "class C { <<private int _n;>> void M() => asm = $\"inc {_n}\"; }", false)]
    [InlineData("IDE0044", "class C { int <<_n>>; int M() => asm[$\"mov eax, {_n}\"] ?? _n; }", true)]
    [InlineData("IDE0044", "partial class C { int <<_n>>; } partial class C { void M() => asm = $\"inc {_n}\"; }", false)]
    public async Task They_know_neither_parameters_nor_fields(string rule, string source, bool heard) => Assert.Equal(heard, await IsHeard(rule, source));

    /// <summary>The compiler warns by itself, too.</summary>
    /// <returns>A task that fails when a wrong warning is left, or when a right one is not.</returns>
    [Fact]
    public async Task The_compiler_knows_no_better()
    {
        CSharpCompilation compilation = Harness.Valid("class C { int _set, _never; int M(int a) { int used = 5, unused = 6; asm = \"add a, used\"; asm = $\"mov {_set}, {a}\"; return a + _never + _set; } }");
        ImmutableArray<Diagnostic> all = await compilation.WithAnalyzers([new AsmSuppressor()]).GetAllDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["CS0219: The variable 'unused' is assigned but its value is never used", "CS0649: Field 'C._never' is never assigned to, and will always have its default value 0"],
            all.Where(d => !d.IsSuppressed && d.Severity >= DiagnosticSeverity.Warning).Select(d => $"{d.Id}: {d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal));
    }

    /// <summary>In a real build the compiler gets copies without any text. One that it still sees was written by a source generator, and would throw when it runs.</summary>
    /// <returns>A task that fails when a text gets through, and when anything else is said.</returns>
    [Fact]
    public async Task A_text_that_the_build_step_has_not_seen_is_an_error()
    {
        // The two questions are no texts, and what a text says no longer matters.
        CSharpCompilation compilation = Harness.Valid("// <auto-generated/>\nclass C { int M(int a) { asm = \"nonsense a\"; if (asm.skipped) a++; asm.arm64 = \"add a, a, 1\"; System.Console.WriteLine(asm.running); "
            + "return asm[\"mov eax, a\"] ?? AsmFoundation.InlineAssembly.asm.x64[\"mov eax, a\"] ?? a; } }");
        // While it is edited nobody checks generated C#.
        Assert.Empty(await Harness.Marks(compilation));
        IReadOnlyList<Diagnostic> found = await Built(compilation);
        Assert.Equal(["ASM0227 asm = \"nonsense a\"", "ASM0227 asm.arm64 = \"add a, a, 1\"", "ASM0227 asm[\"mov eax, a\"]", "ASM0227 AsmFoundation.InlineAssembly.asm.x64[\"mov eax, a\"]"],
            found.Select(d => $"{d.Id} {compilation.SyntaxTrees[0].ToString().Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)}"));
        Assert.All(found, d => Assert.Contains(".razor", d.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    /// <summary>The build step leaves a text alone when C# does not know a type yet. If the compiler does not know it either, it says so itself; if it does, a source generator has written it.</summary>
    /// <returns>A task that fails when the reason is the wrong one, and when a mistake in the C# is taken for something else.</returns>
    [Fact]
    public async Task A_type_that_comes_too_late_is_an_error()
    {
        const string Source = "class C { int M(int a) { asm = $\"mov {a}, {Made.Value}\"; var made = Made.Value; asm = \"add a, made\"; return asm[$\"mov eax, {Made.Value}\"] ?? a; } }";
        IReadOnlyList<Diagnostic> found = await Built(Harness.Valid(Source + "\nstatic class Made { public static int Value; }"));
        Assert.Equal(["asm = $\"mov {a}, {Made.Value}\"", "asm = \"add a, made\"", "asm[$\"mov eax, {Made.Value}\"]"], found.Select(d => Source.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)));
        Assert.All(found, d => Assert.EndsWith("Declare the variable with a type of C# itself, such as int.", d.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.Empty(await Built(Harness.Compile(Source)));
    }

    /// <summary>What the package's analyzer says in a real build, behind the build step.</summary>
    /// <param name="compilation">What the compiler gets.</param>
    /// <returns>Its messages, in the file's order.</returns>
    private static async Task<IReadOnlyList<Diagnostic>> Built(CSharpCompilation compilation)
    {
        var built = new AnalyzerOptions([], new Options(new Dictionary<string, string> { [AsmAnalyzer.Built] = "true" }));
        return [.. (await compilation.WithAnalyzers([new AsmAnalyzer()], built).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)).OrderBy(d => d.Location.SourceSpan.Start)];
    }

    /// <summary>Whether a rule's only warning comes through.</summary>
    /// <param name="rule">The rule.</param><param name="marked">A file with a mark in it.</param>
    /// <returns>False when the package has silenced it.</returns>
    private static async Task<bool> IsHeard(string rule, string marked)
    {
        int from = marked.IndexOf("<<", StringComparison.Ordinal), to = marked.IndexOf(">>", StringComparison.Ordinal) - 2;
        CSharpCompilation compilation = Harness.Valid(marked.Replace("<<", "").Replace(">>", ""));
        SyntaxTree file = compilation.SyntaxTrees[0];
        var other = new Complainer(rule, root => root.SyntaxTree == file ? [Location.Create(file, new(from, to - from))] : []);
        ImmutableArray<Diagnostic> all = await compilation.WithAnalyzers([other, new AsmSuppressor()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        return Assert.Single(all.Where(d => d.Id == rule).DefaultIfEmpty(null)) is not null;
    }

    /// <summary>The settings that a build gives to analyzers.</summary><param name="all">Keys and values that count everywhere.</param>
    private sealed class Options(Dictionary<string, string> all) : AnalyzerConfigOptionsProvider
    {
        /// <inheritdoc/>
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values(all);
        /// <inheritdoc/>
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;
        /// <inheritdoc/>
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        /// <summary>Keys and values.</summary><param name="values">What they are.</param>
        private sealed class Values(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            /// <inheritdoc/>
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
        }
    }
}
