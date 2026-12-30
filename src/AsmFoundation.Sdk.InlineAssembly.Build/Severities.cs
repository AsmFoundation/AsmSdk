using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>What a project wants to hear about each rule, and how loudly: TreatWarningsAsErrors, WarningsAsErrors, WarningsNotAsErrors, NoWarn and its .editorconfig files.</summary>
/// <remarks>
/// The compiler knows all of this, but it never sees the texts: it gets the copies, in which nothing of them is left. So whatever is to be said about a text is said by
/// this step, and it has to weigh it as the compiler would have done. MSBuild itself helps with the lists of single codes only, not with TreatWarningsAsErrors.
/// </remarks>
internal sealed class Severities
{
    /// <summary>What the project says about single codes, or an assembler's own names of warnings.</summary>
    private readonly Dictionary<string, ReportDiagnostic> _single = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What becomes of a warning that nobody has said anything about.</summary>
    private readonly ReportDiagnostic _others;
    /// <summary>The project's .editorconfig files, put together.</summary>
    private readonly AnalyzerConfigSet _configs;

    /// <summary>Puts the project's properties and files together.</summary>
    /// <param name="strict">TreatWarningsAsErrors.</param>
    /// <param name="errors">WarningsAsErrors.</param>
    /// <param name="warnings">WarningsNotAsErrors.</param>
    /// <param name="quiet">NoWarn.</param>
    /// <param name="configs">The .editorconfig files, by their paths.</param>
    /// <exception cref="IOException">A file cannot be read.</exception>
    public Severities(bool strict, IEnumerable<string> errors, IEnumerable<string> warnings, IEnumerable<string> quiet, IReadOnlyCollection<string> configs)
    {
        _others = strict ? ReportDiagnostic.Error : ReportDiagnostic.Default;
        // In the compiler's own order: of two that name the same code the later one counts.
        foreach (string code in errors) _single[code] = ReportDiagnostic.Error;
        foreach (string code in warnings) _single[code] = ReportDiagnostic.Default;
        foreach (string code in quiet) _single[code] = ReportDiagnostic.Suppress;
        Options = new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true, generalDiagnosticOption: _others, specificDiagnosticOptions: _single);
        _configs = AnalyzerConfigSet.Create(configs.Select(c => AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(c), Encoding.UTF8), c)).ToList(), out _);
        if (configs.Count > 0) Options = Options.WithSyntaxTreeOptionsProvider(new FromConfigs(_configs));
    }

    /// <summary>How the project is compiled as far as it matters here. The checks ask it about their own rules.</summary>
    public CSharpCompilationOptions Options { get; }

    /// <summary>Rules that a copy breaks although its file does not. The first one asks whether a namespace fits the folder. The others count lines, statements or branches in a
    /// method, a type or a file, and would count what stands there for a text.</summary>
    private static readonly string[] s_deaf = ["IDE0130", "CA1502", "CA1505", "CA1506", "MA0051", "S104", "S138", "S1541", "S3776"];

    /// <summary>What one step of indentation is in a file.</summary>
    /// <param name="path">The file.</param><returns>A tab or some spaces, as its .editorconfig says; four spaces without one.</returns>
    public string Step(string path)
    {
        System.Collections.Immutable.ImmutableDictionary<string, string> options = _configs.GetOptionsForSourcePath(path).AnalyzerOptions;
        return options.GetValueOrDefault("indent_style") == "tab" ? "\t" : new string(' ', int.TryParse(options.GetValueOrDefault("indent_size"), out int size) && size is > 0 and < 100 ? size : 4);
    }

    /// <summary>What the project's .editorconfig files say about one file, for its copy, which lies in another folder.</summary>
    /// <remarks>Without this a copy would get what counts for the project's own folder: a rule that a subfolder switches off would come back in every file with assembly.</remarks>
    /// <param name="path">The file.</param>
    /// <returns>The lines of a section, in an order that is always the same.</returns>
    public IEnumerable<string> Section(string path)
    {
        AnalyzerConfigOptionsResult said = _configs.GetOptionsForSourcePath(path), everywhere = _configs.GlobalConfigOptions;
        // What global files say counts for the copy, too, and need not be said again.
        return [.. said.AnalyzerOptions.Where(o => !everywhere.AnalyzerOptions.TryGetValue(o.Key, out string? value) || value != o.Value).Select(o => $"{o.Key} = {o.Value}")
            .Concat(said.TreeOptions.Where(o => !s_deaf.Contains(o.Key, StringComparer.OrdinalIgnoreCase)).Select(o => $"dotnet_diagnostic.{o.Key}.severity = {Word(o.Value)}"))
            .Concat(s_deaf.Select(rule => $"dotnet_diagnostic.{rule}.severity = none")).Order(StringComparer.Ordinal)];

        static string Word(ReportDiagnostic severity) => severity switch
        {
            ReportDiagnostic.Error => "error",
            ReportDiagnostic.Warn => "warning",
            ReportDiagnostic.Info => "suggestion",
            ReportDiagnostic.Hidden => "silent",
            ReportDiagnostic.Suppress => "none",
            _ => "default",
        };
    }

    /// <summary>What becomes of a warning that an assembler has given. The files of .editorconfig know nothing of those.</summary>
    /// <param name="code">The assembler's name for it.</param>
    /// <returns>"error" or "warning", as MSBuild wants to read it, or null when the project does not want to hear it.</returns>
    public string? Of(string code) => (_single.TryGetValue(code, out ReportDiagnostic said) ? said : _others) switch
    {
        ReportDiagnostic.Error => "error",
        ReportDiagnostic.Suppress => null,
        _ => "warning",
    };

    /// <summary>Asks a project's .editorconfig files how much a rule matters, as the compiler does.</summary>
    /// <param name="configs">The files.</param>
    private sealed class FromConfigs(AnalyzerConfigSet configs) : SyntaxTreeOptionsProvider
    {
        /// <summary>Whether a file counts as generated, so that nobody wants advice about it.</summary>
        /// <param name="tree">The file.</param><param name="cancellationToken">Not needed: nothing here takes long.</param>
        /// <returns>What the configuration says, if it says anything.</returns>
        public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken) =>
            configs.GetOptionsForSourcePath(tree.FilePath).AnalyzerOptions.TryGetValue("generated_code", out string? value) && bool.TryParse(value, out bool generated)
                ? generated ? GeneratedKind.MarkedGenerated : GeneratedKind.NotGenerated : GeneratedKind.Unknown;

        /// <summary>The severity of a rule in one file.</summary>
        /// <param name="tree">The file.</param><param name="diagnosticId">The rule.</param><param name="cancellationToken">Not needed.</param><param name="severity">Receives the severity.</param>
        /// <returns>False when no file says anything about it.</returns>
        public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken, out ReportDiagnostic severity) =>
            configs.GetOptionsForSourcePath(tree.FilePath).TreeOptions.TryGetValue(diagnosticId, out severity);

        /// <summary>The severity of a rule in the whole project.</summary>
        /// <param name="diagnosticId">The rule.</param><param name="cancellationToken">Not needed.</param><param name="severity">Receives the severity.</param>
        /// <returns>False when no global file says anything about it.</returns>
        public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken, [NotNullWhen(true)] out ReportDiagnostic severity) =>
            configs.GlobalConfigOptions.TreeOptions.TryGetValue(diagnosticId, out severity);
    }
}
