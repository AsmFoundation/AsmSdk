// ClearCheck - loads the effect of samples/Clear the way ffmpeg does, and holds its pictures against plain C#.
//
// Expected() below follows the published method (contrast limited adaptive histogram equalization) with the
// roundings of OpenCV's version of it, one pixel at a time. Every byte has to be the same. Both frames lie
// between two pages that may not be touched, so a step over their edges ends the process.
//
//   ClearCheck                       the check: prints one line and exits 0 when everything holds
//   ClearCheck <in> <out>            one picture of 1024 x 576 in raw BGRA, as Expected() makes it with the usual sliders
using System.Runtime.InteropServices;

internal static unsafe class ClearCheck
{
    /// <summary>The library's functions, by the names that frei0r gives them.</summary>
    private static readonly nint Library = NativeLibrary.Load("clear", typeof(ClearCheck).Assembly, null);

    private static readonly delegate* unmanaged<int> Init = (delegate* unmanaged<int>)NativeLibrary.GetExport(Library, "f0r_init");
    private static readonly delegate* unmanaged<void> Deinit = (delegate* unmanaged<void>)NativeLibrary.GetExport(Library, "f0r_deinit");
    private static readonly delegate* unmanaged<PluginInfo*, void> GetPluginInfo = (delegate* unmanaged<PluginInfo*, void>)NativeLibrary.GetExport(Library, "f0r_get_plugin_info");
    private static readonly delegate* unmanaged<SliderInfo*, int, void> GetSliderInfo = (delegate* unmanaged<SliderInfo*, int, void>)NativeLibrary.GetExport(Library, "f0r_get_param_info");
    private static readonly delegate* unmanaged<uint, uint, void*> Construct = (delegate* unmanaged<uint, uint, void*>)NativeLibrary.GetExport(Library, "f0r_construct");
    private static readonly delegate* unmanaged<void*, void> Destruct = (delegate* unmanaged<void*, void>)NativeLibrary.GetExport(Library, "f0r_destruct");
    private static readonly delegate* unmanaged<void*, double*, int, void> SetSlider = (delegate* unmanaged<void*, double*, int, void>)NativeLibrary.GetExport(Library, "f0r_set_param_value");
    private static readonly delegate* unmanaged<void*, double*, int, void> GetSlider = (delegate* unmanaged<void*, double*, int, void>)NativeLibrary.GetExport(Library, "f0r_get_param_value");
    private static readonly delegate* unmanaged<void*, double, byte*, byte*, void> Update = (delegate* unmanaged<void*, double, byte*, byte*, void>)NativeLibrary.GetExport(Library, "f0r_update");

    /// <summary>frei0r's f0r_plugin_info_t.</summary>
    private struct PluginInfo
    {
        public byte* Name, Author;
        public int Kind, Pixels, Frei0r, Major, Minor, Sliders;
        public byte* About;
    }

    /// <summary>frei0r's f0r_param_info_t.</summary>
    private struct SliderInfo
    {
        public byte* Name;
        public int Kind;
        public byte* About;
    }

    /// <summary>Runs the checks, or writes one expected picture.</summary>
    /// <param name="arguments">None, or a file to read and one to write.</param>
    /// <returns>0 when everything holds, 1 after the first thing that does not.</returns>
    private static int Main(string[] arguments)
    {
        if (arguments.Length == 2)
        {
            File.WriteAllBytes(arguments[1], Expected(File.ReadAllBytes(arguments[0]), 1024, 576, 0.3, 0.5));
            return 0;
        }

        if (Init() != 1) return Fail("the effect refuses this processor");
        PluginInfo info;
        GetPluginInfo(&info);
        if ((Text(info.Name), info.Kind, info.Pixels, info.Frei0r, info.Sliders) != ("Clear", 0, 0, 1, 2)) return Fail("the effect introduces itself wrongly");
        string[] sliders = new string[2];
        for (int i = 0; i < 2; i++)
        {
            SliderInfo slider;
            GetSliderInfo(&slider, i);
            sliders[i] = Text(slider.Name);
            if (slider.Kind != 1 || Text(slider.About).Length == 0) return Fail($"slider {i} is not a number with a description");
        }

        if (!sliders.SequenceEqual(["Contrast", "Color"])) return Fail($"the sliders are {string.Join(", ", sliders)}");
        foreach ((uint w, uint h) in new[] { (4u, 64u), (64u, 4u), (9u, 9u), (4096u, 2176u) })
        {
            if (Construct(w, h) != null) return Fail($"{w} x {h} is accepted, and it cannot do that size");
        }

        // Sizes that eight tiles fit into, and some that leave a rest; 64 x 64 fills its pages to both edges.
        (int W, int H)[] sizes = [(64, 64), (128, 72), (320, 184), (1024, 576), (100, 60), (322, 182), (8, 8), (12, 9)];
        (double Contrast, double Color)[] settings = [(0.3, 0.5), (1, 1), (0, 0), (0.05, 1), (0.9, 0.2)];
        long bytes = 0;
        string? wrong = null;
        // Several videos at the same time, as in a video editor.
        Parallel.ForEach(sizes, size =>
        {
            byte* given = Room(4 * size.W * size.H), made = Room(4 * size.W * size.H);
            void* effect = Construct((uint)size.W, (uint)size.H);
            double usual, moved;
            GetSlider(effect, &usual, 0);
            GetSlider(effect, &moved, 1);
            if ((usual, moved) != (0.3, 0.5)) wrong ??= $"the sliders start at {usual} and {moved}";
            for (int kind = 0; kind < 4; kind++)
            {
                byte[] picture = Picture(kind, size.W, size.H);
                foreach ((double contrast, double color) in settings)
                {
                    (double c, double t) = (contrast, color);
                    SetSlider(effect, &c, 0);
                    SetSlider(effect, &t, 1);
                    picture.CopyTo(new Span<byte>(given, picture.Length));
                    Update(effect, kind / 30.0, given, made);
                    byte[] expected = Expected(picture, size.W, size.H, contrast, color);
                    var got = new ReadOnlySpan<byte>(made, picture.Length);
                    if (!got.SequenceEqual(expected))
                    {
                        int at = got.CommonPrefixLength(expected);
                        wrong ??= $"{size.W} x {size.H}, picture {kind}, contrast {contrast}, color {color}: byte {at} is {got[at]}, not {expected[at]}";
                    }

                    if (!new ReadOnlySpan<byte>(given, picture.Length).SequenceEqual(picture)) wrong ??= "the effect wrote into the picture it was given";
                    Interlocked.Add(ref bytes, picture.Length);
                }
            }

            Destruct(effect);
        });
        Deinit();
        if (wrong is not null) return Fail(wrong);
        Console.WriteLine($"{sizes.Length * 4 * settings.Length} pictures, {bytes:N0} bytes, all of them right");
        return 0;
    }

    /// <summary>Says what went wrong.</summary>
    /// <param name="message">The check that failed.</param>
    /// <returns>The exit status, 1.</returns>
    private static int Fail(string message)
    {
        Console.Error.WriteLine($"FAILED: {message}");
        return 1;
    }

    /// <summary>A C string of the library's as a .NET one.</summary>
    /// <param name="text">Where it is, or null.</param>
    /// <returns>The text; empty for null.</returns>
    private static string Text(byte* text) => Marshal.PtrToStringUTF8((nint)text) ?? "";

    /// <summary>A picture to try, always the same one for the same arguments.</summary>
    /// <param name="kind">0: noise. 1: a murky gradient. 2: one color. 3: dark blocks on a bright ground, with the alpha channel in use.</param>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    /// <returns>Blue, green, red and alpha of every pixel.</returns>
    private static byte[] Picture(int kind, int width, int height)
    {
        var random = new Random(kind * 1000 + width);
        byte[] picture = new byte[4 * width * height];
        if (kind == 0)
        {
            random.NextBytes(picture);
            return picture;
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int light = kind switch { 1 => 60 + 80 * x / width + 40 * y / height + random.Next(12), 2 => 77, _ => (x / 7 + y / 5) % 3 == 0 ? 20 + random.Next(30) : 200 + random.Next(56) };
                Span<byte> pixel = picture.AsSpan(4 * (y * width + x), 4);
                pixel[0] = (byte)Math.Min(255, light + 45);
                pixel[1] = (byte)Math.Min(255, light + 30);
                pixel[2] = (byte)Math.Max(0, light - 40);
                pixel[3] = (byte)(kind == 3 ? x + y : 255);
            }
        }

        return picture;
    }

    /// <summary>The effect in plain C#: what the assembly has to make of a picture, byte for byte.</summary>
    /// <param name="given">Blue, green, red and alpha of every pixel.</param>
    /// <param name="width">The picture's width. Tiles are an eighth of it, rounded down; what is left over follows the last tile.</param>
    /// <param name="height">Its height, likewise.</param>
    /// <param name="contrast">The first slider, 0 to 1: ten times this is OpenCV's clipLimit.</param>
    /// <param name="color">The second slider, 0 to 1: how much of the average tint goes.</param>
    /// <returns>The new picture. Alpha is as it was.</returns>
    private static byte[] Expected(byte[] given, int width, int height, double contrast, double color)
    {
        int pixels = width * height;
        // 1. Color: every channel moves toward the brightness of the average pixel.
        float[] shares = [3735 / 32768f, 19235 / 32768f, 9798 / 32768f], average = new float[3];
        for (int c = 0; c < 3; c++)
        {
            long sum = 0;
            for (int i = 0; i < pixels; i++) sum += given[4 * i + c];
            average[c] = (float)sum / pixels;
        }

        float light = average[0] * shares[0] + average[1] * shares[1] + average[2] * shares[2];
        byte[] made = [.. given];
        byte[] grey = new byte[pixels];
        int[] move = [.. average.Select(a => (int)MathF.Round((light - a) * (float)color))];
        for (int i = 0; i < pixels; i++)
        {
            for (int c = 0; c < 3; c++) made[4 * i + c] = (byte)Math.Clamp(given[4 * i + c] + move[c], 0, 255);
            grey[i] = (byte)(made[4 * i] * 3735 + made[4 * i + 1] * 19235 + made[4 * i + 2] * 9798 + (1 << 14) >> 15);
        }

        // 2. Contrast: a curve for each of 8 x 8 tiles, from the brightness of its own pixels.
        int tileWidth = width / 8, tileHeight = height / 8, size = tileWidth * tileHeight, limit = Math.Max(1, (int)(contrast * 10 * size / 256));
        byte[,][] curves = new byte[8, 8][];
        for (int tile = 0; tile < 64; tile++)
        {
            int[] counts = new int[256];
            for (int y = 0; y < tileHeight; y++)
                for (int x = 0; x < tileWidth; x++) counts[grey[(tile / 8 * tileHeight + y) * width + tile % 8 * tileWidth + x]]++;
            int above = counts.Sum(n => Math.Max(0, n - limit)), rest = above % 256;
            for (int i = 0; i < 256; i++) counts[i] = Math.Min(counts[i], limit) + above / 256;
            if (rest > 0)
                for (int i = 0, step = 256 / rest; rest > 0; i += step, rest--) counts[i]++;
            float scale = 255f / size;
            int soFar = 0;
            curves[tile / 8, tile % 8] = [.. counts.Select(n => (byte)MathF.Round((soFar += n) * scale))];
        }

        // Each pixel follows the four curves around it, nearer ones more.
        for (int y = 0; y < height; y++)
        {
            (int up, int down, float below) = Between(y, tileHeight);
            for (int x = 0; x < width; x++)
            {
                (int left, int right, float beside) = Between(x, tileWidth);
                int old = grey[y * width + x];
                float upper = curves[up, left][old] * (1f - beside) + curves[up, right][old] * beside;
                float lower = curves[down, left][old] * (1f - beside) + curves[down, right][old] * beside;
                int step = (int)MathF.Round(upper * (1f - below) + lower * below) - old;
                for (int c = 0; c < 3; c++) made[4 * (y * width + x) + c] = (byte)Math.Clamp(made[4 * (y * width + x) + c] + step, 0, 255);
            }
        }

        return made;

        // The two tiles whose centers a position lies between, and how far it is on the way to the second.
        static (int First, int Second, float Way) Between(int at, int tile)
        {
            float place = at * (1f / tile) - 0.5f;
            int first = (int)MathF.Floor(place);
            return (Math.Clamp(first, 0, 7), Math.Min(first + 1, 7), place - first);
        }
    }

    /// <summary>Memory between two pages that may not be touched, with its end at the second one.</summary>
    /// <param name="bytes">How much is needed.</param>
    /// <returns>Where it begins.</returns>
    /// <exception cref="InvalidOperationException">The system refused to close the pages.</exception>
    private static byte* Room(int bytes)
    {
        nuint page = (nuint)Environment.SystemPageSize, pages = ((nuint)bytes + page - 1) / page;
        byte* room = (byte*)NativeMemory.AlignedAlloc((pages + 2) * page, page), end = room + (pages + 1) * page;
        return Close(room, page) && Close(end, page) ? end - bytes : throw new InvalidOperationException("a page could not be closed");
    }

    /// <summary>Closes one page to every access.</summary>
    /// <param name="page">Where it begins.</param>
    /// <param name="size">Its size.</param>
    /// <returns>Whether the system did it.</returns>
    private static bool Close(byte* page, nuint size) => OperatingSystem.IsWindows() ? VirtualProtect(page, size, 1, out _) != 0 : MemoryProtect(page, size, 0) == 0;

    /// <summary>Windows: 1 is PAGE_NOACCESS.</summary>
    [DllImport("kernel32", ExactSpelling = true)]
    private static extern int VirtualProtect(void* address, nuint size, uint protection, out uint old);

    /// <summary>Linux: 0 is PROT_NONE.</summary>
    [DllImport("libc", EntryPoint = "mprotect", ExactSpelling = true)]
    private static extern int MemoryProtect(void* address, nuint size, int protection);
}
