using System.Runtime.InteropServices;
using System.Text;
using AsmFoundation.Generated;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Writes the C# that every project with texts gets once: the images, how they get into executable memory, and the methods that the copies of the user's files call.</summary>
/// <remarks>
/// All of it is internal to the project. A library has its own machine code in itself and needs nothing beside it.
/// <para>
/// The order in the file matters. C#'s parser keeps the room of its longest list for the rest of a file, and clears all of it after every list, however short. So a method costs
/// it a millisecond behind a list of a million numbers, and nothing in front of it. Therefore the methods, of which every text has some, come first, then the class with some fields
/// for every text, and the machine code comes last. The other way round, 2,000 texts took the compiler half a minute.
/// </para>
/// </remarks>
internal static class ImageWriter
{
    /// <summary>Writes the file.</summary>
    /// <param name="sites">The places, with their keys and their room.</param><param name="images">Their machine code.</param>
    /// <param name="members">What the copies name for values and questions.</param>
    /// <returns>Its text.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public static string Write(IReadOnlyList<Site> sites, Images images, IReadOnlyCollection<string> members)
    {
        // Short names: they have to fit where the texts stood.
        var text = new StringBuilder(Head.Replace("/*USING*/", members.Count > 0 ? "\nglobal using static AsmFoundation.Generated.AsmValues;" : ""));
        text.Append("namespace AsmFoundation.Generated\n{\n");
        // One type for each size: the C# function's stack grows by what the text needs and by nothing else.
        foreach (int longs in sites.Where(s => !s.Held).Select(s => s.Rooms.Longs).Where(n => n > 0).Distinct().Order())
            text.Append($"    /// <summary>Where a text leaves changed variables for C#, and what it needs to find back when it is called.</summary>\n{Embedded}    internal struct AsmFrame{longs} {{ public long {string.Join(", ", Enumerable.Range(0, longs).Select(i => $"S{i}"))}; }}\n");
        foreach (int longs in sites.Where(s => s.Held).Select(s => s.Rooms.Longs).Where(n => n > 0).Distinct().Order())
            text.Append($"    /// <summary>The same for async methods and iterators. C# may make fields of their variables, but never of one of a ref struct, so its address stays right.</summary>\n{Embedded}    internal unsafe ref struct AsmHeld{longs}\n    {{\n        public long {string.Join(", ", Enumerable.Range(0, longs).Select(i => $"S{i}"))};\n"
                + "        /// <summary>The address, which C# itself takes of no variable in there.</summary>\n        public long* At { [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] get => (long*)global::System.Runtime.CompilerServices.Unsafe.AsPointer(ref S0); }\n    }\n");
        if (sites.Any(s => s.Held))
            text.Append($"    /// <summary>A text's result there, for the few instructions behind its call. A debug build makes a field of every other variable, and loading the object for that would come in between.</summary>\n{Embedded}    internal ref struct AsmOne {{ public long Value; }}\n");
        foreach (string type in sites.Where(s => s.Text.CanStop).Select(Blocks.Result).Where(r => r != "void").Distinct().Order())
            text.Append($"    /// <summary>A text's result, and what C# shall throw instead of using it: nothing, or one of the two numbers of AsmBlocks.Stopped.</summary>\n{Embedded}    internal ref struct Asm{type switch { "long" => "Long", "double" => "Double", _ => "Single" }} {{ public {type} Value, Stop; }}\n");
        text.Append($"    /// <summary>The methods that stand for the texts in C#.</summary>\n{Embedded}    internal static unsafe class AsmBlocks\n    {{\n");
        foreach (Site site in sites.Where(s => !s.Text.Block)) text.Append(Blocks.Method(site));
        foreach (Site site in sites) text.Append(Blocks.Place(site));
        text.Append(Helpers).Append("    }\n");
        if (members.Count > 0) text.Append($"    /// <summary>What stands in C# where asm[\"...\"] and asm.skipped stood.</summary>\n{Embedded}    internal static unsafe class AsmValues\n    {{\n").AppendJoin("", members).Append("    }\n");
        text.Append("}\n").Append(Image
            .Replace("/*FIELDS*/", string.Concat(sites.Select(s => $"\n        internal static readonly nint F{s.Index} = At({s.Index});")) + $"\n        /// <summary>A function that does nothing and answers 0, and its key.</summary>\n        internal static readonly nint Nothing = At({sites.Count});\n        internal const ulong Key = 0x{images.Key:X}UL;")
            .Replace("/*COUNT*/", sites.Count.ToString())
            .Replace("/*MAY*/", string.Concat(sites.Select(s => $"\n        internal static readonly bool I{s.Index} = May({s.Index});")))
            .Replace("/*STAMP*/", string.Join(',', (byte[])[.. AsmInside.Magic, .. BitConverter.GetBytes(images.Key), .. BitConverter.GetBytes(sites.Count), .. new byte[AsmInside.StampLength - AsmInside.StampReady]])));
        // At last the machine code: 64 bits to a number, because that makes an eighth of the entries that single bytes would.
        text.Append($"namespace AsmFoundation.Generated\n{{\n    /// <summary>The machine code: an image for each kind of process, and nothing for one that no text is made for.</summary>\n{Embedded}    internal static class AsmCode\n    {{\n");
        foreach ((string name, string what, byte[] image) in new[] { ("X64Windows", "x64 on Windows", images.Windows), ("X64Unix", "x64 on Linux and macOS", images.SystemV), ("Arm64", "ARM64", images.Arm64) })
            text.Append($"        /// <summary>The image for {what}.</summary>\n        internal static global::System.ReadOnlySpan<ulong> {name} => new ulong[] {{{Numbers(image)}}};\n");
        return text.Append("    }\n}\n").ToString();

        // Zeros fill the last number up. Nothing looks behind the image's own end.
        static string Numbers(byte[] image) => string.Join(',', MemoryMarshal.Cast<byte, ulong>((byte[])[.. image, .. new byte[-image.Length & 7]]).ToArray().Select(n => $"0x{n:X}"));
    }

    /// <summary>
    /// In front of every type, so that no other assembly sees it: it may have texts of its own, and InternalsVisibleTo may let it in. And it is not the user's code: no report about
    /// test coverage lists it, and no debugger steps into it.
    /// </summary>
    private const string Embedded = "    [global::Microsoft.CodeAnalysis.Embedded, global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage, global::System.Diagnostics.DebuggerNonUserCode]\n";

    /// <summary>What the copies call beside the texts themselves.</summary>
    private const string Helpers = """
                /// <summary>Lets the garbage collector stop this thread, if it is waiting to. A call of unmanaged code always looks, and nothing in C# does only that.</summary>
                /// <remarks>Inlined by force: the JIT then leaves only the look and an empty call. Where it puts its stub in between, as inside some kinds of try, the look is there all the same.</remarks>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void Poll() => ((delegate* unmanaged[SuppressGCTransition]<void>)AsmImage.Nothing)();

                /// <summary>The look behind a text: one comparison, unless the runtime waits for this thread.</summary>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void Look() { if (*AsmImage.Trap != 0) Poll(); }
                /// <summary>The same behind a text in an expression, where no statement can stand.</summary>
                /// <param name="result">What the text has answered.</param><returns>The same.</returns>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static long Look(long result) { if (*AsmImage.Trap != 0) Poll(); return result; }
                /// <summary>The same for a double.</summary><param name="result">What the text has answered.</param><returns>The same.</returns>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static double Look(double result) { if (*AsmImage.Trap != 0) Poll(); return result; }
                /// <summary>The same for a float.</summary><param name="result">What the text has answered.</param><returns>The same.</returns>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static float Look(float result) { if (*AsmImage.Trap != 0) Poll(); return result; }

                /// <summary>Does nothing with memory that nobody wants, so that C# does not call it unused.</summary>
                /// <param name="room">The address of nothing.</param>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal static void Keep(byte* room) { }

                /// <summary>Throws what x64 makes C# throw by itself, for a text on ARM64, whose divisions never stop.</summary>
                /// <param name="why">1 for a division by zero, 2 for a quotient that is too large.</param>
                /// <exception cref="global::System.DivideByZeroException">A division by zero.</exception>
                /// <exception cref="global::System.OverflowException">A quotient that is too large.</exception>
                [global::System.Diagnostics.StackTraceHidden]
                internal static void Stopped(long why) => throw (why == 1 ? new global::System.DivideByZeroException() : new global::System.OverflowException());

                /// <summary>Stops a program that would go on without the work of a text, on a CPU that no text is made for. Everywhere else the JIT makes nothing of it.</summary>
                /// <param name="any">The addresses of the machine code of all texts that do the same work: 0 when there is none.</param>
                /// <param name="where">The text's file and line.</param>
                /// <exception cref="global::System.PlatformNotSupportedException">This process has none of them.</exception>
                [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining), global::System.Diagnostics.StackTraceHidden]
                internal static void Nowhere(nint any, string where) { if (any == 0) Missing(where); }

                /// <summary>The exception for that.</summary>
                /// <param name="where">The text's file and line.</param>
                /// <exception cref="global::System.PlatformNotSupportedException">Always.</exception>
                [global::System.Diagnostics.StackTraceHidden]
                private static void Missing(string where) => throw new global::System.PlatformNotSupportedException(
                    $"The assembly in {where} cannot run in this process ({(global::System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier)}): there is x64 and ARM64 machine code, and the system has to allow it. Write the same work in C# behind the text: if (asm.skipped) ...");

        """;

    /// <summary>What stands first in the file.</summary>
    private const string Head = """
        // <auto-generated/> by AsmFoundation.Sdk.InlineAssembly: this project's assembly as machine code.
        #nullable enable
        #pragma warning disable/*USING*/
        namespace AsmFoundation
        {
            internal static partial class AsmRunning
            {
                /// <summary>The answer in a build with machine code.</summary>
                /// <param name="text">Receives it.</param>
                static partial void Tell(ref string text) => text = global::AsmFoundation.Generated.AsmImage.Description;
            }
        }

        """;

    /// <summary>The class that brings the machine code into memory, with marks where something depends on the project.</summary>
    private const string Image = """
        namespace AsmFoundation.Generated
        {
            using System.Runtime.InteropServices;

            /// <summary>Maps the image that fits this process and knows where each text is in it.</summary>
            [global::Microsoft.CodeAnalysis.Embedded, global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage, global::System.Diagnostics.DebuggerNonUserCode]
            internal static unsafe class AsmImage
            {
                /// <summary>Where the image is; 0 in a process that has none or may have none.</summary>
                private static readonly nint s_image = Map(Pick());/*FIELDS*/
                /// <summary>Whether the texts stand in the middle of .NET's own machine code. Otherwise they are called.</summary>
                internal static readonly bool Inside = AsmInside.Begin((byte*)s_image, /*COUNT*/);/*MAY*/
                /// <summary>A number that is not 0 while the runtime wants this thread to stop.</summary>
                internal static readonly int* Trap = AsmInside.Trap();
                /// <summary>Always 0, but the JIT does not know that.</summary>
                internal static int None;
                /// <summary>What the build step looks for in a program of NativeAOT, and where it notes that the texts are in their places.</summary>
                internal static global::System.ReadOnlySpan<byte> Stamp => [/*STAMP*/];
                /// <summary>The answer to asm.running.</summary>
                internal static string Description => s_image == 0 ? "C#, because there is no machine code for this process" : Inside ? "machine code inside C#'s own" : "machine code, called";

                /// <summary>Runs before any other code of this assembly: the JIT has to be asked before it compiles the first C# with a text in it.</summary>
                /// <remarks>Without a JIT (NativeAOT) nothing is in a hurry, and a program that wants no new machine code can still say so before the first text runs.</remarks>
                [global::System.Runtime.CompilerServices.ModuleInitializer]
                internal static void First()
                {
                    if (global::System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled) global::System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(AsmImage).TypeHandle);
                }

                /// <summary>The image for this process: its own CPU counts, which under emulation is not the computer's.</summary>
                /// <returns>The image; empty on every CPU that no text is made for.</returns>
                private static global::System.ReadOnlySpan<byte> Pick() => MemoryMarshal.AsBytes(RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 => global::System.OperatingSystem.IsWindows() ? AsmCode.X64Windows : AsmCode.X64Unix,
                    Architecture.Arm64 => AsmCode.Arm64,
                    _ => default,
                });

                /// <summary>Whether a text stands inside on this system.</summary>
                /// <param name="index">Its place in the table.</param><returns>False where it is called, and where there is none.</returns>
                private static bool May(int index) => Inside && (((AsmPiece*)s_image)[index].Traits & AsmTraits.Inside) != 0;

                /// <summary>The address of a text as a function.</summary>
                /// <param name="index">Its place in the table.</param><returns>The address; 0 where this system has no such text.</returns>
                private static nint At(int index)
                {
                    int offset = s_image == 0 ? 0 : ((AsmPiece*)s_image)[index].Function;
                    return offset == 0 ? 0 : s_image + offset;
                }

                /// <summary>Puts the image into memory of its own that can be run: writable first, executable after, never both.</summary>
                /// <param name="code">The image.</param><returns>Its address, or 0 when there is none, or when the operating system refuses.</returns>
                private static nint Map(global::System.ReadOnlySpan<byte> code)
                {
                    if (code.IsEmpty) return 0;
                    nuint size = (nuint)code.Length;
                    bool windows = global::System.OperatingSystem.IsWindows(), mac = global::System.OperatingSystem.IsMacOS();
                    nint pages = windows ? VirtualAlloc(0, size, 0x3000, 0x04) : mmap(0, size, 3, mac ? 0x1002 : 0x22, -1, 0);
                    if (pages is 0 or -1) return 0;
                    code.CopyTo(new global::System.Span<byte>((void*)pages, code.Length));
                    uint old;
                    if (windows ? VirtualProtect(pages, size, 0x20, &old) == 0 : mprotect(pages, size, 5) != 0) return 0;
                    // An ARM64 CPU may still have the page's old contents among its instructions. Linux takes care of that itself, Windows and macOS want to be told.
                    if (windows) FlushInstructionCache(-1, pages, size);
                    else if (mac) sys_icache_invalidate(pages, size);
                    return pages;
                }

                /// <summary>Windows: takes memory.</summary><param name="address">0: anywhere.</param><param name="size">Its size.</param><param name="type">0x3000: at once.</param><param name="protect">4: for reading and writing.</param><returns>The address, or 0.</returns>
                [DllImport("kernel32", ExactSpelling = true)] private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protect);
                /// <summary>Windows: says what may be done with memory.</summary><param name="address">Where.</param><param name="size">How much.</param><param name="protect">0x20: reading and running.</param><param name="old">Receives what was allowed before.</param><returns>0 when it is refused.</returns>
                [DllImport("kernel32", ExactSpelling = true)] private static extern int VirtualProtect(nint address, nuint size, uint protect, uint* old);
                /// <summary>Windows: makes the CPU forget old instructions.</summary><param name="process">-1: this one.</param><param name="address">Where.</param><param name="size">How much.</param><returns>0 when it has failed.</returns>
                [DllImport("kernel32", ExactSpelling = true)] private static extern int FlushInstructionCache(nint process, nint address, nuint size);
                /// <summary>Unix: takes memory.</summary><param name="address">0: anywhere.</param><param name="size">Its size.</param><param name="protect">3: for reading and writing.</param><param name="flags">Private and without a file.</param><param name="file">-1: none.</param><param name="offset">0.</param><returns>The address, or -1.</returns>
                [DllImport("libc", ExactSpelling = true)] private static extern nint mmap(nint address, nuint size, int protect, int flags, int file, nint offset);
                /// <summary>Unix: says what may be done with memory.</summary><param name="address">Where.</param><param name="size">How much.</param><param name="protect">5: reading and running.</param><returns>0 when it is granted.</returns>
                [DllImport("libc", ExactSpelling = true)] private static extern int mprotect(nint address, nuint size, int protect);
                /// <summary>macOS: makes the CPU forget old instructions.</summary><param name="address">Where.</param><param name="size">How much.</param>
                [DllImport("libc", ExactSpelling = true)] private static extern void sys_icache_invalidate(nint address, nuint size);
            }
        }

        """;
}
