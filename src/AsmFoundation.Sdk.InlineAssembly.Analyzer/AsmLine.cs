using System.Collections.Generic;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>One line of assembly: as it stands in the C# file, or as a translation has written it.</summary>
/// <remarks>
/// A line of the file knows the place of each of its characters. A translated one has no characters in the file, so all of it
/// belongs to the instruction that it was made from: a message about it marks that instruction, and a debugger stops there.
/// </remarks>
/// <param name="text">The characters that C# makes of the file's, with the C# in holes masked by <see cref="Hole"/>.</param>
/// <param name="start">The place of the first character in the file; for a translated line that of the instruction it was made from.</param>
/// <param name="origin">The instruction that a translated line was made from; null for a line of the file.</param>
/// <param name="holes">The C# expressions of the holes, by the place of their masks in the line.</param>
/// <param name="places">The place of each character in the file, and behind them the place of the line's end; null where the file has the same characters, one for one.</param>
/// <param name="from">For a translated line the number of the line that it was made from.</param>
/// <param name="added">Whether a translated line belongs to the text as a whole and not to the instruction that it stands beside.</param>
public readonly struct AsmLine(string text, int start, TextSpan? origin, IReadOnlyDictionary<int, string> holes, IReadOnlyList<int>? places = null, int from = 0, bool added = false)
{
    /// <summary>Stands for a whole hole, because a hole's C# may contain anything, and nothing of it is assembly.</summary>
    public const char Hole = '\u0001';

    /// <summary>The characters as the assembler gets them, with the holes masked: where the file has \" or "" or {{, there is one character here.</summary>
    public string Text { get; } = text;
    /// <summary>The place of the line in the file, which decides its number.</summary>
    public int Start { get; } = start;
    /// <summary>The C# expressions of the holes, by the place of their masks in the line.</summary>
    public IReadOnlyDictionary<int, string> Holes { get; } = holes;
    /// <summary>The instruction that a translated line was made from; null for a line of the file.</summary>
    public TextSpan? Origin { get; } = origin;
    /// <summary>The line of the original text that a translated line was made from, counted from 0. A line of the file does not know its own number: 0.</summary>
    public int From { get; } = from;
    /// <summary>Whether a translated line belongs to the text as a whole, as the room that it takes on the stack does. Its instruction is only a neighbour then.</summary>
    public bool Added { get; } = added;

    /// <summary>The place in the file of some characters of the line.</summary>
    /// <param name="at">Where they begin in the line.</param><param name="length">How many there are.</param>
    /// <returns>Exactly those characters, a hole with its braces, or the whole instruction that a translated line was made from.</returns>
    public TextSpan Place(int at, int length) => Origin ?? (places is null ? new TextSpan(Start + at, length) : TextSpan.FromBounds(places[at], places[at + length]));

    /// <summary>The way back: which character of the line stands at a place in the file.</summary>
    /// <param name="position">A place in the file.</param>
    /// <returns>The character's number, or the line's length for its end; null for a place that is not in the line, and for every place when a translation wrote it.</returns>
    public int? At(int position)
    {
        int end = places is null ? Start + Text.Length : places[Text.Length];
        if (Origin is not null || position < Start || position > end) return null;
        if (places is null) return position - Start;
        // Inside a hole or between the two halves of \" the character that begins there is the one.
        int at = 0;
        while (at < Text.Length && places[at + 1] <= position) at++;
        return at;
    }
}
