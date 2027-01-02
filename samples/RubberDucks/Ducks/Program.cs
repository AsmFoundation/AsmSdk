using System.Diagnostics;
using System.Globalization;
using System.Runtime.Intrinsics.X86;
using Ducks;

// On 10 January 1992 a ship lost 28,800 bath toys in the North Pacific. Here a million fall in, on the same day, and in every ocean at once.
// C# fetches the sea, the ice and the winds of the real days, assembly moves the toys.
//
//   dotnet run -c Release                              a million toys over all seas, for a year: world-1.bmp
//   dotnet run -c Release -- world 10                  the same for ten years, a picture for each, and then the nets: were they full where the toys are?
//   dotnet run -c Release -- throw -34.1 18.3 3        28,800 toys from one place, here Cape Town, for three years (then: another day, as 2005-07-01): throw.bmp
//   dotnet run -c Release -- accident 2007-07-14       a million toys where the ship was: who gets through the Arctic Ocean to England? arctic.bmp
//   dotnet run -c Release -- shares                    how much wind does a toy catch? Crowds for each answer, and when they come to Alaska
//   dotnet run -c Release -- buoys 1993 2019           is it the real sea? Crowds around real buoys in all oceans, on four days of every year
//   dotnet run -c Release -- tara                      is it the real ice? A crowd beside a ship that was frozen in
//   dotnet run -c Release -- check                     the three versions of an hour, compared bit for bit (needs no data)
//   dotnet run -c Release -- race 4                    the three versions, timed on four cores (then: rounds)
//
// A year of the whole world is half a gigabyte. What was fetched stays in the folder data.
const int Million = 1_000_000, Container = 28_800;
DateTime spill = new(1992, 1, 10, 12, 0, 0);
(double Latitude, double Longitude) ship = (44.7, 178.1);
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;      // numbers look the same in every country
string what = args.Length > 0 ? args[0] : "world";
try
{
    // Without these instructions the processor would stop the program at the first hour, and on ARM there is no library to call.
    if (!Avx2.IsSupported || !Fma.IsSupported) Refuse("The toys need an x64 processor with AVX2 and FMA.");
    else if (what == "check") Contest.Check();
    else if (what is "world" or "throw" or "accident" or "shares" or "buoys" or "tara" or "race")
    {
        Coast coast = await Coast.Load();
        byte[] grid = coast.Grid();
        if (what == "world") await World(grid, args.Length > 1 ? int.Parse(args[1]) : 1);
        else if (what == "throw") await Throw(coast, grid, double.Parse(args[1]), double.Parse(args[2]), args.Length > 3 ? int.Parse(args[3]) : 1, args.Length > 4 ? Noon(args[4]) : spill);
        else if (what == "accident") await Accident(coast, grid, args.Length > 1 ? Noon(args[1]) : Noon("2007-07-14"));
        else if (what == "shares") await Shares(grid);
        else if (what == "buoys") await Judges.Buoys(grid, int.Parse(args[1]), int.Parse(args[2]));
        else if (what == "tara") await Judges.Tara(grid);
        else Contest.Race(await Fetched(spill, 10), grid, args.Length > 1 ? int.Parse(args[1]) : 1, args.Length > 2 ? int.Parse(args[2]) : 9);
    }
    else Refuse($"There is no '{what}'. README.md has all the commands.");
}
catch (HttpRequestException error)
{
    Refuse($"The sea could not be fetched: {error.Message}");
}
catch (Exception error) when (error is FormatException or IndexOutOfRangeException)
{
    Refuse($"'{string.Join(' ', args)}' is not complete, or a number in it is none. README.md has all the commands.");
}

/// <summary>Says in one line why the program does nothing, and lets it end with an error.</summary>
/// <param name="why">The line.</param>
static void Refuse(string why)
{
    Console.Error.WriteLine(why);
    Environment.ExitCode = 1;
}

/// <summary>A day of the command line, at noon, because that is when a five-day mean of the sea has its middle.</summary>
/// <param name="day">The day, as 2007-07-14.</param>
/// <returns>Its noon.</returns>
/// <exception cref="FormatException">It is no day.</exception>
static DateTime Noon(string day) => DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddHours(12);

/// <summary>Fetches the sea, the ice and the winds, as far as they are not in the folder, and says now and then how much is missing.</summary>
/// <param name="start">The first moment.</param>
/// <param name="days">How many days.</param>
/// <returns>The ocean.</returns>
/// <exception cref="HttpRequestException">A server did not answer, or has no such days.</exception>
static Task<Ocean> Fetched(DateTime start, int days) => Ocean.Load(start, days, left =>
{
    if (left % 100 == 0 && left > 0) Console.WriteLine($"  {left:N0} files of sea, ice and wind to go");
});

/// <summary>Throws a million toys into all seas at once, and lets them go for years. Every year there is a line and a picture.</summary>
/// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
/// <param name="years">How long; up to 28.</param>
async Task World(byte[] grid, int years)
{
    int days = (spill.AddYears(years) - spill).Days;
    Ocean ocean = await Fetched(spill, days);
    var first = Oceans.Evenly(Million, grid);
    int[] kinds = [.. first.Select(toy => Oceans.Of(toy.Latitude, toy.Longitude))];
    var crowd = new Crowd(first);
    // Cells of a tenth of a degree, which is 11.12 km northwards everywhere, and eastwards only at the equator.
    double sea = Enumerable.Range(0, Coast.Columns * Coast.Rows).Where(cell => grid[cell] == 0).Sum(cell => Math.Cos((Ocean.South + (cell / Coast.Columns + .5) / 10) * Math.PI / 180)) * 11.1195 * 11.1195;
    Console.WriteLine($"{Million:N0} toys, one for every {sea / Million:F0} km² of sea: {Counted(kinds)}");
    Draw(0);
    var clock = new Stopwatch();
    for (int day = 1; day <= days; day++)
    {
        clock.Start();
        crowd.Day(ocean, grid);
        clock.Stop();
        int year = spill.AddDays(day).Year - spill.Year;
        if (spill.AddYears(year) != spill.AddDays(day)) continue;
        Console.WriteLine($"{spill.AddDays(day):d MMMM yyyy}: {crowd.Toys.Count(toy => toy.Ashore > 0),7:N0} lie ashore");
        Draw(year);
    }
    Console.WriteLine($"{(double)Million * days * 24 / 1e9:F1} billion times a toy has drifted for an hour, in {clock.Elapsed.TotalSeconds:F0} seconds");
    int[] homes = [.. crowd.Toys.Select(toy => Oceans.Of(toy.Latitude, toy.Longitude))];
    for (int ocean_ = 0; ocean_ < 4; ocean_++)
        Console.WriteLine($"{Oceans.Names[ocean_],-12} now has toys {Counted(kinds.Where((_, n) => homes[n] == ocean_), "from the")}");

    // Whoever lies on a beach at the moment is not where the currents gather things.
    var afloat = crowd.Toys.Where(toy => toy.Ashore == 0).Select(toy => (toy.Latitude, toy.Longitude)).ToArray();
    Judges.Patches(first, afloat);
    await Judges.Nets(first, afloat);

    void Draw(int year)
    {
        Map map = Map.World();
        map.Current(ocean, grid, crowd.Hours);
        map.Toys(crowd.Toys.Zip(kinds, (toy, kind) => (toy.Latitude, toy.Longitude, kind)));
        map.Save($"world-{year}.bmp");
    }
}

/// <summary>Counts toys by ocean.</summary>
/// <param name="oceans">An ocean's number for each toy.</param>
/// <param name="how">The words between a number and an ocean.</param>
/// <returns>As in "600 in the Pacific, 200 in the Atlantic".</returns>
static string Counted(IEnumerable<int> oceans, string how = "in the") =>
    string.Join(", ", oceans.CountBy(o => o).OrderBy(o => o.Key).Select(o => $"{o.Value:N0} {how} {Oceans.Names[o.Key]}"));

/// <summary>Throws a container of toys into the sea at any place and on any day.</summary>
/// <param name="coast">The coast.</param>
/// <param name="grid">Its cells.</param>
/// <param name="latitude">Degrees north.</param>
/// <param name="longitude">Degrees east or, below zero, west.</param>
/// <param name="years">For how long.</param>
/// <param name="start">When.</param>
/// <exception cref="FormatException">There is no sea within 2,000 km.</exception>
static async Task Throw(Coast coast, byte[] grid, double latitude, double longitude, int years, DateTime start)
{
    // From a beach, and even from a town: to the nearest water, in circles that grow by a tenth of a degree.
    (double Latitude, double Longitude) from = (latitude, longitude);
    for (int step = 24; !Oceans.Wet(from.Latitude, from.Longitude, grid); step++)
    {
        if (step > 200 * 24) throw new FormatException();
        double turn = step * 15 * Math.PI / 180, away = step / 24 * .1;
        from = (Math.Clamp(latitude + away * Math.Sin(turn), -89, 89), longitude + away * Math.Cos(turn) / Math.Cos(latitude * Math.PI / 180));
    }
    int days = (start.AddYears(years) - start).Days;
    Ocean ocean = await Fetched(start, days);
    var crowd = new Crowd([.. Enumerable.Repeat(from, Container)]);
    Console.WriteLine($"{Container:N0} toys fall in at {Place(from.Latitude, from.Longitude)} on {start:d MMMM yyyy}");
    for (int day = 1; day <= days; day++)
    {
        crowd.Day(ocean, grid);
        if (start.AddDays(day) != start.AddYears(start.AddDays(day).Year - start.Year)) continue;
        Console.WriteLine($"{start.AddDays(day):d MMMM yyyy}: {crowd.Toys.Count(toy => toy.Ashore > 0),6:N0} lie ashore; {Counted(crowd.Toys.Select(toy => Oceans.Of(toy.Latitude, toy.Longitude)))}");
    }
    var ways = crowd.Toys.Select(toy => (Toy: toy, Far: Crowd.Apart(from.Latitude, from.Longitude, toy.Latitude, toy.Longitude))).OrderBy(way => way.Far).ToArray();
    Console.WriteLine($"Half of them are more than {ways[Container / 2].Far:N0} km away, and one {ways[^1].Far:N0} km: it is {(ways[^1].Toy.Ashore > 0 ? "ashore" : "afloat")} at {Place(ways[^1].Toy.Latitude, ways[^1].Toy.Longitude)}.");

    Map map = Map.Above(from.Latitude, from.Longitude, Math.Clamp(ways[Container * 99 / 100].Far * 1.1, 300, 9000));
    map.Current(ocean, grid, days * 24);
    map.Land(coast, grid);
    map.Toys(crowd.Toys.Select((toy, n) => (toy.Latitude, toy.Longitude, n % 4)), 6);
    map.Save("throw.bmp");
}

/// <summary>
/// The real accident, with a million toys instead of 28,800. In July 2007 a plastic duck lay on a beach in Devon, and newspapers wrote that it
/// had come through the Arctic Ocean. An oceanographer saw that it was another duck. But could it have been one?
/// </summary>
/// <param name="coast">The coast.</param>
/// <param name="grid">Its cells.</param>
/// <param name="end">The last day.</param>
/// <exception cref="InvalidOperationException">A toy did not go the same way a second time.</exception>
async Task Accident(Coast coast, byte[] grid, DateTime end)
{
    int days = (end - spill).Days;
    Ocean ocean = await Fetched(spill, days);
    var crowd = new Crowd([.. Enumerable.Repeat(ship, Million)]);
    int[] arctic = new int[Million], atlantic = new int[Million];
    for (int day = 1; day <= days; day++)
    {
        crowd.Day(ocean, grid);
        if (day % 5 == 0 || day == days)
            for (int n = 0; n < Million; n++)
            {
                var (latitude, longitude, _) = crowd[n];
                int here = Oceans.Of(latitude, longitude);
                if (here == Oceans.Arctic && arctic[n] == 0) arctic[n] = day;
                if (here == Oceans.Atlantic && atlantic[n] == 0) atlantic[n] = day;
            }
        if (day == days || spill.AddDays(day) == spill.AddYears(spill.AddDays(day).Year - spill.Year))
            Console.WriteLine($"{spill.AddDays(day):d MMMM yyyy}: {crowd.Toys.Count(toy => toy.Ashore > 0),7:N0} lie ashore; {arctic.Count(d => d > 0),3} have been in the Arctic Ocean, {atlantic.Count(d => d > 0)} in the Atlantic");
    }

    // Each toy has dice of its own. So those who left the Pacific go the same way again when they go alone, and now somebody takes notes.
    int[] those = [.. Enumerable.Range(0, Million).Where(n => arctic[n] > 0 || atlantic[n] > 0)];
    if (those.Length == 0) return;
    var alone = new Crowd([.. those.Select(_ => ship)], numbers: those);
    var ways = those.Select(_ => new List<(double Latitude, double Longitude)> { ship }).ToArray();
    for (int day = 1; day <= days; day++)
    {
        alone.Day(ocean, grid);
        for (int n = 0; n < those.Length; n++) ways[n].Add((alone[n].Latitude, alone[n].Longitude));
    }
    for (int n = 0; n < those.Length; n++)
    {
        var (latitude, longitude, ashore) = alone[n];
        if ((latitude, longitude, ashore) != crowd[those[n]]) throw new InvalidOperationException($"toy {those[n]} went another way when it was alone");
        var seen = new[] { (Day: arctic[those[n]], Ocean: Oceans.Arctic), (Day: atlantic[those[n]], Ocean: Oceans.Atlantic) }.Where(o => o.Day > 0).OrderBy(o => o.Day);
        Console.WriteLine($"toy {those[n],7}: {string.Join(", ", seen.Select(o => $"{Oceans.Names[o.Ocean]} {spill.AddDays(o.Day):d MMMM yyyy}"))}; at the end at {Place(latitude, longitude)}, {(ashore > 0 ? "ashore" : "afloat")}");
    }

    // The Pacific is at the left, the Atlantic at the right.
    Map map = Map.Above(72, -172, 4300, 90);
    map.Current(ocean, grid, days * 24);
    map.Land(coast, grid);
    for (int n = 0; n < those.Length; n++) map.Way(ways[n], Map.Kinds[n % 4], .7f);
    for (int n = 0; n < those.Length; n++) map.Ball(ways[n][^1].Latitude, ways[n][^1].Longitude, 6, Map.Kinds[n % 4]);
    map.Save("arctic.bmp");
}

/// <summary>
/// Asks the sea how much wind a toy catches: nine crowds for each share, and when the tenth toy comes ashore within 150 km of Sitka in Alaska.
/// The first ten real ones were found there on 16 November 1992.
/// </summary>
/// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
async Task Shares(byte[] grid)
{
    const int days = 500, crowds = 9;
    Ocean ocean = await Fetched(spill, days);
    Console.WriteLine("of the wind   the tenth toy near Sitka");
    foreach (double share in new[] { .01, .0125, .015, .0175, .02, .0225, .025, .03, .035, .04 })
    {
        var crowd = new Crowd([.. Enumerable.Repeat(ship, crowds * Container)], share);
        crowd.Drift(ocean, grid, days);
        int[] tenth = [.. crowd.Toys.Chunk(Container).Select(own =>
            own.Where(toy => toy.Ashore > 0 && Crowd.Apart(toy.Latitude, toy.Longitude, 57.05, 224.67) < 150).Select(toy => toy.Ashore / 24).Order().ElementAtOrDefault(9)).Order()];
        Console.WriteLine($"{100 * share,10:F2}%   {spill.AddDays(tenth[crowds / 2]):d MMMM yyyy}, day {tenth[crowds / 2]} (nine crowds: day {tenth[0]} to {tenth[^1]})");
    }
}

/// <summary>What the top-level statements and the judges share.</summary>
partial class Program
{
    /// <summary>Writes a place as people do.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east, or west below zero.</param>
    /// <returns>As in 57.1 N 135.3 W.</returns>
    internal static string Place(double latitude, double longitude)
    {
        double east = (longitude + 540) % 360 - 180;
        return $"{Math.Abs(latitude):F1} {(latitude < 0 ? "S" : "N")} {Math.Abs(east):F1} {(east < 0 ? "W" : "E")}";
    }
}
