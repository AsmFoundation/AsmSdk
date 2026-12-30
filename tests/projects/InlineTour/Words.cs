using System.Numerics;
using System.Runtime.InteropServices;

/// <summary>Every word of the package, and which text runs where.</summary>
internal static class Words
{
    /// <summary>Which text a process runs: 3 on Windows with x64, 2 elsewhere with x64, 4 with ARM64.</summary>
    private static int Expected => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 4 : OperatingSystem.IsWindows() ? 3 : 2;

    /// <summary>Runs all checks of this file.</summary>
    /// <param name="check">Compares two values and notes the result.</param>
    public static void Run(Action<string, object?, object?> check)
    {
        check("one text for every CPU", Add(40, 2), 42);
        check("the closest text wins", Closest(), Expected);
        check("the closest value wins", ClosestValue(), Expected);
        check("the closest value wins from behind, too", asm["mov eax, 1"] ?? asm.x64["mov eax, 2"] ?? asm.arm64["mov w0, #4"] ?? asm.win_x64["mov eax, 3"] ?? 0, Expected);
        check("a word that comes again begins something new", Twice(5), 7);
        check("C# for the system that has no text", OneSystem(10), 11);
        check("the question behind a text that runs everywhere", Skipped(), false);
        check("it runs as machine code", asm.running.StartsWith("machine code", StringComparison.Ordinal), true);
        check("two texts for one checksum", Crc([1, 2, 3, 4, 5]), Plain([1, 2, 3, 4, 5]));
        check("holes instead of names", Holes(20, 1), 42);
        check("several lines with comments", Lines(6), 720);
        check("lines parted by \\n", Escapes(3, 4), 14);
        check("a text in @\"...\"", Verbatim(5), 105);

        static uint Plain(byte[] data)
        {
            uint crc = ~0u;
            foreach (byte b in data) crc = BitOperations.Crc32C(crc, b);
            return ~crc;
        }
    }

    /// <summary>The shortest program with the package.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>Their sum.</returns>
    private static int Add(int a, int b)
    {
        asm = "add a, b";
        return a;
    }

    /// <summary>Texts for everybody, for one CPU and for one system beside each other: each process runs the one that fits it best.</summary>
    /// <returns>The number of that text.</returns>
    private static int Closest()
    {
        int which = 0;
        asm = "mov which, 1";
        asm.x64 = "mov which, 2";
        asm.win_x64 = "mov which, 3";
        asm.arm64 = "mov which, #4";
        return which;
    }

    /// <summary>The same with values, where the first one that can run gives the answer.</summary><returns>The number of the text that ran.</returns>
    private static int ClosestValue() => asm.win_x64["mov eax, 3"] ?? asm.x64["mov eax, 2"] ?? asm.arm64["mov w0, #4"] ?? 0;

    /// <summary>Two texts with the same word are two pieces of work, one behind the other.</summary><param name="n">A number.</param><returns>Two more.</returns>
    private static int Twice(int n)
    {
        asm = "inc n";
        asm = "inc n";
        return n;
    }

    /// <summary>A text for Linux and macOS with x64, and C# for all others.</summary><param name="n">A number.</param><returns>One more.</returns>
    private static int OneSystem(int n)
    {
        asm.unix_x64 = "inc n";
        if (asm.skipped) n++;
        return n;
    }

    /// <summary>With a text for every CPU nothing is ever skipped.</summary><returns>The answer to the question.</returns>
    private static bool Skipped()
    {
        int n = 1;
        asm = "inc n";
        return asm.skipped && n > 0;
    }

    /// <summary>The checksum instruction, which both CPUs have under different names.</summary><param name="data">Any bytes.</param><returns>Their CRC-32C.</returns>
    private static uint Crc(byte[] data)
    {
        uint crc = ~0u;
        foreach (byte b in data)
        {
            asm.x64 = "crc32 crc, b";
            asm.arm64 = "crc32cb crc, crc, b";
            if (asm.skipped) crc = BitOperations.Crc32C(crc, b);
        }
        return ~crc;
    }

    /// <summary>Variables in holes, as in every other string of C#.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>Twice their sum.</returns>
    private static int Holes(int a, int b)
    {
        int twice = 0;
        asm = $"lea {twice}, [{a} + {b}]; add {twice}, {twice}";
        return twice;
    }

    /// <summary>A text of several lines, with comments, labels and a loop.</summary><param name="n">A small number.</param><returns>Its factorial.</returns>
    private static int Lines(int n)
    {
        int product = 1;
        asm = """
            .next:
                imul    product, n      ; n * (n - 1) * ...
                dec     n
                jnz     .next           ; until nothing is left
            """;
        return product;
    }

    /// <summary>What people bring from C, where a text is one string with \n in it.</summary><param name="a">A number.</param><param name="b">Another.</param><returns>Twice their sum.</returns>
    private static int Escapes(int a, int b)
    {
        asm = "add a, b\n\tadd a, a";
        return a;
    }

    /// <summary>An older form of C#'s strings, where a quote is written twice.</summary><param name="n">A number.</param><returns>The number and the letter d.</returns>
    private static int Verbatim(int n)
    {
        asm = @"add n, ""d""";
        return n;
    }
}
