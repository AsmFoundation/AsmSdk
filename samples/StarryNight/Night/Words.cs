using System.Numerics;
using SkiaSharp;

namespace Night;

/// <summary>A word of the picture: which name, on which line, and where it begins there.</summary>
/// <param name="Line">The line's number.</param>
/// <param name="At">Pixels from the line's beginning.</param>
/// <param name="Name">The name of the color that is there.</param>
readonly record struct Word(int Line, float At, Name Name);

/// <summary>Repaints a painting in words: first it finds them, then it writes them.</summary>
sealed class Words
{
    /// <summary>How high a letter is, in pixels.</summary>
    public const int Letter = 9;

    /// <summary>The words, line after line.</summary>
    public List<Word> All { get; } = [];
    /// <summary>What SQLite was asked: a color, and how long its name may be.</summary>
    public List<(Vector3 Wanted, float Room)> Questions { get; } = [];

    readonly Painting painting;
    readonly List<Vector2[]> lines;

    /// <summary>Finds a word for every piece of every line.</summary>
    /// <param name="painting">The painting.</param>
    /// <param name="lines">The lines, from <see cref="Lines.Cover"/>.</param>
    /// <param name="names">The names of the colors.</param>
    public Words(Painting painting, List<Vector2[]> lines, Names names)
    {
        this.painting = painting;
        this.lines = [.. lines.Select(Longer)];
        float shortest = names.Shortest, space = Letter * .36f;
        for (int n = 0; n < this.lines.Count; n++)
        {
            Vector2[] line = this.lines[n];
            // The light along the line, added up: so the mean of any piece of it is one subtraction.
            var sums = new Vector3[line.Length + 1];
            for (int i = 0; i < line.Length; i++) sums[i + 1] = sums[i] + painting.Light(line[i]);

            float length = (line.Length - 1) * Lines.Step, at = 0;
            string last = "";
            int first = All.Count;
            while (length - at >= shortest)
            {
                // How long the word is depends on the color, and the color on how long the word is. So the nearest eight for a word of middling
                // length are asked for, and of them the one is taken that fits its own piece best.
                var (wanted, room) = (Seen(at, Math.Min(7 * Letter, length - at)), length - at);
                Questions.Add((wanted, room));
                Name best = default;
                float off = float.MaxValue;
                foreach (Name name in names.Nearest(wanted, room))
                    if (name.Word != last && Vector3.Distance(name.Look, Seen(at, name.Width)) is var far && far < off) (best, off) = (name, far);
                // At a line's end only short names are left, and if none of them is like the color, a gap is better than a wrong word.
                if (off > .2f && room < 12 * Letter) break;
                All.Add(new Word(n, at, best));
                at += best.Width + space;
                last = best.Word;
            }

            // What is left over goes between the words, as a typesetter would do it.
            float more = Math.Min(1.5f * Letter, (length - at + space) / Math.Max(1, All.Count - first));
            for (int i = first; i < All.Count; i++) All[i] = All[i] with { At = All[i].At + more * (i - first + .5f) };

            // The color of a piece of the line.
            Vector3 Seen(float from, float width)
            {
                int start = (int)(from / Lines.Step), end = Math.Clamp((int)((from + width) / Lines.Step), start + 1, line.Length);
                Vector3 look = Names.Look((sums[end] - sums[start]) / (end - start));
                // From afar the eye mixes the words with the dark between them. Brighter and richer words make up for it.
                return new(Math.Min(1, look.X * 1.22f + .035f), look.Y * 1.7f, look.Z * 1.7f);
            }
        }
    }

    /// <summary>Lets a line go on for the height of a letter, straight ahead: there is room for so much between the lines' ends.</summary>
    Vector2[] Longer(Vector2[] line)
    {
        Vector2 step = (line[^1] - line[^4]) / 3;
        return [.. line, .. Enumerable.Range(1, (int)(Letter / Lines.Step)).Select(n => line[^1] + step * n).TakeWhile(painting.Has)];
    }

    /// <summary>Writes the words, each in the color it names.</summary>
    /// <param name="font">The font.</param>
    /// <param name="path">The PNG file; replaced when it exists.</param>
    /// <param name="part">Which part of the picture, in its pixels, or null for all of it.</param>
    /// <param name="zoom">How many times larger. Letters are drawn, not enlarged, so they stay sharp.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Save(SKFont font, string path, SKRect? part = null, float zoom = 1)
    {
        SKRect seen = part ?? new SKRect(0, 0, Painting.Width, painting.Height);
        using var page = new SKBitmap((int)(seen.Width * zoom), (int)(seen.Height * zoom));
        using (var canvas = new SKCanvas(page))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            canvas.Clear(new SKColor(0x05, 0x07, 0x0f));
            canvas.Scale(zoom);
            canvas.Translate(-seen.Left, -seen.Top);
            foreach (Word word in All)
            {
                using SKTextBlob letters = SKTextBlob.CreateRotationScale(word.Name.Word, font, Turned(word, font))!;
                paint.Color = word.Name.Color;
                canvas.DrawText(letters, 0, 0, paint);
            }
        }
        using SKData file = page.Encode(SKEncodedImageFormat.Png, 100);
        using FileStream stream = File.Create(path);
        file.SaveTo(stream);
    }

    /// <summary>Finds a place for each letter of a word: in the middle of its piece of the line, and turned as the line goes there.</summary>
    /// <param name="word">The word.</param>
    /// <param name="font">The font.</param>
    /// <returns>For every letter how it is turned, and where the left end of its base line is.</returns>
    SKRotationScaleMatrix[] Turned(Word word, SKFont font)
    {
        Vector2[] line = lines[word.Line];
        float[] widths = font.GetGlyphWidths(word.Name.Word);
        var places = new SKRotationScaleMatrix[widths.Length];
        float at = word.At;
        for (int n = 0; n < places.Length; n++)
        {
            float middle = Math.Min((at + widths[n] / 2) / Lines.Step, line.Length - 1.001f);
            int i = (int)middle;
            // The line's points are a pixel and a half apart: over six of them a letter turns smoothly.
            Vector2 along = Vector2.Normalize(line[Math.Min(line.Length - 1, i + 3)] - line[Math.Max(0, i - 3)]), down = new(-along.Y, along.X);
            Vector2 spot = Vector2.Lerp(line[i], line[i + 1], middle - i) - along * (widths[n] / 2) + down * (Letter / 2f);
            places[n] = new(along.X, along.Y, spot.X, spot.Y);
            at += widths[n];
        }
        return places;
    }
}
