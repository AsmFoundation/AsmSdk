using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>One change on the way from a file to its copy.</summary>
/// <param name="Start">Where it begins in the file.</param>
/// <param name="Length">How many characters go; 0 where something is only added.</param>
/// <param name="Text">What comes in their place, on one line.</param>
/// <param name="Shown">
/// For generated statements, which get lines of their own: the part of the file that a debugger shows for them. An empty one is for statements that no debugger shall
/// stop at. Other analyzers are silent there. Null for what could have been written by hand and goes into the middle of the line. It is best as long as what goes.
/// </param>
internal readonly record struct Edit(int Start, int Length, string Text, TextSpan? Shown = null)
{
    /// <summary>Behind the last character that goes.</summary>
    public int End => Start + Length;
}

/// <summary>Writes the copy of one C# file: other C# in the place of its texts, and everything else where it was.</summary>
/// <remarks>
/// The compiler, the debugger, stack traces and all other analyzers see the copy, and whatever they say about it has to be true of the file. So each token of the
/// user's keeps its line and its column, which <c>#line</c> puts right wherever something longer has come in between, and the lines with generated C# are silent.
/// <para>
/// A line that a text shares with other code is parted, and analyzers of a line's layout would complain about the parts. So all of such a line is silent, but
/// for the compiler's own warnings, which know nothing of layout.
/// </para>
/// <para>
/// A text is one step to a debugger and one line to a tool that measures test coverage. Both get to see a statement that does nothing, and the statements behind it, which do
/// the work, are hidden from them. That is more than looks: such a tool writes a call in front of every statement that it sees, and between a text's own call and its room
/// there can be none. The price is that analyzers are silent about the very beginning of such a file: where something is hidden, C# takes what stands in front of the
/// first <c>#line</c> for hidden as well. A missing header is said in the editor only.
/// </para>
/// </remarks>
internal sealed class Copy
{
    /// <summary>The largest number that a <c>#line</c> takes for the characters in front of the first one that it places. All of a shorter line then stands for the whole text.</summary>
    private const int Everything = 0x10000;

    /// <summary>The name of SHA-256 in <c>#pragma checksum</c>, which is what the compiler itself uses.</summary>
    private const string Sha256 = "{8829d00f-11b8-4213-878b-770e8597ac16}";

    /// <summary>The names of the compiler's own warnings. Asked for only where a line is shared.</summary>
    private static readonly Lazy<IReadOnlyCollection<string>> s_compiler = new(Compiler);
    /// <summary>What is known about each file, for as long as somebody has the file.</summary>
    private static readonly ConditionalWeakTable<SyntaxTree, Source> s_sources = [];

    /// <summary>What stays the same about a file, whatever is written for it.</summary>
    /// <remarks>Each of these goes through the whole file, and <see cref="Hole"/> is called for every value in braces: without this, a file with twice as many texts took four times as long.</remarks>
    private sealed class Source
    {
        /// <summary>Goes through a file, three times.</summary><param name="tree">The file.</param>
        public Source(SyntaxTree tree)
        {
            Root = tree.GetRoot();
            Text = Root.ToFullString();
            int first = Text.IndexOf('\n');
            Break = first > 0 && Text[first - 1] == '\r' ? "\r\n" : "\n";
            Directives = [.. Copy.Directives(Root)];
            Pragmas = [.. Directives.OfType<PragmaWarningDirectiveTriviaSyntax>().Where(d => d.IsActive)];
        }

        /// <summary>Its C#.</summary>
        public SyntaxNode Root { get; }
        /// <summary>Its characters.</summary>
        public string Text { get; }
        /// <summary>What ends a line in it: some analyzers want all lines to end alike.</summary>
        public string Break { get; }
        /// <summary>All of its directives, in the file's order.</summary>
        public DirectiveTriviaSyntax[] Directives { get; }
        /// <summary>What the file itself has switched off, in the file's order.</summary>
        public PragmaWarningDirectiveTriviaSyntax[] Pragmas { get; }
    }

    /// <summary>The file.</summary>
    private readonly SyntaxTree _tree;
    /// <summary>What is known about it.</summary>
    private readonly Source _source;
    /// <summary>What a line under an if begins with, beside the blanks of the if.</summary>
    private readonly string _step;
    /// <summary>The copy's folder, when the copy shall name files by the way from there. Null when it names them in full.</summary>
    private readonly string? _folder;
    /// <summary>The changes, in the file's order. Of two at the same place the one that only adds something comes first.</summary>
    private readonly List<Edit> _edits;
    /// <summary>The copy, as far as it is written.</summary>
    private readonly StringBuilder _copy = new();

    /// <summary>Puts the changes in order and adds those that a file needs because its copy lies in another folder and begins with other lines.</summary>
    /// <param name="tree">The file, with the path that the compiler shall name.</param>
    /// <param name="step">The blanks of one step of indentation.</param>
    /// <param name="edits">The changes. One that stands inside another one is dropped: what replaces the outer one has it already. Null when only a part is written, and no copy.</param>
    /// <param name="folder">The copy's folder, or null for full names.</param>
    private Copy(SyntaxTree tree, string step, IReadOnlyCollection<Edit>? edits, string? folder)
    {
        _tree = tree;
        _step = step;
        _folder = folder;
        _source = s_sources.GetValue(tree, static t => new Source(t));
        List<Edit> all = edits is null ? [] : [.. edits, .. _source.Directives.SelectMany(Moved), .. Head(_source.Text)];
        _edits = [.. all.Where(e => !all.Any(o => o != e && o.Start <= e.Start && e.End <= o.End && o.Length > e.Length && e.Length > 0)).Select(Placed).OrderBy(e => e.Start).ThenBy(e => e.Length)];
    }

    /// <summary>Writes a copy.</summary>
    /// <param name="tree">The file, with the path that the compiler shall name.</param>
    /// <param name="checksum">The SHA-256 of the file as it lies on the disk. A debugger compares it with the file that it finds, and warns when that is another one.</param>
    /// <param name="step">The blanks of one step of indentation, as the project wants them.</param>
    /// <param name="edits">The changes. What they bring in may still have marks in it.</param>
    /// <param name="folder">
    /// The folder where the copy will lie, when it shall name the file by the way from there and not in full. The compiler understands both. A program's debug information has a checksum of the
    /// copy, too, so a build is the same in every folder only without full names; but a log for other tools (ErrorLog) takes the names as they are.
    /// </param>
    /// <returns>The copy's C#.</returns>
    public static string Write(SyntaxTree tree, IEnumerable<byte> checksum, string step, IReadOnlyCollection<Edit> edits, string? folder)
    {
        var copy = new Copy(tree, step, edits, folder);
        copy._copy.Append($"#pragma checksum \"{copy.Named(tree.FilePath)}\" \"{Sha256}\" \"{Convert.ToHexString([.. checksum])}\"").Append(copy._source.Break).Append($"#line 1 \"{copy.Named(tree.FilePath)}\"").Append(copy._source.Break);
        int at = 0;
        foreach ((int from, int to) in copy.Shared())
        {
            copy.Part(at, from, false);
            bool silent = copy.Silence(from, true);
            copy.Line(from);
            copy.Part(from, to, true);
            if (silent) copy.Speak(to);
            copy.Line(to);
            at = to;
        }
        copy.Part(at, copy._source.Text.Length, false);
        return copy._copy.ToString();
    }

    /// <summary>Writes a hole's expression with its own place into the hidden statements that stand for its text.</summary>
    /// <remarks>So <c>[CallerLineNumber]</c> gives the right line in there, and when the compiler has something to say about the expression, it names the right place.</remarks>
    /// <param name="hole">The expression in the file.</param>
    /// <param name="written">The same for the copy, where other C# may stand for a value in it.</param>
    /// <param name="heard">Whether the compiler may warn about it. Each system has statements of its own with the same holes, and one warning is enough.</param>
    /// <param name="folder">The copy's folder, or null for full names, as in <see cref="Write"/>.</param>
    /// <returns>The expression with the lines around it. It begins and ends with a line break, so it cannot stand in a string.</returns>
    public static string Hole(ExpressionSyntax hole, string written, bool heard, string? folder)
    {
        var copy = new Copy(hole.SyntaxTree, "", null, folder);
        copy._copy.Append(copy._source.Break);
        // Everything is silent around it. The compiler may say again what the file lets it say.
        (bool off, IReadOnlyCollection<string> others) = copy.State(hole.SpanStart);
        string[] allowed = heard ? [.. s_compiler.Value.Where(code => others.Contains(code) == off)] : [];
        copy.Pragma(false, allowed);
        copy.See(hole.Span, false);
        copy._copy.Append(written).Append(copy._source.Break);
        if (allowed.Length > 0) copy.Pragma(true);
        copy.Hide(hole.SpanStart);
        return copy._copy.ToString();
    }

    // ------------------------------------------------------------------ what is changed beside the texts

    /// <summary>All directives of a file, also those that an #if has switched off.</summary>
    /// <param name="root">The file.</param><returns>The directives, in the file's order.</returns>
    private static IEnumerable<DirectiveTriviaSyntax> Directives(SyntaxNode root)
    {
        for (DirectiveTriviaSyntax? directive = root.GetFirstDirective(); directive is not null; directive = directive.GetNextDirective()) yield return directive;
    }

    /// <summary>The change of a directive that means something else in the copy: <c>#line default</c> would name the copy, and a relative path begins where the file lies.</summary>
    /// <param name="directive">Any directive.</param><returns>One change, or none.</returns>
    private IEnumerable<Edit> Moved(DirectiveTriviaSyntax directive)
    {
        if (!directive.IsActive) yield break;
        if (directive is LineDirectiveTriviaSyntax { Line.RawKind: (int)SyntaxKind.DefaultKeyword })
        {
            // The lines behind it count as the file's own again, so the next one is told its number.
            int next = _tree.GetLineSpan(directive.Span).StartLinePosition.Line + 2;
            yield return new Edit(directive.SpanStart, directive.EndOfDirectiveToken.SpanStart - directive.SpanStart, $"#line {next} \"{Named(_tree.FilePath)}\"");
        }
        SyntaxToken file = directive switch { LineDirectiveTriviaSyntax line => line.File, LineSpanDirectiveTriviaSyntax span => span.File, PragmaChecksumDirectiveTriviaSyntax sum => sum.File, _ => default };
        if (file.ValueText is { Length: > 0 } path && !Path.IsPathRooted(path)) yield return new Edit(file.SpanStart, file.Span.Length, $"\"{Named(path)}\"");
    }

    /// <summary>The name of a file for a copy that lies elsewhere.</summary>
    /// <param name="path">The file itself, or a path that one of its directives names: without a beginning of its own that begins where the file lies.</param>
    /// <returns>The full path, or the way from the copy's folder. What a directive names in full stays as it is.</returns>
    private string Named(string path)
    {
        if (path.Length == 0 || (Path.IsPathRooted(path) && path != _tree.FilePath)) return path;
        string full = Path.GetFullPath(path, Path.GetDirectoryName(_tree.FilePath)!);
        return _folder is null ? full : Path.GetRelativePath(_folder, full);
    }

    /// <summary>Empties the lines that may stand only at the very beginning of a program of one file: #! for Unix and #: for dotnet run. A copy begins with other lines.</summary>
    /// <param name="text">The file.</param><returns>One change for each of those lines.</returns>
    private static IEnumerable<Edit> Head(string text) => Regex.Match(text, @"\A(?:[ \t]*(?://[^\n]*|\#[!:][^\n]*)?\r?\n)+") is { Success: true } head
        ? Regex.Matches(head.Value, @"(?m)^[ \t]*\#[!:][^\r\n]*").Select(m => new Edit(m.Index, m.Length, "")) : [];

    /// <summary>Moves something that is only added behind the last thing on a line to the beginning of the next one: then the line that it stands behind stays whole.</summary>
    /// <param name="edit">Any change.</param><returns>The same one, or the moved one.</returns>
    private Edit Placed(Edit edit) => edit.Length == 0 && Behind(edit.Start) >= 0 && Next(edit.Start) is var next && next < _source.Text.Length ? edit with { Start = next } : edit;

    // ------------------------------------------------------------------ lines

    /// <summary>Where a place's line begins.</summary><param name="position">A place.</param><returns>Behind the line break in front of it.</returns>
    private int Start(int position) => position == 0 ? 0 : _source.Text.LastIndexOf('\n', position - 1) + 1;

    /// <summary>Where the next line begins.</summary><param name="position">A place.</param><returns>Behind the next line break, or the file's end.</returns>
    private int Next(int position) => _source.Text.IndexOf('\n', position) is >= 0 and int end ? end + 1 : _source.Text.Length;

    /// <summary>The blanks at the beginning of a place's line.</summary><param name="position">A place.</param><returns>Spaces and tabs.</returns>
    private string Indent(int position)
    {
        int from = Start(position), to = from;
        while (to < _source.Text.Length && _source.Text[to] is ' ' or '\t') to++;
        return _source.Text[from..to];
    }

    /// <summary>How much remark stands behind a place, when nothing else follows on its line.</summary>
    /// <param name="position">A place between two tokens.</param>
    /// <returns>The remark's length with the blanks around it, 0 when there is only the line's end, and -1 when there is C# behind the place, or a remark that goes on in the next line.</returns>
    private int Behind(int position)
    {
        string rest = _source.Text[position..Next(position)], bare = rest.Trim();
        return bare.Length == 0 ? 0 : bare.StartsWith("//", StringComparison.Ordinal) || (bare.StartsWith("/*", StringComparison.Ordinal) && bare.IndexOf("*/", 2, StringComparison.Ordinal) == bare.Length - 2) ? rest.TrimEnd().Length : -1;
    }

    /// <summary>The outermost string with holes around a place. Between its quotes C# takes no directive, not even in a hole.</summary>
    /// <param name="position">A place.</param><returns>The string, or null.</returns>
    private InterpolatedStringExpressionSyntax? Holes(int position) => _source.Root.FindToken(Math.Min(position, Math.Max(0, _source.Root.FullSpan.End - 1))).Parent?.AncestorsAndSelf().OfType<InterpolatedStringExpressionSyntax>().LastOrDefault(s => s.SpanStart < position && position < s.Span.End);

    /// <summary>Whether a line begins in the middle of something, so that no directive can stand in front of it.</summary>
    /// <param name="line">The line's beginning.</param><returns>True inside of a string or a remark that began further up.</returns>
    private bool Inside(int line)
    {
        SyntaxToken token = _source.Root.FindToken(line);
        SyntaxTrivia trivia = _source.Root.FindTrivia(line);
        return (token.SpanStart < line && line < token.Span.End) || Holes(line) is not null || (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) && trivia.SpanStart < line && line < trivia.Span.End);
    }

    /// <summary>Whether a change stands on its line, or its lines, with nothing beside it but a remark.</summary>
    /// <param name="edit">The change.</param><returns>True also for something that is added in front of a line.</returns>
    private bool Alone(Edit edit) => _source.Text.AsSpan(Start(edit.Start)..edit.Start).IsWhiteSpace() && (edit.Length == 0 ? edit.Start == Start(edit.Start) : Behind(edit.End) >= 0);

    /// <summary>Where the file has to begin a new line behind a change in the middle of one, so that C# can be told the column of what follows.</summary>
    /// <param name="edit">The change.</param>
    /// <returns>Behind the change, or behind the string around it, in which there can be no such line. -1 where nothing has moved, and where only brackets follow, whose column nobody is ever told.</returns>
    private int Breaks(Edit edit)
    {
        ReadOnlySpan<char> gone = _source.Text.AsSpan(edit.Start, edit.Length);
        bool lines = gone.Contains('\n');
        if ((!lines && gone.Length == edit.Text.Length) || _source.Root.FindTrivia(edit.Start).IsDirective) return -1;
        int end = edit.End;
        if (Holes(edit.Start) is { } holes)
        {
            // Inside of a string empty lines keep the lines right, and blanks the columns of a last line that has nothing longer in it.
            end = holes.Span.End;
            if (Next(edit.End) < end) return -1;
        }
        else if (lines) return end;
        return _source.Text[end..Next(end)].Any(char.IsLetterOrDigit) ? end : -1;
    }

    /// <summary>The lines that a text shares with other C#. They are silent as a whole, because the text's own line comes in between.</summary>
    /// <returns>From the beginning of a line to the beginning of another one, in the file's order. No two of them touch the same line.</returns>
    private List<(int From, int To)> Shared()
    {
        var shared = new List<(int From, int To)>();
        foreach (Edit edit in _edits.Where(e => e.Shown is null ? Breaks(e) >= 0 : Holes(e.Start) is not null || !Alone(e)))
        {
            int from = Start(edit.Start), to = Next(edit.End);
            while (from > 0 && Inside(from)) from = Start(from - 1);
            while (to < _source.Text.Length && Inside(to)) to = Next(to);
            if (shared.Count > 0 && from < shared[^1].To) shared[^1] = (Math.Min(from, shared[^1].From), Math.Max(to, shared[^1].To));
            else shared.Add((from, to));
        }
        return shared;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>Copies a part of the file with its changes.</summary>
    /// <param name="from">Its beginning.</param><param name="to">Its end.</param><param name="silent">Whether the analyzers are silent in all of it already.</param>
    private void Part(int from, int to, bool silent)
    {
        // Behind something that has moved the rest of its line C# has to be told the place again.
        int at = from, moved = -1;
        foreach (Edit edit in _edits.Where(e => e.Start >= from && (e.Start < to || to == _source.Text.Length)))
        {
            Plain(edit.Start);
            if (edit.Shown is { } shown && Holes(edit.Start) is null) at = Own(edit, shown, silent);
            else
            {
                Put(edit);
                at = edit.End;
                if (Breaks(edit) is >= 0 and int next) moved = next;
            }
        }
        Plain(to);

        // Copies the file up to a place as it is.
        void Plain(int end)
        {
            if (moved >= 0 && moved <= end)
            {
                _copy.Append(_source.Text, at, moved - at).Append(_source.Break);
                foreach (Edit edit in _edits.Where(e => e.End == moved && e.Length > 0)) Keep(edit);
                at = Resume(moved, Indent(moved));
                moved = -1;
            }
            _copy.Append(_source.Text, at, end - at);
            at = end;
        }
    }

    /// <summary>Puts something in the place of what goes, in the middle of the line.</summary>
    /// <param name="edit">The change.</param>
    private void Put(Edit edit)
    {
        _copy.Append(edit.Text);
        // Inside of a string only empty lines and blanks can put things right.
        int lines = Holes(edit.Start) is null ? 0 : _source.Text.AsSpan(edit.Start, edit.Length).Count('\n');
        if (lines > 0) _copy.Insert(_copy.Length, _source.Break, lines).Append(' ', edit.End - Start(edit.End));
    }

    /// <summary>Puts statements in the place of what goes, on lines of their own.</summary>
    /// <param name="edit">The change.</param><param name="shown">What a debugger shows for it; nothing when it is empty.</param><param name="silent">Whether the analyzers are silent here already.</param>
    /// <returns>Where the file goes on.</returns>
    private int Own(Edit edit, TextSpan shown, bool silent)
    {
        // What stands in front of it stays on its line, without the blanks between the two.
        int length = _copy.Length;
        while (length > 0 && _copy[length - 1] is ' ' or '\t') length--;
        _copy.Length = length;
        if (length > 0 && _copy[length - 1] != '\n') _copy.Append(_source.Break);
        bool ours = !silent && Silence(edit.Start, false);
        string blanks = Under(edit) is { } head ? Indent(head.SpanStart) + _step : Indent(edit.Start);
        // Only one of the lines is seen, and not the brace either, because a debug build stops at every brace that it sees. What stands in the place of a statement does not begin with
        // one: there are analyzers that want braces under every if, and nobody has written any here.
        Hide(edit.Start);
        _copy.Append(blanks);
        if (!shown.IsEmpty)
        {
            _copy.Append(edit.Text[0] == '{' ? "{" : "unsafe {").Append(_source.Break);
            See(shown, true);
            _copy.Append(blanks).Append("_ = global::AsmFoundation.Generated.AsmImage.Nothing;").Append(_source.Break);
            Hide(shown.Start);
            _copy.Append(blanks);
        }
        // A remark behind the text goes with it: on a line of its own it would be another remark.
        int remark = edit.Length == 0 ? 0 : Math.Max(0, Behind(edit.End));
        _copy.Append(edit.Text).Append(shown.IsEmpty ? "" : " }").Append(_source.Text, edit.End, remark).Append(_source.Break);
        Keep(edit);
        if (ours) Speak(edit.End);
        return Resume(edit.End, Indent(edit.Start));
    }

    /// <summary>What a statement belongs to when both stand on the same line, as in <c>if (a) asm = "...";</c>. On a line of its own the statement goes one step to the right.</summary>
    /// <remarks>There are analyzers that take the blanks at their word: with too few of them they say that the next line looks as if it belonged to the if.</remarks>
    /// <param name="edit">A change on a line of its own.</param>
    /// <returns>The if, the loop, the case, or the braces; null for a statement that keeps its line's blanks.</returns>
    private SyntaxNode? Under(Edit edit)
    {
        int line = Start(edit.Start);
        if (_source.Text.AsSpan(line..edit.Start).IsWhiteSpace()) return null;
        SyntaxNode? parent = _source.Root.FindToken(edit.Start).Parent?.AncestorsAndSelf().OfType<StatementSyntax>().FirstOrDefault(s => s.SpanStart == edit.Start && edit.Length > 0)?.Parent;
        return parent is null or GlobalStatementSyntax || (parent is BlockSyntax or SwitchSectionSyntax && parent.SpanStart < line) ? null : parent;
    }

    /// <summary>Writes the directives that stood between the words of what goes: <c>asm =</c> and its text may have an #if between them.</summary>
    /// <param name="edit">The change.</param>
    private void Keep(Edit edit)
    {
        if (!_source.Text.AsSpan(edit.Start, edit.Length).Contains('#')) return;
        foreach (DirectiveTriviaSyntax directive in _source.Directives.Where(d => d.SpanStart >= edit.Start && d.SpanStart < edit.End && d is not (LineDirectiveTriviaSyntax or LineSpanDirectiveTriviaSyntax)))
            _copy.Append(directive.ToString().TrimEnd()).Append(_source.Break);
    }

    /// <summary>Goes on with the file behind something that has moved it, and says which place of the file that is.</summary>
    /// <param name="position">Behind what has gone.</param><param name="indent">The blanks in front of what follows on the same line.</param>
    /// <returns>Where the file goes on.</returns>
    private int Resume(int position, string indent)
    {
        bool begins = position == Start(position);
        if (begins || Behind(position) >= 0)
        {
            int line = begins ? position : Next(position);
            Line(line);
            return line;
        }
        while (_source.Text[position] is ' ' or '\t') position++;
        FileLinePositionSpan place = _tree.GetMappedLineSpan(new TextSpan(position, 0));
        (int row, int column) = (place.StartLinePosition.Line + 1, place.StartLinePosition.Character + 1);
        // It has a line of its own now, so C# is told where the first of its characters belongs.
        _copy.Append(Unseen(position) ? "#line hidden" : $"#line ({row}, {column}) - ({row}, {column}) {(indent.Length > 0 ? $"{indent.Length} " : "")}\"{Named(place.Path)}\"").Append(_source.Break).Append(indent);
        return position;
    }

    /// <summary>Says which line of the file comes next.</summary>
    /// <param name="line">Its beginning.</param>
    private void Line(int line)
    {
        if (line >= _source.Text.Length) return;
        // The longer form of the directive counts for one line only, and only the file's own one knows what it says about that line's beginning.
        if (line > 0 && _source.Root.FindTrivia(line - 1).GetStructure() is LineSpanDirectiveTriviaSyntax { IsActive: true } span)
        {
            _copy.Append(_source.Text, span.SpanStart, span.File.SpanStart - span.SpanStart).Append($"\"{Named(span.File.ValueText)}\"").Append(_source.Break);
            return;
        }
        FileLinePositionSpan place = _tree.GetMappedLineSpan(new TextSpan(line, 0));
        _copy.Append(Unseen(line) ? "#line hidden" : $"#line {place.StartLinePosition.Line + 1} \"{Named(place.Path)}\"").Append(_source.Break);
    }

    /// <summary>Says which part of the file the next line stands for.</summary>
    /// <param name="shown">The part.</param>
    /// <param name="all">Whether each character of the line stands for all of it. Otherwise the line's first character is the part's first one, and so on.</param>
    private void See(TextSpan shown, bool all)
    {
        FileLinePositionSpan place = _tree.GetMappedLineSpan(shown);
        LinePosition first = place.StartLinePosition, last = place.EndLinePosition;
        if (Unseen(shown.Start)) _copy.Append("#line hidden").Append(_source.Break);
        // The file's own #line may stand between its ends. Then only its beginning is known.
        else if (last < first || Math.Max(first.Character, last.Character) >= Everything) Line(shown.Start);
        // C# counts from 1 here, and the last character is the last one that belongs to it.
        else _copy.Append($"#line ({first.Line + 1}, {first.Character + 1}) - ({last.Line + 1}, {Math.Max(last.Character, 1)}) {(all ? $"{Everything} " : "")}\"{Named(place.Path)}\"").Append(_source.Break);
    }

    /// <summary>Hides the lines that follow from debuggers.</summary>
    /// <param name="position">What the compiler shall name all the same when it finds a mistake there. Without that it would be a line of the copy.</param>
    private void Hide(int position)
    {
        FileLinePositionSpan place = _tree.GetMappedLineSpan(new TextSpan(position, 0));
        // The line that this names is the one behind it, and there stands the next directive. From there C# goes on counting.
        if (!Unseen(position)) _copy.Append($"#line {Math.Max(1, place.StartLinePosition.Line)} \"{Named(place.Path)}\"").Append(_source.Break);
        _copy.Append("#line hidden").Append(_source.Break);
    }

    /// <summary>Whether the file itself hides a place from debuggers.</summary><param name="position">The place.</param><returns>True behind its #line hidden.</returns>
    private bool Unseen(int position) => _tree.GetLineVisibility(position) == LineVisibility.Hidden;

    // ------------------------------------------------------------------ silence

    /// <summary>Makes the analyzers silent.</summary>
    /// <param name="position">The place in the file.</param>
    /// <param name="shared">Whether the user's own C# is on the lines that follow, so that the compiler's warnings must go on.</param>
    /// <returns>False when the file itself has made all of them silent already.</returns>
    private bool Silence(int position, bool shared)
    {
        (bool off, IReadOnlyCollection<string> others) = State(position);
        if (off && others.Count == 0) return false;
        Pragma(true);
        if (!shared) return true;
        // The compiler goes on with what it was allowed to say.
        if (!off) Pragma(false, s_compiler.Value);
        Pragma(!off, off ? [.. others.Intersect(s_compiler.Value)] : others);
        return true;
    }

    /// <summary>Lets the analyzers speak again about what the file lets them speak about.</summary><param name="position">The place in the file where it goes on.</param>
    private void Speak(int position)
    {
        (bool off, IReadOnlyCollection<string> others) = State(position);
        Pragma(off);
        Pragma(!off, others);
    }

    /// <summary>Switches rules off or on.</summary><param name="off">Whether they get silent.</param><param name="codes">Their names; nothing happens without any. Null for all rules that there are.</param>
    private void Pragma(bool off, IReadOnlyCollection<string>? codes = null)
    {
        if (codes?.Count != 0) _copy.Append($"#pragma warning {(off ? "disable" : "restore")}{(codes is null ? "" : " ")}").AppendJoin(", ", codes ?? []).Append(_source.Break);
    }

    /// <summary>What the file's own pragmas have switched off at a place.</summary>
    /// <param name="position">The place.</param>
    /// <returns>Whether that is everything, and the names of the rules for which the opposite is true, in the file's order.</returns>
    private (bool Off, IReadOnlyCollection<string> Others) State(int position)
    {
        bool all = false;
        var others = new List<string>();
        foreach (PragmaWarningDirectiveTriviaSyntax pragma in _source.Pragmas.TakeWhile(p => p.SpanStart < position))
        {
            bool off = pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword);
            // Without a list it is about everything, and whatever was said about single rules is void.
            if (pragma.ErrorCodes.Count == 0) (all, others) = (off, []);
            foreach (string code in pragma.ErrorCodes.Select(Name))
            {
                others.Remove(code);
                if (off != all) others.Add(code);
            }
        }
        return (all, others);

        // The compiler's own warnings may be called by their number alone.
        static string Name(ExpressionSyntax code) => int.TryParse(code.ToString(), out int number) ? $"CS{number:0000}" : code.ToString();
    }

    /// <summary>Asks the compiler which warnings it has.</summary>
    /// <remarks>
    /// Roslyn has a list of them for editors that is not public. Should it have moved one day, then the compiler is silent on shared lines, too: that is no reason to stop a
    /// build, and a test of this package notices it.
    /// </remarks>
    /// <returns>The names in their order; none when nobody knows.</returns>
    private static IReadOnlyCollection<string> Compiler()
    {
        Type? list = typeof(CSharpCompilation).Assembly.GetType("Microsoft.CodeAnalysis.Diagnostics.CSharp.CSharpCompilerDiagnosticAnalyzer");
        return list is null || Activator.CreateInstance(list, nonPublic: true) is not DiagnosticAnalyzer compiler ? []
            : [.. compiler.SupportedDiagnostics.Where(d => d.DefaultSeverity != DiagnosticSeverity.Error).Select(d => d.Id).Distinct().Order(StringComparer.Ordinal)];
    }
}
