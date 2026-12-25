using System.Text.Json;

namespace Samples.Tracing;

/// <summary>Writes a recording as one HTML file: the drawing, the source and the registers, with a slider through time.</summary>
public static class Report
{
    /// <summary>Fills the page <c>report.html</c>, which travels inside this program, with one recording.</summary>
    /// <param name="recording">What ran.</param>
    /// <param name="listing">Its source.</param>
    /// <param name="paths">The numbers' ways.</param>
    /// <param name="title">The page's title.</param>
    /// <returns>The page. It needs no other file and no network.</returns>
    public static string Write(Recording recording, Listing listing, IReadOnlyList<NumberPath> paths, string title)
    {
        var colors = Picture.Colors([.. paths.Select(p => p.Number).Distinct()]);
        int[] registers = [.. paths.SelectMany(p => p.Stays).Select(s => s.Place.Register).Where(r => r >= 0).Distinct().Order()];
        int[] lines = [.. Enumerable.Range(0, recording.Length).Select(step => listing.LineOf(recording.Offset(step)))];
        int first = lines.Where(l => l > 0).Min(), last = lines.Max();
        int lost = paths.Where(p => p.LostAt >= 0).Select(p => p.LostAt).DefaultIfEmpty(-1).Min();
        string data = JsonSerializer.Serialize(new
        {
            width = Picture.Width, left = Picture.Left, right = Picture.Right, top = Picture.Top, bottom = Picture.Bottom,
            // The slider starts where something went wrong, or else in the middle.
            start = lost >= 0 ? lost : recording.Length / 2,
            first,
            steps = lines.Select((line, step) => new { line, text = recording.Text(step) }),
            source = Enumerable.Range(first, last - first + 1).Select(n => new object[] { n, listing.Line(n) }),
            registers,
            values = Enumerable.Range(0, recording.Length + 1).Select(step => registers.SelectMany(r => Enumerable.Range(0, 4).Select(lane => recording.Value(step, new Place(r, lane))))),
            colors = colors.ToDictionary(c => c.Key.ToString(), c => c.Value),
        });
        using var page = new StreamReader(typeof(Report).Assembly.GetManifestResourceStream("report.html")!);
        return page.ReadToEnd().Replace("TITLE", title).Replace("PICTURE", Picture.Draw(recording, listing, paths, colors)).Replace("DATA", data.Replace("</", "<\\/"));
    }
}
