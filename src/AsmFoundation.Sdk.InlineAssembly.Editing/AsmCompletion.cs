using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Options;
using Microsoft.CodeAnalysis.Tags;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>The completion list inside a string of assembly: instructions first on a line, then the C# variables in reach, labels and registers.</summary>
/// <remarks>
/// Roslyn loads it from the package, so Visual Studio and VS Code show it without a plugin. Rider does not: it asks
/// packages for analyzers and fixes only. The list knows nothing about operand forms; the assembler does.
/// </remarks>
[ExportCompletionProvider(nameof(AsmCompletion), LanguageNames.CSharp)]
public sealed class AsmCompletion : CompletionProvider
{
    /// <summary>The key under which an item keeps its explanation.</summary>
    private const string Explanation = "explanation";

    /// <summary>Opens the list for a letter, for the dot of a local label and at the start of an address.</summary>
    /// <param name="text">The file.</param><param name="caretPosition">Where the caret is.</param><param name="trigger">What was typed.</param><param name="options">The editor's options; not needed.</param>
    /// <returns>True when a word may begin here. Outside of assembly the list then stays empty, which costs one look at the syntax.</returns>
    public override bool ShouldTriggerCompletion(SourceText text, int caretPosition, CompletionTrigger trigger, OptionSet options) =>
        trigger.Kind == CompletionTriggerKind.Insertion && (char.IsLetter(trigger.Character) || trigger.Character is '.' or '[');

    /// <summary>Fills the list.</summary>
    /// <param name="context">The place and the list.</param>
    /// <returns>Done when the items are in.</returns>
    /// <exception cref="OperationCanceledException">The caret has moved on.</exception>
    public override async Task ProvideCompletionsAsync(CompletionContext context)
    {
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        // One step back: with the caret at the end of a word the token at the caret can already be the next one.
        SyntaxNode? node = root?.FindToken(Math.Max(0, context.Position - 1)).Parent;
        ExpressionSyntax? value = node?.AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault(e => e is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } or InterpolatedStringExpressionSyntax);
        // Inside a hole C# has its own list.
        if (value is null || node!.AncestorsAndSelf().TakeWhile(n => n != value).OfType<InterpolationSyntax>().Any()) return;
        if (await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false) is not { } model) return;
        if (AsmText.Read(value, model, context.CancellationToken) is not { } text || text.IsInstruction(context.Position) is not { } instruction) return;

        // The list replaces the whole word: C#'s own idea of a word ends at the dot of ".next".
        SourceText source = await context.Document.GetTextAsync(context.CancellationToken).ConfigureAwait(false);
        int start = context.Position, end = context.Position;
        while (start > value.SpanStart && (char.IsLetterOrDigit(source[start - 1]) || source[start - 1] is '.' or '_' or '$')) start--;
        while (end < value.Span.End && (char.IsLetterOrDigit(source[end]) || source[end] is '.' or '_' or '$')) end++;
        context.CompletionListSpan = TextSpan.FromBounds(start, end);
        // Nobody else's words belong into assembly.
        context.IsExclusive = true;

        if (instruction)
        {
            foreach (string name in text.Defined) Add(name, "0", WellKnownTags.Constant, "defined in this text");
            foreach (string name in text.Instructions.Except(text.Defined)) Add(name, "1", WellKnownTags.Keyword, text.X64 ? "x64 instruction" : "ARM64 instruction");
            return;
        }
        // A hole is written as C#, with braces; offering its bare name would be wrong.
        if (text.Plain)
            foreach (AsmOperand variable in text.Reach())
            {
                string type = variable.Type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "?";
                // What no register can hold is listed, too, with the reason; its absence would look like a mistake.
                string note = variable.Size == 0 ? $"{type} {variable.Name}: no register holds this type" : $"{type} {variable.Name}: {(variable.Vector ? "a vector register" : $"{8 * variable.Size} bits")}{(variable.Fixed is { } why ? $"; {why}, so changes are lost" : "")}";
                Add(variable.Name, variable.Size == 0 ? "4" : "0", variable.Symbol is IParameterSymbol ? WellKnownTags.Parameter : WellKnownTags.Local, note);
            }
        foreach (string name in text.Defined) Add(name, "1", WellKnownTags.Constant, "defined in this text");
        foreach (string label in text.Labels) Add(label, "1", WellKnownTags.Label, "label of this text");
        foreach (string register in Registers(text))
            Add(register, "2", WellKnownTags.Structure, register is "rsp" or "sp" ? "the stack pointer: put it back before the text ends" : "free: C# has nothing in it, and its variables get other ones");

        void Add(string word, string order, string tag, string explanation) => context.AddItem(CompletionItem.Create(word, sortText: order + word, tags: ImmutableArray.Create(tag),
            properties: ImmutableDictionary<string, string>.Empty.Add(Explanation, explanation), rules: CompletionItemRules.Default));
    }

    /// <summary>The text beside the chosen item.</summary>
    /// <param name="document">The file.</param><param name="item">The item.</param><param name="cancellationToken">The editor's wish to stop.</param>
    /// <returns>What the item was given when it was made.</returns>
    public override Task<CompletionDescription?> GetDescriptionAsync(Document document, CompletionItem item, CancellationToken cancellationToken) =>
        Task.FromResult<CompletionDescription?>(CompletionDescription.FromText(item.Properties.TryGetValue(Explanation, out string? text) ? text : ""));

    /// <summary>The registers worth offering: those that a text may change on its system, and the stack pointer.</summary>
    /// <remarks>In all others C# may have a value of its own. A text that uses one does not build, so the list would only lead into a mistake.</remarks>
    /// <param name="text">The text, whose word decides the system.</param>
    /// <returns>Their 64-bit and vector names.</returns>
    private static IEnumerable<string> Registers(AsmText text) =>
        // x30 is free, too, but it is where a call leaves its way back, and nobody picks it for anything else.
        AsmPlan.Volatile(text.System).Where(r => r != "x30").Append(text.X64 ? "rsp" : "sp");
}
