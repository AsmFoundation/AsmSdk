using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Follows an x64 text that is taken apart: how deep the stack is at each line, and which instruction has set the flags that another one reads.</summary>
/// <remarks>
/// A translator has to know both for certain. ARM64 has no push, so each value on the stack needs a fixed place, and that exists only where
/// a line always finds the stack at the same depth. And most of x64's instructions set flags that nobody reads; only those that somebody reads are worth an
/// instruction on ARM64, and which one it is depends on the reader. Where one of the two is not certain, there is a <see cref="Refusal"/>.
/// </remarks>
internal sealed class X64Flow
{
    /// <summary>Stands for "nothing in the text" among the lines that may have set a flag.</summary>
    private const int Nobody = int.MinValue;
    /// <summary>The flags one by one.</summary>
    private static readonly X64Flag[] s_each = [X64Flag.Carry, X64Flag.Zero, X64Flag.Sign, X64Flag.Overflow, X64Flag.Parity];

    /// <summary>The text.</summary>
    private readonly AsmText _text;
    /// <summary>For each line those that may run next.</summary>
    private readonly List<int>[] _next;
    /// <summary>How many bytes lower the stack is in front of each line; null for a line that never runs.</summary>
    private readonly int?[] _levels;
    /// <summary>For each line of a subroutine the depth at which its return address lies; 0 for the text's own ways.</summary>
    private readonly int[] _homes;
    /// <summary>What each line does with the flags.</summary>
    private readonly (X64Flag Reads, X64Flag Sets, X64Flag Loses)[] _flags;
    /// <summary>For each line and flag the lines that may have set it last: a line, a line's complement when that has only made it meaningless, or <see cref="Nobody"/>.</summary>
    private readonly Dictionary<X64Flag, HashSet<int>>[] _reach;
    /// <summary>The flags that somebody still reads behind each line.</summary>
    private readonly X64Flag[] _wanted;

    /// <summary>The instructions, by their lines; null for a line without one.</summary>
    public IReadOnlyList<X64Line?> Steps { get; }
    /// <summary>The first thing that nobody can be certain about; null when there is none.</summary>
    public AsmObstacle? Refusal { get; private set; }
    /// <summary>How many bytes of the stack the text takes at most.</summary>
    public int Deepest { get; private set; }

    /// <summary>Follows a text.</summary>
    /// <param name="text">The text, for x64.</param>
    public X64Flow(AsmText text)
    {
        _text = text;
        int end = text.Lines;
        Steps = [.. Enumerable.Range(0, end).Select(line => text.Stack.Verb(line) is { Text: not null, Kind: AsmKind.Instruction } && !text.Own(line) ? new X64Line(text, line) : null)];
        _next = [.. Enumerable.Range(0, end + 1).Select(_ => new List<int>())];
        _levels = new int?[end + 1];
        _homes = new int[end + 1];
        _flags = new (X64Flag, X64Flag, X64Flag)[end + 1];
        _wanted = new X64Flag[end + 1];
        _reach = [.. Enumerable.Range(0, end + 1).Select(_ => s_each.ToDictionary(f => f, _ => new HashSet<int>()))];
        Walk();
        if (Refusal is null) Flags();
    }

    /// <summary>Whether a line ever runs.</summary><param name="line">The line, counted from 0; the number of lines stands for the end of the text.</param><returns>False for one that no way leads to.</returns>
    public bool Runs(int line) => _levels[line] is not null;

    /// <summary>How deep the stack is in front of a line.</summary><param name="line">A line that runs.</param><returns>The bytes that the text has taken up to there.</returns>
    public int Level(int line) => _levels[line] ?? 0;

    /// <summary>The depth at which the return address of the subroutine lies that a line belongs to.</summary><param name="line">A line that runs.</param><returns>The depth; 0 for the text's own ways, which have no return address.</returns>
    public int Home(int line) => _homes[line];

    /// <summary>The flags that a line sets and that somebody reads.</summary><param name="line">The line.</param><returns>None for most instructions.</returns>
    public X64Flag Made(int line) => _wanted[line] & _flags[line].Sets;

    /// <summary>The flags that an earlier line has set and a later one reads: whatever this line does, it has to leave them alone.</summary><param name="line">The line.</param><returns>None for nearly all.</returns>
    public X64Flag Kept(int line) => _wanted[line] & ~(_flags[line].Sets | _flags[line].Loses);

    /// <summary>The flags that a line reads.</summary><param name="line">The line.</param><returns>None for most instructions.</returns>
    public X64Flag Read(int line) => _flags[line].Reads;

    /// <summary>The lines that may have set a flag last when a line runs.</summary>
    /// <param name="line">The line.</param><param name="flag">One flag.</param><returns>Lines with instructions.</returns>
    public IReadOnlyCollection<int> Makers(int line, X64Flag flag) => _reach[line][flag];

    /// <summary>The lines that read a flag which a line has set.</summary><param name="maker">The line that sets it.</param><returns>Lines with instructions, in the text's order.</returns>
    public IEnumerable<int> Readers(int maker) => Enumerable.Range(0, _text.Lines).Where(line => Runs(line) && s_each.Any(f => (_flags[line].Reads & f) != 0 && (_flags[maker].Sets & f) != 0 && _reach[line][f].Contains(maker)));

    /// <summary>Whether a line is reached from the line above it and from nowhere else.</summary>
    /// <param name="line">The line.</param><returns>False behind a label that somebody jumps to, and behind a jump.</returns>
    public bool Follows(int line) => line > 0 && _next[line - 1].Contains(line) && _next.Count(n => n.Contains(line)) == 1;

    /// <summary>Notes the first thing that nobody can be certain about.</summary><param name="word">Where it is.</param><param name="why">What it is.</param>
    private void Refuse(AsmWord word, string why) => Refusal ??= new AsmObstacle(word, why);

    /// <summary>Follows all ways from the first line on, with the depth of the stack.</summary>
    private void Walk()
    {
        var open = new Stack<(int Line, int Level, int Home)>([(0, 0, 0)]);
        var calls = new List<int>();
        var returns = new List<int>();
        while (open.Count > 0 && Refusal is null)
        {
            (int line, int level, int home) = open.Pop();
            AsmWord first = line < _text.Lines ? _text.Line(line).FirstOrDefault(w => w.Kind is not (AsmKind.Comment or AsmKind.Label or AsmKind.Punctuation)) : default;
            if (_levels[line] is { } known)
            {
                if (known != level || _homes[line] != home) Refuse(Marked(line), "several ways lead here, and the stack is not equally deep on all of them, so nobody can tell where its values are");
                continue;
            }
            _levels[line] = level;
            _homes[line] = home;
            Deepest = Math.Max(Deepest, level);
            if (line == _text.Lines)
            {
                if (level != 0) Refuse(Marked(line), "the stack is not where it was at the beginning");
                continue;
            }
            if (first.Text is null) { Go(line + 1); continue; }
            if (_text.Own(line) || _text.Definition(line) || Steps[line] is null && first.Kind != AsmKind.Directive || first.Text.Equals("times", StringComparison.OrdinalIgnoreCase))
            {
                Refuse(first, "it is written in the assembler's own language, with macros, names or repetitions, and only the assembler for x64 knows that one");
                return;
            }
            if (Steps[line] is not { } step)
            {
                // Room up to a rounder address is filled with instructions that do nothing.
                if (Regex.IsMatch(first.Text, "^alignb?$", RegexOptions.IgnoreCase)) Go(line + 1);
                else Refuse(first, "the text runs into this data, as if it were instructions");
                continue;
            }

            AsmWord verb = step.Verb;
            _flags[line] = X64Flags.Of(step);
            if (step.Refusal is { } unreadable) { Refusal ??= unreadable; return; }
            if (_text.Returns(verb))
            {
                if (step.Operands.Count > 0) Refuse(verb, "it takes something off the stack behind its return address");
                if (level != home) Refuse(verb, "the stack is not where it was at the beginning");
                if (home != 0) returns.Add(line);
                continue;
            }
            if (_text.LeavesFor(verb))
            {
                if (level != home || home != 0) Refuse(verb, "it leaves the text with something on the stack");
                continue;
            }
            int[] goals = [.. _text.Stack.Targets(line)];
            if (AsmEffects.Calls(true, verb.Instruction))
            {
                if (goals.Length == 0) _flags[line] = (0, 0, X64Flag.All);
                else if (_text.Stack.Falls(verb))
                {
                    // Either the way back is taken from the stack at once, or the lines below are meant to run twice.
                    Refuse(verb, Steps.Skip(line + 1).FirstOrDefault(s => s is not null)?.Name == "pop" ? "it only wants to know its own address. Write lea rax, [.label] for that" : "the lines behind it run twice, once as a subroutine and once without, and on ARM64 each line has one place on the stack");
                    return;
                }
                else
                {
                    calls.Add(line);
                    _next[line].Add(goals[0]);
                    open.Push((goals[0], level + 8, level + 8));
                    // What comes behind the call is reached from the subroutine's ret, and that is noted below.
                    open.Push((line + 1, level, home));
                    continue;
                }
            }
            else if (AsmEffects.Jumps(true, verb.Instruction))
            {
                if (goals.Length == 0) { Refuse(verb, "it goes to an address that only the run knows"); return; }
                foreach (int goal in goals) Go(goal);
                if (AsmEffects.Ends(true, verb.Instruction)) continue;
            }
            if (_text.Stack.After(line, verb, level) is not { } after) { Refuse(verb, "it moves the stack pointer by something that is no number in the text, or by less than 8 bytes"); return; }
            if (after < home) { Refuse(verb, home == 0 ? "it takes something off the stack that the text has not put there" : "it takes its own return address off the stack"); return; }
            Go(line + 1, after);

            void Go(int next, int? depth = null)
            {
                _next[line].Add(next);
                open.Push((next, depth ?? level, home));
            }
        }
        // Which call a subroutine returns to is not followed: behind any of them the flags may come from any of the rets. That can only add doubts.
        foreach (int back in returns) _next[back].AddRange(calls.Select(call => call + 1));
    }

    /// <summary>A word to mark for a line that may have none.</summary><param name="line">The line, or the end of the text.</param><returns>The line's own word, or the text's last one in front of it.</returns>
    private AsmWord Marked(int line) => _text.Words.Where(w => w.Line == line && w.Kind != AsmKind.Comment).Concat(_text.Words.Where(w => w.Line < line && w.Kind == AsmKind.Instruction).Reverse()).First();

    /// <summary>Finds for each line which flags somebody still reads behind it, and who has set the ones that it reads itself.</summary>
    private void Flags()
    {
        // Backwards: a flag is wanted in front of whoever reads it, up to the instruction that sets it.
        for (bool more = true; more;)
        {
            more = false;
            for (int line = _text.Lines - 1; line >= 0; line--)
            {
                X64Flag wanted = _next[line].Aggregate(X64Flag.None, (all, next) => all | _flags[next].Reads | (_wanted[next] & ~(_flags[next].Sets | _flags[next].Loses)));
                if (wanted == _wanted[line]) continue;
                _wanted[line] = wanted;
                more = true;
            }
        }
        // Forwards: who has set it last.
        foreach (X64Flag flag in s_each)
        {
            _reach[0][flag].Add(Nobody);
            for (bool more = true; more;)
            {
                more = false;
                for (int line = 0; line < _text.Lines; line++)
                {
                    if (!Runs(line)) continue;
                    IEnumerable<int> behind = (_flags[line].Sets & flag) != 0 ? [line] : (_flags[line].Loses & flag) != 0 ? [~line] : _reach[line][flag];
                    foreach (int next in _next[line])
                        foreach (int maker in behind.ToArray()) more |= _reach[next][flag].Add(maker);
                }
            }
        }
        for (int line = 0; line < _text.Lines; line++)
        {
            if (!Runs(line)) continue;
            foreach (X64Flag flag in s_each.Where(f => (_flags[line].Reads & f) != 0))
            {
                if (_reach[line][flag].Contains(Nobody)) Refuse(Steps[line]!.Verb, "nothing in this text has set the flags that it reads");
                else if (_reach[line][flag].Where(m => m < 0).Select(m => (int?)~m).FirstOrDefault() is { } lost)
                    Refuse(Steps[line]!.Verb, $"it reads flags that {Steps[lost]!.Name} leaves undefined. Put a comparison in front of it");
            }
        }
    }
}
