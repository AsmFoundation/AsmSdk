using System.Collections.Immutable;
using AsmFoundation.Sdk.Bindings;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AsmSdk.Bindings.Tests;

/// <summary>One API file handed to the generator, as the SDK's consumer targets hand it: an AdditionalFile with AsmApiFile="true".</summary>
/// <param name="Path">The file's path (only its name matters to the generator's messages).</param>
/// <param name="Text">The file's JSON.</param>
/// <param name="Metadata">More item metadata, such as AsmBindingsVisibility, without the build_metadata prefix.</param>
internal sealed record ApiInput(string Path, string Text, IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>What one run of the generator produced.</summary>
/// <param name="Diagnostics">The diagnostics the generator reported (not the compiler's).</param>
/// <param name="Sources">The generated sources by hint name, with LF line ends.</param>
/// <param name="CompilerErrors">The errors of the compilation with the generated sources added, except the [LibraryImport] stubs only the interop generator completes (CS8795).</param>
internal sealed record GeneratorResult(ImmutableArray<Diagnostic> Diagnostics, IReadOnlyDictionary<string, string> Sources, IReadOnlyList<Diagnostic> CompilerErrors);

/// <summary>
/// Runs the bindings generator in Roslyn's CSharpGeneratorDriver on a compilation of the test's
/// own: the app's source, the API files, the project's AsmBindings* properties, the C#
/// version.
/// </summary>
/// <remarks>
/// The compilation references the test process's own runtime assemblies (the trusted platform
/// assemblies of .NET 10), which is what a net10.0 app compiles against: no reference-assembly
/// package is needed.
/// </remarks>
internal static class GeneratorHarness
{
    /// <summary>The runtime assemblies every test compilation references, read once.</summary>
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();

    /// <summary>Runs the generator once.</summary>
    /// <param name="appSource">The app's C# source (attributes, partial classes), or "" for none.</param>
    /// <param name="apiFiles">The API files.</param>
    /// <param name="languageVersion">The project's C# version (C# 12, .NET 8's, by default).</param>
    /// <param name="properties">The project's AsmBindings* properties, without the build_property prefix, or null.</param>
    /// <returns>The generator's diagnostics, its sources, and the compiler's errors on the result.</returns>
    public static GeneratorResult Run(string appSource, IEnumerable<ApiInput> apiFiles,
        LanguageVersion languageVersion = LanguageVersion.CSharp12, IReadOnlyDictionary<string, string>? properties = null)
    {
        var parseOptions = new CSharpParseOptions(languageVersion);
        CSharpCompilation compilation = Compile(appSource, parseOptions);
        (List<AdditionalText> texts, OptionsProvider options) = Inputs(apiFiles, properties);

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new BindingsGenerator().AsSourceGenerator()], texts, parseOptions, options);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
        GeneratorRunResult run = driver.GetRunResult().Results.Single();

        // CS8795 (a partial method without an implementation): [LibraryImport] declarations are
        // completed by .NET's interop generator, which a test compilation does not run.
        Diagnostic[] errors = output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8795").ToArray();
        return new GeneratorResult(
            run.Diagnostics,
            run.GeneratedSources.ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal), StringComparer.Ordinal),
            errors);
    }

    /// <summary>
    /// Runs UnavailableBindingsAnalyzer once on the app's source, with the API files and properties
    /// handed over as the SDK's targets hand them (AdditionalFiles with their metadata, the project's
    /// properties): what csc reports beside its own errors in a project below .NET 7.
    /// </summary>
    /// <param name="appSource">The app's C# source.</param>
    /// <param name="apiFiles">The API files (mark them with AsmBindingsUnavailable for the analyzer to act).</param>
    /// <param name="cancellation">Cancels the analysis (the test's token).</param>
    /// <param name="properties">The project's AsmBindings* properties, without the build_property prefix, or null.</param>
    /// <returns>The analyzer's diagnostics, and the compiler's own errors on the same source.</returns>
    /// <remarks>
    /// C# 7.3, a netstandard2.0 project's default: the names must be found where such a project
    /// writes them. The compilation itself references .NET 10's assemblies (see the class), which
    /// changes nothing about which names bind.
    /// </remarks>
    public static async Task<(ImmutableArray<Diagnostic> Analyzer, IReadOnlyList<Diagnostic> CompilerErrors)> Analyze(string appSource, IEnumerable<ApiInput> apiFiles,
        CancellationToken cancellation, IReadOnlyDictionary<string, string>? properties = null)
    {
        // Nullable off, as in a netstandard2.0 project by default: C# 7.3 refuses the option (CS8630).
        CSharpCompilation compilation = Compile(appSource, new CSharpParseOptions(LanguageVersion.CSharp7_3), NullableContextOptions.Disable);
        (List<AdditionalText> texts, OptionsProvider options) = Inputs(apiFiles, properties);
        CompilationWithAnalyzers analyzed = compilation.WithAnalyzers(
            [new UnavailableBindingsAnalyzer()], new AnalyzerOptions([.. texts], options));
        ImmutableArray<Diagnostic> diagnostics = await analyzed.GetAnalyzerDiagnosticsAsync(cancellation);
        return (diagnostics, compilation.GetDiagnostics(cancellation).Where(d => d.Severity == DiagnosticSeverity.Error).ToArray());
    }

    /// <summary>The test's compilation of the app's source: a library, unsafe code allowed.</summary>
    /// <param name="appSource">The app's C# source, or "" for none.</param>
    /// <param name="parseOptions">The language version to parse it with.</param>
    /// <param name="nullable">The nullable context: on for the generator's runs (a .NET app's default), off below C# 8, which refuses it.</param>
    /// <returns>The compilation.</returns>
    private static CSharpCompilation Compile(string appSource, CSharpParseOptions parseOptions, NullableContextOptions nullable = NullableContextOptions.Enable) =>
        CSharpCompilation.Create("App",
            appSource.Length == 0 ? [] : [CSharpSyntaxTree.ParseText(appSource, parseOptions)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: nullable));

    /// <summary>
    /// The API files as AdditionalFiles, each with AsmApiFile="true" and its own metadata under
    /// build_metadata.AdditionalFiles.*, and the project's properties under build_property.*: what
    /// the compiler's editorconfig carries from the SDK's CompilerVisibleItemMetadata and
    /// CompilerVisibleProperty items.
    /// </summary>
    /// <param name="apiFiles">The API files.</param>
    /// <param name="properties">The project's properties, or null.</param>
    /// <returns>The files and the options provider.</returns>
    private static (List<AdditionalText> Texts, OptionsProvider Options) Inputs(IEnumerable<ApiInput> apiFiles, IReadOnlyDictionary<string, string>? properties)
    {
        var texts = new List<AdditionalText>();
        var perFile = new Dictionary<AdditionalText, AnalyzerConfigOptions>();
        foreach (ApiInput api in apiFiles)
        {
            var text = new InMemoryText(api.Path, api.Text);
            texts.Add(text);
            var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["build_metadata.AdditionalFiles.AsmApiFile"] = "true" };
            foreach ((string name, string value) in api.Metadata ?? new Dictionary<string, string>())
            {
                metadata["build_metadata.AdditionalFiles." + name] = value;
            }

            perFile[text] = new DictionaryOptions(metadata);
        }

        var global = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string value) in properties ?? new Dictionary<string, string>())
        {
            global["build_property." + name] = value;
        }

        return (texts, new OptionsProvider(new DictionaryOptions(global), perFile));
    }

    /// <summary>An AdditionalFile held in memory.</summary>
    /// <param name="path">Its path.</param>
    /// <param name="text">Its text.</param>
    private sealed class InMemoryText(string path, string text) : AdditionalText
    {
        /// <inheritdoc />
        public override string Path { get; } = path;

        /// <inheritdoc />
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    /// <summary>Analyzer options from a dictionary: build_property.* globally, build_metadata.* per file.</summary>
    /// <param name="values">The options by key (case-insensitive, as MSBuild's are).</param>
    private sealed class DictionaryOptions(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        /// <inheritdoc />
        public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) =>
            values.TryGetValue(key, out value);
    }

    /// <summary>The options provider: the global options, and each AdditionalFile's own.</summary>
    /// <param name="global">The project's properties.</param>
    /// <param name="perFile">Each API file's metadata.</param>
    private sealed class OptionsProvider(AnalyzerConfigOptions global, IReadOnlyDictionary<AdditionalText, AnalyzerConfigOptions> perFile) : AnalyzerConfigOptionsProvider
    {
        /// <summary>Options of no key, for the syntax trees: the generator reads none from them.</summary>
        private static readonly AnalyzerConfigOptions Empty = new DictionaryOptions(new Dictionary<string, string>());

        /// <inheritdoc />
        public override AnalyzerConfigOptions GlobalOptions => global;

        /// <inheritdoc />
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Empty;

        /// <inheritdoc />
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            perFile.TryGetValue(textFile, out AnalyzerConfigOptions? options) ? options : Empty;
    }
}
