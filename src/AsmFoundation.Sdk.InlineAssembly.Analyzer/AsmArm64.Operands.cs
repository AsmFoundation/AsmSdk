using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <content>What stands behind an instruction: registers and their parts, numbers, addresses.</content>
internal sealed partial class AsmArm64
{
    /// <summary>How many bytes an instruction works with.</summary>
    /// <param name="step">The instruction, with at least one operand.</param>
    /// <returns>1, 2, 4 or 8, as its first operand says it, or the register behind an address that says nothing; 0 when nobody says it.</returns>
    private static int Width(X64Line step) => step.Operands[0].Size > 0 ? step.Operands[0].Size : step.Operands.Skip(1).Where(o => o.Shape == X64Shape.Integer).Select(o => o.Size).FirstOrDefault();

    /// <summary>The register that an operand is.</summary>
    /// <param name="operand">An integer register of the text's own, or a C# value.</param>
    /// <returns>Its counterpart. Never for the stack pointer, whose value has to be calculated, see <see cref="Read"/>.</returns>
    private Place Register(X64Operand operand)
    {
        if (operand.Value is not null) return new Place(AsmWriter.Value(operand.Name), true);
        if (operand.Shape == X64Shape.Integer && _registers.TryGetValue(operand.Name, out string? number)) return new Place(number);
        Refuse(operand.Word, operand.Name == "rsp" ? "the stack pointer can only be moved by a number and used in an address" : "it is not written with the operands that it takes");
        return s_zero;
    }

    /// <summary>One of the registers that an instruction uses without naming it.</summary><param name="name">Its 64-bit name on x64.</param><returns>Its counterpart.</returns>
    private Place Register(string name) => new(_registers[name]);

    /// <summary>A number of the text as the instruction takes it.</summary>
    /// <param name="operand">The number.</param><param name="size">How many bytes the instruction works with.</param><param name="whole">Whether the instruction can take one of 64 bits, which only mov can.</param>
    /// <returns>Its lowest bytes, with the sign of the highest one of them.</returns>
    private long Number(X64Operand operand, int size, bool whole = false)
    {
        long number = operand.Number;
        // NASM would cut it, with a warning, and the CPU would extend what is left.
        if (size == 8 && !whole && number != (int)number) Refuse(operand.Word, "a number behind an instruction has 32 bits at most. Put it into a register first");
        return size switch { 1 => (sbyte)number, 2 => (short)number, 4 => (int)number, _ => number };
    }

    /// <summary>A number in a register.</summary>
    /// <param name="number">The number.</param><param name="size">4 or 8; less counts as 4.</param>
    /// <returns>The register that is always zero, or one that has got the number.</returns>
    private Place Constant(long number, int size)
    {
        if ((size == 8 ? number : (uint)number) == 0) return s_zero;
        Place place = Temp();
        Load(place, number, size);
        return place;
    }

    /// <summary>Puts a number into a register, with as few instructions as it takes.</summary>
    /// <param name="place">The register.</param><param name="number">The number.</param><param name="size">4 or 8; less counts as 4.</param>
    private void Load(Place place, long number, int size)
    {
        int parts = size == 8 ? 4 : 2;
        ulong bits = size == 8 ? (ulong)number : (uint)number;
        int[] part = [.. Enumerable.Range(0, parts).Select(i => (int)(bits >> 16 * i & 0xFFFF))];
        // One instruction writes 16 bits and makes all others zeros, or ones, or it repeats a run of ones.
        if (part.Count(p => p != 0) <= 1 || part.Count(p => p != 0xFFFF) <= 1 || Repeats(number, size)) { Emit($"mov {place[size]}, {Spelled(number, size)}"); return; }
        bool ones = part.Count(p => p == 0xFFFF) > part.Count(p => p == 0);
        bool first = true;
        for (int i = 0; i < parts; i++)
        {
            if (part[i] == (ones ? 0xFFFF : 0)) continue;
            string shift = i == 0 ? "" : $", lsl #{16 * i}";
            Emit(!first ? $"movk {place[size]}, #0x{part[i]:x}{shift}" : ones ? $"movn {place[size]}, #0x{~part[i] & 0xFFFF:x}{shift}" : $"movz {place[size]}, #0x{part[i]:x}{shift}");
            first = false;
        }
    }

    /// <summary>A number as an instruction's text.</summary>
    /// <param name="number">The number.</param><param name="size">4 or 8; less counts as 4.</param>
    /// <returns>Small ones as people write them, large ones by their bits.</returns>
    private static string Spelled(long number, int size) => number is > -65536 and < 65536 ? $"#{number}" : size == 8 ? $"#0x{number:x}" : $"#0x{(uint)number:x}";

    /// <summary>Whether ARM64's and, orr and eor can take a number as it is.</summary>
    /// <remarks>They take a run of ones that is turned round and repeated: 2, 4, 8, 16, 32 or 64 bits wide.</remarks>
    /// <param name="number">The number.</param><param name="size">4 or 8; less counts as 4.</param><returns>False also for zero and for all ones.</returns>
    private static bool Repeats(long number, int size)
    {
        ulong bits = size == 8 ? (ulong)number : (uint)number | (ulong)(uint)number << 32;
        if (bits is 0 or ulong.MaxValue) return false;
        for (int width = 2; width <= 64; width *= 2)
        {
            ulong mask = width == 64 ? ulong.MaxValue : (1UL << width) - 1, one = bits & mask;
            if (Enumerable.Range(0, 64 / width).Any(i => (bits >> width * i & mask) != one)) continue;
            // In a circle a single run of ones begins once and ends once.
            ulong turned = (one >> 1 | one << width - 1) & mask, edges = one ^ turned;
            int count = 0;
            for (; edges != 0; edges &= edges - 1) count++;
            return count == 2;
        }
        return false;
    }

    /// <summary>Whether ARM64's add, sub and cmp can take a number as it is.</summary><param name="number">The number.</param><returns>True for 12 bits, and for 12 bits with 12 zeros behind them.</returns>
    private static bool Adds(long number) => number is >= 0 and < 4096 || (number > 0 && number < 4096 * 4096 && number % 4096 == 0);

    /// <summary>The value of an operand in a register.</summary>
    /// <param name="operand">A register, a C# value, an address or a number.</param><param name="size">How many bytes of it are wanted.</param>
    /// <returns>A register with the value in its lowest bytes. Behind less than four bytes anything may follow; a part from memory is followed by zeros.</returns>
    private Place Read(X64Operand operand, int size)
    {
        switch (operand.Shape)
        {
            case X64Shape.Integer when operand.Name == "rsp":
                Place pointer = Temp();
                Emit($"add {pointer[8]}, sp, #{_frame - _flow.Level(_line)}");
                return pointer;
            case X64Shape.Integer when operand.High:
                Place second = Temp();
                Emit($"ubfx {second[4]}, {Register(operand)[4]}, #8, #8");
                return second;
            case X64Shape.Integer:
                return Register(operand);
            case X64Shape.Memory:
                string address = Address(operand, size);
                Place loaded = Temp();
                Emit($"{Loads(size)} {loaded[size]}, {address}");
                return loaded;
            case X64Shape.Number:
                return Constant(Number(operand, size), size);
            default:
                Refuse(operand.Word, "it takes an address that is fixed when the text is assembled. Take it with lea");
                return s_zero;
        }
    }

    /// <summary>The value of an operand in a register, with nothing else in it.</summary>
    /// <param name="operand">A register, a C# value, an address or a number.</param><param name="size">How many bytes it has.</param><param name="signed">Whether its highest bit goes on to the left.</param>
    /// <returns>A register whose 64 bits are the value.</returns>
    private Place Extended(X64Operand operand, int size, bool signed)
    {
        if (operand.Shape == X64Shape.Memory)
        {
            string address = Address(operand, size);
            Place loaded = Temp();
            Emit(signed && size < 8 ? $"ldrs{(size == 1 ? "b" : size == 2 ? "h" : "w")} {loaded[8]}, {address}" : $"{Loads(size)} {loaded[size]}, {address}");
            return loaded;
        }
        if (size == 8 || operand.Shape == X64Shape.Number) return Read(operand, size);
        Place place = Temp();
        if (operand.High) Emit($"{(signed ? "s" : "u")}bfx {place[signed ? 8 : 4]}, {Register(operand)[signed ? 8 : 4]}, #8, #8");
        else Emit(size == 4 && !signed ? $"mov {place[4]}, {Read(operand, size)[4]}" : $"{(signed ? "s" : "u")}xt{(size == 1 ? "b" : size == 2 ? "h" : "w")} {place[signed ? 8 : 4]}, {Read(operand, size)[4]}");
        return place;
    }

    /// <summary>The instruction that loads some bytes and makes everything above them zero.</summary><param name="size">1, 2, 4 or 8.</param><returns>ldrb, ldrh or ldr.</returns>
    private static string Loads(int size) => size switch { 1 => "ldrb", 2 => "ldrh", _ => "ldr" };

    /// <summary>The instruction that stores some bytes.</summary><param name="size">1, 2, 4 or 8.</param><returns>strb, strh or str.</returns>
    private static string Stores(int size) => size switch { 1 => "strb", 2 => "strh", _ => "str" };

    /// <summary>The register in which a new value for an operand can be made.</summary>
    /// <param name="operand">Where the value belongs.</param><param name="size">How many bytes it has.</param>
    /// <returns>The operand's own register when the value fills it, otherwise one in between. <see cref="Finish(X64Operand, int, Place, string?)"/> brings it from there.</returns>
    private Place Begin(X64Operand operand, int size) => operand.Shape == X64Shape.Integer && size >= 4 ? Register(operand) : Temp();

    /// <summary>Brings a value to where it belongs.</summary>
    /// <param name="operand">A register, a C# value or an address.</param><param name="size">How many bytes the value has. A part of a register is put beside the rest of it, as x64 does it.</param>
    /// <param name="value">The register that holds it, in its lowest bytes.</param><param name="address">The operand's address when it is calculated already.</param>
    private void Finish(X64Operand operand, int size, Place value, string? address = null)
    {
        if (operand.Shape == X64Shape.Memory) { Emit($"{Stores(size)} {value[size]}, {address ?? Address(operand, size)}"); return; }
        Place home = Register(operand);
        if (size >= 4) { if (home.Name != value.Name) Emit($"mov {home[size]}, {value[size]}"); return; }
        if (operand.Value is not null)
        {
            if (Looked(operand)) Emit($"bfxil {home[4]}, {value[4]}, #0, #{8 * size}");
            else if (home.Name != value.Name) Emit($"mov {home[4]}, {value[4]}");
            return;
        }
        if (value.Value)
        {
            // A C# value of 32 bits or less has only the shorter name, and the instruction below keeps the upper half of the register only with the longer one.
            Place copy = Temp();
            Emit($"mov {copy[4]}, {value[4]}");
            value = copy;
        }
        Emit(operand.High ? $"bfi {home[8]}, {value[8]}, #8, #8" : $"bfxil {home[8]}, {value[8]}, #0, #{8 * size}");
    }

    /// <summary>Whether somebody may look at what is above a C# value of 8 or 16 bits in its register. Only an address does that.</summary>
    /// <param name="value">The value.</param><returns>False for nearly all: then a new one can take the whole register.</returns>
    private bool Looked(X64Operand value) => _text.Words.Any(w => w.Kind == AsmKind.Operand && w.Address && w.Text == value.Name);

    /// <summary>How a C# value of less than 64 bits is extended where 64 are wanted. C# has done the same with the whole register.</summary>
    /// <param name="value">The value.</param><returns>sxtw for an int, uxtb for a byte, and so on.</returns>
    private static string Extension(AsmOperand value) =>
        (value.Stored?.SpecialType is SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32 ? "s" : "u") + "xt" + (value.Size switch { 1 => "b", 2 => "h", _ => "w" });

    /// <summary>An operand's address as a load or a store takes it. What ARM64 cannot calculate on the way is calculated in front.</summary>
    /// <param name="operand">The address.</param><param name="size">How many bytes are loaded or stored: the distance is counted in times of that.</param>
    /// <param name="plain">Whether the instruction takes nothing but a register, as the atomic ones do.</param>
    /// <returns>The address in brackets.</returns>
    private string Address(X64Operand operand, int size, bool plain = false)
    {
        long distance = operand.Number;
        X64Operand? first = operand.Base, index = operand.Index;
        int shift = operand.Scale switch { 2 => 1, 4 => 2, 8 => 3, _ => 0 };
        // Two registers without a factor can change places: the stack pointer has to be the first one, and an int the second.
        if (index is not null && shift == 0 && (index.Name == "rsp" || first is null || (first.Value is { Size: < 8 } && index.Size == 8))) (first, index) = (index, first);
        if (new[] { first, index }.FirstOrDefault(r => r is { Size: < 8, Value: null }) is { } narrow) Refuse(narrow.Word, "an address of 32 bits is cut on x64, and nothing on ARM64 does that");
        if (operand.Label is { } label)
        {
            if (first is not null || index is not null) Refuse(operand.Word, "it needs an address that is fixed when the text is assembled. Take it with lea first");
            Place place = Temp();
            Emit($"adr {place[8]}, {Goal(operand.Word, label)}{(distance == 0 ? "" : $" {(distance < 0 ? "-" : "+")} {Math.Abs(distance)}")}");
            return $"[{place[8]}]";
        }

        string? start = null;
        Place? own = null;
        if (first?.Name == "rsp")
        {
            // What lies above the text's own part belongs to the C# function, and on ARM64 something else lies there.
            if (index is null && distance + size > _flow.Level(_line)) Refuse(first.Word, "it looks at a part of the stack that is C#'s own");
            distance += _frame - _flow.Level(_line);
            start = "sp";
        }
        else if (first?.Value is { Size: < 8 } value)
        {
            own = Temp();
            Emit($"{Extension(value)} {own.Value[value.Stored?.IsUnsigned() == true ? 4 : 8]}, {Register(first)[4]}");
            start = own.Value[8];
        }
        else if (first is not null) start = Register(first)[8];

        if (index is not null)
        {
            if (start is null)
            {
                own = Temp();
                if (index.Value is { Size: < 8 } counted) Emit($"{Extension(counted)} {own.Value[counted.Stored?.IsUnsigned() == true ? 4 : 8]}, {Register(index)[4]}");
                Emit($"lsl {own.Value[8]}, {(index.Value is { Size: < 8 } ? own.Value : Register(index))[8]}, #{shift}");
                start = own.Value[8];
            }
            // In an address a C# value has its longer name, and C# has filled all of that register.
            else if (distance == 0 && !plain && (shift == 0 || operand.Scale == size)) return $"[{start}, {Register(index)[8]}{(shift == 0 ? "" : $", lsl #{shift}")}]";
            else
            {
                Place sum = own ?? Temp();
                Emit($"add {sum[8]}, {start}, {Added(index, shift)}");
                (own, start) = (sum, sum[8]);
            }
        }
        if (start is null) { Refuse(operand.Word, "the address is a number in the text, and what lies there on x64 does not lie there on ARM64"); return "[sp]"; }
        if (distance == 0) return $"[{start}]";
        if (!plain && (distance is >= -256 and < 256 || (distance > 0 && distance % size == 0 && distance / size < 4096))) return $"[{start}, #{distance}]";
        Place far = own ?? Temp();
        Emit(Adds(distance) ? $"add {far[8]}, {start}, #{distance}" : Adds(-distance) ? $"sub {far[8]}, {start}, #{-distance}" : Far());
        return $"[{far[8]}]";

        string Far()
        {
            Place number = Temp();
            Load(number, distance, 8);
            return $"add {far[8]}, {start}, {number[8]}";
        }
    }

    /// <summary>A register behind add with 64 bits, multiplied on the way.</summary>
    /// <param name="index">The register.</param><param name="shift">By how many bits it goes to the left, 0 to 3.</param>
    /// <returns>x3, lsl #2; or w3, sxtw #2 for an int of C#.</returns>
    private string Added(X64Operand index, int shift) => index.Value is { Size: < 8 } value ? $"{Register(index)[4]}, {Extension(value)}{(shift == 0 ? "" : $" #{shift}")}" : $"{Register(index)[8]}{(shift == 0 ? "" : $", lsl #{shift}")}";

    /// <summary>lea: calculates an address without looking at the memory there.</summary>
    /// <param name="target">The register for it.</param><param name="address">The address.</param>
    private void Calculate(X64Operand target, X64Operand address)
    {
        int size = target.Size;
        if (target.Shape != X64Shape.Integer || address.Shape != X64Shape.Memory) { Refuse(address.Word, "it is not written with the operands that it takes"); return; }
        X64Operand? first = address.Base, index = address.Index;
        int shift = address.Scale switch { 2 => 1, 4 => 2, 8 => 3, _ => 0 };
        if (index is not null && shift == 0 && (index.Name == "rsp" || first is null || (first.Value is { Size: < 8 } && index.Size == 8))) (first, index) = (index, first);
        Place home = Begin(target, size);
        if (address.Label is { } label)
        {
            if (first is not null || index is not null || size != 8) Refuse(address.Word, "it needs an address that is fixed when the text is assembled");
            Emit($"adr {home[8]}, {Goal(address.Word, label)}{(address.Number == 0 ? "" : $" {(address.Number < 0 ? "-" : "+")} {Math.Abs(address.Number)}")}");
            return;
        }
        // With 32 bits or less nothing above them matters, and the instructions for 32 bits do the same with one name for everything. That is not so when a
        // C# value of 64 bits or the stack pointer is among the registers.
        bool narrow = size < 8 && new[] { first, index }.All(r => r is null || (r.Name != "rsp" && r.Value is not { Size: 8 }));
        // In the other case the sum is made with 64 bits and cut at the end.
        int width = narrow ? 4 : 8;
        Place sum = narrow || size == 8 ? home : Temp();
        long distance = address.Number + (first?.Name == "rsp" ? _frame - _flow.Level(_line) : 0);
        if (width == 4) distance = (int)distance;
        string? start = first is null ? null : first.Name == "rsp" ? "sp" : narrow || first.Value is not { Size: < 8 } ? Register(first)[width] : Whole(first);
        if (index is not null)
        {
            string added = narrow ? $"{Register(index)[4]}{(shift == 0 ? "" : $", lsl #{shift}")}" : Added(index, shift);
            Place to = distance == 0 ? sum : Temp();
            if (start is null) Emit(shift == 0 ? $"mov {to[width]}, {(narrow || index.Value is not { Size: < 8 } ? Register(index)[width] : Whole(index))}" : $"lsl {to[width]}, {(narrow || index.Value is not { Size: < 8 } ? Register(index)[width] : Whole(index))}, #{shift}");
            else Emit($"add {to[width]}, {start}, {added}");
            start = to[width];
        }
        if (start is null) Load(sum, distance, width);
        // Also from a register to itself: with 32 bits that clears the upper half. A sum of two has done it already.
        else if (distance == 0) { if (start != sum[width] || (size == 4 && index is null)) Emit($"mov {sum[width]}, {start}"); }
        else if (Adds(distance)) Emit($"add {sum[width]}, {start}, #{distance}");
        else if (Adds(-distance)) Emit($"sub {sum[width]}, {start}, #{-distance}");
        else Emit($"add {sum[width]}, {start}, {Constant(distance, width)[width]}");
        if (!narrow && size < 8) Emit($"mov {home[4]}, {sum[4]}");
        if (size < 4) Finish(target, size, home);

        string Whole(X64Operand value)
        {
            Place place = Temp();
            Emit($"{Extension(value.Value!)} {place[value.Value!.Stored?.IsUnsigned() == true ? 4 : 8]}, {Register(value)[4]}");
            return place[8];
        }
    }
}

/// <summary>What the translator asks C#'s types.</summary>
internal static class AsmTypes
{
    /// <summary>Whether a number without a sign is stored, so that zeros are above it in a longer register.</summary>
    /// <param name="type">A type that a register can hold.</param><returns>True also for a bool and a char.</returns>
    public static bool IsUnsigned(this ITypeSymbol type) => type.SpecialType is not (SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_IntPtr);
}
