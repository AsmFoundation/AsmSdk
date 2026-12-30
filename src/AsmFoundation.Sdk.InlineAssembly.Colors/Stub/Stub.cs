using System;
using System.Composition;
using System.Threading;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.CodeAnalysis.ExternalAccess.AspNetCore.EmbeddedLanguages;

/// <summary>Stand-in: colours the strings that are marked as the language "Route".</summary>
public interface IAspNetCoreEmbeddedLanguageClassifier
{
    /// <summary>Called by the editor for every such string.</summary><param name="context">The string, and where the colours go.</param>
    void RegisterClassifications(AspNetCoreEmbeddedLanguageClassificationContext context);
}

/// <summary>Stand-in: the string to colour.</summary>
public readonly struct AspNetCoreEmbeddedLanguageClassificationContext
{
    /// <summary>The string's token.</summary>
    public SyntaxToken SyntaxToken => default;
    /// <summary>The file's meaning.</summary>
    public SemanticModel SemanticModel => null!;
    /// <summary>The editor's wish to stop.</summary>
    public CancellationToken CancellationToken => default;
    /// <summary>Colours a piece of the file.</summary><param name="classificationType">A name from ClassificationTypeNames.</param><param name="span">The place in the file.</param>
    public void AddClassification(string classificationType, TextSpan span) { }
}

/// <summary>Stand-in: how the editor finds a colourer in a package.</summary>
/// <param name="name">Any name.</param><param name="language">The language around the string, C#.</param>
[MetadataAttribute, AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ExportAspNetCoreEmbeddedLanguageClassifierAttribute(string name, string language) : ExportAttribute(typeof(IAspNetCoreEmbeddedLanguageClassifier))
{
    /// <summary>Any name.</summary>
    public string Name { get; } = name;
    /// <summary>The language around the string.</summary>
    public string Language { get; } = language;
}
