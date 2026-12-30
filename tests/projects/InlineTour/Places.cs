/// <summary>The places in C# where a text can stand, and the kinds of variables that it can name.</summary>
internal static class Places
{
    /// <summary>Set by a text before anything else of this class runs.</summary>
    private static readonly int s_static = Static();

    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    /// <returns>A task that ends when the asynchronous ones have ended.</returns>
    public static async Task Run(Action<string, object?, object?> check)
    {
        check("a static field's first value", s_static, 12);
        var counter = new Counter(20);
        check("a constructor", counter.Count, 21);
        counter.Count = 30;
        check("a property", counter.Count, 60);
        check("an indexer", counter[5], 65);
        check("an operator", counter + new Counter(4), 65);
        check("a method of a struct", new Pair(3, 4).Swap(), new Pair(4, 3));
        check("an extension method", 21.Doubled(), 42);
        check("a generic method", (Generic("ab", 5), Generic(1.5, 6)), (7, 8));
        check("a lambda with a variable of the method around it", Lambda(10), (16, 40));
        check("a local function in a switch", (Cases(1, 5), Cases(2, 5), Cases(3, 5)), (5, 10, 15));
        check("an if without braces, and its else", (Bare(true, 5), Bare(false, 5)), (6, -5));
        check("a loop's body without braces", Loop(10), 55);
        check("an iterator", string.Join(' ', Squares(5)), "1 4 9 16 25");
        check("an asynchronous method", await Later(20, 22), 42);
        check("an asynchronous method with several results", await Split(0x1_0000_0002), (2u, 1u));
        check("floating point in an asynchronous method", await Squared(1.5), 2.25);
        check("floating point in an iterator", string.Join(' ', Roots(65536).Select(r => (int)r)), "256 16 4 2");
        var log = new List<string>();
        check("try and finally around a ret", (Finally(log), string.Join(',', log)), (7, "finally"));
        check("a catch", Catch("no number"), -1);
        check("a checked context", Checked(5), ~5u);
        check("names that mean something to the assembler", Names(1, 2, 3, 4, 5, 6), 31);
        check("small types", Types(), "44 56 25536 4464 b True 5 8 3");
        check("a private type", Private(9), "9 High 18");
        check("out parameters", OutOf(0x1_0000_0002), (2u, 1u));
        check("ref, in and a ref local", ByReference(), (8, 100, 7));
        int[] numbers = [.. Enumerable.Range(1, 101)];
        check("a pointer that the text moves", Sum(numbers), 5151L);
        check("an index below zero", Around(numbers), 5151L);
        check("nine values at once", (Many(1, 2, 3, 4, 5, 6, 0.25, 0.5f), Many(-1, -2, -3, 255, uint.MaxValue, -6, 0.25, 0.5f)), (21.75, 4294967538.75));
        check("values that change places before the text begins", (Exchanged(100, 200, 1), Exchanged(100, 200, 0)), (107L, 208L));
        check("ret ends the method, or the method goes on", (Digits(7), Digits(1234567)), (1, 7));
        int calls = 0;
        check("a text that returns now and then", (Odd(7, ref calls), Odd(8, ref calls), calls), (7, 2004, 2));
        check("floating point", (Hypotenuse(3, 4), Half(5f)), (5.0, 2.5f));
        check("a text without a single value", Nothing(), 1);
    }

    /// <summary>What a static field begins with.</summary><returns>12.</returns>
    private static int Static()
    {
        int n = 5;
        asm = "lea n, [n + n + 2]";
        return n;
    }

    /// <summary>A class whose members are made of texts.</summary>
    private sealed class Counter
    {
        /// <summary>The count.</summary>
        private int _count;

        /// <summary>A constructor.</summary><param name="count">Stored plus one.</param>
        public Counter(int count)
        {
            asm = "inc count";
            _count = count;
        }

        /// <summary>A property: ret returns from the getter, and a hole reaches a field.</summary>
        public int Count
        {
            get
            {
                asm = $"mov eax, {_count}; ret";
                return 0;
            }
            set => asm = $"mov {_count}, {value}; add {_count}, {value}";
        }

        /// <summary>An indexer.</summary><param name="n">Any number.</param><returns>The count and the number.</returns>
        public int this[int n]
        {
            get
            {
                asm = $"mov eax, {_count}; add eax, {n}; ret";
                return 0;
            }
        }

        /// <summary>An operator.</summary><param name="a">One.</param><param name="b">The other.</param><returns>Both counts together.</returns>
        public static int operator +(Counter a, Counter b)
        {
            int x = a._count, y = b._count;
            asm = "lea eax, [x + y]; ret";
            return 0;
        }
    }

    /// <summary>A struct whose method changes its own copy.</summary><param name="First">One number.</param><param name="Second">Another.</param>
    private record struct Pair(int First, int Second)
    {
        /// <summary>Exchanges the two.</summary><returns>The changed copy.</returns>
        public Pair Swap()
        {
            int a = First, b = Second;
            asm = "xchg a, b";
            return new Pair(a, b);
        }
    }

    /// <summary>An extension method.</summary><param name="n">Any number.</param><returns>Twice as much.</returns>
    private static int Doubled(this int n)
    {
        asm = "add n, n";
        return n;
    }

    /// <summary>A method that .NET compiles once for all classes and once for each struct.</summary>
    /// <typeparam name="T">Anything.</typeparam><param name="value">Kept alive over the text.</param><param name="n">Any number.</param>
    /// <returns>Two more, when the value is still what it was.</returns>
    private static int Generic<T>(T value, int n) where T : IComparable<T>
    {
        T before = value;
        asm = "add n, 2";
        return value.CompareTo(before) == 0 ? n : -1;
    }

    /// <summary>A lambda that changes a variable of the method around it, and returns from itself with ret.</summary>
    /// <param name="start">The first value.</param><returns>The variable after three calls, and the sum of what they returned.</returns>
    private static (int, int) Lambda(int start)
    {
        int total = start;
        Func<int, int> add = step =>
        {
            asm = "add total, step; mov eax, total; ret";
            return 0;
        };
        int sum = add(1) + add(2) + add(3);
        return (total, sum);
    }

    /// <summary>A block in a switch, and one in a local function.</summary><param name="kind">Which case.</param><param name="value">Any number.</param>
    /// <returns>Once, twice or three times the number.</returns>
    private static int Cases(int kind, int value)
    {
        switch (kind)
        {
            case 2:
                asm = "add value, value";
                break;
            case 3:
                value = Triple(value);
                break;
        }
        return value;

        static int Triple(int x)
        {
            asm = "lea eax, [x + x*2]; ret";
            return 0;
        }
    }

    /// <summary>The else belongs to the if in the source, not to anything that the text becomes.</summary><param name="up">Which way.</param><param name="n">Any number.</param>
    /// <returns>One more, or ten less.</returns>
    private static int Bare(bool up, int n)
    {
        if (up) asm = "inc n";
        else n -= 10;
        return n;
    }

    /// <summary>A text as the whole body of a loop.</summary><param name="n">How many.</param><returns>The sum of 1 to that.</returns>
    private static int Loop(int n)
    {
        int sum = 0;
        for (int i = 1; i <= n; i++) asm = "add sum, i";
        return sum;
    }

    /// <summary>An iterator, whose variables C# keeps in an object.</summary><param name="n">How many.</param><returns>Squares.</returns>
    private static IEnumerable<int> Squares(int n)
    {
        for (int i = 1; i <= n; i++)
        {
            int square = i;
            asm = "imul square, i";
            yield return square;
        }
    }

    /// <summary>An asynchronous method, which goes on somewhere else behind each await.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>Their sum.</returns>
    private static async Task<int> Later(int a, int b)
    {
        await Task.Yield();
        asm = "add a, b";
        await Task.Yield();
        return a;
    }

    /// <summary>The same with more results than there are registers for them.</summary><param name="value">Any number.</param><returns>Its two halves.</returns>
    private static async Task<(uint, uint)> Split(ulong value)
    {
        uint low = 0, high = 0;
        await Task.Yield();
        asm = "mov rax, value; mov low, eax; shr rax, 32; mov high, eax";
        await Task.Yield();
        return (low, high);
    }

    /// <summary>The same with a result that is no integer.</summary><param name="x">A number.</param><returns>Its square.</returns>
    private static async Task<double> Squared(double x)
    {
        await Task.Yield();
        asm = "mulsd x, x";
        await Task.Yield();
        return x;
    }

    /// <summary>The same in an iterator, with the shorter of the two types.</summary><param name="x">A number.</param><returns>Its root, the root of that, and so on: four of them.</returns>
    private static IEnumerable<float> Roots(float x)
    {
        for (int i = 0; i < 4; i++)
        {
            asm = "sqrtss x, x";
            yield return x;
        }
    }

    /// <summary>ret leaves the method in C#'s own way, so finally runs.</summary><param name="log">Gets a line from finally.</param><returns>7.</returns>
    private static int Finally(List<string> log)
    {
        try
        {
            asm = "mov eax, 7; ret";
            return 0;
        }
        finally { log.Add("finally"); }
    }

    /// <summary>A text in a catch.</summary><param name="text">No number.</param><returns>-1.</returns>
    private static int Catch(string text)
    {
        int n = 1;
        try { return int.Parse(text); }
        catch (FormatException) { asm = "neg n"; }
        return n;
    }

    /// <summary>Overflow checks are on, and the upper half of the register is full: nothing may throw.</summary><param name="value">Any number.</param><returns>Its complement.</returns>
    private static uint Checked(uint value)
    {
        checked
        {
            asm = "not value";
            return value;
        }
    }

    /// <summary>Variables with the names of instructions, conditions and registers of the other CPU, and one that C# needs an @ for.</summary>
    /// <param name="add">1.</param><param name="b">2.</param><param name="str">3.</param><param name="loop">4.</param><param name="lo">5.</param><param name="w9">6.</param>
    /// <returns>31, when everything is what it looks like.</returns>
    private static int Names(int add, int b, int str, int loop, int lo, int w9)
    {
        int @class = 3;
        asm = """
                add     add, b
                add     str, loop
                add     add, str
                add     add, lo
                add     add, w9
            """;
        asm = """
            .again:
                inc     add
                dec     class
                jnz     .again
            """;
        return add + str + @class;
    }

    /// <summary>An enumeration with a short number behind it.</summary>
    private enum Level : ushort { Low = 4, High = 9 }

    /// <summary>A variable of every small type.</summary><returns>What the texts have made of them.</returns>
    private static string Types()
    {
        byte a = 200;
        sbyte b = -100;
        short c = 30000;
        ushort d = 60000;
        char e = 'a';
        bool f = false;
        Level g = Level.Low;
        nint h = 4;
        nuint i = 2;
        asm = "add a, 100; sub b, 100; add c, 5536";
        asm = "add d, 9999; sub d, 65535; inc e; mov f, 1";
        asm = "inc g; add h, h; inc i";
        return $"{a} {b} {(ushort)(c - 10000)} {(ushort)d} {e} {f} {(int)g} {h} {i}";
    }

    /// <summary>A type that nobody else can name, in and out.</summary><param name="n">9.</param><returns>The number, the value and twice the number.</returns>
    private static string Private(int n)
    {
        Level level = 0;
        int twice = n;
        asm = "mov eax, n; mov level, ax; add twice, n";
        return $"{n} {level} {twice}";
    }

    /// <summary>A method whose results are out parameters, with ret at the end.</summary><param name="value">Any number.</param><returns>Its two halves.</returns>
    private static (uint, uint) OutOf(ulong value)
    {
        Halves(value, out uint low, out uint high);
        return (low, high);

        static void Halves(ulong value, out uint low, out uint high)
        {
            low = high = 0;
            asm = """
                mov     rax, value
                mov     low, eax
                shr     rax, 32
                mov     high, eax
                ret
                """;
            low = 99;
        }
    }

    /// <summary>Variables that are places of other variables.</summary><returns>What is in those afterwards.</returns>
    private static (int, int, int) ByReference()
    {
        int n = 4, read = 100;
        int[] array = [5, 6, 7];
        Twice(ref n, in read);
        ref int second = ref array[1];
        asm = "inc second";
        return (n, read, array[1]);

        static void Twice(ref int n, in int read) => asm = "cmp read, 100; jne .no; add n, n; .no:";
    }

    /// <summary>A loop in assembly over pinned memory, the usual reason to write any.</summary><param name="data">Numbers.</param><returns>Their sum.</returns>
    private static unsafe long Sum(int[] data)
    {
        long total = 0;
        int left = data.Length;
        fixed (int* p = data)
            asm = """
                    jmp     .test
                .next:
                    movsxd  rax, dword [p]
                    add     total, rax
                    add     p, 4
                .test:
                    dec     left
                    jns     .next
                """;
        return left == -1 ? total : -1;
    }

    /// <summary>An int as an index, also a negative one: C# extends it, and the address uses the whole register.</summary><param name="data">An odd count of numbers.</param><returns>Their sum.</returns>
    private static unsafe long Around(int[] data)
    {
        long sum = 0;
        int n = data.Length / 2;
        fixed (int* p = &data[n])
            for (int i = -n; i <= n; i++) asm = "movsxd rax, dword [p + i*4]; add sum, rax";
        return sum;
    }

    /// <summary>More values than the calling conventions have registers for, of all lengths, some below zero.</summary>
    /// <param name="a">64 bits.</param><param name="b">32.</param><param name="c">16.</param><param name="d">8 without a sign.</param><param name="e">32 without a sign.</param><param name="f">8 with a sign.</param><param name="g">A double.</param><param name="h">A float.</param>
    /// <returns>The sum of all of them.</returns>
    private static double Many(long a, int b, short c, byte d, uint e, sbyte f, double g, float h)
    {
        double sum = 0;
        // In brackets a value is as wide as its register: C# has extended it, with its sign or without.
        asm = """
            lea     rax, [a + b]
            lea     rax, [rax + c]
            lea     rax, [rax + d]
            lea     rax, [rax + e]
            lea     rax, [rax + f]
            cvtsi2sd sum, rax
            addsd   sum, g
            cvtss2sd xmm0, h
            addsd   sum, xmm0
            """;
        return sum;
    }

    /// <summary>A text that uses nearly all registers itself: on each of its two ways the one that one of the values has come in. Only when the two values change places first there is room for both.</summary>
    /// <param name="a">One value.</param><param name="b">Another.</param><param name="which">Which one is wanted.</param><returns>The first one and 7, or the second one and 8.</returns>
    private static unsafe long Exchanged(long a, long b, long which)
    {
        long* c = stackalloc long[2] { which, 0 };
        asm.win_x64 = """
                mov     rax, 1
                mov     r9, 2
                mov     r10, 3
                mov     r11, 4
                cmp     dword [c], 0
                je      .second
                mov     rcx, 7
                add     rcx, a
                mov     [c], rcx
                jmp     .done
            .second:
                mov     rdx, 8
                add     rdx, b
                mov     [c], rdx
            .done:
                add     rax, r9
                add     rax, r10
                add     rax, r11
                mov     [c + 8], rax
            """;
        asm.unix_x64 = """
                mov     rax, 1
                mov     rcx, 0
                mov     r8, 0
                mov     r9, 2
                mov     r10, 3
                mov     r11, 4
                cmp     dword [c], 0
                je      .second
                mov     rdi, 7
                add     rdi, a
                mov     [c], rdi
                jmp     .done
            .second:
                mov     rsi, 8
                add     rsi, b
                mov     [c], rsi
            .done:
                add     rax, rcx
                add     rax, r8
                add     rax, r9
                add     rax, r10
                add     rax, r11
                mov     [c + 8], rax
            """;
        asm.arm64 = """
                mov     x3, #1; mov x4, #0; mov x5, #0; mov x6, #0; mov x7, #0; mov x8, #0
                mov     x9, #0; mov x10, #0; mov x11, #0; mov x12, #2; mov x13, #3; mov x14, #4
                ldr     w15, [c]
                cbz     w15, second
                mov     x0, #7
                add     x0, x0, a
                str     x0, [c]
                b       done
            second:
                mov     x1, #8
                add     x1, x1, b
                str     x1, [c]
            done:
                add     x3, x3, x4; add x3, x3, x5; add x3, x3, x6; add x3, x3, x7; add x3, x3, x8
                add     x3, x3, x9; add x3, x3, x10; add x3, x3, x11; add x3, x3, x12; add x3, x3, x13
                add     x3, x3, x14
                mov     x15, x3
                str     x15, [c, #8]
            """;
        return c[1] == 10 ? c[0] : -1;
    }

    /// <summary>The quick answer in assembly, everything else in the C# below.</summary><param name="n">Any number.</param><returns>Its decimal digits.</returns>
    private static int Digits(uint n)
    {
        asm = """
                mov     eax, 1
                cmp     n, 10
                jae     .more
                ret
            .more:
            """;
        int digits = 1;
        while (n >= 10) { n /= 10; digits++; }
        return digits;
    }

    /// <summary>May return and may go on, and changes variables in both cases: one that dies with the method and one that the caller sees.</summary>
    /// <param name="value">Any number.</param><param name="calls">Counts the calls.</param><returns>An odd number as it is, for an even one its half and 1000 for each call.</returns>
    private static int Odd(int value, ref int calls)
    {
        asm = """
                inc     calls
                test    value, 1
                jz      .even
                mov     eax, value
                ret
            .even:
                sar     value, 1
            """;
        return value + 1000 * calls;
    }

    /// <summary>Several floating-point numbers.</summary><param name="a">One side.</param><param name="b">The other.</param><returns>The third one.</returns>
    private static double Hypotenuse(double a, double b)
    {
        asm = "mulsd a, a; mulsd b, b; addsd a, b; sqrtsd xmm0, a; ret";
        return 0;
    }

    /// <summary>A shorter one, with a number from the text's own data.</summary><param name="x">Any number.</param><returns>Half of it.</returns>
    private static float Half(float x)
    {
        asm = """
                mulss   x, [rel .half]
                jmp     .end
            .half:  dd 0.5
            .end:
            """;
        return x;
    }

    /// <summary>A text that names nothing of C#'s.</summary><returns>1, because nothing has happened to it.</returns>
    private static int Nothing()
    {
        int one = 1;
        asm = "nop; pause; mfence";
        return one;
    }
}
