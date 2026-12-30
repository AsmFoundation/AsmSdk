using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Writes a translation down as C#, for whoever wants to read it, or to do better than the translator: <c>asm.arm64 = "add w0, w0, #1";</c>.</summary>
/// <remarks>
/// The result stands under the word for exactly its system, so it wins there over the text that it was made from. Read again it is the translation, line for
/// line, and nothing changes until somebody changes it. From then on the two are two texts: a repair in one of them does not reach the other.
/// </remarks>
public static class AsmSource
{
    /// <summary>How long a string may get before it goes on lines of its own.</summary>
    private const int Longest = 100;

    /// <summary>Writes one version of a text.</summary>
    /// <param name="version">The version.</param>
    /// <param name="indent">What stands in front of each line of assembly, when it takes more than one.</param>
    /// <param name="lineBreak">The file's own kind of line break.</param>
    /// <returns>An assignment without its semicolon for a block, and the indexer for a value. Null when the system gets the text as it stands in the file, or cannot have it.</returns>
    /// <exception cref="ArgumentNullException">There is no version.</exception>
    public static string? Write(AsmVersion version, string indent, string lineBreak)
    {
        if (version is null) throw new ArgumentNullException(nameof(version));
        if (version.Text is not { Original: { } original } text) return null;
        // In a text without holes every word may be a C# variable. Where a register is called like one, only holes tell the two apart.
        bool holes = !original.Plain || text.Mistakable;
        List<string> lines = Lines(original, text, holes);
        if (lines.Count == 0) return null;

        string literal = OneLine(lines, holes);
        if (original.Value.ToString().IndexOf('\n') >= 0 || literal.Length > Longest || lines.Any(l => l.IndexOf('\n') >= 0)) literal = SeveralLines(lines, holes, indent, lineBreak);
        // The class may be spelled out in front of the word, where it is not known by itself.
        ExpressionSyntax place = original.Block ? ((AssignmentExpressionSyntax)original.Value.Parent!).Left : ((ElementAccessExpressionSyntax)original.Value.Parent!.Parent!.Parent!).Expression;
        string word = (original.Target == AsmTarget.Every ? place : ((MemberAccessExpressionSyntax)place).Expression).ToString() + AsmSpelling.Name(AsmSpelling.Closest(version.System)).Substring(3);
        return original.Block ? $"{word} = {literal}" : $"{word}[{literal}]";
    }

    /// <summary>Stands for the braces around a hole while the kind of string is not decided yet.</summary>
    private const char Open = '\u0002', Close = '\u0003';

    /// <summary>The translation's lines with the C# values in them, and with the remarks of the text that it was made from.</summary>
    /// <param name="original">The text in the file.</param><param name="text">The translation.</param><param name="holes">Whether the values shall be holes.</param>
    /// <returns>Lines without the spaces that they have in common.</returns>
    private static List<string> Lines(AsmText original, AsmText text, bool holes)
    {
        // Between x64 and x64 the lines stay as they are, with everything that is no register.
        List<(string Line, string Remark)> all = text.X64 ? [.. Enumerable.Range(0, text.Lines).Select(i => (Filled(text.Raw(i), holes, original.Plain), ""))] : Remarked(original, text, holes);
        // The remarks stand below each other, as somebody would write them.
        int column = all.Where(l => l.Remark.Length > 0 && l.Line.Trim().Length > 0).Select(l => Seen(l.Line)).DefaultIfEmpty(0).Max() + 2;
        List<string> lines = [.. all.Select(l => l.Remark.Length == 0 ? l.Line.TrimEnd() : l.Line.Trim().Length == 0 ? l.Line + l.Remark : l.Line + new string(' ', column - Seen(l.Line)) + l.Remark)];
        while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
        while (lines.Count > 0 && lines[0].Length == 0) lines.RemoveAt(0);
        int common = lines.Where(l => l.Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        return [.. lines.Select(l => l.Length == 0 ? l : l.Substring(common))];

        static int Seen(string line) => line.Count(c => c is not (Open or Close)) + 2 * line.Count(c => c == Open);
    }

    /// <summary>The lines for ARM64, where nothing of the original line is left: its remark goes to the first instruction that was made from it, and lines without assembly stay between the others.</summary>
    /// <param name="original">The text in the file.</param><param name="text">The translation.</param><param name="holes">Whether the values shall be holes.</param>
    /// <returns>Each line and its remark, which is empty for most of them.</returns>
    private static List<(string Line, string Remark)> Remarked(AsmText original, AsmText text, bool holes)
    {
        // mov     eax, 1: whoever writes the operands below each other gets them so.
        bool wide = Enumerable.Range(0, original.Lines).Any(i => original.Stack.Verb(i) is { Text: { } verb } word && Regex.IsMatch(original.From(word).Substring(verb.Length), @"^ {2,}\S"));
        HashSet<int> alive = [.. Enumerable.Range(0, text.Lines).Where(i => !text.Raw(i).Added).Select(i => text.Raw(i).From)];
        var all = new List<(string, string)>();
        var said = new HashSet<int>();
        int next = 0;
        for (int i = 0; i < text.Lines; i++)
        {
            AsmLine line = text.Raw(i);
            // What the translation takes from the stack at its beginning belongs to no line, and what is written above it stays above.
            for (; next < line.From; next++) Silent(next);
            string shown = Filled(line, holes, original.Plain);
            if (wide && Regex.Match(shown, @"^( +)(\S+) (\S.*)$") is { Success: true } parts) shown = $"{parts.Groups[1].Value}{parts.Groups[2].Value.PadRight(7)} {parts.Groups[3].Value}";
            all.Add((shown, line.Added || !said.Add(line.From) ? "" : Remark(line.From)));
        }
        for (; next < original.Lines; next++) Silent(next);
        return all;

        // An empty line, one with a remark alone, or one whose instruction ARM64 does not need.
        void Silent(int number)
        {
            if (alive.Contains(number)) return;
            string remark = Remark(number);
            if (remark.Length > 0 || original.Line(number).Count == 0) all.Add((remark.Length == 0 ? "" : "    ", remark));
        }

        string Remark(int number) => original.Line(number).FirstOrDefault(w => w.Kind == AsmKind.Comment) is { Text: { } remark } && remark.TrimStart(';').Trim() is { Length: > 0 } words ? "// " + words : "";
    }

    /// <summary>A line with C#'s values in their places.</summary>
    /// <param name="line">The line.</param><param name="holes">Whether they shall be holes, and not names alone.</param>
    /// <param name="names">Whether the values are names, as assembly spells them. Otherwise they are C# from the holes of the original.</param>
    /// <returns>The line; around a hole stand <see cref="Open"/> and <see cref="Close"/>.</returns>
    private static string Filled(AsmLine line, bool holes, bool names)
    {
        var result = new StringBuilder();
        for (int i = 0; i < line.Text.Length; i++)
            if (line.Text[i] != AsmLine.Hole) result.Append(line.Text[i]);
            // A variable that is called like a word of C# needs a sign in C#, and none in assembly.
            else if (holes) result.Append(Open).Append(names && SyntaxFacts.GetKeywordKind(line.Holes[i]) != SyntaxKind.None ? "@" : "").Append(line.Holes[i]).Append(Close);
            else result.Append(line.Holes[i]);
        return result.ToString();
    }

    /// <summary>A string in quotes, with the instructions parted by semicolons.</summary>
    /// <param name="lines">The lines.</param><param name="holes">Whether there may be holes in them.</param>
    /// <returns>C#. Remarks would swallow what follows them; the caller has none when it wants one line.</returns>
    private static string OneLine(List<string> lines, bool holes)
    {
        var result = new StringBuilder(holes ? "$\"" : "\"");
        string[] some = [.. lines.Select(l => l.Trim()).Where(l => l.Length > 0)];
        for (int i = 0; i < some.Length; i++)
        {
            // Behind a label no semicolon is needed.
            if (i > 0) result.Append(some[i - 1].EndsWith(":", StringComparison.Ordinal) ? " " : "; ");
            Outside(some[i], c => c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\t' => "\\t",
                '{' or '}' when holes => $"{c}{c}",
                < ' ' => $"\\u{((int)c).ToString("x4", CultureInfo.InvariantCulture)}",
                _ => c.ToString(),
            }, "{", "}", result);
        }
        return result.Append('"').ToString();
    }

    /// <summary>A string on lines of its own.</summary>
    /// <param name="lines">The lines.</param><param name="holes">Whether there may be holes in them.</param>
    /// <param name="indent">What stands in front of each line.</param><param name="lineBreak">What stands behind it.</param>
    /// <returns>C#, from the first quote to the last one. Every C# that can have this package knows strings in three quotes.</returns>
    private static string SeveralLines(List<string> lines, bool holes, string indent, string lineBreak)
    {
        // As many quotes and braces as nothing in the text has in a row.
        string all = string.Join("\n", lines), quotes = new string('"', Math.Max(3, Run(all, '"') + 1));
        int braces = holes ? 1 + Math.Max(Run(all, '{'), Run(all, '}')) : 0;
        var result = new StringBuilder().Append('$', braces).Append(quotes);
        foreach (string line in lines)
        {
            result.Append(lineBreak);
            if (line.Length > 0) result.Append(indent);
            Outside(line, c => c.ToString(), new string('{', braces), new string('}', braces), result);
        }
        return result.Append(lineBreak).Append(indent).Append(quotes).ToString();

        static int Run(string text, char c) => Regex.Matches(text, Regex.Escape(c.ToString()) + "+").Cast<Match>().Select(m => m.Length).DefaultIfEmpty(0).Max();
    }

    /// <summary>Copies a line, with everything that is assembly spelled for the kind of string, and everything in holes left alone: that is C# already.</summary>
    /// <param name="line">The line, with <see cref="Open"/> and <see cref="Close"/> around its holes.</param><param name="spelled">Spells a character.</param>
    /// <param name="open">What stands in front of a hole.</param><param name="close">What stands behind it.</param><param name="result">Receives it.</param>
    private static void Outside(string line, Func<char, string> spelled, string open, string close, StringBuilder result)
    {
        bool hole = false;
        foreach (char c in line)
            if (c == Open) { result.Append(open); hole = true; }
            else if (c == Close) { result.Append(close); hole = false; }
            else result.Append(hole ? c.ToString() : spelled(c));
    }
}
