using System.Runtime.Intrinsics.X86;

/// <summary>Vectors, what a text can say in the assembler's own language, and memory that threads share.</summary>
internal static unsafe class Vectors
{
    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    public static void Run(Action<string, object?, object?> check)
    {
        float[] a = [.. Enumerable.Range(1, 37).Select(i => i * 0.5f)], b = [.. Enumerable.Range(1, 37).Select(i => i - 20f)];
        float expected = 0;
        for (int i = 0; i < a.Length; i++) expected += a[i] * b[i];
        check("a product of two rows, four numbers at a time", Dot(a, b), expected);
        check("the same with eight where the CPU can do that", DotWide(a, b), expected);
        byte[] text = [.. "What is the first line?\nAnd the second?"u8];
        check("a byte in a row, sixteen at a time", (Find(text, (byte)'\n'), Find(text, (byte)'#')), (23, -1));
        check("names, macros and repetitions", Language(5, 3), (10 + 6, 3 * 4));
        check("a macro that returns", (Leave(-7), Leave(7)), (-1, 14));
        check("counters of four threads", Count(20000), 80000);
        check("a lock of one byte", Lock(20000), 80000);
    }

    /// <summary>Four numbers at a time, and the rest one by one.</summary><param name="a">One row.</param><param name="b">Another of the same length.</param><returns>The sum of the products.</returns>
    private static float Dot(float[] a, float[] b)
    {
        float sum = 0;
        nint n = a.Length;
        fixed (float* p = a, q = b)
            asm = """
                    xorps   xmm0, xmm0
                    xor     eax, eax
                    lea     rcx, [n - 4]
                    jmp     .test
                .four:
                    movups  xmm1, [p + rax*4]
                    movups  xmm2, [q + rax*4]
                    mulps   xmm1, xmm2
                    addps   xmm0, xmm1
                    add     rax, 4
                .test:
                    cmp     rax, rcx
                    jle     .four
                    movhlps xmm1, xmm0
                    addps   xmm0, xmm1
                    pshufd  xmm1, xmm0, 1
                    addss   xmm0, xmm1
                    jmp     .last
                .one:
                    movss   xmm1, [p + rax*4]
                    mulss   xmm1, [q + rax*4]
                    addss   xmm0, xmm1
                    inc     rax
                .last:
                    cmp     rax, n
                    jl      .one
                    movss   sum, xmm0
                """;
        return sum;
    }

    /// <summary>With AVX2 and FMA, which only some CPUs have: C# asks first, and nobody else does.</summary><param name="a">One row.</param><param name="b">Another of the same length.</param><returns>The sum of the products.</returns>
    private static float DotWide(float[] a, float[] b)
    {
        if (!Avx2.IsSupported || !Fma.IsSupported) return Dot(a, b);
        float sum = 0;
        nint n = a.Length;
        fixed (float* p = a, q = b)
        {
            asm.x64 = """
                    vxorps  ymm0, ymm0, ymm0
                    xor     eax, eax
                    lea     rcx, [n - 8]
                    jmp     .test
                .eight:
                    vmovups ymm1, [p + rax*4]
                    vfmadd231ps ymm0, ymm1, [q + rax*4]
                    add     rax, 8
                .test:
                    cmp     rax, rcx
                    jle     .eight
                    vextractf128 xmm1, ymm0, 1
                    vaddps  xmm0, xmm0, xmm1
                    vhaddps xmm0, xmm0, xmm0
                    vhaddps xmm0, xmm0, xmm0
                    jmp     .last
                .one:
                    vmovss  xmm1, [p + rax*4]
                    vfmadd231ss xmm0, xmm1, [q + rax*4]
                    inc     rax
                .last:
                    cmp     rax, n
                    jl      .one
                    vmovss  sum, xmm0
                    vzeroupper
                """;
            if (asm.skipped) return Dot(a, b);
        }
        return sum;
    }

    /// <summary>Compares sixteen bytes at a time. What lies behind the row is read only as far as the row's own page reaches.</summary><param name="text">Bytes.</param><param name="wanted">The byte to look for.</param><returns>Its place, or -1.</returns>
    private static int Find(byte[] text, byte wanted)
    {
        int found = -1, n = text.Length;
        fixed (byte* p = text)
            asm = """
                    movzx   eax, wanted
                    movd    xmm0, eax
                    pxor    xmm1, xmm1
                    pshufb  xmm0, xmm1              ; the same byte everywhere
                    xor     ecx, ecx
                .next:
                    lea     eax, [rcx + 16]
                    cmp     eax, n
                    ja      .rest
                    movdqu  xmm1, [p + rcx]
                    pcmpeqb xmm1, xmm0
                    pmovmskb eax, xmm1
                    test    eax, eax
                    jnz     .here
                    add     ecx, 16
                    jmp     .next
                .here:
                    bsf     eax, eax
                    add     eax, ecx
                    mov     found, eax
                    jmp     .end
                .rest:
                    cmp     ecx, n
                    jae     .end
                    mov     al, [p + rcx]
                    cmp     al, wanted
                    jne     .no
                    mov     found, ecx
                    jmp     .end
                .no:
                    inc     ecx
                    jmp     .rest
                .end:
                """;
        return found;
    }

    /// <summary>Shorter names, a macro and a repetition: each CPU's assembler has its own words for them, so nothing here is translated.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>Twice the first and six; four times the second.</returns>
    private static (int, int) Language(int a, int b)
    {
        asm.x64 = """
            %define total   a
            %define scratch r10d
            %macro twice 1
                mov     scratch, %1
                add     %1, scratch
            %endmacro
                twice   total
                times 6 inc total
                twice   b
                twice   b
            """;
        asm.arm64 = """
                total   .req a
                scratch .req w9
            .macro twice what
                mov     scratch, \what
                add     \what, \what, scratch
            .endm
                twice   total
            .rept 6
                add     total, total, #1
            .endr
                twice   b
                twice   b
            """;
        if (asm.skipped) (a, b) = (2 * a + 6, 4 * b);
        return (a, b);
    }

    /// <summary>A ret that stands in a macro ends the C# method all the same.</summary><param name="n">Any number.</param><returns>-1 for one below zero, twice the number otherwise.</returns>
    private static int Leave(int n)
    {
        asm.x64 = """
            %macro leave_if 2
                j%-1    %%no
                mov     eax, %2
                ret
            %%no:
            %endmacro
                test    n, n
                leave_if s, -1
                add     n, n
            """;
        asm.arm64 = """
            .macro leave_below what
                cmp     n, #0
                b.ge    1f
                mov     w0, \what
                ret
            1:
            .endm
                leave_below -1
                add     n, n, n
            """;
        if (asm.skipped)
        {
            if (n < 0) return -1;
            n *= 2;
        }
        return n;
    }

    /// <summary>Four threads and one counter in memory.</summary><param name="times">How often each of them counts.</param><returns>The counter.</returns>
    private static int Count(int times)
    {
        int counter = 0;
        int* place = &counter;
        nint where = (nint)place;
        Parallel.For(0, 4, _ =>
        {
            int* p = (int*)where;
            for (int i = 0; i < times; i++) asm = "lock inc dword [p]";
        });
        return counter;
    }

    /// <summary>The smallest lock there is, around a counter that nothing else protects.</summary><param name="times">How often each of four threads takes it.</param><returns>The counter.</returns>
    private static int Lock(int times)
    {
        int* memory = stackalloc int[2];
        memory[0] = memory[1] = 0;
        nint where = (nint)memory;
        Parallel.For(0, 4, _ =>
        {
            int* p = (int*)where;
            for (int i = 0; i < times; i++)
            {
                asm = """
                    .again:
                        mov     eax, 1
                        xchg    [p], eax
                        test    eax, eax
                        jz      .mine
                        pause
                        jmp     .again
                    .mine:
                    """;
                p[1]++;
                asm = "xor eax, eax; xchg [p], eax";
            }
        });
        return memory[1];
    }
}
