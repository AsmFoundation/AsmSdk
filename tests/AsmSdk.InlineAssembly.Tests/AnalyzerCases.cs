using System.Text.RegularExpressions;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>C# with assembly in it, and the marks that the analyzer has to put there, exactly those and no others.</summary>
/// <remarks>
/// A mark is written in place: <c>[|word|]{ASM0201}</c>. The brackets and the code are cut out before the analyzer sees the text. Most of these
/// cases stand for a mistake that somebody could make, or for something right that looked like one to an earlier version.
/// </remarks>
internal static class AnalyzerCases
{
    /// <summary>Signatures that many cases share.</summary>
    private const string add = "void M(ulong* sum, ulong* x, ulong* y, nuint n)", two = "void M(int a, int b)", real = "void M(double a, int n, float* p)", number = "int M(int a, int b)";

    /// <summary>All cases, each with a name that says what it is about.</summary>
    public static readonly (string Name, string Text)[] All =
    [

        // Names.
        ("x64: typo", In(add, "x64", "[|movv|]{ASM0201} rax, [x]")),
        ("x64: swapped letters", In(add, "x64", "mov rax, [x]\n[|acd|]{ASM0201} rax, [y]")),
        ("x64: what only 32-bit code has", In(add, "x64", "[|pusha|]{ASM0201}\nmov rax, [x]\n[|popa|]{ASM0201}")),
        ("arm64: typo", In(add, "arm64", "[|adsc|]{ASM0201} x9, x9, x10")),
        ("arm64: an x64 instruction", In(add, "arm64", "1: [|jnz|]{ASM0201} 1b")),
        ("x64: unknown name", In(add, "x64", "xor r10d, r10d\nmov rax, [[|z|]{ASM0202} + r10*8]")),
        ("x64: label that is not there", In(add, "x64", ".word:\ndec n\njnz [|.wrod|]{ASM0202}")),
        ("x64: a label with a dot under another label", Method("void M(int a)", "asm.x64 = \"jmp [|.done|]{ASM0202}; first: inc a; .done: inc a; jmp .done\"; if (asm.skipped) a++;")),
        ("x64: its whole name, and one name under two labels", Method("void M(int a, int b)", "asm.x64 = \"jmp second.next; first: inc a; .next: dec b; jnz .next; second: inc a; .next: jnz .next; jmp first.next\"; if (asm.skipped) a += b;")),
        ("arm64: a number that stands on the other side", Method("void M(int a)", "asm.arm64 = \"1: add a, a, #1; cbz a, 1b; b [|1f|]{ASM0202}\"; if (asm.skipped) a++;")),
        ("arm64: a dot means nothing there", Method("void M(int a)", "asm.arm64 = \"b .Ldone; first: add a, a, #1; .Ldone: add a, a, #2\"; if (asm.skipped) a++;")),
        ("x64: masks, data, prefixes", In(add, "x64", "vpxorq zmm2, zmm2, zmm2\nvmovdqa64 zmm3, zmm2\nmov eax, 1\nmov ecx, 8\nmov rsi, x\nmov rdi, sum\nvpaddq zmm1{k1}{z}, zmm2, zmm3\nlock xadd qword [sum], rax\nrep movsb\nmov rax, [rel table]\nret\nalign 16\ntable: dq 1, 0x20\nother dq 3")),
        ("x64: texts and places in data", In(add, "x64", "lea rax, [rel text]\nret\ntext: db 'movv; it''s', 0, \"z\"\nlength equ $ - text\ntimes 8 - ($ - $$) % 8 db 0\ntimes 4 nop")),
        ("arm64: texts and places in data", In(add, "arm64", "adr x9, 2f\nldrb w9, [x9]\nret\n2: .asciz \"adsc // zz\"\n.word . - 2b\n.inst 0xd503201f")),
        ("x64: comments and defines", In(add, "x64", "; movv is a typo in a comment\n%define count n\nmov rax, 1 ; [z]")),
        ("x64: names of the assembler's own", Method(number, "int sum = 0; asm.x64 = \"\"\"\n %define total sum\n %define tmp r10d\n %macro twice 1\n add %1, %1\n %endmacro\n mov tmp, a\n add total, tmp\n twice b\n [|twise|]{ASM0201} b\n \"\"\"; if (asm.skipped) sum += a; return sum + b;")),
        ("arm64: names of the assembler's own", Method(number, "asm.arm64 = \"\"\"\n tmp .req w9\n total .req a\n .macro twice what\n add \\what, \\what, \\what\n .endm\n mov tmp, b\n add total, total, tmp\n twice b\n mov w0, total\n ret\n \"\"\"; return a + b;")),
        // The assembler's own language: what is right stays unmarked, and what cannot be known is no reproach.
        ("a macro is suggested, too", Method(number, "asm.x64 = \"\"\"\n %macro twice 1\n add %1, %1\n %endmacro\n [|twcie|]{ASM0201} a\n mov eax, a\n ret\n \"\"\"; return a;")),
        ("x64: a macro runs where it is used", Method(number, "asm.x64 = \"\"\"\n %macro bump 0\n add eax, 1\n adc eax, 0\n %endmacro\n mov eax, a\n bump\n ret\n \"\"\"; return a;")),
        ("x64: names for registers", Method(number, "asm.x64 = \"\"\"\n %define total eax\n %define tmp r10d\n xor total, total\n mov tmp, a\n add total, tmp\n mov ecx, r10d\n ret\n \"\"\"; return a;")),
        ("x64: upper and lower case are two names", Method("int M(int Total, int b)", "asm.x64 = \"\"\"\n %define total eax\n mov total, Total\n mov eax, [|TOTAL|]{ASM0202}\n ret\n \"\"\"; return b;")),
        ("x64: labels, jumps and conditions of a macro", Method(number, "asm.x64 = \"\"\"\n %macro until 2\n %%again:\n dec %1\n j%+2 %%again\n cmov%2 eax, %1\n %endmacro\n mov eax, a\n until eax, nz\n ret\n \"\"\"; return a;")),
        ("x64: registers by number", Method(number, "int sum = 0; asm.x64 = \"\"\"\n %assign i 8\n %rep 4\n xor r %+ i, r %+ i\n movd xmm%[i], a\n %assign i i+1\n %endrep\n add sum, r8d\n \"\"\"; if (asm.skipped) sum = 0; return sum;")),
        ("x64: then no register is left for a double", Method("double M(double a)", "asm.x64 = \"\"\"\n %macro zero 1\n pxor xmm%1, xmm%1\n %endmacro\n zero 3\n movapd xmm0, [|a|]{ASM0291}\n ret\n \"\"\"; return a;")),
        ("arm64: registers by number", Method(number, "asm.arm64 = \"\"\"\n .macro fill n, what\n dup v\\n\\().4s, \\what\n .endm\n fill 3, a\n .irp i, 4, 5\n mov v\\i\\().16b, v3.16b\n .endr\n umov w0, v3.s[0]\n ret\n \"\"\"; return a;")),
        ("arm64: labels, conditions and jumps of a macro", Method(number, "asm.arm64 = \"\"\"\n .macro until reg, cond\n again\\@:\n subs \\reg, \\reg, #1\n b.\\cond again\\@\n .endm\n until a, ne\n count = 5\n mov w0, #count\n ret\n \"\"\"; return a;")),
        ("arm64: a variable called b behind .req", Method(number, "asm.arm64 = \"\"\"\n total .req b\n add TOTAL, total, a\n mov w0, b\n ret\n \"\"\"; return a + b;")),
        ("a foreach variable with a shorter name", Method("int M(byte[] data)", "int n = 0; foreach (byte value in data) { asm.x64 = \"\"\"\n %define v value\n movzx eax, v\n add n, eax\n \"\"\"; if (asm.skipped) n += value; } return n;")),
        ("x64: an address with a shorter name", Method("int M(int* p, int i)", "asm.x64 = \"\"\"\n %define item dword [p + i*4]\n mov eax, item\n ret\n \"\"\"; return p[i];")),
        ("x64: an index that a macro may change", Method("int M(int* p, int i)", "asm.x64 = \"\"\"\n %define at i\n inc at\n mov eax, [p + [|i|]{ASM0213}*4]\n ret\n \"\"\"; return p[i];")),
        ("a macro that returns, and one that does not", Method(number, "asm.x64 = \"\"\"\n %macro leave_with 1\n mov eax, %1\n ret\n %endmacro\n leave_with a\n \"\"\"; [|asm.arm64|]{ASM0206} = \"\"\"\n .macro twice what\n add \\what, \\what, \\what\n .endm\n twice a\n \"\"\"; return a;")),
        ("a definition behind the last label", Method(number, "[|asm.x64|]{ASM0206} = \"\"\"\n %define tmp r10d\n inc a\n jz .done\n mov eax, 1\n ret\n .done:\n %undef tmp\n \"\"\"; return a;")),
        ("x64: an instruction behind times, and a variable of that name", Method("int M(int a, int times)", "asm.x64 = \"times 2 add a, times; add times, 1; times 3 nop; lea eax, [a + times]; ret\"; return 0;")),
        ("x64: prefixes and encodings", Method("int M(int* p, int a)", "asm.x64 = \"\"\"\n mov eax, 1\n xacquire lock xadd [p], eax\n {vex3} vpxor xmm1, xmm1, xmm1\n {evex} vaddps xmm1, xmm1, xmm1\n bnd ret\n \"\"\"; return 0;")),
        ("x64: a letter that joins a name, and a variable of that name", Method("int M(int a, int d)", "asm.x64 = \"\"\"\n %assign i 9\n mov r %+ i %+ d, d\n mov eax, r9d\n ret\n \"\"\"; return d;")),
        ("a jump out of the text, and jumps that stay in it", Method("int M(void* f, int a)", "asm.x64 = \"mov eax, a; jmp f\"; asm.arm64 = \"mov w0, a; br f\"; return a;")),
        ("a macro's own loop in a method that is async", "using AsmFoundation; static class C { static async System.Threading.Tasks.Task<int> M(int a) { await System.Threading.Tasks.Task.Yield(); asm.x64 = \"\"\"\n %macro down 1\n %%next:\n dec %1\n jnz %%next\n jmp %%end\n %%end:\n %endmacro\n down a\n \"\"\"; if (asm.skipped) a = 0; return a; } }"),
        ("the habit of GCC", Method(number, "asm.x64 = \"mov eax, a\\n\\tadd eax, b ; a comment\\n\\t[|adn|]{ASM0201} eax, 1\\n\\tret\"; asm.arm64 = \"add w0, a, b\\n\\tret\"; return a + b;")),
        ("arm64: vectors and conditions", In(real, "arm64", "fmov v16.2d, #1.0\nld1 {v17.4s, v18.4s}, [p], #32\nfadd d0, d16, d17\ncmp n, #1\nb.ne 1f\ncsel w9, n, wzr, lt\nmrs x9, cntvct_el0\n1: dmb ish\nfadd d0, d17, a")),
        ("one line, two instructions", Method(number, "asm.x64 = \"mov eax, a; [|ad|]{ASM0201} eax, b; ret\"; return 0;")),
        ("holes", Method(number, "asm.x64 = $\"lea eax, [{a} + {b}]; ret\"; asm.arm64 = $\"[|ad|]{ASM0201} w0, {a}, {b}; ret\"; return 0;")),
        ("a hole's braces and commas", Method("int M(int* p, int i)", "asm.x64 = $\"mov eax, [{p + System.Math.Max(i, 1)}]; [|ad|]{ASM0201} eax, 1; ret\"; return 0;")),
        ("a text in @\"...\" of several lines", Method(number, "asm.x64 = @\"\n mov eax, a ; the first\n [|ad|]{ASM0201} eax, b\n ret\"; return 0;")),
        ("somebody else's class named asm", "static class asm { public static string x64 { set { } } public static bool skipped => true; } static class C { static bool M() { asm.x64 = \"movv\"; return asm.skipped; } }"),
        ("somebody else's type named x64", "static class C { static int M() { string x64 = \"movv\"; return x64.Length; } }"),

        // C#'s variables.
        ("locals, parameters, and the next line of C#", Method(number, "int sum = a; asm.x64 = \"add sum, b\"; asm.arm64 = \"add sum, sum, b\"; if (asm.skipped) sum += b; return sum;")),
        ("a variable that comes later", Method(number, "asm.x64 = \"mov eax, [|later|]{ASM0202}; ret\"; int later = 1; return later;")),
        ("a variable of other braces", Method(number, "{ int inner = 1; a += inner; } asm.x64 = \"mov eax, [|inner|]{ASM0202}; ret\"; return a;")),
        ("halves called lo and hi, beside the conditions", Method("ulong M(ulong a, ulong b)", "ulong lo = 0, hi = 0; asm.arm64 = \"mul lo, a, b; umulh hi, a, b; cmp lo, hi; cset w9, hi; csel lo, lo, hi, lo\"; if (asm.skipped) hi = Math.BigMul(a, b, out lo); return lo ^ hi;")),
        ("arm64: a condition where none can be", Method("ulong M(ulong a, ulong b)", "asm.arm64 = \"cmp a, b; mul [|lo|]{ASM0202}, a, b; csel x0, a, b, lo; ret\"; return a * b;")),
        ("a variable called word, and the size", Method(number, "int word = a; asm.x64 = \"movzx eax, word [rel .t]; add eax, word; ret; .t: dw 1\"; return word;")),
        ("a variable that is called like a register", Method("int M(int al, int dx)", "asm.x64 = \"lea eax, [[|al|]{ASM0212} + [|dx|]{ASM0212}]; ret\"; asm.arm64 = \"add w0, al, dx; ret\"; return 0;")),
        ("a label that is called like a variable", Method(number, "int next = 3; asm.x64 = \"mov eax, a; next: dec eax; jnz next; ret\"; return next;")),
        ("a text, a decimal and a vector", Method("int M(string s, decimal d, System.Runtime.Intrinsics.Vector128<int> v)", "asm.x64 = \"mov rax, [|s|]{ASM0290}; mov rax, [|d|]{ASM0290}; mov rax, [|v|]{ASM0290}; ret\"; return 0;")),
        ("a text that is not named does no harm", Method("int M(string s, int a)", "asm.x64 = \"mov eax, a; ret\"; return s.Length;")),
        ("a private enum, a pointer to a pointer, a char", Method("int M(DayOfWeek d, int** p, char c)", "asm.x64 = \"mov rax, [p]; movzx eax, c; add eax, d; ret\"; return 0;")),
        ("a foreach variable", Method("int M(byte[] data)", "int n = 0; foreach (byte b in data) { asm.x64 = \"movzx eax, b; add n, eax; inc [|b|]{ASM0208}\"; if (asm.skipped) n += b; } return n;")),
        ("a foreach variable that is only read", Method("int M(byte[] data)", "int n = 0; foreach (byte b in data) { asm.x64 = \"movzx eax, b; add n, eax\"; if (asm.skipped) n += b; } return n;")),
        ("a fixed pointer that the text moves along", Method("int M(int[] data)", "int n = 0; fixed (int* p = data) { asm.x64 = \"add n, [p]; add p, 4; add n, [p]\"; if (asm.skipped) n = p[0] + p[1]; } return n;")),
        ("a computed value in a hole", Method(number, "asm.x64 = $\"add [|{a + 1}|]{ASM0208}, {b}; mov {b}, 1\"; if (asm.skipped) b = 1; return b;")),
        ("a parameter that nobody sees again is free", Method("int M(in int a)", "asm.x64 = \"add a, 1; mov eax, a; ret\"; return a + 1;")),

        // An address wants whole registers.
        ("x64: an int as an index", Method("int M(int* p, int i)", "asm.x64 = \"mov eax, [p + i*4]; ret\"; return p[i];")),
        ("x64: an int that the text changes", Method("int M(int* p, int i)", "asm.x64 = \"inc i; mov eax, [p + [|i|]{ASM0213}*4]; mov eax, [p + i*4]; ret\"; return p[i];")),
        ("x64: a nint may change", Method("int M(int* p, nint i)", "asm.x64 = \"inc i; mov eax, [p + i*4]; ret\"; return p[i];")),
        ("x64: 32-bit arithmetic in an address", Method(number, "asm.x64 = \"inc a; lea eax, [a + b]; ret\"; return a + b;")),
        ("arm64: an index that the address extends", Method("int M(int* p, int i)", "asm.arm64 = \"add i, i, #1; ldr w0, [p, i, sxtw #2]; ldr w0, [p, [|i|]{ASM0213}, lsl #2]; ret\"; return p[i];")),

        // Sizes: nobody sees them any more once variables have the place of registers.
        ("x64: variables of different sizes", Method("void M(int a, short b, long c, byte d)", "asm.x64 = \"mov a, [|b|]{ASM0204}; add c, [|a|]{ASM0204}; cmp d, [|a|]{ASM0204}; xchg b, [|c|]{ASM0204}; mov a, a; mov c, c\"; if (asm.skipped) a++;")),
        ("x64: variables beside registers and memory", Method("void M(int a, long c, int* p)", "asm.x64 = \"mov eax, [|c|]{ASM0204}; mov rax, [|a|]{ASM0204}; mov eax, a; mov c, [|dword|]{ASM0204} [p]; mov qword [p], [|a|]{ASM0204}; mov a, [p]; mov c, [p + rax]; imul c, [|a|]{ASM0204}, 5; cmovz c, [|eax|]{ASM0204}\"; if (asm.skipped) a++;")),
        ("x64: different sizes that are right", Method("void M(int a, short b, long c, byte d, float f, long* p)", "asm.x64 = \"xor eax, eax; xor ecx, ecx; xor edx, edx; movsxd c, a; movzx a, b; movsx c, d; shl a, cl; crc32 a, d; mov [p], a; mov a, 5; cmp d, 1; lea c, [p + c]; movd xmm0, a; cvtsi2ss f, c; out dx, al; mov c, [p + rcx*8]; movq c, xmm0; test d, d\"; if (asm.skipped) a++;")),
        ("x64: a macro's operands", Method("void M(int a, long c)", "asm.x64 = \"\"\"\n %macro take 2\n mov %1, %2\n %endmacro\n take a, eax\n take c, rax\n \"\"\"; if (asm.skipped) a++; _ = \"ASM0209\";")),
        ("arm64: variables of different sizes", Method("void M(int a, short b, long c, double d)", "asm.arm64 = \"mov a, [|c|]{ASM0204}; add c, c, [|a|]{ASM0204}; add a, a, b; cmp x9, [|w9|]{ASM0204}; csel c, c, [|a|]{ASM0204}, eq\"; if (asm.skipped) a++;".Replace("cmp x9", "mov x9, c; cmp x9"))),
        ("arm64: different sizes that are right", Method("void M(int a, short b, long c, double d, long* p)", "asm.arm64 = \"movi v0.2d, #0; movi v1.2d, #0; add c, c, a, sxtw; sxtw c, a; cmp c, b, sxth; ldr a, [p, a, sxtw #2]; mov c, sp; fmov c, d; umov a, v0.s[0]; smull c, a, a; lsl a, a, b; and c, c, #0xFF; mov v0.16b, v1.16b; mov c, xzr\"; if (asm.skipped) a++;")),

        // Registers: all of them are free, but nothing is in them.
        ("x64: the caller's registers", In(two, "x64", "mov esi, a\nmov r12d, b\nlea ebx, [rsi + r12]\npcmpeqd xmm6, xmm6")),
        ("x64: registers that values arrive in", In(add, "x64", "mov ecx, 5\nxor edx, edx\nmov rax, [sum + rcx]")),
        ("arm64: the caller's registers, and the system's", In(add, "arm64", "mov x19, sum\nldp x9, x20, [x]\nldp [|x18|]{ASM0203}, x10, [y]")),
        ("x64: saved by hand", In(two, "x64", "push rbx\nmov r10, r12\nmov ebx, a\npop rbx")),
        ("arm64: saved by hand", In(add, "arm64", "stp x19, x20, [sp, #-16]!\nmov x19, sum\nldp x19, x20, [sp], #16")),
        ("x64: the habit of a function", Method(number, "asm.x64 = \"mov eax, [|ecx|]{ASM0209}; add eax, [|edx|]{ASM0209}; ret\"; return a + b;")),
        ("x64: the same on Linux", Method(number, "asm.x64 = \"lea eax, [[|rdi|]{ASM0209} + [|rsi|]{ASM0209}]; ret\"; return a + b;")),
        ("arm64: the habit of a function", Method(number, "asm.arm64 = \"add w0, [|w0|]{ASM0209}, [|w1|]{ASM0209}; ret\"; return a + b;")),
        ("a register from the block before", Method(number, "asm.x64 = \"mov eax, a\"; if (asm.skipped) { } b++; asm.x64 = \"add b, [|eax|]{ASM0209}\"; if (asm.skipped) b += a; return b;")),
        ("the carry from the block before", Method(number, "asm.x64 = \"add a, b\"; if (asm.skipped) a += b; asm.x64 = \"[|adc|]{ASM0209} b, 0\"; if (asm.skipped) b++; return a + b;")),
        ("arm64: the carry from the block before", Method(number, "asm.arm64 = \"mov w9, a; [|adc|]{ASM0209} b, b, wzr\"; if (asm.skipped) b++; return a + b;")),
        ("x64: a register that silently has a part", Method(number, "asm.x64 = \"[|mul|]{ASM0209} b; ret\"; return a * b;")),
        ("x64: a division without its upper half", Method(number, "asm.x64 = \"mov eax, a; [|idiv|]{ASM0209} b; ret\"; return a / b;")),
        ("x64: divisions that are right", Method(number, "asm.x64 = \"mov eax, a; cdq; idiv b; mov cl, 3; movzx eax, al; div cl; ret\"; return a / b;")),
        ("x64: silent results", Method("ulong M()", "asm.x64 = \"rdtsc; shl rdx, 32; or rax, rdx; ret\"; return 0;")),
        ("x64: xor with itself, and a flag into a byte", Method(number, "asm.x64 = \"xor eax, eax; cmp a, b; setl al; sbb r10d, r10d; movzx eax, al; ret\"; return 0;")),
        ("x64: after a call anything may be set", Method("int M(void* f)", "asm.x64 = \"call f; add eax, ecx; ret\"; return 0;")),
        ("a loop's register", In(add, "x64", "xor r10d, r10d\n.word:\nmov rax, [x + r10*8]\nadd r11, rax\ninc r10\ndec n\njnz .word").Replace("add r11", "add [|r11|]{ASM0209}")),

        // The stack is the C# function's own.
        ("x64: what is pushed is popped", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n push rbx\n mov ebx, a\n push 5\n pop rax\n add eax, ebx\n pop rbx\n ret\n \"\"\"; return a;")),
        ("x64: a push that stays", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n push rbx\n mov ebx, a\n lea eax, [rbx + 1]\n [|ret|]{ASM0214}\n \"\"\"; return a;")),
        ("x64: a pop that nobody has pushed", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n [|pop|]{ASM0214} r10\n mov eax, a\n ret\n \"\"\"; return a;")),
        ("x64: at the end of the text", Method("int M(int a, int b)", "asm.x64 = \"[|push|]{ASM0214} rcx; add a, b\"; if (asm.skipped) a += b; return a;")),
        ("x64: one way forgets, the other does not", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n push rbx\n mov ebx, a\n test ebx, ebx\n jz .none\n pop rbx\n mov eax, 1\n ret\n .none:\n xor eax, eax\n [|ret|]{ASM0214}\n \"\"\"; return a;")),
        ("x64: room by numbers", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n sub rsp, 0x28\n mov [rsp], a\n mov eax, [rsp]\n lea rsp, [rsp + 40]\n ret\n \"\"\"; return a;")),
        ("x64: too little is given back", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n sub rsp, 40\n mov [rsp], a\n mov eax, [rsp]\n add rsp, 32\n [|ret|]{ASM0214}\n \"\"\"; return a;")),
        ("x64: a loop that pushes, and one that pops", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n mov eax, a\n mov r10d, 10\n xor ecx, ecx\n .more:\n xor edx, edx\n div r10d\n push rdx\n inc ecx\n test eax, eax\n jnz .more\n .back:\n pop rdx\n add eax, edx\n dec ecx\n jnz .back\n ret\n \"\"\"; return a;")),
        ("x64: a stack that is lined up and restored", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n push rbp\n mov rbp, rsp\n and rsp, -32\n mov [rsp - 32], a\n mov eax, [rsp - 32]\n mov rsp, rbp\n pop rbp\n ret\n \"\"\"; return a;")),
        ("x64: enter and leave", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n enter 32, 0\n mov [rbp - 8], a\n mov eax, [rbp - 8]\n leave\n ret\n \"\"\"; return a;")),
        ("x64: a macro, a repetition, two bytes: no claim", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n %macro save 1\n push %1\n %endmacro\n save rbx\n mov eax, a\n pop rbx\n ret\n \"\"\"; asm.x64 = \"\"\"\n times 2 push rax\n mov eax, a\n add rsp, 16\n ret\n \"\"\"; asm.x64 = \"\"\"\n %rep 2\n push rax\n %endrep\n mov eax, a\n add rsp, 16\n ret\n \"\"\"; asm.x64 = \"\"\"\n push ax\n push ax\n add rsp, 4\n mov eax, a\n ret\n \"\"\"; return a;")),
        ("x64: a call needs nothing", Method("int M(void* f, int a)", "asm.x64 = \"mov ecx, a; call f; ret\"; return a;")),
        ("x64: a call with room in multiples of 16", Method("int M(void* f, int a)", "asm.x64 = \"sub rsp, 48; mov ecx, a; call f; add rsp, 48; ret\"; return a;")),
        ("x64: the habit of a function, 8 bytes too many", Method("int M(void* f, int a)", "asm.x64 = \"sub rsp, 40; mov ecx, a; [|call|]{ASM0215} f; add rsp, 40; ret\"; return a;")),
        ("x64: a call after one push", Method("int M(void* f, int a)", "asm.x64 = \"push rbx; mov ebx, a; [|call|]{ASM0215} f; add eax, ebx; pop rbx; ret\"; return a;")),
        ("x64: a jump to a function with something on the stack", Method("int M(void* f, int a)", "asm.x64 = \"push rbx; mov ecx, a; [|jmp|]{ASM0214} f\"; return a;")),
        ("x64: a subroutine and the method, each with its ret", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n call .twice\n cmp a, b\n jg .big\n mov eax, a\n ret\n .twice:\n add a, a\n ret\n .big:\n mov eax, b\n ret\n \"\"\"; return a;")),
        ("x64: a block with a subroutine goes on", Method("int M(int a, int b)", "[|asm.x64|]{ASM0206} = \"\"\"\n call .twice\n jmp .done\n .twice:\n add a, a\n ret\n .done:\n \"\"\"; return a;")),
        ("x64: a subroutine that keeps something", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n call .twice\n mov eax, a\n ret\n .twice:\n push rbx\n add a, a\n [|ret|]{ASM0214}\n \"\"\"; return a;")),
        ("x64: a subroutine that runs off the end", Method("int M(int a, int b)", "asm.x64 = \"call .twice; mov eax, a; ret; .twice: [|add|]{ASM0214} a, a\"; if (asm.skipped) a += a; return a;")),
        ("x64: a ret for both", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n call .twice\n mov eax, a\n .twice:\n add a, a\n [|ret|]{ASM0216}\n \"\"\"; return a;")),
        ("x64: a macro's ret beside a subroutine", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n %macro leave_with 1\n mov eax, %1\n [|ret|]{ASM0216}\n %endmacro\n jmp .main\n .twice:\n add a, a\n ret\n .main:\n call .twice\n leave_with a\n \"\"\"; if (asm.skipped) a += a; return a;")),
        ("x64: a pop too many, and a push that makes good for it", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n push rbx\n mov ebx, a\n mov eax, ebx\n pop rbx\n [|pop|]{ASM0214} rcx\n push rcx\n ret\n \"\"\"; return a;")),
        ("x64: a call that only wants to know where it stands", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n call .here\n .here:\n pop r10\n add r10, .table - .here\n mov eax, [r10]\n add eax, a\n ret\n .table: dd 5\n \"\"\"; return a;")),
        ("x64: the same, and the address is forgotten", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n call .here\n .here:\n mov eax, a\n [|ret|]{ASM0214}\n \"\"\"; return a;")),
        ("x64: a subroutine that leaves for good", Method("int M(int a, int b)", "asm.x64 = \"\"\"\n call .check\n mov eax, a\n ret\n .check:\n test a, a\n js .wrong\n ret\n .wrong:\n add rsp, 8\n xor eax, eax\n ret\n \"\"\"; return a;")),
        ("arm64: br x30 is a ret", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n bl twice\n mov w0, a\n br x30\n twice:\n add a, a, a\n br lr\n \"\"\"; return a;")),
        ("arm64: what is not there cannot be taken", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n [|ldp|]{ASM0214} x29, x30, [sp], #16\n mov w0, a\n ret\n \"\"\"; return a;")),
        ("x64: code that the text only takes the address of", Method("nint M(nint f)", "asm.x64 = \"\"\"\n lea f, [.code]\n jmp .done\n .code:\n lea rax, [rsp + 8]\n ret\n .done:\n \"\"\"; if (asm.skipped) f = 0; return f;")),
        ("x64: a table of jumps", Method("int M(nint i, int a)", "asm.x64 = \"\"\"\n lea r10, [.table]\n movsxd r11, dword [r10 + i*4]\n add r11, r10\n jmp r11\n .table: dd .zero - .table, .one - .table\n .zero:\n xor eax, eax\n ret\n .one:\n mov eax, a\n ret\n \"\"\"; return a;")),
        ("arm64: pairs that go and come back", Method("int M(void* f, int a)", "asm.arm64 = \"\"\"\n stp x19, x30, [sp, #-32]!\n str x20, [sp, #16]\n mov w19, a\n blr f\n add w0, w0, w19\n ldr x20, [sp, #16]\n ldp x19, x30, [sp], #32\n ret\n \"\"\"; return a;")),
        ("arm64: one register saved, and one read before it is set", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n str x9, [sp, #-16]!\n str [|x10|]{ASM0209}, [sp, #8]\n ldr x9, [sp], #16\n mov w0, a\n ret\n \"\"\"; return a;")),
        ("arm64: a pair that stays", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n stp x19, x20, [sp, #-16]!\n mov w19, a\n add w0, w19, b\n [|ret|]{ASM0214}\n \"\"\"; return a;")),
        ("arm64: room by numbers", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n sub sp, sp, #32\n str a, [sp, #8]\n ldr w0, [sp, #8]\n add sp, sp, #32\n ret\n \"\"\"; return a;")),
        ("arm64: too much is given back", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n sub sp, sp, #16\n str a, [sp, #8]\n ldr w0, [sp, #8]\n [|add|]{ASM0214} sp, sp, #32\n ret\n \"\"\"; return a;")),
        ("arm64: a call with a crooked stack", Method("int M(void* f, int a)", "asm.arm64 = \"sub sp, sp, #8; mov w0, a; [|blr|]{ASM0215} f; add sp, sp, #8; ret\"; return a;")),
        ("arm64: a subroutine that keeps its way back", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n bl twice\n mov w0, a\n ret\n twice:\n stp x19, x30, [sp, #-16]!\n add a, a, a\n ldp x19, x30, [sp], #16\n ret\n \"\"\"; return a;")),
        ("arm64: a numbered label, forwards and backwards", Method("int M(int a, int b)", "asm.arm64 = \"\"\"\n 1: str x19, [sp, #-16]!\n cbz a, 1f\n ldr x19, [sp], #16\n b 2f\n 1: ldr x19, [sp], #16\n 2: mov w0, a\n ret\n \"\"\"; return a;")),

        // What C# does next.
        ("a block that goes on, and nobody has asked", Method(number, "int sum = a; asm.x64 = \"add sum, b\"; asm.arm64 = \"add sum, sum, b\"; return sum;")),
        ("a block in an if and in a loop", Method("void M(int a)", "if (a > 1) { [|asm.x64|]{ASM0206} = \"nop\"; } while (a-- > 0) { asm.arm64 = \"nop\"; if (asm.skipped) { } }")),
        ("a quick answer, and C# for the rest", Method(number, "asm.x64 = \"mov eax, 1; cmp a, b; jae .more; ret; .more:\"; return a / b;")),
        ("the same, but C# would go on with something else", Method(number, "[|asm.x64|]{ASM0206} = \"mov eax, 1; inc a; cmp a, b; jae .more; ret; .more:\"; return a / b;")),
        ("every way returns", Method(number, "asm.x64 = \"cmp a, b; jl .less; mov eax, a; ret; .less: mov eax, b; ret\"; return a;")),
        ("a loop at the end returns, too", Method(number, "asm.x64 = \"mov eax, a; .again: dec eax; jnz .again; ret\"; return a;")),
        ("an empty text, and one that has just begun", Method(number, "asm.x64 = \"\"; asm.arm64 = \"// later\"; return 0;")),
        ("asm.skipped without a block", Method(number, "if ([|asm.skipped|]{ASM0207}) a++; return a;")),
        ("asm.skipped after something else", Method(number, "asm.x64 = \"add a, b; mov eax, a; ret\"; a++; if ([|asm.skipped|]{ASM0207}) a++; return a;")),
        ("asm.skipped as a value", Method("bool M(int a)", "asm.x64 = \"nop\"; bool missing = asm.skipped; return missing;")),

        // Results.
        ("a result that is not one", Method(number, "asm.x64 = \"add a, b; [|ret|]{ASM0210}\"; asm.arm64 = \"add a, a, b; [|ret|]{ASM0210}\"; return a + b;")),
        ("a floating-point result", Method("double M(double a)", "asm.x64 = \"addsd a, a; [|ret|]{ASM0210}\"; asm.arm64 = \"fadd d0, a, a; ret\"; return a + a;")),
        ("a value: the chain", "static class C { static int M(int a, int b) => asm.x64[$\"[|leaa|]{ASM0201} eax, [{a} + {b}]\"] ?? asm.arm64[$\"add w0, {a}, {b}\"] ?? a + b; }"),
        ("a value: a bare name has to be a hole", "static class C { static int M(int a, int b) => asm.x64[$\"mov eax, {a}; add eax, [|b|]{ASM0202}\"] ?? a + b; }"),
        ("a value: nothing is in rax", "static class C { static int M(int a, int b) => asm.x64[$\"[|add|]{ASM0210} {a}, {b}\"] ?? a + b; }"),
        ("a value of 64 bits, and an int behind it", "static class C { static long M(long a) => asm.x64[$\"mov [|rax|]{ASM0218}, {a}\"] ?? asm.arm64[$\"mov [|x0|]{ASM0218}, {a}\"] ?? 0; static long N(long a) => a + (asm.x64[$\"mov [|rax|]{ASM0218}, {a}\"] ?? 0); }"),
        ("the same with 64 bits behind it, and one that is meant to be narrow", "static class C { static long M(long a) => asm.x64[$\"mov rax, {a}\"] ?? asm.arm64[$\"mov x0, {a}\"] ?? 0L; static long N(int a) => asm.x64[$\"mov eax, {a}\"] ?? 0; static int O(long a) => asm.x64[$\"mov rax, {a}\"] ?? 0; }"),
        ("a value: any register", "static class C { static int M(int a, int b) => asm.x64[$\"mov ecx, 1; lea eax, [{a} + {b}]; add eax, ecx\"] ?? a + b; }"),

        // What stays a call.
        ("a register that C# keeps", Method("void M(int a)", "asm.x64 = \"mov [|ebx|]{ASM0219}, a; add a, ebx\"; asm.arm64 = \"mov [|w19|]{ASM0219}, a; add a, a, w19\"; if (asm.skipped) a += a;")),
        ("one that only Windows keeps, in a text for Windows", Method("void M(int a)", "asm.win_x64 = \"mov [|esi|]{ASM0219}, a; add a, esi\"; asm.unix_x64 = \"mov esi, a; add a, esi\"; if (asm.skipped) a += a;")),
        ("the same in a text for both: it gets another name there", Method("void M(int a)", "asm.x64 = \"mov esi, a; add a, esi\"; if (asm.skipped) a += a; _ = \"ASM0219\";")),
        ("nothing to say about the registers that a text may change, nor about the stack", Method("void M(int a)", "asm.x64 = \"mov ecx, a; push rcx; pop rax; add a, eax\"; asm.arm64 = \"mov w9, a; add a, a, w9\"; if (asm.skipped) a += a; _ = \"ASM0219\";")),
        ("the stack in a catch", Method("void M(int a)", "try { } catch { asm.x64 = \"[|push|]{ASM0219} 1; pop rax; add a, eax\"; if (asm.skipped) a++; }")),
        ("the stack in a try, and in a lambda in a catch", Method("void M(int a)", "try { asm.x64 = \"push 1; pop rax; add a, eax\"; if (asm.skipped) a++; } catch { System.Func<int, int> f = x => { asm.x64 = \"push 1; pop rax; add x, eax\"; if (asm.skipped) x++; return x; }; } _ = \"ASM0219\";")),

        // What a text may call.
        ("a call whose values have done their work", Method("int M(void* f, int a)", "_ = \"ASM0219\"; asm.x64 = \"mov ecx, a; call f; mov a, eax\"; asm.arm64 = \"mov w0, a; blr f; mov a, w0\"; if (asm.skipped) a++; return a;")),
        ("a double into a function and out of it", Method("double M(void* sin, double a)", "_ = \"ASM0219\"; asm.x64 = \"movsd xmm0, a; call sin; movsd a, xmm0\"; asm.arm64 = \"fmov d0, a; blr sin; fmov a, d0\"; if (asm.skipped) a++; return a;")),
        ("a jump to a function", Method("int M(void* f, int a, int b)", "_ = \"ASM0219\"; asm.x64 = \"mov ecx, b; mov edx, a; jmp f\"; asm.arm64 = \"mov w0, b; mov w1, a; br f\"; return a;")),
        ("a value on both sides of a call", Method("int M(void* f, int a)", "asm.x64 = \"mov ecx, [|a|]{ASM0219}; call f; add a, eax\"; asm.arm64 = \"mov w0, [|a|]{ASM0219}; blr f; add a, a, w0\"; if (asm.skipped) a++; return a;")),
        ("a loop around a call", Method("int M(void* f, int a)", "int n = 3; asm.x64 = \"mov n, 3; .again: mov ecx, 1; call [|f|]{ASM0219}; sub n, 1; jnz .again\"; if (asm.skipped) n = 0; return n;")),
        ("a double on both sides of a call, for which Linux has no register", Method("double M(void* f, double a)", "asm.x64 = \"movsd xmm0, [|a|]{ASM0291}; call f; addsd a, xmm0\"; asm.arm64 = \"fmov d0, a; blr f; fadd a, a, d0\"; if (asm.skipped) a++; return a;")),
        ("the same with the stack in between", Method("double M(void* f, double a)", "asm.x64 = \"sub rsp, 48; movsd [rsp + 40], a; movsd xmm0, a; call f; movsd a, [rsp + 40]; addsd a, xmm0; add rsp, 48\"; if (asm.skipped) a++; return a;")),
        ("a C# function by its pointer", Method("void M(int a)", "delegate*<int, int> f = &N; static int N(int x) => x; asm.x64 = \"mov ecx, a; call [|f|]{ASM0220}; mov a, eax\"; asm.arm64 = \"mov w0, a; blr [|f|]{ASM0220}; mov a, w0\"; if (asm.skipped) a = f(a);")),
        ("a jump to one", Method("int M(int a)", "delegate* managed<int, int> f = &N; static int N(int x) => x; asm.x64 = \"mov ecx, a; jmp [|f|]{ASM0220}\"; asm.arm64 = \"mov w0, a; br [|f|]{ASM0220}\"; return f(a);")),
        ("native functions, and an address that could be any", Method("void M(int a, delegate* unmanaged<int, int> f, nint g, delegate*<int, int>* table)", "asm.x64 = \"mov ecx, a; call f; mov ecx, eax; call g; mov ecx, eax; call [table]; mov a, eax\"; asm.arm64 = \"mov w0, a; blr f; blr g; mov a, w0\"; if (asm.skipped) a = f(a);")),
        ("the pointer of one that is only looked at", Method("void M(nint a)", "delegate*<int, int> f = &N; static int N(int x) => x; asm.x64 = \"mov a, f\"; asm.arm64 = \"mov a, f\"; if (asm.skipped) a = (nint)f;")),

        // The ret of a subroutine in the spellings of old compilers.
        ("rep ret, bnd ret", Method("void M(int a)", "asm.x64 = \"call .f; jmp .done; .f: inc a; rep ret; .done:\"; asm.x64 = \"call .f; jmp .done; .f: inc a; bnd ret; .done:\"; if (asm.skipped) a++;")),
        ("a subroutine that takes its argument off the stack", Method("void M(long a)", "asm.x64 = \"push a; call .f; jmp .done; .f: add a, [rsp + 8]; ret 8; .done:\"; if (asm.skipped) a += a;")),
        ("one that forgets to", Method("void M(long a)", "asm.x64 = \"[|push|]{ASM0214} a; call .f; jmp .done; .f: add a, [rsp + 8]; ret; .done:\"; if (asm.skipped) a += a;")),

        // Places.
        ("a local function, a constructor, a property, a lambda", "using AsmFoundation; class C { int f; C(int a) { asm.x64 = \"inc a\"; if (asm.skipped) a++; f = a; } int P { get { asm.x64 = $\"mov eax, {f}; ret\"; return f; } } System.Func<int, int> F = x => { asm.x64 = \"mov eax, x; ret\"; return x; }; static int M(int a) { return G(a); static int G(int b) { asm.x64 = \"mov eax, b; ret\"; return b; } } }"),
        ("a text that is all of a method", "class C { int f; void M() => asm = \"pause\"; void N(int* p) => asm = \"inc dword [p]; ret\"; C(int a) => asm = $\"mov {f}, {a}\"; int P { get => f; set => asm = $\"mov {f}, {value}\"; } }".Replace("class C", "unsafe class C")),
        ("the same for one CPU: the others do nothing", "static class C { static void M() => [|asm.x64|]{ASM0206} = \"pause\"; static void N() => asm = \"[|movv|]{ASM0201} eax, 1\"; }"),
        ("all of a lambda or a local function", Method("void M(int a)", "Action f = () => asm = \"inc a\"; Action<int> g = x => asm = \"add a, x\"; Func<Task> h = async () => asm = \"inc a\"; void L() => asm = \"inc a\"; f(); g(1); h(); L();")),
        ("a lambda whose result somebody wants", Method("void M(int a)", "Func<object> f = () => [|asm = \"inc a\"|]{ASM0205}; Task.Run(() => [|asm = \"inc a\"|]{ASM0205}); Task.Run(() => { asm = \"inc a\"; });")),
        ("a part of an expression", Method("void M(int a)", "object o = [|asm = \"inc a\"|]{ASM0205}; if (([|asm.x64 = \"inc a\"|]{ASM0205}) != null) a++;")),
        ("a text in the hole of another one: a value may, a block may not", Method("int M(int a)", "asm = $\"mov {a}, {asm[\"mov eax, 1\"] ?? 1}\"; Func<Action, int> f = _ => 1; asm = $\"mov {a}, {f(() => { [|asm = \"nop\"|]{ASM0205}; })}\"; return a;")),
        ("the variables of a query", "using System.Linq; static class C { static IEnumerable<long> M(int[] data) => from n in data let m = n * 10L from byte k in new byte[] { 1, 2 } where n > k select asm[\"movsxd rax, n; add rax, m; movzx ecx, k; add rax, rcx\"] ?? n + m + k; }"),
        ("one that comes later, and one that a text cannot hold", "using System.Linq; static class C { static IEnumerable<int> M(string[] data) => from s in data let n = asm[\"mov eax, [|m|]{ASM0202}; mov rcx, [|s|]{ASM0290}\"] ?? 0 let m = n + 1 select m; }"),
        ("one that is changed, which nobody sees", "using System.Linq; static class C { static IEnumerable<int> M(int[] data) => from n in data select asm[\"inc [|n|]{ASM0208}; mov eax, n\"] ?? n + 1; }"),
        ("a text from a constant", Method("void M()", "const string T = \"movv\"; [|asm.x64 = T|]{ASM0205}; [|asm.arm64 = \"n\" + \"op\"|]{ASM0205};")),
        ("ret in an async method and in an iterator", "using AsmFoundation; static class C { static async System.Threading.Tasks.Task<int> M(int a) { await System.Threading.Tasks.Task.Yield(); asm.x64 = \"mov eax, a; [|ret|]{ASM0211}\"; return a; } static System.Collections.Generic.IEnumerable<int> N(int a) { asm.x64 = \"mov eax, a; [|ret|]{ASM0211}\"; yield return a; } }"),
        ("a method whose result no register can hold", Method("string M(int a)", "asm.x64 = \"mov eax, a; [|ret|]{ASM0211}\"; return \"\";")),
        ("such a method can still have blocks", Method("string M(int a)", "asm.x64 = \"inc a\"; if (asm.skipped) a++; return a.ToString();")),
        // A system that has a closer text needs no translation, whichever of them stands first. Where nothing is closer it does.
        ("a value with a closer one in front of it", Method(number, "return asm.arm64[\"add w0, a, b\"] ?? asm[\"pdep eax, a, b\"] ?? a; /* no ASM0222 */")),
        ("a value with a closer one behind it", Method(number, "return asm[\"pdep eax, a, b\"] ?? (asm.arm64[\"add w0, a, b\"] ?? a); /* no ASM0222 */")),
        ("a value without a closer one", Method(number, "return asm.win_x64[\"lea eax, [a + b]\"] ?? asm[\"[|pdep|]{ASM0222} eax, a, b\"] ?? a;")),
        ("a closer value somewhere else in the expression", Method(number, "return a > b ? asm.arm64[\"add w0, a, b\"] ?? a : asm[\"[|pdep|]{ASM0222} eax, a, b\"] ?? b;")),

        // Variables without a value.
        ("a variable that nobody has given a value", Method("int M(int a)", "int sum; asm = \"add a, [|sum|]{ASM0228}\"; return a;")),
        ("one that has a value on one way only", Method("int M(int a)", "int sum; if (a > 1) sum = 2; asm = \"add a, [|sum|]{ASM0228}\"; return a;")),
        ("one that keeps its value on one way", Method("int M(int a)", "int sum; asm = \"test a, a; cmovz [|sum|]{ASM0228}, a; add a, sum\"; return a;")),
        ("one in the text of a value", Method("int M(int a)", "int sum; return asm[\"lea eax, [a + [|sum|]{ASM0228}]\"] ?? a;")),
        ("one that the text gives a value", Method("int M(int a)", "int sum; asm = \"mov sum, a; add a, sum\"; return a;")),
        ("one that only another text gives a value, which some CPU may skip", Method("int M(int a)", "int sum; asm = \"mov sum, a\"; asm = \"add a, [|sum|]{ASM0228}\"; return a;")),
        ("one that gets its value later than it is declared", Method("int M(int a)", "int sum; sum = 2; asm = \"add a, sum\"; return a;")),
        ("an out parameter that is read before anybody has set it", Method("void M(int a, out int sum)", "asm = \"add [|sum|]{ASM0228}, a\"; sum = 1;")),
        ("a lambda that begins before the variable has a value", Method("int M(int a)", "int sum; Func<int, int> f = x => { asm = \"add x, [|sum|]{ASM0228}\"; return x; }; sum = 2; return f(a);")),
        ("a local function, whose calls decide about it", Method("int M(int a)", "int sum; sum = 2; return F(a); int F(int x) { asm = \"add x, sum\"; return x; } /* no ASM0228 */")),
        ("a variable of the local function itself", Method("int M(int a)", "return F(a); int F(int x) { int sum; asm = \"add x, [|sum|]{ASM0228}\"; return x; }")),

        // What only one system has a say in.
        ("two pieces of work side by side, and one system has only the second", Method("void M(int a)", "[|asm.x64|]{ASM0223} = \"add a, 1\"; asm.x64 = \"add a, 2\"; asm.arm64 = \"add a, a, #2\"; if (asm.skipped) a += 3;")),
        ("the same with a text for every system in both", Method("void M(int a)", "asm = \"add a, 1\"; asm.x64 = \"add a, 2\"; asm.x64 = \"add a, 3\"; asm.arm64 = \"add a, a, #3\"; if (asm.skipped) a += 6;")),
        ("below the stack pointer in a text for Windows", Method("int M(int a)", "asm.win_x64 = \"[|mov|]{ASM0224} [rsp - 8], a; mov eax, [rsp - 8]; ret\"; return a;")),
        ("the same on Linux, and with room that was taken first", Method("int M(int a)", "asm.unix_x64 = \"mov [rsp - 8], a; mov eax, [rsp - 8]; ret\"; asm.win_x64 = \"sub rsp, 16; mov [rsp + 8], a; mov eax, [rsp + 8]; add rsp, 16; ret\"; return a;")),
        ("the same in a text that has to serve Windows, too", Method("int M(int a)", "asm.x64 = \"[|mov|]{ASM0221} [rsp - 8], a; mov eax, [rsp - 8]; ret\"; return a;")),
        ("and one that Windows does not need, because it has its own", Method("int M(int a)", "asm.x64 = \"mov [rsp - 8], a; mov eax, [rsp - 8]; ret\"; asm.win_x64 = \"mov eax, a; ret\"; return a; /* no ASM0221 */")),
        ("eighteen values", Method($"int M({string.Join(", ", Enumerable.Range(0, 18).Select(i => $"int v{i}x"))})", $"asm.x64 = \"xor eax, eax; {string.Join("; ", Enumerable.Range(0, 18).Select(i => $"add eax, {(i == 14 ? "[|" : "")}v{i}x{(i == 14 ? "|]{ASM0291}" : "")}"))}; ret\"; return 0;")),
    ];

    /// <summary>Statements in a method, inside the smallest class that compiles.</summary>
    /// <param name="signature">The method without static.</param><param name="statements">Its body.</param>
    /// <returns>A file of C#.</returns>
    public static string Method(string signature, string statements) => $"static unsafe class C {{ static {signature} {{ {statements} }} }}";

    /// <summary>A text for one CPU that is all of a method; it gets a ret when it has none.</summary>
    /// <param name="signature">The method without static.</param><param name="cpu">x64 or arm64.</param><param name="body">The assembly.</param>
    /// <returns>A file of C#.</returns>
    public static string In(string signature, string cpu, string body) => Method(signature, $$"""""

            asm.{{cpu}} = """
    {{string.Join('\n', (Regex.IsMatch(body, @"\bret\b") ? body : body + "\nret").Split('\n').Select(l => "            " + l))}}
                """;

    """"");
}
