using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using AsmFoundation.Generated;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The part of the package that sits behind .NET's JIT: what it makes of machine code as the JIT writes it. The listings are in MachineCode.md.</summary>
/// <remarks>
/// A mistake here would be one of the worst kind: a program that goes on with wrong registers. So the whole method is compared, byte by byte, also where nothing may change. For both CPUs on
/// every machine, because nothing of it runs. The hook keeps what it works with in static fields, and the tests of one class never run at the same time.
/// </remarks>
public sealed partial class GivenMachineCode
{
    /// <summary>The number in front of every call of a text on x64. On ARM64 its lowest 16 bits and those above the lower half are in the two marks.</summary>
    private const ulong X64Key = 0x1AE2_6809_AF4C_A263, Arm64Key = 0x0000_145F_AF4C_A263;

    /// <summary>The key of the function that does nothing, which ends every table. Its lower half is the same.</summary>
    private const ulong Nothing = 0xD31D_CC03_AF4C_A263;

    /// <summary>One case.</summary>
    /// <param name="Text">The text's machine code.</param>
    /// <param name="Before">The method as the JIT writes it.</param>
    /// <param name="After">The method afterwards.</param>
    /// <param name="System">windows, linux or arm64.</param>
    /// <param name="Register">Where the key arrives on x64; -1 on ARM64.</param>
    /// <param name="Kind">Empty for a text that has to stand inside, "called" for one that may only be called, "stays" for one that has to keep its call although it may stand inside.</param>
    /// <param name="Room">How many instructions make room.</param>
    private sealed record Case(byte[] Text, byte[] Before, byte[] After, string System, int Register, string Kind, int Room);

    /// <summary>The cases, by their headings.</summary>
    private static readonly Dictionary<string, Case> s_cases = Sections().Matches(Resource()).ToDictionary(m => m.Groups["name"].Value, m =>
    {
        string system = m.Groups["system"].Value, before = m.Groups["before"].Value;
        bool words = system == "arm64";
        return new Case(Bytes(m.Groups["text"].Value, words), Bytes(before, words), Bytes(m.Groups["after"].Value, words), system,
            words ? -1 : int.Parse(m.Groups["register"].ValueSpan, CultureInfo.InvariantCulture), m.Groups["kind"].Value, before.Split('\n').Count(l => l.EndsWith(words ? "yield" : "sfence", StringComparison.Ordinal)));
    });

    /// <summary>Where a method and the table with its text are while the package works on them. It gets addresses, so it could reach anything.</summary>
    private static readonly Guarded s_method = new(1 << 16), s_table = new(1 << 16);

    /// <summary>The cases' names.</summary>
    public static TheoryData<string> Names => [.. s_cases.Keys];

    /// <summary>The text stands where its call was, or the call is still there, and everything else is as it was.</summary>
    /// <param name="name">A case.</param>
    [Theory]
    [MemberData(nameof(Names))]
    public void It_is_what_the_listing_says(string name)
    {
        Case one = s_cases[name];
        Assert.Equal(one.Before.Length, one.After.Length);
        (byte[] code, (int Placed, int Called) count) = Put(one, one.Before);
        Assert.Equal(Convert.ToHexString(one.After), Convert.ToHexString(code));
        Assert.Equal(one.Kind.Length == 0 ? (1, 0) : (0, 1), count);
    }

    /// <summary>
    /// A method may begin and end anywhere, and around it is somebody else's memory. Cut off in the middle, or with bytes in it that no compiler has written, it is worked on like any other,
    /// and nothing outside is read or written: <see cref="Guarded"/> would end the process.
    /// </summary>
    /// <param name="name">A case.</param>
    [Theory]
    [MemberData(nameof(Names))]
    public void It_stays_inside_of_the_method(string name)
    {
        Case one = s_cases[name];
        // An ARM64 method always has whole instructions.
        int unit = one.System == "arm64" ? 4 : 1;
        for (int at = 0; at < one.Before.Length; at += unit)
        {
            Put(one, one.Before[..at]);
            Put(one, one.Before[at..]);
        }

        // The same numbers in every run, so that a failure comes back.
        var random = new Random(one.Before.Length);
        for (int round = 0; round < 1000; round++)
        {
            byte[] odd = [.. one.Before];
            for (int changes = random.Next(1, 6); changes > 0; changes--) odd[random.Next(odd.Length)] = (byte)random.Next(256);
            Put(one, odd[..(unit * random.Next(odd.Length / unit / 2, odd.Length / unit + 1))]);
        }
    }

    /// <summary>Goes over a method, once right behind a forbidden page and once right in front of one.</summary>
    /// <param name="one">The case, for its text.</param><param name="method">The method's code.</param>
    /// <returns>The method afterwards, and how many texts stand inside and how many are called.</returns>
    private static unsafe (byte[] Code, (int Placed, int Called) Count) Put(Case one, byte[] method)
    {
        // The table has one text and the function that does nothing. The text's code stands behind it, up to a multiple of 8: also at the end of the memory the table's numbers lie as they do in a program.
        const int Entry = 32;
        int start = 2 * Entry + (-one.Text.Length & 7);
        byte[] image = [.. new byte[start], .. one.Text];
        bool arm64 = one.System == "arm64";
        Number(0, start);
        Number(4, start);
        Number(8, one.Text.Length);
        Number(12, (int)(one.Kind == "called" ? AsmTraits.None : AsmTraits.Inside));
        Number(16, one.Room);
        Number(20, one.Register);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(24), arm64 ? Arm64Key : X64Key);
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(Entry + 24), Nothing);

        (byte[] Code, (int, int) Count) first = Once(false), second = Once(true);
        Assert.Equal(first.Code, second.Code);
        Assert.Equal(first.Count, second.Count);
        return first;

        (byte[], (int, int)) Once(bool atEnd)
        {
            byte* code = s_method.Put(method, atEnd), table = s_table.Put(image, atEnd);
            (int, int) count = AsmInside.Patch(code, code + method.Length, table, 1, arm64, one.System == "windows");
            Assert.Equal(image, new ReadOnlySpan<byte>(table, image.Length));
            return (new ReadOnlySpan<byte>(code, method.Length).ToArray(), count);
        }

        void Number(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(at), value);
    }

    /// <summary>The bytes of a listing.</summary>
    /// <param name="listing">Its lines: hexadecimal digits, and words that are not read.</param><param name="words">Whether an instruction is written as one number, whose lowest byte comes first in memory.</param>
    /// <returns>The machine code.</returns>
    private static byte[] Bytes(string listing, bool words) => [.. listing.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => Convert.FromHexString(l.Split(' ')[0])).SelectMany(b => words ? b.Reverse() : b)];

    /// <summary>Reads the file with the listings.</summary><returns>Its text, with the line ends of Unix.</returns>
    private static string Resource()
    {
        using var reader = new StreamReader(typeof(GivenMachineCode).Assembly.GetManifestResourceStream("MachineCode.md")!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>A heading and its three listings.</summary><returns>The pattern.</returns>
    [GeneratedRegex(@"^## (?<name>.+)\n(?:(?!```|## ).*\n)*```text (?<system>\w+)(?: (?<register>\d+))?(?: (?<kind>\w+))?\n(?<text>(?:.+\n)+?)```\n\n```before\n(?<before>(?:.+\n)+?)```\n\n```after\n(?<after>(?:.+\n)+?)```", RegexOptions.Multiline)]
    private static partial Regex Sections();
}
