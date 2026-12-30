using System.Runtime.CompilerServices;

/// <summary>Mistakes in a text are C#'s own exceptions, on every CPU: with catch, finally, filters and variables that keep their values.</summary>
internal static class Faults
{
    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    /// <returns>A task that ends when the asynchronous ones have ended.</returns>
    public static async Task Run(Action<string, object?, object?> check)
    {
        check("a null pointer", Read([]), nameof(NullReferenceException));
        check("a good pointer", Read([7]), "7");
        int seven = 7;
        check("a division", (Divide(100, 7), Remainder(-100, 7)), (14, -2));
        check("a division by zero", Name(() => Divide(1, 0)), nameof(DivideByZeroException));
        check("a quotient that is too large", Name(() => Divide(int.MinValue, -1)), nameof(OverflowException));
        check("without a sign", (Name(() => Halves(5, 0, 0)), Name(() => Halves(5, 7, 3)), Halves(1, 0, 3)), (nameof(DivideByZeroException), nameof(OverflowException), 0x55555555u));
        check("with 64 bits", (Name(() => Wide(5, 0)), Name(() => Wide(long.MinValue, -1)), Wide(long.MinValue, 2)), (nameof(DivideByZeroException), nameof(OverflowException), long.MinValue / 2));
        check("with 128", (Name(() => Widest(7, 1, 7)), Widest(6, 0, 7)), (nameof(OverflowException), 15811494920322472813ul));
        check("with 8 and 16", (Name(() => Narrow(300, 1)), Name(() => Narrow(300, 0)), Narrow(300, 7)), (nameof(OverflowException), nameof(DivideByZeroException), 42 + 256 * 6));
        check("catch and finally in one method", (Caught(10, 5), Caught(10, 0)), ("2, finally", "zero, finally"));
        check("a filter", (Filtered(0), Filtered(1)), (-1, 100));
        check("a variable keeps its value", Kept(0), (5, 6));
        check("several results", (Both(100, 7), Name(() => Both(1, 0))), ((14, 2), nameof(DivideByZeroException)));
        check("a text that returns or goes on", (Either(10, 2), Either(-10, 2), Name(() => Either(10, 0))), (5, -1, nameof(DivideByZeroException)));
        check("a value", (asm["mov eax, 100; cdq; idiv seven"] ?? 100 / seven, Name(() => Value(1, 0))), (14, nameof(DivideByZeroException)));
        check("a value in a query", Name(() => (from n in new[] { 2, 1, 0 } select asm["mov eax, 10; cdq; idiv n"] ?? 10 / n).Sum()), nameof(DivideByZeroException));
        check("a value of floating point beside a division", (Ratio(100, 7), Name(() => Ratio(1, 0))), (14.0, nameof(DivideByZeroException)));
        check("an asynchronous method", (await Later(10, 5), await Later(10, 0)), ("2", nameof(DivideByZeroException)));
        check("floating point in an asynchronous method", (await Share(100, 8), await Share(1, 0)), (12.0, double.NaN));
        check("an asynchronous method without a result", (await Tried(5), await Tried(0)), (true, false));
        check("an iterator", Name(() => Steps(3).Sum()), nameof(DivideByZeroException));
        check("in a loop with the work of the garbage collector", Often(2000), 1000);
        check("a stack that was moved", (Moved(100, 7), Name(() => Moved(100, 0))), (14L, nameof(DivideByZeroException)));
    }

    /// <summary>The name of the exception that some work ends with.</summary><param name="work">Any work.</param><returns>The name; "nothing" without one.</returns>
    private static string Name(Action work)
    {
        try { work(); }
        catch (Exception e) { return e.GetType().Name; }
        return "nothing";
    }

    /// <summary>The same for work with a result.</summary><typeparam name="T">The result's type.</typeparam><param name="work">Any work.</param><returns>The name; "nothing" without an exception.</returns>
    private static string Name<T>(Func<T> work) => Name(() => { _ = work(); });

    /// <summary>Reads from an address that may be nobody's: that of an array without elements is null.</summary><param name="data">One number or none.</param><returns>The number, or the exception's name.</returns>
    private static unsafe string Read(int[] data)
    {
        int n = 0;
        try
        {
            fixed (int* p = data) asm = "mov n, [p]";
        }
        catch (NullReferenceException e) { return e.GetType().Name; }
        return $"{n}";
    }

    /// <summary>The usual division.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient.</returns>
    private static int Divide(int a, int b)
    {
        asm = "mov eax, a; cdq; idiv b; mov a, eax";
        return a;
    }

    /// <summary>Its other half.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The remainder.</returns>
    private static int Remainder(int a, int b)
    {
        asm = "mov eax, a; cdq; idiv b; mov eax, edx; ret";
        return 0;
    }

    /// <summary>A number of 64 bits by one of 32.</summary><param name="high">Its upper half.</param><param name="low">Its lower half.</param><param name="by">The divisor.</param><returns>The quotient.</returns>
    private static uint Halves(uint high, uint low, uint by)
    {
        asm = "mov edx, high; mov eax, low; div by; ret";
        return 0;
    }

    /// <summary>64 bits by 64.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient.</returns>
    private static long Wide(long a, long b)
    {
        asm = "mov rax, a; cqo; idiv b; ret";
        return 0;
    }

    /// <summary>128 bits by 64, which C# has no single operator for.</summary><param name="high">The upper half.</param><param name="low">The lower half.</param><param name="by">The divisor.</param><returns>The quotient.</returns>
    private static ulong Widest(ulong high, ulong low, ulong by)
    {
        asm = "mov rdx, high; mov rax, low; div by; ret";
        return 0;
    }

    /// <summary>16 bits by 8: quotient and remainder come back in one register.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient, and 256 times the remainder.</returns>
    private static int Narrow(ushort a, byte b)
    {
        asm = "mov ax, a; div b; movzx eax, ax; ret";
        return 0;
    }

    /// <summary>An exception from a text, caught in the same method.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>What has happened.</returns>
    private static string Caught(int a, int b)
    {
        string log = "";
        try
        {
            asm = "mov eax, a; cdq; idiv b; mov a, eax";
            log += a;
        }
        catch (DivideByZeroException) { log += "zero"; }
        finally { log += ", finally"; }
        return log;
    }

    /// <summary>A filter that looks at a variable of the method.</summary><param name="b">0 for the exception.</param><returns>-1 for the exception.</returns>
    private static int Filtered(int b)
    {
        int a = 100;
        try { asm = "mov eax, a; cdq; idiv b; mov a, eax"; }
        catch (ArithmeticException) when (a == 100) { a = -1; }
        return a;
    }

    /// <summary>A text that is stopped changes no variable, whatever it has done to its own copies.</summary><param name="zero">0.</param><returns>5 and 6, as before.</returns>
    private static (int, int) Kept(int zero)
    {
        int a = 5, b = 6;
        try { asm = "add a, 100; add b, 100; mov eax, a; cdq; idiv zero"; }
        catch (DivideByZeroException) { }
        return (a, b);
    }

    /// <summary>A quotient and its remainder.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>Both.</returns>
    private static (int, int) Both(int a, int b)
    {
        int rest = 0;
        asm = "mov eax, a; cdq; idiv b; mov a, eax; mov rest, edx";
        return (a, rest);
    }

    /// <summary>Returns the quotient of numbers above zero, and leaves the others to C#.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient or -1.</returns>
    private static int Either(int a, int b)
    {
        asm = """
                test    a, a
                js      .no
                mov     eax, a
                cdq
                idiv    b
                ret
            .no:
            """;
        return -1;
    }

    /// <summary>A division in an expression.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient.</returns>
    private static int Value(int a, int b) => asm["mov eax, a; cdq; idiv b"] ?? a / b;

    /// <summary>A division whose result goes back as a floating-point number.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient without what is behind the point.</returns>
    private static double Ratio(int a, int b)
    {
        double ratio = 0;
        asm = "mov eax, a; cdq; idiv b; cvtsi2sd ratio, eax";
        return ratio;
    }

    /// <summary>An exception between two awaits.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient or the exception's name.</returns>
    private static async Task<string> Later(int a, int b)
    {
        await Task.Yield();
        try
        {
            asm = "mov eax, a; cdq; idiv b; mov a, eax";
            await Task.Yield();
            return $"{a}";
        }
        catch (DivideByZeroException e) { return e.GetType().Name; }
    }

    /// <summary>The same with a result that is no integer.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient without what is behind the point, or NaN.</returns>
    private static async Task<double> Share(int a, int b)
    {
        double share = 0;
        await Task.Yield();
        try { asm = "mov eax, a; cdq; idiv b; cvtsi2sd share, eax"; }
        catch (DivideByZeroException) { share = double.NaN; }
        await Task.Yield();
        return share;
    }

    /// <summary>The same for a text that changes nothing: all it can do is stop.</summary><param name="b">A number.</param><returns>Whether something can be divided by it.</returns>
    private static async Task<bool> Tried(int b)
    {
        await Task.Yield();
        try { asm = "mov eax, 1; cdq; idiv b"; }
        catch (DivideByZeroException) { return false; }
        await Task.Yield();
        return true;
    }

    /// <summary>An exception from an iterator.</summary><param name="n">Where to begin; it goes down to 0.</param><returns>Quotients, and then the exception.</returns>
    private static IEnumerable<int> Steps(int n)
    {
        for (; n >= 0; n--)
        {
            int part = 0;
            asm = "mov eax, 100; cdq; idiv n; mov part, eax";
            yield return part;
        }
    }

    /// <summary>Exceptions while the garbage collector works and moves things: what the method holds on to must still be there.</summary>
    /// <param name="n">How often.</param><returns>How often there was one.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Often(int n)
    {
        int count = 0;
        for (int i = 0; i < n; i++)
        {
            string mine = $"{i}";
            object other = new int[16];
            int divisor = i & 1, a = i;
            try { asm = "mov eax, a; cdq; idiv divisor; mov a, eax"; }
            catch (DivideByZeroException)
            {
                if (i % 100 == 0) GC.Collect(0);
                if (mine == $"{i}" && other is int[] { Length: 16 }) count++;
            }
            if (a != i) return -1;
        }
        return count;
    }

    /// <summary>A division while the text has something on the stack.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>The quotient.</returns>
    private static long Moved(long a, long b)
    {
        asm = """
            push    a
            push    b
            mov     rax, [rsp + 8]
            cqo
            idiv    qword [rsp]
            add     rsp, 16
            mov     a, rax
            """;
        return a;
    }
}
