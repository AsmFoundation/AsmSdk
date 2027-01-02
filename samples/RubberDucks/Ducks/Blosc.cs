using System.Buffers.Binary;

namespace Ducks;

/// <summary>
/// Unpacks what the winds come in: Blosc (https://www.blosc.org), a wrapper that sorts the bytes of numbers by their weight, cuts them
/// into blocks and packs each with LZ4 (https://github.com/lz4/lz4/blob/dev/doc/lz4_Block_format.md). Only what the winds' store uses is here.
/// </summary>
static class Blosc
{
    /// <summary>Unpacks a whole piece.</summary>
    /// <param name="packed">The file, with its header of sixteen bytes.</param>
    /// <returns>The bytes that went in.</returns>
    /// <exception cref="InvalidDataException">It was packed in another way, or is damaged.</exception>
    public static byte[] Unpack(ReadOnlySpan<byte> packed)
    {
        int flags = packed[2], width = packed[3];
        int size = Int(packed, 4), block = Int(packed, 8);
        if (flags >> 5 != 1 || (flags & 1) == 0 || (flags & 6) != 0) throw new InvalidDataException("The winds used to be packed with LZ4 and sorted by bytes.");
        var output = new byte[size];
        var sorted = new byte[block];
        for (int n = 0, at = 0; at < size; n++, at += block)
        {
            int length = Math.Min(block, size - at), from = Int(packed, 16 + 4 * n);
            // A full block is packed in as many parts as a number has bytes, unless the header says no; the last, shorter one in one.
            int parts = (flags & 16) == 0 && length == block ? width : 1, part = length / parts;
            for (int p = 0; p < parts; p++)
            {
                int count = Int(packed, from);
                ReadOnlySpan<byte> source = packed.Slice(from + 4, count);
                Span<byte> target = sorted.AsSpan(p * part, part);
                if (count == part) source.CopyTo(target);               // what LZ4 could not make smaller is kept as it was
                else Lz4(source, target);
                from += 4 + count;
            }
            // First come all lowest bytes, then all second ones, and so on: put every number together again.
            int numbers = length / width;
            for (int b = 0; b < width; b++)
                for (int i = 0; i < numbers; i++) output[at + i * width + b] = sorted[b * numbers + i];
        }
        return output;
    }

    /// <summary>Unpacks one LZ4 block: runs of new bytes, and copies of what came before.</summary>
    /// <param name="source">The packed bytes.</param>
    /// <param name="target">Receives the bytes, and has to be exactly as long as they are.</param>
    /// <exception cref="InvalidDataException">The bytes end too early, or point to before the beginning.</exception>
    static void Lz4(ReadOnlySpan<byte> source, Span<byte> target)
    {
        int from = 0, to = 0;
        while (true)
        {
            int token = source[from++];
            int fresh = Length(source, ref from, token >> 4);
            source.Slice(from, fresh).CopyTo(target[to..]);
            from += fresh;
            to += fresh;
            if (from == source.Length) break;                           // the last sequence has no copy
            int back = source[from] | source[from + 1] << 8;
            from += 2;
            int again = Length(source, ref from, token & 15) + 4;
            if (back == 0 || back > to) throw new InvalidDataException("A packed piece of the winds is damaged.");
            for (int i = 0; i < again; i++, to++) target[to] = target[to - back];   // byte by byte: a copy may reach into itself
        }
        if (to != target.Length) throw new InvalidDataException("A packed piece of the winds is too short.");

        // Fifteen in the token means that more follows, a byte at a time, as long as they are 255.
        static int Length(ReadOnlySpan<byte> source, ref int from, int length)
        {
            if (length < 15) return length;
            int more;
            do length += more = source[from++]; while (more == 255);
            return length;
        }
    }

    /// <summary>A number of the header.</summary>
    /// <param name="bytes">The piece.</param>
    /// <param name="at">Where it stands.</param>
    /// <returns>The number, lowest byte first.</returns>
    static int Int(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);
}
