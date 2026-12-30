using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Finds the assembly in a project's C# files and writes the copies that the compiler gets instead of them.</summary>
/// <remarks>
/// In a copy each text is replaced by the C# that brings its machine code to its place, see <see cref="Blocks"/>. Every line stays where it was,
/// and the copy says which file it stands for, so that errors, breakpoints and stack traces name the file that somebody has written.
/// <para>
/// It works in two steps, because the machine code comes before the C# around it: only its length says how much room C# has to leave. The first
/// step reads and leaves marks, the second fills them in.
/// </para>
/// </remarks>
/// <param name="references">The project's reference assemblies: the types of variables come from them.</param>
/// <param name="options">How the project's C# is read: its version and its symbols for #if.</param>
/// <param name="severities">What the project wants to hear about which rule, from its .editorconfig files; null without any.</param>
internal sealed class SourceRewriter(IReadOnlyList<string> references, CSharpParseOptions options, SyntaxTreeOptionsProvider? severities)
{
    /// <summary>A quick look whether a file can have anything to do with assembly: nearly none does, and then nothing of the project is read.</summary>
    private static readonly Regex s_maybe = new(@"\basm\b", RegexOptions.CultureInvariant);

    /// <summary>The texts' places, in the order of the images' tables.</summary>
    public List<Site> Sites { get; } = [];
    /// <summary>What goes into the marks: for each number the C# that a text, or a value in the hole of another value, becomes.</summary>
    private readonly List<Func<string>> _pieces = [];
    /// <summary>The numbers of the values in expressions, by their indexers: one may stand in a hole of another.</summary>
    private readonly Dictionary<ExpressionSyntax, int> _values = [];
    /// <summary>The functions in which some text moves the stack pointer, in the order in which they were found.</summary>
    private readonly List<SyntaxNode> _moved = [];

    /// <summary>What stands in a draft where a text's C# will be: characters that no C# file contains, on both sides of a number.</summary>
    /// <param name="piece">The number.</param><returns>The mark.</returns>
    private static string Mark(int piece) => $"\uE000{piece}\uE001";

    /// <summary>Reads all files.</summary>
    /// <param name="paths">The project's C# files.</param>
    /// <returns>Drafts of the files that must be compiled in a changed copy, by path. <see cref="Write"/> finishes them.</returns>
    /// <exception cref="IOException">A file cannot be read.</exception>
    /// <exception cref="AsmException">A text is wrong, or used where it cannot work.</exception>
    public Dictionary<string, string> Read(IReadOnlyList<string> paths)
    {
        var written = paths.ToDictionary(p => p, File.ReadAllText);
        HashSet<string> suspects = [.. written.Where(f => !IsOwn(f.Value) && s_maybe.IsMatch(f.Value)).Select(f => f.Key)];
        var changed = new Dictionary<string, string>();
        if (suspects.Count == 0) return changed;

        var texts = written.ToDictionary(p => p.Key, p => suspects.Contains(p.Key) ? Braces.Take(p.Value, p.Key, options) : p.Value);
        Dictionary<string, SyntaxTree> trees = texts.AsParallel().ToDictionary(p => p.Key, p => CSharpSyntaxTree.ParseText(Microsoft.CodeAnalysis.Text.SourceText.From(p.Value, Encoding.UTF8), options, p.Key));
        var compilation = CSharpCompilation.Create("texts", paths.Select(p => trees[p]), references.Select(r => MetadataReference.CreateFromFile(r)),
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true).WithSyntaxTreeOptionsProvider(severities));
        Check(compilation, [.. suspects.Select(s => trees[s])]);

        foreach (string path in paths.Where(suspects.Contains))
        {
            SemanticModel model = compilation.GetSemanticModel(trees[path]);
            SyntaxNode root = trees[path].GetRoot();
            // Collected first and applied from the end, so that earlier positions stay right.
            var edits = new List<(int Start, int Length, string Text)>();
            // A block may stand wherever a statement may: in a lambda, in a property, in the program itself. Or it is all of a method.
            var known = new Dictionary<SyntaxNode, List<Site>>();
            foreach (AssignmentExpressionSyntax block in root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(AsmSpelling.IsBlock)) Block(block, model, path, edits, known);
            foreach (ExpressionSyntax skipped in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(AsmSpelling.IsSkipped)) Skipped(skipped, model, edits, known);
            Values(root, model, path, edits, known);
            // A file with braces is no C#, whether or not anything in it was understood: its copy gets the better error.
            if (edits.Count == 0 && texts[path] == written[path]) continue;
            string result = texts[path];
            // Of two at the same place the one that only adds something comes last: what it adds must not be replaced with the rest.
            foreach ((int start, int length, string text) in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.Length))
            {
                // The lines of what goes are kept as empty ones: nothing below may move.
                string lines = new('\n', result.AsSpan(start, length).Count('\n'));
                result = string.Concat(result.AsSpan(0, start), text, lines, result.AsSpan(start + length));
            }
            changed[path] = $"#line 1 \"{path}\"\n{Headless(result)}";
        }
        return changed;
    }

    /// <summary>Finishes the drafts, now that the machine code is there.</summary>
    /// <param name="drafts">What <see cref="Read"/> has given.</param>
    /// <returns>The files that must be compiled in a changed copy, by path.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public Dictionary<string, string> Write(Dictionary<string, string> drafts)
    {
        return drafts.ToDictionary(d => d.Key, d => Filled(d.Value));

        // A text's C# may have a mark in it again: a value in the hole of another value.
        string Filled(string draft) => Regex.Replace(Regex.Replace(draft, "\uE000(\\d+)\uE001", m => Filled(_pieces[int.Parse(m.Groups[1].ValueSpan)]())), "\uE002(\\d+)\uE003", m => Blocks.Steady(int.Parse(m.Groups[1].ValueSpan)));
    }

    /// <summary>Whether a file is the package's own: the words themselves are no use of them.</summary>
    /// <param name="text">The file.</param><returns>True for the sources that the package adds to every project.</returns>
    private static bool IsOwn(string text) => text.StartsWith("// <auto-generated/> by AsmFoundation.Sdk.InlineAssembly", StringComparison.Ordinal);

    /// <summary>Empties the lines that may stand only at the very beginning of a program of one file: #! for Unix and #: for dotnet run. A copy begins with another line.</summary>
    /// <param name="text">The file.</param><returns>The same number of lines.</returns>
    private static string Headless(string text) => Regex.Replace(text, @"\A(?:[ \t]*(?://[^\n]*|\#[!:][^\n]*)?\r?\n)+", head => Regex.Replace(head.Value, @"(?m)^[ \t]*\#[!:][^\r\n]*", ""));

    /// <summary>Says in the build what the analyzer says in the editor.</summary>
    /// <param name="compilation">The files as they were written.</param>
    /// <param name="suspects">The files that may have assembly in them.</param>
    /// <exception cref="AsmException">Something is wrong for sure; the assembler would only say it less clearly.</exception>
    private static void Check(CSharpCompilation compilation, ImmutableArray<SyntaxTree> suspects)
    {
        // An analyzer that throws is silent in a build by default; here that would be a mistake of ours that nobody sees.
        Exception? broken = null;
        CompilationWithAnalyzers checks = compilation.WithAnalyzers([new AsmAnalyzer()], new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), (e, _, _) => broken ??= e, concurrentAnalysis: true, logAnalyzerExecutionTime: false));
        // Only the files that can have any: the others are there because their types are needed.
        List<Diagnostic> found = [.. suspects.AsParallel().AsOrdered().SelectMany(t => checks.GetAnalyzerSemanticDiagnosticsAsync(compilation.GetSemanticModel(t), null, default).GetAwaiter().GetResult())
            .Where(d => !d.IsSuppressed && d.Severity >= DiagnosticSeverity.Warning)];
        if (broken is not null) throw new AsmException($"AsmFoundation.Sdk.InlineAssembly : error ASM0299: The checks have failed, which is a mistake of the package and not of the project: {broken.ToString().ReplaceLineEndings(" ")}");
        IEnumerable<string> lines = found.Select(d =>
        {
            FileLinePositionSpan place = d.Location.GetLineSpan();
            return $"{place.Path}({place.StartLinePosition.Line + 1},{place.StartLinePosition.Character + 1},{place.EndLinePosition.Line + 1},{place.EndLinePosition.Character + 1}): {d.Severity.ToString().ToLowerInvariant()} {d.Id}: {d.GetMessage()}";
        });
        if (found.Any(d => d.Severity == DiagnosticSeverity.Error)) throw new AsmException(string.Join('\n', lines));
        foreach (string line in lines) Console.WriteLine(line);
    }

    /// <summary>Makes the places of a text: one for each CPU, and more where two versions have different values.</summary>
    /// <param name="text">The text as it stands in the file.</param><param name="path">The file.</param>
    /// <returns>The places, with their numbers. None for a block that a closer one replaces everywhere.</returns>
    /// <exception cref="AsmException">There is no translation for a system, or the type of a value is not known.</exception>
    private List<Site> Places(AsmText text, string path)
    {
        int line = text.Value.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        // The analyzer has said all of this at the right word. What it cannot say is a type that C# itself does not know; the compiler will name it.
        if (text.Operands.FirstOrDefault(o => o.Size == 0) is { } odd)
            throw new AsmException($"{path}({line}): error ASM0290: The type of '{odd.Name}' is not known. A type that a source generator writes comes too late for assembly: declare the variable with a type of C# itself");
        var places = new List<Site>();
        foreach (IGrouping<string, AsmVersion> alike in AsmVersion.Of(text).Select(v => v.Refusal is null ? v : throw new AsmException($"{path}({line}): error ASM022{(v.System == AsmSystem.Arm64 ? 2 : 1)}: This cannot be translated for {AsmSpelling.Place(v.System)}: {v.Refusal.Why}")).GroupBy(v => Site.Interface(v.Text!)))
        {
            var site = new Site(Sites.Count, [.. alike], path, line);
            Sites.Add(site);
            places.Add(site);
        }
        return places;
    }

    /// <summary>A block: <c>asm = """ ... """;</c>, a property being set.</summary>
    /// <param name="block">An assignment that is spelled like a block.</param>
    /// <param name="model">The meaning of the names around it.</param>
    /// <param name="path">Its file.</param>
    /// <param name="edits">Receives the replacement of the statement, or of the method's whole body behind its arrow.</param>
    /// <param name="known">Receives the block's places, for <c>asm.skipped</c>.</param>
    /// <exception cref="AsmException">There is no translation for a system.</exception>
    private void Block(AssignmentExpressionSyntax block, SemanticModel model, string path, List<(int, int, string)> edits, Dictionary<SyntaxNode, List<Site>> known)
    {
        // Somebody else's asm, or a text that the analyzer has already refused.
        if (AsmText.Read(block.Right, model) is not { Assignment: not null } text) return;
        List<Site> places = known[block] = Places(text, path);
        // .NET compiles what stands in a catch or a finally as functions of their own, which find their way out by the stack pointer.
        SyntaxNode home = block.Ancestors().First(n => AsmGroup.IsHome(n) || n is CompilationUnitSyntax);
        bool steady = !block.Ancestors().TakeWhile(n => n != home).Any(n => n is CatchClauseSyntax or FinallyClauseSyntax);
        foreach (Site site in places)
        {
            site.Held = text.Home?.IsAsync == true || AsmGroup.IsIterator(block);
            site.Steady = steady;
        }
        // The last block of a piece of work speaks for all of them, and by the time it is written they are all known.
        AsmGroup group = AsmGroup.Of(block);
        IReadOnlyList<AssignmentExpressionSyntax> work = group.Works.First(w => w.Contains(block));
        bool asks = !group.Asked && work[^1] == block && AsmSpelling.Systems.All(s => AsmGroup.Covers(work, s));
        _pieces.Add(() => Blocks.Statement(places, model, Spelled, asks ? Nowhere() : ""));
        string mark = Mark(_pieces.Count - 1);
        bool begins = steady && places.Any(p => p.Versions.Values.Any(v => v.Text!.Stack.Moves)) && !_moved.Contains(home);
        if (block.Parent is not ExpressionStatementSyntax statement)
        {
            // "=> asm = ..." gets braces, because what takes the text's place are statements. A method's arrow and semicolon go; a lambda keeps its arrow.
            SyntaxNode whole = block.Parent is ArrowExpressionClauseSyntax { Parent: { } member } ? member : block;
            int from = whole == block ? block.SpanStart : ((ArrowExpressionClauseSyntax)block.Parent!).ArrowToken.SpanStart;
            edits.Add((from, whole.Span.End - from, $"{{ {(begins ? Begin() : "")}{mark} }}"));
            return;
        }
        edits.Add((statement.SpanStart, statement.Span.Length, mark));

        if (!begins) return;
        BlockSyntax? body = home switch { BaseMethodDeclarationSyntax m => m.Body, LocalFunctionStatementSyntax f => f.Body, AnonymousFunctionExpressionSyntax f => f.Block, AccessorDeclarationSyntax a => a.Body, _ => null };
        // The program itself has no braces: there the first statement is where it begins.
        edits.Add((body?.OpenBraceToken.Span.End ?? ((CompilationUnitSyntax)home).Members.OfType<GlobalStatementSyntax>().First().SpanStart, 0, Begin()));

        // The mark for the statement at the beginning of a function in which a text moves the stack pointer.
        string Begin()
        {
            _moved.Add(home);
            return $"\uE002{_moved.Count - 1}\uE003";
        }

        // For a process that no text is made for: a program that goes on as if the work had been done is the one thing that must not happen.
        string Nowhere()
        {
            Site[] all = [.. work.Where(known.ContainsKey).SelectMany(b => known[b])];
            return all.Any(s => s.Text.Needed) ? $"if ({None(all)}) global::AsmFoundation.Generated.AsmBlocks.Nowhere({SymbolDisplay.FormatLiteral($"{Path.GetFileName(path)}, line {block.GetLocation().GetLineSpan().StartLinePosition.Line + 1}", true)}); " : "";
        }
    }

    /// <summary><c>asm.skipped</c>: true where none of the blocks right above it had machine code for this process.</summary>
    /// <param name="skipped">An expression that is spelled like the question.</param>
    /// <param name="model">Tells ours from somebody else's.</param>
    /// <param name="edits">Receives the answer, which the JIT takes for a constant.</param>
    /// <param name="known">The blocks' places.</param>
    private static void Skipped(ExpressionSyntax skipped, SemanticModel model, List<(int, int, string)> edits, Dictionary<SyntaxNode, List<Site>> known)
    {
        if (!AsmSpelling.Ours(model.GetSymbolInfo(skipped).Symbol) || AsmGroup.Above(skipped) is not { } group) return;
        edits.Add((skipped.SpanStart, skipped.Span.Length, $"({None([.. group.Blocks.Where(known.ContainsKey).SelectMany(b => known[b])])})"));
    }

    /// <summary>The question whether none of some places has machine code in this process.</summary>
    /// <param name="places">The places.</param><returns>An expression that the JIT takes for a constant.</returns>
    private static string None(IReadOnlyCollection<Site> places) => places.Count == 0 ? "true" : string.Join(" && ", places.Select(s => $"global::AsmFoundation.Generated.AsmImage.F{s.Index} == 0"));

    /// <summary>The values: <c>asm["..."]</c> in the middle of an expression.</summary>
    /// <param name="root">A file.</param>
    /// <param name="model">Its meaning.</param>
    /// <param name="path">Its name.</param>
    /// <param name="edits">Receives the replacements.</param>
    /// <param name="known">The blocks: a value in one of their holes gets no replacement of its own.</param>
    /// <exception cref="AsmException">There is no translation for a system.</exception>
    private void Values(SyntaxNode root, SemanticModel model, string path, List<(int, int, string)> edits, Dictionary<SyntaxNode, List<Site>> known)
    {
        foreach (ElementAccessExpressionSyntax value in root.DescendantNodes().OfType<ElementAccessExpressionSyntax>().Where(e => e.ArgumentList.Arguments.Count == 1 && AsmSpelling.Target(e.Expression) is not null))
        {
            if (AsmText.Read(value.ArgumentList.Arguments[0].Expression, model) is not { } text) continue;
            List<Site> places = Places(text, path);
            _pieces.Add(() => Blocks.Value(places, Spelled));
            _values[value] = _pieces.Count - 1;
            // One in a hole of another text is written with that.
            if (!value.Ancestors().Any(n => (n is ElementAccessExpressionSyntax other && _values.ContainsKey(other)) || known.ContainsKey(n))) edits.Add((value.SpanStart, value.Span.Length, Mark(_pieces.Count - 1)));
        }
    }

    /// <summary>A hole's expression on one line, with marks for the texts in it.</summary>
    /// <param name="hole">The expression.</param><returns>Its text.</returns>
    private string Spelled(ExpressionSyntax hole)
    {
        IEnumerable<ExpressionSyntax> inner = hole.DescendantNodesAndSelf(n => n is not ElementAccessExpressionSyntax value || !_values.ContainsKey(value)).OfType<ElementAccessExpressionSyntax>().Where(_values.ContainsKey);
        return hole.ReplaceNodes(inner, (old, _) => SyntaxFactory.IdentifierName(Mark(_values[old]))).WithoutTrivia().NormalizeWhitespace("", " ").ToString();
    }
}
