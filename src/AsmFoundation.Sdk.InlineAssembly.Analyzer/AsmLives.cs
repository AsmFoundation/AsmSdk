using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Finds out at which lines of a text a C# value needs its register, and which registers the text needs for itself just then.</summary>
/// <remarks>
/// Most texts leave enough registers for their values from the first line to the last, and nobody asks here. But a called function may
/// change every register that a text may use. A value that has to outlive the call needs one that belongs to C#, and then the text
/// cannot stand in the middle of .NET's code; a floating-point value has no such register at all on Linux. In "movsd xmm0, x; call sin;
/// movsd x, xmm0" nothing has to outlive anything: the old x has done its work when the function begins, and the new one begins when it
/// has returned.
/// <para>
/// It is what every compiler does before it gives out registers, with one difference: the text's own registers are there already, and
/// only the C# values look for a place. A line is one instruction here. Where that is not so (a macro, a line that the assembler repeats
/// or leaves out), or where a way through the text only shows when it runs, nothing is claimed, and every value gets a register that the
/// text does not touch anywhere.
/// </para>
/// <para>
/// All doubts go the same way. A register counts as needed when nobody knows that it is not, and an instruction leaves something of the old
/// content when nobody knows better. That costs a register at most.
/// </para>
/// </remarks>
internal sealed class AsmLives
{
    /// <summary>x64: instructions that write their first operand when they have read all others, and do not look at what was in it. Only the common ones.</summary>
    private static readonly Regex s_x64Sets = new("^(mov|movabs|movzx|movsxd?|lea|pop|popcnt|lzcnt|tzcnt|mov[dq]|movs[sd]|mov[au]p[sd])$");
    /// <summary>x64: more of them, which nobody needs who looks for a register. Only <see cref="Needs"/> asks: "int r; asm = "pext r, a, mask"" is right without a value in r.</summary>
    private static readonly Regex s_x64SetsToo = new("^(set\\w+|andn|bextr|bls(i|r|msk)|bzhi|p(dep|ext)|rorx|s(ar|hl|hr)x|v?cvtt?s[ds]2u?si|v?movmskp[ds]|v?pmovmskb|rd(rand|seed)|v(add|sub|mul|div|min|max|sqrt|mov)s[ds]|vmov[dq]|vcvt\\w+2s[ds]|rounds[ds])$");
    /// <summary>x64: a mask, with which an instruction may leave its first operand as it was.</summary>
    private static readonly Regex s_x64Mask = new("^k[1-7]$", RegexOptions.IgnoreCase);
    /// <summary>x64: instructions that leave only the upper half of a vector as it was, which is no part of a float or a double.</summary>
    private static readonly Regex s_x64Lower = new("^(cvt\\w+2s[ds]|sqrts[ds])$");
    /// <summary>x64: what makes a register zero when both operands are the same one.</summary>
    private static readonly Regex s_x64Zero = new("^(xor|sub|pxor|xorp[sd])$");
    /// <summary>x64: the names whose old content is gone when they are written. A write to ecx clears the upper half of rcx, one to cl or cx does not.</summary>
    private static readonly Regex s_x64Full = new(@"^(e[a-ds][a-z]|r[a-ds][a-z]|r\d+d?)$", RegexOptions.IgnoreCase);
    /// <summary>ARM64: instructions like the first ones for x64.</summary>
    private static readonly Regex s_arm64Sets = new("^(mov[zn]?|mvn|adrp?|ldu?rs?[bhw]?|adds?|subs?|negs?|mul|madd|msub|mneg|[su]mul[lh]|[su]div|ands?|or[rn]|eo[rn]|bics?|ls[lr]|asr|ror|[su]xt[bhw]|cl[zs]|rbit|rev(16|32)?|cs(el|inc|inv|neg|etm?)|c(inc|inv|neg)|[su]bfx|fmov|[su]cvtf|fcvtz[su]|f(add|sub|mul|div|sqrt|abs|neg|min|max|csel))$");
    /// <summary>ARM64: more of them, as for x64.</summary>
    private static readonly Regex s_arm64SetsToo = new("^(fcvt([anmpz][su])?|frint[anpmzix]|f(n?m(add|sub)|nmul|maxnm|minnm|abd)|extr|[su]bfiz|adcs?|sbcs?|ngcs?|crc32c?[bhwx]|ld(a|x|ax|ap)r[bh]?|mrs)$");
    /// <summary>Instructions of both CPUs that write their second operand like the first, without a look at what was in it.</summary>
    private static readonly Regex s_pairs = new("^(mulx|ldn?p|ldpsw|lda?xp)$");
    /// <summary>ARM64: names without a rest of the old content. A vector register may be written in parts, so there is always a doubt about those.</summary>
    private static readonly Regex s_arm64Full = new(@"^([wx]\d+|lr|fp)$", RegexOptions.IgnoreCase);

    /// <summary>The registers in which functions give back their results, of both CPUs: one or two numbers, and on ARM64 up to four floating-point ones.</summary>
    private static readonly HashSet<string> s_results = ["rax", "rdx", "xmm0", "xmm1", "x0", "x1", "v0", "v1", "v2", "v3"];

    /// <summary>What one line does with registers, under one calling convention. All names are 64-bit and vector names.</summary>
    /// <param name="reads">See <see cref="Reads"/>.</param><param name="writes">See <see cref="Writes"/>.</param><param name="ruins">See <see cref="Ruins"/>.</param>
    /// <param name="result">See <see cref="Result"/>.</param><param name="fresh">See <see cref="Fresh"/>.</param>
    private readonly struct Step(HashSet<string> reads, HashSet<string> writes, HashSet<string> ruins, string? result, string? fresh)
    {
        /// <summary>The registers whose contents the line may look at. For a call that is every one that a function may get something in.</summary>
        public HashSet<string> Reads { get; } = reads;
        /// <summary>The registers that the instruction itself may change.</summary>
        public HashSet<string> Writes { get; } = writes;
        /// <summary>The registers that a function may change that is called here. It begins when the instruction has read everything, the function's address, too.</summary>
        public HashSet<string> Ruins { get; } = ruins;
        /// <summary>The one register that is written when everything has been read, so that a value may come in it. Null when that is not certain.</summary>
        public string? Result { get; } = result;
        /// <summary>The register that has nothing of its old content behind the line. Null when that is not certain.</summary>
        public string? Fresh { get; } = fresh;
    }

    /// <summary>The text.</summary>
    private readonly AsmText _text;
    /// <summary>For each line the ones that may come next. The number of lines stands for C# itself, behind the text.</summary>
    private readonly int[][] _next;
    /// <summary>The lines' work under each calling convention that was asked for. The build step asks for all of them at the same time.</summary>
    private readonly ConcurrentDictionary<AsmSystem, Step[]> _steps = new();
    /// <summary>For each register that was asked for: in front of which lines the text still needs what is in it, and which lines come behind one that has written it.</summary>
    private readonly ConcurrentDictionary<(AsmSystem, string), (bool[] Needed, bool[] Reached)> _registers = new();

    /// <summary>Whether all ways through the text could be followed. Otherwise nothing is known about any value.</summary>
    public bool Known { get; }

    /// <summary>Finds all ways through a text.</summary>
    /// <param name="text">The text, as soon as everything else about it is known.</param>
    public AsmLives(AsmText text)
    {
        _text = text;
        _next = [.. Enumerable.Range(0, text.Lines).Select(line => Ways(line) ?? [])];
        // A line without a next one is one that nobody understands: even a ret goes somewhere, back to C#.
        Known = !text.Stack.Lost && !text.Stack.Mixed && _next.All(ways => ways.Length > 0);
    }

    /// <summary>The registers that a value cannot have, because the text needs them for something else at a line where it needs the value.</summary>
    /// <param name="operand">One of the text's values.</param>
    /// <param name="system">Decides what a called function may change.</param>
    /// <returns>64-bit and vector names, of the value's own kind only when the text could be followed.</returns>
    public ISet<string> Against(AsmOperand operand, AsmSystem system)
    {
        ISet<string> touched = _text.Touched(system);
        if (!Known) return touched;
        (bool[] reads, bool[] writes, bool[] fresh, bool[] live) = Follow(operand);
        Step[] steps = Steps(system);
        return new HashSet<string>(touched.Where(r => AsmPlan.IsVector(r) == operand.Vector && Disturbs(r)));

        // Whether one of the two would destroy the other in a common register.
        bool Disturbs(string register)
        {
            (bool[] needed, bool[] reached) = Register(system, register);
            for (int line = 0; line < _text.Lines; line++)
            {
                Step step = steps[line];
                bool written = step.Writes.Contains(register), after = _next[line].Any(next => live[next]);
                // The text writes the register while the value is needed: behind this line, or by the same instruction, unless that has
                // read the value before. In "mov ecx, letter" the letter may have come in ecx.
                if (written && (after || writes[line] || (reads[line] && step.Result != register))) return true;
                if (after && step.Ruins.Contains(register)) return true;
                if (!writes[line]) continue;
                // The value gets a new content while the text has something in the register that it needs later. What nobody has put there is not needed.
                if (reached[line] && _next[line].Any(next => needed[next])) return true;
                // An instruction that reads both and writes the value needs two registers.
                if (step.Reads.Contains(register) && !fresh[line]) return true;
            }
            return false;
        }
    }

    /// <summary>Whether a value is needed on both sides of a call, so that only a register of the caller's is good enough for it.</summary>
    /// <param name="operand">One of the text's values.</param>
    /// <returns>True when that is certain; false also for a text that could not be followed.</returns>
    public bool Outlives(AsmOperand operand)
    {
        if (!Known) return false;
        bool[] live = Follow(operand).Live;
        // What a called function may change differs between the systems, but a call is a call under all of them.
        Step[] steps = Steps(_text.X64 ? AsmSystem.Windows : AsmSystem.Arm64);
        return Enumerable.Range(0, _text.Lines).Any(line => steps[line].Ruins.Count > 0 && _next[line].Any(next => live[next]));
    }

    /// <summary>Whether the text may look at what was in a variable before it. If not, it gives the variable a new value whichever way it takes, and C# need not have given it one.</summary>
    /// <param name="operand">One of the text's values.</param>
    /// <returns>True in every case of doubt: a wrong "no" would take a value away from the text, and nobody would notice.</returns>
    public bool Needs(AsmOperand operand) => !Known || Follow(operand, value: true).Live[0];

    /// <summary>What the text does with a value, line by line.</summary>
    /// <param name="operand">One of the text's values.</param>
    /// <param name="value">True when only the value counts, false for the whole register, whose upper bits may be needed, too.</param>
    /// <returns>Which lines need its old content, which ones may change it, which ones give it a new one, and for each line whether the value is needed in front of it; there is one more of those, for the end.</returns>
    private (bool[] Reads, bool[] Writes, bool[] Fresh, bool[] Live) Follow(AsmOperand operand, bool value = false)
    {
        int end = _text.Lines;
        bool[] reads = new bool[end], writes = new bool[end], fresh = new bool[end];
        for (int line = 0; line < end; line++)
        {
            AsmWord[] named = [.. _text.Line(line).Where(w => w.Kind == AsmKind.Operand && w.Text == operand.Name)];
            writes[line] = named.Any(w => w.Written);
            fresh[line] = Renews(operand, named) || (value && Fills(line, named));
            reads[line] = named.Length > 0 && !fresh[line];
        }
        // C# waits for a changed variable behind the text, whichever way led there.
        return (reads, writes, fresh, Needed(line => reads[line], line => fresh[line], _text.Back.Contains(operand)));
    }

    /// <summary>Where the text goes on behind a line.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>The lines that may be next, or null when nobody can tell.</returns>
    private int[]? Ways(int line)
    {
        IReadOnlyList<AsmWord> words = _text.Line(line);
        // Two instructions in a line are a prefix and an instruction, or one that the assembler repeats.
        if (_text.Own(line) || words.Any(w => w.Kind is AsmKind.Directive or AsmKind.UnknownInstruction) || words.Count(w => w.Kind == AsmKind.Instruction) > 1) return null;
        AsmWord verb = _text.Stack.Verb(line);
        if (verb.Text is null) return [line + 1];
        int[] goals = [.. _text.Stack.Targets(line)];
        // The way through a subroutine and back is not followed.
        if (AsmEffects.Calls(_text.X64, verb.Instruction)) return goals.Length == 0 ? [line + 1] : null;
        if (_text.Returns(verb) || _text.LeavesFor(verb) || _text.Stops(verb) != 0) return [_text.Lines];
        if (AsmEffects.Jumps(_text.X64, verb.Instruction)) return goals.Length == 0 ? null : AsmEffects.Ends(_text.X64, verb.Instruction) ? goals : [.. goals, line + 1];
        // ARM64 takes addresses of labels like this (adr). On x64 it is xbegin, which goes there when something fails.
        return goals.Length > 0 && _text.X64 ? null : [line + 1];
    }

    /// <summary>Goes backwards through a text to find out where the content of a register is still needed.</summary>
    /// <param name="reads">Whether a line looks at the content.</param>
    /// <param name="fresh">Whether a line gives the register a new content without looking at the old one.</param>
    /// <param name="behind">Whether C# wants it behind the text.</param>
    /// <returns>For each line whether the content in front of it is needed; one more for the end.</returns>
    private bool[] Needed(Func<int, bool> reads, Func<int, bool> fresh, bool behind)
    {
        var needed = new bool[_text.Lines + 1];
        needed[_text.Lines] = behind;
        // A jump upwards leads to a line that was looked at before, so it takes another round until nothing changes any more.
        for (bool more = true; more;)
        {
            more = false;
            for (int line = _text.Lines - 1; line >= 0; line--)
            {
                if (needed[line] || !(reads(line) || (!fresh(line) && _next[line].Any(next => needed[next])))) continue;
                needed[line] = more = true;
            }
        }
        return needed;
    }

    /// <summary>What the text itself does with one register.</summary>
    /// <param name="system">The calling convention.</param><param name="register">Its 64-bit or vector name.</param>
    /// <returns>For each line whether the text needs what is in the register in front of it, and whether an earlier line on some way may have put something there. What a called function leaves in a register is nothing, unless it is where functions put their results.</returns>
    private (bool[] Needed, bool[] Reached) Register(AsmSystem system, string register)
    {
        if (_registers.TryGetValue((system, register), out (bool[], bool[]) known)) return known;
        Step[] steps = Steps(system);
        bool[] needed = Needed(line => steps[line].Reads.Contains(register), line => steps[line].Fresh == register, false), reached = new bool[_text.Lines + 1];
        for (bool more = true; more;)
        {
            more = false;
            for (int line = 0; line < _text.Lines; line++)
            {
                if (steps[line].Ruins.Contains(register) ? !s_results.Contains(register) : !reached[line] && !steps[line].Writes.Contains(register)) continue;
                foreach (int next in _next[line].Where(next => !reached[next])) reached[next] = more = true;
            }
        }
        return _registers[(system, register)] = (needed, reached);
    }

    /// <summary>All lines' work under one calling convention.</summary>
    /// <param name="system">The calling convention.</param><returns>One for each line.</returns>
    private Step[] Steps(AsmSystem system) => _steps.GetOrAdd(system, s => [.. Enumerable.Range(0, _text.Lines).Select(line => Look(line, s))]);

    /// <summary>What a line does with registers.</summary>
    /// <param name="line">The line, counted from 0.</param><param name="system">Decides what a called function may change.</param>
    /// <returns>Its work.</returns>
    private Step Look(int line, AsmSystem system)
    {
        var step = new Step([], [], [], null, null);
        AsmWord verb = _text.Stack.Verb(line);
        if (verb.Text is null) return step;
        AsmWord[] registers = [.. _text.Line(line).Where(w => w.Kind == AsmKind.Register)];
        if (registers.FirstOrDefault(w => w.Operand == 0 && !w.Address) is { Text: not null } first)
        {
            string whole = _text.Whole(first.Text);
            AsmWord[] same = [.. registers.Where(w => _text.Whole(w.Text) == whole)];
            bool full = (_text.X64 ? s_x64Full : s_arm64Full).IsMatch(first.Text), sets = same.Length == 1 && (_text.X64 ? s_x64Sets : s_arm64Sets).IsMatch(first.Instruction);
            step = new Step([], [], [], sets ? whole : null, full && (sets || Zeroes(same)) ? whole : null);
        }
        step.Writes.UnionWith(registers.Where(w => w.Written).Select(w => _text.Whole(w.Text)));
        step.Reads.UnionWith(registers.Select(w => _text.Whole(w.Text)).Where(r => r != step.Fresh));

        (IReadOnlyList<string> reads, IReadOnlyList<string> writes) = AsmEffects.Silent(_text.X64, verb.Instruction, _text.Count(line));
        step.Reads.UnionWith(reads);
        if (writes.Contains("*") || _text.LeavesFor(verb))
        {
            // Nobody here knows what the function wants, so whatever the text has put into such a register is meant for it.
            step.Ruins.UnionWith(AsmPlan.Volatile(system));
            step.Reads.UnionWith(step.Ruins);
        }
        else step.Writes.UnionWith(writes);
        // The method's result waits there for C#, and no line names it any more.
        if (_text.Returns(verb)) step.Reads.UnionWith(_text.X64 ? ["rax", "xmm0"] : ["x0", "v0"]);
        return step;
    }

    /// <summary>Whether a line gives a value a new content without looking at the old one.</summary>
    /// <param name="operand">The value.</param><param name="named">The words of the line that name it.</param>
    /// <returns>False in every case of doubt.</returns>
    private bool Renews(AsmOperand operand, AsmWord[] named)
    {
        if (named.Length == 0 || named[0] is not { Operand: 0, Address: false } first) return false;
        // Half a register or less: the upper bits are still those that C# has filled, and an address may use them.
        if (_text.X64 && !operand.Vector && operand.Size < 4) return false;
        return Zeroes(named) || (named.Length == 1 && ((_text.X64 ? s_x64Sets : s_arm64Sets).IsMatch(first.Instruction) || (_text.X64 && operand.Vector && s_x64Lower.IsMatch(first.Instruction))));
    }

    /// <summary>Whether a line gives a value a new content when only the value counts: also half a register, also by a rarer instruction, and also as its second result.</summary>
    /// <param name="line">The line, counted from 0.</param><param name="named">The words of the line that name the value.</param>
    /// <returns>False in every case of doubt.</returns>
    private bool Fills(int line, AsmWord[] named)
    {
        // A name in an address, or a second one, is read.
        if (named.Length != 1 || named[0] is not { Address: false } word) return Zeroes(named);
        if (word.Operand == 1) return s_pairs.IsMatch(word.Instruction);
        if (word.Operand != 0) return false;
        if (!_text.X64) return s_arm64Sets.IsMatch(word.Instruction) || s_arm64SetsToo.IsMatch(word.Instruction) || s_pairs.IsMatch(word.Instruction);
        // "imul r, a, 3" writes r, and "imul r, 3" multiplies it.
        if (word.Instruction == "imul") return _text.Count(line) == 3;
        return (s_x64Sets.IsMatch(word.Instruction) || s_x64SetsToo.IsMatch(word.Instruction) || s_pairs.IsMatch(word.Instruction)) && !_text.Line(line).Any(w => s_x64Mask.IsMatch(w.Text));
    }

    /// <summary>Whether a line makes something zero by an instruction with itself, like "xor eax, eax".</summary>
    /// <param name="same">All words of the line that mean the same register.</param>
    /// <returns>True for x64's two operands; ARM64 has a register that is zero, and nobody writes it like that.</returns>
    private bool Zeroes(AsmWord[] same) => _text.X64 && same.Length == 2 && same[0].Text == same[1].Text && same[0] is { Operand: 0, Address: false } && same[1] is { Operand: 1, Address: false } && s_x64Zero.IsMatch(same[0].Instruction);
}
