// live - a picture drawn by assembly that you change while it runs.
//
//   dotnet run --project samples/Live/Host                         in the terminal; Ctrl+C ends it
//   dotnet run --project samples/Live/Host -- --frames shots 250   ten seconds as pictures (.ppm)
//
// Open samples/Live/Scene/scene.asm in an editor beside it, change a line, save. Scene.cs has the
// part that makes it possible; this file moves the balls and puts the pixels on the screen.
using System.Diagnostics;
using System.Reflection;
using System.Text;
using Samples.Live;

string folder = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "SceneFolder").Value!;
string? shots = null;
int limit = int.MaxValue;
switch (args)
{
    case []: break;
    case ["--frames", string to, string count] when int.TryParse(count, out limit): shots = Directory.CreateDirectory(to).FullName; break;
    default:
        Console.Error.WriteLine("usage: live [--frames <folder> <count>]");
        return 2;
}

if (shots is null && Console.IsOutputRedirected)
{
    Console.Error.WriteLine("live draws in a terminal; use --frames <folder> <count> for pictures");
    return 2;
}

// Two pixels a character: the upper half block's color is the upper pixel, its background the lower.
int width = shots is null ? Math.Max(Console.WindowWidth / 4 * 4, 16) : 960;
int height = shots is null ? Math.Max((Console.WindowHeight - 2) * 2, 16) : 540;
bool stopped = false;
Console.CancelKeyPress += (_, press) => { press.Cancel = true; stopped = true; };
Console.OutputEncoding = Encoding.UTF8;

using var scene = new Scene(folder);
unsafe
{
    // What the scene draws. It lives here and not in the library, so it survives every new version.
    float[] state = [0, (float)height / width, 0.30f, 0.20f, 0.70f, 0.35f, 0.45f, 0.40f, 0.60f, 0.15f, 0.20f, 0.42f];
    float[] speed = [0.11f, 0.07f, -0.09f, 0.10f, 0.08f, -0.12f, -0.12f, -0.06f, 0.05f, 0.09f];
    var pixels = new uint[width * height];
    var text = new StringBuilder();
    if (shots is null) Console.Write("\e[2J\e[?25l");        // clears the screen and hides the cursor
    else Console.WriteLine("building scene.asm");

    while (scene.Version == 0 && !stopped)                   // the first build, which may restore packages
    {
        if (scene.TakeNewVersion() && scene.Error is { } message) { Console.Error.WriteLine(message); return 1; }
        Thread.Sleep(5);
    }

    var clock = Stopwatch.StartNew();
    double last = 0;
    for (int frame = 0; frame < limit && !stopped; frame++)
    {
        if (scene.TakeNewVersion() && shots is not null)
        {
            Console.WriteLine(scene.Error is { } message ? $"frame {frame}: {message}" : $"frame {frame}: version {scene.Version}, {scene.Delay.TotalMilliseconds:0} ms after the save, at {state[0]:0.00} s");
        }

        // Pictures come 25 to a second, in real time. A terminal gets 60, or fewer when it is slow to take them.
        while (clock.Elapsed.TotalSeconds < (shots is null ? last + 1 / 60.0 : frame * 0.04)) Thread.Sleep(1);
        double now = clock.Elapsed.TotalSeconds;
        Move(state, speed, shots is null ? (float)Math.Min(now - last, 0.1) : 0.04f);
        last = now;
        fixed (uint* p = pixels)
        fixed (float* s = state)
        {
            scene.Frame(p, width, height, s);
        }

        if (shots is null) Draw(pixels, width, height, text, scene);
        else Save(Path.Combine(shots, $"{frame:0000}.ppm"), pixels, width, height);
    }

    if (shots is null) Console.Write("\e[0m\e[?25h\n");      // the terminal as it was
}

return 0;

/// <summary>Moves the clock and the balls, which turn back at the frame's edges.</summary>
/// <param name="state">The scene's state, changed in place: see scene.asm.</param>
/// <param name="speed">Each coordinate's speed, in frame widths a second; its sign changes at an edge.</param>
/// <param name="seconds">How much time passes.</param>
static void Move(float[] state, float[] speed, float seconds)
{
    state[0] += seconds;
    for (int i = 0; i < speed.Length; i++)
    {
        float edge = i % 2 == 0 ? 1 : state[1];
        state[2 + i] += speed[i] * seconds;
        if (state[2 + i] < 0.05f || state[2 + i] > edge - 0.05f) speed[i] = MathF.CopySign(speed[i], edge / 2 - state[2 + i]);
    }
}

/// <summary>Puts a frame on the terminal, with the scene's state under it.</summary>
/// <param name="pixels">The frame, 0x00RRGGBB a pixel.</param>
/// <param name="width">Pixels a row: characters a line.</param>
/// <param name="height">Rows; two make a line.</param>
/// <param name="text">A builder to use again, so that a frame allocates nothing large.</param>
/// <param name="scene">For the status line.</param>
static void Draw(uint[] pixels, int width, int height, StringBuilder text, Scene scene)
{
    // Between these two marks (2026: "synchronized output") a terminal holds the picture back until all of it
    // has come, and so never shows halves of two frames. One that does not know them goes on as before.
    text.Clear().Append("\e[?2026h\e[H");
    (uint upper, uint lower) = (uint.MaxValue, uint.MaxValue);       // the colors the terminal has now
    for (int y = 0; y + 1 < height; y += 2)
    {
        for (int x = 0; x < width; x++)
        {
            uint a = pixels[y * width + x], b = pixels[(y + 1) * width + x];
            if (a != upper) text.Append($"\e[38;2;{a >> 16 & 255};{a >> 8 & 255};{a & 255}m");
            if (b != lower) text.Append($"\e[48;2;{b >> 16 & 255};{b >> 8 & 255};{b & 255}m");
            (upper, lower) = (a, b);
            text.Append('▀');
        }

        text.Append("\e[0m\n");
        (upper, lower) = (uint.MaxValue, uint.MaxValue);
    }

    string status = scene.Error ?? (scene.Version == 1 ? "scene.asm: save it to change the picture" : $"scene.asm: version {scene.Version}, on the screen {scene.Delay.TotalMilliseconds:0} ms after the save");
    text.Append(status.Length < width ? status : status[..width]).Append("\e[K\e[?2026l");
    Console.Write(text);
}

/// <summary>Writes a frame as a PPM picture, the simplest format that ffmpeg and image programs read.</summary>
/// <param name="path">The file.</param>
/// <param name="pixels">The frame, 0x00RRGGBB a pixel.</param>
/// <param name="width">Pixels a row.</param>
/// <param name="height">Rows.</param>
/// <exception cref="IOException">The file cannot be written.</exception>
static void Save(string path, uint[] pixels, int width, int height)
{
    byte[] head = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"), file = new byte[head.Length + 3 * pixels.Length];
    head.CopyTo(file, 0);
    for (int i = 0, o = head.Length; i < pixels.Length; i++)
    {
        file[o++] = (byte)(pixels[i] >> 16);
        file[o++] = (byte)(pixels[i] >> 8);
        file[o++] = (byte)pixels[i];
    }

    File.WriteAllBytes(path, file);
}
