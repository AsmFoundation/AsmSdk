using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Writes the lines of a translation, so that each one knows which instruction of the file it was made from.</summary>
/// <remarks>
/// In a translated line a C# value is a mark, as a hole is in the file, and never a name: the registers that a translator chooses may be
/// called like somebody's variables. x1 is a good name for both.
/// </remarks>
internal static class AsmWriter
{
    /// <summary>A line of the file with some of its words replaced. Everything else stays: spaces, comments, sizes.</summary>
    /// <param name="text">The text.</param><param name="number">The line, counted from 0.</param>
    /// <param name="other">Gives the new spelling of a word, or null to leave it. C# values are not asked about: they stay themselves.</param>
    /// <returns>The line for the translation.</returns>
    public static AsmLine Rewrite(AsmText text, int number, Func<AsmWord, string?> other)
    {
        AsmLine line = text.Raw(number);
        var result = new StringBuilder();
        var holes = new Dictionary<int, string>();
        int from = 0;
        foreach (AsmWord word in text.Line(number))
        {
            bool value = word.Kind == AsmKind.Operand;
            string? replaced = value ? AsmLine.Hole.ToString() : other(word);
            if (replaced is null) continue;
            result.Append(line.Text, from, word.At - from);
            if (value) holes[result.Length] = word.Text;
            result.Append(replaced);
            from = word.At + text.Length(word);
        }
        result.Append(line.Text, from, line.Text.Length - from);
        AsmWord verb = text.Stack.Verb(number);
        return new AsmLine(result.ToString(), line.Start, verb.Text is not null ? verb.Span : text.Line(number).Select(w => (TextSpan?)w.Span).FirstOrDefault() ?? new TextSpan(line.Start, 0), holes, from: number);
    }

    /// <summary>A line that the file does not have.</summary>
    /// <param name="for">The instruction that it is there for: messages mark that one, and a debugger stops there.</param>
    /// <param name="assembly">The line. A C# value is written as its name between two marks, see <see cref="Value"/>.</param>
    /// <param name="added">Whether the line belongs to the text as a whole, and the instruction is only the nearest one.</param>
    /// <returns>The line for the translation.</returns>
    public static AsmLine New(AsmWord @for, string assembly, bool added = false)
    {
        var holes = new Dictionary<int, string>();
        for (Match value; (value = Regex.Match(assembly, "\u0002([^\u0003]*)\u0003")).Success;)
        {
            holes[value.Index] = value.Groups[1].Value;
            assembly = $"{assembly.Substring(0, value.Index)}{AsmLine.Hole}{assembly.Substring(value.Index + value.Length)}";
        }
        return new AsmLine(assembly, @for.Span.Start, @for.Span, holes, from: @for.Line, added: added);
    }

    /// <summary>A C# value inside a line for <see cref="New"/>.</summary>
    /// <param name="name">How the text spells it.</param>
    /// <returns>The name between two characters that no C# file contains.</returns>
    public static string Value(string name) => $"\u0002{name}\u0003";
}
