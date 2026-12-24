using System.Runtime.InteropServices;

namespace Samples.Guarding;

/// <summary>The functions of ../Suspects, and one examination that works for all of them.</summary>
public static unsafe class Suspects
{
    private const byte Wanted = 7;
    private static readonly nint Library = NativeLibrary.Load("suspects", typeof(Suspects).Assembly, null);

    /// <summary>Every suspect of either architecture, the right one first.</summary>
    private static readonly string[] All =
    [
        "count_right", "count_loses_rbx", "count_loses_x19", "count_loses_xmm6", "count_loses_d8", "count_loses_rsi", "count_borrows_the_stack",
        "count_runs_backwards", "count_rounds_down", "count_forgets_vzeroupper", "count_forgets_emms", "count_reads_past_the_end", "count_trusts_the_upper_half",
    ];

    /// <summary>The suspects this platform's library holds: x64 and ARM64 have traps of their own.</summary>
    /// <returns>Their names, count_right first.</returns>
    public static IReadOnlyList<string> Here() => [.. All.Where(name => NativeLibrary.TryGetExport(Library, name, out _))];

    /// <summary>A thousand small numbers, the same on every run.</summary>
    /// <returns>The buffer that every suspect counts in.</returns>
    public static byte[] Data()
    {
        var data = new byte[1000];
        new Random(1).NextBytes(data);
        for (int i = 0; i < data.Length; i++) data[i] &= 15;
        return data;
    }

    /// <summary>The right answer, counted in C#.</summary>
    /// <param name="data">The buffer.</param>
    /// <returns>How often the wanted byte occurs in it.</returns>
    public static uint Count(ReadOnlySpan<byte> data) => (uint)MemoryExtensions.Count(data, Wanted);

    /// <summary>
    /// Checks one suspect in three ways: a call as a friendly caller makes it, one with garbage above a
    /// narrow argument, and buffers that end at a page nobody may read.
    /// </summary>
    /// <param name="name">The export.</param>
    /// <param name="data">The buffer to count in.</param>
    /// <returns>The friendly call's count, and a sentence for each rule the function broke in any of the three.</returns>
    /// <exception cref="EntryPointNotFoundException">This platform's library has no such function.</exception>
    public static (uint Plain, IReadOnlyList<string> Broken) Examine(string name, byte[] data)
    {
        nint function = NativeLibrary.GetExport(Library, name);
        uint expected = Count(data);
        fixed (byte* p = data)
        {
            (ulong plain, IReadOnlyList<string> broken) = AbiGuard.Call(function, (ulong)p, (ulong)data.Length, Wanted);
            var found = new List<string>(broken);

            // The byte is eight bits of a register. What a caller leaves in the other 56 is its own business.
            // Apple's ARM64 convention is the exception: there the caller fills 32 of them.
            ulong garbage = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0xBADBADBA_00000000 : 0xBADBADBA_BADBAD00;
            uint hostile = (uint)AbiGuard.Call(function, (ulong)p, (ulong)data.Length, garbage | Wanted).Result;
            if (hostile != expected) found.Add($"counted {hostile}, not {expected}, once there was garbage above its 8-bit argument");
            if (AbiGuard.ReadsPastTheEnd("suspects", name, Wanted)) found.Add("it read past the end of the buffer, into a page that ends the process");
            return ((uint)plain, found);
        }
    }
}
