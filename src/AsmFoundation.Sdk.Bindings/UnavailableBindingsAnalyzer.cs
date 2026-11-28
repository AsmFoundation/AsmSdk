using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmFoundation.Sdk.Bindings;

/// <summary>
/// ASM0151 where a C# project that gets no C# bindings, because it targets a framework below
/// .NET 7, names them anyway: at the name, beside the compiler's own CS0103, CS0246 or CS0400,
/// which say neither why the name is missing nor what to do (OpenBugs OB-6, found and fixed
/// 2026-11-28).
/// </summary>
/// <remarks>
/// <para>
/// Why the bindings are missing there: their string wrappers use Utf8StringMarshaller and scoped
/// locals (.NET 7, C# 11), so the SDK writes none below .NET 7, and an asm package carries them as
/// contentFiles/cs/net7.0, which NuGet gives no older framework. The SDK's and the asm packages'
/// targets add this assembly to such a project only when a word search of its sources finds the
/// first part of a bindings namespace, and they mark each library's API file with
/// <see cref="ShapeSettings.UnavailableMetadata"/> (the project's target framework) and
/// <see cref="ShapeSettings.OriginMetadata"/> (the package or project it comes from). Without a
/// marked API file the compilation-start action registers nothing, so the analyzer costs nothing
/// in the projects that do get bindings (the generator's own projects).
/// </para>
/// <para>
/// What counts as a use: an identifier that binds to nothing (no symbol, no candidate) and stands
/// where a bindings name would: one of the namespace's parts or a type's name alone, a namespace
/// or type name after a namespace that bound (Acme.Native where only Acme exists), or a name after
/// global::. The names are read from the baseline the SDK would have written (the same shape rules
/// and emitter, on the same API file and AsmBindings settings), so they cannot drift from it.
/// Never reported: a name that binds (the project's own import, or its own namespace or class of
/// that name), the member of a type or a value (list.Add binding to nothing is the compiler's
/// CS1061 alone), generated code. Every reported name is a compiler error already, so ASM0151
/// never fails a build that would have passed; it only says why.
/// </para>
/// <para>
/// The cost where it runs: one set lookup per identifier; the semantic model is asked only about
/// identifiers that carry a bindings name.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnavailableBindingsAnalyzer : DiagnosticAnalyzer
{
    /// <summary>ASM0151: a name of the C# bindings in a project below .NET 7, which gets none.</summary>
    internal static readonly DiagnosticDescriptor Unavailable = new(
        "ASM0151", "No C# bindings below .NET 7",
        "{0} is in the C# bindings of the asm library {1} ({2}), and this project targets {3}: the bindings need .NET 7 or later (their string wrappers use Utf8StringMarshaller), so it gets none. Target .NET 7 or later (net8.0), or declare the functions yourself with [DllImport(\"{1}\")].",
        "AsmFoundation.Bindings", DiagnosticSeverity.Error, isEnabledByDefault: true);

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Unavailable);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        // The SDK's and the generator's own sources are generated: a name in them is theirs.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            UnavailableNames names = UnavailableNames.Read(start.Options.AdditionalFiles, start.Options.AnalyzerConfigOptionsProvider, start.CancellationToken);
            if (names.IsEmpty)
            {
                return;
            }

            start.RegisterSyntaxNodeAction(node => Check(node, names), SyntaxKind.IdentifierName);
        });
    }

    /// <summary>Reports ASM0151 at one identifier when it is a bindings name that binds to nothing.</summary>
    /// <param name="context">The identifier and its semantic model.</param>
    /// <param name="names">The bindings' names the project does not get.</param>
    private static void Check(SyntaxNodeAnalysisContext context, UnavailableNames names)
    {
        var name = (IdentifierNameSyntax)context.Node;
        // The cheap filter first: most identifiers carry no bindings name at all.
        if (!names.Carries(name.Identifier.ValueText))
        {
            return;
        }

        string? full = FullName(name, context.SemanticModel, context.CancellationToken);
        if (full is null || !names.TryGet(full, out UnavailableName? missing))
        {
            return;
        }

        SymbolInfo info = context.SemanticModel.GetSymbolInfo(name, context.CancellationToken);
        if (info.Symbol is not null || !info.CandidateSymbols.IsEmpty)
        {
            // It binds: the project's own name (its import, namespace or class), or an ambiguity
            // the compiler explains better.
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Unavailable, name.GetLocation(), full, missing!.Library, missing.Origin, missing.Framework));
    }

    /// <summary>
    /// The name an identifier would have among the bindings' names: itself when it stands alone or
    /// after global::, the namespace before it and itself when it follows a namespace that bound,
    /// and null when it is the member of anything else (a type, a value, an extern alias, or a left
    /// side that bound to nothing, which gets its own report).
    /// </summary>
    /// <param name="name">The identifier.</param>
    /// <param name="model">Its semantic model.</param>
    /// <param name="cancellation">Cancels the binding of the left side.</param>
    /// <returns>The dotted name, or null.</returns>
    private static string? FullName(IdentifierNameSyntax name, SemanticModel model, CancellationToken cancellation)
    {
        string text = name.Identifier.ValueText;
        switch (name.Parent)
        {
            case QualifiedNameSyntax qualified when qualified.Right == name:
                return After(qualified.Left);
            case MemberAccessExpressionSyntax access when access.Name == name:
                return After(access.Expression);
            case AliasQualifiedNameSyntax alias when alias.Name == name:
                // global::Chainadd names the root namespace; an extern alias, another assembly's.
                return alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword) ? text : null;
            default:
                return text;
        }

        string? After(ExpressionSyntax left) =>
            model.GetSymbolInfo(left, cancellation).Symbol is INamespaceSymbol { IsGlobalNamespace: false } ns
                ? ns.ToDisplayString() + "." + text
                : null;
    }
}

/// <summary>One bindings name a project does not get, with what ASM0151 says about it.</summary>
/// <param name="Library">The asm library's import name (its AssemblyName).</param>
/// <param name="Origin">Where it comes from ("the package Acme.Crc").</param>
/// <param name="Framework">The project's target framework (netstandard2.0).</param>
internal sealed record UnavailableName(string Library, string Origin, string Framework);

/// <summary>
/// The names of the C# bindings a project does not get, read from the API files its targets
/// marked unavailable: every part of every namespace, every namespace's full name and each of its
/// prefixes, and every namespace-level type, alone and with its namespace.
/// </summary>
internal sealed class UnavailableNames
{
    /// <summary>Each name, simple or dotted, with its library; the first library's when two share one.</summary>
    private readonly Dictionary<string, UnavailableName> _names = new(StringComparer.Ordinal);

    /// <summary>The identifiers any name is made of: the filter every identifier passes first.</summary>
    private readonly HashSet<string> _parts = new(StringComparer.Ordinal);

    /// <summary>Whether no API file was marked: the analyzer then registers nothing.</summary>
    internal bool IsEmpty => _names.Count == 0;

    /// <summary>Whether an identifier is one of the names' parts.</summary>
    /// <param name="identifier">The identifier's text.</param>
    /// <returns>True when a bindings name holds it.</returns>
    internal bool Carries(string identifier) => _parts.Contains(identifier);

    /// <summary>Finds a name.</summary>
    /// <param name="name">A simple or dotted name.</param>
    /// <param name="missing">The library it belongs to.</param>
    /// <returns>True when it is one of the bindings' names.</returns>
    internal bool TryGet(string name, out UnavailableName? missing) => _names.TryGetValue(name, out missing);

    /// <summary>Reads the marked API files of a compilation.</summary>
    /// <param name="files">The compilation's additional files.</param>
    /// <param name="options">Their metadata and the project's properties.</param>
    /// <param name="cancellation">Cancels the reading.</param>
    /// <returns>The names; empty when no file is marked.</returns>
    /// <remarks>
    /// An API file that cannot be read adds nothing: the analyzer cannot name what it cannot read,
    /// and the compiler's own error stays (the generator, which would say ASM0144, does not read
    /// marked files).
    /// </remarks>
    internal static UnavailableNames Read(ImmutableArray<AdditionalText> files, AnalyzerConfigOptionsProvider options, CancellationToken cancellation)
    {
        var names = new UnavailableNames();
        ShapeSettings properties = ShapeSettings.FromProperties(name => Option(options.GlobalOptions, "build_property." + name));
        foreach (AdditionalText text in files)
        {
            AnalyzerConfigOptions file = options.GetOptions(text);
            string? framework = Option(file, "build_metadata.AdditionalFiles." + ShapeSettings.UnavailableMetadata);
            if (framework is null || !string.Equals(Option(file, "build_metadata.AdditionalFiles.AsmApiFile"), "true", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ApiFile api = ApiFile.Read(text, ShapeSettings.FromItem(name => Option(file, "build_metadata.AdditionalFiles.AsmBindings" + name)), cancellation);
            if (api.Library is null)
            {
                continue;
            }

            var missing = new UnavailableName(api.Library.Library, Option(file, "build_metadata.AdditionalFiles." + ShapeSettings.OriginMetadata) ?? "an asm reference", framework);
            names.AddBaseline(api.Library, api.Item, properties, missing, cancellation);
        }

        return names;
    }

    /// <summary>Adds the names of one library's baseline, as the SDK would write it for this project.</summary>
    /// <param name="library">The library.</param>
    /// <param name="item">Its AsmBindings item settings.</param>
    /// <param name="properties">The project's AsmBindings* properties.</param>
    /// <param name="missing">What ASM0151 says about its names.</param>
    /// <param name="cancellation">Cancels the parse.</param>
    /// <remarks>
    /// Settings no option has, or that do not fit together, were never checked in a project that
    /// gets no bindings (the SDK checks them where it writes the bindings), and must not hide the
    /// names: the shape falls back to the item's namespace and nesting alone (the settings that
    /// name things), then to the defaults, and at worst to the library's default namespace.
    /// </remarks>
    private void AddBaseline(ApiLibraryModel library, ShapeSettings item, ShapeSettings properties, UnavailableName missing, CancellationToken cancellation)
    {
        var problems = new List<string>();
        BaselineShape? shape = Shapes.Resolve(library.Library, null, null, item, properties, problems)
            ?? Shapes.Resolve(library.Library, null, null, new ShapeSettings(item.Namespace, item.Nesting, null, null, null, null, null, null), ShapeSettings.None, problems)
            ?? Shapes.Resolve(library.Library, null, null, ShapeSettings.None, ShapeSettings.None, problems);
        if (shape is null)
        {
            AddNamespace(CSharpEmitter.LibraryNamespace(library.Library), missing);
            return;
        }

        var text = new StringBuilder();
        Dictionary<string, string> structs = library.Structs.ToDictionary(s => s.Name, s => "global::" + shape.Namespace + "." + CSharpEmitter.Pascal(s.Name), StringComparer.Ordinal);
        CSharpEmitter.WriteBaseline(text, library, shape, structs, new List<string>());
        // A library with neither functions nor structs writes nothing: its namespace is still the
        // name a use would start with.
        AddNamespace(shape.Namespace, missing);
        SyntaxNode root = CSharpSyntaxTree.ParseText(text.ToString(), cancellationToken: cancellation).GetRoot(cancellation);
        foreach (BaseNamespaceDeclarationSyntax declaration in root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>())
        {
            string ns = string.Join(".", declaration.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString()));
            AddNamespace(ns, missing);
            foreach (MemberDeclarationSyntax member in declaration.Members)
            {
                string? type = member switch
                {
                    BaseTypeDeclarationSyntax t => t.Identifier.ValueText,
                    DelegateDeclarationSyntax d => d.Identifier.ValueText,
                    _ => null,
                };
                if (type is not null)
                {
                    Add(type, missing);
                    Add(ns + "." + type, missing);
                }
            }
        }
    }

    /// <summary>Adds a namespace: each part alone, and each dotted prefix (Acme, Acme.Native).</summary>
    /// <param name="ns">The namespace.</param>
    /// <param name="missing">Its library.</param>
    private void AddNamespace(string ns, UnavailableName missing)
    {
        string[] parts = ns.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            Add(parts[i], missing);
            Add(string.Join(".", parts, 0, i + 1), missing);
        }
    }

    /// <summary>Adds one name and its parts to the filter; the first library keeps a name two share.</summary>
    /// <param name="name">A simple or dotted name.</param>
    /// <param name="missing">Its library.</param>
    private void Add(string name, UnavailableName missing)
    {
        if (name.Length == 0)
        {
            return;
        }

        if (!_names.ContainsKey(name))
        {
            _names[name] = missing;
        }

        foreach (string part in name.Split('.'))
        {
            _parts.Add(part);
        }
    }

    /// <summary>An analyzer config option's value, or null when it is missing or empty.</summary>
    /// <param name="options">The options.</param>
    /// <param name="key">The key (build_property.Name, build_metadata.AdditionalFiles.Name).</param>
    /// <returns>The value, or null.</returns>
    private static string? Option(AnalyzerConfigOptions options, string key) =>
        options.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}
