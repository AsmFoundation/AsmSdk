using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// StarryNight (samples/StarryNight): a picture repainted in the names of its colors, which SQLite finds with the Colors example's extension.
// It has no page among the Examples; its README takes the page's place here. The painting itself comes from Wikimedia Commons, so the tests
// bring a picture of their own: rings of yellow and blue, which have a direction everywhere, as brushstrokes do.
public sealed partial class ExampleGalleryTests
{
    /// <summary>The sample's program, as <see cref="RunSample"/> wants it.</summary>
    private static readonly string[] Night = ["StarryNight", "Night", "bin", "Release", "net10.0", "Night.dll"];

    /// <summary>
    /// SQLite gets its function from the library in assembly and twice from C#, and with each of them the same words lie on the same
    /// strokes. Then the program paints the picture: as large as it promises, and in the names of the two colors that are in it.
    /// </summary>
    [Fact]
    public void StarryNight_writes_the_same_picture_in_assembly_and_csharp()
    {
        RequireSamples();
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "night")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "rings.bmp"), Rings(600, 400));

        CommandResult check = Command.Run("dotnet", [Repo.Sample(Night), "check", "rings.bmp"], folder);
        Assert.True(check.ExitCode == 0, $"exit {check.ExitCode}: {check.Output}");
        string words = Regex.Match(check.StdOut.Trim(), @"^equal: 3 versions, ([\d,]+) words$").Groups[1].Value;
        Assert.InRange(int.Parse(words, NumberStyles.AllowThousands, CultureInfo.InvariantCulture), 5_000, 12_000);

        CommandResult paint = Command.Run("dotnet", [Repo.Sample(Night), "rings.bmp"], folder);
        Assert.True(paint.ExitCode == 0, $"exit {paint.ExitCode}: {paint.Output}");
        Assert.StartsWith($"rings-words.png: {words} words on ", paint.StdOut);
        Assert.Matches(@"(?m)^most often: .*\bsky blue\b", paint.StdOut);
        Assert.Matches(@"(?m)^most often: .*\byellow\b", paint.StdOut);
        byte[] picture = File.ReadAllBytes(Path.Combine(folder, "rings-words.png"));
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], picture[..4]);
        Assert.Equal((2800, 1866), (BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(20))));
    }

    /// <summary>A picture that is not there is answered in one line, without a stack trace.</summary>
    [Fact]
    public void StarryNight_explains_a_picture_that_is_not_there()
    {
        RequireSamples();
        CommandResult run = RunSample(Night, "sunflowers.jpg");
        Assert.Equal(1, run.ExitCode);
        Assert.Equal("There is no picture sunflowers.jpg.", run.StdErr.Trim());
        Assert.Empty(run.StdOut);
    }

    /// <summary>A bitmap of rings around its middle: yellow and blue ones, and further out two kinds of blue.</summary>
    /// <param name="width">Its width in pixels, a multiple of 4, so that its rows need no padding.</param>
    /// <param name="height">Its height.</param>
    /// <returns>The file.</returns>
    private static byte[] Rings(int width, int height)
    {
        var file = new byte[54 + width * height * 3];
        "BM"u8.CopyTo(file);
        foreach (var (at, number) in new[] { (2, file.Length), (10, 54), (14, 40), (18, width), (22, height), (34, file.Length - 54) })
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), number);
        file[26] = 1;                                                       // one plane
        file[28] = 24;                                                      // of 24 bits a pixel
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double far = Math.Sqrt(Math.Pow(x - width / 2.0, 2) + Math.Pow(y - height / 2.0, 2));
                bool odd = (int)(far / 9) % 2 == 1;
                byte[] blueGreenRed = odd ? [150, 90, 30] : far < 150 ? [40, 200, 250] : [190, 130, 70];
                blueGreenRed.CopyTo(file, 54 + (y * width + x) * 3);
            }
        return file;
    }
}
