using System.Collections.Generic;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>One line of assembly: as it stands in the C# file, or as a translation has written it.</summary>
/// <remarks>
/// A line of the file knows the place of each of its characters. A translated one has no characters in the file, so all of it
/// belongs to the instruction that it was made from: a message about it marks that instruction, and a debugger stops there.
/// </remarks>
/// <param name="text">The characters, with the C# in holes masked by <see cref="Hole"/>.</param>
/// <param name="start">The place of the first character in the file; for a translated line that of the instruction it was made from.</param>
/// <param name="origin">The instruction that a translated line was made from; null for a line of the file.</param>
/// <param name="holes">The C# expressions of the holes, by the place where their masks begin in the line.</param>
public readonly struct AsmLine(string text, int start, TextSpan? origin, IReadOnlyDictionary<int, string> holes)
{
    /// <summary>Stands for every character of a hole, because a hole's C# may contain anything, and nothing of it is assembly.</summary>
    public const char Hole = '\u0001';

    /// <summary>The characters, with the C# in holes masked.</summary>
    public string Text { get; } = text;
    /// <summary>The place of the line in the file, which decides its number.</summary>
    public int Start { get; } = start;
    /// <summary>The C# expressions of the holes, by the place where their masks begin in the line.</summary>
    public IReadOnlyDictionary<int, string> Holes { get; } = holes;
    /// <summary>The instruction that a translated line was made from; null for a line of the file.</summary>
    public TextSpan? Origin { get; } = origin;

    /// <summary>The place in the file of some characters of the line.</summary>
    /// <param name="at">Where they begin in the line.</param><param name="length">How many there are.</param>
    /// <returns>Exactly those characters, or the whole instruction that a translated line was made from.</returns>
    public TextSpan Place(int at, int length) => Origin ?? new TextSpan(Start + at, length);
}
