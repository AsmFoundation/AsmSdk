using System.Numerics;

namespace Ducks;

/// <summary>
/// A picture made of light on a dark sea: every toy adds a little of its colour where it is. So a place shines when many are there, and a coast
/// that nobody drew appears when enough of them lie on it. Both kinds of maps show areas as large as they are: a crowd looks as dense as it is.
/// </summary>
sealed class Map
{
    /// <summary>The picture is drawn this many times as large, and made smaller at the end: that smooths lines and balls.</summary>
    const int Fine = 2;

    readonly int width, height;
    /// <summary>How many kilometres a pixel is wide.</summary>
    readonly double scale;
    readonly Func<double, double, (double X, double Y)> spot;
    readonly Func<double, double, (double Latitude, double Longitude)> place;
    // Colour times weight, and the weight.
    readonly Vector4[] light;

    /// <summary>Yellow ducks, red beavers, blue turtles and green frogs: what was in the container.</summary>
    public static readonly Vector3[] Kinds = [new(1.00f, .82f, .12f), new(.95f, .27f, .21f), new(.24f, .57f, .97f), new(.27f, .82f, .40f)];

    /// <summary>Starts an empty picture.</summary>
    /// <param name="width">Its width in pixels; four times that must be a multiple of 16, as the rows of a bitmap ask for.</param>
    /// <param name="height">Its height.</param>
    /// <param name="scale">How many kilometres a pixel is wide.</param>
    /// <param name="spot">Where a place, in degrees north and east, lies in the picture, from the left and from the top; NaN when it is not on it.</param>
    /// <param name="place">The other way round: which place is at a spot; NaN when there is none.</param>
    Map(int width, int height, double scale, Func<double, double, (double X, double Y)> spot, Func<double, double, (double Latitude, double Longitude)> place)
    {
        (this.width, this.height, this.scale, this.spot, this.place) = (width, height, scale, spot, place);
        light = new Vector4[width * Fine * height * Fine];
    }

    /// <summary>
    /// The whole world, with the Pacific in the middle, in a projection that was made for seeing true sizes: Equal Earth (Šavrič, Patterson and
    /// Jenny, 2018, https://doi.org/10.1080/13658816.2018.1504949). It is cut at 25 degrees east, where Africa is long and the sea is short.
    /// </summary>
    /// <returns>An empty picture of 1400 x 690 pixels.</returns>
    public static Map World()
    {
        const double a1 = 1.340264, a2 = -.081106, a3 = .000893, a4 = .003796, scale = 1400 * .985 / (2 * 2.70663);
        return new(1400, 690, 6371 / scale, (latitude, longitude) =>
        {
            double t = Math.Asin(Math.Sqrt(3) / 2 * Math.Sin(latitude * Math.PI / 180)), t2 = t * t, t6 = t2 * t2 * t2;
            double around = ((longitude + 335) % 360 - 180) * Math.PI / 180;
            double x = 2 * Math.Sqrt(3) * around * Math.Cos(t) / (3 * (9 * a4 * t6 * t2 + 7 * a3 * t6 + 3 * a2 * t2 + a1));
            double y = t * (a1 + a2 * t2 + t6 * (a3 + a4 * t2));
            return (700 + x * scale, 349 - y * scale);
        }, (right, down) =>
        {
            // The way back has no formula of its own: Newton's method finds the angle.
            double x = (right - 700) / scale, y = (349 - down) / scale, t = y, slope = 1;
            for (int i = 0; i < 12; i++)
            {
                double t2 = t * t, t6 = t2 * t2 * t2;
                slope = a1 + 3 * a2 * t2 + t6 * (7 * a3 + 9 * a4 * t2);
                t -= (t * (a1 + a2 * t2 + t6 * (a3 + a4 * t2)) - y) / slope;
            }
            double up = Math.Sin(t) * 2 / Math.Sqrt(3), around = Math.Sqrt(3) / 2 * x * slope / Math.Cos(t);
            return Math.Abs(up) < 1 && Math.Abs(around) < Math.PI ? (Math.Asin(up) * 180 / Math.PI, 205 + around * 180 / Math.PI) : (double.NaN, double.NaN);
        });
    }

    /// <summary>A part of the world, seen from above its middle: Lambert's azimuthal projection of equal area.</summary>
    /// <param name="latitude">The place in the middle.</param>
    /// <param name="longitude">The place in the middle.</param>
    /// <param name="kilometres">How far it is from there to the picture's upper edge.</param>
    /// <param name="turn">By how many degrees the picture is turned to the right; 0 has north at the top.</param>
    /// <returns>An empty picture of 1400 x 800 pixels.</returns>
    public static Map Above(double latitude, double longitude, double kilometres, double turn = 0)
    {
        const double r = Math.PI / 180;
        var (up, across) = Math.SinCos(latitude * r);
        var (tilt, level) = Math.SinCos(turn * r);
        double scale = 400 / (2 * Math.Sin(Math.Min(kilometres / 6371, Math.PI) / 2));
        return new(1400, 800, 6371 / scale, (lat, lon) =>
        {
            var (sin, cos) = Math.SinCos(lat * r);
            var (east, ahead) = Math.SinCos((lon - longitude) * r);
            double depth = 1 + up * sin + across * cos * ahead;
            if (depth < 1e-3) return (double.NaN, double.NaN);              // the other end of the world would be a circle around everything
            double k = scale * Math.Sqrt(2 / depth), x = k * cos * east, y = k * (across * sin - up * cos * ahead);
            return (700 + x * level + y * tilt, 400 - y * level + x * tilt);
        }, (right, down) =>
        {
            double x = (right - 700) * level + (down - 400) * tilt, y = (right - 700) * tilt - (down - 400) * level, far = Math.Sqrt(x * x + y * y);
            if (far < 1e-6) return (latitude, longitude);
            if (far > 2 * scale) return (double.NaN, double.NaN);           // beyond the other end of the world
            var (sin, cos) = Math.SinCos(2 * Math.Asin(far / (2 * scale)));
            return (Math.Asin(cos * up + y * sin * across / far) / r, longitude + Math.Atan2(x * sin, far * across * cos - y * up * sin) / r);
        });
    }

    /// <summary>Adds light to a fine pixel.</summary>
    /// <param name="x">From the left.</param>
    /// <param name="y">From the top. Nothing happens outside the picture.</param>
    /// <param name="colour">Its colour.</param>
    /// <param name="weight">How much: 1 is one toy.</param>
    void Add(double x, double y, Vector3 colour, float weight)
    {
        if (!(x >= 0 && y >= 0 && x < width * Fine && y < height * Fine)) return;
        light[(int)y * width * Fine + (int)x] += new Vector4(colour * weight, weight);
    }

    /// <summary>Draws every toy as a point of light.</summary>
    /// <param name="toys">Where each is, and which of the four <see cref="Kinds"/>.</param>
    /// <param name="weight">How much light a toy gives: more of it when there are few.</param>
    public void Toys(IEnumerable<(double Latitude, double Longitude, int Kind)> toys, float weight = 1)
    {
        foreach (var (latitude, longitude, kind) in toys)
        {
            // drift.asm believes that there is land south of 73.5 degrees. There is not everywhere, so toys in front of it would show a false coast.
            if (latitude < -73.2) continue;
            var (x, y) = spot(latitude, longitude);
            Add(x * Fine, y * Fine, Kinds[kind], weight);
        }
    }

    /// <summary>Draws a line from one place to the next.</summary>
    /// <param name="way">The places, in degrees north and east, near enough to each other to be joined by straight lines.</param>
    /// <param name="colour">The line's colour.</param>
    /// <param name="weight">How bright: 1 is as bright as one toy.</param>
    public void Way(IEnumerable<(double Latitude, double Longitude)> way, Vector3 colour, float weight)
    {
        (double X, double Y) last = (double.NaN, 0);
        foreach (var (latitude, longitude) in way)
        {
            var (x, y) = spot(latitude, longitude);
            (double X, double Y) here = (x * Fine, y * Fine);
            double steps = Math.Ceiling(Math.Max(Math.Abs(here.X - last.X), Math.Abs(here.Y - last.Y)));
            // No step of a toy or of a coast is long: this one goes around the back of the map.
            if (steps < width * Fine / 8)
                for (int s = 0; s < steps; s++) Add(last.X + (here.X - last.X) * s / steps, last.Y + (here.Y - last.Y) * s / steps, colour, weight);
            last = here;
        }
    }

    /// <summary>Draws the land: a little brighter than the sea, with its coasts as thin lines.</summary>
    /// <param name="coast">The coast.</param>
    /// <param name="grid">Its cells.</param>
    public void Land(Coast coast, byte[] grid)
    {
        for (int y = 0; y < height * Fine; y++)
            for (int x = 0; x < width * Fine; x++)
            {
                var (latitude, longitude) = place(x / (double)Fine, y / (double)Fine);
                // Further south than the table goes there is only the Antarctic.
                if (latitude < Ocean.South || !double.IsNaN(latitude) && latitude < 89.9 && !Oceans.Wet(latitude, longitude, grid))
                    light[y * width * Fine + x] = new Vector4(new Vector3(.30f, .38f, .38f) * .08f, .08f);
            }
        foreach (var ring in coast.Rings) Way(ring.Select(point => (point.Y, point.X)), new(.55f, .68f, .66f), .35f);
    }

    /// <summary>
    /// Makes the current visible: thousands of threads that begin somewhere in the picture, each as long as the water goes in some days. The days
    /// depend on the scale, so that threads have the same length on every map.
    /// </summary>
    /// <param name="ocean">The sea.</param>
    /// <param name="grid">The cells of <see cref="Coast.Grid"/>.</param>
    /// <param name="hours">The moment, counted from the ocean's first one; a multiple of 6.</param>
    public void Current(Ocean ocean, byte[] grid, int hours)
    {
        const int threads = 90_000, steps = 60;
        var table = new float[Ocean.Size];
        ocean.Table(hours / 6, table);
        var random = new Random(3);
        for (int n = 0; n < threads; n++)
        {
            var (latitude, longitude) = place(random.NextDouble() * width, random.NextDouble() * height);
            if (double.IsNaN(latitude) || latitude > 89 || !Oceans.Wet(latitude, longitude, grid)) continue;
            double x = (longitude - Ocean.West + 720) % 360 * 2, y = (latitude - Ocean.South) * 2, step = scale * .7 * 24 / steps;
            for (int s = 0; s < steps && y > 1 && y < Ocean.Rows - 2; s++)
            {
                double east = Mixed(0), north = Mixed(1), squeezed = 1 / Ocean.Stretch(y);
                float speed = (float)Math.Min(1, Math.Sqrt(east * east * squeezed * squeezed + north * north) * Ocean.Metres / 3600 / .4);   // 1 at 40 cm/s and more
                var (px, py) = spot(Ocean.South + y / 2, Ocean.West + x / 2);
                Add(px * Fine, py * Fine, Vector3.Lerp(new(.05f, .30f, .42f), new(.35f, .80f, .85f), speed), (.03f + .16f * speed) * s / steps);
                x = (x + east * step + Ocean.Columns) % Ocean.Columns;
                y += north * step;
            }

            // One of the current's two numbers, between the four places around the thread's end.
            double Mixed(int which)
            {
                int at = ((int)y * Ocean.Stride + (int)x) * 4 + which, above = at + Ocean.Stride * 4;
                double right = x - (int)x, up = y - (int)y;
                return (table[at] * (1 - right) + table[at + 4] * right) * (1 - up) + (table[above] * (1 - right) + table[above + 4] * right) * up;
            }
        }
    }

    /// <summary>Draws a ball, lit from the upper left, over everything that is there.</summary>
    /// <param name="latitude">Where, in degrees north.</param>
    /// <param name="longitude">And east.</param>
    /// <param name="size">Its radius, in pixels.</param>
    /// <param name="colour">Its colour.</param>
    public void Ball(double latitude, double longitude, double size, Vector3 colour)
    {
        double r = size * Fine;
        var (cx, cy) = spot(latitude, longitude);
        for (int y = (int)(cy * Fine - r); y <= cy * Fine + r; y++)
            for (int x = (int)(cx * Fine - r); x <= cx * Fine + r; x++)
            {
                double dx = (x - cx * Fine) / r, dy = (y - cy * Fine) / r, inside = 1 - dx * dx - dy * dy;
                if (!(inside >= 0) || x < 0 || y < 0 || x >= width * Fine || y >= height * Fine) continue;
                float lit = (float)(.50 + .62 * Math.Max(0, -.45 * dx - .60 * dy + .66 * Math.Sqrt(inside)));
                light[y * width * Fine + x] = new Vector4(colour * lit, 1) * (Full / Fine / Fine);
            }
    }

    /// <summary>So many toys on one pixel make it as bright as it gets. Of more only its colour becomes paler.</summary>
    const float Full = 10;

    /// <summary>Makes the picture smaller and writes it as a BMP file of 24 bits a pixel, which every program reads.</summary>
    /// <param name="path">The file; replaced when it exists.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Save(string path)
    {
        using var file = new BinaryWriter(File.Create(path));
        int size = width * 3 * height;
        file.Write("BM"u8);
        foreach (int number in new[] { 54 + size, 0, 54, 40, width, height }) file.Write(number);
        file.Write((short)1);
        file.Write((short)24);
        foreach (int number in new[] { 0, size, 5906, 5906, 0, 0 }) file.Write(number);
        var sea = new Vector3(.016f, .070f, .110f);
        for (int y = height - 1; y >= 0; y--)
            for (int x = 0; x < width; x++)
            {
                Vector4 sum = default;
                for (int dy = 0; dy < Fine; dy++)
                    for (int dx = 0; dx < Fine; dx++) sum += light[(y * Fine + dy) * width * Fine + x * Fine + dx];
                // The colour is the mean of all that is here; how much there is decides how bright it gets. So yellow stays yellow in a crowd.
                float crowd = sum.W / Full, pale = Math.Clamp((crowd - 1) / 6, 0, .55f);
                Vector3 colour = sum.W > 0 ? new Vector3(sum.X, sum.Y, sum.Z) / sum.W : sea;
                Vector3 final = Vector3.Lerp(sea, Vector3.Lerp(colour, Vector3.One, pale), MathF.Pow(Math.Min(1, crowd), .55f)) * 255;
                file.Write((byte)final.Z);
                file.Write((byte)final.Y);
                file.Write((byte)final.X);
            }
    }
}
