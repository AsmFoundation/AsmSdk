/// <summary>What the package's checks say, in an editor and in the build. Behind each line stands the code and the word that it has to be about.</summary>
internal static class Checks
{
    /// <summary>A mistake on every line that has a comment, or two.</summary><param name="a">A number.</param><param name="b">Another.</param><param name="c">A longer one.</param><returns>Nothing: this never runs.</returns>
    public static int All(int a, int b, long c)
    {
        asm = "ad a, b";                                    // error ASM0201: ad
        asm = "add a, d";                                   // error ASM0202: d
        asm = "add a, c";                                   // error ASM0204: c
        const string Text = "inc a";
        asm = Text;                                         // error ASM0205: asm = Text
        asm = @"add a, ""x""; mov a, zz";                   // error ASM0202: zz
        asm.x64 = """
            mov     eax, a
            add     eax, edx                                ; warning ASM0209: edx
            mov     b, ebx                                  ; error ASM0219: ebx
            """;
        if (asm.skipped) b = a;
        asm = "mov eax, [r8 + b]; cpuid; mov a, eax";       // warning ASM0209: r8 | error ASM0219: cpuid
        asm = "movd xmm0, a; rcpss xmm0, xmm0; movd a, xmm0"; // error ASM0222: rcpss
        return a + b;
    }
}
