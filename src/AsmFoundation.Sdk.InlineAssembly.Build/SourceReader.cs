using System.Text;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Reads C# files with the encoding that the compiler would find for them.</summary>
/// <remarks>
/// The compiler gets a copy of each file with assembly, in UTF-8. Read with any other encoding than the compiler's own, a file from the days of code pages would get
/// other characters in its strings, and nothing would say so.
/// </remarks>
/// <param name="codePage">What the project's property CodePage names; null without one, and then each file says it itself.</param>
internal sealed class SourceReader(Encoding? codePage)
{
    /// <summary>UTF-8 that refuses what is none, instead of putting question marks there.</summary>
    private static readonly UTF8Encoding s_strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>What the compiler takes for a file that is no UTF-8: the system's own code page on Windows, UTF-8 with question marks elsewhere.</summary>
    private static readonly Lazy<Encoding> s_old = new(() => Named(0) ?? Named(1252) ?? Encoding.Latin1);

    /// <summary>Reads a file. A byte order mark wins over everything else.</summary>
    /// <param name="path">The file.</param>
    /// <returns>Its characters, with the SHA-256 of its bytes.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file must not be read.</exception>
    public SourceText Read(string path)
    {
        using FileStream file = File.OpenRead(path);
        try
        {
            return SourceText.From(file, codePage ?? s_strict, SourceHashAlgorithm.Sha256);
        }
        catch (DecoderFallbackException)
        {
            file.Position = 0;
            return SourceText.From(file, s_old.Value, SourceHashAlgorithm.Sha256);
        }
    }

    /// <summary>Finds the encoding that the property CodePage means, by the same rule as the compiler.</summary>
    /// <param name="property">Its value; a number, or empty.</param>
    /// <returns>The encoding; null when there is none of that number, which the compiler will say.</returns>
    public static Encoding? Named(string property) => int.TryParse(property, out int number) && number > 0 ? Named(number) : null;

    /// <summary>The encoding for a code page.</summary>
    /// <param name="number">Its number; 0 for the system's own.</param><returns>Null when this system does not know it.</returns>
    private static Encoding? Named(int number)
    {
        // Without this .NET knows no code pages but a handful.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try { return Encoding.GetEncoding(number); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException) { return null; }
    }
}
