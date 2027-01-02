using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Night;
using SkiaSharp;

// Repaints The Starry Night in words. Every word is the name of the color it stands on, and it lies where a brushstroke lay. SQLite knows the
// names, and a function written in assembly tells it which one is nearest (../../Colors/Vec).
//
//   dotnet run -c Release                          fetches the painting, and writes starry-night.png and its moon, moon.png
//   dotnet run -c Release -- photo.jpg             the same with a picture of your own: photo-words.png
//   dotnet run -c Release -- photo.jpg 1720 1795 4       and what is around that spot of it, four times as large: photo-detail.png
//   dotnet run -c Release -- check [photo.jpg]     the function in assembly and twice in C#: do they write the same picture?
//   dotnet run -c Release -- race [9]              how long they take, in nine rounds
const string night = "starry-night.jpg";
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;      // numbers look the same in every country
string command = args.Length > 0 && args[0] is "check" or "race" ? args[0] : "paint";
string file = args.Skip(command == "paint" ? 0 : 1).FirstOrDefault(argument => !int.TryParse(argument, out _)) ?? night;
int[] numbers = [.. args.Where(argument => int.TryParse(argument, out _)).Select(int.Parse)];
bool own = file != night;
if (own && !File.Exists(file))
{
    Console.Error.WriteLine($"There is no picture {file}.");
    return 1;
}
if (!own) await Fetch(night);

// The font is Archivo Black, condensed, with no more than the letters of the names. Its capitals are 0.686 of its size high.
using var font = new SKFont(SKTypeface.FromFile(Path.Combine(AppContext.BaseDirectory, "words.ttf")), Words.Letter / .686f) { Edging = SKFontEdging.Antialias, Subpixel = true };
var clock = Stopwatch.StartNew();
// The photo of the real painting has a border. And at its lower end there is the village, in strokes too small for words.
Painting painting = own ? new(file, 0, 1, Words.Letter) : new(night, .012f, .87f, Words.Letter);
List<Vector2[]> lines = Lines.Cover(painting, 1.2f * Words.Letter, Words.Letter + .2f, 3.3f * Words.Letter);
if (command == "check") Contest.Check(painting, lines, font);
else if (command == "race") Contest.Race(painting, lines, font, numbers is [var rounds] ? rounds : 9);
else
{
    using var names = new Names("assembly", font);
    var words = new Words(painting, lines, names);
    string name = Path.ChangeExtension(file, null), picture = own ? $"{name}-words.png" : "starry-night.png";
    words.Save(font, picture);
    // The moon, or any other spot, near enough to read it.
    if (numbers is [var x, var y, var zoom]) words.Save(font, $"{name}-detail.png", new SKRect(x - 800f / zoom, y - 550f / zoom, x + 800f / zoom, y + 550f / zoom), zoom);
    else if (!own) words.Save(font, "moon.png", SKRect.Create(2170, 90, 640, 440), 2.5f);
    Console.WriteLine($"{picture}: {words.All.Count:N0} words on {lines.Count:N0} strokes, {words.All.Select(word => word.Name.Word).Distinct().Count()} of {names.Count} names, {clock.Elapsed.TotalSeconds:F1} seconds");
    Console.WriteLine("most often: " + string.Join(", ", words.All.GroupBy(word => word.Name.Word).OrderByDescending(group => group.Count()).Take(8).Select(group => $"{group.Key.ToLowerInvariant()} ({group.Count()})")));
}
return 0;

/// <summary>Fetches the painting from Wikimedia Commons, if it is not there yet. It is in the public domain.</summary>
/// <param name="path">Where to put it.</param>
/// <exception cref="HttpRequestException">The server did not answer.</exception>
static async Task Fetch(string path)
{
    if (File.Exists(path)) return;
    using var web = new HttpClient();
    web.DefaultRequestHeaders.UserAgent.ParseAdd("AsmSdk-sample/1.0 (https://github.com/AsmFoundation/AsmSdk)");       // the server wants to know who asks
    await File.WriteAllBytesAsync(path, await web.GetByteArrayAsync("https://upload.wikimedia.org/wikipedia/commons/thumb/e/ea/Van_Gogh_-_Starry_Night_-_Google_Art_Project.jpg/1920px-Van_Gogh_-_Starry_Night_-_Google_Art_Project.jpg"));
}
