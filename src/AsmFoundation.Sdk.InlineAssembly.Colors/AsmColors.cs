using System;
using System.Runtime.CompilerServices;
using AsmFoundation.Sdk.InlineAssembly;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Classification;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.ExternalAccess.AspNetCore.EmbeddedLanguages;

// The interface is internal and open to ASP.NET Core's analyzers only. The runtime honours this attribute; dynamic
// proxies rely on it for the same purpose.
[assembly: IgnoresAccessChecksTo("Microsoft.CodeAnalysis.ExternalAccess.AspNetCore")]
// Its home since Roslyn 5.14 at the latest. The old DLL forwards to it, and the runtime asks the DLL that has the types.
[assembly: IgnoresAccessChecksTo("Microsoft.CodeAnalysis.Features.ExternalAccess")]

namespace AsmFoundation.Sdk.InlineAssembly
{
    /// <summary>Colours the assembly inside a plain string: instructions, registers, parameters, numbers, labels and comments.</summary>
    /// <remarks>
    /// The editor finds it in the package the way it finds ASP.NET Core's colours for route patterns. A string with
    /// holes ($) never gets here, because Roslyn does not ask packages about those: its text keeps the string's colour.
    /// </remarks>
    [ExportAspNetCoreEmbeddedLanguageClassifier(nameof(AsmColors), LanguageNames.CSharp)]
    public sealed class AsmColors : IAspNetCoreEmbeddedLanguageClassifier
    {
        /// <summary>Colours one string, if it is assembly.</summary>
        /// <param name="context">The string, and where the colours go.</param>
        /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
        public void RegisterClassifications(AspNetCoreEmbeddedLanguageClassificationContext context)
        {
            if (context.SyntaxToken.Parent is not LiteralExpressionSyntax value) return;
            if (AsmText.Read(value, context.SemanticModel, context.CancellationToken) is not { } text) return;
            foreach (AsmWord word in text.Words)
                if (Colour(word, text.Named(word)?.Symbol is ILocalSymbol) is { } colour) context.AddClassification(colour, word.Span);
        }

        /// <summary>The colour of a word, by the name the editor's theme knows it by.</summary>
        /// <param name="word">The word.</param>
        /// <param name="local">Whether it is a C# variable that the method itself declares, not a parameter.</param>
        /// <returns>A classification of Roslyn's, or null to leave the string's own colour.</returns>
        private static string? Colour(AsmWord word, bool local) => word.Kind switch
        {
            AsmKind.Instruction => ClassificationTypeNames.Keyword,
            AsmKind.Directive => ClassificationTypeNames.PreprocessorKeyword,
            // Roslyn has a name for C#'s own labels, but VS Code's themes give it no colour. A label is a place to jump to, as a method is.
            AsmKind.Label => ClassificationTypeNames.MethodName,
            // A register is not a C# thing. A struct's colour keeps it apart from parameters in every theme.
            AsmKind.Register => ClassificationTypeNames.StructName,
            AsmKind.Word => ClassificationTypeNames.Keyword,
            AsmKind.Name => ClassificationTypeNames.ConstantName,
            AsmKind.Number => ClassificationTypeNames.NumericLiteral,
            AsmKind.Operand => local ? ClassificationTypeNames.LocalName : ClassificationTypeNames.ParameterName,
            AsmKind.Comment => ClassificationTypeNames.Comment,
            // "Punctuation" has no colour in VS Code's themes, so the brackets would keep the string's.
            AsmKind.Punctuation => ClassificationTypeNames.Operator,
            _ => null,
        };
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>Tells the runtime that this assembly may use another one's internal types.</summary>
    /// <param name="assemblyName">The other assembly.</param>
    /// <remarks>The runtime knows the attribute by its name; no library defines it.</remarks>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    internal sealed class IgnoresAccessChecksToAttribute(string assemblyName) : Attribute
    {
        /// <summary>The other assembly.</summary>
        public string AssemblyName { get; } = assemblyName;
    }
}
