using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;

namespace Ducks;

/// <summary>
/// The sea, the ice and the wind of real days, all around the world, as tables for <c>Flotsam.Drift.Hour</c>. Currents and ice are SODA
/// 3.15.2, a reanalysis of the ocean (Carton, Chepurin and Chen, 2018, https://doi.org/10.1175/JCLI-D-18-0149.1): every half degree, the
/// currents 5 m below the surface as one mean for every five days, the ice as one for every month. The winds are ERA5 (Hersbach and others,
/// 2020, https://doi.org/10.1002/qj.3803), 10 m above the sea, every six hours and 1.5 degrees, from the copy that WeatherBench 2 keeps in
/// the open. Every file is fetched once, and only the part of it that is needed: the folder <c>data</c> keeps it.
/// </summary>
sealed class Ocean
{
    /// <summary>Places around the world, half a degree apart. drift.asm has this number, too.</summary>
    public const int Columns = 720;
    /// <summary>Places from south to north, half a degree apart. The last row is the North Pole.</summary>
    public const int Rows = 330;
    /// <summary>The first column's longitude, east of Greenwich.</summary>
    public const double West = .5;
    /// <summary>The first row's latitude.</summary>
    public const double South = -74.5;
    /// <summary>Metres from one place to the next one north of it: half a degree on a sphere of 6,371 km.</summary>
    public const double Metres = 55_597.46;
    /// <summary>
    /// How many numbers a table has: four for every place. Each row has its first place once more at its end. And there are a row and a place
    /// more than are filled: a toy exactly at the pole looks there, and takes nothing of it.
    /// </summary>
    public const int Size = ((Rows + 1) * Stride + 1) * 4;
    /// <summary>Places from the start of a row to the start of the next one.</summary>
    public const int Stride = Columns + 1;

    const int All = Rows * Columns;
    const string Soda = "https://dsrs.atmos.umd.edu/DATA/soda3.15.2/REGRIDED/";
    const string Winds = "https://storage.googleapis.com/weatherbench2/datasets/era5/1959-2023_01_10-6h-240x121_equiangular_with_poles_conservative.zarr/";
    // ERA5's grid: 240 longitudes from 0, 121 latitudes from pole to pole.
    const int WindColumns = 240, WindRows = 121;
    // There is ice in the first 50 rows, up to 50 degrees south, and in the last 101, from 40 degrees north.
    const int IceSouth = 50, IceNorth = 101, IceRows = IceSouth + IceNorth;

    // A server that overlooked a range would send all 300 MB of a file: an answer of more than 32 MB is refused before it is read.
    static readonly HttpClient Web = new() { Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 32 << 20 };
    static readonly DateTime FirstSea = new(1980, 1, 3, 12, 0, 0), FirstWind = new(1959, 1, 1);

    /// <summary>The sea of five days, ready for the table: how far it goes in an hour, in places, and how open it is, from 0 in pack ice to 1.</summary>
    sealed record Sea(float[] East, float[] North, float[] Open);

    readonly DateTime start;
    // Years of sea do not fit into memory. So there is only what the next table needs, and the rest stays in the files.
    readonly Dictionary<int, Sea> seas = [];
    readonly Dictionary<int, float[]> ices = [], winds = [];
    // Which places near a coast get their current from which neighbours.
    List<(int At, int[] From)>? coast;

    Ocean(DateTime start) => this.start = start;

    /// <summary>Brings the sea, the ice and the winds of a span of days into the folder <c>data</c>, as far as they are not there.</summary>
    /// <param name="start">The first moment; 0, 6, 12 or 18 o'clock, and not before February 1980.</param>
    /// <param name="days">How many days from then on.</param>
    /// <param name="progress">Is told how many files are still missing, or null.</param>
    /// <returns>An ocean that can make tables for that span.</returns>
    /// <exception cref="ArgumentException">The moment is not one of the winds' hours.</exception>
    /// <exception cref="HttpRequestException">A server did not answer, or has no such day: the ice ends in December 2020, the winds end in 2022.</exception>
    /// <exception cref="InvalidDataException">A file is not what it was when this was written.</exception>
    public static async Task<Ocean> Load(DateTime start, int days, Action<int>? progress = null)
    {
        if (start.TimeOfDay.TotalHours % 6 != 0) throw new ArgumentException("The winds are known at 0, 6, 12 and 18 o'clock.", nameof(start));
        Directory.CreateDirectory("data/sea");
        Directory.CreateDirectory("data/ice");
        Directory.CreateDirectory("data/wind");
        DateTime end = start.AddDays(days);

        // Of everything one more than the last moment needs, because the tables go evenly from one to the next.
        IEnumerable<(string Path, Func<Task<float[]>> Make)> files =
        [
            .. From(FiveDays(start), FiveDays(end) + 1).Select(k => (SeaFile(k), (Func<Task<float[]>>)(() => FetchSea(FirstSea.AddDays(5 * k))))),
            .. From(Month(start).Month, Month(end).Month + 1).Select(k => (IceFile(k), (Func<Task<float[]>>)(() => FetchIce(k / 12, k % 12)))),
            .. From(Hours(start) / 48, Hours(end) / 48).Select(k => (WindFile(k), (Func<Task<float[]>>)(() => FetchWind(k)))),
        ];
        var missing = files.Where(file => !File.Exists(file.Path)).ToArray();
        int left = missing.Length;
        // Both servers are free of charge: no more at once than a browser would ask for.
        await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = 6 }, async (file, stop) =>
        {
            float[] numbers = await file.Make();
            // Written under another name first: a program that is stopped half-way must not leave half a sea behind.
            string part = $"{file.Path}.{Environment.ProcessId}.part";
            await File.WriteAllBytesAsync(part, MemoryMarshal.AsBytes<float>(numbers).ToArray(), stop);
            File.Move(part, file.Path, overwrite: true);
            progress?.Invoke(Interlocked.Decrement(ref left));
        });
        return new Ocean(start);

        static IEnumerable<int> From(int first, int last) => Enumerable.Range(first, last - first + 1);
    }

    /// <summary>Makes the table for one moment: for every place how far the current and the wind carry a toy in an hour, in places.</summary>
    /// <param name="sixHours">The moment, counted in six hours from the start.</param>
    /// <param name="table">Receives <see cref="Size"/> numbers: current east, current north, wind east, wind north, place after place.</param>
    /// <param name="before">An earlier table, or null.</param>
    /// <param name="change">Receives how much each number of <paramref name="table"/> differs from <paramref name="before"/>, or is null.</param>
    /// <param name="current">1 for the real currents, 0 for a sea that stands still under the wind.</param>
    /// <exception cref="FileNotFoundException">The moment lies outside the span that was loaded.</exception>
    public void Table(int sixHours, float[] table, float[]? before = null, float[]? change = null, float current = 1)
    {
        DateTime now = start.AddHours(6 * sixHours);
        int k = FiveDays(now), hours = Hours(now);
        Sea old = At(k), next = At(k + 1);
        float part = (float)((now - FirstSea).TotalDays / 5 - k);
        float[] wind = Kept(winds, hours / 48, WindFile);
        int east = hours / 6 % 8 * 2 * WindRows * WindColumns, north = east + WindRows * WindColumns;

        Parallel.For(0, Rows, row =>
        {
            const float third = 1 / 3f;
            float northwards = (float)(3600 / Metres), eastwards = northwards * Stretch(row);
            // The winds' rows are three times as far apart: half a degree is a third of the way, and every third row of ours is one of theirs.
            int south = (row + 31) / 3 * WindColumns, up = south + (row == Rows - 1 ? 0 : WindColumns);
            float height = (row + 31) % 3 * third;
            Span<float> blown = stackalloc float[2 * Columns];
            for (int j = 0; j < WindColumns; j++)
            {
                int right = (j + 1) % WindColumns, first = (3 * j + Columns - 1) % Columns;
                for (int c = 0; c < 2; c++)
                {
                    int field = c == 0 ? east : north;
                    float here = wind[field + south + j] + height * (wind[field + up + j] - wind[field + south + j]);
                    float there = wind[field + south + right] + height * (wind[field + up + right] - wind[field + south + right]);
                    float step = third * (there - here);
                    Span<float> line = blown.Slice(c * Columns, Columns);
                    line[first] = here;
                    line[3 * j] = here + step;
                    line[3 * j + 1] = here + 2 * step;
                }
            }

            int from = row * Stride * 4;
            for (int column = 0, at = row * Columns, to = from; column < Columns; column++, at++, to += 4)
            {
                float open = old.Open[at] + part * (next.Open[at] - old.Open[at]);
                table[to] = (old.East[at] + part * (next.East[at] - old.East[at])) * current;
                table[to + 1] = (old.North[at] + part * (next.North[at] - old.North[at])) * current;
                table[to + 2] = blown[column] * eastwards * open;
                table[to + 3] = blown[Columns + column] * northwards * open;
            }
            table.AsSpan(from, 4).CopyTo(table.AsSpan(from + Columns * 4));
            if (before is null || change is null) return;
            for (int i = from; i < from + Stride * 4; i++) change[i] = table[i] - before[i];
        });
    }

    /// <summary>How many degrees of longitude are as long as one degree of latitude there.</summary>
    /// <param name="row">A row of the table, or a place between two rows.</param>
    /// <returns>
    /// 1 at the equator, 2 at 60 degrees. At the pole itself it would be infinite. There it is three times as much as half a degree before,
    /// which makes it right in the middle between the two.
    /// </returns>
    public static float Stretch(double row) => row < Rows - 1 ? (float)(1 / Math.Cos((South + row / 2) * Math.PI / 180)) : 3 * Stretch(Rows - 2);

    /// <summary>The five-day mean before a moment, counted from the first one.</summary>
    static int FiveDays(DateTime moment) => (int)Math.Floor((moment - FirstSea).TotalDays / 5);

    /// <summary>Hours since the first wind.</summary>
    static int Hours(DateTime moment) => (int)(moment - FirstWind).TotalHours;

    /// <summary>The month whose middle came before a moment, counted from the year 0, and how much of the way to the next one's middle is over.</summary>
    static (int Month, float Part) Month(DateTime moment)
    {
        int month = moment.Year * 12 + moment.Month - 1;
        if (Middle(month) > moment) month--;
        return (month, (float)((moment - Middle(month)) / (Middle(month + 1) - Middle(month))));

        static DateTime Middle(int month) => new DateTime(month / 12, month % 12 + 1, 1).AddDays(DateTime.DaysInMonth(month / 12, month % 12 + 1) / 2.0);
    }

    static string SeaFile(int k) => $"data/sea/{FirstSea.AddDays(5 * k):yyyy-MM-dd}.bin";
    static string IceFile(int month) => $"data/ice/{month / 12}-{month % 12 + 1:00}.bin";
    static string WindFile(int piece) => $"data/wind/{piece}.bin";

    /// <summary>Reads a file of the folder <c>data</c>, and remembers it as long as the next two are not asked for.</summary>
    /// <param name="some">What has been read.</param>
    /// <param name="k">The file's number.</param>
    /// <param name="path">Its name, from the number.</param>
    /// <returns>Its numbers.</returns>
    /// <exception cref="FileNotFoundException">It was never fetched.</exception>
    static float[] Kept(Dictionary<int, float[]> some, int k, Func<int, string> path)
    {
        if (some.TryGetValue(k, out float[]? numbers)) return numbers;
        foreach (int old in some.Keys.Where(n => n != k - 1 && n != k + 1).ToArray()) some.Remove(old);
        return some[k] = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(path(k))).ToArray();
    }

    /// <summary>
    /// One five-day mean of the sea, with the ice of its days in it. Where less than 30% of the water is covered, things float as if there were
    /// no ice. Where more than 80% is, they go with the ice, and the wind has no hold on them. In between it is a bit of both. That is the rule
    /// with which spilled oil is followed in the Arctic (Nordam and others, 2019, https://doi.org/10.1016/j.marpolbul.2019.01.019; Sutherland
    /// and others, 2022, https://doi.org/10.5194/tc-16-2103-2022, have its formula).
    /// </summary>
    /// <param name="k">Which mean, counted from the first one.</param>
    /// <returns>The sea of those days.</returns>
    /// <exception cref="FileNotFoundException">It was never fetched.</exception>
    Sea At(int k)
    {
        if (seas.TryGetValue(k, out Sea? sea)) return sea;
        foreach (int other in seas.Keys.Where(n => n != k - 1 && n != k + 1).ToArray()) seas.Remove(other);

        float[] speeds = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(SeaFile(k))).ToArray();
        float[] east = speeds[..All], north = speeds[All..], open = new float[All];
        coast ??= Coasts(east, north);
        Array.Fill(open, 1);

        var (month, part) = Month(FirstSea.AddDays(5 * k));
        float[] old = Kept(ices, month, IceFile), next = Kept(ices, month + 1, IceFile);
        for (int at = 0; at < IceRows * Columns; at++)
        {
            float cover = Between(0), held = Math.Clamp((cover - .3f) / .5f, 0, 1);
            if (held == 0) continue;
            int place = at < IceSouth * Columns ? at : at + All - IceRows * Columns;
            east[place] += held * (Between(1) - east[place]);
            north[place] += held * (Between(2) - north[place]);
            open[place] = 1 - held;

            // Cover, speed to the east and speed to the north, one after the other.
            float Between(int field) => old[field * IceRows * Columns + at] + part * (next[field * IceRows * Columns + at] - old[field * IceRows * Columns + at]);
        }

        foreach (var (at, from) in coast)
        {
            float e = 0, n = 0, o = 0;
            foreach (int near in from) (e, n, o) = (e + east[near], n + north[near], o + open[near]);
            (east[at], north[at], open[at]) = (e / from.Length, n / from.Length, o / from.Length);
        }
        for (int row = 0; row < Rows; row++)
        {
            float northwards = (float)(3600 / Metres), eastwards = northwards * Stretch(row);
            for (int at = row * Columns; at < (row + 1) * Columns; at++) (east[at], north[at]) = (east[at] * eastwards, north[at] * northwards);
        }
        return seas[k] = new Sea(east, north, open);
    }

    /// <summary>
    /// Finds the places that are land to SODA and lie at most three places from the sea. Each gets the mean of those of its eight neighbours
    /// that are sea, or came before it: so a current does not stop half a degree before the real beach. Further inland it is still.
    /// </summary>
    /// <param name="east">The eastward speeds of any five days: SODA 3.15.2 writes zeros on land.</param>
    /// <param name="north">The northward ones.</param>
    /// <returns>Places with their neighbours, in the order in which they have to be filled.</returns>
    static List<(int At, int[] From)> Coasts(float[] east, float[] north)
    {
        var known = new bool[All];
        for (int i = 0; i < All; i++) known[i] = east[i] != 0 || north[i] != 0;
        var all = new List<(int At, int[] From)>();
        for (int ring = 0; ring < 3; ring++)
        {
            var found = new List<(int At, int[] From)>();
            for (int row = 1; row < Rows - 1; row++)
                for (int column = 0; column < Columns; column++)
                {
                    if (known[row * Columns + column]) continue;
                    var from = new List<int>();
                    for (int r = row - 1; r <= row + 1; r++)
                        for (int c = column - 1; c <= column + 1; c++)
                            if (r * Columns + (c + Columns) % Columns is int at && known[at]) from.Add(at);
                    if (from.Count > 0) found.Add((row * Columns + column, [.. from]));
                }
            foreach (var (at, _) in found) known[at] = true;
            all.AddRange(found);
        }
        return all;
    }

    /// <summary>
    /// One five-day mean of the currents: eastward speeds, then northward ones, in m/s. SODA's files have 300 MB and fifty depths, but
    /// they are classic NetCDF: every variable lies in one piece, the surface first. So two short ranges are enough.
    /// </summary>
    /// <param name="middle">Noon of the day in the middle of the five.</param>
    /// <returns>2 x <see cref="Rows"/> x <see cref="Columns"/> speeds, and zeros on land.</returns>
    /// <exception cref="HttpRequestException">The server has no such step.</exception>
    /// <exception cref="InvalidDataException">The file's header names no currents.</exception>
    static async Task<float[]> FetchSea(DateTime middle)
    {
        string url = $"{Soda}ocean/soda3.15.2_5dy_ocean_reg_{middle:yyyy_MM_dd}.nc";
        var (begins, _) = Header(await Fetch(url, 0, 40_000));
        float[] east = Numbers(await Fetch(url, begins["u"], All * 4)), north = Numbers(await Fetch(url, begins["v"], All * 4));
        return [.. east, .. north];
    }

    /// <summary>
    /// The ice of a month: how much of the sea it covers, and its speed eastwards and northwards, in m/s. A file has a year, month after month,
    /// with 24 fields each. The cover comes as five fields, one for each thickness, and the two speeds follow. Each of our ranges goes from 40
    /// degrees north in one field to 50 degrees south in the next, because there is no ice in between.
    /// </summary>
    /// <param name="year">The year, up to 2020.</param>
    /// <param name="month">The month, from 0.</param>
    /// <returns>3 x <see cref="IceRows"/> x <see cref="Columns"/> numbers: the southern rows first, then the northern ones.</returns>
    /// <exception cref="HttpRequestException">The server has no such year.</exception>
    /// <exception cref="InvalidDataException">The file's header names no ice.</exception>
    static async Task<float[]> FetchIce(int year, int month)
    {
        string url = $"{Soda}ice/soda3.15.2_mn_ice_reg_{year}.nc";
        var (begins, record) = Header(await Fetch(url, 0, 40_000));
        if (year == 1980) month--;                                          // the first year begins in February
        long first = begins["cn1"] + month * record;
        var ice = new float[3 * IceRows * Columns];
        for (int field = -1; field < 7; field++)
        {
            float[] range = Numbers(await Fetch(url, first + (field * All + (Rows - IceNorth) * Columns) * 4L, IceRows * Columns * 4));
            if (field >= 0) Add(range.AsSpan(0, IceNorth * Columns), field, IceSouth);
            if (field < 6) Add(range.AsSpan(IceNorth * Columns), field + 1, 0);
        }
        return ice;

        // The five covers are added up, each speed is alone.
        void Add(ReadOnlySpan<float> part, int field, int row)
        {
            Span<float> sum = ice.AsSpan((Math.Max(0, field - 4) * IceRows + row) * Columns);
            for (int i = 0; i < part.Length; i++) sum[i] += part[i];
        }
    }

    /// <summary>Turns NetCDF's numbers round, whose highest byte comes first. What is no number there, far beyond any speed, becomes 0.</summary>
    static float[] Numbers(byte[] bytes)
    {
        var numbers = new float[bytes.Length / 4];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(i * 4)) is > -100 and < 100 and var number ? number : 0;
        return numbers;
    }

    /// <summary>Reads the header of a classic NetCDF file: dimensions, attributes, and the variables with the place where each begins.</summary>
    /// <param name="head">The file's first bytes, the whole header among them.</param>
    /// <returns>Where each variable's first number is, and how many bytes one record has: a month, in the files of the ice.</returns>
    /// <exception cref="InvalidDataException">This is no such file.</exception>
    static (Dictionary<string, long> Begins, long Record) Header(byte[] head)
    {
        if (head[0] != 'C' || head[1] != 'D' || head[2] != 'F' || head[3] != 2) throw new InvalidDataException("SODA's files used to be classic NetCDF with 64-bit offsets.");
        int at = 8;
        int Number() => BinaryPrimitives.ReadInt32BigEndian(head.AsSpan((at += 4) - 4));
        string Name()
        {
            int length = Number();
            at += length + 3 & ~3;                                          // padded to four bytes, as everything here
            return System.Text.Encoding.ASCII.GetString(head, at - (length + 3 & ~3), length);
        }
        void Attributes()
        {
            Number();
            for (int n = Number(); n > 0; n--)
            {
                Name();
                int size = Number() switch { 1 or 2 => 1, 3 => 2, 6 => 8, _ => 4 };
                size *= Number();
                at += size + 3 & ~3;
            }
        }
        Number();
        int grows = -1;                                                     // the one dimension that may grow has the length 0
        for (int n = Number(), i = 0; i < n; i++) { Name(); if (Number() == 0) grows = i; }
        Attributes();
        Number();
        var begins = new Dictionary<string, long>();
        long record = 0;
        for (int n = Number(); n > 0; n--)
        {
            string name = Name();
            int dimensions = Number(), first = dimensions > 0 ? Number() : -1;
            at += Math.Max(0, dimensions - 1) * 4;
            Attributes();
            Number();                                                       // its type
            int size = Number();
            if (first == grows) record += size;
            begins[name] = BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(at));
            at += 8;
        }
        return (begins, record);
    }

    /// <summary>Two days of wind: eight steps of six hours, eastward speeds and northward ones, in m/s.</summary>
    /// <param name="piece">Which two days, counted from 1 January 1959.</param>
    /// <returns>8 x 2 x 121 rows from pole to pole x 240 columns.</returns>
    /// <exception cref="HttpRequestException">The store has no such days.</exception>
    /// <exception cref="InvalidDataException">The piece is not packed as it used to be.</exception>
    static async Task<float[]> FetchWind(int piece)
    {
        var turned = new float[8 * 2 * WindRows * WindColumns];
        string[] names = ["10m_u_component_of_wind", "10m_v_component_of_wind"];
        for (int c = 0; c < 2; c++)
        {
            float[] world = MemoryMarshal.Cast<byte, float>(Blosc.Unpack(await Fetch($"{Winds}{names[c]}/{piece}.0.0"))).ToArray();
            if (world.Length != 8 * WindRows * WindColumns) throw new InvalidDataException("A piece of the winds used to have 8 x 240 x 121 numbers.");
            // The store goes along the meridians, and the table along the rows.
            for (int step = 0; step < 8; step++)
                for (int column = 0; column < WindColumns; column++)
                    for (int row = 0; row < WindRows; row++)
                        turned[((step * 2 + c) * WindRows + row) * WindColumns + column] = world[(step * WindColumns + column) * WindRows + row];
        }
        return turned;
    }

    /// <summary>Gets a file or a range of it, and asks again when the web hiccups.</summary>
    /// <param name="url">The file.</param>
    /// <param name="first">The first byte.</param>
    /// <param name="count">How many bytes, or 0 for the whole file.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="HttpRequestException">There is no such file, or five attempts failed.</exception>
    public static async Task<byte[]> Fetch(string url, long first = 0, long count = 0)
    {
        for (int attempt = 1; ; attempt++)
            try
            {
                using var ask = new HttpRequestMessage(HttpMethod.Get, url);
                if (count > 0)
                    ask.Headers.Range = new RangeHeaderValue(first, first + count - 1);
                using HttpResponseMessage answer = await Web.SendAsync(ask);
                answer.EnsureSuccessStatusCode();
                byte[] bytes = await answer.Content.ReadAsByteArrayAsync();
                if (count > 0 && bytes.Length != count) throw new IOException($"{bytes.Length} bytes instead of {count}");
                return bytes;
            }
            catch (Exception error) when (attempt < 5 && error is IOException or TaskCanceledException or HttpRequestException { StatusCode: not HttpStatusCode.NotFound })
            {
                await Task.Delay(1000 * attempt);
            }
    }
}
