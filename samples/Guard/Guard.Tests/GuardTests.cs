using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Xunit;

namespace Samples.Guarding.Tests;

/// <summary>
/// The guard against functions whose mistakes are known: it has to name each one, say nothing about
/// the rest, and know which rules hold on the system it runs on.
/// </summary>
public sealed unsafe class GuardTests
{
    /// <summary>The functions of ../Suspects that this platform has.</summary>
    public static TheoryData<string> Names => [.. Suspects.Here()];

    /// <summary>
    /// The two halves of the point: every suspect returns the right count, so a test of the result
    /// passes, and the guard names exactly the mistake that was planted in it.
    /// </summary>
    /// <param name="name">The function under test.</param>
    [Theory]
    [MemberData(nameof(Names))]
    public void The_count_is_right_and_the_mistake_is_named(string name)
    {
        byte[] data = Suspects.Data();
        (uint count, IReadOnlyList<string> broken) = Suspects.Examine(name, data);
        Assert.Equal(Suspects.Count(data), count);
        if (Mistake(name) is { } mistake)
        {
            Assert.Contains(mistake, Assert.Single(broken));
        }
        else
        {
            Assert.Empty(broken);
        }
    }

    /// <summary>
    /// All six arguments arrive, on the stack too where the convention puts them there, and a function
    /// that a compiler wrote breaks no rule.
    /// </summary>
    [Fact]
    public void Six_arguments_arrive_and_compiled_code_is_clean()
    {
        delegate* unmanaged<ulong, ulong, ulong, ulong, ulong, ulong, ulong> digits = &Digits;
        (ulong result, IReadOnlyList<string> broken) = AbiGuard.Call((nint)digits, 1, 2, 3, 4, 5, 6);
        Assert.Equal(123456ul, result);
        Assert.Empty(broken);
    }

    /// <summary>A seventh argument is refused, not dropped.</summary>
    [Fact]
    public void Seven_arguments_are_refused() => Assert.Throws<ArgumentException>(() => AbiGuard.Call(1, 1, 2, 3, 4, 5, 6, 7));

    /// <summary>What the guard has to say about a suspect here.</summary>
    /// <param name="name">The suspect.</param>
    /// <returns>Words from the guard's sentence, or null where the function keeps every rule.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A suspect was added without an expectation.</exception>
    private static string? Mistake(string name)
    {
        bool windows = OperatingSystem.IsWindows(), arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        return name switch
        {
            "count_right" => null,
            "count_loses_rbx" => "rbx came back changed",
            "count_loses_x19" => "x19 came back changed",
            "count_loses_d8" => "d8 came back changed",
            "count_loses_xmm6" => windows ? "xmm6 came back changed" : null,
            "count_loses_rsi" => windows ? "rsi came back changed" : null,
            "count_borrows_the_stack" => windows && !arm ? null : "wrote to its caller's stack",
            "count_runs_backwards" => "the direction flag is set",
            "count_rounds_down" => "floats round differently",

            // Leaf 13, subleaf 1, bit 2: a processor without it cannot say, and the guard stays silent.
            "count_forgets_vzeroupper" => (X86Base.CpuId(13, 1).Eax & 4) != 0 ? "vzeroupper is missing" : null,
            "count_forgets_emms" => "emms is missing",
            "count_reads_past_the_end" => "read past the end",

            // Apple's ARM64 convention lets a function trust them: the caller extends the argument to 32 bits.
            "count_trusts_the_upper_half" => OperatingSystem.IsMacOS() && arm ? null : "garbage above its 8-bit argument",
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "this suspect has no expectation"),
        };
    }

    /// <summary>Puts its arguments beside each other as decimal digits, so a swapped or lost one shows.</summary>
    /// <param name="a">The first digit.</param>
    /// <param name="b">The second.</param>
    /// <param name="c">The third.</param>
    /// <param name="d">The fourth.</param>
    /// <param name="e">The fifth, on the stack on Windows x64.</param>
    /// <param name="f">The sixth, the same.</param>
    /// <returns>The number they spell.</returns>
    [UnmanagedCallersOnly]
    private static ulong Digits(ulong a, ulong b, ulong c, ulong d, ulong e, ulong f) => ((((a * 10 + b) * 10 + c) * 10 + d) * 10 + e) * 10 + f;
}
