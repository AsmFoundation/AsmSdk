using System.Diagnostics;
using System.Runtime.InteropServices;
using Flotsam;

namespace Ducks;

/// <summary>Holds the three versions of an hour against each other: first whether they agree, then how long they take.</summary>
static unsafe class Contest
{
    /// <summary>
    /// Lets the same crowds drift in all three versions, and compares every toy's place, dice and landing, bit for bit. The sea and its
    /// coast are made up: wild currents, stronger winds, islands everywhere. So nothing has to be fetched, and every path is taken.
    /// </summary>
    /// <exception cref="InvalidOperationException">Two versions disagree; the message says where.</exception>
    public static void Check()
    {
        const int days = 100;
        var random = new Random(1);
        var coast = new byte[Coast.Columns * Coast.Rows + 3];
        for (int row = 0; row < Coast.Rows; row++)
            for (int column = 0; column < Coast.Columns; column++)
                coast[row * Coast.Columns + column] = (byte)(row < 10 || random.Next(4000) == 0 ? 1 : 0);
        Raft[][] crowds = [Scattered(), Scattered(), Scattered()];
        float[] table, next = Storm(), change = new float[Ocean.Size], stretch = Crowd.Stretches();
        long compared = 0;
        for (int k = 0; k < days * 4; k++)
        {
            (table, next) = (next, Storm());
            for (int i = 0; i < change.Length; i++) change[i] = next[i] - table[i];
            fixed (float* t = table, d = change, s = stretch)
            fixed (byte* c = coast)
            fixed (Raft* loop = crowds[0], simd = crowds[1], asm = crowds[2])
                for (int hour = 0; hour < 6; hour++)
                {
                    var now = new Sea { Table = t, Change = d, Stretch = s, Coast = c, Part = hour / 6f, Push = Crowd.Kick, Hour = k * 6 + hour + 1 };
                    Rivals.Loop(&now, loop, crowds[0].Length);
                    Rivals.Simd(&now, simd, crowds[1].Length);
                    Flotsam.Drift.Hour(&now, asm, crowds[2].Length);
                }
            for (int version = 1; version < 3; version++)
            {
                ReadOnlySpan<uint> one = MemoryMarshal.Cast<Raft, uint>(crowds[0]), other = MemoryMarshal.Cast<Raft, uint>(crowds[version]);
                int at = one.CommonPrefixLength(other);
                if (at < one.Length) throw new InvalidOperationException($"day {k / 4.0}: number {at % 40} of raft {at / 40} is {one[at]:x8} in the loop and {other[at]:x8} in {(version == 1 ? "C# with SIMD" : "assembly")}");
                compared += one.Length;
            }
        }
        int landed = crowds[0].Sum(raft => { int n = 0; for (int i = 0; i < 8; i++) n += raft.Ashore[i] > 0 ? 1 : 0; return n; });
        Console.WriteLine($"equal: 3 versions, {crowds[0].Length * 8:N0} toys for {days} days, {compared:N0} numbers; {landed:N0} toys came ashore");

        // Currents of up to 1 and winds of up to 30 metres a second, without any order.
        float[] Storm() => [.. Enumerable.Range(0, Ocean.Size).Select(n => (random.NextSingle() - .5f) * (n % 4 < 2 ? .13f : 3.9f))];

        // Toys all over the map, with shares from none of the wind to more than a sail would take.
        static Raft[] Scattered()
        {
            var random = new Random(2);
            var rafts = new Raft[1000];
            for (int n = 0; n < rafts.Length * 8; n++)
            {
                ref Raft raft = ref rafts[n / 8];
                raft.X[n % 8] = random.NextSingle() * Ocean.Columns;
                raft.Y[n % 8] = 2.5f + random.NextSingle() * (Ocean.Rows - 4);
                raft.Share[n % 8] = random.NextSingle() * .06f;
                raft.Dice[n % 8] = (uint)random.Next() | 1;
            }
            return rafts;
        }
    }

    /// <summary>
    /// Times the versions in turns on the same five days of a million toys over all seas, and prints one line a round, in nanoseconds of a core
    /// for a toy and an hour: first with the toys as they fell in, then with neighbours on the same raft.
    /// </summary>
    /// <param name="ocean">The sea and the winds of five days or more.</param>
    /// <param name="coast">The cells of <see cref="Coast.Grid"/>.</param>
    /// <param name="cores">Threads; each takes its part of the toys.</param>
    /// <param name="rounds">Rounds after the warm-up.</param>
    public static void Race(Ocean ocean, byte[] coast, int cores, int rounds)
    {
        const int days = 5, toys = 1_000_000;
        // All tables are made before the clock starts: making them is C#'s work in every version.
        float[][] tables = [.. Enumerable.Range(0, days * 4 + 1).Select(k => { var table = new float[Ocean.Size]; ocean.Table(k, table); return table; })];
        float[][] changes = [.. Enumerable.Range(0, days * 4).Select(k => tables[k].Zip(tables[k + 1], (now, then) => then - now).ToArray())];
        float[] stretch = Crowd.Stretches();
        string[] names = ["loop", "simd", "asm"];
        var crowd = new Crowd(Oceans.Evenly(toys, coast));
        Raft[] fallen = crowd.Copy();
        crowd.Gather();
        Raft[][] orders = [fallen, crowd.Copy()];
        // .NET compiles a method again once it has been called often, and only then knows how it is used: three batches of calls, each with
        // a pause for the compiler's own thread, so that the C# versions are timed at their best.
        for (int batch = 0; batch < 3; batch++, Thread.Sleep(700))
            foreach (string name in names) Run(name, [[.. fallen[..Crowd.Block]]]);

        Console.WriteLine($"{toys:N0} toys for {days} days, {cores} core(s); nanoseconds of a core for a toy and an hour");
        Console.WriteLine($"round,{string.Join(",", names)},{string.Join(",", names.Select(name => name + " together"))}");
        for (int round = 0; round <= rounds; round++)
        {
            var nanoseconds = new double[names.Length * 2];
            for (int turn = 0; turn < nanoseconds.Length; turn++)
            {
                int which = (turn + round) % nanoseconds.Length;            // who goes first changes from round to round
                Raft[] order = orders[which / names.Length];
                Raft[][] shares = [.. Enumerable.Range(0, cores).Select(core => order[(order.Length * core / cores)..(order.Length * (core + 1) / cores)])];
                long start = Stopwatch.GetTimestamp();
                Run(names[which % names.Length], shares);
                nanoseconds[which] = Stopwatch.GetElapsedTime(start).TotalNanoseconds * cores / (toys * 24.0 * days);
            }
            if (round > 0) Console.WriteLine($"{round},{string.Join(",", nanoseconds.Select(n => n.ToString("F3")))}");
        }

        void Run(string version, Raft[][] shares)
        {
            Thread[] threads = [.. shares.Select(rafts => new Thread(() =>
            {
                fixed (float* s = stretch)
                fixed (byte* c = coast)
                fixed (Raft* r = rafts)
                    for (int k = 0; k < days * 4; k++)
                        fixed (float* t = tables[k], d = changes[k])
                            for (int block = 0; block < rafts.Length; block += Crowd.Block)
                                for (int hour = 0; hour < 6; hour++)
                                {
                                    var now = new Sea { Table = t, Change = d, Stretch = s, Coast = c, Part = hour / 6f, Push = Crowd.Kick, Hour = k * 6 + hour + 1 };
                                    int count = Math.Min(Crowd.Block, rafts.Length - block);
                                    switch (version)
                                    {
                                        case "loop": Rivals.Loop(&now, r + block, count); break;
                                        case "simd": Rivals.Simd(&now, r + block, count); break;
                                        default: Flotsam.Drift.Hour(&now, r + block, count); break;
                                    }
                                }
            }))];
            foreach (Thread thread in threads) thread.Start();
            foreach (Thread thread in threads) thread.Join();
        }
    }
}
