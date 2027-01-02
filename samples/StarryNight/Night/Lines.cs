using System.Numerics;

namespace Night;

/// <summary>
/// The lines on which the words are written. They follow the brushstrokes, and they lie evenly side by side: a new one begins next to an old
/// one, and ends where it would come too near to another (Jobard and Lefer, 1997, https://doi.org/10.1007/978-3-7091-6876-9_5).
/// </summary>
sealed class Lines
{
    /// <summary>Pixels from one point of a line to the next.</summary>
    public const float Step = 1.5f;

    readonly Painting painting;
    readonly float apart, nearest;
    // All points so far, and a grid of cells: each cell knows its latest point, and each point the one before it in the same cell.
    readonly List<Vector2> points = [];
    readonly List<int> before = [];
    readonly int[] latest;
    readonly float cell;
    readonly int cells;
    readonly Random random = new(5);

    /// <summary>Gets ready to draw lines.</summary>
    /// <param name="painting">The painting whose strokes they follow.</param>
    /// <param name="apart">How far from its neighbours a line begins, in pixels.</param>
    /// <param name="nearest">How near it may come to them later: no less than a letter's height, or the words would touch.</param>
    Lines(Painting painting, float apart, float nearest)
    {
        (this.painting, this.apart, this.nearest) = (painting, apart, nearest);
        cell = apart / 2;
        cells = (int)(Painting.Width / cell) + 2;
        latest = new int[cells * ((int)(painting.Height / cell) + 2)];
        Array.Fill(latest, -1);
    }

    /// <summary>Covers a painting with lines.</summary>
    /// <param name="painting">The painting.</param>
    /// <param name="apart">How far from its neighbours a line begins, in pixels.</param>
    /// <param name="nearest">How near it may come to them later.</param>
    /// <param name="shortest">Shorter lines are left out: no word would fit.</param>
    /// <returns>The lines, each from left to right as far as its strokes let it, with a point every <see cref="Step"/> pixels.</returns>
    public static List<Vector2[]> Cover(Painting painting, float apart, float nearest, float shortest)
    {
        var all = new Lines(painting, apart, nearest);
        var lines = new List<Vector2[]>();
        for (int n = 0, done = 0; n < 20_000; n++)
        {
            Try(new(all.random.NextSingle() * (Painting.Width - 1), all.random.NextSingle() * (painting.Height - 1)));
            // Then beside everything there is, until no space is left. After that only a gap somewhere else can take one more.
            for (; done < all.points.Count; done += 4)
            {
                Vector2 point = all.points[done], along = painting.Stroke(point), side = new(-along.Y, along.X);
                Try(point + side * apart * 1.001f);
                Try(point - side * apart * 1.001f);
            }
        }
        return lines;

        void Try(Vector2 start)
        {
            if (!painting.Has(start) || !all.Free(start, apart)) return;
            Vector2[] line = all.Grow(start);
            if (line.Length * Step < shortest) return;
            lines.Add(line);
            foreach (Vector2 point in line) all.Keep(point);
        }
    }

    /// <summary>Is there no point of a finished line near a spot?</summary>
    /// <param name="spot">The spot.</param>
    /// <param name="distance">What counts as near, in pixels.</param>
    bool Free(Vector2 spot, float distance)
    {
        int reach = (int)(distance / cell) + 1, x = (int)(spot.X / cell), y = (int)(spot.Y / cell);
        for (int row = Math.Max(0, y - reach); row <= y + reach && row < latest.Length / cells; row++)
            for (int column = Math.Max(0, x - reach); column <= x + reach && column < cells; column++)
                for (int k = latest[row * cells + column]; k >= 0; k = before[k])
                    if (Vector2.DistanceSquared(points[k], spot) < distance * distance) return false;
        return true;
    }

    /// <summary>Adds a point of a finished line to the grid.</summary>
    /// <param name="point">The point.</param>
    void Keep(Vector2 point)
    {
        int at = (int)(point.Y / cell) * cells + (int)(point.X / cell);
        before.Add(latest[at]);
        latest[at] = points.Count;
        points.Add(point);
    }

    /// <summary>Follows the stroke through a spot in both directions.</summary>
    /// <param name="start">The spot.</param>
    /// <returns>The line's points, in the order in which it is read.</returns>
    Vector2[] Grow(Vector2 start)
    {
        // Text may lean past the vertical, but not stand on its head. Each line gives up at an angle of its own, or around every star all
        // lines would end at the same hour of the clock.
        float lean = -.62f * random.NextSingle();
        Vector2 along = painting.Stroke(start);
        if (along.X < 0) along = -along;
        List<Vector2> back = Follow(-1), line = Follow(1);
        back.Reverse();
        return [.. back, start, .. line];

        List<Vector2> Follow(int way)
        {
            var found = new List<Vector2>();
            Vector2 spot = start, read = along;
            while (true)
            {
                // The middle of a step knows better than its beginning where a curve goes.
                Vector2 middle = spot + read * (way * Step / 2);
                if (!painting.Has(middle)) return found;
                Vector2 next = painting.Stroke(middle);
                if (Vector2.Dot(next, read) < 0) next = -next;
                if (Vector2.Dot(next, read) < .8f || next.X < lean) return found;
                spot += next * (way * Step);
                if (!painting.Has(spot) || !Free(spot, nearest)) return found;
                found.Add(spot);
                // A spiral would come back to itself for ever.
                if (found.Count > 4000) return found;
                read = next;
            }
        }
    }
}
