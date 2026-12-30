using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <content>Integers, jumps, the stack and memory that threads share.</content>
internal sealed partial class AsmArm64
{
    /// <summary>The marks for a division that x64 stops with an exception: by zero, and with a quotient that is too large. The build step makes C#'s exceptions of them.</summary>
    internal const string ByZero = "brk #0xf004", TooLarge = "brk #0xf005";

    /// <summary>How many operands the instructions take. Everything below can count on that, whatever somebody is just typing.</summary>
    private static readonly Dictionary<string, (int Least, int Most)> s_counts = Counts();

    /// <summary>Fills the table of the operands' numbers.</summary><returns>The table by instruction.</returns>
    private static Dictionary<string, (int, int)> Counts()
    {
        var table = new Dictionary<string, (int, int)>();
        void Add(string names, int least, int most)
        {
            foreach (string name in names.Split(' ')) table[name] = (least, most);
        }
        Add("mov movabs movzx movsx movsxd lea add sub adc sbb and or xor cmp test xchg xadd cmpxchg bt bts btr btc bsf bsr tzcnt lzcnt popcnt blsr blsi blsmsk movbe crc32 rol ror rcl rcr shl sal shr sar", 2, 2);
        Add("inc dec neg not mul div idiv bswap push pop call jmp prefetcht0 prefetcht1 prefetcht2 prefetchnta prefetchw loop jrcxz jecxz", 1, 1);
        Add("shld shrd andn mulx shlx shrx sarx rorx bzhi bextr", 3, 3);
        Add("imul", 1, 3);
        Add("nop", 0, 1);
        Add("cbw cwde cdqe cwd cdq cqo clc stc cmc cld pause mfence lfence sfence ud2 int3 endbr64 movsb movsw movsd movsq stosb stosw stosd stosq lodsb lodsw lodsd lodsq vzeroupper emms ret", 0, 0);
        return table;
    }

    /// <summary>Translates one instruction.</summary><param name="step">The instruction.</param>
    private void Step(X64Line step)
    {
        string name = step.Name;
        IReadOnlyList<X64Operand> all = step.Operands;
        bool text = name == "movsd" && all.Count > 0;
        if (!text && s_counts.TryGetValue(name, out (int Least, int Most) counts) && (all.Count < counts.Least || all.Count > counts.Most)) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        if (step.Prefix.Length > 0 && !(step.Prefix is "bnd" or "notrack")) { if (step.Prefix == "lock") Locked(step); else Repeated(step); return; }
        if (X64Flags.Condition(name) is { } condition) { Conditional(step, condition); return; }
        switch (name)
        {
            case "mov" or "movabs": Move(all[0], all[1]); break;
            case "movzx" or "movsx" or "movsxd": Extend(step, name != "movzx"); break;
            // Room on the stack was taken at the beginning, all of it.
            case "lea": if (all[0].Name != "rsp") Calculate(all[0], all[1]); break;
            case "add" or "sub" or "and" or "or" or "xor" or "cmp" or "test" or "adc" or "sbb": Arithmetic(step, name, all[1]); break;
            case "inc" or "dec" or "neg" or "not": Arithmetic(step, name, null); break;
            case "imul" or "mul" or "mulx": Multiply(step); break;
            case "div" or "idiv": Divide(step, name == "idiv"); break;
            case "shl" or "sal" or "shr" or "sar" or "shlx" or "shrx" or "sarx": Shift(step); break;
            case "rol" or "ror" or "rorx" or "rcl" or "rcr": Rotate(step); break;
            case "shld" or "shrd": Join(step, name == "shld"); break;
            case "bt" or "bts" or "btr" or "btc": Bit(step); break;
            case "bsf" or "bsr" or "tzcnt" or "lzcnt" or "popcnt": Count(step); break;
            case "andn" or "blsr" or "blsi" or "blsmsk": Mask(step); break;
            case "bswap" or "movbe": Turn(step); break;
            case "cbw" or "cwde" or "cdqe" or "cwd" or "cdq" or "cqo": Widen(name); break;
            case "xchg" or "xadd" or "cmpxchg": Exchange(step); break;
            case "crc32": Checksum(step); break;
            case "clc" or "stc" or "cmc": SetCarry(name); break;
            case "push" or "pop": Stack(step, name == "push"); break;
            case "call" or "jmp": Go(step, name == "call"); break;
            case "loop" or "jrcxz" or "jecxz": Around(step); break;
            case "ret" or "retn" or "retq": Return(); break;
            case "movsb" or "movsw" or "movsq" or "stosb" or "stosw" or "stosd" or "stosq" or "lodsb" or "lodsw" or "lodsd" or "lodsq": Text(name); break;
            case "movsd" when !text: Text(name); break;
            case "nop": Emit("nop"); break;
            // Flags that no text here can have changed, marks for the CPU's own protection, and a hint about registers that ARM64 does not have.
            case "cld" or "endbr64" or "vzeroupper": break;
            case "pause": Emit("yield"); break;
            case "mfence": Emit("dmb ish"); break;
            case "lfence": Emit("dmb ishld"); break;
            case "sfence": Emit("dmb ishst"); break;
            case "ud2": Emit("udf #0"); break;
            case "int3": Emit("brk #0"); break;
            case "prefetcht0" or "prefetcht1" or "prefetcht2" or "prefetchnta" or "prefetchw":
                if (all[0].Shape != X64Shape.Memory) { Refuse(step.Verb, "it is not written with the operands that it takes"); break; }
                Emit($"prfm {name switch { "prefetcht0" => "pldl1keep", "prefetcht1" => "pldl2keep", "prefetcht2" => "pldl3keep", "prefetchnta" => "pldl1strm", _ => "pstl1keep" }}, {Address(all[0], 8)}");
                break;
            default:
                if (!Vector(step)) Refuse(step.Verb, Regex.IsMatch(name, "^(cpuid|xgetbv|rdtscp?|rdpmc|rdrand|rdseed)$") ? $"{step.Verb.Text} asks an x64 CPU about itself, and ARM64 has other words for other answers"
                    : name is "syscall" or "sysenter" or "int" ? $"{step.Verb.Text} asks the system itself, and every system has its own numbers for that"
                    : Regex.IsMatch(name, "^v?r(cp|sqrt)[ps]s$") ? $"{step.Verb.Text} is a guess, and every CPU guesses something else" : $"no translation of {step.Verb.Text} is known here");
                break;
        }
    }

    /// <summary>mov: the one that copies, in all of its forms.</summary><param name="target">Where to.</param><param name="source">Where from.</param>
    private void Move(X64Operand target, X64Operand source)
    {
        int size = target.Size > 0 ? target.Size : source.Shape == X64Shape.Integer ? source.Size : 0;
        if (size == 0) { Refuse(target.Word, "nothing says how many bytes are meant"); return; }
        if (target.Shape != X64Shape.Integer || size < 4) { Finish(target, size, Read(source, size)); return; }
        Place home = Register(target);
        if (source.Shape == X64Shape.Number) Load(home, Number(source, size, whole: true), size);
        else if (source.Shape == X64Shape.Memory) Emit($"ldr {home[size]}, {Address(source, size)}");
        // A register to itself still clears the upper half when it is done with 32 bits, on both CPUs.
        else Emit($"mov {home[size]}, {Read(source, size)[size]}");
    }

    /// <summary>movzx and movsx: a few bytes become more.</summary><param name="step">The instruction.</param><param name="signed">Whether the highest bit goes on to the left.</param>
    private void Extend(X64Line step, bool signed)
    {
        X64Operand target = step.Operands[0], source = step.Operands[1];
        int from = source.Size, to = target.Size;
        if (from == 0) { Refuse(source.Word, "nothing says how many bytes are meant"); return; }
        if (target.Shape != X64Shape.Integer || !(source.Shape is X64Shape.Integer or X64Shape.Memory)) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        string letter = from == 1 ? "b" : from == 2 ? "h" : "w";
        // Zeros above 32 bits come with every write of 32, so the short name is enough for them. A long of C# has none.
        int width = signed && to == 8 ? 8 : 4;
        bool beside = to == 8 && !signed && target.Value is not null;
        Place home = beside ? Temp() : Begin(target, to);
        if (source.Shape == X64Shape.Memory) Emit(signed && !(from == 4 && to == 4) ? $"ldrs{letter} {home[width]}, {Address(source, from)}" : $"{Loads(from)} {home[4]}, {Address(source, from)}");
        else if (source.High) Emit($"{(signed ? "s" : "u")}bfx {home[width]}, {Register(source)[width]}, #8, #8");
        else Emit(from == 4 && !(signed && to == 8) ? $"mov {home[4]}, {Read(source, 4)[4]}" : $"{(signed ? "s" : "u")}xt{letter} {home[width]}, {Read(source, from)[4]}");
        if (to < 4 || beside) Finish(target, to, home);
    }

    /// <summary>The instructions that calculate with two numbers, or with one and itself, and what they do to the flags.</summary>
    /// <param name="step">The instruction, for its first operand.</param><param name="name">What to do: add, sub, and, or, xor, cmp, test, adc, sbb, inc, dec, neg or not.</param><param name="source">The second operand; null for the last four.</param>
    private void Arithmetic(X64Line step, string name, X64Operand? source)
    {
        X64Operand target = step.Operands[0];
        int size = Width(step);
        X64Flag made = Made(_line);
        bool flags = made != 0, writes = name is not ("cmp" or "test");
        if (size == 0) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        if (!(target.Shape is X64Shape.Integer or X64Shape.Memory) || source?.Shape == X64Shape.Vector) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        // Room on the stack was taken at the beginning, all of it.
        if (target.Name == "rsp" && writes) { if (flags) Refuse(step.Verb, "it calculates flags from the stack pointer"); return; }
        if (!writes && !flags) return;
        FlagForm form = flags ? _forms[_line] : FlagForm.Add;
        bool same = source is { IsRegister: true } && source.Name == target.Name && source.Shape == target.Shape && source.High == target.High;
        if (size < 4) { Narrow(step, name, source, size, made, form, same); return; }

        // The old way to make a register zero.
        if (same && name is "xor" or "sub")
        {
            Load(Register(target), 0, size);
            if (flags) Emit(form == FlagForm.Subtract ? "cmp wzr, wzr" : "tst wzr, wzr");
            return;
        }
        string? address = null;
        Place left;
        if (target.Shape == X64Shape.Memory)
        {
            address = Address(target, size);
            left = Temp();
            Emit($"ldr {left[size]}, {address}");
        }
        else left = Read(target, size);
        Place result = left;
        Operate(name, result, left, source, size, flags, form, same, writes);
        if (address is not null && writes) Emit($"str {result[size]}, {address}");
    }

    /// <summary>Calculates with 32 or 64 bits.</summary>
    /// <param name="name">What to do.</param><param name="result">The register for the result.</param><param name="left">The first number.</param><param name="source">The second one; null for inc and its kind.</param>
    /// <param name="size">4 or 8.</param><param name="flags">Whether somebody reads the flags.</param><param name="form">Where the readers look for them.</param><param name="same">Whether both numbers are the same register.</param><param name="writes">False for cmp and test, which only set flags.</param>
    private void Operate(string name, Place result, Place left, X64Operand? source, int size, bool flags, FlagForm form, bool same, bool writes)
    {
        string s = flags ? "s" : "";
        switch (name)
        {
            case "add" or "sub" or "cmp":
                long number = source!.Shape == X64Shape.Number ? Number(source, size) : 0;
                bool adds = name == "add";
                string right;
                if (source.Shape == X64Shape.Number && Adds(number)) right = $"#{number}";
                // Minus a negative number is plus. The flags are the same, the carry included: both CPUs calculate either in the same way.
                else if (source.Shape == X64Shape.Number && Adds(-number)) (adds, right) = (!adds, $"#{-number}");
                else right = Read(source, size)[size];
                Emit(writes ? $"{(adds ? "add" : "sub")}{s} {result[size]}, {left[size]}, {right}" : $"{(adds ? "cmn" : "cmp")} {left[size]}, {right}");
                if (flags && form != (name == "add" ? FlagForm.Add : FlagForm.Subtract)) Invert();
                break;
            case "and" or "test" or "or" or "xor":
                // ARM64 sets flags only behind and. That is enough for all of them: they depend on the result alone.
                long mask = source!.Shape == X64Shape.Number ? Number(source, size) : 0;
                bool direct = source.Shape == X64Shape.Number && Repeats(mask, size);
                string other = direct ? Spelled(mask, size) : same ? left[size] : Read(source, size)[size];
                if (name is "and" or "test" && flags && form == FlagForm.Add) { Emit(writes ? $"ands {result[size]}, {left[size]}, {other}" : $"tst {left[size]}, {other}"); break; }
                Place made = writes || same ? result : Temp();
                if (writes || !same) Emit($"{name switch { "or" => "orr", "xor" => "eor", _ => "and" }} {made[size]}, {left[size]}, {other}");
                if (flags) Emit(form == FlagForm.Subtract ? $"cmp {made[size]}, #0" : $"tst {made[size]}, {made[size]}");
                break;
            case "adc" or "sbb":
                bool plus = name == "adc";
                ArmCondition carry = _answers[_line];
                if (!plus && same && !flags && carry.Second is null) { Emit($"csetm {result[size]}, {carry.First}"); break; }
                Place addend = same ? left : Read(source!, size);
                if (plus && addend.Name == s_zero.Name && !flags && carry.Second is null) { Emit($"cinc {result[size]}, {left[size]}, {carry.First}"); break; }
                Carry(plus);
                Emit($"{(plus ? "adc" : "sbc")}{s} {result[size]}, {left[size]}, {addend[size]}");
                if (flags && form != (plus ? FlagForm.Add : FlagForm.Subtract)) Invert();
                break;
            case "neg":
                Emit($"neg{s} {result[size]}, {left[size]}");
                if (flags && form == FlagForm.Add) Invert();
                break;
            case "not": Emit($"mvn {result[size]}, {left[size]}"); break;
            default:
                bool older = flags && _flow.Kept(_line) != 0;
                Place before = older ? Temp() : default, behind = older ? Temp() : default;
                if (older) Emit($"mrs {before[8]}, nzcv");
                Emit($"{(name == "inc" ? "add" : "sub")}{s} {result[size]}, {left[size]}, #1");
                if (!older) break;
                // Zero, sign and overflow are this one's, the carry is still the older one.
                Emit($"mrs {behind[8]}, nzcv");
                Emit($"ubfx {before[8]}, {before[8]}, #29, #1");
                Emit($"bfi {behind[8]}, {before[8]}, #29, #1");
                Emit($"msr nzcv, {behind[8]}");
                break;
        }
    }

    /// <summary>Calculates with 8 or 16 bits, which ARM64 does with 32.</summary>
    /// <remarks>
    /// Above the numbers there may be anything, and for the result that does no harm. For the flags the numbers are moved up to the highest bits of 32: there the
    /// carry, the overflow and the sign of a small number are those of the large one.
    /// </remarks>
    /// <param name="step">The instruction, for its first operand.</param><param name="name">What to do.</param><param name="source">The second operand; null for inc and its kind.</param>
    /// <param name="size">1 or 2.</param><param name="made">The flags that somebody reads.</param><param name="form">Where the readers look for them.</param><param name="same">Whether both numbers are the same register.</param>
    private void Narrow(X64Line step, string name, X64Operand? source, int size, X64Flag made, FlagForm form, bool same)
    {
        X64Operand target = step.Operands[0];
        int up = 32 - 8 * size;
        bool writes = name is not ("cmp" or "test");
        if (form == FlagForm.Narrow && made != 0)
        {
            Place whole = Extended(target, size, true);
            long number = Number(source!, size);
            if (source!.Shape != X64Shape.Number) Emit($"cmp {whole[4]}, {Extended(source, size, true)[4]}");
            else Emit(Adds(number) ? $"cmp {whole[4]}, #{number}" : Adds(-number) ? $"cmn {whole[4]}, #{-number}" : $"cmp {whole[4]}, {Constant(number, 4)[4]}");
            return;
        }
        string? address = target.Shape == X64Shape.Memory ? Address(target, size) : null;
        Place left;
        if (address is null) left = Read(target, size);
        else
        {
            left = Temp();
            Emit($"{Loads(size)} {left[4]}, {address}");
        }
        // In place where nothing else is in the register. A part of one is made beside it and put in at the end.
        Place result = address is not null || (writes && target.Value is not null && !Looked(target)) ? left : Temp();
        bool moved = made != 0 && name is "add" or "sub" or "cmp" or "neg" or "inc" or "dec";
        if (!moved)
        {
            if (made != 0 && name is "adc" or "sbb") { Refuse(step.Verb, "somebody reads its flags, and with less than 32 bits ARM64 has no carry to begin with"); return; }
            Operate(name == "test" ? "and" : name, result, left, source, size, false, form, same, true);
            if (made != 0) Test();
        }
        else
        {
            Emit($"lsl {result[4]}, {left[4]}, #{up}");
            // A number with itself has been moved up already.
            string right = source is null ? "" : same ? result[4] : source.Shape == X64Shape.Number ? Constant(Number(source, size) << up, 4)[4] : $"{Read(source, size)[4]}, lsl #{up}";
            Emit(name switch
            {
                "cmp" => $"cmp {result[4]}, {right}",
                "neg" => $"negs {result[4]}, {result[4]}",
                "inc" or "dec" => $"{(name == "inc" ? "adds" : "subs")} {result[4]}, {result[4]}, {Constant(1L << up, 4)[4]}",
                _ => $"{name}s {result[4]}, {result[4]}, {right}",
            });
            if (form != (name == "add" ? FlagForm.Add : FlagForm.Subtract) && form != FlagForm.Rest) Invert();
            if (_flow.Kept(_line) != 0) Refuse(step.Verb, "it keeps an older carry, and with less than 32 bits ARM64 cannot do that");
            if (writes) Emit($"lsr {result[4]}, {result[4]}, #{up}");
        }
        if (writes) Finish(target, size, result, address);

        // Whether the lowest bits are zero is one instruction. The sign is asked for less often, and has to be brought up first.
        void Test()
        {
            if ((made & (X64Flag.Sign | X64Flag.Overflow)) == 0 && form == FlagForm.Add) { Emit($"tst {result[4]}, #0x{(1 << 8 * size) - 1:x}"); return; }
            Place high = Temp();
            Emit($"lsl {high[4]}, {result[4]}, #{up}");
            Emit(form == FlagForm.Subtract ? $"cmp {high[4]}, #0" : $"tst {high[4]}, {high[4]}");
        }
    }

    /// <summary>Turns the carry round, for a reader that several instructions lead to: it can only ask for one of the two ways.</summary>
    private void Invert()
    {
        Place place = Temp();
        Emit($"mrs {place[8]}, nzcv");
        Emit($"eor {place[8]}, {place[8]}, #0x20000000");
        Emit($"msr nzcv, {place[8]}");
    }

    /// <summary>Puts x64's carry where adc or sbc looks for it. Whoever calls this sets all flags right behind it.</summary>
    /// <param name="plus">True for adc, which wants it as it is; sbc wants it the other way round.</param>
    private void Carry(bool plus)
    {
        ArmCondition carry = _answers[_line];
        if (carry.Second is null && carry.First == (plus ? "hs" : "lo")) return;
        Place bit = Temp();
        Set(bit, carry);
        Emit(plus ? $"cmp {bit[4]}, #1" : $"cmp wzr, {bit[4]}");
    }

    /// <summary>Makes a register 1 when a condition holds, and otherwise 0.</summary><param name="place">The register.</param><param name="condition">One condition or two.</param>
    private void Set(Place place, ArmCondition condition)
    {
        Emit($"cset {place[4]}, {condition.First}");
        if (condition.Second is null) return;
        Emit(condition.Both ? $"csel {place[4]}, {place[4]}, wzr, {condition.Second}" : $"csinc {place[4]}, {place[4]}, wzr, {ArmCondition.Not(condition.Second)}");
    }

    /// <summary>jcc, setcc and cmovcc.</summary><param name="step">The instruction.</param><param name="number">Its condition's number.</param>
    private void Conditional(X64Line step, int number)
    {
        X64Operand target = step.Operands.Count > 0 ? step.Operands[0] : new X64Operand(X64Shape.Label, step.Verb);
        if (step.Operands.Count != (step.Name[0] == 'c' ? 2 : 1)) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        if (_tests.TryGetValue(_line, out X64Operand? looked))
        {
            string goal = Goal(target.Word, target.Name), register = Register(looked)[looked.Size];
            // Equal and its opposite, then the sign and its opposite: the odd numbers are the opposites.
            Emit(number / 2 == 2 ? $"{(number % 2 == 0 ? "cbz" : "cbnz")} {register}, {goal}" : $"{(number % 2 == 0 ? "tbnz" : "tbz")} {register}, #{8 * looked.Size - 1}, {goal}");
            return;
        }
        ArmCondition answer = _answers[_line];
        if (step.Name[0] == 'j')
        {
            if (target.Shape != X64Shape.Label) { Refuse(target.Word, "it goes to an address that only the run knows"); return; }
            string goal = Goal(target.Word, target.Name);
            if (answer.Second is not null && answer.Both)
            {
                Emit($"b.{ArmCondition.Not(answer.First)} 1f");
                Emit($"b.{answer.Second} {goal}");
                Mark("1");
                return;
            }
            Emit($"b.{answer.First} {goal}");
            if (answer.Second is not null) Emit($"b.{answer.Second} {goal}");
            return;
        }
        if (step.Name[0] == 's')
        {
            if (target.Shape == X64Shape.Integer && target.Size != 1) { Refuse(target.Word, "it writes one byte"); return; }
            Place bit = target.Value is not null ? Register(target) : Temp();
            Set(bit, answer);
            Finish(target, 1, bit);
            return;
        }
        // The other operand is read in any case, also from an address where nothing is: that is an exception on both CPUs.
        int size = target.Size;
        if (target.Shape != X64Shape.Integer || size < 2) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        Place other = Read(step.Operands[1], size), old = Register(target), home = size >= 4 ? old : Temp();
        int width = size == 8 ? 8 : 4;
        if (answer.Second is not null && answer.Both)
        {
            Place first = Temp();
            Emit($"csel {first[width]}, {other[width]}, {old[width]}, {answer.First}");
            Emit($"csel {home[width]}, {first[width]}, {old[width]}, {answer.Second}");
        }
        else
        {
            Emit($"csel {home[width]}, {other[width]}, {old[width]}, {answer.First}");
            if (answer.Second is not null) Emit($"csel {home[width]}, {other[width]}, {home[width]}, {answer.Second}");
        }
        if (size < 4) Finish(target, size, home);
    }

    /// <summary>A label for a few lines of the translation's own.</summary><param name="number">A number: such labels may be there as often as somebody likes, and 1f means the next one.</param>
    private void Mark(string number) => _lines.Add(AsmWriter.New(_origin, number + ":"));

    /// <summary>imul, mul and mulx.</summary><param name="step">The instruction.</param>
    private void Multiply(X64Line step)
    {
        IReadOnlyList<X64Operand> all = step.Operands;
        bool signed = step.Name == "imul", flags = Made(_line) != 0;
        string s = signed ? "s" : "u";
        if (step.Name == "mulx")
        {
            int half = all[0].Size;
            if (all[0].Shape != X64Shape.Integer || all[1].Shape != X64Shape.Integer || half < 4) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
            Place by = Read(all[2], half), upper = Temp(), one = Register("rdx");
            if (half == 8)
            {
                Emit($"umulh {upper[8]}, {one[8]}, {by[8]}");
                Emit($"mul {Register(all[1])[8]}, {one[8]}, {by[8]}");
            }
            else
            {
                Emit($"umull {upper[8]}, {one[4]}, {by[4]}");
                Emit($"mov {Register(all[1])[4]}, {upper[4]}");
                Emit($"lsr {upper[8]}, {upper[8]}, #32");
            }
            Emit($"mov {Register(all[0])[half]}, {upper[half]}");
            return;
        }
        int size = Width(step);
        if (size == 0) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        if (flags && size < 4) { Refuse(step.Verb, "somebody reads its flags, and that is translated for 32 and 64 bits only"); return; }
        if (all.Count == 1)
        {
            Place low = Register("rax");
            if (size == 1)
            {
                Place first = Temp(), second = Extended(all[0], 1, signed);
                Emit($"{s}xtb {first[4]}, {low[4]}");
                Emit($"mul {first[4]}, {first[4]}, {second[4]}");
                Emit($"bfxil {low[8]}, {first[8]}, #0, #16");
                return;
            }
            Place high = Register("rdx"), factor = size == 2 ? Extended(all[0], 2, signed) : Read(all[0], size), product = Temp();
            switch (size)
            {
                case 2:
                    Emit($"{s}xth {product[4]}, {low[4]}");
                    Emit($"mul {product[4]}, {product[4]}, {factor[4]}");
                    Emit($"bfxil {low[8]}, {product[8]}, #0, #16");
                    Emit($"lsr {product[4]}, {product[4]}, #16");
                    Emit($"bfxil {high[8]}, {product[8]}, #0, #16");
                    break;
                case 4:
                    Emit($"{s}mull {product[8]}, {low[4]}, {factor[4]}");
                    Emit($"mov {low[4]}, {product[4]}");
                    Emit($"lsr {high[8]}, {product[8]}, #32");
                    if (flags) Emit(signed ? $"cmp {product[8]}, {product[4]}, sxtw" : $"cmp {high[4]}, #0");
                    break;
                default:
                    Emit($"{s}mulh {product[8]}, {low[8]}, {factor[8]}");
                    Emit($"mul {low[8]}, {low[8]}, {factor[8]}");
                    Emit($"mov {high[8]}, {product[8]}");
                    if (flags) Emit(signed ? $"cmp {high[8]}, {low[8]}, asr #63" : $"cmp {high[8]}, #0");
                    break;
            }
            return;
        }

        X64Operand target = all[0];
        if (target.Shape != X64Shape.Integer || size == 1) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        Place a = all.Count == 2 ? Register(target) : Read(all[1], size), b = Read(all[all.Count - 1], size), home = Begin(target, size);
        if (!flags) Emit($"mul {home[size]}, {a[size]}, {b[size]}");
        else if (size == 4)
        {
            Place product = Temp();
            Emit($"smull {product[8]}, {a[4]}, {b[4]}");
            Emit($"mov {home[4]}, {product[4]}");
            Emit($"cmp {product[8]}, {product[4]}, sxtw");
        }
        else
        {
            Place upper = Temp();
            Emit($"smulh {upper[8]}, {a[8]}, {b[8]}");
            Emit($"mul {home[8]}, {a[8]}, {b[8]}");
            Emit($"cmp {upper[8]}, {home[8]}, asr #63");
        }
        if (size < 4) Finish(target, size, home);
    }

    /// <summary>What the upper half of a division's first number is known to be.</summary>
    private enum Upper
    {
        /// <summary>Nobody can tell from the text.</summary>
        Unknown,
        /// <summary>Zero: xor edx, edx stands in front.</summary>
        Zero,
        /// <summary>The sign of the lower half: cdq or cqo stands in front.</summary>
        Sign,
    }

    /// <summary>Looks upwards from a division for the instruction that has made the upper half of its first number.</summary>
    /// <param name="size">4 or 8.</param><returns>What it has made, as long as the way from there leads straight down.</returns>
    private Upper Half(int size)
    {
        bool low = false;
        for (int line = _line; _flow.Follows(line);)
        {
            line--;
            if (_flow.Steps[line] is not { } step) continue;
            IReadOnlyList<string> silent = AsmEffects.Silent(true, step.Name, step.Operands.Count).Writes;
            bool written = silent.Contains("rdx") || silent.Contains("*") || _text.Line(line).Any(w => w.Kind == AsmKind.Register && w.Written && _text.Whole(w.Text) == "rdx");
            if (written)
                return step.Name == (size == 8 ? "cqo" : "cdq") ? low ? Upper.Unknown : Upper.Sign
                    : step.Operands.Count == 2 && step.Operands[0] is { Shape: X64Shape.Integer, Size: >= 4, Name: "rdx" } && (step.Name is "xor" or "sub" ? step.Operands[1].Name == "rdx" && step.Operands[1].Size >= 4 : step.Name == "mov" && step.Operands[1] is { Shape: X64Shape.Number, Number: 0 }) ? Upper.Zero
                    : Upper.Unknown;
            low |= silent.Contains("rax") || _text.Line(line).Any(w => w.Kind == AsmKind.Register && w.Written && _text.Whole(w.Text) == "rax");
        }
        return Upper.Unknown;
    }

    /// <summary>div and idiv.</summary>
    /// <remarks>
    /// x64 divides a number of twice the size, and stops with an exception when the divisor is zero or the quotient does not fit. ARM64 divides numbers of the
    /// same size and never stops: a division by zero is zero there. So the questions are asked in front.
    /// </remarks>
    /// <param name="step">The instruction.</param><param name="signed">Whether the numbers have signs.</param>
    private void Divide(X64Line step, bool signed)
    {
        X64Operand source = step.Operands[0];
        int size = source.Size;
        string s = signed ? "s" : "u";
        if (size == 0 || !(source.Shape is X64Shape.Integer or X64Shape.Memory)) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        Place low = Register("rax");
        if (size < 4)
        {
            Place by = Extended(source, size, signed), number = Temp(), result = Temp();
            string part = size == 1 ? "b" : "h";
            if (size == 1) Emit($"{s}xth {number[4]}, {low[4]}");
            else
            {
                Emit($"lsl {number[4]}, {Register("rdx")[4]}, #16");
                Emit($"bfxil {number[4]}, {low[4]}, #0, #16");
            }
            Stop($"cbnz {by[4]}", ByZero);
            Emit($"{s}div {result[4]}, {number[4]}, {by[4]}");
            Emit($"cmp {result[4]}, {result[4]}, {s}xt{part}");
            Stop("b.eq", TooLarge);
            Emit($"msub {number[4]}, {result[4]}, {by[4]}, {number[4]}");
            if (size == 1) Emit($"bfi {result[4]}, {number[4]}, #8, #8");
            Emit($"bfxil {low[8]}, {result[8]}, #0, #16");
            if (size == 2) Emit($"bfxil {Register("rdx")[8]}, {number[8]}, #0, #16");
            return;
        }

        Place high = Register("rdx");
        Upper upper = Half(size);
        if (signed && size == 8 && upper != Upper.Sign) { Refuse(step.Verb, "it divides a number of 128 bits with a sign. With cqo right in front of it the number has 64"); return; }
        if (upper == (signed ? Upper.Sign : Upper.Zero))
        {
            Place by = Read(source, size), result = Temp();
            Stop($"cbnz {by[size]}", ByZero);
            if (signed)
            {
                // The smallest number divided by -1 has no counterpart above zero. One less than it is an overflow, which only that number has.
                Emit($"cmn {by[size]}, #1");
                Emit($"ccmp {low[size]}, #1, #0, eq");
                Stop("b.vc", TooLarge);
            }
            Emit($"{s}div {result[size]}, {low[size]}, {by[size]}");
            Emit($"msub {high[size]}, {result[size]}, {by[size]}, {low[size]}");
            Emit($"mov {low[size]}, {result[size]}");
            return;
        }
        if (size == 4)
        {
            // Both halves fit one register, and so does every quotient.
            Place by = Extended(source, 4, signed), number = Temp(), result = Temp();
            Stop($"cbnz {by[4]}", ByZero);
            Emit($"mov {number[4]}, {low[4]}");
            Emit($"orr {number[8]}, {number[8]}, {high[8]}, lsl #32");
            Emit($"{s}div {result[8]}, {number[8]}, {by[8]}");
            Emit($"cmp {result[8]}, {result[4]}, {s}xtw");
            Stop("b.eq", TooLarge);
            Emit($"msub {high[4]}, {result[4]}, {by[4]}, {number[4]}");
            Emit($"mov {low[4]}, {result[4]}");
            return;
        }

        // 128 bits by 64. Most of the time the upper half is zero all the same, and then ARM64's own division does it. Otherwise it is done by hand,
        // bit by bit: the number goes up by one bit, and where the divisor fits, it is taken away and the quotient gets a 1.
        {
            Place by = Read(source, 8), count = Temp(), part = Temp();
            if (by.Name == low.Name || by.Name == high.Name)
            {
                Place copy = Temp();
                Emit($"mov {copy[8]}, {by[8]}");
                by = copy;
            }
            Stop($"cbnz {by[8]}", ByZero);
            Emit($"cmp {high[8]}, {by[8]}");
            Stop("b.lo", TooLarge);
            Emit($"cbnz {high[8]}, 1f");
            Emit($"udiv {part[8]}, {low[8]}, {by[8]}");
            Emit($"msub {high[8]}, {part[8]}, {by[8]}, {low[8]}");
            Emit($"mov {low[8]}, {part[8]}");
            Emit("b 3f");
            Mark("1");
            Emit($"mov {count[4]}, #64");
            Mark("2");
            Emit($"adds {low[8]}, {low[8]}, {low[8]}");
            Emit($"adcs {high[8]}, {high[8]}, {high[8]}");
            Emit($"ccmp {high[8]}, {by[8]}, #2, lo");
            Emit($"csel {part[8]}, {by[8]}, xzr, hs");
            Emit($"cinc {low[8]}, {low[8]}, hs");
            Emit($"sub {high[8]}, {high[8]}, {part[8]}");
            Emit($"sub {count[4]}, {count[4]}, #1");
            Emit($"cbnz {count[4]}, 2b");
            Mark("3");
        }
    }

    /// <summary>Stops the text with an exception unless something is right.</summary><param name="right">A jump without its goal, which is taken when all is well.</param><param name="what">The instruction that stops.</param>
    private void Stop(string right, string what)
    {
        Emit($"{right}{(right.StartsWith("b.", StringComparison.Ordinal) ? " " : ", ")}9f");
        if (_frame > 0) Emit($"add sp, sp, #{_frame}");
        Emit(what);
        Mark("9");
    }

    /// <summary>shl, shr and sar, and their kin that leave the flags alone.</summary><param name="step">The instruction.</param>
    private void Shift(X64Line step)
    {
        IReadOnlyList<X64Operand> all = step.Operands;
        X64Operand target = all[0], count = all[all.Count - 1];
        int size = target.Size;
        X64Flag made = Made(_line);
        string verb = step.Name[1] == 'h' ? step.Name[2] == 'l' ? "lsl" : "lsr" : step.Name == "sal" ? "lsl" : "asr";
        if (size == 0) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        if (all.Count == 3)
        {
            if (target.Shape != X64Shape.Integer || count.Shape != X64Shape.Integer) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
            Place from = Read(all[1], size);
            Emit($"{verb} {Register(target)[size]}, {from[size]}, {Register(count)[size]}");
            return;
        }
        string? address = target.Shape == X64Shape.Memory ? Address(target, size) : null;
        Place value;
        if (address is null) value = Read(target, size);
        else
        {
            value = Temp();
            Emit($"{Loads(size)} {value[size]}, {address}");
        }
        int width = size == 8 ? 8 : 4;
        Place result = address is not null ? value : Begin(target, size);
        if (count.Shape == X64Shape.Integer)
        {
            // Both CPUs look at the lowest 5 or 6 bits of the count. With 8 and 16 bits x64 looks at 5, and everything may be pushed out.
            if (size < 4 && verb != "lsl") Emit($"{(verb == "asr" ? "s" : "u")}xt{(size == 1 ? "b" : "h")} {result[4]}, {value[4]}");
            Emit($"{verb} {result[width]}, {(size < 4 && verb != "lsl" ? result : value)[width]}, {Register(count)[width]}");
            Finish(target, size, result, address);
            return;
        }
        int number = (int)count.Number & (size == 8 ? 63 : 31), bits = 8 * size;
        if (count.Shape != X64Shape.Number) { Refuse(count.Word, "a shift takes its count from cl or from a number"); return; }
        // Shifting by nothing does nothing, but 32 bits still clear what is above them.
        if (number == 0) { if (size == 4 && address is null) Emit($"mov {result[4]}, {value[4]}"); return; }
        if (size < 4)
        {
            if (verb == "lsl") Emit($"lsl {result[4]}, {value[4]}, #{number}");
            else if (verb == "lsr") Emit(number >= bits ? $"mov {result[4]}, #0" : $"ubfx {result[4]}, {value[4]}, #{number}, #{bits - number}");
            else Emit($"sbfx {result[4]}, {value[4]}, #{Math.Min(number, bits - 1)}, #{bits - Math.Min(number, bits - 1)}");
            if (made != 0)
            {
                if ((made & (X64Flag.Carry | X64Flag.Overflow)) != 0) Refuse(step.Verb, "somebody reads the bit that it pushes out, and that is translated for 32 and 64 bits only");
                Place high = Temp();
                Emit($"lsl {high[4]}, {result[4]}, #{32 - bits}");
                Emit(_forms[_line] == FlagForm.Subtract ? $"cmp {high[4]}, #0" : $"tst {high[4]}, {high[4]}");
            }
            Finish(target, size, result, address);
            return;
        }
        bool carry = (made & X64Flag.Carry) != 0;
        FlagForm form = made != 0 ? _forms[_line] : FlagForm.Subtract;
        if (verb == "lsl" && (made & (X64Flag.Carry | X64Flag.Overflow)) != 0)
        {
            // The last step is an addition of the number to itself, and that leaves everything as x64's shift does.
            if (number > 1) Emit($"lsl {result[size]}, {value[size]}, #{number - 1}");
            Place half = number > 1 ? result : value;
            Emit($"adds {result[size]}, {half[size]}, {half[size]}");
            if (form == FlagForm.Subtract) Invert();
        }
        else if (carry)
        {
            Out(value, number - 1, form, () => Emit($"{verb} {result[size]}, {value[size]}, #{number}"), (made & ~X64Flag.Carry) != 0 ? result : null, size);
        }
        else
        {
            Emit($"{verb} {result[size]}, {value[size]}, #{number}");
            if (made != 0) Emit(form == FlagForm.Subtract ? $"cmp {result[size]}, #0" : $"tst {result[size]}, {result[size]}");
        }
        if (address is not null) Emit($"str {result[size]}, {address}");
    }

    /// <summary>Puts one bit of a register into the carry, and does something with the register in between.</summary>
    /// <param name="value">The register.</param><param name="bit">The bit's number.</param><param name="form">Where the readers look for the carry.</param>
    /// <param name="work">What to do as soon as the bit is safe.</param><param name="result">The result, when somebody also asks whether it is zero or negative; null otherwise.</param><param name="size">4 or 8.</param>
    private void Out(Place value, int bit, FlagForm form, Action work, Place? result, int size)
    {
        if (form == FlagForm.Bit)
        {
            Emit($"tst {value[size]}, {Spelled(1L << bit, size)}");
            work();
            return;
        }
        Place pushed = Temp();
        Emit($"ubfx {pushed[size]}, {value[size]}, #{bit}, #1");
        work();
        if (result is not { } whole) { Emit(form == FlagForm.Add ? $"cmp {pushed[4]}, #1" : $"cmp wzr, {pushed[4]}"); return; }
        // The result's own flags with the bit beside them: behind tst the carry is 0.
        Place all = Temp();
        Emit($"tst {whole[size]}, {whole[size]}");
        Emit($"mrs {all[8]}, nzcv");
        Emit($"orr {all[8]}, {all[8]}, {pushed[8]}, lsl #29");
        Emit($"msr nzcv, {all[8]}");
    }

    /// <summary>rol, ror, rorx, and the two that turn through the carry.</summary><param name="step">The instruction.</param>
    private void Rotate(X64Line step)
    {
        IReadOnlyList<X64Operand> all = step.Operands;
        X64Operand target = all[0], count = all[all.Count - 1];
        int size = target.Size, bits = 8 * size, width = size == 8 ? 8 : 4;
        bool left = step.Name is "rol" or "rcl", through = step.Name[1] == 'c';
        X64Flag made = Made(_line);
        if (size == 0) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        if (made != 0 && _flow.Kept(_line) != 0) { Refuse(step.Verb, "behind it both its own carry and older flags are read, and on ARM64 the flags of two instructions cannot live side by side"); return; }
        string? address = target.Shape == X64Shape.Memory ? Address(target, size) : null;
        Place value;
        if (address is not null)
        {
            value = Temp();
            Emit($"{Loads(size)} {value[size]}, {address}");
        }
        else value = Read(all.Count == 3 ? all[1] : target, size);
        Place result = address is not null ? value : Begin(target, size);
        int number = (int)count.Number & (size == 8 ? 63 : 31);
        if (through)
        {
            if (count.Shape == X64Shape.Number && number == 0) return;
            if (count.Shape != X64Shape.Number || number != 1 || size < 4) { Refuse(step.Verb, "it turns the carry through a number, and that is translated for one bit of 32 or 64"); return; }
            if (_flow.Kept(_line) != 0) { Refuse(step.Verb, "it keeps older flags, and ARM64 cannot do that"); return; }
            if (left)
            {
                // The number plus itself plus the carry.
                Carry(true);
                Emit($"adc{(made != 0 ? "s" : "")} {result[size]}, {value[size]}, {value[size]}");
            }
            else
            {
                Place high = Temp(), low = Temp();
                Set(high, _answers[_line]);
                if (made != 0) Emit($"ubfx {low[size]}, {value[size]}, #0, #1");
                Emit($"extr {result[size]}, {high[size]}, {value[size]}, #1");
                if (made != 0) Emit($"cmp {low[4]}, #1");
            }
            if (address is not null) Emit($"str {result[size]}, {address}");
            return;
        }
        if (count.Shape == X64Shape.Number && number == 0) { if ((size == 4 || all.Count == 3) && address is null) Emit($"mov {result[width]}, {value[width]}"); return; }
        if (size < 4)
        {
            // Four bytes or two halves in a row, all the same: then 32 bits can be turned round.
            result = Temp();
            Emit($"uxt{(size == 1 ? "b" : "h")} {result[4]}, {value[4]}");
            if (size == 1) Emit($"orr {result[4]}, {result[4]}, {result[4]}, lsl #8");
            Emit($"orr {result[4]}, {result[4]}, {result[4]}, lsl #16");
            value = result;
        }
        if (count.Shape == X64Shape.Number)
        {
            int right = left ? (bits - number % bits) % bits : number % bits;
            Emit(right == 0 ? $"mov {result[width]}, {value[width]}" : $"ror {result[width]}, {value[width]}, #{right}");
        }
        else
        {
            Place by = Register(count);
            if (left)
            {
                Place other = Temp();
                Emit($"neg {other[width]}, {by[width]}");
                by = other;
            }
            Emit($"ror {result[width]}, {value[width]}, {by[width]}");
        }
        if (made != 0)
        {
            // The bit that went round is the carry: the lowest one now, or the highest.
            Out(result, left ? 0 : bits - 1, _forms[_line], () => { }, null, width);
        }
        Finish(target, size, result, address);
    }

    /// <summary>shld and shrd: a shift that takes the bits for the gap from another register.</summary><param name="step">The instruction.</param><param name="left">True for shld.</param>
    private void Join(X64Line step, bool left)
    {
        X64Operand target = step.Operands[0], count = step.Operands[2];
        int size = Width(step), bits = 8 * size;
        if (size < 4 || step.Operands[1].Shape != X64Shape.Integer) { Refuse(step.Verb, "it is translated for 32 and 64 bits only"); return; }
        string? address = target.Shape == X64Shape.Memory ? Address(target, size) : null;
        Place value, other = Register(step.Operands[1]);
        if (address is null) value = Register(target);
        else
        {
            value = Temp();
            Emit($"ldr {value[size]}, {address}");
        }
        if (count.Shape == X64Shape.Number)
        {
            int number = (int)count.Number & (bits - 1);
            if (number == 0) { if (size == 4 && address is null) Emit($"mov {value[4]}, {value[4]}"); return; }
            Emit(left ? $"extr {value[size]}, {value[size]}, {other[size]}, #{bits - number}" : $"extr {value[size]}, {other[size]}, {value[size]}, #{number}");
        }
        else
        {
            // One step first and the rest behind it: together that is the number's width minus the count, also for a count of zero.
            Place by = Register(count), rest = Temp(), gap = Temp();
            Emit($"mvn {rest[size]}, {by[size]}");
            Emit($"{(left ? "lsr" : "lsl")} {gap[size]}, {other[size]}, #1");
            Emit($"{(left ? "lsr" : "lsl")} {gap[size]}, {gap[size]}, {rest[size]}");
            Emit($"{(left ? "lsl" : "lsr")} {value[size]}, {value[size]}, {by[size]}");
            Emit($"orr {value[size]}, {value[size]}, {gap[size]}");
        }
        if (Made(_line) != 0) Emit(_forms[_line] == FlagForm.Subtract ? $"cmp {value[size]}, #0" : $"tst {value[size]}, {value[size]}");
        if (address is not null) Emit($"str {value[size]}, {address}");
    }

    /// <summary>bt, bts, btr and btc: one bit goes to the carry, and the last three change it.</summary><param name="step">The instruction.</param>
    private void Bit(X64Line step)
    {
        X64Operand target = step.Operands[0], index = step.Operands[1];
        int size = Width(step);
        if (size < 4) { Refuse(step.Verb, "it is translated for 32 and 64 bits only"); return; }
        if (target.Shape == X64Shape.Memory && index.Shape != X64Shape.Number) { Refuse(step.Verb, "with an address and a register it reaches any bit in memory, and ARM64 has nothing like that"); return; }
        string? address = target.Shape == X64Shape.Memory ? Address(target, size) : null;
        Place value;
        if (address is null) value = Register(target);
        else
        {
            value = Temp();
            Emit($"ldr {value[size]}, {address}");
        }
        bool flags = Made(_line) != 0;
        string? change = step.Name switch { "bts" => "orr", "btr" => "bic", "btc" => "eor", _ => null };
        if (index.Shape == X64Shape.Number)
        {
            int number = (int)index.Number & (8 * size - 1);
            Action work = () => { if (change is not null) Emit(change == "bic" ? $"and {value[size]}, {value[size]}, {Spelled(size == 8 ? ~(1L << number) : (int)~(1L << number), size)}" : $"{change} {value[size]}, {value[size]}, {Spelled(size == 8 ? 1L << number : (int)(1L << number), size)}"); };
            if (flags) Out(value, number, _forms[_line], work, null, size);
            else work();
        }
        else
        {
            // The bit on its own, moved up as far as the count says: both CPUs look at its lowest 5 or 6 bits.
            Place one = Temp();
            if (change is not null || (flags && _forms[_line] == FlagForm.Bit))
            {
                Emit($"mov {one[size]}, #1");
                Emit($"lsl {one[size]}, {one[size]}, {Register(index)[size]}");
            }
            if (flags && _forms[_line] == FlagForm.Bit) Emit($"tst {value[size]}, {one[size]}");
            else if (flags)
            {
                Place bit = Temp();
                Emit($"lsr {bit[size]}, {value[size]}, {Register(index)[size]}");
                Emit($"and {bit[4]}, {bit[4]}, #1");
                Emit(_forms[_line] == FlagForm.Add ? $"cmp {bit[4]}, #1" : $"cmp wzr, {bit[4]}");
            }
            if (change is not null) Emit($"{change} {value[size]}, {value[size]}, {one[size]}");
        }
        if (address is not null && change is not null) Emit($"str {value[size]}, {address}");
    }

    /// <summary>Counts of zeros and ones.</summary><param name="step">bsf, bsr, tzcnt, lzcnt or popcnt.</param>
    private void Count(X64Line step)
    {
        X64Operand target = step.Operands[0];
        int size = target.Size;
        X64Flag made = Made(_line);
        if (target.Shape != X64Shape.Integer || size < 4) { Refuse(step.Verb, "it is translated for 32 and 64 bits only"); return; }
        Place home = Register(target), source = Read(step.Operands[1], size);
        // Whether the number is zero has to be asked before the result may take its place.
        if (step.Name is "tzcnt" or "lzcnt" && made == X64Flag.Carry) Emit($"cmp {source[size]}, #0");
        switch (step.Name)
        {
            case "lzcnt": Emit($"clz {home[size]}, {source[size]}"); break;
            case "tzcnt":
                Emit($"rbit {home[size]}, {source[size]}");
                Emit($"clz {home[size]}, {home[size]}");
                break;
            case "popcnt":
                // ARM64 counts in its vector registers, byte by byte.
                string vector = VectorTemp();
                Emit($"fmov {(size == 8 ? "d" : "s")}{vector}, {source[size]}");
                Emit($"cnt v{vector}.8b, v{vector}.8b");
                Emit($"addv b{vector}, v{vector}.8b");
                Emit($"fmov {home[size]}, {(size == 8 ? "d" : "s")}{vector}");
                break;
            default:
                // Of a zero these two know nothing, and leave the register as it was.
                Place found = Temp();
                if (step.Name == "bsf") Emit($"rbit {found[size]}, {source[size]}");
                Emit($"clz {found[size]}, {(step.Name == "bsf" ? found : source)[size]}");
                if (step.Name == "bsr") Emit($"eor {found[size]}, {found[size]}, #{8 * size - 1}");
                Emit($"cmp {source[size]}, #0");
                Emit($"csel {home[size]}, {home[size]}, {found[size]}, eq");
                return;
        }
        if (made == 0 || (made == X64Flag.Carry && step.Name != "popcnt")) return;
        if (step.Name != "popcnt" && made != X64Flag.Zero) { Refuse(step.Verb, "both of its flags are read, and on ARM64 they are two questions"); return; }
        Emit(_forms[_line] == FlagForm.Subtract ? $"cmp {home[size]}, #0" : $"tst {home[size]}, {home[size]}");
    }

    /// <summary>andn, and the three that work with the lowest one of a number.</summary><param name="step">The instruction.</param>
    private void Mask(X64Line step)
    {
        X64Operand target = step.Operands[0];
        int size = target.Size;
        X64Flag made = Made(_line);
        if (target.Shape != X64Shape.Integer || size < 4) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        Place home = Register(target);
        if (step.Name == "andn")
        {
            Place keep = Read(step.Operands[2], size), clear = Read(step.Operands[1], size);
            Emit($"{(made != 0 && _forms[_line] == FlagForm.Add ? "bics" : "bic")} {home[size]}, {keep[size]}, {clear[size]}");
            if (made != 0 && _forms[_line] == FlagForm.Subtract) Emit($"cmp {home[size]}, #0");
            return;
        }
        if ((made & X64Flag.Carry) != 0) { Refuse(step.Verb, "somebody reads its carry. Compare the number itself with zero for that"); return; }
        Place source = Read(step.Operands[1], size), other = Temp();
        Emit(step.Name == "blsi" ? $"neg {other[size]}, {source[size]}" : $"sub {other[size]}, {source[size]}, #1");
        Emit($"{(step.Name == "blsmsk" ? "eor" : "and")} {home[size]}, {source[size]}, {other[size]}");
        if (made != 0) Emit($"cmp {home[size]}, #0");
    }

    /// <summary>bswap and movbe: the bytes the other way round.</summary><param name="step">The instruction.</param>
    private void Turn(X64Line step)
    {
        X64Operand target = step.Operands[0], source = step.Operands[step.Operands.Count - 1];
        int size = Width(step);
        if (size < 2 || (size == 2 && step.Name == "bswap")) { Refuse(step.Verb, "it turns 32 or 64 bits round, and nothing is known about less"); return; }
        Place value = Read(source, size), result = target.Shape == X64Shape.Memory || size < 4 ? Temp() : Register(target);
        Emit($"{(size == 2 ? "rev16" : "rev")} {result[size]}, {value[size]}");
        if (target.Shape == X64Shape.Memory || size < 4) Finish(target, size, result);
    }

    /// <summary>The instructions that extend rax, or put its sign into rdx.</summary><param name="name">Which one.</param>
    private void Widen(string name)
    {
        Place low = Register("rax");
        switch (name)
        {
            case "cbw":
                Place wide = Temp();
                Emit($"sxtb {wide[4]}, {low[4]}");
                Emit($"bfxil {low[8]}, {wide[8]}, #0, #16");
                break;
            case "cwde": Emit($"sxth {low[4]}, {low[4]}"); break;
            case "cdqe": Emit($"sxtw {low[8]}, {low[4]}"); break;
            case "cdq": Emit($"asr {Register("rdx")[4]}, {low[4]}, #31"); break;
            case "cqo": Emit($"asr {Register("rdx")[8]}, {low[8]}, #63"); break;
            default:
                Place sign = Temp();
                Emit($"sbfx {sign[4]}, {low[4]}, #15, #1");
                Emit($"bfxil {Register("rdx")[8]}, {sign[8]}, #0, #16");
                break;
        }
    }

    /// <summary>xchg, xadd and cmpxchg between registers. With memory they are done as one, see <see cref="Locked"/>.</summary><param name="step">The instruction.</param>
    private void Exchange(X64Line step)
    {
        X64Operand target = step.Operands[0], source = step.Operands[1];
        // xchg takes its operands in either order, and with memory it is locked without saying so.
        if (step.Name == "xchg" && source.Shape == X64Shape.Memory) (target, source) = (source, target);
        if (target.Shape == X64Shape.Memory) { Locked(step); return; }
        int size = target.Size;
        if (target.Shape != X64Shape.Integer || source.Shape != X64Shape.Integer) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        if (step.Name == "xchg")
        {
            if (target.Name == source.Name && target.High == source.High) { if (size == 4) Emit($"mov {Register(target)[4]}, {Register(target)[4]}"); return; }
            Place old = Temp();
            Emit(target.High ? $"ubfx {old[4]}, {Register(target)[4]}, #8, #8" : $"mov {old[size]}, {Register(target)[size]}");
            Finish(target, size, Read(source, size));
            Finish(source, size, old);
            return;
        }
        if (size < 4) { Refuse(step.Verb, "it is translated for 32 and 64 bits only"); return; }
        Place left = Register(target), right = Register(source);
        bool flags = Made(_line) != 0;
        if (step.Name == "xadd")
        {
            Place sum = Temp();
            Emit($"add{(flags ? "s" : "")} {sum[size]}, {left[size]}, {right[size]}");
            Emit($"mov {right[size]}, {left[size]}");
            Emit($"mov {left[size]}, {sum[size]}");
            if (flags && _forms[_line] == FlagForm.Subtract) Invert();
            return;
        }
        // rax and the target are the same: the source goes to the target. Otherwise the target goes to rax. The one that gets nothing keeps all of its 64 bits, also
        // when only 32 are compared.
        Place expected = Register("rax"), found = Temp(), given = right;
        Emit($"mov {found[size]}, {left[size]}");
        if (size == 4 && !left.Value)
        {
            given = Temp();
            Emit($"mov {given[4]}, {right[4]}");
        }
        int width = left.Value ? size : 8;
        Emit($"cmp {expected[size]}, {found[size]}");
        Emit($"csel {left[width]}, {given[width]}, {left[width]}, eq");
        if (left.Name != expected.Name) Emit($"csel {expected[8]}, {expected[8]}, {found[8]}, eq");
        if (flags && _forms[_line] == FlagForm.Add) Invert();
    }

    /// <summary>Instructions that change memory in one piece, whatever other threads do meanwhile.</summary>
    /// <remarks>
    /// The old way of ARM64, which every CPU knows: load and remember, store if nobody else has stored meanwhile, otherwise once more. The barrier behind it is what C#'s own
    /// Interlocked has there.
    /// </remarks>
    /// <param name="step">An instruction with lock, or one that is locked anyway.</param>
    private void Locked(X64Line step)
    {
        string name = step.Name;
        X64Operand target = step.Operands.Count > 0 ? step.Operands[0] : new X64Operand(X64Shape.Number, step.Verb);
        X64Operand? source = step.Operands.Count > 1 ? step.Operands[1] : null;
        if (name == "xchg" && source?.Shape == X64Shape.Memory) (target, source) = (source, target);
        if (target.Shape != X64Shape.Memory || !(name is "add" or "sub" or "and" or "or" or "xor" or "inc" or "dec" or "neg" or "not" or "xchg" or "xadd" or "cmpxchg")) { Refuse(step.Verb, "nothing is known here about lock in front of it"); return; }
        int size = target.Size > 0 ? target.Size : source?.Shape == X64Shape.Integer ? source.Size : 0;
        if (size == 0) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        X64Flag made = Made(_line);
        // Whether the two were equal can be read behind a byte as well: that is what a lock of one byte asks.
        if (made != 0 && size < 4 && !(name == "cmpxchg" && (made & ~(X64Flag.Zero | X64Flag.Carry)) == 0)) { Refuse(step.Verb, "somebody reads its flags, and that is translated for 32 and 64 bits only"); return; }
        if (made != 0 && _flow.Kept(_line) != 0) { Refuse(step.Verb, "it keeps an older carry, and ARM64 cannot do that"); return; }
        bool shared = step.Prefix == "lock" || name == "xchg";
        string address = Address(target, size, plain: true), part = size == 1 ? "b" : size == 2 ? "h" : "";
        int width = size == 8 ? 8 : 4;
        // What it takes is ready before the loop begins: between the load and the store there may be nothing that goes to memory.
        Place given = source is null ? s_zero : Read(source, size), old = Temp(), now = Temp(), failed = Temp();
        if (name == "cmpxchg")
        {
            Place expected = Register("rax"), compared = expected;
            if (size < 4)
            {
                compared = now;
                Emit($"uxt{part} {compared[4]}, {expected[4]}");
            }
            Mark("1");
            Emit($"{(shared ? "ldaxr" : "ldr")}{part} {old[width]}, {address}");
            Emit($"cmp {compared[width]}, {old[width]}");
            Emit("b.ne 2f");
            if (shared)
            {
                Emit($"stlxr{part} {failed[4]}, {given[width]}, {address}");
                Emit($"cbnz {failed[4]}, 1b");
            }
            else Emit($"str{part} {given[width]}, {address}");
            Mark("2");
            if (shared) Emit("dmb ish");
            if (size < 4) Finish(new X64Operand(X64Shape.Integer, step.Verb) { Name = "rax", Size = size }, size, old);
            else Emit($"csel {expected[8]}, {expected[8]}, {old[8]}, eq");
            if (made != 0 && _forms[_line] == FlagForm.Add) Invert();
            return;
        }
        Mark("1");
        Emit($"{(shared ? "ldaxr" : "ldr")}{part} {old[width]}, {address}");
        string? change = name switch
        {
            "add" or "xadd" => $"add {now[width]}, {old[width]}, {given[width]}",
            "sub" => $"sub {now[width]}, {old[width]}, {given[width]}",
            "and" => $"and {now[width]}, {old[width]}, {given[width]}",
            "or" => $"orr {now[width]}, {old[width]}, {given[width]}",
            "xor" => $"eor {now[width]}, {old[width]}, {given[width]}",
            "inc" => $"add {now[width]}, {old[width]}, #1",
            "dec" => $"sub {now[width]}, {old[width]}, #1",
            "neg" => $"neg {now[width]}, {old[width]}",
            "not" => $"mvn {now[width]}, {old[width]}",
            _ => null,
        };
        if (change is not null) Emit(change);
        Place put = change is null ? given : now;
        if (shared)
        {
            Emit($"stlxr{part} {failed[4]}, {put[width]}, {address}");
            Emit($"cbnz {failed[4]}, 1b");
            Emit("dmb ish");
        }
        else Emit($"str{part} {put[width]}, {address}");
        if (made != 0)
        {
            // The same calculation once more, for its flags: the numbers are still there.
            FlagForm form = _forms[_line];
            Emit(name switch
            {
                "add" or "xadd" => $"cmn {old[width]}, {given[width]}",
                "sub" => $"cmp {old[width]}, {given[width]}",
                "neg" => $"cmp {s_zero[width]}, {old[width]}",
                "inc" => $"cmn {old[width]}, #1",
                "dec" => $"cmp {old[width]}, #1",
                _ => form == FlagForm.Add ? $"tst {now[width]}, {now[width]}" : $"cmp {now[width]}, #0",
            });
            if (name is "add" or "xadd" && form == FlagForm.Subtract || name is "sub" or "neg" && form == FlagForm.Add) Invert();
        }
        if (name is "xadd" or "xchg") Finish(source!, size, old);
    }

    /// <summary>crc32: the checksum that both CPUs calculate in one instruction, with the same polynomial.</summary><param name="step">The instruction.</param>
    private void Checksum(X64Line step)
    {
        X64Operand target = step.Operands[0], source = step.Operands[1];
        if (target.Shape != X64Shape.Integer || target.Size < 4 || source.Size == 0) { Refuse(step.Verb, "nothing says how many bytes are meant"); return; }
        string sum = target.Value is { Size: 8 } ? "" : Register(target)[4];
        Place value = Read(source, source.Size);
        string letter = source.Size switch { 1 => "b", 2 => "h", 4 => "w", _ => "x" };
        if (sum.Length > 0) { Emit($"crc32c{letter} {sum}, {sum}, {value[source.Size]}"); return; }
        // A long of C# has no shorter name, and the instruction wants one.
        Place half = Temp();
        Emit($"mov {half[8]}, {Register(target)[8]}");
        Emit($"crc32c{letter} {half[4]}, {half[4]}, {value[source.Size]}");
        Emit($"mov {Register(target)[8]}, {half[8]}");
    }

    /// <summary>clc, stc and cmc.</summary><param name="name">Which one.</param>
    private void SetCarry(string name)
    {
        if (Made(_line) == 0) return;
        if (_flow.Kept(_line) != 0) { Refuse(_origin, "behind it older flags are read as well, and on ARM64 the flags of two instructions cannot live side by side"); return; }
        bool add = _forms[_line] == FlagForm.Add;
        if (name != "cmc") { Emit((name == "stc") == add ? "cmp wzr, wzr" : "cmn wzr, wzr"); return; }
        Place bit = Temp();
        Set(bit, _answers[_line]);
        Emit(add ? $"cmp wzr, {bit[4]}" : $"cmp {bit[4]}, #1");
    }

    /// <summary>push and pop: a place in the part of the stack that was taken at the beginning.</summary><param name="step">The instruction.</param><param name="down">True for push.</param>
    private void Stack(X64Line step, bool down)
    {
        X64Operand operand = step.Operands[0];
        int slot = _frame - _flow.Level(_line) - (down ? 8 : 0);
        string place = $"[sp{(slot == 0 ? "" : $", #{slot}")}]";
        if (operand.Shape is X64Shape.Vector or X64Shape.Label || (operand.IsRegister && operand.Size != 8)) { Refuse(step.Verb, "it is not written with the operands that it takes"); return; }
        if (down) { Emit($"str {Read(operand, 8)[8]}, {place}"); return; }
        if (operand.Shape == X64Shape.Integer) { Emit($"ldr {Register(operand)[8]}, {place}"); return; }
        if (operand.Base?.Name == "rsp" || operand.Index?.Name == "rsp") { Refuse(operand.Word, "x64 moves the stack pointer before it calculates this address, which nobody expects"); return; }
        Place value = Temp();
        Emit($"ldr {value[8]}, {place}");
        Finish(operand, 8, value);
    }

    /// <summary>call and jmp.</summary><param name="step">The instruction.</param><param name="call">True for call.</param>
    private void Go(X64Line step, bool call)
    {
        X64Operand target = step.Operands[0];
        if (_text.Stack.Targets(_line).Any())
        {
            string goal = Goal(target.Word, target.Name);
            if (!call) { Emit($"b {goal}"); return; }
            // On x64 the way back lies on the stack. Here it is in x30, and a subroutine that calls another one keeps its own where x64 has it.
            int home = _flow.Home(_line);
            string kept = $"[sp{(home == _frame ? "" : $", #{_frame - home}")}]";
            if (home > 0) Emit($"str x30, {kept}");
            Emit($"bl {goal}");
            if (home > 0) Emit($"ldr x30, {kept}");
            return;
        }
        if (_flow.Home(_line) > 0) Refuse(step.Verb, "it calls a function from a subroutine of the text's own");
        Place function = Read(target, 8);
        Values(step, target);
        if (!call)
        {
            if (_frame > 0) Emit($"add sp, sp, #{_frame}");
            Emit($"br {function[8]}");
            return;
        }
        Emit($"blr {function[8]}");
        // A result comes in x0, which a text may need for its first value again.
        if (_registers.TryGetValue("rax", out string? rax) && rax != "0") Emit($"mov x{rax}, x0");
    }

    /// <summary>Checks what a called function gets. In registers it is already where ARM64 wants it; on the stack nobody would find it.</summary>
    /// <param name="step">The call.</param><param name="target">The function.</param>
    private void Values(X64Line step, X64Operand target)
    {
        if (target.Value?.Type is IFunctionPointerTypeSymbol { Signature: { } signature })
        {
            AsmOperand[] values = [.. signature.Parameters.Select(p => new AsmOperand(p.Name, p.RefKind == RefKind.None ? p.Type : _text.Pointer, null))];
            if (values.Any(v => v.Size == 0) || (!signature.ReturnsVoid && !signature.ReturnsByRef && new AsmOperand("", signature.ReturnType, null).Size == 0))
                Refuse(target.Word, $"'{target.Name}' takes or returns something that is no number and no pointer, and the two CPUs do not agree about where that goes");
            else if (values.Count(v => !v.Vector) > s_in.Length || values.Count(v => v.Vector) > 8) Refuse(target.Word, $"'{target.Name}' takes more values than there are registers for them on x64, and ARM64 looks for the others somewhere else");
        }
        // Without its type nobody can tell whether what lies on the stack is meant for the function.
        else if (_flow.Level(_line) > 0) Refuse(target.Word, $"nobody can see whether the function takes something from the stack, where ARM64 would look for it somewhere else. Give it a C# variable with its type: delegate* unmanaged<int, int> {(target.Value is null ? "f" : target.Name)}");
    }

    /// <summary>ret: of a subroutine, or of the C# method.</summary>
    private void Return()
    {
        if (_flow.Home(_line) == 0) Leave();
        Emit("ret");
    }

    /// <summary>loop, and the jumps that ask rcx itself.</summary><param name="step">The instruction.</param>
    private void Around(X64Line step)
    {
        X64Operand target = step.Operands[0];
        if (target.Shape != X64Shape.Label) { Refuse(target.Word, "it goes to an address that only the run knows"); return; }
        Place count = Register("rcx");
        if (step.Name == "loop") Emit($"sub {count[8]}, {count[8]}, #1");
        Emit($"{(step.Name == "loop" ? "cbnz" : "cbz")} {count[step.Name == "jecxz" ? 4 : 8]}, {Goal(target.Word, target.Name)}");
    }

    /// <summary>The instructions that walk along memory: movsb, stosd, lodsq and so on, each of them once.</summary><param name="name">Which one. The direction flag is always 0 where C# runs.</param>
    private void Text(string name)
    {
        int size = name[4] switch { 'b' => 1, 'w' => 2, 'd' => 4, _ => 8 };
        X64Operand rax = new(X64Shape.Integer, _origin) { Name = "rax", Size = size };
        if (name.StartsWith("stos", StringComparison.Ordinal)) { Emit($"{Stores(size)} {Register("rax")[size]}, [{Register("rdi")[8]}], #{size}"); return; }
        Place value = name[0] == 'l' ? Begin(rax, size) : Temp();
        Emit($"{Loads(size)} {value[size]}, [{Register("rsi")[8]}], #{size}");
        if (name[0] == 'l') { if (size < 4) Finish(rax, size, value); }
        else Emit($"{Stores(size)} {value[size]}, [{Register("rdi")[8]}], #{size}");
    }

    /// <summary>rep in front of movs and stos: the same as often as rcx says.</summary><param name="step">The instruction.</param>
    private void Repeated(X64Line step)
    {
        if (!Regex.IsMatch(step.Name, "^(movs|stos)[bwdq]$") || !Regex.IsMatch(step.Prefix, "^rep[ez]?$") || step.Operands.Count > 0)
        {
            // "rep ret" was made for an old CPU, and repeats nothing.
            if (_text.Returns(step.Verb)) Return();
            else Refuse(step.Verb, $"nothing is known here about {step.Prefix} in front of it");
            return;
        }
        Place count = Register("rcx");
        Emit($"cbz {count[8]}, 2f");
        Mark("1");
        Text(step.Name);
        Emit($"sub {count[8]}, {count[8]}, #1");
        Emit($"cbnz {count[8]}, 1b");
        Mark("2");
    }
}
