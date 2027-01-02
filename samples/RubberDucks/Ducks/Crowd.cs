using Flotsam;

namespace Ducks;

/// <summary>Bath toys on rafts of eight: where each of them is, and how much of the wind it catches.</summary>
sealed unsafe class Crowd
{
    /// <summary>
    /// The share of the wind that a new toy catches: it goes with 1.75% of the wind's speed. With this number the tenth toy comes ashore near
    /// Sitka in Alaska in the very days in which the first ten real ones were found there (<c>shares</c>).
    /// </summary>
    public const double New = .0175;

    /// <summary>
    /// How strongly eddies that no table knows push a toy about, as a diffusivity in m²/s. It was set with real buoys of 1992 and 1993 in the
    /// North Pacific: with this number half of them were in the inner half of the crowds that started where they were.
    /// </summary>
    public const double Push = 1500;

    /// <summary>After so many days, ten months, the toys leak. They floated high "for a quarter of the first orbit", and then barely.</summary>
    const int Leaks = 300;

    /// <summary>
    /// How many days a toy lies on a beach on average before the sea takes it back. With marked plastic on a beach it was 69 to 273 days
    /// (Hinata and others, 2017), and a model of all the plastic in the sea tries 171, too (Onink and others, 2021,
    /// https://doi.org/10.1088/1748-9326/abecbd).
    /// </summary>
    const double Ashore = 171;

    /// <summary>Rafts that a core takes through six hours before it turns to the next: with 80 KB it can stay within its own cache.</summary>
    public const int Block = 512;
    /// <summary>After so many days the toys are put on new rafts, neighbours together (<see cref="Gather"/>).</summary>
    const int Month = 30;

    /// <summary>How many toys there are.</summary>
    public int Count { get; }
    /// <summary>Hours since they fell in.</summary>
    public int Hours { get; private set; }

    Raft[] rafts;
    // Toys change their seats on the rafts, and this says where each of them sits: the eight of the first raft come first.
    readonly int[] seats;
    // The tables of the six hours that come next, if they follow on those that were.
    float[] table = new float[Ocean.Size], next = new float[Ocean.Size];
    readonly float[] change = new float[Ocean.Size], stretch = Stretches();
    (Ocean? Ocean, int Hours, float Current) ready;

    /// <summary>Throws toys overboard.</summary>
    /// <param name="toys">Where each of them falls in: degrees north from -73, and east or, below zero, west.</param>
    /// <param name="share">Their share of the wind.</param>
    /// <param name="numbers">
    /// Each toy's number, or null for 0, 1, 2 and so on. Number and seed decide on its dice, so a toy goes the same way again when it goes alone.
    /// </param>
    /// <param name="seed">Another number is another crowd with other dice.</param>
    public Crowd(IReadOnlyList<(double Latitude, double Longitude)> toys, double share = New, int[]? numbers = null, int seed = 1)
    {
        Count = toys.Count;
        rafts = new Raft[(Count + 7) / 8];
        seats = [.. Enumerable.Range(0, rafts.Length * 8)];
        for (int n = 0; n < rafts.Length * 8; n++)
        {
            // The last raft may have room: doubles of the last toy fill it, and nobody asks for them.
            int toy = Math.Min(n, Count - 1);
            ref Raft raft = ref rafts[n / 8];
            raft.X[n % 8] = (float)((toys[toy].Longitude - Ocean.West + 720) % 360 * 2);
            raft.Y[n % 8] = (float)((toys[toy].Latitude - Ocean.South) * 2);
            raft.Share[n % 8] = (float)share;
            raft.Dice[n % 8] = Dice(numbers?[toy] ?? n, seed);
        }

        // Neighbouring numbers give unlike dice, and never zero, which would stay zero for ever (the finalizer of MurmurHash3).
        static uint Dice(int n, int seed)
        {
            uint h = (uint)n * 0x9E3779B9 + (uint)seed * 0x85EBCA6B;
            h = (h ^ h >> 16) * 0x85EBCA6B;
            h = (h ^ h >> 13) * 0xC2B2AE35;
            return h ^ h >> 16 | 1;
        }
    }

    /// <summary>Copies the rafts, for <see cref="Contest"/>, which moves them itself.</summary>
    /// <returns>The rafts as they are now.</returns>
    public Raft[] Copy() => [.. rafts];

    /// <summary>A toy's place.</summary>
    /// <param name="n">Which one, counted from 0.</param>
    /// <returns>Degrees north, degrees east from 0.5 to 360.5, and the hour (from 1) in which it came ashore, or 0 when it is afloat.</returns>
    public (double Latitude, double Longitude, int Ashore) this[int n]
    {
        get
        {
            int seat = seats[n];
            ref Raft raft = ref rafts[seat / 8];
            return (Ocean.South + raft.Y[seat % 8] / 2, Ocean.West + raft.X[seat % 8] / 2, raft.Ashore[seat % 8]);
        }
    }

    /// <summary>Everybody's place, in the order of their numbers.</summary>
    public IEnumerable<(double Latitude, double Longitude, int Ashore)> Toys => Enumerable.Range(0, Count).Select(n => this[n]);

    /// <summary>
    /// One day in the long life of a toy: it drifts, the tide fetches some of those on the beaches, and when ten months are over it leaks.
    /// </summary>
    /// <param name="ocean">The sea, the ice and the winds, from the moment on when the toys fell in.</param>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    public void Day(Ocean ocean, byte[] grid)
    {
        if (Hours == Leaks * 24) Leak();
        Drift(ocean, grid, 1);
        Tide();
    }

    /// <summary>Lets the crowd drift, on all cores, and whoever comes ashore stays there. Each hour is drift.asm's work; this hands it the tables.</summary>
    /// <param name="ocean">The sea, the ice and the winds, from the moment on when the toys fell in.</param>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    /// <param name="days">How long.</param>
    /// <param name="current">1 for the real currents, 0 for a sea that stands still under the wind.</param>
    public void Drift(Ocean ocean, byte[] grid, int days, float current = 1)
    {
        if (ready != (ocean, Hours, current)) ocean.Table(Hours / 6, next, current: current);
        for (int end = Hours + days * 24; Hours < end; Hours += 6)
        {
            if (Hours % (Month * 24) == 0) Gather();
            (table, next) = (next, table);
            ocean.Table(Hours / 6 + 1, next, table, change, current);
            fixed (float* t = table, d = change, s = stretch)
            fixed (byte* c = grid)
            fixed (Raft* r = rafts)
            {
                // A lambda may not use what is fixed, but it may use copies.
                var sea = new Sea { Table = t, Change = d, Stretch = s, Coast = c, Push = Kick };
                Raft* all = r;
                int hours = Hours;
                Parallel.For(0, (rafts.Length + Block - 1) / Block, block =>
                {
                    Sea now = sea;
                    for (int hour = 0; hour < 6; hour++)
                    {
                        (now.Part, now.Hour) = (hour / 6f, hours + hour + 1);
                        Flotsam.Drift.Hour(&now, all + block * Block, Math.Min(Block, rafts.Length - block * Block));
                    }
                });
            }
        }
        ready = (ocean, Hours, current);
    }

    /// <summary>
    /// Puts toys that swim side by side on the same raft. The tables of the whole sea have 14 MB, more than a core's cache, and eight toys from
    /// all over the world need eight different parts of them. Neighbours need the same one, so it has to be fetched once. Nothing else
    /// changes: every toy keeps its place, its dice and its number.
    /// </summary>
    public void Gather()
    {
        int[] places = new int[seats.Length], toys = [.. Enumerable.Range(0, seats.Length)], old = [.. seats];
        Parallel.For(0, rafts.Length, k =>
        {
            for (int n = 8 * k; n < 8 * k + 8; n++)
                places[n] = (int)rafts[old[n] / 8].Y[old[n] % 8] * Ocean.Stride + (int)rafts[old[n] / 8].X[old[n] % 8];
        });
        Array.Sort(places, toys);

        // Now toys has the order in which they take their new seats.
        var sorted = new Raft[rafts.Length];
        Parallel.For(0, rafts.Length, k =>
        {
            ref Raft to = ref sorted[k];
            for (int i = 0; i < 8; i++)
            {
                int toy = toys[8 * k + i], seat = old[toy] % 8;
                ref Raft from = ref rafts[old[toy] / 8];
                (to.X[i], to.Y[i], to.Share[i], to.Dice[i], to.Ashore[i]) = (from.X[seat], from.Y[seat], from.Share[seat], from.Dice[seat], from.Ashore[seat]);
                seats[toy] = 8 * k + i;
            }
        });
        rafts = sorted;
    }

    /// <summary>
    /// The toys leak, and from then on "their specific gravity kept them barely afloat" (Ebbesmeyer and others, 2007,
    /// https://doi.org/10.1029/2007EO010001). Nobody measured how much wind they catch after that. So each toy's dice say how much of its share is
    /// left, and there are some of every kind, from nothing to all of it.
    /// </summary>
    void Leak()
    {
        foreach (ref Raft raft in rafts.AsSpan())
            for (int i = 0; i < 8; i++) raft.Share[i] *= raft.Dice[i] / (float)uint.MaxValue;
    }

    /// <summary>
    /// The sea takes toys back from the beaches, some every day: with a mean time of T days a toy is gone after one day with a probability of
    /// 1 - exp(-1/T). It goes on where it last swam.
    /// </summary>
    void Tide()
    {
        // drift.asm goes on throwing dice for those ashore: the last throw decides.
        uint gone = (uint)((1 - Math.Exp(-1 / Ashore)) * uint.MaxValue);
        foreach (ref Raft raft in rafts.AsSpan())
            for (int i = 0; i < 8; i++)
                if (raft.Ashore[i] > 0 && raft.Dice[i] < gone) raft.Ashore[i] = 0;
    }

    /// <summary>
    /// The push's strength for the dice: half a throw is a whole number between -32,768 and 32,767, and this makes it a way in places. A
    /// diffusivity D moves things by the square root of 2 D t in the time t, and evenly thrown numbers up to a have a spread of a / √3.
    /// </summary>
    public static float Kick => (float)(Math.Sqrt(3 * 2 * Push * 3600) / Ocean.Metres / 32768);

    /// <summary>The table with which drift.asm makes the push as long in kilometres eastwards as northwards.</summary>
    /// <returns>A number for every row, taken in the middle between it and the next.</returns>
    public static float[] Stretches() => [.. Enumerable.Range(0, Ocean.Rows).Select(row => Ocean.Stretch(row + .5))];

    /// <summary>Kilometres between two places on a sphere.</summary>
    /// <param name="latitude1">The first place, in degrees.</param>
    /// <param name="longitude1">The first place, in degrees.</param>
    /// <param name="latitude2">The second place, in degrees.</param>
    /// <param name="longitude2">The second place, in degrees.</param>
    /// <returns>The distance along the surface.</returns>
    public static double Apart(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        const double r = Math.PI / 180;
        double up = Math.Sin((latitude2 - latitude1) * r / 2), across = Math.Sin((longitude2 - longitude1) * r / 2);
        return 2 * 6371 * Math.Asin(Math.Sqrt(up * up + Math.Cos(latitude1 * r) * Math.Cos(latitude2 * r) * across * across));
    }

    /// <summary>The middle of some places on a sphere: the mean of their directions from the centre of the earth.</summary>
    /// <param name="places">Degrees north and east; not none.</param>
    /// <returns>Degrees north, and east from -180 to 180. It is right across the poles and the date line, too.</returns>
    public static (double Latitude, double Longitude) Middle(IEnumerable<(double Latitude, double Longitude)> places)
    {
        double x = 0, y = 0, z = 0;
        foreach (var (latitude, longitude) in places)
        {
            double a = latitude * Math.PI / 180, b = longitude * Math.PI / 180;
            (x, y, z) = (x + Math.Cos(a) * Math.Cos(b), y + Math.Cos(a) * Math.Sin(b), z + Math.Sin(a));
        }
        return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
    }
}
