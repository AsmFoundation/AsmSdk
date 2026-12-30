using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Finds the assembly in a project's C# files and writes the copies that the compiler gets instead of them.</summary>
/// <remarks>
/// In a copy each text is replaced by the C# that brings its machine code to its place, see <see cref="Blocks"/>. Everything else keeps its line and its column,
/// and the copy says which file it stands for, see <see cref="Copy"/>: errors, breakpoints and stack traces name the file that somebody has written.
/// <para>
/// It works in two steps, because the machine code comes before the C# around it: only its length says how much room C# has to leave. The first
/// step reads and leaves marks, the second fills them in.
/// </para>
/// </remarks>
/// <param name="references">The project's reference assemblies: the types of variables come from them.</param>
/// <param name="options">How the project's C# is read: its version and its symbols for #if.</param>
/// <param name="severities">What the project wants to hear about which rule.</param>
/// <param name="reader">Reads the files.</param>
/// <param name="folder">Tells for a file where its copy will lie, when copies shall name their files by the way from there. Null when they name them in full.</param>
internal sealed class SourceRewriter(IReadOnlyList<string> references, CSharpParseOptions options, Severities severities, SourceReader reader, Func<string, string>? folder = null)
{
    /// <summary>A quick look whether a file can have anything to do with assembly: nearly none does, and then nothing of the project is read.</summary>
    private static readonly Regex s_maybe = new(@"\basm\b", RegexOptions.CultureInvariant);

    /// <summary>The texts' places, in the order of the images' tables.</summary>
    public List<Site> Sites { get; } = [];
    /// <summary>The generated methods and properties that the copies name, as C#: one piece for each value and for each question.</summary>
    public List<string> Members { get; } = [];
    /// <summary>What goes into the marks: for each number the C# that a block becomes.</summary>
    private readonly List<Func<string>> _pieces = [];
    /// <summary>What stands in the copies for the values and the questions, by their expressions. A value may stand in a hole of another text.</summary>
    private readonly Dictionary<ExpressionSyntax, string> _answers = [];
    /// <summary>The functions in which some text moves the stack pointer, in the order in which they were found.</summary>
    private readonly List<SyntaxNode> _moved = [];

    /// <summary>What stands in a draft where a text's C# will be: characters that no C# file contains, on both sides of a number.</summary>
    /// <param name="piece">The number.</param><returns>The mark.</returns>
    private static string Mark(int piece) => $"\uE000{piece}\uE001";

    /// <summary>Reads all files.</summary>
    /// <param name="paths">The project's C# files.</param>
    /// <returns>Drafts of the files that must be compiled in a changed copy, by path. <see cref="Write"/> finishes them.</returns>
    /// <exception cref="IOException">A file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">A file must not be read.</exception>
    /// <exception cref="AsmException">A text is wrong, or used where it cannot work.</exception>
    public Dictionary<string, string> Read(IReadOnlyList<string> paths)
    {
        var files = paths.ToDictionary(p => p, reader.Read);
        var written = files.ToDictionary(f => f.Key, f => f.Value.ToString());
        HashSet<string> suspects = [.. written.Where(f => !IsOwn(f.Value) && s_maybe.IsMatch(f.Value)).Select(f => f.Key)];
        var changed = new Dictionary<string, string>();
        if (suspects.Count == 0) return changed;

        var texts = written.ToDictionary(p => p.Key, p => suspects.Contains(p.Key) ? Braces.Take(p.Value, p.Key, options) : p.Value);
        // The work is in a Select, because ToDictionary calls its functions on this thread alone, one after the other.
        Dictionary<string, SyntaxTree> trees = texts.AsParallel().Select(p => (Path: p.Key, Tree: CSharpSyntaxTree.ParseText(SourceText.From(p.Value, Encoding.UTF8), options, p.Key))).ToDictionary(t => t.Path, t => t.Tree);
        var compilation = CSharpCompilation.Create("texts", paths.Select(p => trees[p]), references.Select(r => MetadataReference.CreateFromFile(r)), severities.Options);
        Check(compilation, [.. suspects.Select(s => trees[s])]);

        foreach (string path in paths.Where(suspects.Contains))
        {
            SemanticModel model = compilation.GetSemanticModel(trees[path]);
            SyntaxNode root = trees[path].GetRoot();
            var edits = new List<Edit>();
            // A block may stand wherever a statement may: in a lambda, in a property, in the program itself. Or it is all of a method.
            var known = new Dictionary<SyntaxNode, List<Site>>();
            foreach (AssignmentExpressionSyntax block in root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(AsmSpelling.IsBlock)) Block(block, model, path, edits, known);
            foreach (ExpressionSyntax skipped in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(AsmSpelling.IsSkipped)) Skipped(skipped, model, edits, known);
            Values(root, model, path, edits);
            // A file with braces is no C#, whether or not anything in it was understood: its copy gets the better error.
            if (edits.Count > 0 || texts[path] != written[path]) changed[path] = Copy.Write(trees[path], files[path].GetChecksum(), severities.Step(path), edits, folder?.Invoke(path));
        }
        return changed;
    }

    /// <summary>Finishes the drafts, now that the machine code is there.</summary>
    /// <param name="drafts">What <see cref="Read"/> has given.</param>
    /// <returns>The files that must be compiled in a changed copy, by path.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public Dictionary<string, string> Write(Dictionary<string, string> drafts)
    {
        return drafts.ToDictionary(d => d.Key, d => Regex.Replace(d.Value, "\uE000(\\d+)\uE001", m => _pieces[int.Parse(m.Groups[1].ValueSpan)]()));
    }

    /// <summary>Whether a file is the package's own: the words themselves are no use of them.</summary>
    /// <param name="text">The file.</param><returns>True for the sources that the package adds to every project.</returns>
    private static bool IsOwn(string text) => text.StartsWith("// <auto-generated/> by AsmFoundation.Sdk.InlineAssembly", StringComparison.Ordinal);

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
    /// <exception cref="AsmException">There is no translation for a system.</exception>
    private List<Site> Places(AsmText text, string path)
    {
        int line = text.Value.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var places = new List<Site>();
        foreach (IGrouping<string, AsmVersion> alike in AsmVersion.Of(text).Select(v => v.Refusal is null ? v : throw new AsmException($"{path}({line}): error ASM022{(v.System == AsmSystem.Arm64 ? 2 : 1)}: This cannot be translated for {AsmSpelling.Place(v.System)}: {v.Refusal.Why}")).GroupBy(v => Site.Interface(v.Text!)))
        {
            var site = new Site(Sites.Count, [.. alike], path, line);
            Sites.Add(site);
            places.Add(site);
        }
        return places;
    }

    /// <summary>Whether C# knows the types of all values in a text.</summary>
    /// <remarks>
    /// Where it does not, the text stays in the copy as it is. Mostly somebody has mistyped a name, and the compiler, which comes next, says that best. Or a source generator writes
    /// the type, for which this step comes too early: then the compiler finds nothing wrong, and the analyzer says it (ASM0227).
    /// </remarks>
    /// <param name="text">A text.</param><returns>False when one of its values has no type yet.</returns>
    private static bool IsKnown(AsmText text) => text.Operands.All(o => o.Size != 0);

    /// <summary>A block: <c>asm = """ ... """;</c>, a property being set.</summary>
    /// <param name="block">An assignment that is spelled like a block.</param>
    /// <param name="model">The meaning of the names around it.</param>
    /// <param name="path">Its file.</param>
    /// <param name="edits">Receives the replacement of the statement, or of the method's whole body behind its arrow.</param>
    /// <param name="known">Receives the block's places, for <c>asm.skipped</c>.</param>
    /// <exception cref="AsmException">There is no translation for a system.</exception>
    private void Block(AssignmentExpressionSyntax block, SemanticModel model, string path, List<Edit> edits, Dictionary<SyntaxNode, List<Site>> known)
    {
        // Somebody else's asm, or a text that the analyzer has already refused.
        if (AsmText.Read(block.Right, model) is not { Assignment: not null } text || !IsKnown(text)) return;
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
        // Between the quotes of a string no line can say where it belongs.
        bool quoted = block.Ancestors().Any(n => n is InterpolatedStringExpressionSyntax);
        _pieces.Add(() => Blocks.Statement(places, model, Spelled, quoted ? (hole, _) => Spelled(hole) : (hole, heard) => Copy.Hole(hole, Answered(hole).ToString(), heard, folder?.Invoke(path)), asks ? Nowhere() : ""));
        string mark = Mark(_pieces.Count - 1);
        bool begins = steady && places.Any(p => p.Versions.Values.Any(v => v.Text!.Stack.Moves)) && !_moved.Contains(home);
        if (block.Parent is not ExpressionStatementSyntax statement)
        {
            // "=> asm = ..." gets braces, because what takes the text's place are statements. A method's arrow and semicolon go; a lambda keeps its arrow.
            SyntaxNode whole = block.Parent is ArrowExpressionClauseSyntax { Parent: { } member } ? member : block;
            int from = whole == block ? block.SpanStart : ((ArrowExpressionClauseSyntax)block.Parent!).ArrowToken.SpanStart;
            edits.Add(new Edit(from, whole.Span.End - from, $"{{ {(begins ? Begin() + " " : "")}{mark} }}", TextSpan.FromBounds(from, whole.Span.End)));
            return;
        }
        edits.Add(new Edit(statement.SpanStart, statement.Span.Length, mark, statement.Span));

        if (!begins) return;
        BlockSyntax? body = home switch { BaseMethodDeclarationSyntax m => m.Body, LocalFunctionStatementSyntax f => f.Body, AnonymousFunctionExpressionSyntax f => f.Block, AccessorDeclarationSyntax a => a.Body, _ => null };
        // The program itself has no braces: there the first statement is where it begins.
        int beginning = body?.OpenBraceToken.Span.End ?? ((CompilationUnitSyntax)home).Members.OfType<GlobalStatementSyntax>().First().SpanStart;
        edits.Add(new Edit(beginning, 0, Begin(), new TextSpan(beginning, 0)));

        // The statement at the beginning of a function in which a text moves the stack pointer.
        string Begin()
        {
            _moved.Add(home);
            return Blocks.Steady(_moved.Count - 1);
        }

        // For a process that no text is made for: a program that goes on as if the work had been done is the one thing that must not happen.
        string Nowhere()
        {
            Site[] all = [.. work.Where(known.ContainsKey).SelectMany(b => known[b])];
            return all.Any(s => s.Text.Needed) ? $"global::AsmFoundation.Generated.AsmBlocks.Nowhere({Blocks.Any(all)}, {SymbolDisplay.FormatLiteral($"{Path.GetFileName(path)}, line {block.GetLocation().GetLineSpan().StartLinePosition.Line + 1}", true)}); " : "";
        }
    }

    /// <summary><c>asm.skipped</c>: true where none of the blocks right above it had machine code for this process.</summary>
    /// <param name="skipped">An expression that is spelled like the question.</param>
    /// <param name="model">Tells ours from somebody else's.</param>
    /// <param name="edits">Receives the answer, which the JIT takes for a constant.</param>
    /// <param name="known">The blocks' places.</param>
    private void Skipped(ExpressionSyntax skipped, SemanticModel model, List<Edit> edits, Dictionary<SyntaxNode, List<Site>> known)
    {
        if (!AsmSpelling.Ours(model.GetSymbolInfo(skipped).Symbol) || AsmGroup.Above(skipped) is not { } group) return;
        (string name, string member) = Blocks.Question(Members.Count, skipped.Span.Length, [.. group.Blocks.Where(known.ContainsKey).SelectMany(b => known[b])]);
        Members.Add(member);
        edits.Add(new Edit(skipped.SpanStart, skipped.Span.Length, _answers[skipped] = name));
    }

    /// <summary>The values: <c>asm["..."]</c> in the middle of an expression.</summary>
    /// <param name="root">A file.</param>
    /// <param name="model">Its meaning.</param>
    /// <param name="path">Its name.</param>
    /// <param name="edits">Receives the replacements, also for a value in a hole of another text, which is written with that one.</param>
    /// <exception cref="AsmException">There is no translation for a system.</exception>
    private void Values(SyntaxNode root, SemanticModel model, string path, List<Edit> edits)
    {
        var found = new List<(ExpressionSyntax Value, List<Site> Places)>();
        foreach (ElementAccessExpressionSyntax value in root.DescendantNodes().OfType<ElementAccessExpressionSyntax>().Where(e => e.ArgumentList.Arguments.Count == 1 && AsmSpelling.Target(e.Expression) is not null))
            if (AsmText.Read(value.ArgumentList.Arguments[0].Expression, model) is { } text && IsKnown(text)) found.Add((value, Places(text, path)));
        // From the last one to the first: a value in a hole comes behind the one around it, which needs its call.
        foreach ((ExpressionSyntax value, List<Site> places) in Enumerable.Reverse(found))
        {
            (string call, string members) = Blocks.Value(Members.Count, value.Span.Length, places, Spelled, hole => Harmless(model.GetOperation(hole)));
            Members.Add(members);
            edits.Add(new Edit(value.SpanStart, value.Span.Length, _answers[value] = call));
        }
    }

    /// <summary>Whether an expression has no effect and cannot fail, so that nobody notices when it is evaluated once more.</summary>
    /// <param name="part">The expression, or a part of it.</param>
    /// <returns>True for variables, numbers and fields that are there for sure, and for arithmetic with them that throws nothing.</returns>
    private static bool Harmless(IOperation? part) => part switch
    {
        ILocalReferenceOperation or IParameterReferenceOperation or IInstanceReferenceOperation => true,
        IFieldReferenceOperation { Field.IsStatic: false, Instance: { } home } => home is IInstanceReferenceOperation || (home.Type?.IsValueType == true && Harmless(home)),
        IConversionOperation { OperatorMethod: null, IsChecked: false, Operand: { Type.IsReferenceType: false } inner } => Harmless(inner),
        IUnaryOperation { OperatorMethod: null, IsChecked: false, Operand: { } inner } => Harmless(inner),
        IBinaryOperation { OperatorMethod: null, IsChecked: false, OperatorKind: not (BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder) } two => Harmless(two.LeftOperand) && Harmless(two.RightOperand),
        _ => part?.ConstantValue.HasValue == true,
    };

    /// <summary>A hole's expression with what stands in the copy for the values and the questions in it.</summary>
    /// <param name="hole">The expression.</param><returns>The one for the copy, without the blanks around it.</returns>
    private ExpressionSyntax Answered(ExpressionSyntax hole)
    {
        IEnumerable<ExpressionSyntax> inner = hole.DescendantNodesAndSelf(n => n is not ExpressionSyntax value || !_answers.ContainsKey(value)).OfType<ExpressionSyntax>().Where(_answers.ContainsKey);
        return hole.ReplaceNodes(inner, (old, _) => SyntaxFactory.IdentifierName(_answers[old]).WithTriviaFrom(old)).WithoutTrivia();
    }

    /// <summary>The same on one line.</summary>
    /// <param name="hole">The expression.</param><returns>Its text.</returns>
    private string Spelled(ExpressionSyntax hole)
    {
        ExpressionSyntax spelled = Answered(hole);
        string text = spelled.ToString();
        // As it was written, where that fits on a line. A remark would swallow what comes behind it.
        return text.Contains('\n') || text.Contains("//", StringComparison.Ordinal) ? spelled.NormalizeWhitespace("", " ").ToString() : text;
    }
}
