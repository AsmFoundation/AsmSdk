// Chart.cs - "Tea=12&Coffee=30.5" becomes a picture with two bars.
using System.Globalization;
using System.Text;

/// <summary>Draws bar charts as SVG. The same picture comes out of bars.linux.asm, character for character.</summary>
static class Chart
{
    const int Most = 16, Row = 34, Longest = 358;

    /// <summary>Draws one bar per name=value; the first is mint, the others teal, the longest 358 pixels.</summary>
    /// <param name="query">The link's part after the "?". Names may be coded as %41; a part without "=" is left out, and so is everything after the sixteenth bar.</param>
    /// <returns>The picture. The names are safe in it: "&lt;" and "&amp;" are written as entities.</returns>
    public static string Svg(string query)
    {
        var bars = new List<(string Name, string Value, long Thousandths)>();
        foreach (string part in query.Split('&'))
        {
            int equals = part.IndexOf('=');
            if (equals < 0 || bars.Count == Most) continue;
            string value = part[(equals + 1)..];
            int end = value.AsSpan().IndexOfAnyExcept("0123456789.");
            if (end >= 0) value = value[..end];
            decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number);
            bars.Add((Uri.UnescapeDataString(part[..equals].Replace('+', ' ')), value, (long)(number * 1000)));
        }

        long max = Math.Max(1, bars.Count == 0 ? 0 : bars.Max(b => b.Thousandths));
        var svg = new StringBuilder($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 720 {bars.Count * Row + 10}' font-family='sans-serif' font-size='15' fill='#5b6668'>");
        int y = 9;
        foreach ((string name, string value, long thousandths) in bars)
        {
            string safe = name.Replace("&", "&amp;").Replace("<", "&lt;");
            long width = thousandths * Longest / max + 1;
            svg.Append($"<text x='250' text-anchor='end' y='{y + 17}'>{safe}</text><rect x='262' height='24' rx='3' fill='#{(y == 9 ? "3eea8c" : "06706d")}' y='{y}' width='{width}'/><text x='{width + 270}' y='{y + 17}'>{value}</text>");
            y += Row;
        }

        return svg.Append("</svg>").ToString();
    }
}
