using System;
using System.Runtime.CompilerServices;

namespace InlinePair;

/// <summary>A public class with assembly in it. Nobody who uses it needs the package, or notices that there is any.</summary>
public static class Sums
{
    /// <summary>Adds two numbers and says when that was too much.</summary>
    /// <param name="a">One.</param><param name="b">The other.</param>
    /// <returns>The sum, or the largest number.</returns>
    public static uint Saturated(uint a, uint b)
    {
#if NET8_0_OR_GREATER
        asm = """
            add     a, b
            sbb     eax, eax        ; all ones when there was a carry
            or      a, eax
            """;
        return a;
#else
        uint sum = unchecked(a + b);
        return sum < a ? uint.MaxValue : sum;
#endif
    }

    /// <summary>What this library runs, for the program that wants to know.</summary>
    /// <returns>A few words.</returns>
    public static string Running()
    {
#if NET8_0_OR_GREATER
        return asm.running;
#else
        return "C#";
#endif
    }

    /// <summary>A method that the program's own code gets as a copy when .NET optimizes it, with the text in it.</summary>
    /// <param name="n">Any number.</param><returns>Three times as much.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Tripled(int n)
    {
#if NET8_0_OR_GREATER
        return asm["lea eax, [n + n*2]"] ?? n * 3;
#else
        return n * 3;
#endif
    }
}
