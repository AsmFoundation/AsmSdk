using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>x64's flags, as far as an instruction can ask for them.</summary>
[Flags]
internal enum X64Flag
{
    /// <summary>None of them.</summary>
    None = 0,
    /// <summary>CF: a carry out of the highest bit, a borrow, the bit that a shift has pushed out.</summary>
    Carry = 1,
    /// <summary>ZF: the result was zero.</summary>
    Zero = 2,
    /// <summary>SF: the result's highest bit.</summary>
    Sign = 4,
    /// <summary>OF: a result that does not fit a signed number.</summary>
    Overflow = 8,
    /// <summary>PF: whether the lowest byte has an even number of ones. ARM64 has nothing like it; only behind a floating-point comparison it means something else, and can be asked for.</summary>
    Parity = 16,
    /// <summary>All of them.</summary>
    All = 31,
}

/// <summary>Where x64's flags are in ARM64's four, N, Z, C and V, behind a certain instruction.</summary>
/// <remarks>The two CPUs agree about most of it and disagree about the borrow: behind a subtraction x64's CF is 1 when there was one, and ARM64's C is 0.</remarks>
internal enum FlagForm
{
    /// <summary>Behind subs and cmp: CF is not C; ZF, SF and OF are Z, N and V.</summary>
    Subtract,
    /// <summary>Behind adds, ands and tst: CF is C; ZF, SF and OF are Z, N and V.</summary>
    Add,
    /// <summary>As the two before, for an instruction that says nothing about CF: inc and dec.</summary>
    Rest,
    /// <summary>Behind a comparison of 8 or 16 bits that was made with 32: which one was smaller is right, but not SF and OF on their own.</summary>
    Narrow,
    /// <summary>Behind a tst of one bit: CF is not Z, and nothing is known about the others.</summary>
    Bit,
    /// <summary>Behind a comparison of a product with its lower half: CF and OF are not Z.</summary>
    Product,
    /// <summary>Behind a comparison with zero whose answer goes to CF: CF is Z.</summary>
    Empty,
    /// <summary>Behind fcmp: only four of the sixteen states exist, and "not a number" is one of them.</summary>
    Float,
}

/// <summary>An answer in ARM64's words: one condition, or two that belong together.</summary>
/// <param name="first">The first condition.</param><param name="second">The second one; null when one is enough.</param><param name="both">With two: whether both have to hold, or one of them.</param>
internal readonly struct ArmCondition(string first, string? second, bool both)
{
    /// <summary>The first condition.</summary>
    public string First { get; } = first;
    /// <summary>The second one; null when one is enough.</summary>
    public string? Second { get; } = second;
    /// <summary>With two: true when both have to hold, false when one of them is enough.</summary>
    public bool Both { get; } = both;

    /// <summary>The opposite of one condition.</summary>
    /// <param name="condition">One of ARM64's conditions.</param>
    /// <returns>The condition that holds exactly when the other one does not.</returns>
    public static string Not(string condition) => X64Flags.Conditions[Array.FindIndex(X64Flags.Conditions, c => c.Name == condition) ^ 1].Name;
}

/// <summary>What x64's instructions do with the flags, and how their conditions are asked on ARM64.</summary>
/// <remarks>
/// Nothing here is a table of pairs that somebody has to believe. What a condition means is written down once for each CPU, and where the flags
/// are once for each <see cref="FlagForm"/>; the pairs are found by trying all sixteen states of ARM64's flags.
/// </remarks>
internal static class X64Flags
{
    /// <summary>x64's conditions by their endings, numbered as in its machine code: an odd one is the opposite of the one before it.</summary>
    private static readonly string[] s_endings = ["o", "no", "b c nae", "ae nb nc", "e z", "ne nz", "be na", "a nbe", "s", "ns", "p pe", "np po", "l nge", "ge nl", "le ng", "g nle"];
    /// <summary>The same by name.</summary>
    private static readonly Dictionary<string, int> s_numbers = s_endings.SelectMany((names, number) => names.Split(' ').Select(name => (name, number))).ToDictionary(p => p.name, p => p.number);
    /// <summary>Instructions with a condition in their names.</summary>
    private static readonly Regex s_conditional = new("^(?:j|set|cmov)(?<condition>[a-z]+)$");

    /// <summary>ARM64's conditions in pairs of opposites, each with what it asks N, Z, C and V.</summary>
    public static (string Name, Func<bool, bool, bool, bool, bool> Holds)[] Conditions { get; } =
    [
        ("eq", (n, z, c, v) => z), ("ne", (n, z, c, v) => !z), ("hs", (n, z, c, v) => c), ("lo", (n, z, c, v) => !c), ("mi", (n, z, c, v) => n), ("pl", (n, z, c, v) => !n), ("vs", (n, z, c, v) => v), ("vc", (n, z, c, v) => !v),
        ("hi", (n, z, c, v) => c && !z), ("ls", (n, z, c, v) => !(c && !z)), ("ge", (n, z, c, v) => n == v), ("lt", (n, z, c, v) => n != v), ("gt", (n, z, c, v) => !z && n == v), ("le", (n, z, c, v) => !(!z && n == v)),
    ];

    /// <summary>The number of the condition in an instruction's name.</summary>
    /// <param name="instruction">Its name in lower case.</param>
    /// <returns>x64's own number, 0 to 15; null for an instruction without one, such as jmp.</returns>
    public static int? Condition(string instruction) => s_conditional.Match(instruction) is { Success: true } match && s_numbers.TryGetValue(match.Groups["condition"].Value, out int number) ? number : null;

    /// <summary>The number of x64's condition "carry", which is what adc and its kind ask for.</summary>
    public const int Carry = 2;

    /// <summary>The flags that a condition looks at.</summary>
    /// <param name="condition">Its number.</param>
    /// <returns>One to three of them.</returns>
    public static X64Flag Asked(int condition) => (condition / 2) switch
    {
        0 => X64Flag.Overflow,
        1 => X64Flag.Carry,
        2 => X64Flag.Zero,
        3 => X64Flag.Carry | X64Flag.Zero,
        4 => X64Flag.Sign,
        5 => X64Flag.Parity,
        6 => X64Flag.Sign | X64Flag.Overflow,
        _ => X64Flag.Zero | X64Flag.Sign | X64Flag.Overflow,
    };

    /// <summary>What an instruction does with the flags.</summary>
    /// <param name="line">The instruction.</param>
    /// <returns>The flags that it reads, those that it gives a new meaning, and those that mean nothing behind it. All others stay what they were.</returns>
    public static (X64Flag Reads, X64Flag Sets, X64Flag Loses) Of(X64Line line)
    {
        const X64Flag C = X64Flag.Carry, Z = X64Flag.Zero, S = X64Flag.Sign, O = X64Flag.Overflow, P = X64Flag.Parity, All = X64Flag.All, None = X64Flag.None;
        string name = line.Name;
        if (Condition(name) is { } condition) return (Asked(condition), None, None);
        // A shift by nothing leaves the flags alone. By cl nobody knows whether it was one, so whoever reads them behind it may get older ones.
        int? count = line.Operands.Count > 0 && line.Operands[line.Operands.Count - 1] is { Shape: X64Shape.Number } number ? (int)number.Number & (Wide(line) ? 63 : 31) : null;
        switch (name)
        {
            case "add" or "sub" or "cmp" or "neg" or "xadd" or "cmpxchg" or "and" or "or" or "xor" or "test" or "popcnt": return (None, All, None);
            case "adc" or "sbb": return (C, All, None);
            case "inc" or "dec": return (None, Z | S | O | P, None);
            case "andn" or "blsr" or "blsi" or "blsmsk" or "bzhi": return (None, C | Z | S | O, P);
            case "bextr": return (None, C | Z | O, S | P);
            case "shl" or "sal" or "shr" or "sar":
                // The overflow of a shift by one is defined, and useful only for the one that is an addition.
                return count == 0 ? (None, None, None) : count is null ? (None, None, All) : count == 1 && name != "shr" ? (None, All, None) : (None, C | Z | S | P, O);
            case "shld" or "shrd": return count == 0 ? (None, None, None) : count is null ? (None, None, All) : (None, Z | S | P, C | O);
            case "rol" or "ror": return count == 0 ? (None, None, None) : count is null ? (None, None, C | O) : (None, C, O);
            case "rcl" or "rcr": return count == 0 ? (None, None, None) : (C, C, O);
            case "mul" or "imul": return (None, C | O, Z | S | P);
            case "div" or "idiv": return (None, None, All);
            case "bt" or "bts" or "btr" or "btc": return (None, C, S | O | P);
            case "bsf" or "bsr": return (None, Z, C | S | O | P);
            case "tzcnt" or "lzcnt": return (None, C | Z, S | O | P);
            case "comiss" or "comisd" or "ucomiss" or "ucomisd" or "vcomiss" or "vcomisd" or "vucomiss" or "vucomisd": return (None, All, None);
            case "ptest" or "vptest": return (None, C | Z, S | O | P);
            case "clc" or "stc": return (None, C, None);
            case "cmc": return (C, C, None);
            case "loope" or "loopz" or "loopne" or "loopnz": return (Z, None, None);
            default: return (None, None, None);
        }
    }

    /// <summary>Whether an instruction works with 64 bits, which decides how much of a shift's count it looks at.</summary>
    /// <param name="line">The instruction.</param><returns>True when its first operand has 8 bytes.</returns>
    private static bool Wide(X64Line line) => line.Operands[0].Size == 8;

    /// <summary>How a condition of x64 is asked on ARM64.</summary>
    /// <param name="condition">Its number.</param>
    /// <param name="forms">For each flag the forms in which it may arrive, one for each instruction that may have set it last.</param>
    /// <returns>One condition or two, right for each of the forms and each state; null when there are none.</returns>
    public static ArmCondition? Find(int condition, Func<X64Flag, IEnumerable<FlagForm>> forms)
    {
        FlagForm[] carry = Forms(X64Flag.Carry), zero = Forms(X64Flag.Zero), sign = Forms(X64Flag.Sign), overflow = Forms(X64Flag.Overflow), parity = Forms(X64Flag.Parity);
        // What the answer has to be in each state; null where the state cannot occur.
        var wanted = new bool?[16];
        for (int state = 0; state < 16; state++)
        {
            // A state that one of the flags' instructions never leaves cannot occur: all of its flags are in the same four bits.
            if (new[] { carry, zero, sign, overflow, parity }.Any(f => f.Length > 0 && f.All(form => Meaning(form, state) is null))) continue;
            bool? c = Agreed(carry, m => m.Carry), z = Agreed(zero, m => m.Zero), p = Agreed(parity, m => m.Parity);
            bool? holds = (condition / 2) switch
            {
                0 => Agreed(overflow, m => m.Overflow),
                1 => c,
                2 => z,
                3 => c | z,
                4 => Agreed(sign, m => m.Sign),
                5 => p,
                6 => Less(),
                _ => z | Less(),
            };
            // Three-valued logic would let "true or unknown" pass. That is right: the answer is known then.
            if (holds is null) return null;
            wanted[state] = holds.Value != (condition % 2 == 1);

            // SF and OF together. Some comparisons know only whether they differ, and that is all that anybody asks them for.
            bool? Less() => Agreed([.. sign.Union(overflow)], m => m.Less);

            bool? Agreed(FlagForm[] all, Func<(bool? Carry, bool? Zero, bool? Sign, bool? Overflow, bool? Parity, bool? Less), bool?> flag)
            {
                bool?[] values = [.. all.Select(form => Meaning(form, state)).Where(m => m is not null).Select(m => flag(m!.Value)).Distinct()];
                return values.Length == 1 ? values[0] : null;
            }
        }

        foreach ((string name, _) in Conditions) if (Fits(new ArmCondition(name, null, false))) return new ArmCondition(name, null, false);
        foreach (bool both in new[] { false, true })
            foreach ((string first, _) in Conditions)
                foreach ((string second, _) in Conditions)
                    if (Fits(new ArmCondition(first, second, both))) return new ArmCondition(first, second, both);
        return null;

        FlagForm[] Forms(X64Flag flag) => (Asked(condition) & flag) == 0 ? [] : [.. forms(flag).Distinct()];

        bool Fits(ArmCondition answer) => Enumerable.Range(0, 16).All(state => wanted[state] is not { } want || want == (answer.Second is null ? Holds(answer.First, state)
            : answer.Both ? Holds(answer.First, state) && Holds(answer.Second, state) : Holds(answer.First, state) || Holds(answer.Second, state)));

        static bool Holds(string name, int state) => Conditions.First(c => c.Name == name).Holds((state & 8) != 0, (state & 4) != 0, (state & 2) != 0, (state & 1) != 0);
    }

    /// <summary>What x64's flags are in one state of ARM64's.</summary>
    /// <param name="form">Where they are.</param><param name="state">N, Z, C and V as four bits, N the highest.</param>
    /// <returns>Each flag, null for one that nothing is known about, and whether SF and OF differ. Null for a state that cannot occur.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is a form that nobody has written the meaning of down here.</exception>
    private static (bool? Carry, bool? Zero, bool? Sign, bool? Overflow, bool? Parity, bool? Less)? Meaning(FlagForm form, int state)
    {
        bool n = (state & 8) != 0, z = (state & 4) != 0, c = (state & 2) != 0, v = (state & 1) != 0;
        return form switch
        {
            FlagForm.Subtract => (!c, z, n, v, null, n != v),
            FlagForm.Add => (c, z, n, v, null, n != v),
            FlagForm.Rest => (null, z, n, v, null, n != v),
            FlagForm.Narrow => (!c, z, null, null, null, n != v),
            FlagForm.Bit => (!z, null, null, null, null, null),
            FlagForm.Product => (!z, null, null, !z, null, null),
            FlagForm.Empty => (z, null, null, null, null, null),
            // comisd says "less" with CF, "equal" with ZF and "not a number" with all three; SF and OF are always 0.
            FlagForm.Float => state switch
            {
                0b1000 => (true, false, false, false, false, false),
                0b0110 => (false, true, false, false, false, false),
                0b0010 => (false, false, false, false, false, false),
                0b0011 => (true, true, false, false, true, false),
                _ => null,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }
}
