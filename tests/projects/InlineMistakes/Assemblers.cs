/// <summary>What only an assembler knows: which operands an instruction takes. Behind each line stands the code and what it has to be about.</summary>
internal static class Assemblers
{
    /// <summary>One mistake on every line that has a comment.</summary><param name="a">A number.</param><param name="x">Another one.</param><returns>Nothing: this never runs.</returns>
    public static int All(int a, double x)
    {
        asm.x64 = "inc a; addsd x, 5; inc a";               // error ASM0225: addsd x, 5
        asm.arm64 = "add a, a, #1; add a, a, #1000001";     // error ASM0225: add a, a, #1000001
        if (asm.skipped) a++;
        asm.x64 = $"""
            movd    xmm0, {a}
            .next:  shl {a}, xmm0                           ; error ASM0225: shl {a}, xmm0
            """;
        asm.arm64 = """
            bfi     a, a, #40, #1                           // error ASM0225: bfi     a, a, #40, #1
            """;
        if (asm.skipped) a++;
        asm.x64 = "inc a; add a, [rsp + rsp]; .next: dec a; jnz .next"; // error ASM0225: add a, [rsp + rsp]
        if (asm.skipped) a++;
        return a;
    }
}
