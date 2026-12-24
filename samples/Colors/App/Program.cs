// colors - what is this color called?
//
//   dotnet run --project samples/Colors/App -- "#8c5a3c" "#1f8a8a"
//   dotnet run --project samples/Colors/App                      a few colors of its own
//   dotnet run --project samples/Colors/App -- --speed           100,000 vectors of 384 floats
//
// The names are rows of an ordinary SQLite table, and the search is ordinary SQL. What is new is
// vec_distance, the function that libvec adds to SQLite (samples/Colors/Vec, in assembly).
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

using var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();
connection.EnableExtensions();                       // off by default: an extension is native code
connection.LoadExtension(FindLibrary("vec"));        // calls sqlite3_vec_init in vec.asm or vec.s

if (args is ["--speed"])
{
    MeasureSpeed(connection);
    return 0;
}

Execute(connection, "CREATE TABLE colors (name TEXT, hex TEXT, lab BLOB)");
using (SqliteTransaction all = connection.BeginTransaction())
{
    foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "colors.txt")))
    {
        if (line.StartsWith('#')) continue;          // the file's own comment
        string[] part = line.Split('\t');
        Execute(connection, "INSERT INTO colors VALUES ($a, $b, $c)", part[0], part[1], ToLab(part[1]));
    }

    all.Commit();
}

string[] wanted = args.Length > 0 ? args : ["#8c5a3c", "#1f8a8a", "#e8a0b4", "#d9c02e", "#7a1f2b", "#5e7d3a", "#3eea8c", "#06706d"];
foreach (string hex in wanted)
{
    if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
    {
        Console.Error.WriteLine($"colors: {hex} is not a color like #8c5a3c");
        return 2;
    }

    using SqliteCommand query = connection.CreateCommand();
    query.CommandText = "SELECT name, hex FROM colors ORDER BY vec_distance(lab, $wanted) LIMIT 4";
    query.Parameters.AddWithValue("$wanted", ToLab(hex));
    using SqliteDataReader row = query.ExecuteReader();
    var near = new List<(string Name, string Hex)>();
    while (row.Read()) near.Add((row.GetString(0), row.GetString(1)));
    if (Console.IsOutputRedirected)
    {
        Console.WriteLine($"{hex} is {near[0].Name}, then {string.Join(", ", near.Skip(1).Select(n => n.Name))}");
        continue;
    }

    // In a terminal, a card of paint two lines high: its name beside it, and the next three below.
    Console.WriteLine($"{Paint(hex)}             \e[0m  \e[1m{near[0].Name}\e[0m");
    Console.WriteLine($"{Paint(hex)}   {hex}   \e[0m  {string.Join("   ", near.Skip(1).Select(n => $"{Paint(n.Hex)}  \e[0m {n.Name}"))}\n");
}

return 0;

/// <summary>
/// The full path of a native library that came with the build, found where the .NET host itself
/// looks: beside the app, or under runtimes/&lt;rid&gt;/native/ in a portable build.
/// </summary>
/// <param name="name">The library's name without its platform's prefix and extension, such as vec.</param>
/// <returns>The path. SQLite derives the entry point's name, sqlite3_vec_init, from the file's.</returns>
/// <exception cref="FileNotFoundException">The build holds no such library for this platform.</exception>
/// <remarks>
/// SQLite opens the file itself, and knows nothing of .NET's native library folders, so a bare
/// "vec" would only be found by luck.
/// </remarks>
static string FindLibrary(string name)
{
    string file = OperatingSystem.IsWindows() ? $"{name}.dll" : OperatingSystem.IsMacOS() ? $"lib{name}.dylib" : $"lib{name}.so";
    string folders = AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? AppContext.BaseDirectory;
    return folders.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException($"{file} for {RuntimeInformation.RuntimeIdentifier} is not in {folders}");
}

/// <summary>
/// A color as a point in OKLab, where two colors that look equally different are equally far
/// apart. In plain red, green and blue they are not, and the names found would look wrong.
/// </summary>
/// <param name="hex">The color, as #rrggbb in sRGB.</param>
/// <returns>Three 32-bit floats as a blob: the form vec_distance reads.</returns>
static byte[] ToLab(string hex)
{
    float r = Linear(1), g = Linear(3), b = Linear(5);
    float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
    float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
    float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
    return MemoryMarshal.AsBytes<float>([
        0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
        1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
        0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s]).ToArray();

    float Linear(int at)
    {
        float v = int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f;
        return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    }
}

/// <summary>The escape sequence that makes a terminal write on a color, in black or white, whichever reads better on it.</summary>
/// <param name="hex">The color, as #rrggbb.</param>
/// <returns>The sequence; <c>\e[0m</c> ends its effect.</returns>
static string Paint(string hex)
{
    int r = Convert.ToInt32(hex[1..3], 16), g = Convert.ToInt32(hex[3..5], 16), b = Convert.ToInt32(hex[5..7], 16);
    bool light = 0.3 * r + 0.59 * g + 0.11 * b > 140;
    return $"\e[48;2;{r};{g};{b};38;2;{(light ? "0;0;0" : "255;255;255")}m";
}

/// <summary>Runs one statement that returns no rows, with its values as $a, $b, $c.</summary>
/// <param name="connection">The open database.</param>
/// <param name="sql">The statement.</param>
/// <param name="values">Its parameters, in order.</param>
/// <exception cref="SqliteException">SQLite refused the statement.</exception>
static void Execute(SqliteConnection connection, string sql, params object[] values)
{
    using SqliteCommand command = connection.CreateCommand();
    command.CommandText = sql;
    for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${(char)('a' + i)}", values[i]);
    command.ExecuteNonQuery();
}

/// <summary>
/// Searches 100,000 vectors of 384 floats, the size of a small text embedding, and prints the
/// median of nine searches.
/// </summary>
/// <param name="connection">The open database, with the extension loaded.</param>
/// <remarks>
/// SQLite calls vec_distance once a row, and keeps the five smallest. The vectors are random with
/// a fixed seed, and the database is in memory, so no disk takes part.
/// </remarks>
static void MeasureSpeed(SqliteConnection connection)
{
    const int Rows = 100_000, Length = 384;
    Execute(connection, "CREATE TABLE vectors (id INTEGER PRIMARY KEY, v BLOB)");
    var random = new Random(1);
    byte[] Vector() => MemoryMarshal.AsBytes<float>(Enumerable.Range(0, Length).Select(_ => random.NextSingle() - 0.5f).ToArray()).ToArray();
    byte[][] some = [.. Enumerable.Range(0, 1000).Select(_ => Vector())];
    using (SqliteTransaction all = connection.BeginTransaction())
    {
        for (int i = 0; i < Rows; i++) Execute(connection, "INSERT INTO vectors VALUES ($a, $b)", i, some[i % some.Length]);
        all.Commit();
    }

    var times = new List<double>();
    for (int run = 0; run < 9; run++)
    {
        using SqliteCommand query = connection.CreateCommand();
        query.CommandText = "SELECT id FROM vectors ORDER BY vec_distance(v, $wanted) LIMIT 5";
        query.Parameters.AddWithValue("$wanted", some[123]);
        long start = Stopwatch.GetTimestamp();
        using (SqliteDataReader row = query.ExecuteReader()) while (row.Read()) { }
        times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    times.Sort();
    Console.WriteLine($"{times[times.Count / 2]:0.0} ms for the nearest 5 of {Rows:N0} vectors of {Length} floats");
}
