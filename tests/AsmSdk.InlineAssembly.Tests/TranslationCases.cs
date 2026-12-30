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
}
