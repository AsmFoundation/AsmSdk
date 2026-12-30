using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>Memory with a page on each side that nobody may touch: whoever reads or writes one byte outside ends the process, and .NET prints the method that did it.</summary>
/// <remarks>
/// For code that works with pointers. An array with known bytes around it shows what was written there, but never what was only read, and what lies farther away is
/// somebody else's object, which fails much later and in another test. Asked of the system itself, because .NET has no such memory. It is not given back: the tests keep theirs until the process ends.
/// </remarks>
internal sealed unsafe class Guarded
{
    /// <summary>The first byte that may be used, right behind a forbidden page.</summary>
    private readonly byte* _start;
    /// <summary>Behind the last byte that may be used, where the next forbidden page begins.</summary>
    private readonly byte* _end;

    /// <summary>Takes memory from the system.</summary>
    /// <param name="bytes">How much has to fit in; it is rounded up to whole pages.</param>
    /// <exception cref="Win32Exception">The system refuses.</exception>
    public Guarded(int bytes)
    {
        int page = Environment.SystemPageSize, room = (bytes + page - 1) / page * page;
        nuint all = (nuint)(room + 2 * page);
        bool windows = OperatingSystem.IsWindows();
        // All of it is forbidden at first. A private mapping without a file has another number on macOS.
        nint pages = windows ? VirtualAlloc(0, all, 0x3000, 1) : mmap(0, all, 0, OperatingSystem.IsMacOS() ? 0x1002 : 0x22, -1, 0);
        if (pages is 0 or -1) throw new Win32Exception();
        uint old;
        if (windows ? VirtualProtect(pages + page, (nuint)room, 4, &old) == 0 : mprotect(pages + page, (nuint)room, 3) != 0) throw new Win32Exception();
        _start = (byte*)pages + page;
        _end = _start + room;
    }

    /// <summary>Puts bytes right in front of the second forbidden page, or right behind the first one.</summary>
    /// <param name="bytes">The bytes. Those of an earlier call are gone.</param>
    /// <param name="atEnd">True to catch whoever goes too far, false to catch whoever begins too early.</param>
    /// <returns>Where they are now.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is not enough room for them.</exception>
    public byte* Put(ReadOnlySpan<byte> bytes, bool atEnd)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes.Length, _end - _start, nameof(bytes));
        byte* place = atEnd ? _end - bytes.Length : _start;
        bytes.CopyTo(new Span<byte>(place, bytes.Length));
        return place;
    }

    /// <summary>Windows: takes memory.</summary><param name="address">0: anywhere.</param><param name="size">Its size.</param><param name="type">0x3000: at once.</param><param name="protect">1: nobody may touch it.</param><returns>The address, or 0.</returns>
    [DllImport("kernel32", ExactSpelling = true, SetLastError = true)] private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protect);
    /// <summary>Windows: says what may be done with memory.</summary><param name="address">Where.</param><param name="size">How much.</param><param name="protect">4: reading and writing.</param><param name="old">Receives what was allowed before.</param><returns>0 when it is refused.</returns>
    [DllImport("kernel32", ExactSpelling = true, SetLastError = true)] private static extern int VirtualProtect(nint address, nuint size, uint protect, uint* old);
    /// <summary>Unix: takes memory.</summary><param name="address">0: anywhere.</param><param name="size">Its size.</param><param name="protect">0: nobody may touch it.</param><param name="flags">Private and without a file.</param><param name="file">-1: none.</param><param name="offset">0.</param><returns>The address, or -1.</returns>
    [DllImport("libc", ExactSpelling = true, SetLastError = true)] private static extern nint mmap(nint address, nuint size, int protect, int flags, int file, nint offset);
    /// <summary>Unix: says what may be done with memory.</summary><param name="address">Where.</param><param name="size">How much.</param><param name="protect">3: reading and writing.</param><returns>0 when it is granted.</returns>
    [DllImport("libc", ExactSpelling = true, SetLastError = true)] private static extern int mprotect(nint address, nuint size, int protect);
}
