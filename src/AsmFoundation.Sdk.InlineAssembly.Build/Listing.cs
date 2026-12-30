using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>An assembler's source, and for each of its lines the instruction in C# that it was made from.</summary>
/// <remarks>
/// Both assemblers have an own way to say "the next line is number 7 of that file". It knows no columns, and a line of C# can hold many
/// instructions. So they get the source as it is, and their messages are looked up here: they stand at the instruction then, and
/// say what it had become, with registers in the places of C#'s variables.
/// </remarks>
internal sealed class Listing
{
    /// <summary>The source.</summary>
    private readonly StringBuilder _text = new();
    /// <summary>The lines that come from a text, by their numbers, counted from 1.</summary>
    private readonly Dictionary<int, (AsmText Text, TextSpan Place, string Line)> _origins = [];
    /// <summary>How many lines there are.</summary>
    private int _count;

    /// <summary>Adds lines that the package needs around the texts.</summary>
    /// <param name="lines">One line or more, each with its end.</param>
    /// <returns>The listing itself.</returns>
    public Listing Add(string lines)
    {
        _text.Append(lines);
        _count += lines.AsSpan().Count('\n');
        return this;
    }

    /// <summary>Adds the lines of a text.</summary>
    /// <param name="text">The text, or a translation of it.</param>
    /// <param name="lines">Its lines, each with the place in the file that it was made from.</param>
    public void Add(AsmText text, IEnumerable<(TextSpan Place, string Line)> lines)
    {
        foreach ((TextSpan place, string line) in lines)
        {
            _origins[_count + 1] = (text, place, line);
            Add(line + "\n");
        }
    }

    /// <summary>What a message about a line is about.</summary>
    /// <param name="number">The line's number, as the assembler counts them.</param>
    /// <returns>The place in the C# file in MSBuild's form, the instruction as the assembler got it, and the system that it was translated for, empty when nobody has translated it; null for a line that the package has added.</returns>
    public (string Place, string Line, string System)? Origin(int number)
    {
        if (!_origins.TryGetValue(number, out (AsmText Text, TextSpan Place, string Line) origin)) return null;
        FileLinePositionSpan place = origin.Text.Value.SyntaxTree.GetMappedLineSpan(origin.Place);
        // The instruction alone: whoever has written the comment knows it, and a label has got another name here.
        int comment = AsmText.Find(origin.Line, 0, origin.Text.X64 ? ";" : "//");
        string line = Regex.Replace(comment < 0 ? origin.Line : origin.Line[..comment], @"^\s*[\w.$]+\s*:", "").Trim();
        return ($"{place.Path}({place.StartLinePosition.Line + 1},{place.StartLinePosition.Character + 1},{place.EndLinePosition.Line + 1},{place.EndLinePosition.Character + 1})",
            line, origin.Text.Original is null ? "" : AsmSpelling.Place(origin.Text.System));
    }

    /// <summary>The source.</summary><returns>All lines.</returns>
    public override string ToString() => _text.ToString();
}
