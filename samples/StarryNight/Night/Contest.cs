using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace Night;

/// <summary>Holds the three versions of <c>vec_distance</c> against each other: first whether they agree, then how long they take.</summary>
static class Contest
{
    /// <summary>Repaints a painting with each version, and compares the pictures word for word.</summary>
    /// <param name="painting">The painting.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="font">The font.</param>
    /// <exception cref="InvalidOperationException">Two versions found different words; the message says where.</exception>
    public static void Check(Painting painting, List<Vector2[]> lines, SKFont font)
    {
        List<Word>? first = null;
        foreach (string version in Distance.Versions)
        {
            using var names = new Names(version, font);
            List<Word> words = new Words(painting, lines, names).All;
            first ??= words;
            int same = first.Zip(words).TakeWhile(pair => pair.First == pair.Second).Count();
            if (same < first.Count || same < words.Count) throw new InvalidOperationException($"{version}: word {same:N0} of {words.Count:N0} is another one than in the {Distance.Versions[0]}'s {first.Count:N0}");
        }
        Console.WriteLine($"equal: {Distance.Versions.Length} versions, {first!.Count:N0} words");
    }

    /// <summary>
    /// Times the versions in turns, and prints one line a round, in nanoseconds for a row that SQLite looks at. First with the questions of a
    /// whole painting, three numbers a row, then with 20,000 vectors of 384 numbers, as programs use them to compare texts. The last column is
    /// SQLite alone: the same query, but sorted by a function of its own that does next to nothing.
    /// </summary>
    /// <param name="painting">The painting.</param>
    /// <param name="lines">Its lines.</param>
    /// <param name="font">The font.</param>
    /// <param name="rounds">Rounds after the warm-up.</param>
    public static void Race(Painting painting, List<Vector2[]> lines, SKFont font, int rounds)
    {
        string[] names = [.. Distance.Versions, "sqlite alone"];
        List<(Vector3 Wanted, float Room)> questions;
        using (var some = new Names("assembly", font)) questions = new Words(painting, lines, some).Questions;
        Names[] versions = [.. names.Select(name => new Names(Array.IndexOf(Distance.Versions, name) < 0 ? "" : name, font))];
        Console.WriteLine($"{questions.Count:N0} questions to {versions[0].Count} names of 3 numbers each; nanoseconds for a name");
        Print(rounds, names, which =>
        {
            foreach (var (wanted, room) in questions) versions[which].Nearest(wanted, room);
            return (long)questions.Count * versions[which].Count;
        });
        foreach (Names version in versions) version.Dispose();

        const int rows = 20_000, length = 384;
        var random = new Random(1);
        byte[][] texts = [.. Enumerable.Range(0, rows).Select(_ => MemoryMarshal.AsBytes<float>(Enumerable.Range(0, length).Select(_ => random.NextSingle() - .5f).ToArray()).ToArray())];
        SqliteCommand[] searches = [.. names.Select(name => Search(name, texts))];
        Console.WriteLine($"{rows:N0} rows of {length} numbers each; nanoseconds for a row");
        Print(rounds, names, which =>
        {
            using SqliteDataReader row = searches[which].ExecuteReader();
            while (row.Read()) { }
            return rows;
        });
        foreach (SqliteCommand search in searches) search.Connection!.Dispose();
    }

    /// <summary>Lets everybody run in every round, and prints what they needed. Who goes first changes from round to round.</summary>
    /// <param name="rounds">How many rounds count; two more come before them, for .NET to compile what is called often.</param>
    /// <param name="names">Who runs.</param>
    /// <param name="run">Lets one of them run, and returns how many rows were looked at.</param>
    static void Print(int rounds, string[] names, Func<int, long> run)
    {
        Console.WriteLine("round," + string.Join(",", names));
        for (int round = -1; round <= rounds; round++)
        {
            var nanoseconds = new double[names.Length];
            for (int turn = 0; turn < names.Length; turn++)
            {
                int which = (turn + round + names.Length) % names.Length;
                long start = Stopwatch.GetTimestamp(), rows = run(which);
                nanoseconds[which] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / rows;
            }
            if (round > 0) Console.WriteLine($"{round},{string.Join(",", nanoseconds.Select(n => n.ToString("F1")))}");
        }
    }

    /// <summary>Makes a database with vectors in it, and a query for the five that are nearest to the first one.</summary>
    /// <param name="version">One of <see cref="Distance.Versions"/>, or anything else for SQLite alone.</param>
    /// <param name="texts">The vectors.</param>
    /// <returns>The query, ready to run; its connection is its own.</returns>
    /// <exception cref="SqliteException">SQLite refused something.</exception>
    static SqliteCommand Search(string version, byte[][] texts)
    {
        var database = new SqliteConnection("Data Source=:memory:");
        database.Open();
        bool taught = Distance.Versions.Contains(version);
        if (taught) Distance.Teach(database, version);
        using (SqliteCommand create = database.CreateCommand())
        {
            create.CommandText = "CREATE TABLE texts (id INTEGER PRIMARY KEY, look BLOB)";
            create.ExecuteNonQuery();
        }
        using (SqliteTransaction all = database.BeginTransaction())
        using (SqliteCommand insert = database.CreateCommand())
        {
            insert.CommandText = "INSERT INTO texts (look) VALUES ($look)";
            SqliteParameter look = insert.Parameters.Add("$look", SqliteType.Blob);
            foreach (byte[] text in texts)
            {
                look.Value = text;
                insert.ExecuteNonQuery();
            }
            all.Commit();
        }
        SqliteCommand search = database.CreateCommand();
        search.CommandText = $"SELECT id FROM texts ORDER BY {(taught ? "vec_distance(look, $wanted)" : "length(look)")} LIMIT 5";
        if (taught) search.Parameters.AddWithValue("$wanted", texts[0]);
        search.Prepare();
        return search;
    }
}
