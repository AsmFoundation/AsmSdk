using System.Globalization;
using System.Numerics;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

// Carry (samples/Carry): assembly between two lines of C#, with one text for every CPU.
public sealed partial class ExampleGalleryTests
{
    /// <summary>
    /// One C# file adds numbers of twenty thousand digits with assembly in the middle, on this machine's processor: on ARM64
    /// that is the translation. The program itself compares its four ways, and here another way to compute the number
    /// compares the digits.
    /// </summary>
    [Fact]
    public void Carry_adds_in_four_ways_and_gets_the_right_digits()
    {
        CommandResult pack = sdk.PackInlineAssembly;
        Assert.True(pack.ExitCode == 0, pack.Tail());
        string folder = Directory.CreateDirectory(Path.Combine(RunFolder, "carry")).FullName;
        // --no-cache: the CLI remembers a file it has built, and does not know that the package was repacked.
        CommandResult run = sdk.DotnetCommandIn(folder, ["run", "--no-cache", "--file", Repo.Sample("Carry", "carry.cs"), "--", "100,000"]);
        Assert.True(run.ExitCode == 0, run.Tail());

        string digits = Fibonacci(100_000).ToString(CultureInfo.InvariantCulture);
        string[] lines = run.StdOut.ReplaceLineEndings("\n").Trim().Split('\n');
        Assert.Equal([string.Create(CultureInfo.InvariantCulture, $"Fibonacci number 100,000 has {digits.Length:N0} digits:"), $"{digits[..22]} ... {digits[^22..]}", ""], lines[..3]);
        Assert.Equal(["assembly", "C#, UInt128", "C#, ulong", "BigInteger"], lines[3..7].Select(line => line[..12].TrimEnd()));
        Assert.Equal("the assembly: machine code inside C#'s own", lines[^1]);
    }

    /// <summary>The page says of its own number how many digits it has, and how many parts of 64 bits.</summary>
    [Fact]
    public void Carry_page_tells_the_size_of_its_number()
    {
        BigInteger number = Fibonacci(500_000);
        string page = File.ReadAllText(Page("carry.md"));
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"Fibonacci number 500,000 has {number.ToString(CultureInfo.InvariantCulture).Length:N0} digits"), page);
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"has {(number.GetBitLength() + 63) / 64:N0} of them"), page);
    }

    /// <summary>A Fibonacci number by doubling: a few products instead of the program's hundred thousand sums.</summary>
    /// <param name="which">Its number, from 1.</param>
    /// <returns>The number.</returns>
    private static BigInteger Fibonacci(int which)
    {
        // For the bits of "which" that have been read, from the highest on: the number itself and the one behind it.
        BigInteger now = 0, next = 1;
        for (int bit = BitOperations.Log2((uint)which); bit >= 0; bit--)
        {
            (now, next) = (now * (2 * next - now), now * now + next * next);
            if ((which >> bit & 1) != 0) (now, next) = (next, now + next);
        }

        return now;
    }
}
