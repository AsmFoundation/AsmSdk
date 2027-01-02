using System.Globalization;
using System.Text;

namespace Ducks;

/// <summary>Those who were really out there: nets that ships pulled through the sea, buoys that told a satellite where they were, and a schooner in the ice.</summary>
static class Judges
{
    // The world in cells of the same size, 24,600 km² each: 180 columns, and rows that lie closer together in degrees towards the poles.
    const int Columns = 180, Rows = 115;

    /// <summary>In which cell a place lies.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east or west.</param>
    /// <returns>The cell's number.</returns>
    static int Cell(double latitude, double longitude) =>
        Math.Min(Rows - 1, (int)((Math.Sin(latitude * Math.PI / 180) + 1) / 2 * Rows)) * Columns + (int)((longitude + 720) % 360 / 360 * Columns);

    /// <summary>Counts toys in the cells.</summary>
    /// <param name="toys">Their places.</param>
    /// <returns>A number for every cell.</returns>
    static int[] Counted(IEnumerable<(double Latitude, double Longitude)> toys)
    {
        var cells = new int[Rows * Columns];
        foreach (var (latitude, longitude) in toys) cells[Cell(latitude, longitude)]++;
        return cells;
    }

    /// <summary>Looks for the five places on the open sea where toys have gathered most: the densest cell, then the densest one far from it, and so on.</summary>
    /// <param name="first">Where the toys were on the first day.</param>
    /// <param name="afloat">Where those are that float now.</param>
    public static void Patches((double Latitude, double Longitude)[] first, IEnumerable<(double Latitude, double Longitude)> afloat)
    {
        int[] then = Counted(first), now = Counted(afloat);
        int whole = then.Max();
        var found = new List<(double Latitude, double Longitude)>();
        foreach (int cell in Enumerable.Range(0, now.Length).Where(c => then[c] > whole / 2).OrderByDescending(c => (double)now[c] / then[c]))
        {
            double latitude = Math.Asin((cell / Columns + .5) / Rows * 2 - 1) * 180 / Math.PI, longitude = (cell % Columns + .5) * 360 / Columns;
            if (found.Any(other => Crowd.Apart(latitude, longitude, other.Latitude, other.Longitude) < 4000)) continue;
            found.Add((latitude, longitude));
            Console.WriteLine($"{Program.Place(latitude, longitude),16}  {(double)now[cell] / then[cell],5:F0} times as many toys as on the first day, {Oceans.Names[Oceans.Of(latitude, longitude)]}");
            if (found.Count == 5) break;
        }
    }

    /// <summary>
    /// Asks the nets. Since 1971 ships have pulled fine nets through the surface of all oceans and counted the plastic in them. Eriksen and
    /// others (2023, https://doi.org/10.1371/journal.pone.0281596) have put these tows together in one table. If the currents here are the real
    /// ones, the nets were full where the toys have gathered, and empty where they have left.
    /// </summary>
    /// <param name="first">Where the toys were on the first day.</param>
    /// <param name="afloat">Where those are that float now.</param>
    /// <returns>When it is done.</returns>
    /// <exception cref="HttpRequestException">GitHub did not answer.</exception>
    public static async Task Nets((double Latitude, double Longitude)[] first, IEnumerable<(double Latitude, double Longitude)> afloat)
    {
        const string path = "data/nets.csv";
        if (!File.Exists(path))
            await File.WriteAllBytesAsync(path, await Ocean.Fetch("https://raw.githubusercontent.com/wincowgerDEV/ocean_plastic_modeling/10b80c10416266760b5d14e93630b846faf3d231/TrawlData/ProcessedFiles/LocationsCleanedWithWind.csv"));
        int[] then = Counted(first), now = Counted(afloat);
        var tows = new List<(double Crowd, double Pieces)>();
        string[] names = Fields(File.ReadLines(path).First());
        int latitude = Array.IndexOf(names, "Lat"), longitude = Array.IndexOf(names, "Lon"), pieces = Array.IndexOf(names, "km2"), year = Array.IndexOf(names, "Year");
        foreach (string[] tow in File.ReadLines(path).Skip(1).Select(Fields))
        {
            // Some tows have no count, and some lie in a bay where there was no toy on the first day.
            if (!double.TryParse(tow[latitude], out double north) || !double.TryParse(tow[longitude], out double east) || !double.TryParse(tow[pieces], out double found) || !int.TryParse(tow[year], out _)) continue;
            int cell = Cell(north, east);
            if (then[cell] > 0) tows.Add(((double)now[cell] / then[cell], found));
        }
        Console.WriteLine($"{tows.Count:N0} nets");
        Console.WriteLine("toys here, against the first day      nets   empty   pieces of plastic in the middle one, per km²");
        double[] edges = [0, .1, .3, 1, 3, 10, double.PositiveInfinity];
        for (int i = 1; i < edges.Length; i++)
        {
            double[] catches = [.. tows.Where(tow => tow.Crowd >= edges[i - 1] && tow.Crowd < edges[i]).Select(tow => tow.Pieces).Order()];
            if (catches.Length == 0) continue;
            string range = i == 1 ? $"less than {edges[1]} times" : i == edges.Length - 1 ? $"{edges[^2]} times and more" : $"{edges[i - 1]} to {edges[i]} times";
            Console.WriteLine($"{range,-30} {catches.Length,11:N0} {100.0 * catches.Count(c => c == 0) / catches.Length,6:F0}% {catches[catches.Length / 2],20:N0}");
        }
    }

    /// <summary>Splits a line of a CSV file; a field in quotes may have commas.</summary>
    /// <param name="line">The line.</param>
    /// <returns>Its fields, without their quotes.</returns>
    static string[] Fields(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        foreach (char c in line)
            if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);
        fields.Add(field.ToString());
        return [.. fields];
    }

    /// <summary>
    /// Asks the buoys of NOAA's Global Drifter Program (Lumpkin and Centurioni, 2019, https://doi.org/10.25921/7ntx-z961). Most hang on the water
    /// 15 m below by a drogue, a kind of parachute. One that has lost it floats on the surface like a toy, and only those are asked: crowds are
    /// let go around each of them on four days of every year, in all oceans, and the question is where the buoy is thirty days later.
    /// </summary>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    /// <param name="first">The first year, from 1981.</param>
    /// <param name="last">The last one, up to 2020.</param>
    /// <returns>When it is done.</returns>
    /// <exception cref="HttpRequestException">A server did not answer.</exception>
    public static async Task Buoys(byte[] grid, int first, int last)
    {
        const int around = 64, days = 30;
        // What a buoy without a drogue catches of the wind. Like Crowd.Push it was set with those of 1992 and 1993 in the North Pacific.
        const double share = .015;
        string[] seas = ["nothing but wind", "nothing but currents", "both"];
        var off = new List<double>[] { [], [], [] };
        var oceans = new List<int>();
        var gone = new List<double>();
        int inside = 0;
        for (DateTime start = new(first, 1, 15); start.Year <= last; start = start.AddMonths(3))
        {
            var before = await Seen(start);
            var after = await Seen(start.AddDays(days));
            var buoys = before.Where(b => b.Value.Lost <= start && b.Value.Latitude > -73 && after.ContainsKey(b.Key)).Select(b => (From: b.Value, To: after[b.Key])).ToArray();
            if (buoys.Length == 0) continue;
            Ocean ocean = await Ocean.Load(start, days);

            // 64 toys around each buoy, spread over a circle of 30 km, because nobody knows the water to the metre.
            var random = new Random(1);
            var toys = new (double Latitude, double Longitude)[buoys.Length * around];
            for (int n = 0; n < toys.Length; n++)
            {
                var (latitude, longitude, _) = buoys[n / around].From;
                double far = 30 * Math.Sqrt(random.NextDouble()), turn = 2 * Math.PI * random.NextDouble();
                toys[n] = (Math.Min(89.5, latitude + far * Math.Sin(turn) / 111.195), longitude + far * Math.Cos(turn) / 111.195 / Math.Cos(latitude * Math.PI / 180));
            }
            for (int sea = 0; sea < seas.Length; sea++)
            {
                var crowd = new Crowd(toys, sea == 1 ? 0 : share, seed: start.Year * 12 + start.Month);
                crowd.Drift(ocean, grid, days, sea == 0 ? 0 : 1);
                for (int b = 0; b < buoys.Length; b++)
                {
                    var own = Enumerable.Range(b * around, around).Select(n => (crowd[n].Latitude, crowd[n].Longitude)).ToArray();
                    var middle = Crowd.Middle(own);
                    double away = Crowd.Apart(middle.Latitude, middle.Longitude, buoys[b].To.Latitude, buoys[b].To.Longitude);
                    off[sea].Add(away);
                    if (sea == 2 && away < Half([.. own.Select(toy => Crowd.Apart(middle.Latitude, middle.Longitude, toy.Latitude, toy.Longitude))])) inside++;
                }
            }
            foreach (var (from, to) in buoys)
            {
                oceans.Add(Oceans.Of(from.Latitude, from.Longitude));
                gone.Add(Crowd.Apart(from.Latitude, from.Longitude, to.Latitude, to.Longitude));
            }
        }
        Console.WriteLine($"{gone.Count:N0} times a crowd was let go around a buoy; half of the buoys went further than {Half([.. gone]):F0} km in {days} days");
        for (int sea = 0; sea < seas.Length; sea++) Console.WriteLine($"{seas[sea],-22} {Half([.. off[sea]]),4:F0} km from the crowd's middle to the buoy");
        for (int ocean = 0; ocean < 4; ocean++)
            if (oceans.Contains(ocean))
                Console.WriteLine($"{Oceans.Names[ocean],-14} {oceans.Count(o => o == ocean),7:N0} times, {Half([.. off[2].Where((_, n) => oceans[n] == ocean)]),4:F0} km; the buoys went {Half([.. gone.Where((_, n) => oceans[n] == ocean)]),4:F0} km");
        Console.WriteLine($"{100.0 * inside / gone.Count:F0}% of the buoys are in the inner half of their crowd");
    }

    /// <summary>The number in the middle.</summary>
    /// <param name="numbers">Some numbers; not changed.</param>
    /// <returns>Half of them are smaller.</returns>
    static double Half(double[] numbers) => numbers.Order().ElementAt(numbers.Length / 2);

    /// <summary>All buoys of the world at one midnight.</summary>
    /// <param name="day">The day.</param>
    /// <returns>For each buoy its place, and when it lost its drogue; the end of time when it never did or nobody knows.</returns>
    /// <exception cref="HttpRequestException">NOAA's server did not answer.</exception>
    static async Task<Dictionary<string, (double Latitude, double Longitude, DateTime Lost)>> Seen(DateTime day)
    {
        string path = $"data/buoys/{day:yyyy-MM-dd}.csv";
        if (!File.Exists(path))
        {
            Directory.CreateDirectory("data/buoys");
            await File.WriteAllBytesAsync(path, await Ocean.Fetch($"https://data.pmel.noaa.gov/generic/erddap/tabledap/gdp_interpolated_drifter.csv?ID,latitude,longitude,drogue_lost_date&time={day:yyyy-MM-dd}T00:00:00Z"));
        }
        var buoys = new Dictionary<string, (double, double, DateTime)>();
        // Two lines of names and units; then the buoys. 1970 stands for a buoy of which nobody knows.
        foreach (string[] line in File.ReadLines(path).Skip(2).Select(Fields))
            buoys[line[0]] = (double.Parse(line[1]), double.Parse(line[2]),
                DateTime.TryParse(line[3], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime lost) && lost.Year > 1970 ? lost : DateTime.MaxValue);
        return buoys;
    }

    /// <summary>
    /// Asks the schooner Tara. On 3 September 2006 she let herself be frozen in north of Siberia, and on 22 November 2007 the ice had carried her
    /// across the Arctic Ocean to 82 degrees north, at the gate between Greenland and Svalbard (Sinnhuber, 2026,
    /// https://doi.org/10.5194/egusphere-2026-2561). When does a crowd come there that was thrown in beside her?
    /// </summary>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    /// <returns>When it is done.</returns>
    /// <exception cref="HttpRequestException">A server did not answer.</exception>
    public static async Task Tara(byte[] grid)
    {
        DateTime start = new(2006, 9, 3, 12, 0, 0);
        Ocean ocean = await Ocean.Load(start, 500);
        var crowd = new Crowd([.. Enumerable.Repeat((79 + 53 / 60.0, 143.0), 28_800)]);
        bool pole = false;
        for (int day = 1; day <= 500; day++)
        {
            crowd.Drift(ocean, grid, 1);
            var (latitude, longitude) = Crowd.Middle(crowd.Toys.Select(toy => (toy.Latitude, toy.Longitude)));
            if (day % 50 == 0) Console.WriteLine($"day {day,3}: the crowd's middle is at {Program.Place(latitude, longitude)}");
            pole |= latitude > 87;
            if (!pole || latitude > 82) continue;
            Console.WriteLine($"The crowd's middle crosses 82 degrees north on {start.AddDays(day):d MMMM yyyy}, day {day}, at {Program.Place(latitude, longitude)}.");
            Console.WriteLine($"Tara was there on 22 November 2007, day {(new DateTime(2007, 11, 22) - start.Date).Days}.");
            break;
        }
    }
}
