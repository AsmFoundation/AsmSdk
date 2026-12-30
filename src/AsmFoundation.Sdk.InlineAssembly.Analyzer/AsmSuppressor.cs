using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Silences what others say about assembly without understanding it.</summary>
/// <remarks>
/// To C# a text is a string like any other. So the compiler and other analyzers call a variable unused when only a text uses it, tell people to make a variable
/// constant that a text changes, and give advice about the string itself, which would break it. ASP.NET Core's route checks even read it, because the colours come
/// through the string language "Route", the only one that Roslyn opens to packages. Only such cases are hidden: a variable that nobody uses keeps its warning.
/// <para>
/// It matters in editors. In a build the compiler gets copies in which C# itself reads and changes the variables.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsmSuppressor : DiagnosticSuppressor
{
    /// <summary>Rules about strings: a route that is none, a $ that seems to be missing, line ends in the middle, and a constant for what is written more than once.</summary>
    private static readonly string[] s_strings = ["ASP0017", "MA0136", "MA0165", "S1192"];
    /// <summary>Rules that say "nobody uses this variable" or "nobody needs this value": the compiler's two, the editor's, and those of the best-known packages.</summary>
    private static readonly string[] s_unused = ["CS0168", "CS0219", "IDE0059", "IDE0060", "CA1801", "RCS1163", "S1172", "S1481", "S1854"];
    /// <summary>Rules that say "this never changes": a variable that could be constant, a condition that is always true, and fields that nobody assigns.</summary>
    private static readonly string[] s_constant = ["CA1508", "RCS1118", "CS0649", "IDE0044", "RCS1169", "S2933"];

    /// <inheritdoc/>
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } = ImmutableArray.CreateRange(s_strings.Select(id => (Id: id, Why: "The string is assembly"))
        .Concat(s_unused.Select(id => (Id: id, Why: "Assembly uses the variable by its name"))).Concat(s_constant.Select(id => (Id: id, Why: "Assembly changes the variable")))
        .Select((rule, i) => new SuppressionDescriptor($"ASMS{i + 1:000}", rule.Id, rule.Why)));

    /// <summary>Looks at each warning and hides the ones that are about assembly.</summary>
    /// <param name="context">The warnings, and where the decisions go.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
        {
            if (diagnostic.Location.SourceTree is not { } tree || tree.GetRoot(context.CancellationToken).FindToken(diagnostic.Location.SourceSpan.Start).Parent is not { } place) continue;
            bool wrong = !s_strings.Contains(diagnostic.Id) ? Named(place, s_constant.Contains(diagnostic.Id), context.GetSemanticModel, context.CancellationToken)
                : place.AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault() is { } text && AsmText.Read(text, context.GetSemanticModel(tree), context.CancellationToken) is not null;
            if (wrong) context.ReportSuppression(Suppression.Create(SupportedSuppressions.First(s => s.SuppressedDiagnosticId == diagnostic.Id), diagnostic));
        }
    }

    /// <summary>Whether a text names a variable, so that a warning about it goes by half of the truth.</summary>
    /// <param name="place">The marked word: a variable's declaration, an assignment, or a condition.</param>
    /// <param name="changes">True when only a text counts that changes the variable, false when any use of it does.</param>
    /// <param name="meaning">Gives a file's meaning.</param>
    /// <param name="cancellation">Roslyn's wish to stop.</param>
    /// <returns>True when there is such a text where the variable is known.</returns>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static bool Named(SyntaxNode place, bool changes, Func<SyntaxTree, SemanticModel> meaning, CancellationToken cancellation)
    {
        SemanticModel model = meaning(place.SyntaxTree);
        // Up to the statement: the variable's own name, or a name in a condition. Some rules mark a declaration as a whole, from its first word on.
        List<ISymbol> variables = [.. place.AncestorsAndSelf().TakeWhile(n => n is not (StatementSyntax or MemberDeclarationSyntax)).Select(Symbol).OfType<ISymbol>().Where(Variable).Take(1)];
        if (variables.Count == 0)
            variables = [.. place.AncestorsAndSelf().TakeWhile(n => n.SpanStart == place.SpanStart).Select(n => n switch { LocalDeclarationStatementSyntax local => local.Declaration, FieldDeclarationSyntax field => field.Declaration, _ => n as VariableDeclarationSyntax })
                .FirstOrDefault(d => d is not null)?.Variables.Select(Symbol).OfType<ISymbol>() ?? []];
        return variables.Any(variable => Homes(variable).SelectMany(home => Strings(home, variable)).Any(text => AsmText.Read(text, meaning(text.SyntaxTree), cancellation) is { } assembly
            && assembly.Operands.Any(o => SymbolEqualityComparer.Default.Equals(o.Symbol, variable) && (!changes || assembly.Changes(o)))));

        ISymbol? Symbol(SyntaxNode node) => node is VariableDeclaratorSyntax or ParameterSyntax or SingleVariableDesignationSyntax ? model.GetDeclaredSymbol(node, cancellation)
            : node is IdentifierNameSyntax ? model.GetSymbolInfo(node, cancellation).Symbol : null;

        static bool Variable(ISymbol symbol) => symbol is ILocalSymbol or IParameterSymbol or IFieldSymbol;

        // Where a text can name it. For a field that is all of its type; otherwise the outermost function, because a local one may use the variables around it.
        IEnumerable<SyntaxNode> Homes(ISymbol variable) => variable is IFieldSymbol ? variable.ContainingType.DeclaringSyntaxReferences.Select(r => r.GetSyntax(cancellation))
            : [place.Ancestors().LastOrDefault(n => n is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or BasePropertyDeclarationSyntax) ?? place.SyntaxTree.GetRoot(cancellation)];

        // The spelling is asked before the meaning, because that costs nothing.
        static IEnumerable<ExpressionSyntax> Strings(SyntaxNode home, ISymbol variable) => home.DescendantNodes().OfType<ExpressionSyntax>().Where(s => s is LiteralExpressionSyntax or InterpolatedStringExpressionSyntax
            && s.Parent is ArgumentSyntax or AssignmentExpressionSyntax && s.ToString().Contains(variable.Name));
    }
}
