using System.Buffers.Binary;
using System.Runtime.InteropServices;

// Runs every text of Texts.cs from several starting states and prints one line for each: its number and a checksum of all that it has left behind.
//   InlineCorpus            all of them; the end-to-end suite compares the lines with results.txt
//   InlineCorpus 17         text 17 alone, state by state, with all registers: for a look at one that differs
int only = args is [var number] ? int.Parse(number) : -1;
// Where the texts are only called, .NET makes no exception of a division that the CPU stops, and the process ends.
bool inside = asm.running.Contains("inside");
unsafe
{
    // The texts want their memory at a multiple of 16, and find out nothing about where it is.
    byte* memory = (byte*)NativeMemory.AlignedAlloc(State.Size, 64);
    var bytes = new Span<byte>(memory, State.Size);
    for (int i = 0; i < Texts.All.Length; i++)
    {
        if (only >= 0 && i != only) continue;
        Case one = Texts.All[i];
        if (one.Stops && !inside)
        {
            Console.WriteLine($"{i} stops");
            continue;
        }
        ulong sum = State.Seed;
        bool stopped = false;
        for (int k = 0; k < State.PerText; k++)
        {
            State.Fill(memory, i, k, one.Reals);
            string end = "";
            try { one.Text(memory); }
            // On x64 the CPU stops the division, on ARM64 the translation asks first. In C# both are the same.
            catch (ArithmeticException e)
            {
                end = e.GetType().Name;
                stopped = true;
            }
            if (one.Reals) State.Settle(bytes);
            sum = State.Sum(bytes, end, sum);
            if (only >= 0) Console.WriteLine($"state {k} {end}\n{State.Describe(bytes)}");
        }
        Console.WriteLine($"{i} {sum:X16}{(stopped ? " stops" : "")}{(stopped == one.Stops ? "" : ", and Texts.All says something else")}");
    }
    NativeMemory.AlignedFree(memory);
}
// The package counts the places in .NET's code where it has put a text, and those that it could not make sense of, where the text is called.
Console.WriteLine($"running: {asm.running}, {AsmFoundation.Generated.AsmInside.Done.Called} of them called");

/// <summary>The memory of a text: its registers, its C# values, and the part that it reads and writes. The same bytes on every machine.</summary>
internal static unsafe class State
{
    /// <summary>The places of the vector registers, of the C# values and of the text's memory, and the size of everything together. The 16 integer registers come first.</summary>
    public const int Vectors = 128, Values = 384, Memory = 576, Size = 4672;
    /// <summary>How many states each text begins from.</summary>
    public const int PerText = 12;
    /// <summary>What a checksum begins with.</summary>
    public const ulong Seed = 0xCBF29CE484222325;

    /// <summary>Numbers that are at the edge of something.</summary>
    private static readonly ulong[] s_odd =
    [
        0, 1, 2, 3, 7, 8, 15, 16, 31, 32, 63, 64, 127, 128, 255, 256, 0x7FFF, 0x8000, 0xFFFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0x100000000, 0x7FFFFFFFFFFFFFFF, 0x8000000000000000,
        0xFFFFFFFFFFFFFFFF, 0xFFFFFFFFFFFFFFFE, 0xFFFFFFFF80000000, 0xFFFFFFFFFFFFFF80, 0xAAAAAAAAAAAAAAAA, 0x5555555555555555, 0x0123456789ABCDEF,
    ];
    /// <summary>The same for floating point. None of them, and no half of one, is a NaN: the two CPUs give those different bits.</summary>
    private static readonly double[] s_reals =
    [
        0, -0.0, 1, -1, 0.5, -0.5, 1.5, 2.5, -2.5, 3.14159, 1e10, -1e10, 1e20, -1e20, 1e300, 1e-300, 2147483648, -2147483648, 2147483647.5, 9.2233720368547758e18, -9.2233720368547758e18, 4294967296, 0.1, 123.456,
    ];

    /// <summary>The generator's state. It is written out here because .NET may change its own one, and then no result would fit any more.</summary>
    private static ulong s_random;

    /// <summary>The next random number: SplitMix64, which is known for being short and good enough.</summary><returns>Any 64 bits.</returns>
    private static ulong Next()
    {
        ulong z = s_random += 0x9E3779B97F4A7C15;
        z = (z ^ z >> 30) * 0xBF58476D1CE4E5B9;
        z = (z ^ z >> 27) * 0x94D049BB133111EB;
        return z ^ z >> 31;
    }

    /// <summary>A random number below another one.</summary><param name="end">At least 1.</param><returns>0 to one less than that.</returns>
    private static int Next(int end) => (int)(Next() % (uint)end);

    /// <summary>An integer that is more often at an edge than chance would have it.</summary><returns>Any 64 bits.</returns>
    private static ulong Odd() => Next(3) switch { 0 => s_odd[Next(s_odd.Length)], 1 => Next(), _ => (ulong)(Next(600) - 300L) };

    /// <summary>A floating-point number of the same kind.</summary>
    /// <returns>One from the list, or a random one that every CPU calculates in the same way: an integer times a power of two.</returns>
    private static double Real() => Next(3) == 0 ? (long)(Next() >> 24) * Math.ScaleB(Next(2) == 0 ? 1 : -1, Next(40) - 50) : s_reals[Next(s_reals.Length)];

    /// <summary>Puts a text's starting state into its memory.</summary>
    /// <param name="p">The memory.</param><param name="text">The text's number.</param><param name="state">The state's number.</param>
    /// <param name="reals">Whether the text calculates with floating-point numbers, so that the vectors and the memory shall hold some.</param>
    public static void Fill(byte* p, int text, int state, bool reals)
    {
        s_random = (ulong)text * 1000 + (ulong)state;
        for (int i = 0; i < 16; i++) *(ulong*)(p + 8 * i) = Odd();
        // r11 counts something in addresses and has to stay small.
        *(long*)(p + 8 * 11) = Next(33) - 16;
        for (int at = Vectors; at < Size; at += 8)
        {
            if (at is >= Values and < Memory) *(ulong*)(p + at) = 0;
            else if (!reals) *(ulong*)(p + at) = Odd();
            else if (Next(2) == 0) *(double*)(p + at) = Real();
            else (*(float*)(p + at), *(float*)(p + at + 4)) = ((float)Real(), (float)Real());
        }
        // One place for each C# value: byte, sbyte, short, ushort, int, uint, long, ulong, float, double; then a pointer and an index.
        for (int i = 0; i < 8; i++) *(ulong*)(p + Values + 8 * i) = Odd();
        *(float*)(p + Values + 64) = (float)Real();
        *(double*)(p + Values + 72) = Real();
        *(int*)(p + Values + 88) = Next(33) - 16;
    }

    /// <summary>Gives every NaN the same bits. Their sign and their lower bits differ between the CPUs, in C# itself as well.</summary>
    /// <remarks>The upper half of a double that is a NaN is one as a float, too, so floats are enough to look for.</remarks>
    /// <param name="bytes">The memory behind a text.</param>
    public static void Settle(Span<byte> bytes)
    {
        foreach (ref float number in MemoryMarshal.Cast<byte, float>(bytes)) if (float.IsNaN(number)) number = BitConverter.UInt32BitsToSingle(0x7FC00000);
    }

    /// <summary>Goes on with a checksum (FNV-1a).</summary>
    /// <param name="bytes">What a text has left.</param><param name="end">The exception that ended it; empty for none.</param><param name="sum">The checksum so far.</param>
    /// <returns>The new one.</returns>
    public static ulong Sum(ReadOnlySpan<byte> bytes, string end, ulong sum)
    {
        for (int at = 0; at < bytes.Length; at += 8) sum = (sum ^ BinaryPrimitives.ReadUInt64LittleEndian(bytes[at..])) * 0x100000001B3;
        foreach (char letter in end) sum = (sum ^ letter) * 0x100000001B3;
        return sum;
    }

    /// <summary>All of a state in numbers of 64 bits, for whoever looks for a difference.</summary>
    /// <param name="bytes">The memory behind a text.</param><returns>Several lines.</returns>
    public static string Describe(ReadOnlySpan<byte> bytes)
    {
        var lines = new List<string>();
        for (int at = 0; at < Size; at += 32) lines.Add($"  {at,4}: {Hex(bytes, at)}");
        return string.Join('\n', lines);

        static string Hex(ReadOnlySpan<byte> bytes, int at) => $"{BinaryPrimitives.ReadUInt64LittleEndian(bytes[at..]):X16} {BinaryPrimitives.ReadUInt64LittleEndian(bytes[(at + 8)..]):X16} {BinaryPrimitives.ReadUInt64LittleEndian(bytes[(at + 16)..]):X16} {BinaryPrimitives.ReadUInt64LittleEndian(bytes[(at + 24)..]):X16}";
    }
}
