namespace Dream;

/// <summary>Invents sheep, frames them, and throws away the ones that are not worth drawing. One number is one sheep, always the same.</summary>
static class Dreamer
{
    /// <summary>The rows of a dream's table, in the order flame.asm reads them; each has eight numbers, one for a face of the die.</summary>
    public enum Row { TiltXx, TiltXy, ShiftX, TiltYx, TiltYy, ShiftY, Flat, Ball, Shoe, Keep, Tone, Zoom, Left, Top }

    /// <summary>How many rows there are, the camera's three included.</summary>
    public const int Rows = 14;

    /// <summary>What a thumbnail measures, for a quick look at a dream before anybody spends time on it.</summary>
    const int Wide = 160, High = 92;

    /// <summary>
    /// How evenly the light must be spread for a dream to be kept, from 0 (all of it in one cell) to 1 (the same everywhere): the
    /// entropy of the thumbnail. Of the first hundred dreams, 28 pass; below it are scratches and dots.
    /// </summary>
    const double Least = .75;

    /// <summary>Invents two to four crooked mirrors and deals them out over the eight faces of the die.</summary>
    /// <param name="number">The dream's number; the same number is always the same dream.</param>
    /// <returns>The table: fourteen rows of eight numbers. The camera's rows are still empty.</returns>
    public static float[] Invent(int number)
    {
        var random = new Random(number);
        var dream = new float[Rows * 8];
        int mirrors = random.Next(2, 5);
        for (int face = 0; face < 8; face++)
        {
            // The first faces get mirrors of their own, the rest share them.
            int mirror = face < mirrors ? face : random.Next(mirrors);
            for (Row row = Row.TiltXx; row <= Row.ShiftY; row++)
                Set(row, random.NextSingle() * 2 - 1);
            float bent = random.NextSingle();
            int kind = random.Next(3);
            Set(Row.Flat, kind == 0 ? 1 : 1 - bent);
            Set(Row.Ball, kind == 1 ? bent : 0);
            Set(Row.Shoe, kind == 2 ? bent : 0);
            Set(Row.Keep, .5f);
            Set(Row.Tone, .5f * 255 * mirror / (mirrors - 1));

            void Set(Row row, float value)
            {
                int at = (int)row * 8;
                dream[at + face] = mirror == face ? value : dream[at + mirror];
            }
        }
        return dream;
    }

    /// <summary>Eight points at different places, each with a die of its own.</summary>
    /// <param name="seed">What the dice start from; two threads with different seeds see different parts of the same flame.</param>
    /// <returns>Eight x, eight y, eight colours and eight dice.</returns>
    public static float[] Points(int seed)
    {
        var random = new Random(seed);
        var points = new float[32];
        for (int i = 0; i < 16; i++) points[i] = random.NextSingle() * 2 - 1;
        for (int i = 16; i < 24; i++) points[i] = 127;
        // A die that starts at zero would stay at zero.
        for (int i = 24; i < 32; i++) points[i] = BitConverter.Int32BitsToSingle(random.Next(1, int.MaxValue));
        return points;
    }

    /// <summary>
    /// Points the camera at the flame and looks whether there is one. A few jumps far out must not make the rest small, so the
    /// picture's edges are where the middle 96 of 100 landings are.
    /// </summary>
    /// <param name="dream">The table; its camera is set.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <returns>What is wrong with the dream: "a scratch", "a fog", "gone" or "a line"; null when it is worth drawing.</returns>
    public static string? Frame(float[] dream, int width, int height)
    {
        // Without a film the camera has to be found from the points themselves: a plain walk of one point.
        var walk = Rivals.Walk(dream, 40_000);
        float[] xs = [.. walk.Select(p => p.X).Where(float.IsFinite).Order()], ys = [.. walk.Select(p => p.Y).Where(float.IsFinite).Order()];
        if (xs.Length < 39_000 || MathF.Max(MathF.Abs(xs[800]), MathF.Abs(xs[^800])) > 1e4f) return "gone";
        float left = xs[800], right = xs[^800], top = ys[800], bottom = ys[^800];
        if (right - left < .01f || bottom - top < .01f) return "a line";
        Aim(dream, left, right, top, bottom, Wide, High);
        var film = new ulong[Wide * High + 1];
        Rivals.Simd(dream, Points(1), film, Wide, High, 12_000);
        var visits = film.Take(Wide * High).Select(cell => (double)(cell >> 32)).Where(v => v > 0).ToArray();
        double all = visits.Sum(), even = visits.Sum(v => -v / all * Math.Log(v / all)) / Math.Log(Wide * High);
        Aim(dream, left, right, top, bottom, width, height);
        return even < Least ? "a scratch" : even > .93 ? "a fog" : null;
    }

    /// <summary>Sets the camera so that a rectangle fills 86 of 100 parts of the picture.</summary>
    /// <param name="dream">The table to change.</param>
    /// <param name="left">The rectangle.</param>
    /// <param name="right">The rectangle.</param>
    /// <param name="top">The rectangle.</param>
    /// <param name="bottom">The rectangle.</param>
    /// <param name="width">The picture's width in pixels.</param>
    /// <param name="height">The picture's height in pixels.</param>
    static void Aim(float[] dream, float left, float right, float top, float bottom, int width, int height)
    {
        float zoom = MathF.Min(width * .86f / (right - left), height * .86f / (bottom - top));
        Array.Fill(dream, zoom, (int)Row.Zoom * 8, 8);
        Array.Fill(dream, width * .5f - (left + right) / 2 * zoom, (int)Row.Left * 8, 8);
        Array.Fill(dream, height * .5f - (top + bottom) / 2 * zoom, (int)Row.Top * 8, 8);
    }
}
