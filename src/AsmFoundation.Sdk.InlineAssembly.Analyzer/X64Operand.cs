using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>What kind of thing an operand is.</summary>
internal enum X64Shape
{
    /// <summary>An integer register, or a C# value in one.</summary>
    Integer,
    /// <summary>A vector register, or a floating-point value of C# in one.</summary>
    Vector,
    /// <summary>A place in memory.</summary>
    Memory,
    /// <summary>A number that stands in the text.</summary>
    Number,
    /// <summary>A place in the text itself, for a jump or a call.</summary>
    Label,
}

/// <summary>One operand of an x64 instruction, taken apart, so that a translator need not read text any more.</summary>
/// <param name="shape">What it is.</param><param name="word">Its first word, for messages.</param>
internal sealed class X64Operand(X64Shape shape, AsmWord word)
{
    /// <summary>What it is.</summary>
    public X64Shape Shape { get; } = shape;
    /// <summary>Its first word, for messages.</summary>
    public AsmWord Word { get; } = word;
    /// <summary>Its size in bytes: 1 to 8 for integers, 4 or 8 for a floating-point value of C#, 16 or 32 for a vector register. For memory what the text says, 0 when it says nothing; the other operand decides then.</summary>
    public int Size { get; set; }
    /// <summary>A register's 64-bit or vector name, a C# value's name, or a label's.</summary>
    public string Name { get; set; } = "";
    /// <summary>The C# value behind it; null for the text's own registers and for everything else.</summary>
    public AsmOperand? Value { get; set; }
    /// <summary>Whether it is the second byte of a register: ah, bh, ch or dh.</summary>
    public bool High { get; set; }
    /// <summary>Memory: the register that the address begins with; null without one.</summary>
    public X64Operand? Base { get; set; }
    /// <summary>Memory: the register that is multiplied and added; null without one.</summary>
    public X64Operand? Index { get; set; }
    /// <summary>Memory: what the index is multiplied by, 1, 2, 4 or 8.</summary>
    public int Scale { get; set; } = 1;
    /// <summary>Memory: the label that the address begins with; null without one.</summary>
    public string? Label { get; set; }
    /// <summary>A number's value, or the distance that is added to an address.</summary>
    public long Number { get; set; }

    /// <summary>Whether the operand is a register, of the text's own or with a C# value in it.</summary>
    public bool IsRegister => Shape is X64Shape.Integer or X64Shape.Vector;
}

/// <summary>One line of x64 assembly, taken apart: an instruction with its prefix and its operands.</summary>
internal sealed class X64Line
{
    /// <summary>x64's words for sizes in front of an address, in bytes.</summary>
    private static readonly Dictionary<string, int> s_sizes = new(StringComparer.OrdinalIgnoreCase) { ["byte"] = 1, ["word"] = 2, ["dword"] = 4, ["qword"] = 8, ["oword"] = 16, ["xmmword"] = 16, ["yword"] = 32 };

    /// <summary>The instruction.</summary>
    public AsmWord Verb { get; }
    /// <summary>The instruction's name in lower case.</summary>
    public string Name => Verb.Instruction;
    /// <summary>What stands in front of it, in lower case: lock, rep and their kind; empty without one.</summary>
    public string Prefix { get; } = "";
    /// <summary>Its operands from left to right.</summary>
    public IReadOnlyList<X64Operand> Operands { get; }
    /// <summary>Why the line cannot be read; null when it can. It is no mistake of the text then, only more than this knows.</summary>
    public AsmObstacle? Refusal { get; private set; }

    /// <summary>Takes a line apart.</summary>
    /// <param name="text">The text.</param><param name="number">The line, counted from 0. It has an instruction.</param>
    public X64Line(AsmText text, int number)
    {
        Verb = text.Stack.Verb(number);
        AsmWord[] words = [.. text.Line(number).Where(w => w.Kind != AsmKind.Comment)];
        if (words.FirstOrDefault(w => w.Kind == AsmKind.Instruction) is { Text: not null } first && first.At != Verb.At) Prefix = first.Text.ToLowerInvariant();
        var operands = new List<X64Operand>();
        int count = text.Count(number);
        for (int i = 0; i < count; i++)
        {
            // The commas between the operands belong to the one in front of them.
            List<AsmWord> own = [.. words.Where(w => w.Operand == i && !(w.Text == "," && !w.Address))];
            if (own.Count == 0) { Refuse(Verb, "an operand is missing"); break; }
            operands.Add(Read(text, own));
        }
        Operands = operands;
    }

    /// <summary>Notes the first reason why the line cannot be read.</summary>
    /// <param name="word">Where it is.</param><param name="why">What it is.</param>
    private void Refuse(AsmWord word, string why) => Refusal ??= new AsmObstacle(word, why);

    /// <summary>Reads one operand.</summary>
    /// <param name="text">The text.</param><param name="words">Its words, at least one.</param>
    /// <returns>The operand; something of the right kind also when it cannot be read, because <see cref="Refusal"/> says so.</returns>
    private X64Operand Read(AsmText text, List<AsmWord> words)
    {
        int size = 0;
        AsmWord start = words[0];
        while (words.Count > 1 && words[0].Kind == AsmKind.Word)
        {
            if (s_sizes.TryGetValue(words[0].Text, out int stated)) size = stated;
            words.RemoveAt(0);
        }
        int open = words.FindIndex(w => w.Text == "["), close = words.FindIndex(w => w.Text == "]");
        if (open < 0)
        {
            if (words.Any(w => w.Text is "{" or "}")) Refuse(start, "it uses masks or rounding of AVX-512, which ARM64 does not have in this form");
            if (words.Count == 1 && words[0].Kind is AsmKind.Register or AsmKind.Operand) return Register(text, words[0]);
            if (words.Count == 1 && words[0].Kind == AsmKind.Label) return new X64Operand(X64Shape.Label, start) { Name = words[0].Text };
            Sum number = Expression(text, words);
            if (number.Registers.Count > 0 || number.Labels.Count > 0) Refuse(start, "this operand is calculated from more than numbers");
            return new X64Operand(X64Shape.Number, start) { Number = number.Constant, Size = size };
        }
        if (close < open || close != words.Count - 1 || open != 0)
        {
            Refuse(start, "this address is written in a way that is not known here");
            return new X64Operand(X64Shape.Memory, start) { Size = size };
        }
        List<AsmWord> inside = words.GetRange(1, words.Count - 2);
        if (inside.Any(w => w.Text == ":")) Refuse(start, "it uses a segment register, which ARM64 does not have");
        inside.RemoveAll(w => w.Kind == AsmKind.Word);
        Sum sum = Expression(text, inside);
        var memory = new X64Operand(X64Shape.Memory, start) { Size = size, Number = sum.Constant };
        if (sum.Labels.Count > 1 || sum.Labels.Any(l => l.Sign < 0)) Refuse(start, "this address is calculated from more than one label");
        memory.Label = sum.Labels.Count > 0 ? sum.Labels[0].Name : null;
        foreach ((X64Operand register, long times) in sum.Registers)
        {
            if (register.Shape != X64Shape.Integer) Refuse(register.Word, "it gathers from several addresses at once");
            // [rax*3] is short for [rax + rax*2], and so for 5 and 9.
            if (times is 3 or 5 or 9 && memory.Base is null && memory.Index is null) (memory.Base, memory.Index, memory.Scale) = (register, register, (int)times - 1);
            else if (times == 1 && memory.Base is null) memory.Base = register;
            else if (times is 1 or 2 or 4 or 8 && memory.Index is null) (memory.Index, memory.Scale) = (register, (int)times);
            else Refuse(register.Word, "no address can be calculated like this");
        }
        return memory;
    }

    /// <summary>Reads a register or a C# value.</summary>
    /// <param name="text">The text.</param><param name="word">The word.</param>
    /// <returns>The operand with its size.</returns>
    private X64Operand Register(AsmText text, AsmWord word)
    {
        if (word.Kind == AsmKind.Operand && text.Named(word) is { } value) return new X64Operand(value.Vector ? X64Shape.Vector : X64Shape.Integer, word) { Name = word.Text, Value = value, Size = value.Size };
        string name = word.Text.ToLowerInvariant(), whole = text.Whole(name);
        if (whole.StartsWith("xmm", StringComparison.Ordinal)) return new X64Operand(X64Shape.Vector, word) { Name = whole, Size = name[0] switch { 'x' => 16, 'y' => 32, _ => 64 } };
        if (!Regex.IsMatch(whole, "^r([a-ds][xip]|bp|\\d+)$")) Refuse(word, $"ARM64 has nothing like {word.Text}");
        bool high = Regex.IsMatch(name, "^[abcd]h$");
        int size = high ? 1 : name == whole ? 8 : Regex.IsMatch(name, "^(e[a-z]+|r\\d+d)$") ? 4 : Regex.IsMatch(name, "(l|\\db)$") ? 1 : 2;
        return new X64Operand(X64Shape.Integer, word) { Name = whole, Size = size, High = high };
    }

    /// <summary>What a calculation in the text comes to: a number, registers with factors, labels with signs.</summary>
    private sealed class Sum
    {
        /// <summary>The number.</summary>
        public long Constant { get; set; }
        /// <summary>The registers and what each is multiplied by.</summary>
        public List<(X64Operand Register, long Times)> Registers { get; set; } = [];
        /// <summary>The labels, each added or taken away.</summary>
        public List<(string Name, int Sign)> Labels { get; set; } = [];
        /// <summary>Whether it is a number alone.</summary>
        public bool Plain => Registers.Count == 0 && Labels.Count == 0;
    }

    /// <summary>Calculates what NASM would calculate.</summary>
    /// <param name="text">The text.</param><param name="words">All words of the calculation.</param>
    /// <returns>The result; some number when it cannot be read.</returns>
    private Sum Expression(AsmText text, List<AsmWord> words)
    {
        int at = 0;
        Sum sum = words.Count == 0 ? new Sum() : Level(0);
        if (at < words.Count) Refuse(words[at], $"'{words[at].Text}' is not known in a calculation here");
        return sum;

        // Each level binds closer than the one before it: | ^ & shifts, plus and minus, times and its kin.
        Sum Level(int level)
        {
            Sum left = level == 5 ? Single() : Level(level + 1);
            while (at < words.Count && Sign(level) is { } sign)
            {
                AsmWord word = words[at];
                at += sign.Length;
                Sum right = level == 5 ? Single() : Level(level + 1);
                if (sign is "+" or "-")
                {
                    int factor = sign == "+" ? 1 : -1;
                    left.Constant += factor * right.Constant;
                    left.Registers.AddRange(right.Registers.Select(r => (r.Register, factor * r.Times)));
                    left.Labels.AddRange(right.Labels.Select(l => (l.Name, factor * l.Sign)));
                }
                else if (sign == "*" && right.Plain != left.Plain)
                {
                    (Sum registers, long times) = right.Plain ? (left, right.Constant) : (right, left.Constant);
                    if (registers.Labels.Count > 0) Refuse(word, "a label cannot be multiplied");
                    registers.Constant *= times;
                    registers.Registers = [.. registers.Registers.Select(r => (r.Register, r.Times * times))];
                    left = registers;
                }
                else if (!left.Plain || !right.Plain || (sign is "/" or "%" && right.Constant == 0)) Refuse(word, "only numbers can be calculated like this");
                else left.Constant = sign switch
                {
                    "|" => left.Constant | right.Constant,
                    "^" => left.Constant ^ right.Constant,
                    "&" => left.Constant & right.Constant,
                    "<<" => left.Constant << (int)right.Constant,
                    ">>" => (long)((ulong)left.Constant >> (int)right.Constant),
                    "*" => left.Constant * right.Constant,
                    "/" => (long)((ulong)left.Constant / (ulong)right.Constant),
                    _ => (long)((ulong)left.Constant % (ulong)right.Constant),
                };
            }
            return left;
        }

        // The sign at this place, when it belongs to a level.
        string? Sign(int level)
        {
            string one = words[at].Text;
            return level switch
            {
                0 => one == "|" ? one : null,
                1 => one == "^" ? one : null,
                2 => one == "&" ? one : null,
                3 => one is "<" or ">" && at + 1 < words.Count && words[at + 1].Text == one ? one + one : null,
                4 => one is "+" or "-" ? one : null,
                _ => one is "*" or "/" or "%" ? one : null,
            };
        }

        Sum Single()
        {
            if (at >= words.Count) { Refuse(words[words.Count - 1], "something is missing behind this"); return new Sum(); }
            AsmWord word = words[at++];
            if (word.Text == "(")
            {
                Sum inner = Level(0);
                if (at < words.Count && words[at].Text == ")") at++;
                else Refuse(word, "this parenthesis is never closed");
                return inner;
            }
            if (word.Text is "-" or "+" or "~")
            {
                Sum inner = Single();
                if (word.Text == "+") return inner;
                if (word.Text == "~" && !inner.Plain) Refuse(word, "only numbers can be calculated like this");
                inner.Constant = word.Text == "-" ? -inner.Constant : ~inner.Constant;
                inner.Registers = [.. inner.Registers.Select(r => (r.Register, -r.Times))];
                inner.Labels = [.. inner.Labels.Select(l => (l.Name, -l.Sign))];
                return inner;
            }
            if (word.Kind is AsmKind.Register or AsmKind.Operand) return new Sum { Registers = [(Register(text, word), 1)] };
            if (word.Kind == AsmKind.Label) return new Sum { Labels = [(word.Text, 1)] };
            if (Value(word.Text) is { } number) return new Sum { Constant = number };
            Refuse(word, $"'{word.Text}' is no number that is known here");
            return new Sum();
        }
    }

    /// <summary>Reads a number as NASM writes it.</summary>
    /// <param name="word">The word.</param>
    /// <returns>Its value: decimal, hexadecimal (0x1F, 1Fh, $1F), octal (0o17, 17q), binary (0b101, 101b), with _ anywhere, or up to eight characters in quotes. Null for everything else.</returns>
    internal static long? Value(string word)
    {
        if (word.Length > 2 && word[0] is '\'' or '"' && word[word.Length - 1] == word[0])
            return Encoding.UTF8.GetBytes(word.Substring(1, word.Length - 2)) is { Length: <= 8 } letters ? letters.Select((letter, i) => (long)letter << 8 * i).Aggregate(0L, (sum, part) => sum | part) : null;
        string digits = word.Replace("_", "").ToLowerInvariant();
        foreach ((string form, int radix) in new[] { ("^0[xh]([0-9a-f]+)$", 16), ("^\\$([0-9][0-9a-f]*)$", 16), ("^([0-9][0-9a-f]*)[hx]$", 16), ("^0[by]([01]+)$", 2), ("^([01]+)[by]$", 2), ("^0[oq]([0-7]+)$", 8), ("^([0-7]+)[oq]$", 8), ("^(?:0[dt])?([0-9]+)[dt]?$", 10) })
        {
            if (Regex.Match(digits, form) is not { Success: true } match) continue;
            string number = match.Groups[1].Value;
            try { return radix == 10 ? (long)ulong.Parse(number, NumberStyles.None, CultureInfo.InvariantCulture) : Convert.ToInt64(number, radix); }
            catch (OverflowException) { return null; }
        }
        return null;
    }
}
