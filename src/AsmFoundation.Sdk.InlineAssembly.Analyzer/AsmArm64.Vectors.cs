using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <content>Floating-point numbers and vectors of 128 bits.</content>
/// <remarks>
/// Both CPUs calculate as IEEE 754 says, so sums, products, quotients and roots are the same to the last bit. What differs is written out: which of two
/// numbers min and max take when one of them is no number, what a conversion gives for a number that does not fit, and what stands beside a
/// single number in its register. The bits of a result that is no number differ, too, and those are left as they are: they differ in C# as well.
/// </remarks>
internal sealed partial class AsmArm64
{
    /// <summary>Instructions with two vectors that ARM64 has in the same form: its name for each, how the vector is parted, and whether the operands change places.</summary>
    private static readonly Dictionary<string, (string Name, string Form, bool Swapped)> s_two = Two();
    /// <summary>Instructions with one vector that ARM64 has in the same form.</summary>
    private static readonly Dictionary<string, (string Name, string To, string From)> s_one = One();
    /// <summary>Copies of a whole vector, which also exist for memory at any address or at a round one.</summary>
    private static readonly Regex s_copy = new("^(mov[au]p[sd]|movdq[au]|lddqu|movntp[sd]|movntdqa?)$");
    /// <summary>Instructions that calculate with the lowest number of a vector and leave the others alone.</summary>
    private static readonly Regex s_single = new("^(add|sub|mul|div|min|max|sqrt|round|cmp(eq|lt|le|unord|neq|nlt|nle|ord)?)s[sd]$|^cvt(s[sd]2s[sd]|si2s[sd])$|^fn?m(add|sub)(132|213|231)s[sd]$");
    /// <summary>The comparisons that leave a mask, in the order of their numbers.</summary>
    private static readonly string[] s_comparisons = ["eq", "lt", "le", "unord", "neq", "nlt", "nle", "ord"];

    /// <summary>For each vector register of the text the quarters that somebody may look at, one bit for each.</summary>
    private Dictionary<string, int>? _looked;

    /// <summary>A vector register that is not spelled yet.</summary>
    /// <param name="name">Its number, or the mark of a C# value.</param><param name="value">Whether it is a C# value, which has one spelling, by its type.</param>
    private readonly struct Lanes(string name, bool value = false)
    {
        /// <summary>Its number, or the mark of a C# value.</summary>
        public string Name { get; } = name;
        /// <summary>Whether it is a C# value, which has one spelling, by its type.</summary>
        public bool Value { get; } = value;
        /// <summary>The spelling of all of it, parted in a certain way.</summary>
        /// <param name="form">16b, 8h, 4s or 2d; or one part: s[0].</param>
        public string this[string form] => $"v{Name}.{form}";
        /// <summary>The spelling of its lowest number.</summary>
        /// <param name="size">4, 8 or 16 bytes.</param>
        public string this[int size] => Value ? Name : (size switch { 1 => "b", 2 => "h", 4 => "s", 8 => "d", _ => "q" }) + Name;
    }

    /// <summary>Fills the table of instructions with two vectors.</summary><returns>The table by x64's names without a v in front.</returns>
    private static Dictionary<string, (string, string, bool)> Two()
    {
        var table = new Dictionary<string, (string, string, bool)>();
        void Add(string names, string name, string form, bool swapped = false)
        {
            foreach (string x64 in names.Split(' ')) table[x64] = (name, form, swapped);
        }
        foreach ((string x64, string arm64) in new[] { ("add", "fadd"), ("sub", "fsub"), ("mul", "fmul"), ("div", "fdiv"), ("hadd", "faddp") })
        {
            Add(x64 + "ps", arm64, "4s");
            Add(x64 + "pd", arm64, "2d");
        }
        Add("andps andpd pand", "and", "16b");
        Add("orps orpd por", "orr", "16b");
        Add("xorps xorpd pxor", "eor", "16b");
        // x64 turns the first one round, ARM64 the second.
        Add("andnps andnpd pandn", "bic", "16b", true);
        foreach ((string part, string form) in new[] { ("b", "16b"), ("w", "8h"), ("d", "4s"), ("q", "2d") })
        {
            Add("padd" + part, "add", form);
            Add("psub" + part, "sub", form);
            Add("pcmpeq" + part, "cmeq", form);
            Add("pcmpgt" + part, "cmgt", form);
            if (part == "q") continue;
            Add("pminu" + part, "umin", form);
            Add("pmins" + part, "smin", form);
            Add("pmaxu" + part, "umax", form);
            Add("pmaxs" + part, "smax", form);
            if (part == "d") continue;
            Add("padds" + part, "sqadd", form);
            Add("paddus" + part, "uqadd", form);
            Add("psubs" + part, "sqsub", form);
            Add("psubus" + part, "uqsub", form);
            Add("pavg" + part, "urhadd", form);
        }
        Add("pmullw", "mul", "8h");
        Add("pmulld", "mul", "4s");
        Add("phaddw", "addp", "8h");
        Add("phaddd", "addp", "4s");
        Add("punpcklbw", "zip1", "16b");
        Add("punpcklwd", "zip1", "8h");
        Add("punpckldq unpcklps", "zip1", "4s");
        Add("punpcklqdq unpcklpd movlhps", "zip1", "2d");
        Add("punpckhbw", "zip2", "16b");
        Add("punpckhwd", "zip2", "8h");
        Add("punpckhdq unpckhps", "zip2", "4s");
        Add("punpckhqdq unpckhpd", "zip2", "2d");
        Add("movhlps", "zip2", "2d", true);
        return table;
    }

    /// <summary>Fills the table of instructions with one vector.</summary><returns>The table by x64's names without a v in front.</returns>
    private static Dictionary<string, (string, string, string)> One() => new()
    {
        ["sqrtps"] = ("fsqrt", "4s", "4s"), ["sqrtpd"] = ("fsqrt", "2d", "2d"), ["cvtdq2ps"] = ("scvtf", "4s", "4s"), ["cvtps2pd"] = ("fcvtl", "2d", "2s"), ["cvtpd2ps"] = ("fcvtn", "2s", "2d"),
        ["pabsb"] = ("abs", "16b", "16b"), ["pabsw"] = ("abs", "8h", "8h"), ["pabsd"] = ("abs", "4s", "4s"),
        ["pmovzxbw"] = ("uxtl", "8h", "8b"), ["pmovzxwd"] = ("uxtl", "4s", "4h"), ["pmovzxdq"] = ("uxtl", "2d", "2s"), ["pmovsxbw"] = ("sxtl", "8h", "8b"), ["pmovsxwd"] = ("sxtl", "4s", "4h"), ["pmovsxdq"] = ("sxtl", "2d", "2s"),
        ["aesimc"] = ("aesimc", "16b", "16b"),
    };

    /// <summary>A vector register that nobody else has while this instruction is translated.</summary><returns>Its number.</returns>
    private string VectorTemp()
    {
        if (_vectorTaken == _vectorSpare.Count) Refuse(_origin, "it needs more vector registers in between than there are");
        return _vectorSpare[_vectorTaken < _vectorSpare.Count ? _vectorTaken++ : 0];
    }

    /// <summary>The vector register that an operand is.</summary><param name="operand">A vector register of the text's own, or a float or double of C#.</param><returns>Its counterpart.</returns>
    private Lanes Vector(X64Operand operand)
    {
        if (operand.Value is not null) return new Lanes(AsmWriter.Value(operand.Name), true);
        if (operand.Shape == X64Shape.Vector && _registers.TryGetValue(operand.Name, out string? name)) return new Lanes(name.Substring(1));
        Refuse(operand.Word, "it is not written with the operands that it takes");
        return new Lanes("0");
    }

    /// <summary>The lowest number of an operand in a vector register.</summary>
    /// <param name="operand">A vector register, a C# value or an address.</param><param name="size">4 for a float, 8 for a double.</param><returns>The register.</returns>
    private Lanes Lowest(X64Operand operand, int size)
    {
        if (operand.Value is not null && operand.Size != size) Refuse(operand.Word, $"'{operand.Name}' is a {(operand.Size == 4 ? "float" : "double")}, and the instruction wants a {(size == 4 ? "float" : "double")}");
        if (operand.Shape != X64Shape.Memory) return Vector(operand);
        var loaded = new Lanes(VectorTemp());
        Emit($"ldr {loaded[size]}, {Address(operand, size)}");
        return loaded;
    }

    /// <summary>All of an operand in a vector register.</summary>
    /// <param name="operand">A vector register, a C# value or an address.</param><param name="size">How many bytes are read from memory.</param>
    /// <returns>The register. Beside a C# value there are zeros, and on x64 anything.</returns>
    private Lanes All(X64Operand operand, int size = 16)
    {
        if (operand.Value is null && operand.Shape != X64Shape.Memory) return Vector(operand);
        var place = new Lanes(VectorTemp());
        if (operand.Shape == X64Shape.Memory) Emit($"ldr {place[size]}, {Address(operand, size)}");
        else Emit($"fmov {place[operand.Size]}, {Vector(operand)[operand.Size]}");
        return place;
    }

    /// <summary>Brings a whole vector to where it belongs.</summary><param name="target">A vector register or a C# value.</param><param name="value">The vector.</param>
    private void Finish(X64Operand target, Lanes value)
    {
        Lanes home = Vector(target);
        if (target.Value is not null) Emit($"fmov {home[target.Size]}, {value[target.Size]}");
        else if (home.Name != value.Name) Emit($"mov {home["16b"]}, {value["16b"]}");
    }

    /// <summary>The register in which a new vector for an operand can be made.</summary><param name="target">A vector register or a C# value.</param><returns>The register itself, or one in between for a C# value, whose register has only the name of its number.</returns>
    private Lanes Begin(X64Operand target) => target.Value is not null ? new Lanes(VectorTemp()) : Vector(target);

    /// <summary>Whether somebody may look at what is beside the lowest number of a register.</summary>
    /// <remarks>
    /// addsd leaves the upper half of its target as it was, and ARM64's fadd makes it zero. In a text that calculates with single numbers nobody sees the difference, and
    /// the plain instruction is enough. So all lines are asked once what they look at.
    /// </remarks>
    /// <param name="target">A vector register or a C# value.</param><param name="size">The size of its lowest number.</param><returns>False for a C# value: it has nothing beside it.</returns>
    private bool Beside(X64Operand target, int size)
    {
        if (target.Value is not null) return false;
        if (_looked is null)
        {
            _looked = [];
            var copies = new List<(string To, string From)>();
            foreach ((int line, X64Line step) in Running())
            {
                string name = Plain(step.Name);
                X64Operand[] vectors = [.. step.Operands.Where(o => o.Shape == X64Shape.Vector && o.Value is null)];
                bool two = vectors.Length == 2 && step.Operands.Count == 2;
                if (s_copy.IsMatch(name) && two) copies.Add((vectors[0].Name, vectors[1].Name));
                // A register with itself: whatever is in it, the result is zero.
                else if (Regex.IsMatch(name, "^(xorp[sd]|pxor)$") && vectors.Length >= 2 && vectors.Skip(vectors.Length - 2).All(v => v.Name == vectors[vectors.Length - 1].Name)) continue;
                else if (s_single.IsMatch(name) || (name is "movss" or "movsd" && step.Operands.Count >= 2))
                {
                    int looks = name.EndsWith("d", StringComparison.Ordinal) && !name.EndsWith("ss2sd", StringComparison.Ordinal) || name.EndsWith("sd2ss", StringComparison.Ordinal) ? 3 : 1;
                    foreach (X64Operand v in vectors) See(v.Name, looks);
                    // The other numbers of the result come from the first operand behind it, where there are three.
                    if (vectors.Length > 0 && step.Name[0] == 'v' && step.Operands.Count >= 3 && step.Operands[1].Shape == X64Shape.Vector) copies.Add((vectors[0].Name, step.Operands[1].Name));
                }
                else if (Regex.IsMatch(name, "^(u?comis[sd]|cvtt?s[sd]2si|mov[dq])$")) foreach (X64Operand v in vectors) See(v.Name, name.Contains("ss") || name == "movd" ? 1 : 3);
                else foreach (X64Operand v in vectors) See(v.Name, 15);
                // A function that nobody knows the type of may take whole vectors.
                if (Out(line, step)) for (int i = 0; i < 8; i++) See("xmm" + i, 15);
            }
            // What somebody sees in a copy was in the original.
            for (bool more = true; more;)
            {
                more = false;
                foreach ((string to, string from) in copies) if (_looked.TryGetValue(to, out int seen)) more |= See(from, seen);
            }
        }
        return _looked.TryGetValue(target.Name, out int parts) && (parts & ~(size == 4 ? 1 : 3)) != 0;

        bool See(string register, int parts)
        {
            _looked!.TryGetValue(register, out int before);
            _looked[register] = before | parts;
            return (before | parts) != before;
        }
    }

    /// <summary>An instruction's name without the v of its newer form.</summary><param name="name">The name.</param><returns>The same name in older words: vaddps is addps with one more operand.</returns>
    private static string Plain(string name) => name[0] == 'v' ? name.Substring(1) : name;

    /// <summary>Calculates one number and leaves the others in the register as x64 does it.</summary>
    /// <param name="target">Where the result belongs.</param><param name="others">The operand whose other numbers stay beside it.</param><param name="size">4 or 8.</param>
    /// <param name="work">Writes the calculation, given the register for its result.</param>
    private void Single(X64Operand target, X64Operand others, int size, Action<Lanes> work)
    {
        if (target.Value is not null && target.Size != size) Refuse(target.Word, $"'{target.Name}' is a {(target.Size == 4 ? "float" : "double")}, and the instruction makes a {(size == 4 ? "float" : "double")}");
        if (!Beside(target, size)) { work(Vector(target)); return; }
        var made = new Lanes(VectorTemp());
        work(made);
        if (others.Name != target.Name) Finish(target, All(others));
        string part = size == 4 ? "s[0]" : "d[0]";
        Emit($"mov {Vector(target)[part]}, {made[part]}");
    }

    /// <summary>Translates an instruction that works with vectors or with floating-point numbers.</summary><param name="step">The instruction.</param>
    /// <returns>False for one that is not known here.</returns>
    private bool Vector(X64Line step)
    {
        List<X64Operand> all = [.. step.Operands];
        if (all.FirstOrDefault(o => o.Shape == X64Shape.Vector && o.Size > 16) is { } wide) { Refuse(wide.Word, $"it works with {8 * wide.Size} bits at once, and a vector of ARM64 has 128"); return true; }
        string name = Plain(step.Name);
        if (all.Count < 2 || all.Any(o => o.Shape == X64Shape.Label)) return false;
        // The newer form names its target apart from the first source. From here on both have the same operands: target, first, second and what follows.
        X64Operand target = all[0], last = all[all.Count - 1];
        bool counted = last.Shape == X64Shape.Number;
        if (counted) all.RemoveAt(all.Count - 1);
        int number = counted ? (int)last.Number & 255 : 0;
        // Of the instructions with a single register beside the number there are only the shifts. Everything else is still being typed.
        if (all.Count < 2 && !Regex.IsMatch(name, "^ps(ll|rl|ra)(w|d|q|dq)$")) { Refuse(step.Verb, "it is not written with the operands that it takes"); return true; }
        X64Operand first = all.Count >= 3 ? all[1] : target, second = all[all.Count >= 3 ? 2 : all.Count - 1];

        if (Copy(name, all, target, second)) return true;
        if (!counted && s_two.TryGetValue(name, out (string Name, string Form, bool Swapped) two))
        {
            if (first.Name == second.Name && first.Shape == second.Shape && two.Name == "eor") { Clear(target); return true; }
            Lanes a = All(first), b = All(second), made = Begin(target);
            Emit($"{two.Name} {made[two.Form]}, {(two.Swapped ? b : a)[two.Form]}, {(two.Swapped ? a : b)[two.Form]}");
            Finish(target, made);
            return true;
        }
        if (!counted && all.Count == 2 && s_one.TryGetValue(name, out (string Name, string To, string From) one))
        {
            Lanes from = All(second, one.From[0] is '2' or '4' or '8' && one.From is "8b" or "4h" or "2s" ? 8 : 16), made = Begin(target);
            Emit($"{one.Name} {made[one.To]}, {from[one.From]}");
            Finish(target, made);
            return true;
        }
        if (s_single.Match(name) is { Success: true } && Regex.Match(name, "^(add|sub|mul|div)s([sd])$") is { Success: true } simple)
        {
            int size = simple.Groups[2].Value == "s" ? 4 : 8;
            Lanes a = Lowest(first, size), b = Lowest(second, size);
            Single(target, first, size, made => Emit($"f{simple.Groups[1].Value} {made[size]}, {a[size]}, {b[size]}"));
            return true;
        }
        if (Regex.Match(name, "^sqrts([sd])$") is { Success: true } root)
        {
            int size = root.Groups[1].Value == "s" ? 4 : 8;
            Lanes from = Lowest(second, size);
            Single(target, first, size, made => Emit($"fsqrt {made[size]}, {from[size]}"));
            return true;
        }
        if (Regex.Match(name, "^(min|max)([ps])([sd])$") is { Success: true } choice) { Choose(target, first, second, choice.Groups[1].Value == "min", choice.Groups[2].Value == "p", choice.Groups[3].Value == "s" ? 4 : 8); return true; }
        if (Regex.Match(name, "^u?comis([sd])$") is { Success: true } compare)
        {
            int size = compare.Groups[1].Value == "s" ? 4 : 8;
            Lanes a = Lowest(target, size), b = Lowest(second, size);
            if (Made(_line) != 0) Emit($"fcmp {a[size]}, {b[size]}");
            return true;
        }
        if (Regex.Match(name, "^fn?m(add|sub)(132|213|231)([ps])([sd])$") is { Success: true } fused && all.Count == 3) { Fuse(name, target, all[1], all[2], fused.Groups[2].Value, fused.Groups[3].Value == "p", fused.Groups[4].Value == "s" ? 4 : 8); return true; }
        if (Regex.Match(name, "^cmp(eq|lt|le|unord|neq|nlt|nle|ord)?([ps])([sd])$") is { Success: true } mask && (mask.Groups[1].Success || (counted && number < 8)))
        {
            Compare(target, first, second, mask.Groups[1].Success ? mask.Groups[1].Value : s_comparisons[number], mask.Groups[2].Value == "p", mask.Groups[3].Value == "s" ? 4 : 8);
            return true;
        }
        if (Regex.Match(name, "^round([ps])([sd])$") is { Success: true } round && counted)
        {
            int size = round.Groups[2].Value == "s" ? 4 : 8;
            // 0 to 3 are the four ways, and 4 is the one that the CPU is set to.
            string way = (number & 4) != 0 ? "frinti" : (number & 3) switch { 0 => "frintn", 1 => "frintm", 2 => "frintp", _ => "frintz" };
            if (round.Groups[1].Value == "p")
            {
                Lanes from = All(second), made = Begin(target);
                string form = size == 4 ? "4s" : "2d";
                Emit($"{way} {made[form]}, {from[form]}");
                Finish(target, made);
            }
            else
            {
                Lanes from = Lowest(second, size);
                Single(target, first, size, made => Emit($"{way} {made[size]}, {from[size]}"));
            }
            return true;
        }
        return Convert(name, target, first, second) || Move(name, all, target, first, second, number, counted) || Shift(name, target, first, second, number, counted) || Mix(name, all, target, first, second, number, counted) || Special(name, target, first, second, number, counted);
    }

    /// <summary>Makes a register zero.</summary><param name="target">A vector register or a C# value.</param>
    private void Clear(X64Operand target) => Emit(target.Value is not null ? $"fmov {Vector(target)[target.Size]}, {(target.Size == 8 ? "xzr" : "wzr")}" : $"movi {Vector(target)["2d"]}, #0");

    /// <summary>Copies: of whole vectors and of single numbers, between registers and memory.</summary>
    /// <param name="name">The instruction without its v.</param><param name="all">Its operands.</param><param name="target">The first of them.</param><param name="source">The last of them.</param>
    /// <returns>False for an instruction that is none.</returns>
    private bool Copy(string name, List<X64Operand> all, X64Operand target, X64Operand source)
    {
        if (s_copy.IsMatch(name) && all.Count == 2)
        {
            if (target.Shape == X64Shape.Memory) Emit($"str {All(source)[16]}, {Address(target, 16)}");
            else if (source.Shape == X64Shape.Memory && target.Value is null) Emit($"ldr {Vector(target)[16]}, {Address(source, 16)}");
            // From one C# value to another, or between one and a register, only the number means something.
            else if (source.Value is not null && target.Value is null) Emit($"fmov {Vector(target)[source.Size]}, {Vector(source)[source.Size]}");
            else if (source.Value is not null) Emit($"fmov {Vector(target)[target.Size]}, {(source.Size == target.Size ? Vector(source) : All(source))[target.Size]}");
            else Finish(target, All(source));
            return true;
        }
        if (name is "movss" or "movsd")
        {
            int size = name == "movss" ? 4 : 8;
            if (target.Shape == X64Shape.Memory) Emit($"str {Lowest(source, size)[size]}, {Address(target, size)}");
            else if (source.Shape == X64Shape.Memory) Emit($"ldr {Lowest(target, size)[size]}, {Address(source, size)}");
            // Between registers only the lowest number is copied.
            else Single(target, all[all.Count - 2], size, made => Emit($"fmov {made[size]}, {Lowest(source, size)[size]}"));
            return true;
        }
        if (name is "movd" or "movq" && all.Count == 2)
        {
            int size = name == "movd" ? 4 : 8;
            // movq is also what some people write for movd with a register of 64 bits, and the other way round.
            if (target.Shape == X64Shape.Integer) size = target.Size;
            else if (source.Shape == X64Shape.Integer) size = source.Size;
            if (size < 4) return false;
            if (target.Shape == X64Shape.Memory) Emit(source.Shape == X64Shape.Vector ? $"str {(source.Value is null ? Vector(source) : All(source))[size]}, {Address(target, size)}" : $"str {Read(source, size)[size]}, {Address(target, size)}");
            else if (target.Shape == X64Shape.Integer) { if (source.Shape == X64Shape.Memory) return false; Emit($"fmov {Register(target)[size]}, {(source.Value is null || source.Size == size ? Vector(source) : All(source))[size]}"); }
            else if (source.Shape == X64Shape.Memory) { Lanes loaded = Begin(target); Emit($"ldr {loaded[size]}, {Address(source, size)}"); Finish(target, loaded); }
            else if (source.Shape == X64Shape.Integer) { Lanes made = target.Value is not null && target.Size == size ? Vector(target) : Begin(target); Emit($"fmov {made[size]}, {Read(source, size)[size]}"); if (made.Name != Vector(target).Name) Finish(target, made); }
            else { Lanes made = Begin(target); Emit($"fmov {made[8]}, {(source.Value is null || source.Size == 8 ? Vector(source) : All(source))[8]}"); Finish(target, made); }
            return true;
        }
        return false;
    }

    /// <summary>The smaller or the larger of two numbers, as x64 chooses: when they are equal, or one of them is no number, it takes the second.</summary>
    /// <remarks>ARM64's own fmin takes the number that is none, and tells -0 from 0. A comparison and a choice do exactly what x64 does.</remarks>
    /// <param name="target">Where the result belongs.</param><param name="first">The first number.</param><param name="second">The second one.</param><param name="smaller">True for min.</param><param name="packed">Whether all numbers of the vectors are meant.</param><param name="size">4 or 8.</param>
    private void Choose(X64Operand target, X64Operand first, X64Operand second, bool smaller, bool packed, int size)
    {
        if (!packed && (_flow.Kept(_line) == 0))
        {
            Lanes a = Lowest(first, size), b = Lowest(second, size);
            Single(target, first, size, made =>
            {
                Emit($"fcmp {a[size]}, {b[size]}");
                Emit($"fcsel {made[size]}, {a[size]}, {b[size]}, {(smaller ? "mi" : "gt")}");
            });
            return;
        }
        // With a mask instead of flags, for vectors, and where somebody still needs the flags.
        string form = size == 4 ? "4s" : "2d";
        {
            Lanes a = All(first), b = All(second, packed ? 16 : size);
            var mask = new Lanes(VectorTemp());
            Emit($"fcmgt {mask[form]}, {(smaller ? b : a)[form]}, {(smaller ? a : b)[form]}");
            Emit($"bsl {mask["16b"]}, {a["16b"]}, {b["16b"]}");
            if (packed) Finish(target, mask);
            else if (target.Value is not null) Emit($"fmov {Vector(target)[size]}, {mask[size]}");
            else Single(target, first, size, made => Emit($"fmov {made[size]}, {mask[size]}"));
        }
    }

    /// <summary>A product and a sum that are rounded once.</summary>
    /// <param name="name">The instruction without its v: fmadd213sd, fnmsub231ps.</param><param name="target">The first operand, which is a source, too.</param><param name="second">The second one.</param><param name="third">The third one.</param>
    /// <param name="order">Which two are multiplied, and which one is added: 132, 213 or 231.</param><param name="packed">Whether all numbers of the vectors are meant.</param><param name="size">4 or 8.</param>
    private void Fuse(string name, X64Operand target, X64Operand second, X64Operand third, string order, bool packed, int size)
    {
        X64Operand[] by = [target, second, third];
        X64Operand left = by[order[0] - '1'], right = by[order[1] - '1'], added = by[order[2] - '1'];
        bool minus = name[1] == 'n', less = name.Contains("sub");
        if (!packed)
        {
            Lanes a = Lowest(left, size), b = Lowest(right, size), c = Lowest(added, size);
            // The product's sign and the sum's sign, in ARM64's own names: fmsub takes the product away, fnmsub the sum.
            string verb = (minus, less) switch { (false, false) => "fmadd", (true, false) => "fmsub", (false, true) => "fnmsub", _ => "fnmadd" };
            Single(target, target, size, made => Emit($"{verb} {made[size]}, {a[size]}, {b[size]}, {c[size]}"));
            return;
        }
        string form = size == 4 ? "4s" : "2d";
        Lanes x = All(left), y = All(right), z = All(added);
        var sum = new Lanes(VectorTemp());
        Emit(less ? $"fneg {sum[form]}, {z[form]}" : $"mov {sum["16b"]}, {z["16b"]}");
        Emit($"{(minus ? "fmls" : "fmla")} {sum[form]}, {x[form]}, {y[form]}");
        Finish(target, sum);
    }

    /// <summary>A comparison that leaves all ones where it holds and zeros where it does not.</summary>
    /// <param name="target">Where the result belongs.</param><param name="first">The first numbers.</param><param name="second">The second ones.</param><param name="how">One of x64's eight comparisons.</param><param name="packed">Whether all numbers of the vectors are meant.</param><param name="size">4 or 8.</param>
    private void Compare(X64Operand target, X64Operand first, X64Operand second, string how, bool packed, int size)
    {
        string form = size == 4 ? "4s" : "2d";
        Lanes a = All(first), b = All(second, packed ? 16 : size);
        var mask = new Lanes(VectorTemp());
        switch (how)
        {
            case "eq" or "neq": Emit($"fcmeq {mask[form]}, {a[form]}, {b[form]}"); break;
            case "lt" or "nlt": Emit($"fcmgt {mask[form]}, {b[form]}, {a[form]}"); break;
            case "le" or "nle": Emit($"fcmge {mask[form]}, {b[form]}, {a[form]}"); break;
            default:
                // What is no number is not even equal to itself.
                var other = new Lanes(VectorTemp());
                Emit($"fcmeq {mask[form]}, {a[form]}, {a[form]}");
                Emit($"fcmeq {other[form]}, {b[form]}, {b[form]}");
                Emit($"and {mask["16b"]}, {mask["16b"]}, {other["16b"]}");
                break;
        }
        if (how is "neq" or "nlt" or "nle" or "unord") Emit($"mvn {mask["16b"]}, {mask["16b"]}");
        if (packed) Finish(target, mask);
        else Single(target, first, size, made => Emit($"fmov {made[size]}, {mask[size]}"));
    }

    /// <summary>Conversions between integers and floating-point numbers, and between the two sizes of the latter.</summary>
    /// <param name="name">The instruction without its v.</param><param name="target">Where the result belongs.</param><param name="first">The operand whose other numbers stay beside a single one.</param><param name="second">What is converted.</param>
    /// <returns>False for an instruction that is none, or one that is not known here.</returns>
    private bool Convert(string name, X64Operand target, X64Operand first, X64Operand second)
    {
        if (Regex.Match(name, "^cvtsi2s([sd])$") is { Success: true } made)
        {
            int size = made.Groups[1].Value == "s" ? 4 : 8, from = second.Size;
            if (from < 4 || second.Shape is not (X64Shape.Integer or X64Shape.Memory)) { Refuse(second.Word, "nothing says how many bytes are meant"); return true; }
            Place source = Read(second, from);
            Single(target, first, size, place => Emit($"scvtf {place[size]}, {source[from]}"));
            return true;
        }
        if (name is "cvtss2sd" or "cvtsd2ss")
        {
            int size = name == "cvtss2sd" ? 8 : 4;
            Lanes source = Lowest(second, 12 - size);
            Single(target, first, size, place => Emit($"fcvt {place[size]}, {source[12 - size]}"));
            return true;
        }
        if (Regex.Match(name, "^cvt(t?)s([sd])2si$") is { Success: true } integer)
        {
            int size = integer.Groups[2].Value == "s" ? 4 : 8, to = target.Size;
            if (target.Shape != X64Shape.Integer || to < 4) { Refuse(target.Word, "it is not written with the operands that it takes"); return true; }
            Lanes source = Lowest(second, size);
            if (integer.Groups[1].Length == 0)
            {
                // To the nearest, and of two that are equally near to the even one: so the CPU is set in every program of .NET.
                var rounded = new Lanes(VectorTemp());
                Emit($"frintn {rounded[size]}, {source[size]}");
                source = rounded;
            }
            // Where the number does not fit, or is none, x64 gives the smallest integer. ARM64 gives the nearest one, or zero.
            bool kept = _flow.Kept(_line) != 0;
            Place found = Temp(), smallest = Temp(), flags = kept ? Temp() : default;
            var limit = new Lanes(VectorTemp());
            if (kept) Emit($"mrs {flags[8]}, nzcv");
            Emit($"mov {smallest[size]}, #0x{(size == 8 ? to == 8 ? 0x43E0000000000000 : 0x41E0000000000000 : to == 8 ? 0x5F000000 : 0x4F000000):x}");
            Emit($"fmov {limit[size]}, {smallest[size]}");
            Emit($"fcvtzs {found[to]}, {source[size]}");
            Emit($"fcmp {source[size]}, {limit[size]}");
            Emit($"mov {smallest[to]}, #0x{(to == 8 ? "8000000000000000" : "80000000")}");
            Emit($"csel {Register(target)[to]}, {found[to]}, {smallest[to]}, mi");
            if (kept) Emit($"msr nzcv, {flags[8]}");
            return true;
        }
        if (name is "cvttps2dq" or "cvtps2dq")
        {
            Lanes source = All(second);
            Lanes limit = new(VectorTemp()), found = new(VectorTemp());
            // Four at once in the same way, with a mask of the ones that fit. No float lies between the largest integer and the limit.
            Emit($"movi {limit["4s"]}, #0x4f, lsl #24");
            Emit($"fcmgt {limit["4s"]}, {limit["4s"]}, {source["4s"]}");
            Emit($"{(name == "cvtps2dq" ? "fcvtns" : "fcvtzs")} {found["4s"]}, {source["4s"]}");
            Lanes home = Begin(target);
            Emit($"movi {home["4s"]}, #0x80, lsl #24");
            Emit($"bit {home["16b"]}, {found["16b"]}, {limit["16b"]}");
            Finish(target, home);
            return true;
        }
        if (name == "cvtdq2pd")
        {
            Lanes source = All(second, 8), home = Begin(target);
            Emit($"sxtl {home["2d"]}, {source["2s"]}");
            Emit($"scvtf {home["2d"]}, {home["2d"]}");
            Finish(target, home);
            return true;
        }
        return false;
    }

    /// <summary>Moves of parts of a vector: halves, single numbers to and from integer registers, one number everywhere, and the signs of all.</summary>
    /// <param name="name">The instruction without its v.</param><param name="all">Its operands without the number behind them.</param><param name="target">The first of them.</param><param name="first">The first source.</param><param name="second">The second source.</param>
    /// <param name="number">The number behind them.</param><param name="counted">Whether there is one.</param>
    /// <returns>False for an instruction that is none, or one that is not known here.</returns>
    private bool Move(string name, List<X64Operand> all, X64Operand target, X64Operand first, X64Operand second, int number, bool counted)
    {
        if (Regex.Match(name, "^mov([hl])p[sd]$") is { Success: true } half)
        {
            string part = half.Groups[1].Value == "h" ? "1" : "0";
            if (target.Shape == X64Shape.Memory) { Emit($"st1 {{v{All(second).Name}.d}}[{part}], {Address(target, 8, plain: true)}"); return true; }
            if (second.Shape != X64Shape.Memory || target.Value is not null) return false;
            string address = Address(second, 8, plain: true);
            if (first.Name != target.Name) Finish(target, All(first));
            Emit($"ld1 {{v{Vector(target).Name}.d}}[{part}], {address}");
            return true;
        }
        if (name is "movshdup" or "movsldup" or "movddup")
        {
            Lanes source = All(second, name == "movddup" ? 8 : 16), home = Begin(target);
            Emit(name == "movddup" ? $"dup {home["2d"]}, {source["d[0]"]}" : $"{(name == "movshdup" ? "trn2" : "trn1")} {home["4s"]}, {source["4s"]}, {source["4s"]}");
            Finish(target, home);
            return true;
        }
        if (name is "movmskps" or "movmskpd" or "pmovmskb")
        {
            if (target.Shape != X64Shape.Integer) return false;
            Lanes source = All(second);
            var bits = new Lanes(VectorTemp());
            Place low = Temp(), high = Temp();
            // The highest bit of each part goes down to the lowest, and then the parts are pushed together, two at a time.
            string form = name == "pmovmskb" ? "16b" : name == "movmskps" ? "4s" : "2d";
            Emit($"ushr {bits[form]}, {source[form]}, #{(form == "16b" ? 7 : form == "4s" ? 31 : 63)}");
            if (form == "16b")
            {
                Emit($"usra {bits["8h"]}, {bits["8h"]}, #7");
                Emit($"usra {bits["4s"]}, {bits["4s"]}, #14");
                Emit($"usra {bits["2d"]}, {bits["2d"]}, #28");
            }
            else if (form == "4s") Emit($"usra {bits["2d"]}, {bits["2d"]}, #31");
            Emit($"umov {low[4]}, {bits["b[0]"]}");
            Emit($"umov {high[4]}, {bits["b[8]"]}");
            int up = form == "16b" ? 8 : form == "4s" ? 2 : 1;
            Emit($"orr {(target.Value is { Size: 8 } ? low : Register(target))[4]}, {low[4]}, {high[4]}, lsl #{up}");
            if (target.Value is { Size: 8 }) Emit($"mov {Register(target)[8]}, {low[8]}");
            return true;
        }
        if (Regex.Match(name, "^p(insr|extr)([bwdq])$") is { Success: true } single && counted)
        {
            string letter = single.Groups[2].Value switch { "b" => "b", "w" => "h", "d" => "s", _ => "d" };
            int size = letter switch { "b" => 1, "h" => 2, "s" => 4, _ => 8 }, part = number & (16 / size - 1);
            if (single.Groups[1].Value == "insr")
            {
                X64Operand from = all[all.Count - 1];
                if (target.Value is not null) return false;
                if (from.Shape == X64Shape.Memory)
                {
                    string address = Address(from, size, plain: true);
                    if (first.Name != target.Name) Finish(target, All(first));
                    Emit($"ld1 {{v{Vector(target).Name}.{letter}}}[{part}], {address}");
                    return true;
                }
                Place value = Read(from, from.Size);
                if (first.Name != target.Name) Finish(target, All(first));
                Emit($"mov {Vector(target)[$"{letter}[{part}]"]}, {value[size]}");
                return true;
            }
            Lanes source = All(all[all.Count - 1]);
            if (target.Shape == X64Shape.Memory) { Emit($"st1 {{v{source.Name}.{letter}}}[{part}], {Address(target, size, plain: true)}"); return true; }
            Emit($"umov {(target.Value is { Size: 8 } && size < 8 ? Temp() : Register(target))[size]}, {source[$"{letter}[{part}]"]}");
            if (target.Value is { Size: 8 } && size < 8) Emit($"mov {Register(target)[8]}, x{_spare[_taken - 1]}");
            return true;
        }
        if (Regex.Match(name, "^(p?broadcast)(ss|sd|[bwdq])$") is { Success: true } spread && all.Count == 2)
        {
            string letter = spread.Groups[2].Value switch { "b" => "b", "w" => "h", "d" or "ss" => "s", _ => "d" }, form = letter switch { "b" => "16b", "h" => "8h", "s" => "4s", _ => "2d" };
            Lanes home = Begin(target);
            if (second.Shape == X64Shape.Memory) Emit($"ld1r {{{home[form]}}}, {Address(second, 1, plain: true)}");
            else Emit($"dup {home[form]}, {All(second)[letter + "[0]"]}");
            Finish(target, home);
            return true;
        }
        return false;
    }

    /// <summary>Shifts of all parts of a vector, and of the vector as a whole.</summary>
    /// <param name="name">The instruction without its v.</param><param name="target">Where the result belongs.</param><param name="first">What is shifted.</param><param name="second">The register with the count, when there is no number.</param>
    /// <param name="number">The count.</param><param name="counted">Whether it is a number.</param>
    /// <returns>False for an instruction that is none.</returns>
    private bool Shift(string name, X64Operand target, X64Operand first, X64Operand second, int number, bool counted)
    {
        if (name is "pslldq" or "psrldq" && counted)
        {
            // The number behind it is a count of bytes, and what is shifted stands in front of that: the first operand, or the second of three.
            Lanes source = All(second), zero = new(VectorTemp()), home = Begin(target);
            if (number > 15) { Clear(target); return true; }
            Emit($"movi {zero["2d"]}, #0");
            if (number == 0) { Finish(target, source); return true; }
            Emit(name == "psrldq" ? $"ext {home["16b"]}, {source["16b"]}, {zero["16b"]}, #{number}" : $"ext {home["16b"]}, {zero["16b"]}, {source["16b"]}, #{16 - number}");
            Finish(target, home);
            return true;
        }
        if (Regex.Match(name, "^ps(ll|rl|ra)([wdq])$") is not { Success: true } shift) return false;
        string form = shift.Groups[2].Value switch { "w" => "8h", "d" => "4s", _ => "2d" }, way = shift.Groups[1].Value;
        int bits = form == "8h" ? 16 : form == "4s" ? 32 : 64;
        if (way == "ra" && form == "2d") return false;
        if (counted)
        {
            Lanes source = All(second), home = Begin(target);
            if (way == "ra") number = Math.Min(number, bits - 1);
            if (number >= bits) { Clear(target); return true; }
            if (number == 0) { Finish(target, source); return true; }
            Emit($"{(way == "ll" ? "shl" : way == "rl" ? "ushr" : "sshr")} {home[form]}, {source[form]}, #{number}");
            Finish(target, home);
            return true;
        }
        {
            // One count for all parts, in the lower half of a register. ARM64 has one for each part, to the left, and to the right with a minus; and it looks at
            // one byte of it, so a count that is too large is made one that is just too large.
            Lanes source = All(first), count = All(second), many = new(VectorTemp()), home = Begin(target);
            bool kept = _flow.Kept(_line) != 0;
            Place given = Temp(), most = Temp(), flags = kept ? Temp() : default;
            if (kept) Emit($"mrs {flags[8]}, nzcv");
            Emit($"fmov {given[8]}, {count[8]}");
            Emit($"mov {most[4]}, #{bits}");
            Emit($"cmp {given[8]}, {most[8]}");
            Emit($"csel {given[8]}, {given[8]}, {most[8]}, lo");
            if (way != "ll") Emit($"neg {given[8]}, {given[8]}");
            Emit($"dup {many[form]}, {given[form == "2d" ? 8 : 4]}");
            Emit($"{(way == "ra" ? "sshl" : "ushl")} {home[form]}, {source[form]}, {many[form]}");
            if (kept) Emit($"msr nzcv, {flags[8]}");
            Finish(target, home);
            return true;
        }
    }

    /// <summary>Instructions that put parts of two vectors together.</summary>
    /// <param name="name">The instruction without its v.</param><param name="all">Its operands without the number behind them.</param><param name="target">Where the result belongs.</param><param name="first">The first source.</param><param name="second">The second source.</param>
    /// <param name="number">The number behind them.</param><param name="counted">Whether there is one.</param>
    /// <returns>False for an instruction that is none, or one that is not known here.</returns>
    private bool Mix(string name, List<X64Operand> all, X64Operand target, X64Operand first, X64Operand second, int number, bool counted)
    {
        if (name == "pshufd" && counted) { Deal(target, second, second, "s", [number & 3, number >> 2 & 3, number >> 4 & 3, number >> 6], 4); return true; }
        if (name == "shufps" && counted) { Deal(target, first, second, "s", [number & 3, number >> 2 & 3, number >> 4 & 3, number >> 6], 2); return true; }
        if (name == "shufpd" && counted) { Deal(target, first, second, "d", [number & 1, number >> 1 & 1], 1); return true; }
        if (name is "pshuflw" or "pshufhw" && counted)
        {
            int up = name == "pshufhw" ? 4 : 0;
            int[] four = [up + (number & 3), up + (number >> 2 & 3), up + (number >> 4 & 3), up + (number >> 6)];
            Deal(target, second, second, "h", up == 0 ? [.. four, 4, 5, 6, 7] : [0, 1, 2, 3, .. four], 8);
            return true;
        }
        if (name == "palignr" && counted)
        {
            if (number > 31) { Clear(target); return true; }
            Lanes high = All(first), low = All(second), zero = new(VectorTemp()), home = Begin(target);
            if (number > 15) Emit($"movi {zero["2d"]}, #0");
            Emit(number % 16 == 0 ? $"mov {home["16b"]}, {(number == 0 ? low : high)["16b"]}" : number < 16 ? $"ext {home["16b"]}, {low["16b"]}, {high["16b"]}, #{number}" : $"ext {home["16b"]}, {high["16b"]}, {zero["16b"]}, #{number - 16}");
            Finish(target, home);
            return true;
        }
        if (name == "pshufb")
        {
            Lanes source = All(first), order = All(second), mask = new(VectorTemp()), home = Begin(target);
            // A place with its highest bit set gives a zero on x64, whatever the rest says. ARM64 gives one for each place that is not there.
            Emit($"movi {mask["16b"]}, #0x8f");
            Emit($"and {mask["16b"]}, {order["16b"]}, {mask["16b"]}");
            Emit($"tbl {home["16b"]}, {{{source["16b"]}}}, {mask["16b"]}");
            Finish(target, home);
            return true;
        }
        if (Regex.Match(name, "^(pblendvb|blendvps|blendvpd)$") is { Success: true })
        {
            // The older form takes its mask from xmm0 and may or may not say so; the newer one names it.
            bool named = _flow.Steps[_line]!.Name[0] == 'v';
            if (named && all.Count != 4) return false;
            Lanes choice = named ? All(all[3]) : new Lanes(_registers["xmm0"].Substring(1)), a = All(named ? first : target), b = All(all[named ? 2 : 1]);
            var mask = new Lanes(VectorTemp());
            string form = name[0] == 'p' ? "16b" : name.EndsWith("s", StringComparison.Ordinal) ? "4s" : "2d";
            Emit($"sshr {mask[form]}, {choice[form]}, #{(form == "16b" ? 7 : form == "4s" ? 31 : 63)}");
            Emit($"bsl {mask["16b"]}, {b["16b"]}, {a["16b"]}");
            Finish(target, mask);
            return true;
        }
        if (Regex.Match(name, "^(pblendw|blendps|blendpd)$") is { Success: true } && counted)
        {
            string letter = name == "pblendw" ? "h" : name == "blendps" ? "s" : "d";
            int parts = letter switch { "h" => 8, "s" => 4, _ => 2 };
            Lanes a = All(first), b = All(second);
            var made = new Lanes(VectorTemp());
            Emit($"mov {made["16b"]}, {a["16b"]}");
            for (int i = 0; i < parts; i++) if ((number >> i & 1) != 0) Emit($"mov {made[$"{letter}[{i}]"]}, {b[$"{letter}[{i}]"]}");
            Finish(target, made);
            return true;
        }
        if (Regex.Match(name, "^pack(us|ss)(wb|dw)$") is { Success: true } pack)
        {
            (string wide, string narrow, string full) = pack.Groups[2].Value == "wb" ? ("8h", "8b", "16b") : ("4s", "4h", "8h");
            Lanes a = All(first), b = All(second);
            var made = new Lanes(VectorTemp());
            string verb = pack.Groups[1].Value == "us" ? "sqxtun" : "sqxtn";
            Emit($"{verb} {made[narrow]}, {a[wide]}");
            Emit($"{verb}2 {made[full]}, {b[wide]}");
            Finish(target, made);
            return true;
        }
        return false;
    }

    /// <summary>Deals the parts of two vectors to a new one.</summary>
    /// <param name="target">Where the result belongs.</param><param name="first">The source of the first parts.</param><param name="second">The source of the others.</param><param name="letter">The size of a part: h, s or d.</param>
    /// <param name="order">For each part of the result the number of the part that goes there.</param><param name="turn">How many of them come from the first source.</param>
    private void Deal(X64Operand target, X64Operand first, X64Operand second, string letter, int[] order, int turn)
    {
        Lanes a = All(first), b = second == first ? a : All(second);
        string form = letter switch { "h" => "8h", "s" => "4s", _ => "2d" };
        if (a.Name == b.Name && letter == "s")
        {
            // The usual orders are one instruction each.
            string? short_ = string.Concat(order) switch
            {
                "0000" or "1111" or "2222" or "3333" => $"dup {{0}}.4s, {{1}}.s[{order[0]}]",
                "2301" => "ext {0}.16b, {1}.16b, {1}.16b, #8",
                "1230" => "ext {0}.16b, {1}.16b, {1}.16b, #4",
                "3012" => "ext {0}.16b, {1}.16b, {1}.16b, #12",
                "1032" => "rev64 {0}.4s, {1}.4s",
                "0101" => "dup {0}.2d, {1}.d[0]",
                "2323" => "dup {0}.2d, {1}.d[1]",
                "0022" => "trn1 {0}.4s, {1}.4s, {1}.4s",
                "1133" => "trn2 {0}.4s, {1}.4s, {1}.4s",
                "0011" => "zip1 {0}.4s, {1}.4s, {1}.4s",
                "2233" => "zip2 {0}.4s, {1}.4s, {1}.4s",
                "0202" => "uzp1 {0}.4s, {1}.4s, {1}.4s",
                "1313" => "uzp2 {0}.4s, {1}.4s, {1}.4s",
                _ => null,
            };
            if (short_ is not null)
            {
                Lanes home = Begin(target);
                Emit(string.Format(System.Globalization.CultureInfo.InvariantCulture, short_, "v" + home.Name, "v" + a.Name));
                Finish(target, home);
                return;
            }
        }
        var made = new Lanes(VectorTemp());
        Emit($"dup {made[form]}, {a[$"{letter}[{order[0]}]"]}");
        // The first part is everywhere now, so whoever wants it has it.
        for (int i = 1; i < order.Length; i++)
            if (order[i] != order[0] || (i >= turn && a.Name != b.Name)) Emit($"mov {made[$"{letter}[{i}]"]}, {(i < turn ? a : b)[$"{letter}[{order[i]}]"]}");
        Finish(target, made);
    }

    /// <summary>What has no family: products of halves, sums of differences, encryption, and the comparison of a whole vector with zero.</summary>
    /// <param name="name">The instruction without its v.</param><param name="target">Where the result belongs.</param><param name="first">The first source.</param><param name="second">The second source.</param>
    /// <param name="number">The number behind them.</param><param name="counted">Whether there is one.</param>
    /// <returns>False for an instruction that is not known here.</returns>
    private bool Special(string name, X64Operand target, X64Operand first, X64Operand second, int number, bool counted)
    {
        switch (name)
        {
            case "ptest":
            {
                X64Flag made = Made(_line);
                if (made == 0) return true;
                if (made == (X64Flag.Zero | X64Flag.Carry)) { Refuse(_origin, "both of its flags are read, and on ARM64 they are two questions"); return true; }
                Lanes a = All(target), b = All(second);
                var both = new Lanes(VectorTemp());
                Place bits = Temp();
                // ZF asks whether they have no bit in common, CF whether the second one has none that the first one lacks.
                Emit(made == X64Flag.Zero ? $"and {both["16b"]}, {a["16b"]}, {b["16b"]}" : $"bic {both["16b"]}, {b["16b"]}, {a["16b"]}");
                Emit($"umaxp {both["4s"]}, {both["4s"]}, {both["4s"]}");
                Emit($"fmov {bits[8]}, {both[8]}");
                Emit($"cmp {bits[8]}, #0");
                return true;
            }
            case "pmulhw" or "pmulhuw" or "pmaddwd":
            {
                Lanes a = All(first), b = All(second), low = new(VectorTemp()), high = new(VectorTemp()), home = Begin(target);
                string s = name == "pmulhuw" ? "u" : "s";
                Emit($"{s}mull {low["4s"]}, {a["4h"]}, {b["4h"]}");
                Emit($"{s}mull2 {high["4s"]}, {a["8h"]}, {b["8h"]}");
                Emit(name == "pmaddwd" ? $"addp {home["4s"]}, {low["4s"]}, {high["4s"]}" : $"uzp2 {home["8h"]}, {low["8h"]}, {high["8h"]}");
                Finish(target, home);
                return true;
            }
            case "pmuludq" or "pmuldq":
            {
                Lanes a = All(first), b = All(second), left = new(VectorTemp()), right = new(VectorTemp()), home = Begin(target);
                Emit($"xtn {left["2s"]}, {a["2d"]}");
                Emit($"xtn {right["2s"]}, {b["2d"]}");
                Emit($"{(name == "pmuludq" ? "u" : "s")}mull {home["2d"]}, {left["2s"]}, {right["2s"]}");
                Finish(target, home);
                return true;
            }
            case "psadbw":
            {
                Lanes a = All(first), b = All(second), home = Begin(target);
                Emit($"uabd {home["16b"]}, {a["16b"]}, {b["16b"]}");
                Emit($"uaddlp {home["8h"]}, {home["16b"]}");
                Emit($"uaddlp {home["4s"]}, {home["8h"]}");
                Emit($"uaddlp {home["2d"]}, {home["4s"]}");
                Finish(target, home);
                return true;
            }
            case "aesenc" or "aesenclast" or "aesdec" or "aesdeclast":
            {
                Lanes state = All(first), key = All(second), work = new(VectorTemp()), home = Begin(target);
                // ARM64 adds the key in front of a round and x64 behind it. So the round gets no key, and it is added at the end.
                string way = name[3] == 'e' ? "e" : "d";
                Emit($"movi {work["2d"]}, #0");
                Emit($"aes{way} {work["16b"]}, {state["16b"]}");
                if (!name.EndsWith("last", StringComparison.Ordinal)) Emit($"aes{(way == "e" ? "mc" : "imc")} {work["16b"]}, {work["16b"]}");
                Emit($"eor {home["16b"]}, {work["16b"]}, {key["16b"]}");
                Finish(target, home);
                return true;
            }
            case "pclmulqdq" when counted:
            {
                Lanes a = All(first), b = All(second), left = new(VectorTemp()), right = new(VectorTemp()), home = Begin(target);
                Emit($"dup {left["2d"]}, {a[$"d[{number & 1}]"]}");
                Emit($"dup {right["2d"]}, {b[$"d[{number >> 4 & 1}]"]}");
                Emit($"pmull {home["1q"]}, {left["1d"]}, {right["1d"]}");
                Finish(target, home);
                return true;
            }
            default: return false;
        }
    }
}
