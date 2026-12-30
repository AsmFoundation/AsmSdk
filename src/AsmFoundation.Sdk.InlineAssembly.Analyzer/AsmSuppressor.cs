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
/// Two kinds. ASP.NET Core's route checks read the texts, because the colours come through the string language
/// "Route", the only one that Roslyn opens to packages; a comment or a register list is no valid route. And C# calls a
/// variable unused when only a text uses it, for to C# a text is a string. Only such cases are hidden: real routes and
/// variables that nobody uses keep their warnings.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsmSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor s_route = new("ASMS001", "ASP0017", "The string is assembly, not a route");
    /// <summary>The ways to say "nobody uses this": the compiler's two, and the editor's for values and for parameters.</summary>
    private static readonly SuppressionDescriptor[] s_unused = [.. new[] { "CS0168", "CS0219", "IDE0059", "IDE0060" }.Select((id, i) => new SuppressionDescriptor($"ASMS00{i + 2}", id, "Assembly uses the variable by its name"))];

    /// <inheritdoc/>
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } = ImmutableArray.CreateRange(s_unused.Append(s_route));

    /// <summary>Looks at each warning and hides the ones that are about assembly.</summary>
    /// <param name="context">The warnings, and where the decisions go.</param>
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (Diagnostic diagnostic in context.ReportedDiagnostics)
        {
            if (diagnostic.Location.SourceTree is not { } tree) continue;
            SyntaxNode? place = tree.GetRoot(context.CancellationToken).FindToken(diagnostic.Location.SourceSpan.Start).Parent;
            if (diagnostic.Id == s_route.SuppressedDiagnosticId)
            {
                ExpressionSyntax? text = place?.AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault();
                if (text is not null && AsmText.Read(text, context.GetSemanticModel(tree), context.CancellationToken) is not null) context.ReportSuppression(Suppression.Create(s_route, diagnostic));
            }
            else if (place is not null && Used(place, context.GetSemanticModel(tree), context.CancellationToken))
                context.ReportSuppression(Suppression.Create(s_unused.First(s => s.SuppressedDiagnosticId == diagnostic.Id), diagnostic));
        }
    }

    /// <summary>Whether a text around a variable's declaration or assignment names the variable.</summary>
    /// <param name="place">The marked name.</param>
    /// <param name="model">The file's meaning.</param>
    /// <param name="cancellation">Roslyn's wish to stop.</param>
    /// <returns>True when a text reads it or changes it.</returns>
    private static bool Used(SyntaxNode place, SemanticModel model, CancellationToken cancellation)
    {
        ISymbol? variable = place.AncestorsAndSelf().TakeWhile(n => n is not StatementSyntax).Select(n => n is VariableDeclaratorSyntax or ParameterSyntax or SingleVariableDesignationSyntax ? model.GetDeclaredSymbol(n, cancellation) : n is IdentifierNameSyntax ? model.GetSymbolInfo(n, cancellation).Symbol : null).FirstOrDefault(s => s is ILocalSymbol or IParameterSymbol);
        if (variable is null) return false;
        // The outermost function counts: a local function may use the variables around it. The spelling is asked before the meaning.
        SyntaxNode home = place.Ancestors().LastOrDefault(n => n is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or BasePropertyDeclarationSyntax) ?? place.SyntaxTree.GetRoot(cancellation);
        IEnumerable<ExpressionSyntax> texts = home.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(t => t.Parent is ArgumentSyntax or AssignmentExpressionSyntax && t.Token.Text.Contains(variable.Name));
        return texts.Any(t => AsmText.Read(t, model, cancellation)?.Operands.Any(o => SymbolEqualityComparer.Default.Equals(o.Symbol, variable)) == true);
    }
}
