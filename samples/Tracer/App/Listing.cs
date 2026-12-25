using System.Globalization;
using System.Text.RegularExpressions;

namespace Samples.Tracing;

/// <summary>NASM's listing, read back: it leads from a byte of machine code to the line of the source that made it.</summary>
/// <remarks>
/// NASM writes one with <c>-l file</c>. Only the code section is read, and a macro's instructions belong to the
/// line that calls the macro, because that is the line a person would change.
/// </remarks>
public sealed partial class Listing
{
    /// <summary>The source line of each code offset that starts an instruction.</summary>
    private readonly Dictionary<int, int> _lines = [];

    /// <summary>The source's own text, by line number; macro expansions are left out.</summary>
    private readonly SortedDictionary<int, string> _text = [];

    /// <summary>The code offset at which the function starts.</summary>
    private readonly int _start;

    /// <summary>Reads a listing and finds one function in it.</summary>
    /// <param name="path">The listing file.</param>
    /// <param name="function">The function's name, as its <c>FUNCTION</c> line gives it.</param>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The listing has no code after a <c>FUNCTION</c> line of that name.</exception>
    public Listing(string path, string function)
    {
        int line = 0, start = -1;
        bool wanted = false;
        string named = ".text", current = ".text";
        foreach (string row in File.ReadLines(path))
        {
            // NASM's columns: the line number (0 to 6), the offset (7 to 15), the bytes, a macro level (36 on), the text (40 on).
            if (row.Length < 6 || !int.TryParse(row.AsSpan(0, 6), NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out int number)) continue;
            string text = row.Length > 40 ? row[40..] : "";
            if (row.Length < 37 || row[36] != '<')
            {
                line = number;
                _text[line] = text;
                if (Function().Match(text) is { Success: true } f) wanted = f.Groups[1].Value == function;
            }

            // A "section" line names the section that __SECT__ returns to; the bracket form is a detour.
            if (Section().Match(text) is { Success: true } s) named = current = s.Groups[1].Value;
            else if (Detour().Match(text) is { Success: true } d) current = d.Groups[1].Value;
            else if (text.Trim() == "__SECT__") current = named;

            if (current != ".text" || row.Length < 16 || !int.TryParse(row.AsSpan(7, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int offset)) continue;
            _lines.TryAdd(offset, line);
            if (wanted && start < 0) start = offset;
        }

        _start = start >= 0 ? start : throw new InvalidDataException($"{path} holds no code of a function named {function}");
    }

    /// <summary>The source line an instruction came from.</summary>
    /// <param name="offset">The instruction's distance from the start of the function.</param>
    /// <returns>The line number, or 0 for an address outside this source.</returns>
    public int LineOf(int offset) => _lines.GetValueOrDefault(_start + offset);

    /// <summary>A line of the source as it stands, with its comment.</summary>
    /// <param name="line">The line number.</param>
    /// <returns>The text, empty when there is no such line.</returns>
    public string Line(int line) => _text.GetValueOrDefault(line, "");

    /// <summary>A line of the source without its comment and its indentation.</summary>
    /// <param name="line">The line number.</param>
    /// <returns>The code on that line, empty when there is none.</returns>
    public string Code(int line) => Regex.Replace(Line(line).Split(';')[0].Trim(), @"\s+", " ");

    /// <summary>What the paragraph around a line is about: the comment on its first line.</summary>
    /// <param name="line">The line number.</param>
    /// <returns>The comment, empty when the paragraph's first line has none.</returns>
    public string Paragraph(int line)
    {
        while (Line(line - 1).Trim().Length > 0) line--;
        return Line(line).Split(';', 2) is [_, var comment] ? comment.Trim() : "";
    }

    /// <summary>A line that starts a function.</summary>
    [GeneratedRegex(@"^\s*(?:LOCAL_|HIDDEN_)?FUNCTION\s+(\w+)")]
    private static partial Regex Function();

    /// <summary>A line that names the section for what follows.</summary>
    [GeneratedRegex(@"^\s*section\s+(\S+)")]
    private static partial Regex Section();

    /// <summary>A line that leaves the named section for a moment.</summary>
    [GeneratedRegex(@"^\s*\[section\s+([^\s\]]+)")]
    private static partial Regex Detour();
}
