using System;
using System.Collections.Generic;
using System.Linq;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>A calling convention: how C# hands over values, and what it wants back. The machine code is assembled once for each.</summary>
public enum AsmSystem
{
    /// <summary>x64 on Windows: four values in registers, and rsi, rdi and xmm6 to xmm15 belong to the caller.</summary>
    Windows,
    /// <summary>x64 on Linux and macOS (System V): six integers and eight floating-point values in registers.</summary>
    SystemV,
    /// <summary>ARM64 everywhere: eight of each.</summary>
    Arm64,
}

/// <summary>Where one C# value comes from and where it lives while the text runs.</summary>
/// <param name="operand">The value; null for the address where changed values are left for C#.</param>
/// <param name="source">The register that C# puts it in, or null when it comes on the stack.</param>
/// <param name="offset">For a value on the stack: its distance from the stack pointer at the function's first instruction.</param>
/// <param name="register">The register that the text uses for it, by its 64-bit or vector name; null when none was left.</param>
public sealed class AsmPlace(AsmOperand? operand, string? source, int offset, string? register)
{
    /// <summary>The value; null for the address where changed values are left for C#.</summary>
    public AsmOperand? Operand { get; } = operand;
    /// <summary>The register that C# puts it in, or null when it comes on the stack.</summary>
    public string? Source { get; } = source;
    /// <summary>For a value on the stack: its distance from the stack pointer at the function's first instruction.</summary>
    public int Offset { get; } = offset;
    /// <summary>The register that the text uses for it; null when none was left.</summary>
    public string? Register { get; } = register;
}

/// <summary>Gives every C# value of a text a register that the text does not use for anything else.</summary>
/// <remarks>
/// C# hands values over in fixed registers, and which ones differs between Windows and Linux. A text that says mul or
/// rdx would then overwrite one of them on one system and not on the other, an error that shows only there. So a value
/// whose register the text touches is moved to another one first, and registers that C# needs back are saved. Neither
/// costs anything in a text that does not touch them.
/// <para>
/// Where that would take one of the caller's registers, the values are looked at more closely: a register that the text uses only
/// while a value is not needed is good enough for that value, see <see cref="AsmLives"/>. And when that is not enough, a value may
/// also go where another one has come in that moves out itself. Then the moves have an order, see <see cref="Order"/>.
/// </para>
/// </remarks>
public sealed class AsmPlan
{
    /// <summary>The registers that a called function may change, best ones for a value first.</summary>
    private static readonly string[] s_windowsFree = ["r11", "r10", "r9", "r8", "rdx", "rcx", "rax", .. Range("xmm", 5, 0)], s_systemVFree = ["r11", "r10", "r9", "r8", "rdx", "rcx", "rsi", "rdi", "rax", .. Range("xmm", 15, 0)],
        s_arm64Free = [.. Range("x", 9, 15), "x8", .. Range("x", 7, 0), .. Range("v", 16, 31), .. Range("v", 7, 0)];
    /// <summary>The registers that belong to the caller. A value goes there only when no other is left, because then it has to be saved.</summary>
    private static readonly string[] s_windowsKept = ["rbx", "rsi", "rdi", .. Range("r", 12, 15), "rbp", .. Range("xmm", 6, 15)], s_systemVKept = ["rbx", .. Range("r", 12, 15), "rbp"],
        s_arm64Kept = [.. Range("x", 19, 28), .. Range("v", 8, 15)];
    /// <summary>The registers that integers and addresses arrive in, first to last.</summary>
    private static readonly string[] s_windowsIn = ["rcx", "rdx", "r8", "r9"], s_systemVIn = ["rdi", "rsi", "rdx", "rcx", "r8", "r9"];

    /// <summary>The calling convention.</summary>
    public AsmSystem System { get; }
    /// <summary>The registers that the text uses itself, so that nothing can wait in them.</summary>
    public ISet<string> Touched { get; }
    /// <summary>The values in the text's order, and last the address for changed values when one was asked for.</summary>
    public IReadOnlyList<AsmPlace> Places { get; }
    /// <summary>The registers to put back before C# goes on: the caller's own ones that the text or a value uses.</summary>
    public IReadOnlyList<string> Saved { get; }
    /// <summary>Where the address of a C# local comes in, whether or not it gets a register of its own. It means something only when C# passes one.</summary>
    public AsmPlace Carrier { get; }

    /// <summary>Chooses the registers of a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="system">The calling convention.</param>
    /// <param name="address">Whether the address of a C# local needs a register while the text runs: for changed values that go back through memory, or for registers that wait there.</param>
    /// <param name="fill">How many values without a meaning C# passes in front of that address, so that it comes on the stack and stays there.</param>
    public AsmPlan(AsmText text, AsmSystem system, bool address, int fill = 0)
    {
        System = system;
        ISet<string> touched = Touched = text.Touched(system);
        List<(AsmOperand? Operand, bool Vector, string? Source, int Offset)> all = [.. Arrive(system, [.. text.Operands, .. Enumerable.Repeat<AsmOperand?>(null, fill + 1)])];
        Carrier = new AsmPlace(null, all[all.Count - 1].Source, all[all.Count - 1].Offset, null);
        List<(AsmOperand? Operand, bool Vector, string? Source, int Offset)> arriving = [.. all.Where((_, i) => i < text.Operands.Count || (address && i == all.Count - 1))];
        // A register that another value still waits in is no new home for anybody. So no move can overwrite a value, in any order.
        var taken = new HashSet<string>(arriving.Where(a => a.Source is not null).Select(a => a.Source!));
        string[] free = system switch { AsmSystem.Windows => s_windowsFree, AsmSystem.SystemV => s_systemVFree, _ => s_arm64Free }, kept = Kept(system);
        AsmPlace[] places = Choose(Against(_ => touched));
        foreach (Func<AsmPlace[]?> other in new Func<AsmPlace[]?>[]
        {
            () => !text.Lives.Known ? null : Choose(Against(operand => operand is null ? touched : text.Lives.Against(operand, system))),
            () => Match(Against(_ => touched)),
            () => !text.Lives.Known ? null : Match(Against(operand => operand is null ? touched : text.Lives.Against(operand, system))),
        })
        {
            // Nearly every text is done here. The others are asked in the order of what they take: time first, then moves in the machine code.
            if (Cost(places) == 0) break;
            if (other() is { } closer && Cost(closer) < Cost(places)) places = closer;
        }
        Places = places;

        // The registers that speak against each value.
        ISet<string>[] Against(Func<AsmOperand?, ISet<string>> against) =>
            [.. arriving.Select(a => a.Operand is { } value && text.Unfit(value) is { Count: > 0 } unfit ? new HashSet<string>(against(value).Concat(unfit)) : against(a.Operand))];

        // Gives each value a register that nothing speaks against: the one that it comes in, if possible.
        AsmPlace[] Choose(ISet<string>[] not)
        {
            var used = new HashSet<string>(taken);
            var chosen = new AsmPlace[arriving.Count];
            // Whoever has the least choice chooses first. Where all have the same, that is the order in which they come.
            foreach (int i in Enumerable.Range(0, arriving.Count).OrderBy(i => free.Count(r => IsVector(r) == arriving[i].Vector && !not[i].Contains(r))))
            {
                (AsmOperand? operand, bool vector, string? source, int offset) = arriving[i];
                string? home = source is not null && !not[i].Contains(source) ? source : free.Concat(kept).FirstOrDefault(r => IsVector(r) == vector && !not[i].Contains(r) && !used.Contains(r));
                if (home is not null) used.Add(home);
                chosen[i] = new AsmPlace(operand, source, offset, home);
            }
            return chosen;
        }

        // The same where a value may also go into a register that another one moves out of. One after the other gets the best register, and whoever has had
        // it looks for a new one. So no register stays empty while somebody has none: when this fails, there are too few.
        AsmPlace[] Match(ISet<string>[] not)
        {
            var owners = new Dictionary<string, int>();
            foreach (IEnumerable<string> from in new[] { free, free.Concat(kept) })
                foreach (int i in Enumerable.Range(0, arriving.Count))
                    if (!owners.ContainsValue(i)) Seek(i, from, []);
            return [.. arriving.Select((a, i) => new AsmPlace(a.Operand, a.Source, a.Offset, owners.Where(o => o.Value == i).Select(o => o.Key).FirstOrDefault()))];

            bool Seek(int value, IEnumerable<string> from, HashSet<string> seen)
            {
                (AsmOperand? operand, bool vector, string? source, _) = arriving[value];
                foreach (string register in (source is null ? from : from.Prepend(source)).Where(r => IsVector(r) == vector && !not[value].Contains(r)))
                {
                    // The address of a local that only the function around the text needs moves before all others do, so nobody may be there.
                    if ((operand is null && !text.ThroughMemory && register != source && taken.Contains(register)) || !seen.Add(register)) continue;
                    if (owners.TryGetValue(register, out int other) && !Seek(other, from, seen)) continue;
                    owners[register] = value;
                    return true;
                }
                return false;
            }
        }

        // How many values have no register, which is an error, or one of the caller's, which is a save and keeps the text out of .NET's code.
        int Cost(AsmPlace[] places) => places.Sum(p => p.Register is null ? 100 : kept.Contains(p.Register) ? 1 : 0);
        // x30 holds the way back to C#; the text loses it as soon as it calls something.
        Saved = [.. kept.Concat(system == AsmSystem.Arm64 ? ["x29", "x30"] : []).Where(r => touched.Contains(r) || places.Any(p => p.Register == r))];
    }

    /// <summary>Puts the moves of some values into an order in which none overwrites what another one still needs.</summary>
    /// <remarks>All of them are meant to happen at once. Where the registers form a ring, nobody can go first, and two of them change places.</remarks>
    /// <param name="places">The values that have to move, those from the stack included.</param>
    /// <returns>For each step where it takes the value from, null for the value's place on the stack, and whether the two registers swap what is in them.</returns>
    public static IEnumerable<(AsmPlace Place, string? Source, bool Swap)> Order(IEnumerable<AsmPlace> places)
    {
        List<(AsmPlace Place, string Source)> waiting = [];
        List<AsmPlace> stack = [];
        foreach (AsmPlace place in places)
            if (place.Source is { } source) waiting.Add((place, source));
            else stack.Add(place);
        while (waiting.Count > 0)
        {
            int next = waiting.FindIndex(w => !waiting.Exists(o => o.Source == w.Place.Register));
            (AsmPlace place, string from) = waiting[Math.Max(next, 0)];
            waiting.RemoveAt(Math.Max(next, 0));
            yield return (place, from, next < 0);
            if (next >= 0) continue;
            // Whoever has waited where this one is now is where this one was. The last one of a ring has come home with that.
            int moved = waiting.FindIndex(w => w.Source == place.Register);
            if (waiting[moved].Place.Register == from) waiting.RemoveAt(moved);
            else waiting[moved] = (waiting[moved].Place, from);
        }
        // Nobody waits in a register any more.
        foreach (AsmPlace place in stack) yield return (place, null, false);
    }

    /// <summary>The first value that found no register, or null when all have one.</summary>
    public AsmPlace? Missing => Places.FirstOrDefault(p => p.Register is null);

    /// <summary>The register for the address of the changed values.</summary>
    /// <exception cref="InvalidOperationException">The plan was made without one.</exception>
    public string Address => Places.Last(p => p.Operand is null).Register!;

    /// <summary>What a value is called in the machine code.</summary>
    /// <param name="operand">One of the text's operands.</param>
    /// <param name="bytes">How much of its register is meant.</param>
    /// <returns>ecx for four bytes of rcx, w3 for four bytes of x3, d2 for a double in v2.</returns>
    public string Name(AsmOperand operand, int bytes) => Part(Places.First(p => p.Operand?.Name == operand.Name).Register!, bytes);

    /// <summary>The name of a part of a register.</summary>
    /// <param name="register">Its 64-bit or vector name.</param>
    /// <param name="bytes">1, 2, 4 or 8.</param>
    /// <returns>The name the assembler knows for it. ARM64 has none for less than four bytes and gives those.</returns>
    public static string Part(string register, int bytes)
    {
        if (register[0] == 'x' && char.IsDigit(register[1])) return bytes == 8 ? register : "w" + register.Substring(1);
        if (register[0] == 'v') return (bytes == 8 ? "d" : "s") + register.Substring(1);
        if (register.StartsWith("xmm", StringComparison.Ordinal) || bytes == 8) return register;
        if (char.IsDigit(register[1])) return register + bytes switch { 4 => "d", 2 => "w", _ => "b" };
        string old = register.Substring(1);
        // rax has al, but rsi has sil.
        return bytes switch { 4 => "e" + old, 2 => old, _ => old[1] == 'x' ? old[0] + "l" : old + "l" };
    }

    /// <summary>The registers that a called function may change.</summary>
    /// <param name="system">The calling convention.</param>
    /// <returns>Their 64-bit and vector names.</returns>
    public static IEnumerable<string> Volatile(AsmSystem system) => system switch { AsmSystem.Windows => s_windowsFree, AsmSystem.SystemV => s_systemVFree, _ => [.. s_arm64Free, "x16", "x17", "x30"] };

    /// <summary>All registers whose names begin in the same way, for a name that is put together only later.</summary>
    /// <param name="x64">Which CPU.</param>
    /// <param name="letters">xmm, ymm, zmm or r; w, x or the letter of an ARM64 vector.</param>
    /// <returns>Their 64-bit and vector names. For r only the numbered ones: the others stand in the text by their own names.</returns>
    public static IEnumerable<string> Family(bool x64, string letters) => (x64, letters.ToLowerInvariant()) switch { (true, "r") => Range("r", 8, 15), (true, _) => Range("xmm", 0, 15), (_, "w" or "x") => Range("x", 0, 30), _ => Range("v", 0, 31) };

    /// <summary>The registers that belong to the caller.</summary><param name="system">The calling convention.</param><returns>Their names, in the order in which values may borrow them.</returns>
    private static string[] Kept(AsmSystem system) => system switch { AsmSystem.Windows => s_windowsKept, AsmSystem.SystemV => s_systemVKept, _ => s_arm64Kept };

    /// <summary>Whether a name is a vector register's.</summary><param name="register">A 64-bit or vector name.</param><returns>True for xmm and v.</returns>
    public static bool IsVector(string register) => register[0] == 'v' || register.StartsWith("xmm", StringComparison.Ordinal);

    /// <summary>Follows the calling convention: where does C# put each value?</summary>
    /// <param name="system">The calling convention.</param>
    /// <param name="operands">The values in order; null stands for an address.</param>
    /// <returns>Each value's register, or its place on the stack.</returns>
    private static IEnumerable<(AsmOperand?, bool, string?, int)> Arrive(AsmSystem system, IReadOnlyList<AsmOperand?> operands)
    {
        int integers = 0, vectors = 0, stack = 0;
        for (int i = 0; i < operands.Count; i++)
        {
            bool vector = operands[i]?.Vector == true;
            // Windows counts all values together, the others count each kind on its own.
            int place = system == AsmSystem.Windows ? i : vector ? vectors++ : integers++;
            string? register = (system, vector) switch
            {
                (AsmSystem.Arm64, _) => place < 8 ? (vector ? "v" : "x") + place : null,
                (_, true) => place < (system == AsmSystem.Windows ? 4 : 8) ? "xmm" + place : null,
                (AsmSystem.Windows, _) => place < 4 ? s_windowsIn[place] : null,
                _ => place < 6 ? s_systemVIn[place] : null,
            };
            // Above the return address; on Windows the first four keep their places there although they come in registers.
            int offset = register is not null ? 0 : system switch { AsmSystem.Windows => 8 * (i + 1), AsmSystem.SystemV => 8 * ++stack, _ => 8 * stack++ };
            yield return (operands[i], vector, register, offset);
        }
    }

    /// <summary>Names with numbers, upwards or downwards.</summary>
    /// <param name="name">The letters.</param><param name="from">The first number.</param><param name="to">The last.</param>
    /// <returns>name0, name1 ...</returns>
    private static IEnumerable<string> Range(string name, int from, int to) => Enumerable.Range(0, Math.Abs(to - from) + 1).Select(i => name + (from < to ? from + i : from - i));
}
