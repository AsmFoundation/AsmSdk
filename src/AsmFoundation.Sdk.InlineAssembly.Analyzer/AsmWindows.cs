using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Translates x64 assembly that is written as on Linux into the same for Windows.</summary>
/// <remarks>
/// The instructions are the same; what differs is an agreement about registers. On Windows C# may have something in rsi, rdi and
/// xmm6 to xmm15, which a text may change freely on Linux, and a called function looks for its values in other registers:
/// in rcx, rdx, r8, r9 instead of rdi, rsi, rdx, rcx, r8, r9, and it counts integers and floating-point numbers together.
/// <para>
/// So the text's own registers get other names, all through the text, and if possible those in which the called functions will look
/// for their values. Then nothing is moved at all: <c>mov edi, letter; call putchar</c> becomes <c>mov ecx, letter; call putchar</c>. Where a
/// register cannot be renamed, because an instruction uses it without naming it, a move in front of the call does the rest.
/// </para>
/// <para>
/// How many values a function takes stands in its C# type and nowhere else. A pointer without one can only be called from a text for
/// Windows alone.
/// </para>
/// </remarks>
internal sealed class AsmWindows
{
    /// <summary>The registers that a text may rename into on Windows: those that a called function may change, without rax, where all results are.</summary>
    private static readonly string[] s_pool = ["r10", "r11", "r9", "r8", "rdx", "rcx"], s_vectorPool = ["xmm5", "xmm4", "xmm3", "xmm2", "xmm1", "xmm0"];
    /// <summary>Where a called function looks for its first values: integers on Linux, and all kinds by their place on Windows.</summary>
    private static readonly string[] s_linuxIn = ["rdi", "rsi", "rdx", "rcx", "r8", "r9"], s_windowsIn = ["rcx", "rdx", "r8", "r9"];
    /// <summary>The instructions that take a count of bits from cl and from no other register.</summary>
    private static readonly Regex s_shift = new("^(sh[lr]d?|sa[lr]|ro[lr]|rc[lr])$");

    /// <summary>The text for Linux.</summary>
    private readonly AsmText _text;
    /// <summary>The first thing that cannot be translated.</summary>
    private AsmObstacle? _refusal;
    /// <summary>The new names of registers, by 64-bit and vector names. What is not in it keeps its name.</summary>
    private readonly Dictionary<string, string> _names = [];
    /// <summary>What each line with a call out of the text needs: the function's values in order, true for a floating-point one.</summary>
    private readonly Dictionary<int, bool[]> _calls = [];

    /// <summary>Begins with a text.</summary><param name="text">x64 as on Linux.</param>
    private AsmWindows(AsmText text) => _text = text;

    /// <summary>Translates a text.</summary>
    /// <param name="text">x64 as on Linux.</param>
    /// <returns>The same text where it can stay as it is, a translation, or the reason why there is none.</returns>
    public static (AsmText? Text, AsmObstacle? Refusal) Translate(AsmText text)
    {
        var work = new AsmWindows(text);
        work.Look();
        if (work._refusal is null) work.Rename();
        if (work._refusal is not null) return (null, work._refusal);
        if (work._names.Count == 0 && work._calls.All(c => work.Around(c.Key, c.Value).Count == 1)) return (text, null);
        AsmLine[] lines = [.. work.Lines()];
        return work._refusal is null ? (text.Translated(AsmTarget.WindowsX64, lines), null) : (null, work._refusal);
    }

    /// <summary>Notes the first reason why there can be no translation. Everything goes on, because one reason is enough and the result is thrown away.</summary>
    /// <param name="word">Where it is.</param><param name="why">What it is.</param>
    private void Refuse(AsmWord word, string why) => _refusal ??= new AsmObstacle(word, why);

    /// <summary>Looks for everything that is more than a name: calls, and what only Linux allows.</summary>
    private void Look()
    {
        if (_text.Stack.Below is { } below) Refuse(below, "it uses memory below the stack pointer, where Windows may write at any moment. Take the room first: sub rsp, 16, and add rsp, 16 at the end");
        if (_text.Stack.Deep is { } deep) Refuse(deep, AsmStack.TooDeep);
        foreach (AsmWord verb in _text.Words.Where(w => w.Kind == AsmKind.Instruction))
        {
            if (Regex.IsMatch(verb.Instruction, "^(syscall|sysenter|int)$")) Refuse(verb, $"{verb.Text} asks the system itself, and every system has its own numbers for that");
            IReadOnlyList<string> silent = [.. AsmEffects.Silent(true, verb.Instruction, _text.Count(verb.Line)).Reads, .. AsmEffects.Silent(true, verb.Instruction, _text.Count(verb.Line)).Writes];
            if (silent.FirstOrDefault(r => r is "rsi" or "rdi") is { } kept) Refuse(verb, $"{verb.Text} works with {kept} and no other register, and there C# may have a value of its own on Windows");
            if (!Out(verb)) continue;
            if (_text.Own(verb.Line)) { Refuse(verb, "it calls a function from a macro, and only the assembler knows with which values"); continue; }
            AsmWord function = _text.Line(verb.Line).FirstOrDefault(w => w.Operand == 0 && w.Kind is AsmKind.Operand or AsmKind.Register);
            ITypeSymbol? type = function.Kind == AsmKind.Operand && !function.Address ? _text.Named(function)?.Type : null;
            if (type is not IFunctionPointerTypeSymbol { Signature: { } signature })
            {
                Refuse(function.Text is null ? verb : function, $"Windows wants a function's values in other registers, and nobody can see here how many values this one takes. Give it a C# variable with its type: delegate* unmanaged<int, int> {(function.Kind == AsmKind.Operand && !function.Address ? function.Text : "f")}");
                continue;
            }
            // By reference is an address, whatever stands there.
            AsmOperand[] values = [.. signature.Parameters.Select(p => new AsmOperand(p.Name, p.RefKind == RefKind.None ? p.Type : _text.Pointer, null))];
            if (values.Any(v => v.Size == 0) || (!signature.ReturnsVoid && !signature.ReturnsByRef && new AsmOperand("", signature.ReturnType, null).Size == 0))
                Refuse(function, $"'{function.Text}' takes or returns something that is no number and no pointer, and the systems do not agree about where that goes");
            else if (values.Count(v => !v.Vector) > s_linuxIn.Length || values.Count(v => v.Vector) > 8) Refuse(function, $"'{function.Text}' takes more values than there are registers for them on Linux, and the text has put the others somewhere on the stack");
            else _calls[verb.Line] = [.. values.Select(v => v.Vector)];
        }
    }

    /// <summary>Whether an instruction calls or jumps to a function outside of the text.</summary>
    /// <param name="verb">The instruction.</param><returns>False for a subroutine of the text's own.</returns>
    private bool Out(AsmWord verb) => (AsmEffects.Calls(true, verb.Instruction) && !_text.Stack.Targets(verb.Line).Any()) || _text.LeavesFor(verb);

    /// <summary>Finds new names for registers, best of all those that save a move at a call.</summary>
    private void Rename()
    {
        string[] named = [.. _text.Words.Where(w => w.Kind == AsmKind.Register).Select(w => _text.Whole(w.Text)).Distinct()];
        // Names that must stay: an instruction uses the register without naming it, or a part of it that others do not have.
        HashSet<string> fixedNames = ["rax", "rsp", .. named.Where(r => !s_linuxIn.Contains(r) && r is not ("r10" or "r11") && !AsmPlan.IsVector(r)), .. _text.Unsaid];
        foreach (AsmWord verb in _text.Words.Where(w => w.Kind == AsmKind.Instruction && !Out(w)))
            fixedNames.UnionWith(AsmEffects.Silent(true, verb.Instruction, _text.Count(verb.Line)) is var (reads, writes) ? reads.Concat(writes).Where(r => r != "*") : []);
        foreach (AsmWord word in _text.Words.Where(w => w.Kind == AsmKind.Register && (AsmText.IsSecondByte(w) || (s_shift.IsMatch(w.Instruction) && w.Text.Equals("cl", StringComparison.OrdinalIgnoreCase))))) fixedNames.Add(_text.Whole(word.Text));

        // Beside ah and its kind an instruction can name none of the numbered registers.
        HashSet<string> beside = [.. _text.Words.Where(w => w.Kind == AsmKind.Register && _text.HasSecondByte(w.Line)).Select(w => _text.Whole(w.Text))];
        bool Fits(string register, string name) => !(beside.Contains(register) && char.IsDigit(name[1]));

        // Every value of every call votes for the register in which the function will look for it.
        var votes = new Dictionary<(string From, string To), int>();
        foreach (bool[] values in _calls.Values)
            foreach ((string from, string to) in Wanted(values).Where(m => !AsmPlan.IsVector(m.From) && m.To[0] != '['))
                votes[(from, to)] = votes.TryGetValue((from, to), out int count) ? count + 1 : 1;
        var taken = new HashSet<string>(fixedNames);
        foreach (((string from, string to), _) in votes.OrderByDescending(v => v.Value).ThenBy(v => Array.IndexOf(s_linuxIn, v.Key.From)).Select(v => (v.Key, v.Value)))
            if (named.Contains(from) && !fixedNames.Contains(from) && !_names.ContainsKey(from) && !taken.Contains(to) && Fits(from, to)) Give(from, to);
        // Then everybody who can keep a name keeps it, and the others take what is left. A value behind a call is no result: xmm0 stays xmm0.
        foreach (string register in named.Where(r => !_names.ContainsKey(r) && !fixedNames.Contains(r)).OrderBy(r => Allowed(r) ? 0 : 1))
        {
            string[] pool = AsmPlan.IsVector(register) ? s_vectorPool : [.. s_pool.Where(r => Fits(register, r))];
            if (Allowed(register) && !taken.Contains(register)) Give(register, register);
            else if (pool.FirstOrDefault(r => !taken.Contains(r) && !named.Contains(r)) is { } free) Give(register, free);
            else if (pool.FirstOrDefault(r => !taken.Contains(r)) is { } late) Give(register, late);
            else
            {
                Refuse(_text.Words.First(w => w.Kind == AsmKind.Register && _text.Whole(w.Text) == register), pool.Length == s_pool.Length || AsmPlan.IsVector(register) ? $"C# may have a value of its own in {register} there, and the text uses all {pool.Length + 1} registers of this kind that Windows leaves to it"
                    : $"C# may have a value of its own in {register} there, and the registers that could stand beside ah, bh, ch or dh in its place are taken");
                return;
            }
        }
        foreach (string same in _names.Where(n => n.Key == n.Value).Select(n => n.Key).ToArray()) _names.Remove(same);

        void Give(string from, string to)
        {
            _names[from] = to;
            taken.Add(to);
        }

        // Whether a text may change a register on Windows.
        static bool Allowed(string register) => AsmPlan.Volatile(AsmSystem.Windows).Contains(register);
    }

    /// <summary>Where the values of a call are on Linux, and where Windows wants them.</summary>
    /// <param name="values">For each value whether it is a floating-point one.</param>
    /// <returns>Pairs of names: registers, or places on the stack for everything behind the fourth.</returns>
    private static IEnumerable<(string From, string To)> Wanted(bool[] values)
    {
        int integers = 0, vectors = 0;
        for (int i = 0; i < values.Length; i++)
        {
            string from = values[i] ? "xmm" + vectors++ : s_linuxIn[integers++];
            yield return (from, i >= s_windowsIn.Length ? $"[rsp + {8 * i}]" : values[i] ? "xmm" + i : s_windowsIn[i]);
        }
    }

    /// <summary>A register's new name.</summary><param name="register">Its 64-bit or vector name.</param><returns>The new one, or the same.</returns>
    private string New(string register) => _names.TryGetValue(register, out string? name) ? name : register;

    /// <summary>The instructions around a call: room for the function on the stack where C#'s own does not do, and moves for values that are not where Windows wants them.</summary>
    /// <param name="line">The call's line.</param><param name="values">For each value whether it is a floating-point one.</param>
    /// <returns>Lines of assembly; an empty one stands for the call itself.</returns>
    private List<string> Around(int line, bool[] values)
    {
        var before = new List<string>();
        // Windows gives every function 32 bytes above its return address. At the text's own beginning C# has left them for whoever it calls. Behind a push
        // something of the text lies there. The multiple of 16 stays one.
        int room = values.Length > s_windowsIn.Length ? 32 + 16 * ((values.Length - s_windowsIn.Length + 1) / 2) : _text.Stack.Level(line) == 0 ? 0 : 32;
        if (room > 0) before.Add($"sub rsp, {room}");
        List<(string From, string To)> moves = [.. Wanted(values).Select(m => (New(m.From), m.To)).Where(m => m.Item1 != m.To)];
        // To the stack first: that reads registers and takes none.
        foreach ((string from, string to) in moves.Where(m => m.To[0] == '[')) before.Add($"{(AsmPlan.IsVector(from) ? "movsd" : "mov")} {to}, {from}");
        moves.RemoveAll(m => m.To[0] == '[');
        while (moves.Count > 0)
        {
            // A register that nobody has to read any more can be written. When there is none left, the rest goes round in a circle.
            int next = moves.FindIndex(m => !moves.Any(o => o.From == m.To && o != m));
            (string from, string to) = moves[Math.Max(next, 0)];
            moves.RemoveAt(Math.Max(next, 0));
            bool vector = AsmPlan.IsVector(to);
            if (next >= 0) before.Add($"{(vector ? "movaps" : "mov")} {to}, {from}");
            else
            {
                // Exchanging two of them puts one in its place, and whoever wanted the other one finds it in the first.
                before.AddRange(vector ? [$"xorps {to}, {from}", $"xorps {from}, {to}", $"xorps {to}, {from}"] : [$"xchg {to}, {from}"]);
                moves = [.. moves.Select(m => m.From == to ? (from, m.To) : m).Where(m => m.Item1 != m.To)];
            }
        }
        before.Add("");
        if (room > 0) before.Add($"add rsp, {room}");
        return before;
    }

    /// <summary>Writes the text with the new names.</summary>
    /// <returns>All lines, each with its place in the file.</returns>
    private IEnumerable<AsmLine> Lines()
    {
        for (int number = 0; number < _text.Lines; number++)
        {
            AsmLine renamed = AsmWriter.Rewrite(_text, number, word => word.Kind == AsmKind.Register && _names.TryGetValue(_text.Whole(word.Text), out string? name) ? Spelled(word, name) : null);
            if (!_calls.TryGetValue(number, out bool[]? values)) { yield return renamed; continue; }
            AsmWord verb = _text.Stack.Verb(number);
            List<string> around = Around(number, values);
            // A jump to a function ends the text when the function returns. Where the stack has to be put right behind it, that takes a call and a ret.
            bool leaves = _text.LeavesFor(verb) && around[around.Count - 1].Length > 0;
            if (leaves) renamed = AsmWriter.Rewrite(_text, number, word => word.At == verb.At ? "call" : null);
            foreach (string added in around) yield return added.Length == 0 ? renamed : AsmWriter.New(verb, "    " + added);
            if (leaves) yield return AsmWriter.New(verb, "    ret");
        }
    }

    /// <summary>A register's new name in the size in which the text has written the old one.</summary>
    /// <param name="word">The register in the text.</param><param name="register">The new one, by its 64-bit or vector name.</param>
    /// <returns>ecx for edi, xmm4 for xmm8, ymm4 for ymm8.</returns>
    private static string Spelled(AsmWord word, string register)
    {
        string old = word.Text.ToLowerInvariant();
        if (AsmPlan.IsVector(register)) return old[0] + register.Substring(1);
        int bytes = Regex.IsMatch(old, "^(r[a-z]+|r\\d+)$") ? 8 : Regex.IsMatch(old, "^(e[a-z]+|r\\d+d)$") ? 4 : Regex.IsMatch(old, "(l|\\db)$") ? 1 : 2;
        return AsmPlan.Part(register, bytes);
    }
}
