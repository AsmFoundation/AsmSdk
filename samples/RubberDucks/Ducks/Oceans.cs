namespace Ducks;

/// <summary>
/// The four oceans, and toys spread over all of them. The container had four kinds of toys, so each ocean gets one: whoever finds a blue turtle
/// in the Atlantic knows where it comes from.
/// </summary>
static class Oceans
{
    /// <summary>Yellow ducks.</summary>
    public const int Pacific = 0;
    /// <summary>Red beavers.</summary>
    public const int Atlantic = 1;
    /// <summary>Blue turtles.</summary>
    public const int Indian = 2;
    /// <summary>Green frogs. Here it begins at the Arctic Circle, which lies right behind the Bering Strait.</summary>
    public const int Arctic = 3;

    /// <summary>The oceans' names, in the order of their numbers.</summary>
    public static readonly string[] Names = ["Pacific", "Atlantic", "Indian Ocean", "Arctic Ocean"];

    // Where one ocean ends and the next one begins. Each line comes from the Antarctic (20 degrees east, 146.92 degrees east and 67.27 degrees
    // west are the limits of the International Hydrographic Organization), passes the Cape of Good Hope, Tasmania or Cape Horn, and goes on over
    // land as far as there is any. In the islands of Indonesia it takes the outer side. These are longitudes at a latitude:
    static readonly (double Latitude, double Longitude)[] Africa = [(-34.8, 20), (0, 25), (28, 31), (30, 32.2), (31, 33), (31.2, 45), (42, 60)];
    static readonly (double Latitude, double Longitude)[] Asia =
        [(-39, 146.92), (-38.9, 142), (-10.6, 142), (-10.5, 141), (-9, 125), (-8.5, 116), (-6, 105.5), (0, 101), (5.5, 98), (10, 98.8), (20, 100)];
    static readonly (double Latitude, double Longitude)[] Andes =
        [(-56, -67.27), (-55, -68.5), (-52, -71), (-40, -71.5), (-30, -70), (-18, -69), (-5, -75), (8, -77.2)];
    // From Panama to Mexico the land lies across, so these are latitudes at a longitude:
    static readonly (double Longitude, double Latitude)[] Isthmus =
        [(-100, 19.5), (-97, 17.3), (-95, 16.7), (-92, 15.3), (-89, 14.3), (-87.5, 13.8), (-86, 12), (-85, 10.7), (-84, 9.9), (-83, 9.3), (-82, 8.6),
         (-81, 8.55), (-80, 8.85), (-79, 9.25), (-78.5, 9.2), (-78, 8.85), (-77.5, 8.4), (-77.2, 8)];

    /// <summary>In which ocean a place lies.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east, up to 540, or west below zero.</param>
    /// <returns>One of the four numbers.</returns>
    public static int Of(double latitude, double longitude)
    {
        if (latitude > 66.56) return Arctic;
        double east = (longitude + 540) % 360 - 180;
        if (east < Isthmus[0].Longitude) return Pacific;
        if (east < Isthmus[^1].Longitude) return latitude < Line(Isthmus, east) ? Pacific : Atlantic;
        if (latitude < Isthmus[^1].Latitude && east < Line(Andes, latitude)) return Pacific;
        return east < Line(Africa, latitude) ? Atlantic : east < Line(Asia, latitude) ? Indian : Pacific;

        // A line's second number where the first one is at; before its first point and after its last one it stays as it is there.
        static double Line((double At, double Value)[] points, double at)
        {
            if (at <= points[0].At) return points[0].Value;
            for (int i = 1; i < points.Length; i++)
                if (at < points[i].At)
                    return points[i - 1].Value + (at - points[i - 1].At) / (points[i].At - points[i - 1].At) * (points[i].Value - points[i - 1].Value);
            return points[^1].Value;
        }
    }

    /// <summary>
    /// Spreads toys over all the water of the world, as evenly as a sunflower spreads its seeds: each lies a golden angle further around than the
    /// one before, and a little further south.
    /// </summary>
    /// <param name="toys">How many.</param>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    /// <returns>Their places, from north to south.</returns>
    public static (double Latitude, double Longitude)[] Evenly(int toys, byte[] grid)
    {
        // Some fall on land: throw more, until enough are in the water.
        int all = toys;
        for (int wet = 0; (wet = Seeds(all).Count()) < toys;) all += (int)Math.Ceiling((toys - wet) / .7);
        return [.. Seeds(all).Take(toys)];

        IEnumerable<(double Latitude, double Longitude)> Seeds(int all)
        {
            for (int n = 0; n < all; n++)
            {
                double latitude = Math.Asin(1 - (2.0 * n + 1) / all) * 180 / Math.PI;
                double longitude = n * 137.50776405003785 % 360;
                if (Wet(latitude, longitude, grid)) yield return (latitude, longitude);
            }
        }
    }

    /// <summary>Whether there is water at a place.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east.</param>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    /// <returns>True on the sea; false on land, and south of 73.5 degrees, where the tables end.</returns>
    public static bool Wet(double latitude, double longitude, byte[] grid)
    {
        int row = (int)Math.Floor((latitude - Ocean.South) * 10), column = (int)((longitude - Ocean.West + 720) % 360 * 10);
        return row >= 0 && grid[row * Coast.Columns + column] == 0;
    }
}
