using System;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>The light bulb: puts the word there that was meant, or says what other CPUs do at a block.</summary>
/// <remarks>The analyzer has already looked for the near words and sends them along; this only offers them.</remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AsmCodeFix)), Shared]
public sealed class AsmCodeFix : CodeFixProvider
{
    /// <inheritdoc/>
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create("ASM0201", "ASM0202", "ASM0206");

    /// <summary>Repairs one kind of mistake everywhere at once, which is what a renamed variable needs: C#'s rename stops at the quotes.</summary>
    /// <returns>Roslyn's own provider; it repeats the changes that have the same key.</returns>
    public override FixAllProvider? GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <summary>Offers one change for every near word, and two for a text that goes on without a thought of the other CPUs.</summary>
    /// <param name="context">The marked words.</param>
    /// <returns>Done when all are offered.</returns>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            foreach (string word in (diagnostic.Properties.TryGetValue(AsmAnalyzer.Near, out string? near) ? near ?? "" : "").Split([' '], StringSplitOptions.RemoveEmptyEntries))
                Offer($"Change to '{word}'", $"{diagnostic.GetMessage()} {word}", _ => new TextChange(diagnostic.Location.SourceSpan, word), diagnostic);
            if (diagnostic.Id != "ASM0206") continue;

            SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
            if (root?.FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<AssignmentExpressionSyntax>() is not { } block) continue;
            if (diagnostic.Properties.ContainsKey(AsmAnalyzer.CanReturn)) Offer("End the text with ret: the C# below is for the other CPUs", "ret", source => Return(source, block.Right), diagnostic);
            // Behind an if without braces there is no place for a second statement, nor behind an arrow.
            if (block.Parent is ExpressionStatementSyntax { Parent: BlockSyntax or SwitchSectionSyntax or GlobalStatementSyntax })
                Offer("Add if (asm.skipped) for the other CPUs", "skipped", source => Ask(source, AsmGroup.Of(block).Blocks.Last().Parent!), diagnostic);
        }

        void Offer(string title, string key, Func<SourceText, TextChange> change, Diagnostic diagnostic) => context.RegisterCodeFix(CodeAction.Create(title, async cancellation =>
        {
            SourceText source = await context.Document.GetTextAsync(cancellation).ConfigureAwait(false);
            return context.Document.WithText(source.WithChanges(change(source)));
        }, equivalenceKey: key), diagnostic);
    }

    /// <summary>Adds a ret at the end of a text.</summary>
    /// <param name="source">The file.</param>
    /// <param name="text">The string.</param>
    /// <returns>A line of its own, as deep as the line above it, or a piece behind the last semicolon.</returns>
    private static TextChange Return(SourceText source, ExpressionSyntax text)
    {
        string whole = text.ToString();
        int end = text.Span.End - whole.Reverse().TakeWhile(c => c == '"').Count();
        if (whole.IndexOf('\n') < 0) return new TextChange(new TextSpan(end, 0), whole.TrimEnd('"').TrimEnd().EndsWith(";", StringComparison.Ordinal) ? " ret" : "; ret");
        TextLine line = source.Lines.GetLineFromPosition(end);
        // The line with the closing quotes holds no assembly, and empty lines above it are no place either.
        do line = source.Lines[line.LineNumber - 1]; while (line.LineNumber > 0 && source.ToString(line.Span).Trim().Length == 0);
        return new TextChange(new TextSpan(line.End, 0), Break(source, line) + Indent(source, line) + "ret");
    }

    /// <summary>Adds the question whether the texts were skipped, with an answer that nobody can overlook.</summary>
    /// <param name="source">The file.</param>
    /// <param name="last">The statement of the group's last block.</param>
    /// <returns>A statement behind it. It throws, because doing nothing would be the mistake that the warning is about.</returns>
    private static TextChange Ask(SourceText source, SyntaxNode last)
    {
        TextLine line = source.Lines.GetLineFromPosition(last.SpanStart);
        return new TextChange(new TextSpan(last.Span.End, 0), Break(source, line) + Indent(source, line) + "if (asm.skipped) throw new System.PlatformNotSupportedException();");
    }

    /// <summary>The file's own kind of line break.</summary><param name="source">The file.</param><param name="line">Any line but the last.</param><returns>Its characters.</returns>
    private static string Break(SourceText source, TextLine line) => source.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak)) is { Length: > 0 } found ? found : "\n";

    /// <summary>The spaces in front of a line.</summary><param name="source">The file.</param><param name="line">The line.</param><returns>Its spaces and tabs.</returns>
    private static string Indent(SourceText source, TextLine line) => string.Concat(source.ToString(line.Span).TakeWhile(char.IsWhiteSpace));
}
