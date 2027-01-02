using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace Night;

/// <summary>A name of a color, with the color, and how long the word is in the font it is written in.</summary>
/// <param name="Word">The name in capital letters.</param>
/// <param name="Color">The color that it is the name of.</param>
/// <param name="Look">Where the color lies among all colors: see <see cref="Names.Look(Vector3)"/>.</param>
/// <param name="Width">The word's length, in pixels.</param>
readonly record struct Name(string Word, SKColor Color, Vector3 Look, float Width);

/// <summary>
/// What people call colors: names from a survey among the readers of XKCD (https://xkcd.com/color/rgb/, CC0), as a table in an SQLite database
/// that lives in memory. SQLite is asked for the nearest name, and learns from <c>vec_distance</c> what near means.
/// </summary>
sealed class Names : IDisposable
{
    /// <summary>Names as dark as this and darker are left out: on the dark ground nobody could read them.</summary>
    const float Darkest = .24f;

    readonly SqliteConnection database = new("Data Source=:memory:");
    readonly SqliteCommand nearest;
    readonly Dictionary<string, Name> names = [];

    /// <summary>Makes the database, and teaches SQLite the function.</summary>
    /// <param name="version">
    /// One of <see cref="Distance.Versions"/>. Empty for a database that learns nothing and gives the names back by the length of their blobs:
    /// so the race knows what SQLite needs for itself.
    /// </param>
    /// <param name="font">The font in which the names are written.</param>
    /// <exception cref="SqliteException">SQLite refused the function or a row.</exception>
    /// <exception cref="FileNotFoundException">A file is not where the build puts it.</exception>
    public Names(string version, SKFont font)
    {
        database.Open();
        if (version != "") Distance.Teach(database, version);

        Execute("CREATE TABLE colors (name TEXT, width REAL, look BLOB)");
        using SqliteTransaction all = database.BeginTransaction();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "colors.txt")))
        {
            if (line.StartsWith('#')) continue;                             // the file's own comment
            string[] part = line.Split('\t');
            string word = part[0].ToUpperInvariant();
            SKColor color = SKColor.Parse(part[1]);
            var name = new Name(word, color, Look(new(Painting.Linear(color.Red), Painting.Linear(color.Green), Painting.Linear(color.Blue))), font.MeasureText(word));
            if (name.Look.X < Darkest) continue;
            names[word] = name;
            Execute("INSERT INTO colors VALUES ($a, $b, $c)", word, name.Width, Bytes(name.Look));
        }
        all.Commit();

        nearest = database.CreateCommand();
        nearest.CommandText = """
            SELECT name FROM colors
            WHERE width <= $room
            ORDER BY vec_distance(look, $wanted) LIMIT 8
            """;
        if (version == "") nearest.CommandText = nearest.CommandText.Replace("vec_distance(look, $wanted)", "length(look)");
        nearest.Parameters.Add("$room", SqliteType.Real);
        nearest.Parameters.Add("$wanted", SqliteType.Blob);
        nearest.Prepare();
    }

    /// <summary>How many names there are.</summary>
    public int Count => names.Count;
    /// <summary>The length of the shortest one, in pixels.</summary>
    public float Shortest => names.Values.Min(name => name.Width);

    /// <summary>Asks SQLite what a color is called.</summary>
    /// <param name="wanted">The color, as <see cref="Look(Vector3)"/> gives it.</param>
    /// <param name="room">How long the word may be, in pixels.</param>
    /// <returns>Up to eight names that fit, the nearest first.</returns>
    public List<Name> Nearest(Vector3 wanted, float room)
    {
        nearest.Parameters[0].Value = room;
        nearest.Parameters[1].Value = Bytes(wanted);
        var found = new List<Name>(8);
        using SqliteDataReader row = nearest.ExecuteReader();
        while (row.Read()) found.Add(names[row.GetString(0)]);
        return found;
    }

    /// <summary>
    /// Where a color lies in OKLab (Björn Ottosson, 2020, https://bottosson.github.io/posts/oklab/): one number for how light it is, one from
    /// green to red and one from blue to yellow. There two colors are as far apart as they look different, which is not so in red, green and
    /// blue. The last two count double here: a name should miss the lightness rather than the color.
    /// </summary>
    /// <param name="light">Red, green and blue as light, each from 0 to 1.</param>
    /// <returns>The place.</returns>
    public static Vector3 Look(Vector3 light)
    {
        // What the eye's three kinds of cones get, and a cube root, because they feel steps, not amounts.
        var cones = new Vector3(
            MathF.Cbrt(Vector3.Dot(light, new(.4122214708f, .5363325363f, .0514459929f))),
            MathF.Cbrt(Vector3.Dot(light, new(.2119034982f, .6806995451f, .1073969566f))),
            MathF.Cbrt(Vector3.Dot(light, new(.0883024619f, .2817188376f, .6299787005f))));
        return new(
            Vector3.Dot(cones, new(.2104542553f, .7936177850f, -.0040720468f)),
            Vector3.Dot(cones, new(1.9779984951f, -2.4285922050f, .4505937099f)) * 2,
            Vector3.Dot(cones, new(.0259040371f, .7827717662f, -.8086757660f)) * 2);
    }

    /// <summary>A place as the blob that vec_distance reads: three numbers of 32 bits.</summary>
    static byte[] Bytes(Vector3 look) => MemoryMarshal.AsBytes<float>([look.X, look.Y, look.Z]).ToArray();

    /// <summary>Runs a statement that returns no rows, with its values as $a, $b, $c.</summary>
    /// <param name="sql">The statement.</param>
    /// <param name="values">Its parameters, in order.</param>
    /// <exception cref="SqliteException">SQLite refused it.</exception>
    void Execute(string sql, params object[] values)
    {
        using SqliteCommand command = database.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${(char)('a' + i)}", values[i]);
        command.ExecuteNonQuery();
    }

    /// <summary>Closes the database, which is gone then.</summary>
    public void Dispose()
    {
        nearest.Dispose();
        database.Dispose();
    }
}
