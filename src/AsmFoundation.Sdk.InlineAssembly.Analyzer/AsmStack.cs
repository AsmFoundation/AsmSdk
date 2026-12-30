using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>How much of the stack a text uses itself, which decides where its surroundings may keep something meanwhile.</summary>
public enum AsmStackUse
{
    /// <summary>Nothing. On Linux and macOS even the 128 bytes below the stack pointer stay as they are.</summary>
    None,
    /// <summary>Only what lies below the stack pointer: push, pop, and calls of the text's own subroutines.</summary>
    Below,
    /// <summary>It calls a function, which may write above the stack pointer on Windows, or it names the stack pointer, or nobody can tell.</summary>
    Anything,
}

/// <summary>Where a text leaves the stack in another place than it found it.</summary>
public enum AsmShiftKind
{
    /// <summary>At a ret that ends the C# method, or at a jump to a function that does.</summary>
    Return,
    /// <summary>At the ret of a subroutine inside the text, which takes something else for its return address.</summary>
    Subroutine,
    /// <summary>At the end of the text, where C# goes on.</summary>
    End,
    /// <summary>Behind an instruction that takes more than the text has put there: what lies above belongs to the C# function.</summary>
    Taken,
}

/// <summary>One place where the stack does not come out even.</summary>
/// <param name="word">The word to mark.</param>
/// <param name="bytes">How many bytes lower the stack is than at the beginning; negative when it is higher.</param>
/// <param name="kind">What the place is.</param>
public readonly struct AsmShift(AsmWord word, int bytes, AsmShiftKind kind)
{
    /// <summary>The word to mark: the ret, or the last instruction that has moved the stack.</summary>
    public AsmWord Word { get; } = word;
    /// <summary>How many bytes lower the stack is than at the beginning of the text or of the subroutine; negative when it is higher.</summary>
    public int Bytes { get; } = bytes;
    /// <summary>What the place is.</summary>
    public AsmShiftKind Kind { get; } = kind;
}

/// <summary>Follows a text along all of its ways and notes what it does to the stack.</summary>
/// <remarks>
/// While a text runs, the stack is the C# function's own: the stack pointer has the value that it has in the C# around
/// the block. Two things follow from that. A text that does not put the pointer back would take C#'s variables away from
/// under it, so every way through the text is followed and its pushes and pops are counted. And there is no return
/// address at the pointer that a ret could take, so a ret that ends the C# method becomes a jump to the end of the text,
/// while a ret of a subroutine inside the text stays what it is. Which one is which shows only along the ways.
/// Where the count is not certain (a macro, a loop that pushes) nothing is claimed.
/// </remarks>
public sealed class AsmStack
{
    /// <summary>How far down a text may go at once on a system that it was not written for, in bytes.</summary>
    /// <remarks>Windows gives a thread its stack page by page, and only to somebody who touches the next one. Whoever goes further down at once meets memory that is not there. Linux does not care, so a text for Linux does nothing about it.</remarks>
    internal const int Page = 4096;
    /// <summary>What the translators say about a text that goes further.</summary>
    internal const string TooDeep = "it takes more than 4096 bytes of the stack at once, and there may be no memory yet so far down. C# has stackalloc for that";

    /// <summary>x64: the stack pointer moved by a number that stands in the text.</summary>
    private static readonly Regex s_x64Move = new(@"^(?<verb>sub|add)\s+rsp\s*,\s*(?<number>0x[0-9a-f]+|\d+)\s*$|^lea\s+rsp\s*,\s*\[\s*rsp\s*(?<sign>[+-])\s*(?<number>0x[0-9a-f]+|\d+)\s*\]\s*$", RegexOptions.IgnoreCase);
    /// <summary>ARM64: the same, and the two addresses that move the pointer along: [sp, #-16]! and [sp], #16.</summary>
    private static readonly Regex s_arm64Move = new(@"^(?<verb>sub|add)\s+sp\s*,\s*sp\s*,\s*#?(?<number>0x[0-9a-f]+|\d+)\s*$|\[\s*sp\s*(?:,\s*#?(?<sign>-)?(?<number>0x[0-9a-f]+|\d+)\s*\]!|\]\s*,\s*#?(?<sign>-)?(?<number>0x[0-9a-f]+|\d+)\s*$)", RegexOptions.IgnoreCase);
    /// <summary>x64: an address below the stack pointer, in any instruction that goes there and does not only calculate it.</summary>
    private static readonly Regex s_below = new(@"^(?!lea\b).*\[\s*(?:rsp\b[^\]]*-|-\s*\w+\s*\+\s*rsp\b)", RegexOptions.IgnoreCase);
    /// <summary>x64: instructions that move the stack pointer by eight bytes without naming it.</summary>
    private static readonly Regex s_push = new("^push(fq?)?$"), s_pop = new("^pop(fq?)?$");
    /// <summary>x64: words that make a push or a pop two bytes wide, which nobody means but the CPU does.</summary>
    private static readonly Regex s_narrow = new("^(word|[abcd]x|[sd]i|[sb]p|r([89]|1[0-5])w)$", RegexOptions.IgnoreCase);
    /// <summary>Lines of the assembler's own language that only give something a name; macros are counted as unknown where they are used. All others can repeat or leave out lines, so that counting lines counts nothing.</summary>
    private static readonly Regex s_naming = new(@"^(%i?(x?define|assign|defstr|deftok)|%undef|%(strlen|substr|strcat)|%i?r?macro|%endm(acro)?|%uni?r?macro|\.req|\.unreq|=|\.equiv?|\.set|\.macro|\.endm(acro)?|\.purgem)$", RegexOptions.IgnoreCase);

    /// <summary>The text.</summary>
    private readonly AsmText _text;
    /// <summary>For each label the lines where it is defined: numbered labels may be there more than once, and so may NASM's with a dot.</summary>
    private readonly Dictionary<string, List<int>> _labels = [];
    /// <summary>The lines whose ret is reached from the text's beginning, and those whose ret is reached from a call of the text's own.</summary>
    private readonly HashSet<int> _ends = [], _backs = [];
    /// <summary>For each line that the text's own ways reach: how many bytes lower the stack is in front of it; null when that is not certain.</summary>
    private readonly Dictionary<int, int?> _levels = [];
    /// <summary>The lines that belong to a subroutine: what is on the stack there depends on who has called it.</summary>
    private readonly HashSet<int> _within = [];
    /// <summary>Lines where the C# method's own ways go on although only a subroutine leads there: it has dropped its return address.</summary>
    private readonly HashSet<int> _left = [];
    /// <summary>What does not come out even.</summary>
    private readonly List<AsmShift> _shifted = [];
    /// <summary>Calls with a stack pointer that is no multiple of 16, and how many bytes it is lower than C# left it.</summary>
    private readonly List<(AsmWord, int)> _crooked = [];
    /// <summary>Whether some subroutine takes its arguments off the stack when it returns: "ret 8". Which one, and how many bytes, is not followed.</summary>
    private readonly bool _takes;
    /// <summary>Whether some way goes where nobody can follow: to an address in a register or a table, or through a macro.</summary>
    private bool _lost;
    /// <summary>Whether the stack pointer was somewhere else on some way, or could have been.</summary>
    private bool _moved;

    /// <summary>How much of the stack the text uses.</summary>
    public AsmStackUse Use { get; }
    /// <summary>Whether the stack pointer is anywhere else than where C# has it, even for a single instruction, or nobody can tell.</summary>
    /// <remarks>
    /// While a text stands in the middle of .NET's code, .NET may stop the thread there and look for the C# function's return
    /// address by the stack pointer. The build step has to do something about that then. A call of a function alone moves nothing:
    /// the pointer is back before the text goes on.
    /// </remarks>
    public bool Moves { get; }
    /// <summary>Whether the text takes the address of an instruction of its own, other than to jump or to call there.</summary>
    /// <remarks>
    /// Then somebody else may run that code later, and with another stack than the C# function's. In the middle of .NET's code
    /// nobody could tell the two apart, so such a text stays a function in memory of its own. Addresses of data are harmless,
    /// and so are distances in a table.
    /// </remarks>
    public bool Handed => Taken is not null;
    /// <summary>The word that takes such an address, see <see cref="Handed"/>; null when nobody does.</summary>
    public AsmWord? Taken { get; }
    /// <summary>x64: the first instruction that reads or writes below the stack pointer; null when none does.</summary>
    /// <remarks>
    /// Linux and macOS leave 128 bytes there alone, whatever interrupts the thread. Windows promises nothing: a debugger, the handling of
    /// an exception and .NET itself may write there between two instructions.
    /// </remarks>
    public AsmWord? Below { get; }
    /// <summary>The first instruction behind which the stack is more than a <see cref="Page"/> lower than the text or the subroutine around it has found it; null when none is certain to do that.</summary>
    internal AsmWord? Deep { get; private set; }
    /// <summary>Whether some ret of the text does not end the C# method, but a subroutine, or code whose address the text only takes.</summary>
    public bool Mixed { get; }
    /// <summary>Places where the stack is not where it was at the beginning. The C# function would go on with somebody else's variables, or return to nowhere.</summary>
    /// <remarks>Only what is certain on every run that gets there.</remarks>
    public IReadOnlyList<AsmShift> Shifted => _shifted;
    /// <summary>Calls out of the text with a stack pointer that is no multiple of 16, and how many bytes it is lower than C# left it.</summary>
    /// <remarks>Every calling convention promises the multiple to the called function, which may crash without it, or not, depending on what it does.</remarks>
    public IReadOnlyList<(AsmWord Word, int Bytes)> Crooked => _crooked;
    /// <summary>Whether some way through the text goes where nobody can follow: to an address in a register or a table, or through a macro.</summary>
    internal bool Lost => _lost;
    /// <summary>In a text with subroutines: each ret of which nobody can tell whether it ends one of them or the C# method.</summary>
    public IReadOnlyList<AsmWord> Unclear { get; }

    /// <summary>Follows a text.</summary>
    /// <param name="text">The text, as soon as its words are known.</param>
    internal AsmStack(AsmText text)
    {
        _text = text;
        foreach (AsmWord label in text.Words.Where(w => w.Kind == AsmKind.Label && w.Operand < 0))
        {
            if (!_labels.TryGetValue(label.Text, out List<int>? places)) _labels[label.Text] = places = [];
            places.Add(label.Line);
        }

        AsmWord[] verbs = [.. text.Words.Where(w => w.Kind == AsmKind.Instruction)];
        AsmWord[] own = [.. verbs.Where(Calls).Where(w => Targets(w.Line).Any())];
        _takes = text.X64 && text.Words.Any(w => w.Operand >= 0 && text.Line(w.Line).Any(text.Returns));
        // A line in the assembler's own language may turn out to be a call, or to name the stack pointer.
        bool open = Enumerable.Range(0, text.Lines).Any(text.Own);
        Use = open || verbs.Any(w => (Calls(w) || text.LeavesFor(w)) && !Targets(w.Line).Any()) || text.Words.Any(w => w.Kind == AsmKind.Register && IsPointer(w)) || verbs.Any(w => w.Instruction is "enter" or "leave" or "syscall" or "int") ? AsmStackUse.Anything
            : own.Length > 0 || (text.X64 && verbs.Any(w => Regex.IsMatch(w.Instruction, "^(push|pop)"))) ? AsmStackUse.Below : AsmStackUse.None;

        // Repeated and left-out lines make every count wrong, wherever they stand.
        bool counts = Enumerable.Range(0, text.Lines).All(l => text.Order(l) is not { Length: > 0 } command || s_naming.IsMatch(command));
        // The subroutines first, because one that drops its return address shows where the text's own ways go on.
        foreach (int start in own.Where(w => !Falls(w)).SelectMany(w => Targets(w.Line)).Distinct().ToArray()) Walk([(start, counts ? 0 : null)], true);
        Walk([(0, counts ? 0 : null), .. _left.Select(line => (line, (int?)null))], false);

        // On x64 a call of the text's own subroutine leaves its return address there meanwhile.
        Moves = open || _lost || _moved || (text.X64 && own.Length > 0);

        // Two labels in one operand are a distance between them, which is a number like any other.
        Taken = text.Words.Where(w => w.Kind == AsmKind.Label && w.Operand >= 0 && w.Instruction.Length > 0 && !Calls(w) && !AsmEffects.Jumps(text.X64, w.Instruction)
            && text.Line(w.Line).Count(o => o.Kind == AsmKind.Label && o.Operand == w.Operand) == 1
            && Places(w.Text, w.Line).Any(IsCode)).Select(w => (AsmWord?)w).FirstOrDefault();
        Below = !text.X64 ? null : verbs.Where(w => s_below.IsMatch(text.From(w))).Select(w => (AsmWord?)w).FirstOrDefault();

        AsmWord[] returns = [.. text.Words.Where(w => text.Returns(w) || (w.Kind == AsmKind.Name && w.Text.Equals("ret", StringComparison.OrdinalIgnoreCase)))];
        // One that both kinds of ways reach counts, too: it would be wrong for one of them, whatever became of it.
        Mixed = returns.Any(w => !Ends(w.Line) || _backs.Contains(w.Line));
        // One that both kinds of ways reach, or none that can be followed, although there are ways that cannot.
        Unclear = !Mixed ? [] : [.. returns.Where(w => _ends.Contains(w.Line) ? _backs.Contains(w.Line) : !_backs.Contains(w.Line) && (_lost || text.Own(w.Line)))];
    }

    /// <summary>Whether a line's ret ends the C# method.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>
    /// False for the ret of a subroutine inside the text, which has a return address to take, and for one that no way through
    /// the text reaches: there the text only takes the address of the code, for somebody who calls it.
    /// </returns>
    public bool Ends(int line) => _ends.Contains(line) || (!_backs.Contains(line) && (_lost || _text.Own(line)));

    /// <summary>How many bytes lower the stack pointer is in front of a line than where C# has it.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>The bytes, 0 at the text's beginning; null inside a subroutine, and wherever nobody can tell.</returns>
    internal int? Level(int line) => !_within.Contains(line) && _levels.TryGetValue(line, out int? depth) ? depth : null;

    /// <summary>Whether an instruction calls something.</summary><param name="verb">The instruction.</param><returns>True for call and for bl and its variants.</returns>
    private bool Calls(AsmWord verb) => AsmEffects.Calls(_text.X64, verb.Instruction);

    /// <summary>Whether a call goes to the very next line: the old way to get the own address, and no subroutine at all.</summary>
    /// <param name="call">A call of a label.</param>
    /// <returns>True when nothing that runs stands between the call and the label.</returns>
    internal bool Falls(AsmWord call) => Targets(call.Line).Any(target => target > call.Line && Running(call.Line + 1) == Running(target));

    /// <summary>The next line that does something.</summary><param name="line">Where to begin.</param><returns>That line or a later one; the number of lines when there is none.</returns>
    private int Running(int line)
    {
        while (line < _text.Lines && (Verb(line).Text is null || _text.Definition(line))) line++;
        return line;
    }

    /// <summary>Whether a label stands in front of an instruction, and not in front of data.</summary>
    /// <param name="line">The label's line, counted from 0.</param>
    /// <returns>True for the end of the text as well, where C#'s own instructions go on.</returns>
    private bool IsCode(int line)
    {
        for (; line < _text.Lines; line++)
        {
            if (_text.Definition(line)) continue;
            if (Verb(line).Text is not null) return true;
            // Room up to a rounder address is neither.
            if (_text.Line(line).Any(w => w.Kind == AsmKind.Directive && !Regex.IsMatch(w.Text, @"^\.?(p2)?align\w?$", RegexOptions.IgnoreCase))) return false;
        }
        return true;
    }

    /// <summary>Whether a register is the stack pointer or a part of it.</summary><param name="word">A register.</param><returns>True for rsp, esp, sp, spl and wsp.</returns>
    private bool IsPointer(AsmWord word) => _text.Whole(word.Text) is "rsp" or "sp" or "wsp";

    /// <summary>Follows the ways from some lines on, and notes the ends that they reach.</summary>
    /// <param name="starts">The first lines, and how many bytes lower the stack is there; null when that cannot be counted.</param>
    /// <param name="subroutine">True for a place that the text calls itself: its ret has an address of its own to take.</param>
    private void Walk((int Line, int? Depth)[] starts, bool subroutine)
    {
        // How many bytes lower the stack is in front of each line; null where two ways disagree or nobody knows.
        var depths = new Dictionary<int, int?>();
        var open = new Stack<(int Line, int? Depth)>(starts);
        while (open.Count > 0)
        {
            (int line, int? depth) = open.Pop();
            if (depths.TryGetValue(line, out int? known))
            {
                if (known is null || known == depth) continue;
                // A loop that pushes, or a branch that does: from here on the count says nothing.
                depth = null;
            }
            depths[line] = depth;
            // The end of the text is a place like any other: several ways may lead to it.
            if (line >= _text.Lines) continue;

            AsmWord verb = Verb(line);
            if (verb.Text is null || _text.Definition(line)) { open.Push((line + 1, depth)); continue; }
            // A macro may do anything, and jump to every label that it is given.
            bool unknown = Unknown(verb), returns = _text.Returns(verb);
            int? after = After(line, verb, depth);
            var next = new List<int>();
            _lost |= unknown || (AsmEffects.Leaves(_text.X64, verb.Instruction) && !returns && !_text.LeavesFor(verb) && !Targets(line).Any());
            if (unknown || AsmEffects.Jumps(_text.X64, verb.Instruction)) next.AddRange(Targets(line));
            if (returns) (subroutine ? _backs : _ends).Add(line);
            else if (unknown || !(AsmEffects.Ends(_text.X64, verb.Instruction) || _text.Stops(verb) != 0)) next.Add(line + 1);

            // Below its beginning lies a subroutine's return address. Without that it can no longer return, and what follows belongs to the text's own ways.
            if (subroutine && after < 0) _left.UnionWith(next);
            // More was taken than was there: that is reported once, and what follows from it is no news.
            else foreach (int target in next) open.Push((target, after < 0 ? null : after));
        }

        _moved |= depths.Values.Any(d => d != 0);
        if (subroutine) _within.UnionWith(depths.Keys);
        else foreach (KeyValuePair<int, int?> depth in depths) _levels[depth.Key] = depth.Value;
        // Only now: a later way may have made a number uncertain that looked certain before.
        foreach ((int line, int bytes) in depths.Where(d => d.Value is not null).OrderBy(d => d.Key).Select(d => (d.Key, d.Value!.Value)))
        {
            if (line >= _text.Lines)
            {
                // A subroutine that runs off the end leaves the return address of its call there, too. ARM64 has that in a register.
                int left = bytes + (subroutine && _text.X64 ? 8 : 0);
                AsmWord moved = depths.Keys.Where(l => l < _text.Lines).OrderByDescending(l => l).Select(Verb).FirstOrDefault(v => v.Text is not null && !Unknown(v) && After(v.Line, v, 0) != 0);
                if (left != 0) _shifted.Add(new AsmShift(moved.Text is null ? Verb(Running(starts[0].Line)) : moved, left, AsmShiftKind.End));
                continue;
            }
            AsmWord verb = Verb(line);
            if (verb.Text is null || Unknown(verb) || _text.Definition(line)) continue;
            if (After(line, verb, bytes) > Page) Deep ??= verb;
            if (bytes != 0 && (_text.Returns(verb) || _text.LeavesFor(verb) || _text.Stops(verb) != 0)) _shifted.Add(new AsmShift(verb, bytes, subroutine && _text.Stops(verb) == 0 ? AsmShiftKind.Subroutine : AsmShiftKind.Return));
            else if (!subroutine && After(line, verb, bytes) is int now and < 0) _shifted.Add(new AsmShift(verb, now, AsmShiftKind.Taken));
            // How a subroutine was reached decides what it finds, so only the text's own beginning is certain.
            else if (!subroutine && Calls(verb) && !Targets(line).Any() && bytes % 16 != 0) _crooked.Add((verb, bytes));
        }
    }

    /// <summary>Whether nobody can tell what a line does: it uses a macro, or its instruction is put together by the assembler.</summary>
    /// <param name="verb">The line's word for what it does.</param><returns>True when the worst has to be expected.</returns>
    private bool Unknown(AsmWord verb) => verb.Kind != AsmKind.Instruction || _text.Defined.Contains(verb.Instruction);

    /// <summary>The word that a line does something with: its instruction behind all prefixes, or the name of a macro.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>The word; one without a text for a line that does nothing.</returns>
    internal AsmWord Verb(int line) => _text.Line(line).LastOrDefault(w => w.Operand < 0 && w.Kind is AsmKind.Instruction or AsmKind.UnknownInstruction || (w.Kind == AsmKind.Name && _text.Own(line)));

    /// <summary>The lines that a line's labels stand for.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>One line for each label that the instruction names; fewer when a label cannot be found for certain.</returns>
    internal IEnumerable<int> Targets(int line)
    {
        // Inside brackets a label is the place of data: "jmp [.table + rax*8]" goes where the table says, and that is not known here.
        foreach (AsmWord word in _text.Line(line).Where(w => w.Kind == AsmKind.Label && w.Operand >= 0 && !w.Address))
            if (Place(word.Text, line) is { } place) yield return place;
    }

    /// <summary>The line that a label stands for.</summary>
    /// <param name="label">Its name, as the text uses it.</param><param name="line">The line that uses it: numbered labels and those with a dot mean the nearest one.</param>
    /// <returns>The line, counted from 0; null when the label cannot be found for certain.</returns>
    internal int? Place(string label, int line) => Places(label, line) is { Count: 1 } places ? places[0] : null;

    /// <summary>The lines where the assembler finds a label.</summary>
    /// <param name="label">Its name, as the text uses it.</param><param name="line">The line that uses it.</param>
    /// <returns>One line; none when no such label is where the assembler looks for it; several when it is defined more than once, which the assembler refuses.</returns>
    private IReadOnlyList<int> Places(string label, int line)
    {
        bool numbered = char.IsDigit(label[0]);
        // The whole name of one of NASM's labels with a dot, "first.done", unless the text defines a label of just that name.
        int dot = _text.X64 && !_labels.ContainsKey(label) ? label.IndexOf('.') : -1;
        if (!_labels.TryGetValue(numbered ? label.Substring(0, label.Length - 1) : dot > 0 ? label.Substring(dot) : label, out List<int>? places)) return [];
        // 1b is the last 1 up to here, 1f the next one.
        if (numbered) return label[label.Length - 1] == 'b' ? [.. places.Where(p => p <= line).Skip(places.Count(p => p <= line) - 1)] : [.. places.Where(p => p > line).Take(1)];
        if (dot > 0) return _labels.TryGetValue(label.Substring(0, dot), out List<int>? parents) ? [.. places.Where(p => parents.Contains(Parent(p)))] : [];
        // NASM's names with a dot belong to the last name without one.
        return _text.X64 && label[0] == '.' ? [.. places.Where(p => Parent(p) == Parent(line))] : places;

        int Parent(int from) => _labels.Where(l => l.Key[0] != '.').SelectMany(l => l.Value).Where(p => p <= from).DefaultIfEmpty(-1).Max();
    }

    /// <summary>Whether a label of exactly this name stands somewhere in the text.</summary>
    /// <param name="label">The name.</param><returns>False for a name that the assembler puts together itself, such as "first.done".</returns>
    internal bool Defines(string label) => _labels.ContainsKey(label);

    /// <summary>Whether the assembler will not find a label although the text has one of that name: ".done" under another label, or "1f" with every 1 in front of it.</summary>
    /// <param name="use">A label behind an instruction.</param>
    /// <returns>False also in a text with macros or definitions: those may bring labels along, or put them elsewhere.</returns>
    internal bool Misses(AsmWord use) => Places(use.Text, use.Line).Count == 0 && !Enumerable.Range(0, _text.Lines).Any(_text.Own);

    /// <summary>Where the stack is behind an instruction.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <param name="verb">Its instruction.</param>
    /// <param name="depth">How many bytes lower the stack is in front of it; null when that is unknown.</param>
    /// <returns>The same for behind it; null when the instruction moves the stack by something that is not a number.</returns>
    internal int? After(int line, AsmWord verb, int? depth)
    {
        if (Unknown(verb)) return null;
        string instruction = verb.Instruction;
        IReadOnlyList<AsmWord> words = _text.Line(line);
        bool push = _text.X64 && s_push.IsMatch(instruction), pop = _text.X64 && s_pop.IsMatch(instruction);
        if (push || pop)
            // "times 3 push rax", a macro's parameter, two bytes instead of eight: possible, and nothing to count with.
            return _text.Own(line) || words.Any(w => w.Kind == AsmKind.Directive || s_narrow.IsMatch(w.Text)) ? null : depth + (push ? 8 : -8);
        if (_text.X64 && instruction is "enter" or "leave" or "push2" or "pop2" or "push2p" or "pop2p" or "pushfw" or "popfw") return null;
        // A call comes back and leaves nothing, but for the one that only wants to know where it stands.
        if (_text.X64 && Calls(verb) && Falls(verb)) return depth + 8;
        if (_takes && Calls(verb) && Targets(line).Any()) return null;
        if (!words.Any(w => w.Kind == AsmKind.Register && w.Written && IsPointer(w))) return depth;
        Match move = (_text.X64 ? s_x64Move : s_arm64Move).Match(_text.From(verb));
        if (!move.Success || words.Any(w => w.Kind == AsmKind.Directive)) return null;
        string digits = move.Groups["number"].Value;
        bool hex = digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(hex ? digits.Substring(2) : digits, hex ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return null;
        // Down is what sub does, and an address with a minus.
        bool down = move.Groups["verb"].Success ? move.Groups["verb"].Value.Equals("sub", StringComparison.OrdinalIgnoreCase) : move.Groups["sign"].Value == "-";
        return depth + (down ? number : -number);
    }
}
