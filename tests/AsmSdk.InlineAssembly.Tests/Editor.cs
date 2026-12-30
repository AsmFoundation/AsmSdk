using System.Collections.Immutable;
using System.Composition.Hosting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>An editor without a window: a file with the package's words beside it, a caret, the light bulb and the completion list.</summary>
/// <remarks>It loads the package's parts by their exports, as Visual Studio, VS Code and Rider do, so a part that an editor could not find is not found here either.</remarks>
internal static class Editor
{
    /// <summary>The place of the caret in a test's file.</summary>
    private const string Caret = "$$";

    /// <summary>Roslyn's own services and the package's parts for editors.</summary>
    private static readonly MefHostServices s_services = MefHostServices.Create(MefHostServices.DefaultAssemblies.Add(typeof(AsmCompletion).Assembly));

    /// <summary>Opens a file.</summary>
    /// <param name="source">The file, with <c>$$</c> at the caret.</param><param name="options">Its version of C#.</param>
    /// <returns>The document and the caret's place in it.</returns>
    private static (Document Document, int Position) Open(string source, CSharpParseOptions? options)
    {
        int position = source.IndexOf(Caret, StringComparison.Ordinal);
        Assert.True(position >= 0, "the case has no caret");
        // The same compilation as in all other tests, with the same words and references.
        CSharpCompilation compilation = Harness.Valid(source.Remove(position, Caret.Length), options);
        Project project = new AdhocWorkspace(s_services).AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "test", "test", LanguageNames.CSharp, compilationOptions: compilation.Options, parseOptions: options ?? Harness.Parsing, metadataReferences: compilation.References));
        Document[] documents = [.. compilation.SyntaxTrees.Select(tree => (project = project.AddDocument(Path.GetFileName(tree.FilePath), tree.GetText()).Project).Documents.Last())];
        return (project.GetDocument(documents[0].Id)!, position);
    }

    /// <summary>The light bulb at the caret, for a text without a mistake.</summary>
    /// <param name="source">The file, with <c>$$</c> at the caret.</param><param name="options">Its version of C#.</param>
    /// <returns>Each offer's title and what the file looks like after it.</returns>
    public static async Task<(string Title, string After)[]> Refactorings(string source, CSharpParseOptions? options = null)
    {
        (Document document, int position) = Open(source, options);
        var offers = new List<CodeAction>();
        CodeRefactoringProvider provider = Part<CodeRefactoringProvider>();
        await provider.ComputeRefactoringsAsync(new CodeRefactoringContext(document, new TextSpan(position, 0), offers.Add, TestContext.Current.CancellationToken));
        return await Results(document, offers);
    }

    /// <summary>The light bulb at every mark of the analyzer.</summary>
    /// <param name="source">The file, with <c>$$</c> anywhere.</param>
    /// <returns>Each offer's title and what the file looks like after it.</returns>
    public static async Task<(string Title, string After)[]> Fixes(string source)
    {
        (Document document, _) = Open(source, null);
        Compilation compilation = (await document.Project.GetCompilationAsync(TestContext.Current.CancellationToken))!;
        ImmutableArray<Diagnostic> marks = await compilation.WithAnalyzers([new AsmAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        var offers = new List<CodeAction>();
        CodeFixProvider provider = Part<CodeFixProvider>();
        foreach (Diagnostic mark in marks.Where(m => provider.FixableDiagnosticIds.Contains(m.Id)))
            await provider.RegisterCodeFixesAsync(new CodeFixContext(document, mark, (action, _) => offers.Add(action), TestContext.Current.CancellationToken));
        return await Results(document, offers);
    }

    /// <summary>The completion list at the caret.</summary>
    /// <param name="source">The file, with <c>$$</c> at the caret.</param><param name="typed">The character in front of the caret, when it was typed just now. Without one somebody has asked for the list.</param>
    /// <returns>The words, in the list's order.</returns>
    public static async Task<string[]> Completions(string source, char? typed = null) => [.. (await List(source, typed)).Select(i => i.DisplayText)];

    /// <summary>The same list with all that the editor knows about each word.</summary>
    /// <param name="source">The file, with <c>$$</c> at the caret.</param><param name="typed">The character in front of the caret, when it was typed just now.</param>
    /// <returns>The items, in the list's order.</returns>
    public static async Task<CompletionItem[]> List(string source, char? typed = null)
    {
        (Document document, int position) = Open(source, null);
        CompletionTrigger trigger = typed is { } character ? CompletionTrigger.CreateInsertionTrigger(character) : CompletionTrigger.Invoke;
        CompletionList list = await CompletionService.GetService(document)!.GetCompletionsAsync(document, position, trigger, cancellationToken: TestContext.Current.CancellationToken);
        return [.. list.ItemsList.OrderBy(i => i.SortText, StringComparer.Ordinal)];
    }

    /// <summary>The package's one part of a kind, found by its export.</summary>
    /// <typeparam name="T">The kind.</typeparam>
    /// <returns>The part.</returns>
    private static T Part<T>()
    {
        using CompositionHost host = new ContainerConfiguration().WithAssembly(typeof(AsmCompletion).Assembly).CreateContainer();
        return host.GetExport<T>();
    }

    /// <summary>Does what each offer promises, to the file as it was.</summary>
    /// <param name="document">The file.</param><param name="offers">The offers.</param>
    /// <returns>Titles and files.</returns>
    private static async Task<(string, string)[]> Results(Document document, List<CodeAction> offers)
    {
        var results = new List<(string, string)>();
        foreach (CodeAction offer in offers)
        {
            CodeActionOperation operation = Assert.Single(await offer.GetOperationsAsync(TestContext.Current.CancellationToken));
            Document changed = Assert.IsType<ApplyChangesOperation>(operation).ChangedSolution.GetDocument(document.Id)!;
            results.Add((offer.Title, (await changed.GetTextAsync(TestContext.Current.CancellationToken)).ToString()));
        }
        return [.. results];
    }
}
