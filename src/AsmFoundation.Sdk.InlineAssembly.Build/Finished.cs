using System.Buffers.Binary;
using AsmFoundation.Generated;

namespace AsmFoundation.Sdk.InlineAssembly.Build
{
    /// <summary>Puts texts into a program that NativeAOT has compiled and linked.</summary>
    /// <remarks>
    /// Such a program has no JIT that could be asked while it runs, but its machine code is all there, and the same compiler has
    /// written it. So the same search that the package does at run time (generated/AsmInside.cs) goes over the file once. A program may
    /// consist of several assemblies with texts; each has brought its own table and a stamp by which it is found.
    /// </remarks>
    internal static unsafe class Finished
    {
        /// <summary>Goes over a program.</summary>
        /// <remarks>Doing it again changes nothing, because the stamps say that it has been done. A program without any stamp stays as it is.</remarks>
        /// <param name="path">The program or library, for Windows or Linux.</param>
        /// <exception cref="IOException">The file cannot be read or written.</exception>
        /// <exception cref="AsmException">It is no program of a kind that is known here, or its file is cut off.</exception>
        public static void Patch(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            (bool windows, bool arm64, List<(int Start, int Length)> code) = Read(file, path);
            bool changed = false;
            for (int from = 0; file.AsSpan(from).IndexOf(AsmInside.Magic) is >= 0 and int found;)
            {
                Span<byte> stamp = file.AsSpan(from + found);
                from += found + AsmInside.Magic.Length;
                // Something that only looks like a stamp, at the very end of the file; or one that has been here before.
                if (stamp.Length < AsmInside.StampLength || Number(stamp, AsmInside.StampReady) != 0) continue;

                ulong key = BinaryPrimitives.ReadUInt64LittleEndian(stamp[AsmInside.StampKey..]);
                int count = Number(stamp, AsmInside.StampCount), table = Table(file, key, count, arm64 ? 3 : windows ? 1 : 2);
                // An assembly may have texts for other systems only.
                if (table < 0) continue;
                int placed = 0, called = 0;
                fixed (byte* start = file)
                    foreach ((int at, int length) in code)
                    {
                        (int inside, int kept) = AsmInside.Patch(start + at, start + at + length, start + table, count, arm64, windows);
                        placed += inside;
                        called += kept;
                    }
                BinaryPrimitives.WriteInt32LittleEndian(stamp[AsmInside.StampPlaced..], placed);
                BinaryPrimitives.WriteInt32LittleEndian(stamp[AsmInside.StampCalled..], called);
                BinaryPrimitives.WriteInt32LittleEndian(stamp[AsmInside.StampReady..], 1);
                Console.WriteLine($"AsmFoundation.Sdk.InlineAssembly: {Path.GetFileName(path)} has assembly inside at {placed} place{(placed == 1 ? "" : "s")}{(called > 0 ? $", and at {called} it is called" : "")}");
                changed = true;
            }
            if (changed) File.WriteAllBytes(path, file);
        }

        /// <summary>A number of a stamp or of a table's entry.</summary><param name="part">The stamp or the entry.</param><param name="at">The number's place there.</param><returns>The number.</returns>
        private static int Number(ReadOnlySpan<byte> part, int at) => BinaryPrimitives.ReadInt32LittleEndian(part[at..]);

        /// <summary>Finds an assembly's table among the data of the program.</summary>
        /// <param name="file">The program.</param>
        /// <param name="key">The key of the function that does nothing, which is the table's last entry.</param>
        /// <param name="count">The table's other entries.</param>
        /// <param name="system">The system that the table has to be for, see <see cref="AsmPiece.Spare"/>. A program that was built without optimisations holds the images of all of them.</param>
        /// <returns>Where the table begins, or -1. The function itself confirms it: its instructions are known.</returns>
        private static int Table(byte[] file, ulong key, int count, int system)
        {
            Span<byte> wanted = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(wanted, key);
            // mov x0, #0; ret. And xor eax, eax; ret.
            ReadOnlySpan<byte> nothing = system == 3 ? [0x00, 0x00, 0x80, 0xD2, 0xC0, 0x03, 0x5F, 0xD6] : [0x31, 0xC0, 0xC3];
            for (int from = 0; file.AsSpan(from).IndexOf(wanted) is >= 0 and int found; from += found + 1)
            {
                int entry = from + found - (sizeof(AsmPiece) - sizeof(ulong)), table = entry - count * sizeof(AsmPiece);
                if (table < 0 || Number(file.AsSpan(entry), 16) != system) continue;
                // Compared this way round, because any number may stand there when this is no table.
                int function = Number(file.AsSpan(entry), 0);
                if (function > entry - table && function < file.Length - table - nothing.Length && file.AsSpan(table + function, nothing.Length).SequenceEqual(nothing)) return table;
            }
            return -1;
        }

        /// <summary>Finds out what kind of program it is, and where its machine code is.</summary>
        /// <param name="file">The program.</param><param name="path">Its name, for messages.</param>
        /// <returns>Whether it is for Windows and for ARM64, and the parts of the file that are loaded as code.</returns>
        /// <exception cref="AsmException">It is neither a program for Windows nor one for Linux, or its file is cut off.</exception>
        private static (bool Windows, bool Arm64, List<(int, int)> Code) Read(byte[] file, string path)
        {
            var code = new List<(int, int)>();
            try
            {
                if (file.Length > 0x40 && file[0] == 'M' && file[1] == 'Z')
                {
                    int head = Int(0x3C), sections = head + 24 + Short(head + 20);
                    for (int i = 0; i < Short(head + 6); i++)
                        // "May be executed"; then the size and the place in the file.
                        if ((Int(sections + 40 * i + 36) & 0x20000000) != 0) Part(Int(sections + 40 * i + 20), Int(sections + 40 * i + 16));
                    return (true, Short(head + 4) == 0xAA64, code);
                }
                if (file.Length > 0x40 && file.AsSpan(0, 5).SequenceEqual("\u007fELF\u0002"u8))
                {
                    int heads = Int(0x20);
                    for (int i = 0; i < Short(0x38); i++)
                    {
                        int head = heads + i * Short(0x36);
                        // Loaded, and executable.
                        if (Int(head) == 1 && (Int(head + 4) & 1) != 0) Part(Int(head + 8), Int(head + 32));
                    }
                    return (false, Short(0x12) == 0xB7, code);
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                // Its head says more than the file has: the linker was stopped, or the disk was full.
                throw new AsmException($"{path} : error ASM0292: This program ends too early. Delete it and publish again");
            }
            throw new AsmException($"{path} : error ASM0292: Texts can be put into programs for Windows and Linux only");

            int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
            int Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at));
            // The search goes by addresses and asks nobody whether there is memory, so every part has to lie in the file.
            void Part(int at, int length) => code.Add((at, file.AsSpan(at, length).Length));
        }
    }
}
