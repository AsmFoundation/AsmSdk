/// <summary>Texts as values in the middle of expressions: asm["..."] ?? the same in C#.</summary>
internal static class Values
{
    /// <summary>A field whose first value is a text. It has no variables around it, so its numbers stand in the text.</summary>
    private static readonly int s_field = asm["mov eax, 40; add eax, 2"] ?? 42;

    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    /// <returns>A task that ends when the asynchronous ones have ended.</returns>
    public static async Task Run(Action<string, object?, object?> check)
    {
        int a = 40, b = 2;
        double big = 2;
        int sum = asm["lea eax, [a + b]"] ?? a + b;
        check("a value", sum, 42);
        check("it changes nothing", (Copies(5), a, b), (8, 40, 2));
        check("a field", s_field, 42);
        check("in the middle of a sum", 1 + (asm["lea eax, [a + b]"] ?? a + b) * 2, 85);
        check("holes with whole expressions", Holes([1, 2, 3]), 12);
        double root = asm["sqrtsd xmm0, big"] ?? Math.Sqrt(big);
        check("a double", root, Math.Sqrt(2));
        float half = asm["mov eax, 0x3F000000; movd xmm0, eax"] ?? 0.5f;
        check("a float", half, 0.5f);
        bool less = asm["cmp a, b\n setl al"] ?? a < b;
        check("a bool", (less, Less(1, 2)), (false, true));
        nint address = asm["mov rax, 0x123456789ABC"] ?? (nint)0;
        check("an address", address, unchecked((nint)0x123456789ABC));
        check("a byte and a character", ((byte)(asm["mov eax, 0x12345"] ?? 0), (char)(asm["mov eax, 'x'"] ?? 'x')), ((byte)0x45, 'x'));
        check("as an index and in a condition", Index([10, 20, 30], 1), 30);
        check("in a string", $"{asm["mov eax, 7"] ?? 7}", "7");
        check("in a lambda", new[] { 1, 2, 3 }.Select(n => asm["lea eax, [n + n]"] ?? n + n).Sum(), 12);
        check("in a query", string.Join(' ', from n in new[] { 1, 2, 3 } let m = n * 10 select asm["lea eax, [m + n]"] ?? m + n), "11 22 33");
        check("in an iterator", string.Join(' ', Iterator(3)), "1 4 9");
        check("in an asynchronous method", await Later(20), 42);
        check("one in the other", Nested(5), 24);
        check("behind return", Bits(0b1011), 3);
        check("one for each CPU", asm.x64["mov eax, 1"] ?? asm.arm64["mov w0, #1"] ?? 1, 1);
        check("a value with a subroutine's work in C#", Loop(1000), 500500);
        checked { check("in a checked context", (int)(asm["mov eax, -5"] ?? -5), -5); }
        check("the bits of a double", Bits(1.0), 0x3FF0000000000000);
    }

    /// <summary>The text changes its copy of a variable, and nobody notices.</summary><param name="n">5.</param><returns>8 when the variable is still 5.</returns>
    private static int Copies(int n)
    {
#pragma warning disable ASM0208 // The change is lost, and that is what this is about.
        int more = asm["add n, 3; mov eax, n"] ?? n + 3;
#pragma warning restore ASM0208
        return n == 5 ? more : -1;
    }

    /// <summary>Expressions that C# calculates in front of the text.</summary><param name="data">Some numbers.</param><returns>Their count, their sum, and that sum plus one.</returns>
    private static int Holes(int[] data) => asm[$"lea eax, [{data.Length} + {data.Sum()}]; add eax, {data.Length}"] ?? data.Length + data.Sum() + data.Length;

    /// <summary>A comparison as a bool.</summary><param name="a">One.</param><param name="b">Another.</param><returns>Whether the first is the smaller one.</returns>
    private static bool Less(int a, int b) => asm["cmp a, b\n setl al"] ?? a < b;

    /// <summary>A value as an index, in an expression that asks something about another one.</summary><param name="data">Numbers.</param><param name="i">An index.</param><returns>The number behind that index.</returns>
    private static int Index(int[] data, int i) => (asm["mov eax, i"] ?? i) == i ? data[asm["lea eax, [i + 1]"] ?? i + 1] : -1;

    /// <summary>A value that an iterator gives away.</summary><param name="n">How many.</param><returns>Squares.</returns>
    private static IEnumerable<int> Iterator(int n)
    {
        for (int i = 1; i <= n; i++) yield return asm["mov eax, i; imul eax, i"] ?? i * i;
    }

    /// <summary>A value between two awaits.</summary><param name="n">20.</param><returns>Twice that and 2.</returns>
    private static async Task<int> Later(int n)
    {
        await Task.Yield();
        int twice = asm["lea eax, [n + n]"] ?? n + n;
        await Task.Yield();
        return twice + 2;
    }

    /// <summary>A text in the hole of another one.</summary><param name="n">5.</param><returns>Twice the sum of the number and 7.</returns>
    private static int Nested(int n) => asm[$"mov eax, {asm["lea eax, [n + 7]"] ?? n + 7}; add eax, eax"] ?? 2 * (n + 7);

    /// <summary>A method that is nothing but a text.</summary><param name="n">Any number.</param><returns>How many of its bits are 1.</returns>
    private static int Bits(int n) => asm["popcnt eax, n"] ?? int.PopCount(n);

    /// <summary>The same for the bits themselves: the text puts them where a long is looked for.</summary><param name="x">Any number.</param><returns>Its bits.</returns>
    private static long Bits(double x) => asm["movq rax, x"] ?? BitConverter.DoubleToInt64Bits(x);

    /// <summary>A value in a loop.</summary><param name="n">How often.</param><returns>The sum of 1 to that.</returns>
    private static int Loop(int n)
    {
        int sum = 0;
        for (int i = 1; i <= n; i++) sum = asm["lea eax, [sum + i]"] ?? sum + i;
        return sum;
    }
}
