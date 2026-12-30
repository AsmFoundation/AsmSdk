using System;
using System.Collections.Generic;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>The light bulb at a text that has no mistake: writes down what the build makes of it for another system, so that it can be read, and changed.</summary>
/// <remarks>
/// The new text stands beside the old one, under the word for that system alone. It wins there, and all other systems keep the old one. Nothing else in the file
/// changes but for a pair of braces, where only one statement had a place.
/// </remarks>
[ExportCodeRefactoringProvider(LanguageNames.CSharp, Name = nameof(AsmRefactoring)), Shared]
public sealed class AsmRefactoring : CodeRefactoringProvider
{
    /// <summary>Offers one change for each system that gets a translation of the text at the caret.</summary>
    /// <param name="context">The place in the file.</param>
    /// <returns>Done when all are offered. None where there is no assembly, where the system has a text of its own already, and where the text cannot be translated.</returns>
    /// <exception cref="OperationCanceledException">The caret has moved on.</exception>
    public override async Task ComputeRefactoringsAsync(CodeRefactoringContext context)
    {
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || Find(root.FindNode(context.Span, getInnermostNodeForTie: true)) is not { } value) return;
        SemanticModel? model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (model is null || AsmText.Read(value, model, context.CancellationToken) is not { } text || (text.Block && text.Assignment is null)) return;
        // Something that is still being typed has no translation that anybody would want.
        if (text.Words.Any(w => w.Kind is AsmKind.UnknownInstruction or AsmKind.UnknownName)) return;
        foreach (AsmVersion version in AsmVersion.Of(text))
        {
            if (AsmSource.Write(version, "", "\n") is null) continue;
            string word = AsmSpelling.Name(AsmSpelling.Closest(version.System));
            context.RegisterRefactoring(CodeAction.Create($"Write the {AsmSpelling.Place(version.System)} translation down as {word}", async cancellation =>
            {
                SourceText source = await context.Document.GetTextAsync(cancellation).ConfigureAwait(false);
                return context.Document.WithText(source.WithChanges(text.Block ? Beside(source, version, text.Assignment!) : InFront(source, version, value)));
            }, equivalenceKey: word));
        }
    }

    /// <summary>The string of the text that a place in the file belongs to.</summary>
    /// <param name="node">The node at the place: in the string, or in the word in front of it.</param>
    /// <returns>The string, or null when there is no text.</returns>
    private static ExpressionSyntax? Find(SyntaxNode node)
    {
        foreach (SyntaxNode one in node.AncestorsAndSelf())
        {
            if (one is AssignmentExpressionSyntax set && AsmSpelling.IsBlock(set)) return set.Right;
            if (one is ElementAccessExpressionSyntax { ArgumentList.Arguments: { Count: 1 } arguments } access && AsmSpelling.Target(access.Expression) is not null) return arguments[0].Expression;
            // The caret is somewhere else in a statement that has a text in it.
            if (one is StatementSyntax or MemberDeclarationSyntax) return null;
        }
        return null;
    }

    /// <summary>Puts the new block behind the old one.</summary>
    /// <param name="source">The file.</param><param name="version">What to write.</param><param name="block">The old block.</param>
    /// <returns>The changes, from top to bottom.</returns>
    private static IEnumerable<TextChange> Beside(SourceText source, AsmVersion version, AssignmentExpressionSyntax block)
    {
        TextLine line = source.Lines.GetLineFromPosition(block.SpanStart);
        string lineBreak = Break(source), indent = Indent(source, line), step = indent.IndexOf('\t') >= 0 ? "\t" : "    ";
        if (block.Parent is ExpressionStatementSyntax { Parent: BlockSyntax or SwitchSectionSyntax or GlobalStatementSyntax } statement)
        {
            yield return Behind(source, statement.Span.End, $"{lineBreak}{indent}{AsmSource.Write(version, indent + step, lineBreak)};", lineBreak + indent);
            yield break;
        }

        // Here only one statement has a place, or none at all: behind an if or a fixed without braces, and behind an arrow. So there are braces to write, too.
        bool arrow = block.Parent is ArrowExpressionClauseSyntax, lambda = block.Parent is LambdaExpressionSyntax;
        SyntaxNode outer = block.Parent is ArrowExpressionClauseSyntax { Parent: { } member } ? member : lambda ? block.Parent! : block.Parent!.Parent!;
        // An else belongs to the line of its if, a finally to that of its try: the braces go below the word in front of them.
        SyntaxToken before = (arrow ? ((ArrowExpressionClauseSyntax)block.Parent!).ArrowToken : block.GetFirstToken()).GetPreviousToken();
        string around = Indent(source, source.Lines.GetLineFromPosition(arrow || lambda ? outer.SpanStart : Header(outer, before))), inner = around + step;
        string written = AsmSource.Write(version, inner + step, lineBreak)!;
        int end = lambda ? block.Span.End : arrow ? outer.Span.End : block.Parent!.Span.End;
        // What stands on one line with other code stays there: a lambda, and a setter behind its getter.
        bool shares = lambda || (arrow && (source.ToString(TextSpan.FromBounds(line.Start, outer.SpanStart)).Trim().Length > 0 || source.ToString(TextSpan.FromBounds(end, line.End)).Trim().Length > 0));
        if (shares && written.IndexOf('\n') < 0 && block.ToString().IndexOf('\n') < 0)
        {
            yield return new TextChange(lambda ? new TextSpan(block.SpanStart, 0) : TextSpan.FromBounds(before.Span.End, block.SpanStart), lambda ? "{ " : " { ");
            yield return new TextChange(new TextSpan(end, 0), $"{(lambda ? ";" : "")} {written}; }}");
            yield break;
        }
        yield return new TextChange(TextSpan.FromBounds(before.Span.End, block.SpanStart), $"{lineBreak}{around}{{{lineBreak}{inner}");
        string rest = $"{lineBreak}{inner}{written};{lineBreak}{around}}}";
        yield return lambda ? new TextChange(new TextSpan(end, 0), ";" + rest) : Behind(source, end, rest, lineBreak + around);
    }

    /// <summary>Where the line begins that braces have to stand under: that of the if, the for or the fixed around a statement.</summary>
    /// <param name="outer">The statement or the clause that has the block in it.</param><param name="before">The word in front of the block.</param>
    /// <returns>A place in that line. An else stands on a line of its own most of the time, and is a clause of an if further up.</returns>
    private static int Header(SyntaxNode outer, SyntaxToken before) => before.IsKind(SyntaxKind.ElseKeyword) ? before.SpanStart : outer.SpanStart;

    /// <summary>Puts something behind a statement, and behind a remark that stands beside it.</summary>
    /// <param name="source">The file.</param><param name="end">The statement's end.</param><param name="text">What to write; it begins with a line break.</param>
    /// <param name="next">What stands in front of code that follows on the same line, which needs a line of its own now.</param>
    /// <returns>The change.</returns>
    private static TextChange Behind(SourceText source, int end, string text, string next)
    {
        TextLine line = source.Lines.GetLineFromPosition(end);
        string rest = source.ToString(TextSpan.FromBounds(end, line.End));
        if (rest.Trim().Length == 0 || rest.TrimStart().StartsWith("//", StringComparison.Ordinal)) return new TextChange(new TextSpan(line.End, 0), text);
        return new TextChange(new TextSpan(end, rest.Length - rest.TrimStart().Length), text + next);
    }

    /// <summary>Puts the new value in front of the old one, with ?? between them.</summary>
    /// <param name="source">The file.</param><param name="version">What to write.</param><param name="value">The old text's string.</param>
    /// <returns>One change, or two with the parentheses that a cast or a calculation wants around it.</returns>
    private static IEnumerable<TextChange> InFront(SourceText source, AsmVersion version, ExpressionSyntax value)
    {
        var access = (ExpressionSyntax)value.Parent!.Parent!.Parent!;
        string indent = Indent(source, source.Lines.GetLineFromPosition(access.SpanStart)), step = indent.IndexOf('\t') >= 0 ? "\t" : "    ";
        // ?? binds less than nearly everything. Between commas, behind = and return, and beside another ?? it can stand as it is.
        bool free = access.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } or ParenthesizedExpressionSyntax or ArgumentSyntax or EqualsValueClauseSyntax or ReturnStatementSyntax or ArrowExpressionClauseSyntax
            or LambdaExpressionSyntax or InterpolationSyntax or YieldStatementSyntax or ExpressionElementSyntax or SelectClauseSyntax or AssignmentExpressionSyntax || (access.Parent is InitializerExpressionSyntax);
        yield return new TextChange(new TextSpan(access.SpanStart, 0), $"{(free ? "" : "(")}{AsmSource.Write(version, indent + step, Break(source))} ?? ");
        if (!free) yield return new TextChange(new TextSpan(access.Span.End, 0), ")");
    }

    /// <summary>The file's own kind of line break.</summary><param name="source">The file.</param><returns>That of its first line; \n for a file of one line.</returns>
    private static string Break(SourceText source) => source.ToString(TextSpan.FromBounds(source.Lines[0].End, source.Lines[0].EndIncludingLineBreak)) is { Length: > 0 } found ? found : "\n";

    /// <summary>The spaces in front of a line.</summary><param name="source">The file.</param><param name="line">The line.</param><returns>Its spaces and tabs.</returns>
    private static string Indent(SourceText source, TextLine line) => string.Concat(source.ToString(line.Span).TakeWhile(char.IsWhiteSpace));
}
