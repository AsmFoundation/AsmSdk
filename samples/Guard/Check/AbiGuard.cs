using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Samples.Guarding;

/// <summary>
/// Calls native functions the way the strictest caller would and names every rule of the calling
/// convention they broke. Use it in a unit test, beside the one that checks the result:
/// <c>Assert.Empty(AbiGuard.Call(function, a, b).Broken)</c>.
/// </summary>
/// <remarks>
/// The call itself is guard_call, in assembly (../Guard): C# cannot say what a register holds. What
/// counts as broken differs between Windows and the rest on x64, and between x64 and ARM64, so a
/// function has to be checked on each platform it is built for.
/// </remarks>
public static unsafe class AbiGuard
{
    private static readonly Lock OneAtATime = new();
    private static readonly bool Arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>The general registers in the report's order: guard.asm's for x64, guard.s's for ARM64.</summary>
    private static readonly string[] Registers = Arm
        ? ["x19", "x20", "x21", "x22", "x23", "x24", "x25", "x26", "x27", "x28", "x29"]
        : ["rbx", "rbp", "rdi", "rsi", "r12", "r13", "r14", "r15"];

    /// <summary>Calls a function and compares everything it had to leave alone with what it was.</summary>
    /// <param name="function">Its address, from <see cref="NativeLibrary.GetExport"/> or a function pointer.</param>
    /// <param name="arguments">
    /// Up to six integers or pointers. For one that is narrower than 64 bits, put garbage in the bits
    /// above it, as a caller may: 0xBADBAD00_00000007 for the 32-bit number 7. On Apple silicon the
    /// caller extends 8 and 16 bits to 32, so there the garbage starts above those.
    /// </param>
    /// <returns>The result as 64 bits, and a sentence for each broken rule; none when it kept them all.</returns>
    /// <exception cref="ArgumentException">More than six arguments.</exception>
    /// <exception cref="PlatformNotSupportedException">The process is neither x64 nor ARM64.</exception>
    /// <remarks>
    /// Calls from several threads wait for each other. A function that destroys its own return address
    /// or writes to random memory still ends the process: this checks the contract, it is no sandbox.
    /// </remarks>
    public static (ulong Result, IReadOnlyList<string> Broken) Call(nint function, params ReadOnlySpan<ulong> arguments)
    {
        if (arguments.Length > 6) throw new ArgumentException("the guard passes up to six arguments", nameof(arguments));
        if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64)) throw new PlatformNotSupportedException();
        ulong* values = stackalloc ulong[6];
        arguments.CopyTo(new Span<ulong>(values, 6));
        Guard.GuardReport report = default;
        lock (OneAtATime)
        {
            Guard.Guard.GuardCall((void*)function, values, &report);
        }

        ulong bits = report.Broken;
        var broken = new List<string>();
        for (int i = 0; i < Registers.Length; i++)
        {
            if (Bit(i)) broken.Add($"{Registers[i]} came back changed: 0x{report.Before[i]:X} went in, 0x{report.After[i]:X} came out");
        }

        for (int i = 0; i < 10; i++)
        {
            if (Bit(12 + i)) broken.Add($"{(Arm ? $"d{8 + i}" : $"xmm{6 + i}")} came back changed");
        }

        if (Bit(22)) broken.Add($"{(Arm ? "FPCR" : "MXCSR")} went from 0x{report.ControlBefore:X} to 0x{report.ControlAfter:X}: floats round differently from here on");
        if (Bit(23)) broken.Add("the direction flag is set: string instructions run backwards from here on");
        if (Bit(24)) broken.Add("the upper halves of the ymm registers are still in use: vzeroupper is missing");
        if (Bit(25)) broken.Add("the x87 registers are still in use: emms is missing");
        if (Bit(26)) broken.Add("it wrote to its caller's stack, above its return address");
        return (report.Result, broken);

        bool Bit(int number) => (bits >> number & 1) != 0;
    }

    /// <summary>
    /// Finds out whether a function reads past the end of its data, by giving it buffers of 0 to 64
    /// bytes that end where the next page cannot be read.
    /// </summary>
    /// <param name="library">The library's name, as for <see cref="NativeLibrary.Load(string)"/>.</param>
    /// <param name="function">An export whose first argument is the data and whose second is its length in bytes.</param>
    /// <param name="more">Its other arguments, up to four.</param>
    /// <returns>True when it touched the forbidden page.</returns>
    /// <remarks>
    /// The calls happen in a process of their own, because .NET ends the process when native code reads
    /// memory it must not. That is also how such a function ends a service in production: rarely, when
    /// an allocation happens to sit at the end of a page.
    /// </remarks>
    public static bool ReadsPastTheEnd(string library, string function, params ReadOnlySpan<ulong> more)
    {
        // This assembly's Main does the probing, and the running program's deps.json tells it where that
        // program's native libraries are: in a test project, the ones under test.
        string dependencies = Path.ChangeExtension(Assembly.GetEntryAssembly()!.Location, ".deps.json");
        string[] arguments = ["exec", "--depsfile", dependencies, typeof(AbiGuard).Assembly.Location, Probe, library, function, .. more.ToArray().Select(v => v.ToString())];
        var start = new ProcessStartInfo("dotnet", arguments) { RedirectStandardError = true, RedirectStandardOutput = true };
        using Process probe = Process.Start(start)!;
        probe.StandardError.ReadToEndAsync();                    // .NET's report of the crash, which is the answer here
        probe.StandardOutput.ReadToEnd();
        probe.WaitForExit();
        return probe.ExitCode != 0;
    }

    /// <summary>The argument that makes this program the process <see cref="ReadsPastTheEnd"/> starts.</summary>
    internal const string Probe = "--probe";

    /// <summary>What that process does: call the function at the edge of a page, or die trying.</summary>
    /// <param name="library">The library's name.</param>
    /// <param name="function">The export.</param>
    /// <param name="more">The arguments after the data and its length.</param>
    /// <remarks>
    /// Through the guard, so that a register the function loses does not end the process too and
    /// look like a bad read.
    /// </remarks>
    internal static void RunProbe(string library, string function, ReadOnlySpan<ulong> more)
    {
        nint address = NativeLibrary.GetExport(NativeLibrary.Load(library, typeof(AbiGuard).Assembly, null), function);
        nuint page = (nuint)Environment.SystemPageSize;
        byte* data = (byte*)NativeMemory.AlignedAlloc(2 * page, page);
        new Span<byte>(data, (int)page).Fill(1);
        bool done = OperatingSystem.IsWindows() ? VirtualProtect(data + page, page, 1, out _) != 0 : MemoryProtect(data + page, page, 0) == 0;
        if (!done) throw new InvalidOperationException("the page after the data could not be closed");
        for (uint length = 0; length <= 64; length++)
        {
            Call(address, [(ulong)(data + page - length), length, .. more]);
        }
    }

    /// <summary>Windows: changes what may be done with whole pages. 1 is PAGE_NOACCESS.</summary>
    [DllImport("kernel32", ExactSpelling = true)]
    private static extern int VirtualProtect(void* address, nuint size, uint protection, out uint old);

    /// <summary>Linux and macOS: the same. 0 is PROT_NONE.</summary>
    [DllImport("libc", EntryPoint = "mprotect", ExactSpelling = true)]
    private static extern int MemoryProtect(void* address, nuint size, int protection);
}
