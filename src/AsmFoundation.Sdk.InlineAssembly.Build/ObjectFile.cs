using System.Buffers.Binary;
using System.Text;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Takes the machine code out of an object file of llvm-mc, so that no linker has to be brought along for it.</summary>
/// <remarks>
/// A linker would only put one section at an address of its choice. What it could add is what must not be there: an object that wants
/// something filled in later has an address in it that is right in one place in memory alone, or a name that nobody has defined.
/// </remarks>
internal static class ObjectFile
{
    /// <summary>The kinds of sections that are looked at: contents, names of symbols, places to be filled in.</summary>
    private const int Contents = 1, Names = 3, FillIn = 4;
    /// <summary>The flag of a section that a program has in its memory. Notes for debuggers have none.</summary>
    private const int Loaded = 2;

    /// <summary>Reads the code of an ELF object for ARM64.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The bytes of .text, and the places in them that want to be filled in later, each with the name that stands behind it; empty for a place in the code itself.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="AsmException">It is no such file, or a text has put something into another section, as with .data.</exception>
    public static (byte[] Code, IReadOnlyList<(int At, string Name)> Open) Read(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 0x40 || !file.AsSpan(0, 6).SequenceEqual("\u007fELF\u0002\u0001"u8)) throw new AsmException($"{path} : error ASM0298: This is no ELF object");
        int heads = Long(0x28), size = Short(0x3A), count = Short(0x3C), names = Long(heads + size * Short(0x3E) + 0x18);
        byte[] code = [];
        int text = -1;
        for (int i = 0; i < count; i++)
        {
            int head = heads + size * i;
            string name = Name(names + Int(head));
            if (name != ".text" || Int(head + 4) != Contents)
            {
                // How to unwind the stack is nothing that a text could tell .NET, and compilers write it into everything.
                if ((Long(head + 8) & Loaded) != 0 && Long(head + 0x20) > 0 && name != ".eh_frame" && Int(head + 4) != FillIn)
                    throw new AsmException($"AsmFoundation.Sdk.InlineAssembly : error ASM0217: A text for ARM64 puts something into the section {name}, and only what stands among its own lines comes along. Leave out .data and .section, and jump over the data");
                continue;
            }
            text = i;
            code = file[Long(head + 0x18)..(Long(head + 0x18) + Long(head + 0x20))];
        }
        if (text < 0) throw new AsmException($"{path} : error ASM0298: There is no code in this object");

        var open = new List<(int, string)>();
        for (int i = 0; i < count; i++)
        {
            int head = heads + size * i;
            // sh_info says which section the places are in, sh_link where the symbols are.
            if (Int(head + 4) != FillIn || Int(head + 0x2C) != text) continue;
            int symbols = heads + size * Int(head + 0x28), strings = heads + size * Int(symbols + 0x28);
            for (int at = Long(head + 0x18), end = at + Long(head + 0x20); at < end; at += 24)
            {
                int symbol = Long(symbols + 0x18) + 24 * Int(at + 12);
                // A symbol in no section is one that nobody has defined.
                open.Add((Long(at), Short(symbol + 6) == 0 && Int(strings + 4) == Names ? Name(Long(strings + 0x18) + Int(symbol)) : ""));
            }
        }
        return (code, open);

        int Long(int at) => checked((int)BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(at)));
        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
        int Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at));
        string Name(int at) => Encoding.UTF8.GetString(file.AsSpan(at)[..file.AsSpan(at).IndexOf((byte)0)]);
    }
}
