using System.Text.Json;

namespace Ducks;

/// <summary>
/// The coasts of the world, from Natural Earth (https://www.naturalearthdata.com, public domain): as outlines, and filled into a grid on
/// which the toys run aground.
/// </summary>
sealed class Coast
{
    /// <summary>Cells of the grid around the world, a tenth of a degree each. drift.asm has this number, too.</summary>
    public const int Columns = Ocean.Columns * 5;
    /// <summary>Rows of cells, a tenth of a degree each.</summary>
    public const int Rows = Ocean.Rows * 5;

    readonly List<(double X, double Y)[]> rings = [];

    /// <summary>Fetches the coast, or reads it from the folder <c>data</c>.</summary>
    /// <returns>The coast.</returns>
    /// <exception cref="HttpRequestException">GitHub did not answer.</exception>
    /// <exception cref="JsonException">The file is damaged; delete <c>data/land.json</c>.</exception>
    public static async Task<Coast> Load()
    {
        const string path = "data/land.json";
        if (!File.Exists(path))
        {
            Directory.CreateDirectory("data");
            byte[] file = await Ocean.Fetch("https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v5.1.2/geojson/ne_10m_land.geojson");
            await File.WriteAllBytesAsync(path + ".part", file);
            File.Move(path + ".part", path, overwrite: true);
        }
        var coast = new Coast();
        using JsonDocument json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        foreach (JsonElement shape in json.RootElement.GetProperty("features").EnumerateArray())
        {
            JsonElement geometry = shape.GetProperty("geometry"), coordinates = geometry.GetProperty("coordinates");
            if (geometry.GetProperty("type").GetString() == "Polygon") coast.Add(coordinates);
            else foreach (JsonElement polygon in coordinates.EnumerateArray()) coast.Add(polygon);
        }
        return coast;
    }

    /// <summary>The outlines of all land, each from a point back to itself, as degrees east and north.</summary>
    public IReadOnlyList<(double X, double Y)[]> Rings => rings;

    /// <summary>Keeps a polygon's outer ring. The only inner one in the file is the Caspian Sea, which has no way to the ocean.</summary>
    /// <param name="polygon">GeoJSON's list of rings, each a list of [longitude, latitude].</param>
    void Add(JsonElement polygon) =>
        rings.Add([.. polygon[0].EnumerateArray().Select(point => (point[0].GetDouble(), point[1].GetDouble()))]);

    /// <summary>
    /// The grid for drift.asm: a byte for every tenth of a degree, 0 where there is water. Row by row, land lies between every odd and the next
    /// even time that a line from the west crosses a coast.
    /// </summary>
    /// <returns>The cells, southernmost row first, and three bytes more, because the gather of the last cell reads four.</returns>
    public byte[] Grid()
    {
        const double cell = .1;
        var crossings = new List<double>[Rows];
        for (int row = 0; row < Rows; row++) crossings[row] = [];
        foreach (var ring in rings)
            for (int i = 1; i < ring.Length; i++)
            {
                var (x1, y1) = ring[i - 1];
                var (x2, y2) = ring[i];
                // In rows, from the middle of the first one.
                double a = (y1 - Ocean.South) / cell - .5, b = (y2 - Ocean.South) / cell - .5;
                for (int row = Math.Max(0, (int)Math.Floor(Math.Min(a, b)) + 1); row <= Math.Min(Rows - 1, Math.Floor(Math.Max(a, b))); row++)
                    crossings[row].Add(x1 + (row - a) / (b - a) * (x2 - x1));
            }
        var grid = new byte[Columns * Rows + 3];
        for (int row = 0; row < Rows; row++)
        {
            // The file's longitudes run from -180 to 180, and the grid's from 0.5 to 360.5: everything is laid down twice.
            double[] line = [.. crossings[row], .. crossings[row].Select(x => x + 360)];
            Array.Sort(line);
            for (int k = 0; k + 1 < line.Length; k += 2)
            {
                int from = Math.Max(0, (int)Math.Ceiling((line[k] - Ocean.West) / cell - .5)), to = Math.Min(Columns, (int)Math.Ceiling((line[k + 1] - Ocean.West) / cell - .5));
                if (from < to) grid.AsSpan(row * Columns + from, to - from).Fill(1);
            }
        }
        // The table ends in the south at 74.5 degrees: land is drawn there, so that nobody looks beyond its edge.
        grid.AsSpan(0, 10 * Columns).Fill(1);
        return grid;
    }
}
