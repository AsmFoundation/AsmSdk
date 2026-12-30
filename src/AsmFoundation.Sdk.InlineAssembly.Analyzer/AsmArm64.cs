using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Translates x64 assembly into ARM64 assembly that does exactly the same.</summary>
/// <remarks>
/// It works instruction by instruction and as text, so that the result can be read, checked and replaced like a text that somebody wrote. What
/// has no exact counterpart is a refusal and never an approximation: a program that calculates something else on another CPU is
/// worse than one that does not build.
/// <para>
/// <b>Registers.</b> In a text that calls a function rdi, rsi, rdx, rcx, r8 and r9 are x0 to x5, because both calling conventions pass values in this
/// order. Otherwise the text's registers get those in which no C# value arrives. x16 and x17 are the translation's own.
/// </para>
/// <para>
/// <b>The stack.</b> ARM64 wants the stack pointer at a multiple of 16 whenever it is used, and has no push. So a text takes all of its stack
/// at once, and push, pop and [rsp + n] are fixed places in it.
/// </para>
/// <para>
/// <b>Flags.</b> Most of x64's instructions set flags that nobody reads, and those get the plain instruction. For the others see <see cref="Settle"/>.
/// </para>
/// <para>
/// <b>Memory.</b> What x64 promises about the order in which other threads see plain loads and stores, C# does not promise either, and a
/// translation follows C#. lock and xchg are complete barriers on both.
/// </para>
/// </remarks>
internal sealed partial class AsmArm64
{
    /// <summary>The registers in which a text's values for a function wait, in their order; on ARM64 they are x0 to x5.</summary>
    private static readonly string[] s_in = ["rdi", "rsi", "rdx", "rcx", "r8", "r9"];
    /// <summary>The numbers of the registers that a text may have, those first in which few values arrive.</summary>
    private static readonly string[] s_pool = ["8", "9", "10", "11", "12", "13", "14", "15", "7", "6", "5", "4", "3", "2", "1", "0"];
    /// <summary>The same for vectors. The last four of the upper half are the translation's own.</summary>
    private static readonly string[] s_vectorPool = [.. Enumerable.Range(16, 12).Select(i => i.ToString(CultureInfo.InvariantCulture)), "7", "6", "5", "4", "3", "2", "1", "0"];

    /// <summary>A register that is not spelled yet: how wide it is meant to be, only the instruction knows.</summary>
    /// <param name="name">Its number, or the mark of a C# value.</param><param name="value">Whether it is a C# value, which has one spelling, by its type.</param>
    private readonly struct Place(string name, bool value = false)
    {
        /// <summary>Its number, zr for the one that is always zero, or the mark of a C# value.</summary>
        public string Name { get; } = name;
        /// <summary>Whether it is a C# value, which has one spelling, by its type.</summary>
        public bool Value { get; } = value;
        /// <summary>The spelling for an instruction.</summary>
        /// <param name="size">8 for all of it, less for its lower half.</param>
        public string this[int size] => Value ? Name : (size == 8 ? "x" : "w") + Name;
    }

    /// <summary>The register that is always zero.</summary>
    private static readonly Place s_zero = new("zr");

    /// <summary>The text for x64.</summary>
    private readonly AsmText _text;
    /// <summary>Its instructions, and what is known about each line.</summary>
    private readonly X64Flow _flow;
    /// <summary>The first thing that cannot be translated.</summary>
    private AsmObstacle? _refusal;
    /// <summary>The numbers of the text's registers on ARM64, by their 64-bit and vector names on x64.</summary>
    private readonly Dictionary<string, string> _registers = [];
    /// <summary>The registers that nobody has: the translation's own ones, x16 and x17 first.</summary>
    private readonly List<string> _spare = ["16", "17"], _vectorSpare = ["31", "30", "29", "28"];
    /// <summary>How many of them the current instruction has taken.</summary>
    private int _taken, _vectorTaken;
    /// <summary>How many bytes of the stack the translation takes at its beginning.</summary>
    private int _frame;
    /// <summary>The names of the labels, by the lines where they are defined.</summary>
    private readonly Dictionary<int, string> _labels = [];
    /// <summary>For each line that sets flags where they are behind it.</summary>
    private readonly Dictionary<int, FlagForm> _forms = [];
    /// <summary>Jumps that look at a register instead of at the flags: the operand, and whether they want its highest bit or whether it is zero.</summary>
    private readonly Dictionary<int, X64Operand> _tests = [];
    /// <summary>Lines whose flags nobody needs any more, because the jumps behind them look at the result itself.</summary>
    private readonly HashSet<int> _quiet = [];
    /// <summary>For each line that asks for flags the conditions to ask on ARM64.</summary>
    private readonly Dictionary<int, ArmCondition> _answers = [];
    /// <summary>The finished lines.</summary>
    private readonly List<AsmLine> _lines = [];
    /// <summary>The line that is being translated.</summary>
    private int _line;
    /// <summary>The word that messages and debuggers get for the lines that are written now.</summary>
    private AsmWord _origin;

    /// <summary>Begins with a text.</summary><param name="text">x64 as on Linux.</param>
    private AsmArm64(AsmText text)
    {
        _text = text;
        _flow = new X64Flow(text);
        _refusal = _flow.Refusal;
    }

    /// <summary>Translates a text.</summary>
    /// <param name="text">x64 as on Linux.</param>
    /// <returns>A translation, or the reason why there is none.</returns>
    public static (AsmText? Text, AsmObstacle? Refusal) Translate(AsmText text) => Translate(text, out _);

    /// <summary>Translates a text and says where its registers have gone, for whoever wants to compare what the two do.</summary>
    /// <param name="text">x64 as on Linux.</param><param name="registers">Receives the numbers of ARM64's registers by x64's 64-bit and vector names.</param>
    /// <returns>A translation, or the reason why there is none.</returns>
    internal static (AsmText? Text, AsmObstacle? Refusal) Translate(AsmText text, out IReadOnlyDictionary<string, string> registers)
    {
        var work = new AsmArm64(text);
        registers = work._registers;
        if (work._refusal is null) work.Assign();
        if (work._refusal is null) work.Settle();
        if (work._refusal is null) work.Write();
        return work._refusal is null ? (text.Translated(AsmTarget.Arm64, work._lines), null) : (null, work._refusal);
    }

    /// <summary>Notes the first reason why there can be no translation. Everything goes on, because one reason is enough and the result is thrown away.</summary>
    /// <param name="word">Where it is.</param><param name="why">What it is.</param>
    private void Refuse(AsmWord word, string why) => _refusal ??= new AsmObstacle(word, why);

    /// <summary>All lines of the text that ever run, with their instructions.</summary>
    /// <returns>Pairs in the text's order.</returns>
    private IEnumerable<(int Line, X64Line Step)> Running() => Enumerable.Range(0, _text.Lines).Where(line => _flow.Runs(line) && _flow.Steps[line] is not null).Select(line => (line, _flow.Steps[line]!));

    /// <summary>Whether a line calls or jumps to a function outside of the text.</summary>
    /// <param name="line">The line.</param><param name="step">Its instruction.</param><returns>False for a subroutine of the text's own.</returns>
    private bool Out(int line, X64Line step) => (AsmEffects.Calls(true, step.Name) && !_text.Stack.Targets(line).Any()) || _text.LeavesFor(step.Verb);

    /// <summary>Whether the text's result is a floating-point number, an integer, or nothing at all.</summary>
    /// <returns>True for floating point, false for an integer, null for a text that leaves everything in C#'s variables.</returns>
    private bool? Result()
    {
        if (!_text.Block) return _text.Answer.Vector;
        return _text.Flow == AsmFlow.GoesOn || _text.Home is not { ReturnsVoid: false } home ? null : new AsmOperand("", home.ReturnType, null).Vector;
    }

    /// <summary>Gives each register of the text one of ARM64's, and measures the stack.</summary>
    private void Assign()
    {
        (int Line, X64Line Step)[] running = [.. Running()];
        bool calls = running.Any(r => Out(r.Line, r.Step));
        var used = new HashSet<string>(running.SelectMany(r => _text.Line(r.Line)).Where(w => w.Kind == AsmKind.Register).Select(w => _text.Whole(w.Text)));
        foreach ((int line, X64Line step) in running)
        {
            (IReadOnlyList<string> reads, IReadOnlyList<string> writes) = AsmEffects.Silent(true, step.Name, step.Operands.Count);
            used.UnionWith(reads.Concat(writes).Where(r => r != "*"));
            if (step.Prefix.Length > 0) used.UnionWith(AsmEffects.Silent(true, step.Prefix, 0).Reads);
            if (calls && _text.Line(line).FirstOrDefault(w => w.Kind == AsmKind.Register && _text.Whole(w.Text) is "rbx" or "rbp" or "r12" or "r13" or "r14" or "r15") is { Text: not null } kept)
                Refuse(kept, $"a called function keeps {_text.Whole(kept.Text)}, and on ARM64 C# may have a value of its own in every register that one keeps");
        }
        used.Remove("rsp");

        var taken = new HashSet<string>();
        bool? result = Result();
        if (calls)
        {
            // Values that a function gets, and its result, are where the text puts them. What its values are nobody has to know: both conventions
            // count integers and floating-point numbers on their own.
            for (int i = 0; i < s_in.Length; i++) if (used.Contains(s_in[i])) Give(s_in[i], $"{i}");
            for (int i = 0; i < 8; i++) if (used.Contains($"xmm{i}")) Give($"xmm{i}", $"v{i}");
        }
        // A result that is made in its register needs no move.
        if (used.Contains("rax") && (calls || result == false) && !taken.Contains("0")) Give("rax", "0");
        if (used.Contains("xmm0") && result == true && !taken.Contains("v0")) Give("xmm0", "v0");
        foreach (string register in used.Where(r => !_registers.ContainsKey(r)).OrderBy(r => r, StringComparer.Ordinal))
        {
            bool vector = AsmPlan.IsVector(register);
            // A function may change x0 to x5 even when the text puts nothing there, but so it may all others: the text expects nothing to survive.
            string? free = (vector ? s_vectorPool.Select(n => "v" + n) : s_pool).FirstOrDefault(n => !taken.Contains(n));
            if (free is not null) Give(register, free);
            // x64 has fewer registers than ARM64, so this is one that x64 has and nobody else: a segment, a debug register.
            else Refuse(_text.Words.First(w => w.Kind == AsmKind.Register && _text.Whole(w.Text) == register), $"ARM64 has nothing like {register}");
        }
        _spare.AddRange(s_pool.Where(n => !taken.Contains(n)));

        // What lies below the stack pointer is the text's own on Linux, 128 bytes of it. ARM64 promises nothing like that, so it is taken as well.
        int lowest = running.SelectMany(r => r.Step.Operands.Where(o => o.Shape == X64Shape.Memory && (o.Base?.Name == "rsp" || o.Index?.Name == "rsp")).Select(o => _flow.Level(r.Line) - (int)o.Number)).Concat([_flow.Deepest]).Max();
        _frame = (lowest + 15) & ~15;
        if (_frame > AsmStack.Page) Refuse(_text.Stack.Deep ?? running[0].Step.Verb, AsmStack.TooDeep);

        void Give(string register, string number)
        {
            _registers[register] = number;
            taken.Add(number);
        }
    }

    /// <summary>Decides for each instruction whose flags somebody reads where they will be, and for each reader what it will ask.</summary>
    /// <remarks>
    /// The two CPUs agree about zero, sign and overflow. The carry of a subtraction is the other way round on ARM64, and some of x64's instructions keep
    /// flags that their counterparts would overwrite. So a reader gets a condition that is right for everybody who may have set the
    /// flags last. When there is none, those instructions are asked to leave their flags in another form, which costs an instruction or two.
    /// <para>
    /// A jump that only wants to know whether a result is zero, or negative, looks at the result itself. That needs no flags at
    /// all, and it is what makes a loop with a chain of carries possible: dec leaves the carry alone on x64, and nothing that sets flags does on ARM64.
    /// </para>
    /// </remarks>
    private void Settle()
    {
        (int Line, X64Line Step)[] running = [.. Running()];
        foreach ((int line, X64Line step) in running) if (_flow.Made(line) != 0) Look(line, step);
        foreach ((int line, X64Line step) in running.Where(r => Made(r.Line) != 0)) _forms[line] = Forms(line, step)[0];
        foreach ((int line, X64Line step) in running.Where(r => Made(r.Line) != 0 && _flow.Kept(r.Line) != 0))
        {
            // inc and dec, whose carry is an older one. The two are put together, and for that the older one has to be in C, whichever way round.
            if (step.Name is not ("inc" or "dec")) { Refuse(step.Verb, $"behind it both its own flags and older ones are read, and on ARM64 the flags of two instructions cannot live side by side"); return; }
            foreach (int maker in _flow.Makers(line, X64Flag.Carry).ToArray())
                if (Forms(maker, _flow.Steps[maker]!).Cast<FlagForm?>().FirstOrDefault(f => f is FlagForm.Add or FlagForm.Subtract) is { } plain) _forms[maker] = plain;
                else { Refuse(step.Verb, $"it keeps the carry of {_flow.Steps[maker]!.Name}, and ARM64 cannot do that"); return; }
        }

        (int Line, X64Line Step)[] readers = [.. running.Where(r => _flow.Read(r.Line) != 0 && !_tests.ContainsKey(r.Line))];
        for (bool more = true; more;)
        {
            more = false;
            foreach ((int line, X64Line step) in readers.Where(r => Answer(r.Line, r.Step) is null))
            {
                int[] makers = [.. new[] { X64Flag.Carry, X64Flag.Zero, X64Flag.Sign, X64Flag.Overflow, X64Flag.Parity }.Where(f => (_flow.Read(line) & f) != 0).SelectMany(f => _flow.Makers(line, f)).Distinct()];
                FlagForm[] before = [.. makers.Select(m => _forms[m])];
                foreach (FlagForm wish in new[] { FlagForm.Subtract, FlagForm.Add })
                {
                    foreach (int maker in makers) if (Forms(maker, _flow.Steps[maker]!).Contains(wish)) _forms[maker] = wish;
                    if (Answer(line, step) is not null) { more = true; break; }
                    for (int i = 0; i < makers.Length; i++) _forms[makers[i]] = before[i];
                }
            }
        }
        // Only now: what helped one reader may have taken something from another.
        foreach ((int line, X64Line step) in readers)
            if (Answer(line, step) is { } answer) _answers[line] = answer;
            else Refuse(step.Verb, _flow.Read(line) == X64Flag.Parity ? "it asks whether a byte has an even number of ones, and ARM64 has no flag for that" : "the flags that it reads have no counterpart on ARM64");
    }

    /// <summary>The flags that a line has to set.</summary><param name="line">The line.</param><returns>None when nobody reads them, or when the readers look at the result itself.</returns>
    private X64Flag Made(int line) => _quiet.Contains(line) ? 0 : _flow.Made(line);

    /// <summary>What a reader has to ask, as things stand.</summary><param name="line">The reader's line.</param><param name="step">Its instruction.</param><returns>The conditions; null when nothing fits everybody who may have set the flags.</returns>
    private ArmCondition? Answer(int line, X64Line step) => X64Flags.Find(X64Flags.Condition(step.Name) ?? X64Flags.Carry, flag => _flow.Makers(line, flag).Select(m => _forms[m]));

    /// <summary>Finds out whether all who read a line's flags are jumps that could look at its result instead.</summary>
    /// <param name="line">A line whose flags are read.</param><param name="step">Its instruction.</param>
    private void Look(int line, X64Line step)
    {
        bool compares = (step.Name == "test" && step.Operands[1].IsRegister && step.Operands[0].Name == step.Operands[1].Name) || (step.Name == "cmp" && step.Operands[1] is { Shape: X64Shape.Number, Number: 0 });
        if (!compares && step.Name is not ("add" or "sub" or "and" or "or" or "xor" or "neg" or "inc" or "dec" or "adc" or "sbb" or "shl" or "sal" or "shr" or "sar")) return;
        // A part of a register has something else beside it, and a result in memory would have to be read again.
        X64Operand result = step.Operands[0];
        if (result.Shape != X64Shape.Integer || result.Size < 4 || result.Name == "rsp") return;
        int[] readers = [.. _flow.Readers(line)];
        foreach (int reader in readers)
        {
            // Equal and negative, and their opposites. Without an overflow "less" is the same as "negative".
            if (_flow.Steps[reader]!.Name[0] != 'j' || X64Flags.Condition(_flow.Steps[reader]!.Name) is not { } condition || !(condition / 2 is 2 or 4 || (condition / 2 == 6 && (compares || step.Name is "and" or "or" or "xor")))) return;
            // Straight down from here, so that nothing else has set the flags or changed the result meanwhile.
            for (int next = line + 1; next <= reader; next++)
            {
                if (!_flow.Follows(next)) return;
                if (next == reader || _flow.Steps[next] is not { } between) continue;
                if (_text.Line(next).Any(w => w.Written && (result.Value is null ? w.Kind == AsmKind.Register && _text.Whole(w.Text) == result.Name : w.Kind == AsmKind.Operand && w.Text == result.Name))) return;
                if (AsmEffects.Silent(true, between.Name, between.Operands.Count).Writes is var silent && (silent.Contains(result.Name) || silent.Contains("*"))) return;
            }
        }
        foreach (int reader in readers) _tests[reader] = result;
        _quiet.Add(line);
    }

    /// <summary>The forms in which an instruction can leave its flags, the cheapest first.</summary>
    /// <param name="line">Its line. Somebody reads them.</param><param name="step">The instruction.</param>
    /// <returns>At least one.</returns>
    private FlagForm[] Forms(int line, X64Line step)
    {
        X64Flag made = Made(line);
        bool only = made == X64Flag.Carry;
        switch (step.Name)
        {
            // A byte or a word is compared after it has been made a number of 32 bits, unless somebody wants the sign of the difference itself.
            case "cmp" when Width(step) < 4 && step.Operands[1].Shape != X64Shape.Integer: return [FlagForm.Narrow, FlagForm.Subtract, FlagForm.Add];
            case "sub" or "cmp" or "sbb" or "neg" or "cmpxchg": return [FlagForm.Subtract, FlagForm.Add];
            case "add" or "adc" or "xadd": return [FlagForm.Add, FlagForm.Subtract];
            case "inc" or "dec": return [FlagForm.Rest];
            // No carry and no overflow. In both forms that is something that an instruction leaves anyway.
            case "and" or "test" or "andn" or "clc" or "stc" or "cmc": return [FlagForm.Add, FlagForm.Subtract];
            case "or" or "xor" or "popcnt": return [FlagForm.Subtract, FlagForm.Add];
            case "shl" or "sal": return (made & X64Flag.Carry) != 0 ? [FlagForm.Add, FlagForm.Subtract] : [FlagForm.Subtract, FlagForm.Add];
            case "shr" or "sar": return only ? [FlagForm.Bit, FlagForm.Add, FlagForm.Subtract] : (made & X64Flag.Carry) != 0 ? [FlagForm.Add] : [FlagForm.Subtract, FlagForm.Add];
            case "bt" or "bts" or "btr" or "btc" or "rol" or "ror": return [FlagForm.Bit, FlagForm.Add, FlagForm.Subtract];
            case "rcl" or "rcr": return [FlagForm.Add];
            case "mul" or "imul": return [FlagForm.Product];
            case "tzcnt" or "lzcnt" or "ptest" or "vptest" when only: return [FlagForm.Empty];
            case "comiss" or "comisd" or "ucomiss" or "ucomisd" or "vcomiss" or "vcomisd" or "vucomiss" or "vucomisd": return [FlagForm.Float];
            default: return [FlagForm.Subtract];
        }
    }

    /// <summary>Writes the translation.</summary>
    private void Write()
    {
        AsmWord start = _text.Words.FirstOrDefault(w => w.Kind == AsmKind.Instruction);
        if (start.Text is null) return;
        Name();
        _origin = start;
        if (_frame > 0) Beside($"sub sp, sp, #{_frame}");
        bool data = false;
        for (_line = 0; _line < _text.Lines && _refusal is null; _line++)
        {
            AsmWord label = _text.Line(_line).FirstOrDefault(w => w.Kind == AsmKind.Label && w.Operand < 0);
            AsmWord directive = _text.Line(_line).FirstOrDefault(w => w.Kind == AsmKind.Directive);
            if (_flow.Runs(_line) && data) { Beside(".balign 4"); data = false; }
            if (label.Text is not null)
            {
                _origin = label;
                _lines.Add(AsmWriter.New(label, _labels[_line] + ":"));
            }
            if (directive.Text is not null && !_flow.Runs(_line)) { _origin = directive; data |= Data(directive); continue; }
            // What never runs has no meaning, and may have been written for a reason that nobody here can see.
            if (!_flow.Runs(_line) || _flow.Steps[_line] is not { } step) continue;
            _origin = step.Verb;
            _taken = _vectorTaken = 0;
            Step(step);
        }
        if (_flow.Runs(_text.Lines))
        {
            _origin = _text.Words.Last(w => w.Kind == AsmKind.Instruction);
            if (data) Beside(".balign 4");
            Leave();
        }
        else if (data) Beside(".balign 4");
    }

    /// <summary>Gives back the stack and puts an integer result where C# looks for it.</summary>
    private void Leave()
    {
        if (Result() == false && _registers.TryGetValue("rax", out string? rax) && rax != "0") Beside($"mov x0, x{rax}");
        if (Result() == true && _registers.TryGetValue("xmm0", out string? first) && first != "v0") Beside($"mov v0.16b, {first}.16b");
        if (_frame > 0) Beside($"add sp, sp, #{_frame}");
    }

    /// <summary>Gives the labels names that GNU's assembler takes: there a name with a dot in front may be one of its own words.</summary>
    private void Name()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AsmWord label in _text.Words.Where(w => w.Kind == AsmKind.Label && w.Operand < 0))
        {
            string name = Regex.Replace(label.Text.TrimStart('.'), "[^A-Za-z0-9_]", "_");
            // A number on its own is a label that can be there several times, and a register or an instruction would no longer be one.
            if (name.Length == 0 || char.IsDigit(name[0]) || AsmText.Means(name)) name = "at_" + name;
            string own = name;
            for (int i = 2; !used.Add(own); i++) own = $"{name}_{i}";
            _labels[label.Line] = own;
        }
    }

    /// <summary>The name of the label that a word means.</summary>
    /// <param name="word">Where it stands.</param><param name="label">The label as the text spells it.</param><returns>Its name in the translation; empty when it cannot be found.</returns>
    private string Goal(AsmWord word, string label)
    {
        if (_text.Stack.Place(label, word.Line) is { } line) return _labels[line];
        Refuse(word, $"nobody can tell which '{label}' is meant");
        return "";
    }

    /// <summary>Translates a line of data.</summary>
    /// <param name="directive">db, dd and so on.</param>
    /// <returns>True when there is data now behind which no instruction can stand at once: ARM64's are always at a multiple of 4.</returns>
    private bool Data(AsmWord directive)
    {
        // Only movaps and its kind want data at a rounder address, and their counterparts do not. Without it the text can stand anywhere.
        if (Regex.IsMatch(directive.Text, "^alignb?$", RegexOptions.IgnoreCase)) return false;
        string? kind = directive.Text.ToLowerInvariant() switch { "db" => ".byte", "dw" => ".hword", "dd" => ".word", "dq" => ".quad", _ => null };
        AsmWord[] words = [.. _text.Line(_line).Where(w => w.Operand >= 0 && w.Kind != AsmKind.Comment && !(w.Text == "," && !w.Address))];
        if (kind is null || _text.Own(_line) || words.Any(w => w.Kind is not (AsmKind.Number or AsmKind.Label or AsmKind.Punctuation)))
        {
            Refuse(directive, "this data is written in the assembler's own language, and only the assembler for x64 knows that one");
            return false;
        }
        var items = new List<string>();
        foreach (IGrouping<int, AsmWord> item in words.GroupBy(w => w.Operand))
        {
            AsmWord[] parts = [.. item];
            string first = parts[0].Text;
            if (parts.Length == 1 && first[0] is '\'' or '"') Letters(Encoding.UTF8.GetBytes(first.Substring(1, first.Length - 2)), kind switch { ".byte" => 1, ".hword" => 2, ".word" => 4, _ => 8 });
            else if (parts.All(w => w.Kind != AsmKind.Label) && Regex.IsMatch(string.Concat(parts.Select(w => w.Text)), @"^-?\d[\d_]*\.\d*(e[+-]?\d+)?$", RegexOptions.IgnoreCase) && kind is ".word" or ".quad")
            {
                string number = string.Concat(parts.Select(w => w.Text)).Replace("_", "");
                double value = double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
                // The nearest float to the number itself: by way of a double it may be the one beside it.
                items.Add(kind == ".quad" ? $"0x{BitConverter.DoubleToInt64Bits(value):x16}" : $"0x{BitConverter.ToUInt32(BitConverter.GetBytes(float.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture)), 0):x8}");
            }
            else if (parts.Any(w => w.Kind == AsmKind.Label) || parts.Length > 1) items.Add(string.Join(" ", parts.Select(w => w.Kind == AsmKind.Label ? Goal(w, w.Text) : w.Kind == AsmKind.Number ? $"{Value(w)}" : w.Text)));
            else items.Add($"{Value(parts[0])}");
        }
        if (items.Count > 0) Emit($"{kind} {string.Join(", ", items)}");
        return true;

        // Letters fill whole numbers, the first letter lowest, and what is left of the last number is zero.
        void Letters(byte[] letters, int size)
        {
            for (int at = 0; at < letters.Length; at += size) items.Add($"0x{Enumerable.Range(0, Math.Min(size, letters.Length - at)).Aggregate(0UL, (sum, i) => sum | (ulong)letters[at + i] << 8 * i):x}");
        }

        long Value(AsmWord word)
        {
            if (X64Line.Value(word.Text) is { } number) return number;
            Refuse(word, $"'{word.Text}' is no number that is known here");
            return 0;
        }
    }

    /// <summary>Adds one instruction.</summary><param name="line">It, with C# values as marks.</param>
    private void Emit(string line) => _lines.Add(AsmWriter.New(_origin, "    " + line));

    /// <summary>Adds one that the text needs as a whole.</summary><param name="line">It. No remark of the text is about it.</param>
    private void Beside(string line) => _lines.Add(AsmWriter.New(_origin, "    " + line, added: true));

    /// <summary>A register that nobody else has while this instruction is translated.</summary>
    /// <returns>x16, x17, and then whatever the text leaves free. C#'s values stay out of all that a translation names.</returns>
    private Place Temp()
    {
        if (_taken == _spare.Count) Refuse(_origin, "the text uses so many registers that none is left for what ARM64 needs in between");
        return new Place(_spare[_taken < _spare.Count ? _taken++ : 0]);
    }
}
