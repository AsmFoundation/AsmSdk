using System.Numerics;

namespace Dream;

/// <summary>Turns a film full of grains into a picture, and a picture into a file every computer can open.</summary>
static class Darkroom
{
    /// <summary>The palettes a dream may have; a point's colour, 0 to 255, is a place along one of them.</summary>
    static readonly string[][] Palettes =
    [
        ["7b2cff", "ff2e88", "ff8a3d", "ffe66d"], ["00c2a8", "7dffce", "fff3b0", "ff6f91"], ["1e6bff", "19d3ff", "b8fff1", "ffffff"], ["ff3d00", "ff9e00", "ffe08a", "9be7ff"],
        ["c8ff3e", "18d8a0", "0b8fff", "8f5bff"], ["ff5da2", "ffb3d1", "a0e8ff", "4aa3ff"], ["f7c873", "e8683a", "a4243b", "5b2a86"], ["3eea8c", "06a0a0", "2e5bff", "e05bff"],
    ];

    /// <summary>Looks at a film before it is developed: a cell's light is its share of the brightest cell's visits, so half of a flame is too dark to see.</summary>
    /// <param name="film">The film, with the bin at its end.</param>
    /// <returns>A grey picture, 0 to 1.</returns>
    public static Vector3[] Look(ulong[] film)
    {
        float most = film.SkipLast(1).Max(cell => (uint)(cell >> 32));
        return [.. film.SkipLast(1).Select(cell => new Vector3((uint)(cell >> 32) / most))];
    }

    /// <summary>
    /// Develops a film. The brightest cell of a flame is visited thousands of times as often as its faintest veil, so the light
    /// is the logarithm of the visits: that is what makes both visible in one picture (Draves's recipe).
    /// </summary>
    /// <param name="film">The film: visits in the high half of a cell, the sum of their colours in the low one.</param>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="number">The dream, which chooses the palette.</param>
    /// <returns>Red, green and blue of every pixel, 0 to 1 and a little over.</returns>
    public static Vector3[] Develop(ulong[] film, int width, int height, int number)
    {
        Vector3[] hues = [.. Palettes[new Random(number * 7).Next(Palettes.Length)].Select(Hex)];
        uint[] sorted = [.. film.Take(width * height).Select(cell => (uint)(cell >> 32)).Order()];
        // White is what one cell in five hundred reaches: a few very bright cells must not darken the rest.
        float white = MathF.Log(1 + sorted[^(sorted.Length / 500)]);
        Vector3 night = new(.012f, .014f, .030f);
        var picture = new Vector3[width * height];
        Parallel.For(0, picture.Length, i =>
        {
            uint visits = (uint)(film[i] >> 32);
            if (visits == 0) { picture[i] = night; return; }
            float light = MathF.Pow(MathF.Min(1.25f, MathF.Log(1 + visits) / white), 1.9f);
            float place = (uint)film[i] / (float)visits / 255 * (hues.Length - 1);
            int k = Math.Clamp((int)place, 0, hues.Length - 2);
            picture[i] = night + Vector3.Lerp(hues[k], hues[k + 1], place - k) * light * 1.05f + new Vector3(MathF.Max(0, light - .72f) * .75f);
        });
        return picture;
    }

    /// <summary>Halves a picture's width and height, each pixel the average of four: smooth edges.</summary>
    /// <param name="big">The picture.</param>
    /// <param name="width">Its width, even.</param>
    /// <param name="height">Its height, even.</param>
    /// <returns>The smaller picture.</returns>
    public static Vector3[] Halve(Vector3[] big, int width, int height)
    {
        var small = new Vector3[width / 2 * (height / 2)];
        for (int y = 0; y < height / 2; y++)
            for (int x = 0; x < width / 2; x++)
            {
                int i = 2 * y * width + 2 * x;
                Vector3 sum = default;
                foreach (int k in (ReadOnlySpan<int>)[i, i + 1, i + width, i + width + 1]) sum += Vector3.Min(big[k], Vector3.One);
                small[y * (width / 2) + x] = sum / 4;
            }
        return small;
    }

    /// <summary>A colour from its hexadecimal web notation.</summary>
    /// <param name="hex">Six digits.</param>
    /// <returns>Red, green and blue from 0 to 1.</returns>
    static Vector3 Hex(string hex) => new Vector3(Convert.ToInt32(hex[..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..], 16)) / 255;

    /// <summary>Writes a picture as a BMP file: a short header, then the pixels from the bottom row up.</summary>
    /// <param name="path">The file; replaced when it exists.</param>
    /// <param name="picture">The pixels.</param>
    /// <param name="width">The width.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public static void Save(string path, Vector3[] picture, int width)
    {
        int height = picture.Length / width, row = (width * 3 + 3) / 4 * 4;
        using var file = new BinaryWriter(new BufferedStream(File.Create(path)));
        file.Write("BM"u8); file.Write(54 + row * height); file.Write(0); file.Write(54);
        file.Write(40); file.Write(width); file.Write(height); file.Write((short)1); file.Write((short)24);
        file.Write(0); file.Write(row * height); file.Write(0); file.Write(0); file.Write(0); file.Write(0);
        for (int y = height - 1; y >= 0; y--)
        {
            for (int x = 0; x < width; x++)
            {
                Vector3 c = Vector3.Clamp(picture[y * width + x], default, Vector3.One) * 255;
                file.Write((byte)(c.Z + .5f)); file.Write((byte)(c.Y + .5f)); file.Write((byte)(c.X + .5f));
            }
            for (int pad = width * 3; pad < row; pad++) file.Write((byte)0);
        }
    }
}
