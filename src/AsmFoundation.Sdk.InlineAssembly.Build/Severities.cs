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
        if (configs.Count > 0)
            Options = Options.WithSyntaxTreeOptionsProvider(new FromConfigs(AnalyzerConfigSet.Create(configs.Select(c => AnalyzerConfig.Parse(SourceText.From(File.ReadAllText(c), Encoding.UTF8), c)).ToList(), out _)));
    }

    /// <summary>How the project is compiled as far as it matters here. The checks ask it about their own rules.</summary>
    public CSharpCompilationOptions Options { get; }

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
