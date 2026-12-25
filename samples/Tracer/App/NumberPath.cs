namespace Samples.Tracing;

/// <summary>One stay of a number in one place.</summary>
/// <param name="From">The first step at which it was there.</param>
/// <param name="To">The step at which it left, or the end of the recording.</param>
/// <param name="Place">Where it was.</param>
public readonly record struct Stay(int From, int To, Place Place);

/// <summary>The way one number took through memory and registers, from the first instruction on.</summary>
/// <param name="Number">The number itself; the numbers must differ, or two ways cannot be told apart.</param>
/// <param name="Stays">Where it was, in order. Copies that led nowhere are left out.</param>
/// <param name="LostAt">The instruction that wrote over the last copy, or -1 when the number arrived.</param>
public sealed record NumberPath(int Number, IReadOnlyList<Stay> Stays, int LostAt)
{
    /// <summary>Follows every number of the input to the place it ended in, or to the instruction that destroyed it.</summary>
    /// <param name="recording">What ran.</param>
    /// <param name="numbers">The input, all different, before the function changed it.</param>
    /// <returns>One path a number, in the input's order. A number that ended in two places gives two paths.</returns>
    public static List<NumberPath> Follow(Recording recording, IReadOnlyList<int> numbers)
    {
        var memory = recording.Places().Where(p => p.Register < 0).ToArray();
        var paths = new List<NumberPath>();
        foreach (int number in numbers)
        {
            var arrived = memory.Where(p => recording.Value(recording.Length, p) == number).ToArray();
            foreach (var place in arrived) paths.Add(new(number, Back(recording, number, place, recording.Length), -1));
            if (arrived.Length > 0) continue;

            paths.Add(Lost(recording, number));
        }

        return paths;
    }

    /// <summary>The way of a number that never came back to memory, up to the instruction that ended it.</summary>
    /// <remarks>
    /// Old copies can lie around in registers for a long time. The one that matters is the newest: the copy the
    /// function made last was the one on its way, so whatever wrote over that copy is the mistake.
    /// </remarks>
    private static NumberPath Lost(Recording recording, int number)
    {
        for (int step = recording.Length; step > 0; step--)
        {
            var newest = recording.Touched(step - 1, written: true).Where(p => p.Register >= 0 && recording.Value(step, p) == number).ToArray();
            if (newest.Length == 0) continue;
            int end = step;
            while (end < recording.Length && recording.Value(end + 1, newest[0]) == number) end++;
            return new(number, Back(recording, number, newest[0], end), end);
        }

        // It never reached a register at all.
        return new(number, Back(recording, number, recording.Places().First(p => recording.Value(0, p) == number), 0), 0);
    }

    /// <summary>Walks from a place back to the first instruction, one instruction at a time.</summary>
    /// <remarks>An instruction that wrote the place took the number from a place it read, perhaps the same one.</remarks>
    private static List<Stay> Back(Recording recording, int number, Place place, int until)
    {
        var stays = new List<Stay>();
        int to = until;
        for (int step = until; step > 0; step--)
        {
            if (!recording.Touched(step - 1, written: true).Contains(place)) continue;
            var sources = recording.Touched(step - 1, written: false).Where(p => recording.Value(step - 1, p) == number).ToArray();
            if (sources.Length == 0 || sources.Contains(place)) continue;
            stays.Insert(0, new Stay(step, to, place));
            place = sources[0];
            to = step;
        }

        stays.Insert(0, new Stay(0, to, place));
        return stays;
    }
}
