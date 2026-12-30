using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmSdk.InlineAssembly.Tests;

// No compiler ever loads it, so the rules for analyzers in packages have nothing to say here.
#pragma warning disable RS1036, RS1038, RS1041, RS2008

/// <summary>Somebody else's analyzer: it marks whatever a test tells it to, under any name, so that the tests need no package of rules.</summary>
/// <param name="id">The name of its only rule.</param>
/// <param name="marks">The places that it marks in a file.</param>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class Complainer(string id, Func<SyntaxNode, IEnumerable<Location>> marks) : DiagnosticAnalyzer
{
    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [new DiagnosticDescriptor(id, "A rule", "Something is wrong here", "Test", DiagnosticSeverity.Warning, true)];

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(c =>
        {
            foreach (Location place in marks(c.Tree.GetRoot(c.CancellationToken))) c.ReportDiagnostic(Diagnostic.Create(SupportedDiagnostics[0], place));
        });
    }
}
