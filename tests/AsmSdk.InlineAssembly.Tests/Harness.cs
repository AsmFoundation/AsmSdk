using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>Compiles small pieces of C# with the package's words in them, and asks the package's own parts about them.</summary>
internal static class Harness
{
    /// <summary>How the tests' C# is read unless they say something else.</summary>
    public static readonly CSharpParseOptions Parsing = new(LanguageVersion.CSharp14);

    /// <summary>.NET's own assemblies, as this process has them.</summary>
    private static readonly MetadataReference[] s_references =
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal)).Select(p => MetadataReference.CreateFromFile(p))];

    /// <summary>The words, as a project gets them, with the usings that the package's targets add.</summary>
    /// <returns>Files to compile beside the test's own.</returns>
    /// <param name="options">The version of C# that the whole compilation has.</param>
    private static SyntaxTree[] Words(CSharpParseOptions options)
    {
        using var reader = new StreamReader(typeof(Harness).Assembly.GetManifestResourceStream("InlineAssembly.cs")!);
        return
        [
            CSharpSyntaxTree.ParseText(reader.ReadToEnd(), options, "InlineAssembly.cs"),
            CSharpSyntaxTree.ParseText("global using static AsmFoundation.InlineAssembly; global using System; global using System.Threading; global using System.Collections.Generic; global using System.Threading.Tasks;", options, "Usings.cs"),
        ];
    }

    /// <summary>Compiles one file with the words beside it.</summary>
    /// <param name="source">The file.</param><param name="options">Its version of C#; C# 14 when nobody says anything.</param>
    /// <returns>The compilation. Its first tree is the file.</returns>
    public static CSharpCompilation Compile(string source, CSharpParseOptions? options = null) =>
        CSharpCompilation.Create("test", [CSharpSyntaxTree.ParseText(source, options ?? Parsing, "Test.cs"), .. Words(options ?? Parsing)], s_references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

    /// <summary>Compiles a file and stops the test when it is no valid C#: such a case would prove nothing.</summary>
    /// <param name="source">The file.</param><param name="options">Its version of C#.</param>
    /// <returns>The compilation.</returns>
    public static CSharpCompilation Valid(string source, CSharpParseOptions? options = null)
    {
        CSharpCompilation compilation = Compile(source, options);
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()));
        return compilation;
    }

    /// <summary>Everything that the package says about a file while it is edited.</summary>
    /// <param name="compilation">The file with the words beside it.</param>
    /// <returns>The marks, from top to bottom.</returns>
    public static async Task<Diagnostic[]> Marks(CSharpCompilation compilation) =>
        [.. (await compilation.WithAnalyzers([new AsmAnalyzer(), new AsmSuppressor()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken)).OrderBy(d => d.Location.SourceSpan.Start).ThenBy(d => d.Id, StringComparer.Ordinal)];

    /// <summary>Compares the package's marks with those that are written into a case.</summary>
    /// <param name="marked">C# with marks in it: <c>[|word|]{ASM0201}</c>.</param>
    /// <param name="options">Its version of C#.</param>
    /// <returns>A task that fails when a mark is missing, stands elsewhere, or is there without being wanted.</returns>
    public static async Task Check(string marked, CSharpParseOptions? options = null)
    {
        var expected = new List<string>();
        string source = marked;
        for (Match mark; (mark = Regex.Match(source, @"\[\|(.+?)\|\]\{(\w+)\}", RegexOptions.Singleline)).Success;)
        {
            expected.Add($"{mark.Groups[2].Value} at {mark.Index} [{mark.Groups[1].Value}]");
            source = source[..mark.Index] + mark.Groups[1].Value + source[(mark.Index + mark.Length)..];
        }
        // Whether a text fits on each system is a question of its own, and many cases about something else use registers that C# keeps. Those that are about it name it.
        Diagnostic[] found = [.. (await Marks(Valid(source, options))).Where(d => d.Id is not ("ASM0219" or "ASM0221" or "ASM0222" or "ASM0291") || marked.Contains(d.Id, StringComparison.Ordinal))];
        string[] actual = [.. found.Select(d => $"{d.Id} at {d.Location.SourceSpan.Start} [{source.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)}]")];
        Assert.True(expected.SequenceEqual(actual), $"expected {string.Join(", ", expected)}\nfound    {string.Join("\n         ", found.Select((d, i) => $"{actual[i]}: {d.GetMessage()}"))}");
    }

    /// <summary>The first text of a file.</summary>
    /// <param name="compilation">The file with the words beside it.</param>
    /// <returns>The text as the package reads it.</returns>
    public static AsmText Text(CSharpCompilation compilation) => Texts(compilation).First();

    /// <summary>All texts of a file.</summary>
    /// <param name="compilation">The file with the words beside it.</param>
    /// <returns>The texts as the package reads them, from top to bottom.</returns>
    public static IEnumerable<AsmText> Texts(CSharpCompilation compilation)
    {
        SyntaxTree tree = compilation.SyntaxTrees[0];
        SemanticModel model = compilation.GetSemanticModel(tree);
        return tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<ExpressionSyntax>().Select(e => AsmText.Read(e, model, TestContext.Current.CancellationToken)).OfType<AsmText>();
    }

    /// <summary>A text's lines with the C# in their holes.</summary>
    /// <param name="text">A translation, or a text from a file.</param>
    /// <returns>What somebody would write to get the same.</returns>
    public static IEnumerable<string> Lines(AsmText text)
    {
        for (int i = 0; i < text.Lines; i++)
        {
            AsmLine line = text.Raw(i);
            string shown = line.Text;
            // From the end, so that the places in front stay right.
            foreach ((int at, string name) in line.Holes.OrderByDescending(h => h.Key)) shown = shown[..at] + name + shown[at..].TrimStart(AsmLine.Hole);
            // Without holes C#'s names stand there already.
            yield return shown;
        }
    }

    /// <summary>What two texts have in common that differ in their comments and blanks only, or in whether a label has a line of its own.</summary>
    /// <param name="lines">The lines of a text.</param>
    /// <returns>One line for each label and each instruction.</returns>
    public static string Normal(IEnumerable<string> lines) =>
        string.Join('\n', lines.Select(l => Regex.Replace(l, "(;|//).*$", "")).SelectMany(l => Regex.Split(l, @"(?<=^\s*[\w.$]+:)")).Select(l => Regex.Replace(l.Trim(), @"\s+", " ")).Where(l => l.Length > 0));
}
