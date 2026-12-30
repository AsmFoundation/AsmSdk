using System.Runtime.InteropServices;
using System.Text;

/// <summary>The stack, which is the C# method's own, and functions that a text calls: written as on Linux, and right on every system.</summary>
internal static class Calls
{
    /// <summary>The C library, which has a different name everywhere.</summary>
    private static readonly nint s_library = NativeLibrary.Load(OperatingSystem.IsWindows() ? "ucrtbase" : OperatingSystem.IsMacOS() ? "libSystem.dylib" : "libc.so.6");
    /// <summary>Its mathematics, which Linux keeps in a file of its own.</summary>
    private static readonly nint s_mathematics = OperatingSystem.IsLinux() ? NativeLibrary.Load("libm.so.6") : s_library;

    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    public static void Run(Action<string, object?, object?> check)
    {
        check("push and pop", Exchange(3, 4), (4L, 3L));
        check("room on the stack", Room(5), 15L);
        check("a subroutine", Twice(5), 20);
        check("a subroutine that calls another one", Nested(5), 5 * 2 * 2 + 1 + 1);
        check("a subroutine that calls itself", Factorial(10), 3628800L);
        check("a function", Absolute(-5), 5);
        check("a jump to a function", Jump(-6), 6);
        check("two functions, and a value that waits on the stack", Sum(-30, -12), 42);
        check("a floating-point number and an integer", Scaled(1.5, 4), 24.0);
        check("three floating-point numbers", Fused(2, 3, 4), 10.0);
        check("three values and a pointer", Number("1234 and more"), (1234, 4));
        check("a function in a loop", Loop(100), 5050L);
        check("a function's result as a value", (Value(-8), Later(-9).Result, string.Join(' ', Values([-1, 2, -3]))), (9, 10, "1 2 3"));
        if (OperatingSystem.IsWindows()) check("more values than Windows has registers for", Wide("Zürich"), "Zürich");
    }

    /// <summary>A function of the C library.</summary><param name="name">Its name.</param><param name="mathematics">Whether it is one of the mathematical ones.</param><returns>Its address.</returns>
    private static nint Get(string name, bool mathematics = false) => NativeLibrary.GetExport(mathematics ? s_mathematics : s_library, name);

    /// <summary>The oldest way to exchange two values.</summary><param name="a">One.</param><param name="b">The other.</param><returns>The other one first.</returns>
    private static (long, long) Exchange(long a, long b)
    {
        asm = "push a; push b; pop a; pop b";
        return (a, b);
    }

    /// <summary>Numbers that wait on the stack.</summary><param name="n">Any number.</param><returns>Three times as much.</returns>
    private static long Room(long n)
    {
        asm = """
            sub     rsp, 24
            mov     [rsp], n
            mov     [rsp + 8], n
            mov     dword [rsp + 16], 0
            add     n, [rsp]
            add     n, [rsp + 8]
            add     rsp, 24
            """;
        return n;
    }

    /// <summary>A subroutine inside the text, with a ret of its own.</summary><param name="n">Any number.</param><returns>Four times as much.</returns>
    private static int Twice(int n)
    {
        asm = """
                call    .twice
                call    .twice
                jmp     .end
            .twice:
                add     n, n
                ret
            .end:
            """;
        return n;
    }

    /// <summary>One that calls another one, twice.</summary><param name="n">Any number.</param><returns>Four times as much and 2.</returns>
    private static int Nested(int n)
    {
        asm = """
                call    .twice
                jmp     .end
            .twice:
                add     n, n
                push    rax
                add     n, n
                call    .more
                call    .more
                pop     rax
                ret
            .more:
                inc     n
                ret
            .end:
            """;
        return n;
    }

    /// <summary>One that calls itself: the stack is another one each time, which only x64's own stack can do.</summary><param name="n">A small number.</param><returns>Its factorial.</returns>
    private static long Factorial(long n)
    {
        asm.x64 = """
                mov     rax, n
                call    .factorial
                mov     n, rax
                jmp     .end
            .factorial:
                cmp     rax, 1
                jbe     .one
                push    rax
                dec     rax
                call    .factorial
                pop     rcx
                imul    rax, rcx
                ret
            .one:
                mov     eax, 1
                ret
            .end:
            """;
        if (asm.skipped) for (long i = n - 1; i > 1; i--) n *= i;
        return n;
    }

    /// <summary>A function of the C library: its value is where Linux wants it, and Windows and ARM64 get theirs from the translation.</summary><param name="n">Any number.</param><returns>The number without its sign.</returns>
    private static unsafe int Absolute(int n)
    {
        var abs = (delegate* unmanaged<int, int>)Get("abs");
        asm = "mov edi, n; call abs; mov n, eax";
        return n;
    }

    /// <summary>The same as the end of the method.</summary><param name="n">Any number.</param><returns>The number without its sign.</returns>
    private static unsafe int Jump(int n)
    {
        var abs = (delegate* unmanaged<int, int>)Get("abs");
        asm = "mov edi, n; jmp abs";
        return 0;
    }

    /// <summary>Two calls. A function may change every register, so what is needed behind the first one waits on the stack, which stays a multiple of 16.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The sum of both without their signs.</returns>
    private static unsafe int Sum(int a, int b)
    {
        var abs = (delegate* unmanaged<int, int>)Get("abs");
        asm = """
            sub     rsp, 32
            mov     [rsp + 16], abs
            mov     [rsp + 8], b
            mov     edi, a
            call    abs
            mov     [rsp], eax
            mov     edi, [rsp + 8]
            mov     abs, [rsp + 16]
            call    abs
            add     eax, [rsp]
            add     rsp, 32
            ret                             ; the method ends here, so nobody wants abs back
            """;
        return 0;
    }

    /// <summary>Windows counts both kinds of values together, the others count each kind on its own.</summary><param name="x">Any number.</param><param name="n">How often it is doubled.</param><returns>The result.</returns>
    private static unsafe double Scaled(double x, int n)
    {
        var ldexp = (delegate* unmanaged<double, int, double>)Get("ldexp", mathematics: true);
        asm = "movsd xmm0, x; mov edi, n; call ldexp; movsd x, xmm0";
        return x;
    }

    /// <summary>Three of one kind.</summary><param name="a">One.</param><param name="b">Two.</param><param name="c">Three.</param><returns>The product of the first two and the third.</returns>
    private static unsafe double Fused(double a, double b, double c)
    {
        var fma = (delegate* unmanaged<double, double, double, double>)Get("fma", mathematics: true);
        asm = "movsd xmm0, a; movsd xmm1, b; movsd xmm2, c; call fma; movsd a, xmm0";
        return a;
    }

    /// <summary>A function that gives back a second result through a pointer.</summary><param name="text">Digits, and then something else.</param><returns>The number, and how many digits it had.</returns>
    private static unsafe (int, int) Number(string text)
    {
        var strtol = (delegate* unmanaged<byte*, byte**, int, int>)Get("strtol");
        byte* end = null;
        byte** where = &end;
        int number = 0;
        fixed (byte* start = Encoding.ASCII.GetBytes(text + "\0"))
        {
            asm = """
                mov     rdi, start
                mov     rsi, where
                mov     edx, 10
                call    strtol
                mov     number, eax
                """;
            return (number, (int)(end - start));
        }
    }

    /// <summary>A call in a loop of C#, where every variable of the loop has to survive.</summary><param name="n">How often.</param><returns>The sum of 1 to that.</returns>
    private static unsafe long Loop(int n)
    {
        var abs = (delegate* unmanaged<int, int>)Get("abs");
        long sum = 0;
        double check = 0;
        for (int i = 1; i <= n; i++)
        {
            int part = -i;
            asm = "mov edi, part; call abs; mov part, eax";
            sum += part;
            check += i;
        }
        return check == sum ? sum : -1;
    }

    /// <summary>A function that is called in the middle of an expression.</summary><param name="n">Any number.</param><returns>One more than the number without its sign.</returns>
    private static unsafe int Value(int n)
    {
        var abs = (delegate* unmanaged<int, int>)Get("abs");
        return 1 + (asm["mov edi, n; call abs"] ?? Math.Abs(n));
    }

    /// <summary>The same in a query, where C# has no place for a statement.</summary><param name="numbers">Any numbers.</param><returns>The numbers without their signs.</returns>
    private static unsafe IEnumerable<int> Values(int[] numbers)
    {
        nint abs = Get("abs");
        return from n in numbers select asm[$"mov edi, {n}; call {(delegate* unmanaged<int, int>)abs}"] ?? Math.Abs(n);
    }

    /// <summary>The same in an asynchronous method.</summary><param name="n">Any number.</param><returns>One more than the number without its sign.</returns>
    private static async Task<int> Later(int n)
    {
        nint abs = Get("abs");
        await Task.Yield();
        unsafe { return 1 + (asm[$"mov edi, {n}; call {(delegate* unmanaged<int, int>)abs}"] ?? Math.Abs(n)); }
    }

    /// <summary>Six values: on Windows two of them go to the stack, above the room that every function gets there.</summary><param name="text">Any text.</param><returns>The same text by way of UTF-8.</returns>
    private static unsafe string Wide(string text)
    {
        var convert = (delegate* unmanaged<uint, uint, byte*, int, char*, int, int>)NativeLibrary.GetExport(NativeLibrary.Load("kernel32"), "MultiByteToWideChar");
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        char* result = stackalloc char[64];
        int length = bytes.Length, count = 0;
        fixed (byte* p = bytes)
            asm = """
                mov     edi, 65001              ; UTF-8
                xor     esi, esi
                mov     rdx, p
                mov     ecx, length
                mov     r8, result
                mov     r9d, 64
                call    convert
                mov     count, eax
                """;
        return new string(result, 0, count);
    }
}
