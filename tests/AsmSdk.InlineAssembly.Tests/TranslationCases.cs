namespace AsmSdk.InlineAssembly.Tests;

/// <summary>Texts that are written as on Linux, and what becomes of them elsewhere: line by line, or the reason why nothing does.</summary>
/// <remarks>
/// They show the translators' choices, so that a change to one of them is seen. Whether a translation does the same as its text is a question
/// for a CPU: the end-to-end suite runs both and compares.
/// </remarks>
internal static class TranslationCases
{
    /// <summary>What an answer begins with when there is no translation: the word that is marked, and the beginning of the reason.</summary>
    public const string Refused = "refused: ";

    /// <summary>The answer for a text that stays as it is.</summary>
    public const string Same = "the same";

    /// <summary>For Windows: a method's signature, the text in it, and its lines there.</summary>
    public static readonly (string Name, string Signature, string Text, string Expected)[] Windows =
    [
        // Registers that C# keeps there.
        ("nothing to do", "void M(int a, int b)", "mov eax, a; add eax, b; mov a, eax", Same),
        ("rdi and rsi get other names, all of their parts", "void M(long a, byte b)", "mov rdi, a; mov esi, edi; add si, 2; mov sil, b; mov a, rsi", "mov r10, a; mov r11d, r10d; add r11w, 2; mov r11b, b; mov a, r11"),
        ("a register that is free there keeps its name", "void M(int a)", "mov r10d, a; mov edi, r10d; mov a, edi", "mov r10d, a; mov r11d, r10d; mov a, r11d"),
        ("vectors, at every width", "void M(float* p)", "movups xmm8, [p]; vaddps ymm9, ymm8, [p]; movss [p], xmm9", "movups xmm5, [p]; vaddps ymm4, ymm5, [p]; movss [p], xmm4"),
        ("a saved register stays: the text brings it back itself", "void M(int a)", "push rbx; mov ebx, a; mov edi, ebx; mov a, edi; pop rbx", "push rbx; mov ebx, a; mov r10d, ebx; mov a, r10d; pop rbx"),
        ("comments, labels and spaces stay", "void M(int a)", ".again:  dec  edi   ;once more; jnz .again; mov a, edi", ".again:  dec  r10d   ;once more; jnz .again; mov a, r10d"),
        ("too many registers", "void M(int a)", "mov eax, 1; mov ecx, 2; mov edx, 3; mov esi, 4; mov edi, 5; mov r8d, 6; mov r9d, 7; mov r10d, 8; mov r11d, a; add a, edi", Refused + "esi: C# may have a value of its own in rsi there"),
        ("an instruction that knows only rdi", "void M(int* p, nint n)", "mov rdi, p; mov rcx, n; xor eax, eax; rep stosd", Refused + "stosd: stosd works with rdi and no other register"),

        // Calls: values where Windows expects them.
        ("one value: a name is enough", "void M(delegate* unmanaged<int, int> putchar, int letter)", "mov edi, letter; call putchar", "mov ecx, letter; call putchar"),
        ("three values, each in its place from the beginning", "void M(delegate* unmanaged<int, int, int, int> f, int a, int b)", "mov edi, a; mov esi, b; mov edx, 5; call f; mov a, eax", "mov ecx, a; mov edx, b; mov r8d, 5; call f; mov a, eax"),
        ("mul wants edx for itself: a move in front of the call", "void M(delegate* unmanaged<int, int, int, int> f, int a, int b)", "mov edi, a; mov esi, b; mov eax, a; mul b; mov edx, eax; call f; mov a, eax",
            "mov ecx, a; mov r10d, b; mov eax, a; mul b; mov edx, eax; mov r8, rdx; mov rdx, r10; call f; mov a, eax"),
        ("shl wants its count in cl", "void M(delegate* unmanaged<int, int, int> f, int a)", "mov edi, a; mov ecx, 3; shl edi, cl; mov esi, 1; call f; mov a, eax", "mov r10d, a; mov ecx, 3; shl r10d, cl; mov edx, 1; mov rcx, r10; call f; mov a, eax"),
        ("two registers that nobody can rename", "void M(delegate* unmanaged<int, int, int, int, int> f, int a, int b)", "mov eax, a; cdq; idiv b; mov cl, 1; shl edx, cl; mov edi, eax; mov esi, eax; call f; mov a, eax",
            "mov eax, a; cdq; idiv b; mov cl, 1; shl edx, cl; mov r10d, eax; mov r11d, eax; mov r8, rdx; mov rdx, r11; mov r9, rcx; mov rcx, r10; call f; mov a, eax"),
        ("values that have to change places", "void M(delegate* unmanaged<int, int, int, int, int> f, int a, int b)", "mov eax, a; cdq; idiv b; mov cl, 1; shl edx, cl; mov r10d, eax; mov r11d, eax; mov edi, r10d; mov esi, r11d; call f; mov a, eax",
            "mov eax, a; cdq; idiv b; mov cl, 1; shl edx, cl; mov r10d, eax; mov r11d, eax; mov r9d, r10d; mov r8d, r11d; xchg rcx, r9; xchg rdx, r8; call f; mov a, eax"),
        ("Windows counts all values together", "void M(delegate* unmanaged<double, int, double, double> f, double a, int b)", "movsd xmm0, a; mov edi, b; movapd xmm1, xmm0; call f; movsd a, xmm0",
            "movsd xmm0, a; mov edx, b; movapd xmm1, xmm0; movaps xmm2, xmm1; call f; movsd a, xmm0"),
        ("more than four values", "void M(delegate* unmanaged<int, int, int, int, int, int, int> f, int a)", "mov edi, 1; mov esi, 2; mov edx, 3; mov ecx, 4; mov r8d, 5; mov r9d, 6; call f; mov a, eax",
            "mov ecx, 1; mov edx, 2; mov r8d, 3; mov r9d, 4; mov r10d, 5; mov r11d, 6; sub rsp, 48; mov [rsp + 32], r10; mov [rsp + 40], r11; call f; add rsp, 48; mov a, eax"),
        ("room for the function above what the text has put on the stack", "void M(delegate* unmanaged<int, int> f, int a)", "push 1; push 2; mov edi, a; call f; add rsp, 16; mov a, eax", "push 1; push 2; mov ecx, a; sub rsp, 32; call f; add rsp, 32; add rsp, 16; mov a, eax"),
        ("a jump to a function", "void M(delegate* unmanaged<int, int> f, int a)", "mov edi, a; jmp f", "mov ecx, a; jmp f"),
        ("a jump that needs room becomes a call", "void M(delegate* unmanaged<int, int, int, int, int, int> f, int a)", "mov edi, a; mov esi, a; mov edx, a; mov ecx, a; mov r8d, a; jmp f",
            "mov ecx, a; mov edx, a; mov r8d, a; mov r9d, a; mov r10d, a; sub rsp, 48; mov [rsp + 32], r10; call f; add rsp, 48; ret"),
        ("a function that takes nothing", "void M(delegate* unmanaged<int> f, int a)", "call f; mov a, eax", Same),
        ("a reference is an address", "void M(delegate* unmanaged<ref int, void> f, int* p)", "mov rdi, p; call f", "mov rcx, p; call f"),
        ("a pointer that says nothing about its values", "void M(nint f, int a)", "mov edi, a; call f", Refused + "f: Windows wants a function's values in other registers, and nobody can see here how many values this one takes. Give it a C# variable with its type: delegate* unmanaged<int, int> f"),
        ("a function in a register", "void M(nint f, int a)", "mov rax, f; mov edi, a; call rax", Refused + "rax: Windows wants a function's values in other registers"),
        ("a function that takes a struct", "void M(delegate* unmanaged<decimal, void> f)", "call f", Refused + "f: 'f' takes or returns something that is no number and no pointer"),
        ("more values than there are registers on Linux", "void M(delegate* unmanaged<int, int, int, int, int, int, int, void> f)", "call f", Refused + "f: 'f' takes more values than there are registers for them on Linux"),

        // What only Linux has.
        ("memory below the stack pointer", "void M(int a)", "mov [rsp - 8], a; mov eax, [rsp - 8]; mov a, eax", Refused + "mov: it uses memory below the stack pointer, where Windows may write at any moment"),
        ("a question to the system itself", "void M(int a)", "mov eax, 1; syscall", Refused + "syscall: syscall asks the system itself"),
    ];

    /// <summary>For ARM64: the same.</summary>
    public static readonly (string Name, string Signature, string Text, string Expected)[] Arm64 =
    [
        // Values and registers.
        ("two values and a register", "void M(int a, int b)", "mov eax, a; add eax, b; mov a, eax", "mov w8, a; add w8, w8, b; mov a, w8"),
        ("values alone", "void M(int a, int b)", "add a, b", "add a, a, b"),
        ("numbers that ARM64 puts together from parts", "void M(long a)", "mov rax, 0x123456789ABCDEF0; add rax, 100000; mov a, rax",
            "movz x8, #0xdef0; movk x8, #0x9abc, lsl #16; movk x8, #0x5678, lsl #32; movk x8, #0x1234, lsl #48; movz x16, #0x86a0; movk x16, #0x1, lsl #16; add x8, x8, x16; mov a, x8"),
        ("minus a negative number is plus", "void M(int a)", "sub a, -5; add a, -300", "add a, a, #5; sub a, a, #300"),
        ("a register minus itself", "void M(int a)", "xor eax, eax; mov a, eax", "mov w8, #0; mov a, w8"),
        ("masks, one of them no pattern that ARM64 knows", "void M(int a)", "and a, 0xFF00; or a, 0x12345", "and a, a, #65280; movz w16, #0x2345; movk w16, #0x1, lsl #16; orr a, a, w16"),
        ("32 bits clear what is above them", "void M(long a)", "mov ecx, a; mov a, rcx", "mov w8, a; mov a, x8"),
        ("a byte leaves the rest of its register alone", "void M(int a)", "mov eax, a; mov al, 5; mov a, eax", "mov w8, a; mov w16, #5; bfxil x8, x16, #0, #8; mov a, w8"),
        ("the second byte", "void M(int a)", "mov eax, a; mov ah, 5; movzx ecx, ah; mov a, ecx", "mov w8, a; mov w16, #5; bfi x8, x16, #8, #8; ubfx w9, w8, #8, #8; mov a, w9"),
        ("bytes and words become numbers", "void M(byte* p, int a)", "movzx eax, byte [p]; movsx ecx, word [p + 2]; add eax, ecx; mov a, eax", "ldrb w8, [p]; ldrsh w9, [p, #2]; add w8, w8, w9; mov a, w8"),
        ("to 64 bits, with and without a sign", "void M(byte* p, long a)", "movsxd rax, dword [p]; movzx ecx, byte [p]; add rax, rcx; mov a, rax", "ldrsw x8, [p]; ldrb w9, [p]; add x8, x8, x9; mov a, x8"),
        ("the bytes the other way round, and turned by some bits", "void M(uint a, ulong b)", "bswap a; bswap b; rol a, 8; ror b, 3", "rev a, a; rev b, b; ror a, a, #24; ror b, b, #3"),
        ("two registers change places", "void M(long a, long b)", "xchg a, b", "mov x16, a; mov a, b; mov b, x16"),

        // Addresses.
        ("an index times the size, and one more", "void M(int* p, nint i, int a)", "mov eax, [p + i*4]; mov [p + i*4 + 8], eax; mov a, eax", "ldr w8, [p, i, lsl #2]; add x16, p, i, lsl #2; str w8, [x16, #8]; mov a, w8"),
        ("an index times something else", "void M(int* p, nint i, byte a)", "mov al, [p + i*4 + 1]; mov a, al", "add x16, p, i, lsl #2; ldrb w17, [x16, #1]; bfxil x8, x17, #0, #8; mov a, w8"),
        ("too far for one instruction", "void M(int* p, int a)", "mov eax, [p + 100000]; mov a, eax", "movz x17, #0x86a0; movk x17, #0x1, lsl #16; add x16, p, x17; ldr w8, [x16]; mov a, w8"),
        ("below", "void M(int* p, int a)", "mov eax, [p - 4]; mov ecx, [p - 400]; add eax, ecx; mov a, eax", "ldr w8, [p, #-4]; sub x16, p, #400; ldr w9, [x16]; add w8, w8, w9; mov a, w8"),
        ("lea calculates", "void M(long a, long b)", "lea rax, [a + b*4 + 7]; mov a, rax", "add x16, a, b, lsl #2; add x8, x16, #7; mov a, x8"),
        ("lea with 32 bits", "void M(int a, int b)", "lea eax, [a + b]; mov a, eax", "add w8, a, b; mov a, w8"),
        ("lea of a register that stays where it is, but for its upper half", "void M(long a)", "mov rax, a; lea eax, [rax]; mov a, rax", "mov x8, a; mov w8, w8; mov a, x8"),
        ("memory plus something", "void M(int* p, int a)", "add [p], a; inc dword [p + 4]", "ldr w16, [p]; add w16, w16, a; str w16, [p]; ldr w16, [p, #4]; add w16, w16, #1; str w16, [p, #4]"),
        ("an address of 32 bits", "void M(int* p, int a)", "mov rax, p; mov ecx, [eax]; mov a, ecx", Refused + "eax: an address of 32 bits is cut on x64, and nothing on ARM64 does that"),
        ("a fixed address", "void M(int a)", "mov eax, [0x1000]; mov a, eax", Refused + "[: the address is a number in the text, and what lies there on x64 does not lie there on ARM64"),
        ("a segment", "void M(long a)", "mov rax, [fs:0]; mov a, rax", Refused + "[: it uses a segment register, which ARM64 does not have"),

        // Flags and jumps.
        ("the smaller of two", "void M(int a, int b)", "mov eax, a; cmp eax, b; cmovg eax, b; mov a, eax", "mov w8, a; cmp w8, b; csel w8, b, w8, gt; mov a, w8"),
        ("the same without signs", "void M(uint a, uint b)", "mov eax, a; cmp eax, b; cmova eax, b; mov a, eax", "mov w8, a; cmp w8, b; csel w8, b, w8, hi; mov a, w8"),
        ("a loop that counts down asks the number itself", "void M(int* p, int n, int sum)", "xor eax, eax; .next:; add eax, [p]; add p, 4; dec n; jnz .next; mov sum, eax",
            "mov w8, #0; next:; ldr w16, [p]; add w8, w8, w16; add p, p, #4; sub n, n, #1; cbnz n, next; mov sum, w8"),
        ("a loop with a comparison at its end", "void M(int* p, nint n, int sum)", "xor eax, eax; xor ecx, ecx; jmp .test; .next:; add eax, [p + rcx*4]; inc rcx; .test:; cmp rcx, n; jl .next; mov sum, eax",
            "mov w8, #0; mov w9, #0; b test; next:; ldr w16, [p, x9, lsl #2]; add w8, w8, w16; add x9, x9, #1; test:; cmp x9, n; b.lt next; mov sum, w8"),
        ("the carry of a sum", "void M(ulong a, ulong b, ulong c, ulong d)", "add a, c; adc b, d", "adds a, a, c; adc b, b, d"),
        ("the carry of a difference, which is the other way round", "void M(ulong a, ulong b, ulong c, ulong d)", "sub a, c; sbb b, d", "subs a, a, c; sbc b, b, d"),
        ("a chain of carries through a loop", "void M(ulong* p, ulong* q, int n)", "clc; .next:; mov rax, [q]; adc [p], rax; lea p, [p + 8]; lea q, [q + 8]; dec n; jnz .next",
            "cmn wzr, wzr; next:; ldr x8, [q]; ldr x16, [p]; adcs x16, x16, x8; str x16, [p]; add p, p, #8; add q, q, #8; sub n, n, #1; cbnz n, next"),
        ("a carry that comes from a sum or from a difference", "void M(int a, int b)", "test a, a; js .sub; add a, b; jmp .test; .sub:; sub a, b; .test:; setc al; mov a, eax",
            "tbnz a, #31, at_sub; adds a, a, b; mrs x16, nzcv; eor x16, x16, #0x20000000; msr nzcv, x16; b test; at_sub:; subs a, a, b; test:; cset w16, lo; bfxil x8, x16, #0, #8; mov a, w8"),
        ("the carry of one instruction and the zero of the next", "void M(int a, int b, int c)", "cmp a, b; dec c; jz .end; ja .end; inc a; .end:",
            "cmp a, b; mrs x16, nzcv; subs c, c, #1; mrs x17, nzcv; ubfx x16, x16, #29, #1; bfi x17, x16, #29, #1; msr nzcv, x17; b.eq end; b.hi end; add a, a, #1; end:"),
        ("the carry of a product and the zero behind it", "void M(uint a, uint b, int n)", "mov eax, a; mul b; dec n; jz .end; jc .end; mov a, 1; .end:",
            "mov w8, a; umull x16, w8, b; mov w8, w16; lsr x9, x16, #32; cmp w9, #0; sub n, n, #1; cbz n, end; b.ne end; mov a, #1; end:"),
        ("a condition as a number", "void M(int a, int b, bool c)", "cmp a, b; setle c", "cmp a, b; cset c, le"),
        ("a byte compared", "void M(byte* p, int a)", "cmp byte [p], 10; jne .no; mov a, 1; .no:", "ldrsb x16, [p]; cmp w16, #10; b.ne no; mov a, #1; no:"),
        ("a letter compared", "void M(byte* p, int a)", "mov al, [p]; cmp al, 'z'; ja .no; mov a, 1; .no:", "ldrb w16, [p]; bfxil x8, x16, #0, #8; sxtb x16, w8; cmp w16, #122; b.hi no; mov a, #1; no:"),
        ("all ones or all zeros", "void M(int a, int b)", "cmp a, b; sbb eax, eax; mov a, eax", "cmp a, b; csetm w8, lo; mov a, w8"),
        ("a number without its sign", "void M(int a)", "mov eax, a; cdq; xor eax, edx; sub eax, edx; mov a, eax", "mov w8, a; asr w9, w8, #31; eor w8, w8, w9; sub w8, w8, w9; mov a, w8"),
        ("the length of a text", "void M(byte* p, long n)", "mov rax, p; .next:; cmp byte [rax], 0; je .end; inc rax; jmp .next; .end:; sub rax, p; mov n, rax",
            "mov x8, p; next:; ldrsb x16, [x8]; cmp w16, #0; b.eq end; add x8, x8, #1; b next; end:; sub x8, x8, p; mov n, x8"),
        ("whether the number of ones is even", "void M(int a)", "test a, a; jp .odd; inc a; .odd:", Refused + "jp: it asks whether a byte has an even number of ones, and ARM64 has no flag for that"),
        ("two flags that ARM64 has in two places", "void M(int a, int b)", "tzcnt eax, a; jc .end; jz .end; mov b, eax; .end:", Refused + "tzcnt: both of its flags are read, and on ARM64 they are two questions"),
        ("a jump to an address that the run calculates", "void M(long a)", "lea rax, [rel .one]; jmp rax; .one:; mov a, 1", Refused + "jmp: it goes to an address that only the run knows"),
        ("a table of jumps, counted by a C# value", "void M(long a)", "lea rax, [rel .table]; jmp [rax + a*8]; .table: dq .one, .two; .one:; mov a, 1; .two:", Refused + "jmp: it goes to an address that only the run knows"),

        // Products, quotients and bits.
        ("a product of twice the size", "void M(ulong a, ulong b)", "mov rax, a; mul b; mov a, rax; mov b, rdx", "mov x8, a; umulh x16, x8, b; mul x8, x8, b; mov x9, x16; mov a, x8; mov b, x9"),
        ("products of the same size", "void M(int a, int b)", "imul a, b; imul a, a, 10", "mul a, a, b; mov w16, #10; mul a, a, w16"),
        ("mulx leaves the flags alone, as every product does on ARM64", "void M(ulong a, ulong b)", "mov rdx, a; mulx rax, rcx, b; mov a, rcx; mov b, rax",
            "mov x10, a; umulh x16, x10, b; mul x9, x10, b; mov x8, x16; mov a, x9; mov b, x8"),
        ("a quotient without a sign", "void M(uint a, uint b)", "mov eax, a; xor edx, edx; div b; mov a, eax; mov b, edx",
            "mov w8, a; mov w9, #0; cbnz b, 9f; brk #0xf004; 9:; udiv w16, w8, b; msub w9, w16, b, w8; mov w8, w16; mov a, w8; mov b, w9"),
        ("a quotient with a sign", "void M(int a, int b)", "mov eax, a; cdq; idiv b; mov a, eax; mov b, edx",
            "mov w8, a; asr w9, w8, #31; cbnz b, 9f; brk #0xf004; 9:; cmn b, #1; ccmp w8, #1, #0, eq; b.vc 9f; brk #0xf005; 9:; sdiv w16, w8, b; msub w9, w16, b, w8; mov w8, w16; mov a, w8; mov b, w9"),
        ("a number of 64 bits by one of 32", "void M(uint hi, uint lo, uint by)", "mov eax, lo; mov edx, hi; div by; mov lo, eax",
            "mov w8, lo; mov w9, hi; mov w16, by; cbnz w16, 9f; brk #0xf004; 9:; mov w17, w8; orr x17, x17, x9, lsl #32; udiv x10, x17, x16; cmp x10, w10, uxtw; b.eq 9f; brk #0xf005; 9:; msub w9, w10, w16, w17; mov w8, w10; mov lo, w8"),
        ("a number of 128 bits by one of 64", "void M(ulong hi, ulong lo, ulong by)", "mov rax, lo; mov rdx, hi; div by; mov lo, rax; mov hi, rdx",
            "mov x8, lo; mov x9, hi; cbnz by, 9f; brk #0xf004; 9:; cmp x9, by; b.lo 9f; brk #0xf005; 9:; cbnz x9, 1f; udiv x17, x8, by; msub x9, x17, by, x8; mov x8, x17; b 3f; 1:; mov w16, #64; 2:; adds x8, x8, x8; adcs x9, x9, x9; ccmp x9, by, #2, lo; csel x17, by, xzr, hs; cinc x8, x8, hs; sub x9, x9, x17; sub w16, w16, #1; cbnz w16, 2b; 3:; mov lo, x8; mov hi, x9"),
        ("the same with a sign", "void M(long a, long b)", "mov rax, a; mov rdx, 5; idiv b; mov a, rax", Refused + "idiv: it divides a number of 128 bits with a sign"),
        ("shifts, by a number and by a register", "void M(int a)", "shl a, 3; mov ecx, 5; sar a, cl; shr a, 1", "lsl a, a, #3; mov w8, #5; asr a, a, w8; lsr a, a, #1"),
        ("the bit that a shift pushes out", "void M(int a, int b)", "shr a, 1; jnc .no; mov b, 1; .no:", "tst a, #1; lsr a, a, #1; b.eq no; mov b, #1; no:"),
        ("a shift over two registers", "void M(ulong a, ulong b)", "shrd a, b, 13; shr b, 13", "extr a, b, a, #13; lsr b, b, #13"),
        ("a shift through the carry", "void M(ulong a, ulong b)", "shl a, 1; rcl b, 1", "adds a, a, a; adc b, b, b"),
        ("single bits", "void M(int a, int b)", "bt a, 3; setc al; movzx eax, al; bts b, 5; mov a, eax", "tst a, #8; cset w16, ne; bfxil x8, x16, #0, #8; uxtb w8, w8; orr b, b, #32; mov a, w8"),
        ("counts of bits", "void M(ulong a, int b)", "popcnt rax, a; tzcnt ecx, eax; lzcnt edx, ecx; mov b, edx", "fmov d31, a; cnt v31.8b, v31.8b; addv b31, v31.8b; fmov x8, d31; rbit w9, w8; clz w9, w9; clz w10, w9; mov b, w10"),
        ("bsf of nothing changes nothing", "void M(int a)", "mov eax, -1; bsf ecx, a; cmovz ecx, eax; mov a, ecx", "mov w8, #-1; rbit w16, a; clz w16, w16; cmp a, #0; csel w9, w9, w16, eq; csel w9, w8, w9, eq; mov a, w9"),
        ("a checksum", "void M(uint a, byte* p)", "crc32 a, byte [p]; crc32 a, dword [p + 4]", "ldrb w16, [p]; crc32cb a, a, w16; ldr w16, [p, #4]; crc32cw a, a, w16"),
        ("bits picked out by a mask", "void M(int a)", "pext a, a, a", Refused + "pext: no translation of pext is known here"),
        ("any bit in memory", "void M(int* p, int a)", "bt [p], a; setc al", Refused + "bt: with an address and a register it reaches any bit in memory, and ARM64 has nothing like that"),

        // The stack.
        ("push and pop are places", "void M(long a, long b)", "push a; push b; pop a; pop b", "sub sp, sp, #16; str a, [sp, #8]; str b, [sp]; ldr a, [sp]; ldr b, [sp, #8]; add sp, sp, #16"),
        ("room of its own", "void M(long a)", "sub rsp, 24; mov [rsp + 8], a; mov rax, [rsp + 8]; add rsp, 24; mov a, rax", "sub sp, sp, #32; str a, [sp, #16]; ldr x8, [sp, #16]; mov a, x8; add sp, sp, #32"),
        ("below the stack pointer, where Linux leaves 128 bytes alone", "void M(long a)", "mov [rsp - 8], a; mov rax, [rsp - 8]; mov a, rax", "sub sp, sp, #16; str a, [sp, #8]; ldr x8, [sp, #8]; mov a, x8; add sp, sp, #16"),
        ("a subroutine", "void M(int a)", "mov eax, a; call .twice; call .twice; mov a, eax; jmp .end; .twice:; add eax, eax; ret; .end:",
            "sub sp, sp, #16; mov w8, a; bl twice; bl twice; mov a, w8; b end; twice:; add w8, w8, w8; ret; end:; add sp, sp, #16"),
        ("a subroutine that calls another one keeps its way back", "void M(int a)", "mov eax, a; call .four; mov a, eax; jmp .end; .four:; call .twice; call .twice; ret; .twice:; add eax, eax; ret; .end:",
            "sub sp, sp, #16; mov w8, a; bl four; mov a, w8; b end; four:; str x30, [sp, #8]; bl twice; ldr x30, [sp, #8]; str x30, [sp, #8]; bl twice; ldr x30, [sp, #8]; ret; twice:; add w8, w8, w8; ret; end:; add sp, sp, #16"),
        ("lines that run once as a subroutine and once without", "void M(int a)", "mov eax, a; call .four; mov a, eax; jmp .end; .four:; call .twice; .twice:; add eax, eax; ret; .end:",
            Refused + "call: the lines behind it run twice, once as a subroutine and once without, and on ARM64 each line has one place on the stack"),
        ("the old way to the own address", "void M(long a)", "call .here; .here:; pop rax; mov a, rax", Refused + "call: it only wants to know its own address"),
        ("C#'s own part", "void M(long a)", "mov rax, [rsp + 8]; mov a, rax", Refused + "rsp: it looks at a part of the stack that is C#'s own"),
        ("more than a page at once", "void M(long a)", "sub rsp, 5000; mov [rsp + 8], a; add rsp, 5000", Refused + "sub: it takes more than 4096 bytes of the stack at once, and there may be no memory yet so far down"),
        ("a register that C# keeps, and a call", "void M(delegate* unmanaged<int> f, int a)", "push rbx; mov ebx, a; call f; add eax, ebx; mov a, eax; pop rbx",
            Refused + "rbx: a called function keeps rbx, and on ARM64 C# may have a value of its own in every register that one keeps"),

        // Data.
        ("a number", "void M(int a)", "mov eax, [rel .number]; add a, eax; jmp .end; .number: dd 42; .end:", "adr x16, number; ldr w8, [x16]; add a, a, w8; b end; number:; .word 42; .balign 4; end:"),
        ("letters, also those that take two bytes", "void M(int a)", "movzx eax, byte [rel .text + 1]; mov a, eax; jmp .end; .text: db \"hé\", 10, 0; .end:",
            "adr x16, text + 1; ldrb w8, [x16]; mov a, w8; b end; text:; .byte 0x68, 0xc3, 0xa9, 10, 0; .balign 4; end:"),
        ("floating-point numbers", "void M(float a)", "addss a, [rel .f]; jmp .end; .f: dd 1.5; dq 2.5, -1.0; .end:",
            "adr x16, f; ldr s31, [x16]; fadd a, a, s31; b end; f:; .word 0x3fc00000; .quad 0x4004000000000000, 0xbff0000000000000; .balign 4; end:"),
        ("data that the text would run into", "void M(int a)", "mov a, 1; db 0x90", Refused + "db: the text runs into this data, as if it were instructions"),

        // Calls.
        ("values are in their places already", "void M(delegate* unmanaged<int, int, int> f, int a)", "mov edi, a; mov esi, 5; call f; mov a, eax", "mov w0, a; mov w1, #5; blr f; mov x8, x0; mov a, w8"),
        ("a result that becomes a value", "void M(delegate* unmanaged<int, int> f, int a)", "mov edi, a; call f; add eax, eax; mov edi, eax; call f; mov a, eax",
            "mov w0, a; blr f; mov x8, x0; add w8, w8, w8; mov w0, w8; blr f; mov x8, x0; mov a, w8"),
        ("a jump to a function", "void M(delegate* unmanaged<int, int> f, int a)", "mov edi, a; jmp f", "mov w0, a; br f"),
        ("a jump to one of several functions", "void M(nint* f, int a)", "mov edi, a; jmp [f + 8]", "mov w0, a; ldr x16, [f, #8]; br x16"),
        ("a function of which nobody knows what it takes from the stack", "void M(nint f, int a)", "push 1; push 2; mov edi, a; call f; add rsp, 16",
            Refused + "f: nobody can see whether the function takes something from the stack, where ARM64 would look for it somewhere else"),
        ("a function that takes a struct", "void M(delegate* unmanaged<decimal, void> f)", "call f",
            Refused + "f: 'f' takes or returns something that is no number and no pointer, and the two CPUs do not agree about where that goes"),
        ("a question to the system itself", "void M(int a)", "mov eax, 1; syscall", Refused + "syscall: syscall asks the system itself, and every system has its own numbers for that"),

        // Memory that threads share, and memory in rows.
        ("a sum", "void M(int* p, int a)", "lock add [p], a", "1:; ldaxr w16, [p]; add w17, w16, a; stlxr w8, w17, [p]; cbnz w8, 1b; dmb ish"),
        ("a sum that says what was there", "void M(int* p, int a)", "lock xadd [p], a", "1:; ldaxr w16, [p]; add w17, w16, a; stlxr w8, w17, [p]; cbnz w8, 1b; dmb ish; mov a, w16"),
        ("a value for another one", "void M(int* p, int a, int b)", "mov eax, a; lock cmpxchg [p], b; mov a, eax",
            "mov w8, a; 1:; ldaxr w16, [p]; cmp w8, w16; b.ne 2f; stlxr w9, b, [p]; cbnz w9, 1b; 2:; dmb ish; csel x8, x8, x16, eq; mov a, w8"),
        ("xchg is locked without saying so", "void M(int* p, int a)", "xchg [p], a", "1:; ldaxr w16, [p]; stlxr w8, a, [p]; cbnz w8, 1b; dmb ish; mov a, w16"),
        ("barriers, and a pause", "void M(int a)", "pause; mfence; lfence; sfence; mov a, 1", "yield; dmb ish; dmb ishld; dmb ishst; mov a, #1"),
        ("a row of bytes copied", "void M(byte* to, byte* from, nint n)", "mov rdi, to; mov rsi, from; mov rcx, n; rep movsb",
            "mov x9, to; mov x10, from; mov x8, n; cbz x8, 2f; 1:; ldrb w16, [x10], #1; strb w16, [x9], #1; sub x8, x8, #1; cbnz x8, 1b; 2:"),
        ("a row searched", "void M(byte* p, long n)", "mov rdi, p; mov rcx, n; xor eax, eax; repne scasb; mov n, rcx", Refused + "scasb: nothing is known here about repne in front of it"),

        // Floating point.
        ("a value with a value", "void M(float a, float b)", "addss a, b; mulss a, a", "fadd a, a, b; fmul a, a, a"),
        ("registers in between", "void M(float a, double b)", "movss xmm0, a; mulss xmm0, xmm0; cvtss2sd xmm1, xmm0; addsd b, xmm1; movss a, xmm0", "fmov s16, a; fmul s16, s16, s16; fcvt d17, s16; fadd b, b, d17; fmov a, s16"),
        ("the rest of a register stays when somebody looks at it", "void M(float* p)", "movups xmm0, [p]; addss xmm0, [p + 16]; movups [p], xmm0",
            "ldr q16, [p]; ldr s31, [p, #16]; fadd s30, s16, s31; mov v16.s[0], v30.s[0]; str q16, [p]"),
        ("the smaller of two, and the second one when nobody can tell", "void M(float a, float b)", "minss a, b", "fcmp a, b; fcsel a, a, b, mi"),
        ("equal, and both are numbers", "void M(float a, float b, int c)", "ucomiss a, b; jp .no; jne .no; mov c, 1; .no:", "fcmp a, b; b.vs no; b.lo no; b.gt no; mov c, #1; no:"),
        ("larger", "void M(double a, double b, int c)", "comisd a, b; seta al; movzx eax, al; mov c, eax", "fcmp a, b; cset w16, gt; bfxil x8, x16, #0, #8; uxtb w8, w8; mov c, w8"),
        ("to an integer that may be too small for it", "void M(double a, int b)", "cvttsd2si eax, a; mov b, eax",
            "mov x17, #0x41e0000000000000; fmov d31, x17; fcvtzs w16, a; fcmp a, d31; mov w17, #0x80000000; csel w8, w16, w17, mi; mov b, w8"),
        ("to the nearest integer", "void M(float a, long b)", "cvtss2si rax, a; mov b, rax",
            "frintn s31, a; mov w17, #0x5f000000; fmov s30, w17; fcvtzs x16, s31; fcmp s31, s30; mov x17, #0x8000000000000000; csel x8, x16, x17, mi; mov b, x8"),
        ("from an integer", "void M(int a, double b)", "cvtsi2sd b, a", "scvtf b, a"),
        ("roots, and downwards to a whole number", "void M(double a)", "sqrtsd a, a; roundsd a, a, 1", "fsqrt a, a; frintm a, a"),
        ("a product and a sum in one step", "void M(double a, double b, double c)", "vfmadd213sd a, b, c", "fmadd a, b, a, c"),
        ("a mask from the text's data", "void M(float a)", "andps a, [rel .mask]; jmp .end; .mask: dd 0x7FFFFFFF, 0, 0, 0; .end:",
            "fmov s31, a; adr x16, mask; ldr q30, [x16]; and v29.16b, v31.16b, v30.16b; fmov a, s29; b end; mask:; .word 2147483647, 0, 0, 0; .balign 4; end:"),
        ("a guess", "void M(float* p)", "rcpss xmm0, xmm0", Refused + "rcpss: rcpss is a guess, and every CPU guesses something else"),
        ("the old floating-point unit", "void M(double a)", "fld qword [rsp - 8]; fstp qword [rsp - 8]", Refused + "fld: no translation of fld is known here"),

        // Vectors.
        ("products and their sum", "void M(float* p, float* q)", "movups xmm0, [p]; mulps xmm0, [q]; haddps xmm0, xmm0; haddps xmm0, xmm0; movss [p], xmm0",
            "ldr q16, [p]; ldr q31, [q]; fmul v16.4s, v16.4s, v31.4s; faddp v16.4s, v16.4s, v16.4s; faddp v16.4s, v16.4s, v16.4s; str s16, [p]"),
        ("three operands", "void M(float* p, float* q)", "vmovups xmm0, [p]; vmulps xmm1, xmm0, [q]; vaddps xmm2, xmm1, xmm0; vmovups [p], xmm2",
            "ldr q16, [p]; ldr q31, [q]; fmul v17.4s, v16.4s, v31.4s; fadd v18.4s, v17.4s, v16.4s; str q18, [p]"),
        ("numbers in another order", "void M(int* p)", "movdqu xmm0, [p]; pshufd xmm1, xmm0, 0x1B; paddd xmm0, xmm1; movdqu [p], xmm0",
            "ldr q16, [p]; dup v31.4s, v16.s[3]; mov v31.s[1], v16.s[2]; mov v31.s[2], v16.s[1]; mov v31.s[3], v16.s[0]; mov v17.16b, v31.16b; add v16.4s, v16.4s, v17.4s; str q16, [p]"),
        ("one number four times", "void M(float* p, float a)", "movss xmm0, a; shufps xmm0, xmm0, 0; movups [p], xmm0", "fmov s31, a; mov v16.s[0], v31.s[0]; dup v16.4s, v16.s[0]; str q16, [p]"),
        ("bytes picked by bytes", "void M(byte* p, byte* q)", "movdqu xmm0, [p]; pshufb xmm0, [q]; movdqu [p], xmm0",
            "ldr q16, [p]; ldr q31, [q]; movi v30.16b, #0x8f; and v30.16b, v31.16b, v30.16b; tbl v16.16b, {v16.16b}, v30.16b; str q16, [p]"),
        ("which bytes are equal", "void M(byte* p, int a)", "movdqu xmm0, [p]; pcmpeqb xmm0, [p + 16]; pmovmskb eax, xmm0; mov a, eax",
            "ldr q16, [p]; ldr q31, [p, #16]; cmeq v16.16b, v16.16b, v31.16b; ushr v31.16b, v16.16b, #7; usra v31.8h, v31.8h, #7; usra v31.4s, v31.4s, #14; usra v31.2d, v31.2d, #28; umov w16, v31.b[0]; umov w17, v31.b[8]; orr w8, w16, w17, lsl #8; mov a, w8"),
        ("the larger ones of four", "void M(float* p)", "movups xmm0, [p]; maxps xmm0, [p + 16]; movups [p], xmm0",
            "ldr q16, [p]; ldr q31, [p, #16]; fcmgt v30.4s, v16.4s, v31.4s; bsl v30.16b, v16.16b, v31.16b; mov v16.16b, v30.16b; str q16, [p]"),
        ("products of pairs", "void M(short* p)", "movdqu xmm0, [p]; pmaddwd xmm0, [p + 8]; movdqu [p], xmm0",
            "ldr q16, [p]; ldr q31, [p, #8]; smull v30.4s, v16.4h, v31.4h; smull2 v29.4s, v16.8h, v31.8h; addp v16.4s, v30.4s, v29.4s; str q16, [p]"),
        ("distances of bytes", "void M(byte* p, int a)", "movdqu xmm0, [p]; psadbw xmm0, [p + 16]; movd eax, xmm0; mov a, eax",
            "ldr q16, [p]; ldr q31, [p, #16]; uabd v16.16b, v16.16b, v31.16b; uaddlp v16.8h, v16.16b; uaddlp v16.4s, v16.8h; uaddlp v16.2d, v16.4s; fmov w8, s16; mov a, w8"),
        ("rounds of AES", "void M(byte* p)", "movdqu xmm0, [p]; aesenc xmm0, [p + 16]; aesenclast xmm0, [p + 32]; movdqu [p], xmm0",
            "ldr q16, [p]; ldr q31, [p, #16]; movi v30.2d, #0; aese v30.16b, v16.16b; aesmc v30.16b, v30.16b; eor v16.16b, v30.16b, v31.16b; ldr q31, [p, #32]; movi v30.2d, #0; aese v30.16b, v16.16b; eor v16.16b, v30.16b, v31.16b; str q16, [p]"),
        ("a product without carries", "void M(ulong* p)", "movdqu xmm0, [p]; pclmulqdq xmm0, [p + 16], 0x10; movdqu [p], xmm0",
            "ldr q16, [p]; ldr q31, [p, #16]; dup v30.2d, v16.d[0]; dup v29.2d, v31.d[1]; pmull v16.1q, v30.1d, v29.1d; str q16, [p]"),
        ("256 bits", "void M(float* p)", "vmovups ymm0, [p]; vmovups [p], ymm0", Refused + "ymm0: it works with 256 bits at once, and a vector of ARM64 has 128"),

        // What only an assembler for x64 can read, and what only an x64 CPU can answer.
        ("a name of the text's own", "void M(int a)", "%define total a; add total, 1",
            Refused + "%define: it is written in the assembler's own language, with macros, names or repetitions, and only the assembler for x64 knows that one"),
        ("a repetition", "void M(int a)", "times 3 inc a", Refused + "times: it is written in the assembler's own language, with macros, names or repetitions, and only the assembler for x64 knows that one"),
        ("a question to the CPU", "void M(int a)", "xor eax, eax; cpuid; mov a, eax", Refused + "cpuid: cpuid asks an x64 CPU about itself, and ARM64 has other words for other answers"),
    ];
}
