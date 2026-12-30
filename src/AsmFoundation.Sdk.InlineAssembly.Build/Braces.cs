using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Assembly in braces: spells <c>asm { ... } else { ... }</c> as <c>asm=@" ... "; if (asm.skipped) { ... }</c> before a C# parser sees it.</summary>
/// <remarks>
/// Braces are no C#, so an editor marks them as mistakes and knows nothing about them. They are there for people who prefer them all the same, and
/// only the build understands them. Everything behind this step knows the quoted form alone.
/// <para>
/// The search goes over C#'s own tokens and not over characters: in a comment or a string the same words mean nothing, and a property called
/// asm has a brace behind its name, too. That is why it asks what stands in front of the word: a statement can begin only at a few places.
/// </para>
/// </remarks>
internal static class Braces
{
    /// <summary>A file without this has no braces of ours, and need not be read as C# a second time.</summary>
    private static readonly Regex s_maybe = new(@"\basm(\s+\w+)?\s*\{");
    /// <summary>What an else behind a block may stand behind: nothing but space and comments.</summary>
    private static readonly Regex s_else = new(@"\G((?:\s|//[^\n]*(?:\n|$)|/\*.*?\*/)*)else\b", RegexOptions.Singleline);
    /// <summary>The words that may stand behind asm, as in <c>asm x64 { ... }</c>.</summary>
    private static readonly HashSet<string> s_words = ["x64", "win_x64", "unix_x64", "arm64"];

    /// <summary>Spells all blocks of a file as strings.</summary>
    /// <param name="text">The file.</param>
    /// <param name="path">Its name, for the message.</param>
    /// <param name="options">The project's version of C# and its symbols: a block in a part that #if leaves out is none.</param>
    /// <returns>Valid C# with every word of assembly on its line and, where there is a space to spare, in its column, so that messages name the right places.</returns>
    /// <exception cref="AsmException">A brace is never closed.</exception>
    public static string Take(string text, string path, CSharpParseOptions options)
    {
        if (!s_maybe.IsMatch(text)) return text;
        // Each block is a string when the next one is looked for, so the whole file is read again each time. Whoever writes a hundred of them waits a tenth of a second.
        while (Find(text, options) is { } found)
        {
            (int start, int open, string word, bool alone) = found;
            bool x64 = word != "arm64";
            int close = Close(text, open, x64);
            if (close < 0) throw new AsmException($"{path}({text.AsSpan(0, start).Count('\n') + 1}): error ASM0205: The brace of this block is never closed");
            string head = word.Length == 0 ? "asm" : $"asm.{word}", gap = text[(start + (word.Length == 0 ? 3 : text[start..open].IndexOf(word, StringComparison.Ordinal) + word.Length))..open], body = text[(open + 1)..close].Replace("\"", "\"\"");
            // The new spelling is longer: =@" for the brace. Spaces in front of the brace or behind it make room, if there are any.
            for (int longer = head.Length + gap.Length + 3 - (open + 1 - start); longer > 0; longer--)
            {
                if (gap.EndsWith(' ')) gap = gap[..^1];
                else if (body.StartsWith(' ')) body = body[1..];
            }
            string rest = text[(close + 1)..];
            // Behind an if without braces the else is that if's own, as in all of C#. Otherwise else is what a reader expects behind braces: C# knows
            // it as the question whether the texts above were skipped.
            if (!alone && s_else.Match(rest) is { Success: true } other) rest = $"{other.Groups[1].Value}if (asm.skipped){rest[other.Length..]}";
            text = $"{text[..start]}{head}{gap}=@\"{body}\";{rest}";
        }
        return text;
    }

    /// <summary>Finds the first block of a file.</summary>
    /// <param name="text">The file.</param><param name="options">How to read it.</param>
    /// <returns>Where it begins, where its brace is, the word behind asm, and whether it stands behind an if without braces; null when there is none.</returns>
    private static (int Start, int Open, string Word, bool Alone)? Find(string text, CSharpParseOptions options)
    {
        // The last three tokens. Nothing in front of the file counts as a place where a statement can begin.
        SyntaxToken before = default, first = default, second = default;
        foreach (SyntaxToken token in SyntaxFactory.ParseTokens(text, options: options))
        {
            if (token.IsKind(SyntaxKind.OpenBraceToken))
            {
                if (IsAsm(second) && Begins(first)) return (second.SpanStart, token.SpanStart, "", Alone(first));
                if (IsAsm(first) && Begins(before) && second.IsKind(SyntaxKind.IdentifierToken) && s_words.Contains(second.ValueText)) return (first.SpanStart, token.SpanStart, second.ValueText, Alone(before));
            }
            (before, first, second) = (first, second, token);
        }
        return null;

        static bool IsAsm(SyntaxToken token) => token.IsKind(SyntaxKind.IdentifierToken) && token.Text == "asm";
        static bool Begins(SyntaxToken token) => token.Kind() is SyntaxKind.None or SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken or SyntaxKind.SemicolonToken or SyntaxKind.ColonToken || Alone(token);
        static bool Alone(SyntaxToken token) => token.Kind() is SyntaxKind.CloseParenToken or SyntaxKind.ElseKeyword or SyntaxKind.DoKeyword;
    }

    /// <summary>Finds the brace that closes a block.</summary>
    /// <remarks>Assembly has braces of its own, register lists and masks, always in pairs. In comments and in quotes they mean nothing.</remarks>
    /// <param name="text">The file.</param><param name="open">The opening brace.</param><param name="x64">Whether a semicolon begins a comment, and not //.</param>
    /// <returns>The place of the closing brace, or -1.</returns>
    private static int Close(string text, int open, bool x64)
    {
        int end = text.IndexOf('\n', open);
        // On one line a semicolon parts instructions, as in a text of one line in quotes. Only behind that comes the question where a comment ends.
        return Pair(open + 1, end < 0 ? text.Length : end, false) is >= 0 and int one ? one : Pair(open + 1, text.Length, true);

        int Pair(int from, int to, bool comments)
        {
            int depth = 1;
            for (int i = from; i < to; i++)
            {
                char c = text[i];
                if (comments && (x64 ? c == ';' : c == '/' && i + 1 < to && text[i + 1] == '/')) i = Until('\n', i);
                else if (c is '\'' or '"' && Until(c, i + 1) is var quote && quote < Until('\n', i)) i = quote;
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0) return i;
            }
            return -1;

            int Until(char wanted, int at) => text.IndexOf(wanted, at, to - at) is >= 0 and int found ? found : to;
        }
    }
}
