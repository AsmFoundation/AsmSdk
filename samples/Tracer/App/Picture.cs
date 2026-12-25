using System.Globalization;
using System.Text;

namespace Samples.Tracing;

/// <summary>Draws the paths of a recording: time runs to the right, every lane of every register is a row.</summary>
/// <remarks>The drawing is plain SVG with no script, so a failing test can leave it behind as a file.</remarks>
public static class Picture
{
    /// <summary>The drawing's size and the part of it that belongs to the registers; the page's script needs it to follow the pointer.</summary>
    public const int Width = 1120, Height = 600, Left = 92, Right = 1028, Top = 74, Bottom = 584;

    /// <summary>The colors of the numbers, smallest to largest; the ones in between are mixed.</summary>
    private static readonly int[] s_ramp = [0x8a6cff, 0x3f8cff, 0x17b8c8, 0x2fdc93, 0xc9ea4a, 0xffc53d, 0xff8a4c, 0xff5470];

    /// <summary>Draws every path of a recording.</summary>
    /// <param name="recording">What ran.</param>
    /// <param name="listing">Where each instruction stands in the source: the source's paragraphs become the picture's parts.</param>
    /// <param name="paths">The numbers' ways.</param>
    /// <param name="colors">Each number's color, from <see cref="Colors"/>.</param>
    /// <returns>The SVG element.</returns>
    public static string Draw(Recording recording, Listing listing, IReadOnlyList<NumberPath> paths, IReadOnlyDictionary<int, string> colors)
    {
        var svg = new StringBuilder();
        void Add(FormattableString text) => svg.Append(text.ToString(CultureInfo.InvariantCulture)).Append('\n');

        int[] registers = Rows(paths);
        double pitch = (Bottom - Top) / (registers.Length * 4 + (registers.Length - 1) * 1.1);
        double X(double step) => Left + (Right - Left) * step / recording.Length;
        double Y(Place place) => place.Register < 0
            ? Top + (place.Lane + 0.5) * (Bottom - Top) / 16
            : Top + (Array.IndexOf(registers, place.Register) * 5.1 + place.Lane + 0.5) * pitch;

        Add($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {Width} {Height}\" font-family=\"'Martian Mono',Consolas,monospace\">");
        Add($"<rect width=\"{Width}\" height=\"{Height}\" fill=\"#041716\"/>");
        foreach (int r in registers) Add($"<rect x=\"{Left}\" y=\"{Y(new Place(r, 0)) - pitch / 2:0.0}\" width=\"{Right - Left}\" height=\"{pitch * 4:0.0}\" fill=\"#0a2422\"/>");

        // A paragraph of the source is a part of the picture, named by its first comment.
        foreach (var part in Enumerable.Range(0, recording.Length).GroupBy(step => listing.Paragraph(listing.LineOf(recording.Offset(step)))).Where(g => g.Key.Length > 0))
        {
            double from = X(part.First()), to = X(part.Last() + 1);
            Add($"<path d=\"M{from:0.0} {Top - 48}V{Bottom}\" stroke=\"#1c4a45\"/>");
            string[] lines = Wrap(part.Key, Math.Min(24, (int)((to - from - 10) / 7.0)));
            for (int i = 0; i < lines.Length; i++) Add($"<text x=\"{from + 8:0.0}\" y=\"{Top - 36 + i * 16}\" font-family=\"Archivo,'Segoe UI',sans-serif\" font-size=\"13.5\" fill=\"#8fb8b1\">{lines[i]}</text>");
        }

        // The ribbons: each drawn twice, first a little wider in the ground's color, so that crossings read as over and under.
        foreach (var path in paths.OrderBy(p => p.LostAt >= 0).ThenBy(p => p.Number))
        {
            string d = Ribbon(path, recording.Length, X, Y);
            Add($"<g data-number=\"{path.Number}\"><title>{path.Number}</title><path d=\"{d}\" fill=\"none\" stroke=\"#0a2422\" stroke-width=\"9\"/><path d=\"{d}\" fill=\"none\" stroke=\"{colors[path.Number]}\" stroke-width=\"5.6\" stroke-linecap=\"round\"/></g>");
        }

        foreach (int r in registers) Add($"<text x=\"{Left + 6}\" y=\"{Y(new Place(r, 0)) - pitch / 2 - 3:0.0}\" font-size=\"12\" fill=\"#a9cfc8\" stroke=\"#041716\" stroke-width=\"5\" stroke-linejoin=\"round\" paint-order=\"stroke\">xmm{r}</text>");
        foreach (var path in paths)
        {
            Add($"<text data-number=\"{path.Number}\" x=\"{Left - 18}\" y=\"{Y(path.Stays[0].Place) + 7:0.0}\" text-anchor=\"end\" font-size=\"20\" fill=\"{colors[path.Number]}\">{path.Number}</text>");
            if (path.LostAt < 0) Add($"<text data-number=\"{path.Number}\" x=\"{Right + 18}\" y=\"{Y(path.Stays[^1].Place) + 7:0.0}\" font-size=\"20\" fill=\"{colors[path.Number]}\">{path.Number}</text>");
        }

        foreach (var lost in paths.Where(p => p.LostAt >= 0).GroupBy(p => p.LostAt))
        {
            double x = X(lost.Key + 1);
            foreach (var path in lost)
            {
                double y = Y(path.Stays[^1].Place);
                Add($"<circle cx=\"{x:0.0}\" cy=\"{y:0.0}\" r=\"8.5\" fill=\"#041716\" stroke=\"#fff\" stroke-width=\"2\"/><path d=\"M{x - 3.5:0.0} {y - 3.5:0.0}l7 7m0-7l-7 7\" stroke=\"#fff\" stroke-width=\"2.5\"/>");
            }

            // The message stands beside the crosses, on whichever side has the room.
            int line = listing.LineOf(recording.Offset(lost.Key));
            double box = x + 24 + 360 < Right ? x + 24 : x - 24 - 352, top = lost.Average(p => Y(p.Stays[^1].Place)) - 31;
            Add($"<rect x=\"{box:0.0}\" y=\"{top:0.0}\" width=\"352\" height=\"62\" rx=\"5\" fill=\"#fff\"/>");
            Add($"<text x=\"{box + 14:0.0}\" y=\"{top + 26:0.0}\" font-family=\"Archivo,'Segoe UI',sans-serif\" font-size=\"19\" font-weight=\"700\" fill=\"#062f2e\">Line {line} wrote over {lost.Count()} number{(lost.Count() == 1 ? "" : "s")}</text>");
            Add($"<text x=\"{box + 14:0.0}\" y=\"{top + 49:0.0}\" font-size=\"13.5\" fill=\"#062f2e\">{listing.Code(line)}</text>");
        }

        return svg.Append("</svg>").ToString();
    }

    /// <summary>A color for every number, by its place in rising order.</summary>
    /// <param name="numbers">The numbers.</param>
    /// <returns>Colors as <c>#rrggbb</c>.</returns>
    public static Dictionary<int, string> Colors(IReadOnlyCollection<int> numbers) =>
        numbers.Order().Select((n, i) => (n, i)).ToDictionary(x => x.n, x => Mix(x.i / (double)Math.Max(1, numbers.Count - 1)));

    /// <summary>A color on the ramp: 0 for the smallest number, 1 for the largest.</summary>
    private static string Mix(double t)
    {
        double at = t * (s_ramp.Length - 1);
        int i = Math.Min((int)at, s_ramp.Length - 2);
        int Channel(int shift) => (int)Math.Round((s_ramp[i] >> shift & 255) * (1 - (at - i)) + (s_ramp[i + 1] >> shift & 255) * (at - i));
        return $"#{Channel(16):x2}{Channel(8):x2}{Channel(0):x2}";
    }

    /// <summary>One number's way as an SVG path: level while it stays, a soft curve where it moves.</summary>
    private static string Ribbon(NumberPath path, int length, Func<double, double> x, Func<Place, double> y)
    {
        const double Soft = 4.5;                            // steps a curve may take to either side of a move
        var stays = path.Stays;
        var d = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"M{x(0) - 12:0.0} {y(stays[0].Place):0.0}"));
        foreach (var (from, to) in stays.Zip(stays.Skip(1)))
        {
            double a = x(to.From - Math.Min(Soft, (from.To - from.From) / 2.0)), b = x(to.From + Math.Min(Soft, (to.To - to.From) / 2.0));
            d.Append(CultureInfo.InvariantCulture, $"L{a:0.0} {y(from.Place):0.0}C{(a + b) / 2:0.0} {y(from.Place):0.0} {(a + b) / 2:0.0} {y(to.Place):0.0} {b:0.0} {y(to.Place):0.0}");
        }

        return d.Append(CultureInfo.InvariantCulture, $"H{(path.LostAt >= 0 ? x(path.LostAt + 1) : x(length) + 12):0.0}").ToString();
    }

    /// <summary>The registers the numbers passed through, in the order that keeps the ribbons shortest.</summary>
    /// <remarks>Every order of up to eight registers is tried; more than that stay in the CPU's own order.</remarks>
    private static int[] Rows(IReadOnlyList<NumberPath> paths)
    {
        int[] used = [.. paths.SelectMany(p => p.Stays).Select(s => s.Place.Register).Where(r => r >= 0).Distinct().Order()];
        if (used.Length > 8) return used;
        var moves = new int[16, 16];                        // how many numbers went from one register to another
        foreach (var path in paths)
            foreach (var (from, to) in path.Stays.Zip(path.Stays.Skip(1)))
                if (from.Place.Register >= 0 && to.Place.Register >= 0) moves[from.Place.Register, to.Place.Register]++;
        return Orders(used).MinBy(order => order.SelectMany((from, a) => order.Select((to, b) => moves[from, to] * Math.Abs(a - b))).Sum())!;
    }

    /// <summary>Every order of a few items.</summary>
    private static IEnumerable<int[]> Orders(int[] items) => items.Length < 2 ? [items]
        : items.SelectMany((first, i) => Orders([.. items[..i], .. items[(i + 1)..]]).Select(rest => (int[])[first, .. rest]));

    /// <summary>Breaks a label into lines of a given width; a label with no room for its longest word is dropped.</summary>
    private static string[] Wrap(string text, int width)
    {
        var lines = new List<string> { "" };
        foreach (string word in text.Split(' '))
        {
            if (word.Length > width) return [];
            if (lines[^1].Length + word.Length + 1 > width && lines[^1].Length > 0) lines.Add("");
            lines[^1] = (lines[^1] + " " + word).Trim();
        }

        return [.. lines];
    }
}
