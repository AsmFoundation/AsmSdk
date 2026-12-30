using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AsmFoundation.Sdk.InlineAssembly;
using AsmFoundation.Sdk.InlineAssembly.Build;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The copy that the compiler gets of a file with assembly. Whatever the compiler, a debugger or another analyzer says about it has to be true of the file itself.</summary>
/// <remarks>
/// The cases say nothing about how a copy looks. They are only files, and what has to hold for all of them is asked in the same way: each word outside of the texts is
/// in the copy, at its own line and column, and an analyzer that marks every word is heard where it would have been heard without assembly.
/// </remarks>
public sealed class GivenACopy : IDisposable
{
    /// <summary>A folder of this test's own.</summary>
    private readonly string _folder = Directory.CreateTempSubdirectory("asm-inline-").FullName;

    /// <summary>Removes the folder.</summary>
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Files in which a text shares its lines with other C#, or stands among directives, by the headings of Copies.md. Those that do nothing special are the tour's.</summary>
    private static readonly Dictionary<string, string> s_cases = Regex.Matches(Resource("Copies.md"), @"^## (?<name>.+?)\r?\n\r?\n```csharp\r?\n(?<code>.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)
        .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["code"].Value);

    /// <summary>The cases and the files of the tour, each with both kinds of line ends.</summary>
    public static TheoryData<string, bool> Files
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (string name in s_cases.Keys.Concat(typeof(GivenACopy).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("tour/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)))
            {
                data.Add(name, false);
                data.Add(name, true);
            }
            return data;
        }
    }

    /// <summary>All C# around the texts is in the copy, and to C# it stands where it stood in the file.</summary>
    /// <param name="name">A case, or a file of the tour.</param><param name="windows">Whether its lines end as on Windows.</param>
    [Theory]
    [MemberData(nameof(Files))]
    public void Everything_else_stays_where_it_was(string name, bool windows)
    {
        (SyntaxTree file, SyntaxTree copy) = Copied(name, windows);
        Assert.True(!copy.GetDiagnostics(TestContext.Current.CancellationToken).Any(), $"{string.Join('\n', copy.GetDiagnostics(TestContext.Current.CancellationToken))}\n{copy}");
        List<TextSpan> texts = [.. Blocks(file).Concat(Values(file))];
        // The copy has more: what stands for the texts. Each of the file's words has to be in it, in the file's order. Nobody is ever told the column of a bracket.
        string[] found = [.. Places(copy, _ => true)];
        Follows(Places(file, t => t.Text.Any(char.IsLetterOrDigit) && !texts.Any(s => s.Contains(t.Span) || Squeezed(s, t.Span))));
        // C# has something to say about the expressions in a block's holes, too, and [CallerLineNumber] asks for their lines. Those that are only a name go right into the call.
        foreach (InterpolationSyntax hole in Holes(file)) Follows(Places(file, t => hole.Expression.Span.Contains(t.Span) && t.Text.Any(char.IsLetterOrDigit) && !Values(file).Any(v => v.Contains(t.Span))));

        // And all lines end alike.
        string text = copy.ToString();
        Assert.Equal(windows ? 0 : text.Count(c => c == '\n'), text.Count(c => c == '\n') - text.Split("\r\n").Length + 1);

        // Whether the copy has some words of the file in their order.
        void Follows(IEnumerable<string> words)
        {
            int at = 0;
            foreach (string word in words)
            {
                int next = Array.IndexOf(found, word, at);
                Assert.True(next >= 0, $"The copy does not have {word} behind {(at == 0 ? "its beginning" : found[at - 1])}:\n{copy}");
                at = next + 1;
            }
        }

        // Inside of a string with holes no directive can stand. What follows there on the line of something that needs more room keeps its line, but not its column.
        bool Squeezed(TextSpan text, TextSpan word) => file.GetRoot(TestContext.Current.CancellationToken).FindToken(text.Start).Parent!.AncestorsAndSelf().OfType<InterpolatedStringExpressionSyntax>().LastOrDefault() is { } holes
            && holes.SpanStart < text.Start && word.Start >= text.End && word.Start < holes.Span.End
            && file.GetLineSpan(text).EndLinePosition.Line == file.GetLineSpan(word).StartLinePosition.Line;
    }

    /// <summary>
    /// A block is one step to a debugger, and one line to a tool for test coverage: exactly one statement of the copy is all of the block to them, so that a breakpoint on any of
    /// its lines is met. All other statements that stand for it are hidden, and the compiler names the block's file and line for them all the same.
    /// </summary>
    /// <param name="name">A case, or a file of the tour.</param><param name="windows">Whether its lines end as on Windows.</param>
    [Theory]
    [MemberData(nameof(Files))]
    public void A_block_is_one_step(string name, bool windows)
    {
        const string Step = "_ = global::AsmFoundation.Generated.AsmImage.Nothing;";
        (SyntaxTree file, SyntaxTree copy) = Copied(name, windows);
        List<StatementSyntax> statements = [.. copy.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<StatementSyntax>().Where(s => !Quoted(copy, s.SpanStart))];
        string[] seen = [.. statements.Where(s => s.ToString() == Step && !IsHidden(copy, s.SpanStart)).Select(s => Mapped(copy, s.Span))];
        // In a string with holes there is no room for a line of its own. The line is right there, and nothing else is known. And what the file hides stays hidden.
        TextSpan[] blocks = [.. Blocks(file).Where(b => !IsHidden(file, b.Start) && !Quoted(file, b.Start))];
        Assert.Equal(blocks.Select(b => Mapped(file, b)), seen);

        StatementSyntax[] others = [.. statements.OfType<UnsafeStatementSyntax>().Where(s => s.ToString().Contains("AsmFoundation.Generated.", StringComparison.Ordinal))];
        Assert.All(others.SelectMany(s => s.DescendantNodesAndSelf().OfType<StatementSyntax>()).Where(s => s.ToString() != Step && !s.Ancestors().Any(a => a is LambdaExpressionSyntax)), s => Assert.True(IsHidden(copy, s.SpanStart), s.ToString()));
        string[] files = [.. Directives(file).Append(Path.GetFileName(file.FilePath))];
        Assert.All(others, s => Assert.Contains(Path.GetFileName(copy.GetMappedLineSpan(s.Span, TestContext.Current.CancellationToken).Path), files));

        // Some analyzers want braces under every if, or under none. A block without any has none in the copy either.
        Assert.Equal(Under(file), Under(copy));

        static IEnumerable<bool> Under(SyntaxTree tree) => tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<StatementSyntax>()
            .Where(s => s.Parent is (StatementSyntax or ElseClauseSyntax) and not (BlockSyntax or UnsafeStatementSyntax or LocalFunctionStatementSyntax) && !IsHidden(tree, s.Parent.SpanStart) && !Quoted(tree, s.SpanStart)).Select(s => s is BlockSyntax);
        static bool Quoted(SyntaxTree tree, int position) => tree.GetRoot(TestContext.Current.CancellationToken).FindToken(position).Parent!.AncestorsAndSelf().Any(n => n is InterpolatedStringExpressionSyntax);
        static IEnumerable<string> Directives(SyntaxTree tree) => tree.GetRoot(TestContext.Current.CancellationToken).DescendantTrivia().Select(t => t.GetStructure()).OfType<LineOrSpanDirectiveTriviaSyntax>().Select(d => Path.GetFileName(d.File.ValueText));
    }

    /// <summary>What somebody asks for in a hole is what the file would have said: the line and the name of the file.</summary>
    [Fact]
    public void A_hole_knows_its_line()
    {
        const string Text = "using System.Runtime.CompilerServices;\nclass C\n{\n    static int Line([CallerLineNumber] int line = 0, [CallerFilePath] string? file = null) => line;\n    void M(int a)\n    {\n        asm = $\"\"\"\n            mov {a}, 1\n            add {a}, {Line()}\n            \"\"\"; asm = $\"mov {a}, {Line()}\";\n    }\n}\n";
        (SyntaxTree file, SyntaxTree copy) = Copies(new() { ["Some.cs"] = Text }, false)["Some.cs"];
        // Each system has the hole once: x64 and ARM64.
        Assert.Equal(Asked(file).SelectMany(place => new[] { place, place }), Asked(copy));

        string[] Asked(SyntaxTree tree) => [.. tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>().Where(i => i.ToString() == "Line()").Select(i => Mapped(tree, i.Span))];
    }

    /// <summary>Other analyzers are heard about all lines without a block, as if there were no assembly at all, and never about generated C#.</summary>
    /// <param name="name">A case, or a file of the tour.</param><param name="windows">Whether its lines end as on Windows.</param>
    /// <returns>A task that fails with the first difference.</returns>
    [Theory]
    [MemberData(nameof(Files))]
    public async Task Other_analyzers_are_heard_as_before(string name, bool windows)
    {
        (SyntaxTree file, SyntaxTree copy) = Copied(name, windows);
        SourceText lines = await file.GetTextAsync(TestContext.Current.CancellationToken);
        List<TextSpan> values = [.. Values(file)];
        // The lines on which a block stands say nothing. A value makes that necessary only where it takes more than its own room, so for those both is right.
        HashSet<int> silent = [.. Blocks(file).SelectMany(b => Reach(Lines(b)))], either = [.. values.SelectMany(v => Reach(Lines(v)))];
        string[] before = [.. await Heard(file, t => !silent.Contains(Row(t)) && !either.Contains(Row(t)))], after = [.. await Heard(copy, _ => true)];
        Assert.Equal(before.Order(StringComparer.Ordinal), after.Where(w => !Allowed(w)).Order(StringComparer.Ordinal));

        IEnumerable<int> Lines(TextSpan span) => Enumerable.Range(lines.Lines.GetLinePosition(span.Start).Line, lines.Lines.GetLinePosition(span.End).Line - lines.Lines.GetLinePosition(span.Start).Line + 1);
        int Row(SyntaxToken token) => lines.Lines.GetLinePosition(token.SpanStart).Line;

        // No directive can stand in the middle of a string or a remark that takes several lines, so there the silence reaches further.
        IEnumerable<int> Reach(IEnumerable<int> rows)
        {
            (int first, int last) = (rows.First(), rows.Last());
            SyntaxNode root = file.GetRoot(TestContext.Current.CancellationToken);
            List<TextSpan> whole = [.. root.DescendantTokens().Select(t => t.Span).Concat(root.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>().Select(s => s.Span)).Concat(root.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.MultiLineCommentTrivia)).Select(t => t.Span))];
            // A block that has its lines for itself changes nothing beside them.
            if (whole.Where(s => Lines(s) is var own && own.First() < first && own.Last() == first).FirstOrDefault() is { Length: > 0 } above) return Reach(Enumerable.Range(Lines(above).First(), last - Lines(above).First() + 1));
            if (whole.Where(s => Lines(s) is var own && own.First() == last && own.Last() > last).FirstOrDefault() is { Length: > 0 } below) return Reach(Enumerable.Range(first, Lines(below).Last() - first + 1));
            if (whole.Where(s => Lines(s) is var own && own.First() < first && own.Last() > last).FirstOrDefault() is { Length: > 0 } around) return Reach(Lines(around));
            return Enumerable.Range(first, last - first + 1);
        }
        bool Allowed(string word) => either.Any(row => word.StartsWith($"{Path.GetFileName(file.FilePath)}:{row + 1}:", StringComparison.Ordinal));
    }

    /// <summary>The compiler's own warnings are heard on every line, also beside a text, but those that the file has switched off stay off.</summary>
    [Fact]
    public void The_compiler_is_heard_beside_a_text()
    {
        const string Before = "static class C\n{\n    static int M(int a)\n    {\n", After = "\n        return a;\n    }\n    static int Run(System.Func<int> what) => what();\n}\n";
        Assert.Equal([("CS0168", 5, 33)], Said("        asm = \"inc a\"; a++; int unused;"));
        Assert.Equal([("CS0168", 5, 13)], Said("        int unused; asm = \"inc a\"; a++;"));
        Assert.Empty(Said("#pragma warning disable CS0168\n        int unused; asm = \"inc a\"; a++;"));
        Assert.Equal([("CS0168", 8, 28)], Said("#pragma warning disable 168\n        asm = \"inc a\";\n#pragma warning restore CS0168\n        asm = \"inc a\"; int unused;"));
        Assert.Equal([("CS0168", 7, 28)], Said("#pragma warning disable\n#pragma warning restore CS0168\n        asm = \"inc a\"; int unused;"));
        Assert.Empty(Said("#pragma warning disable\n        asm = \"inc a\"; int unused;"));
        // In a hole it is heard once, however many systems the text is for.
        Assert.Equal([("CS0168", 5, 59)], Said("        asm = $\"mov {a}, {((System.Func<int>)(() => { int unused; return 1; }))()}\";"));
        Assert.Equal([("CS0168", 7, 39)], Said("        asm = $\"\"\"\n            mov {a}, 1\n            add {a}, {Run(() => { int unused; return 1; })}\n            \"\"\";"));
        Assert.Empty(Said("#pragma warning disable CS0168\n        asm = $\"mov {a}, {Run(() => { int unused; return 1; })}\";"));

        (string Id, int Line, int Column)[] Said(string body)
        {
            string path = Write("Some.cs", Before + body + After);
            var rewriter = new SourceRewriter(References, Harness.Parsing, new Severities(false, [], [], [], []), new SourceReader(null));
            Dictionary<string, string> copies = rewriter.Write(rewriter.Read([path, .. Words]));
            string text = copies.TryGetValue(path, out string? copy) ? copy : Before + body + After;
            // What the generated C# names is not there, so only this one warning is asked for.
            return [.. Harness.Compile(text).GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Id == "CS0168" && !d.IsSuppressed).Select(d => (d.Id, d.Location.GetMappedLineSpan().StartLinePosition.Line + 1, d.Location.GetMappedLineSpan().StartLinePosition.Character + 1))];
        }
    }

    /// <summary>A value and a question get names of the same length, so that nothing behind them moves. Only a hole that does something makes a condition necessary.</summary>
    /// <param name="line">An expression in the file.</param><param name="copied">What the compiler gets for it. A # stands for as many digits as fit, at least one.</param>
    [Theory]
    [InlineData("asm[\"lea eax, [a + b]\"]", "asm_v#(a, b)")]
    [InlineData("asm[\"mov eax, class\"]", "asm_v#(@class)")]
    [InlineData("asm[$\"mov eax, {a}; add eax, {a}\"]", "asm_v#(a)")]
    [InlineData("asm[$\"mov eax, {a + 2 * b}\"]", "asm_v#(a + 2 * b)")]
    [InlineData("asm[$\"mov eax, {_field}; add eax, {this._field}; add eax, 3\"]", "asm_v#(_field, this._field)")]
    [InlineData("asm[$\"mov eax, {(int)kind}; add eax, {kind}\"]", "asm_v#((int)kind, (int)kind)")]
    [InlineData("asm[$\"mov eax, {Next()}; add eax, {a}\"]", "(asm_s0 ? null : asm_v#(Next(), a))")]
    [InlineData("asm[$\"mov eax, {a / b}; add eax, {a}; nop\"]", "(asm_s0 ? null : asm_v#(a / b, a))")]
    [InlineData("asm[$\"mov eax, {_list.Count}\"]", "(asm_s0 ? null : asm_v#(_list.Count))")]
    public void A_value_takes_as_much_room_as_before(string line, string copied)
    {
        copied = copied.Replace("#", new string('0', Math.Max(1, line.Length - copied.Length + 1)));
        string path = Write("Some.cs", $"using System;\nclass C {{ int _field; List<int> _list = []; int Next() => ++_field;\nint M(int a, int b, int @class, DayOfWeek kind) =>\n{line} ?? a + b; }}\n");
        var rewriter = new SourceRewriter(References, Harness.Parsing, new Severities(false, [], [], [], []), new SourceReader(null));
        string copy = Assert.Single(rewriter.Write(rewriter.Read([path, .. Words]))).Value;
        Assert.Contains($"\n{copied}", copy);
        // Its member is there under the same name, with parameters of types that every file can name.
        Assert.Contains(copied[copied.IndexOf("asm_v", StringComparison.Ordinal)..copied.IndexOf('(', copied.IndexOf("asm_v", StringComparison.Ordinal))] + "(int p0", string.Concat(rewriter.Members));
    }

    /// <summary>
    /// A path in the file's own directives begins where the file lies, and the copy lies elsewhere. In full it is right everywhere; but a project that maps its paths wants the same program
    /// from every folder, and then nothing in the copy may say which one it was.
    /// </summary>
    /// <param name="movable">Whether the copy names files by the way from its own folder.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_finds_the_files_that_directives_name(bool movable)
    {
        string home = Path.Combine(_folder, "copies", "0");
        SyntaxTree copy = Copies(new() { ["Case.cs"] = s_cases["Lines that are said to be others"] }, false, movable ? _ => home : null)["Case.cs"].Copy;
        List<string> paths = [.. copy.GetRoot(TestContext.Current.CancellationToken).DescendantTrivia().Select(t => t.GetStructure()).OfType<DirectiveTriviaSyntax>().SelectMany(d => d.DescendantTokens()).Where(t => t.IsKind(SyntaxKind.StringLiteralToken)).Select(t => t.ValueText).Where(p => p.Contains('.', StringComparison.Ordinal)).Distinct()];
        Assert.All(paths, p => Assert.Equal(!movable, Path.IsPathRooted(p)));
        Assert.Equal(movable, !copy.ToString().Contains(_folder, StringComparison.Ordinal));
        Assert.Equal([Path.Combine(_folder, "Case.cs"), Path.Combine(_folder, "folder", "page.razor"), Path.Combine(_folder, "grammar.y")], paths.Select(p => Path.GetFullPath(p, home)).Order(StringComparer.Ordinal));
    }

    /// <summary>A debugger compares the file that it finds with the one that the program was made from.</summary>
    [Fact]
    public void It_says_which_version_of_the_file_it_was()
    {
        const string Text = "class C { void M(int a) { asm = \"inc a\"; } }\n";
        string path = Write("Some.cs", Text);
        var rewriter = new SourceRewriter(References, Harness.Parsing, new Severities(false, [], [], [], []), new SourceReader(null));
        string sum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text)));
        Assert.StartsWith($"#pragma checksum \"{path}\" \"{{8829d00f-11b8-4213-878b-770e8597ac16}}\" \"{sum}\"\n#line 1 \"{path}\"\n", Assert.Single(rewriter.Read([path, .. Words])).Value);
    }

    // ------------------------------------------------------------------ what the tests ask with

    /// <summary>Reads a file that is a part of this assembly.</summary><param name="name">Its name there.</param><returns>Its text.</returns>
    private static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(GivenACopy).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    /// <summary>Writes a file into the folder.</summary><param name="name">Its name.</param><param name="text">What is in it.</param><returns>Its full path.</returns>
    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>The tour's files with their copies, by their names, for both kinds of line ends. They need each other, and making the copies takes longer than all the questions.</summary>
    private static readonly Dictionary<bool, Lazy<Dictionary<string, (SyntaxTree File, SyntaxTree Copy)>>> s_tour = new[] { false, true }.ToDictionary(windows => windows, windows => new Lazy<Dictionary<string, (SyntaxTree, SyntaxTree)>>(() =>
    {
        using var home = new GivenACopy();
        return home.Copies(typeof(GivenACopy).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("tour/", StringComparison.Ordinal)).ToDictionary(n => n, n => Resource(n)), windows);
    }));

    /// <summary>A file and its copy.</summary>
    /// <param name="name">A case, or a file of the tour.</param><param name="windows">Whether its lines end as on Windows.</param>
    /// <returns>Both as C# reads them.</returns>
    private (SyntaxTree File, SyntaxTree Copy) Copied(string name, bool windows) => s_cases.TryGetValue(name, out string? text) ? Copies(new() { ["Case.cs"] = text }, windows)["Case.cs"] : s_tour[windows].Value[name];

    /// <summary>Makes the copies of files that belong together.</summary>
    /// <param name="files">Their C#, by their names.</param><param name="windows">Whether their lines end as on Windows.</param>
    /// <param name="folder">Where a copy will lie, when it shall name files by the way from there.</param>
    /// <returns>Each file with its copy, both read by C#.</returns>
    private Dictionary<string, (SyntaxTree File, SyntaxTree Copy)> Copies(Dictionary<string, string> files, bool windows, Func<string, string>? folder = null)
    {
        Dictionary<string, string> paths = files.ToDictionary(f => f.Key, f => Write(Path.GetFileName(f.Key), f.Value.ReplaceLineEndings(windows ? "\r\n" : "\n")));
        var rewriter = new SourceRewriter(References, Harness.Parsing, new Severities(false, [], [], ["ASM0206", "ASM0208", "ASM0209", "ASM0210", "ASM0212"], []), new SourceReader(null), folder);
        Dictionary<string, string> copies = rewriter.Write(rewriter.Read([.. paths.Values, .. Words]));
        return paths.ToDictionary(p => p.Key, p =>
        {
            Assert.True(copies.TryGetValue(p.Value, out string? copy), $"{p.Key} has no assembly");
            return (Tree(File.ReadAllText(p.Value), p.Value), Tree(copy, Path.Combine(_folder, "copies", "0", Path.GetFileName(p.Key))));
        });

        static SyntaxTree Tree(string text, string path) => CSharpSyntaxTree.ParseText(text, Harness.Parsing, path, Encoding.UTF8);
    }

    /// <summary>.NET's own assemblies, by their paths.</summary>
    private static IReadOnlyList<string> References => [.. Harness.Compile("").References.Select(r => r.Display!)];

    /// <summary>The words as files, as a project has them, with the usings that the tour's project adds.</summary>
    private IEnumerable<string> Words => [.. Harness.Compile("").SyntaxTrees.Skip(1).Select(t => Write(t.FilePath, t.ToString())), Write("More.cs", "global using System.Linq; global using System.IO; global using System.Net.Http;")];

    /// <summary>The blocks of a file: the statement that goes, or the whole body behind an arrow.</summary>
    /// <param name="file">The file.</param><returns>Their places.</returns>
    private static IEnumerable<TextSpan> Blocks(SyntaxTree file) => file.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(AsmSpelling.IsBlock).Select(block => block.Parent switch
    {
        ExpressionStatementSyntax statement => statement.Span,
        ArrowExpressionClauseSyntax { Parent: { } member } arrow => TextSpan.FromBounds(arrow.ArrowToken.SpanStart, member.Span.End),
        _ => block.Span,
    });

    /// <summary>The values and the questions of a file.</summary>
    /// <param name="file">The file.</param><returns>Their places.</returns>
    private static IEnumerable<TextSpan> Values(SyntaxTree file) => file.GetRoot(TestContext.Current.CancellationToken).DescendantNodes()
        .Where(n => (n is ElementAccessExpressionSyntax value && AsmSpelling.Target(value.Expression) is not null) || (n is ExpressionSyntax question && AsmSpelling.IsSkipped(question))).Select(n => n.Span);

    /// <summary>Where words stand, for C# and for whoever reads its messages.</summary>
    /// <param name="tree">A file or a copy.</param><param name="wanted">Which words.</param>
    /// <returns>File, line, column and word. A word behind the file's own #line hidden has no place.</returns>
    private IEnumerable<string> Places(SyntaxTree tree, Func<SyntaxToken, bool> wanted) => tree.GetRoot(TestContext.Current.CancellationToken).DescendantTokens().Where(t => t.Span.Length > 0 && wanted(t)).Select(t => Place(tree, t));

    /// <summary>Where a word stands.</summary><param name="tree">Its file or copy.</param><param name="token">The word.</param><returns>File, line, column and the word.</returns>
    private string Place(SyntaxTree tree, SyntaxToken token)
    {
        FileLinePositionSpan place = tree.GetMappedLineSpan(token.Span, TestContext.Current.CancellationToken);
        // The file spells its own #line as it likes; the copy lies elsewhere and has to spell it out.
        return tree.GetLineVisibility(token.SpanStart, TestContext.Current.CancellationToken) == LineVisibility.Hidden ? $"hidden: {token.Text}"
            : $"{Path.GetFileName(place.Path)}:{place.StartLinePosition.Line + 1}:{place.StartLinePosition.Character + 1}: {token.Text.ReplaceLineEndings("\n")}";
    }

    /// <summary>Whether a debugger never stops at a place.</summary><param name="tree">The file or the copy.</param><param name="position">The place.</param><returns>True behind a #line hidden.</returns>
    private static bool IsHidden(SyntaxTree tree, int position) => tree.GetLineVisibility(position, TestContext.Current.CancellationToken) == LineVisibility.Hidden;

    /// <summary>The holes of a file's blocks whose expressions are more than a name. Those of blocks in a string with holes have no lines of their own.</summary>
    /// <param name="file">The file.</param><returns>The holes, each as often as it is written.</returns>
    private static IEnumerable<InterpolationSyntax> Holes(SyntaxTree file) => file.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<AssignmentExpressionSyntax>()
        .Where(b => AsmSpelling.IsBlock(b) && !b.Ancestors().Any(a => a is InterpolatedStringExpressionSyntax))
        // Of several holes with the same expression the first one is evaluated.
        .SelectMany(b => (b.Right as InterpolatedStringExpressionSyntax)?.Contents.OfType<InterpolationSyntax>().Where(h => h.Expression is not IdentifierNameSyntax).DistinctBy(h => h.Expression.ToString()) ?? []);

    /// <summary>A part of a file as C# reports it.</summary><param name="tree">The file or the copy.</param><param name="span">The part.</param><returns>File, beginning and end.</returns>
    private string Mapped(SyntaxTree tree, TextSpan span)
    {
        FileLinePositionSpan place = tree.GetMappedLineSpan(span, TestContext.Current.CancellationToken);
        return $"{Path.GetFileName(place.Path)}:{place.StartLinePosition}-{place.EndLinePosition}";
    }

    /// <summary>What comes through of an analyzer that marks every word.</summary>
    /// <param name="tree">A file or a copy.</param><param name="wanted">Which words to look at.</param>
    /// <returns>The places of the marks that no pragma has silenced.</returns>
    private async Task<IEnumerable<string>> Heard(SyntaxTree tree, Func<SyntaxToken, bool> wanted)
    {
        CompilationWithAnalyzers all = CSharpCompilation.Create("heard", [tree]).WithAnalyzers([new Complainer("X0001", file => file.DescendantTokens().Where(t => t.Span.Length > 0).Select(t => t.GetLocation()))]);
        SyntaxNode root = await tree.GetRootAsync(TestContext.Current.CancellationToken);
        return (await all.GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)).Where(d => !d.IsSuppressed).Select(d => root.FindToken(d.Location.SourceSpan.Start)).Where(wanted).Select(t => Place(tree, t));
    }
}
