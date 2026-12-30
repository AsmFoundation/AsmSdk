namespace AsmSdk.InlineAssembly.Tests;

/// <summary>Texts and what the reader has to know about them although no mark shows it: a mistake here would be a wrong program in a few cases.</summary>
internal static class ReaderCases
{
    /// <summary>What a text does to the stack while it runs, and whether somebody else gets the address of its code. Both decide whether it may stand in the middle of C#'s own machine code.</summary>
    public static readonly (string Expected, string Cpu, string Text)[] Stack =
    [
        ("still", "x64", "add a, b"), ("still", "x64", ""), ("still", "x64", "cmp a, b; jae .more; mov a, b; .more: inc a"), ("still", "x64", ".again: dec a; jnz .again"), ("still", "x64", "call f"), ("still", "x64", "jmp f"),
        ("still", "x64", "mov rax, rsp"), ("still", "x64", "mov eax, [rsp + 8]"), ("still", "x64", "mov eax, [.number]; add a, eax; jmp .done; .number: dd 7; .done:"), ("still", "x64", "lea rax, [.number]; mov eax, [rax]; jmp .done; align 16; .number: dd 7; .done:"),
        ("still", "x64", "times 3 add a, b"), ("still", "x64", "mov eax, .end - .start; .start: nop; .end:"),
        ("moves", "x64", "push rbx; mov ebx, a; pop rbx"), ("moves", "x64", "sub rsp, 32; call f; add rsp, 32"), ("moves", "x64", "lea rsp, [rsp - 16]; lea rsp, [rsp + 16]"), ("moves", "x64", "pushfq; pop rax"), ("moves", "x64", "enter 16, 0; leave"),
        ("moves", "x64", "call .own; jmp .done; .own: ret; .done:"), ("moves", "x64", "call .next; .next: pop rax"), ("moves", "x64", "times 2 push 1; times 2 pop rax"), ("moves", "x64", "cmp a, 1; je .x; push 1; pop rax; .x: inc a"),
        ("moves", "x64", "lea rax, [.table]; movsxd rcx, dword [rax]; add rcx, rax; jmp rcx; .table: dd .one - .table; .one: nop"), ("moves", "x64", "xchg rsp, rax; xchg rsp, rax"),
        ("still handed", "x64", "lea f, [.code]; jmp .done; .code: ret; .done:"), ("still handed", "x64", "lea f, [.code]; jmp .done; align 16; .code: mov eax, 1; ret; .done:"), ("still handed", "x64", "lea rax, [.end]; .end:"),
        ("moves handed", "x64", "lea rax, [.next]; push rax; pop rax; .next: nop"),
        ("still", "arm64", "add a, a, b"), ("still", "arm64", "cbz a, 1f; add a, a, b; 1: add a, a, #1"), ("still", "arm64", "1: subs a, a, #1; b.ne 1b"), ("still", "arm64", "blr f"), ("still", "arm64", "br f"), ("still", "arm64", "mov x9, sp"), ("still", "arm64", "ldr w9, [sp, #8]"),
        ("still", "arm64", "bl own; b done; own: ret; done:"), ("still", "arm64", "adr x9, number; ldr w9, [x9]; b done; number: .word 7; done:"), ("still", "arm64", "ldr w9, number; b done; number: .word 7; done:"),
        ("moves", "arm64", "stp x9, x10, [sp, #-16]!; ldp x9, x10, [sp], #16"), ("moves", "arm64", "sub sp, sp, #16; str a, [sp]; add sp, sp, #16"), ("moves", "arm64", "mov x9, sp; mov sp, x9"), ("moves", "arm64", ".rept 2; str x9, [sp, #-16]!; .endr; add sp, sp, #32"),
        ("still handed", "arm64", "adr f, code; b done; code: ret; done:"), ("still handed", "arm64", "adr x9, 1f; b 2f; 1: ret; 2:"),
    ];

    /// <summary>All registers that a called function may change, as x64 names them.</summary>
    private const string Any = "r10 r11 r8 r9 rax rcx rdx", AnyVector = "xmm0 xmm1 xmm10 xmm11 xmm12 xmm13 xmm14 xmm15 xmm2 xmm3 xmm4 xmm5 xmm6 xmm7 xmm8 xmm9";

    /// <summary>Which registers a value cannot have, because the text needs them for something else just when it needs the value. Texts that nobody can follow give every register that they use.</summary>
    public static readonly (string System, string Text, string Value, string Against)[] Lives =
    [
        // A function in between: what is needed on one side only is not disturbed.
        ("Windows", "mov ecx, n; call f; mov n, eax", "n", ""), ("Windows", "mov ecx, n; call f; mov n, eax", "f", "rcx"), ("Windows", "mov rcx, a; call f; add a, rax", "a", Any), ("Windows", "call f; mov ecx, 1; call f; mov n, eax", "f", Any),
        ("Windows", "mov rcx, a; mov rdx, b; jmp f", "f", "rcx rdx"), ("Windows", "mov rcx, a; mov rdx, b; jmp f", "b", "rcx"), ("Windows", "mov rcx, a; mov rdx, b; jmp f", "a", ""),
        ("SystemV", "movsd xmm0, d; call f; movsd d, xmm0", "d", ""), ("SystemV", "movsd xmm0, d; call f; addsd d, xmm0", "d", AnyVector), ("SystemV", "cvtsi2sd xmm0, n; call f; sqrtsd d, xmm0", "d", ""),
        ("Arm64", "fmov d0, d; blr f; fmov d, d0", "d", ""), ("Arm64", "mov x0, a; mov x1, b; br f", "b", "x0"),
        // What the text has put into a register is meant for the function, even when no line names it again.
        ("Windows", "mov rcx, 1; mov n, 5; mov [b], n; call f; ret", "n", "rcx"), ("Windows", "mov rcx, 1; mov rcx, [rcx]; mov n, 5; mov [b], n; mov rcx, 2; mov [b], rcx; ret", "n", ""),
        // A second call: the function's address comes back from the stack, into any register but those of the function's own values and of the first one's results.
        ("Windows", "sub rsp, 48; mov [rsp + 32], f; mov ecx, n; call f; mov ecx, eax; mov f, [rsp + 32]; call f; add rsp, 48; ret", "f", "rax rcx rdx rsp"), ("SystemV", "mov r9, 1; call f; mov edi, eax; mov f, [b]; call f; ret", "f", "r9 rax rdi rdx"),
        ("Arm64", "mov w0, n; blr f; ldr f, [b]; mov x3, x0; blr f; ret", "f", "x0 x1 x3"),
        // The result waits for ret.
        ("Windows", "mov rax, 5; mov a, [b]; mov [b], a; ret", "a", "rax"), ("Windows", "mov r9, 5; mov a, [b]; mov [b], a; mov rax, 1; ret", "a", ""), ("Arm64", "mov x0, 5; ldr a, [b]; str a, [b]; ret", "a", "x0"),
        // A part of a register leaves the rest as it was.
        ("Windows", "mov al, 1; mov c, al; lea edx, [c + c]; mov [b], edx", "c", "rax rdx"), ("Windows", "xor eax, eax; mov n, 5; mov [b], n; mov al, 1; mov [b], rax; ret", "n", "rax"), ("Windows", "xor eax, eax; mov n, 5; mov [b], n; mov eax, 1; mov [b], rax; ret", "n", ""),
        ("Windows", "mov rcx, b; xor a, a; add a, rcx", "a", "rcx"), ("Windows", "mov r8, b; mov [r8], r8; xor a, a; add a, 1", "a", ""),
        // Ways through the text.
        ("Windows", ".again: mov rdx, a; mov r8, [rdx]; sub r8, 1; jnz .again", "a", "r8 rdx"), ("Windows", "mov rdx, a; .again: mov r8, [rdx]; sub r8, 1; jnz .again", "a", ""),
        ("Windows", "mov r9, 7; cmp r9d, n; je .x; mov a, 5; .x: mov [b], a", "a", "r9"), ("Windows", "mov r9, 7; cmp r9d, n; je .x; mov r9, 5; .x: mov a, 5; mov [b], a", "a", ""), ("Windows", "mov r9, 1; jmp .x; .y: mov [b], r9; jmp .z; .x: mov a, 5; mov [b], a; jmp .y; .z:", "a", "r9"),
        ("Arm64", "again: mov x9, a; subs x9, x9, 1; b.ne again", "a", "x9"),
        // One instruction with several results, or one that writes while it reads.
        ("Windows", "mul b; mov a, rdx", "b", "rax rdx"), ("Windows", "mul b; mov a, rdx", "a", ""), ("Windows", "xchg a, rdx", "a", "rdx"), ("Arm64", "stxr w9, w10, [b]", "b", "x9"), ("Arm64", "ldr x9, [b], 8; add a, a, x9", "b", "x9"), ("Arm64", "ldr x9, [b], 8; add a, a, x9", "a", "x9"),
        ("Arm64", "ldr x9, [b]; add a, a, x9", "b", ""), ("Windows", "lea r8, [b + 8]; mov a, r8", "b", ""), ("Windows", "mov r8, 1; lea r8, [b + r8]; mov a, r8", "b", "r8"),
        // Nobody can follow these.
        ("Windows", "mov r8, a; call .own; jmp .done; .own: mov r9, 1; ret; .done:", "a", "r8 r9"), ("Windows", "%define short r8; mov r9, a", "a", "r8 r9"), ("Windows", "mov r9, a; times 2 add r8, 1", "a", "r8 r9"),
    ];
}
