namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The translators: what a text that is written once becomes on the systems that it was not written for.</summary>
public sealed class GivenATextForAnotherSystem
{
    /// <summary>The names of the cases for Windows.</summary>
    public static TheoryData<string> OnWindows => [.. TranslationCases.Windows.Select(c => c.Name)];

    /// <summary>Each text gets the expected lines on Windows, or is refused at the expected word with the expected reason.</summary>
    /// <param name="name">The case.</param>
    [Theory]
    [MemberData(nameof(OnWindows))]
    public void It_is_translated_for_Windows(string name)
    {
        (_, string signature, string text, string expected) = TranslationCases.Windows.Single(c => c.Name == name);
        Check(signature, text, AsmSystem.Windows, expected);
    }

    /// <summary>The names of the cases for ARM64.</summary>
    public static TheoryData<string> OnArm64 => [.. TranslationCases.Arm64.Select(c => c.Name)];

    /// <summary>Each text gets the expected lines on ARM64, or is refused at the expected word with the expected reason.</summary>
    /// <param name="name">The case.</param>
    [Theory]
    [MemberData(nameof(OnArm64))]
    public void It_is_translated_for_ARM64(string name)
    {
        (_, string signature, string text, string expected) = TranslationCases.Arm64.Single(c => c.Name == name);
        Check(signature, text, AsmSystem.Arm64, expected);
    }

    /// <summary>Translates one text and compares its lines.</summary>
    /// <param name="signature">The method around it.</param><param name="text">Its lines, parted by semicolons.</param>
    /// <param name="system">The system.</param><param name="expected">The lines in the same form, or one of the two words of <see cref="TranslationCases"/>.</param>
    private static void Check(string signature, string text, AsmSystem system, string expected)
    {
        AsmText read = Harness.Text(Harness.Valid(AnalyzerCases.Method(signature, $"asm.x64 = \"\"\"\n{string.Join('\n', text.Split("; "))}\n\"\"\"; if (asm.skipped) return;")));
        AsmVersion version = AsmVersion.For(read, system);
        string found = version.Refusal is { } refusal ? $"{TranslationCases.Refused}{refusal.Word.Text}: {refusal.Why}" : ReferenceEquals(version.Text, read) ? TranslationCases.Same : string.Join("; ", Lines(version.Text!).Select(l => l.Trim()));
        // The translators know only words that the package itself knows. One that it does not would count as a macro, which may do anything.
        if (version.Text is { } other) Assert.DoesNotContain(other.Words, w => w.Kind is AsmKind.UnknownInstruction or AsmKind.UnknownName);
        // A reason may go on with advice that is no part of the case.
        Assert.Equal(expected, expected.StartsWith(TranslationCases.Refused, StringComparison.Ordinal) && found.Length > expected.Length ? found[..expected.Length] : found);
    }

    /// <summary>A text's lines with the C# in their holes.</summary>
    /// <param name="text">A translation, or a text from a file.</param>
    /// <returns>What somebody would write to get the same.</returns>
    private static IEnumerable<string> Lines(AsmText text)
    {
        for (int i = 0; i < text.Lines; i++)
        {
            AsmLine line = text.Raw(i);
            string shown = line.Text;
            // From the end, so that the places in front stay right.
            foreach ((int at, string name) in line.Holes.OrderByDescending(h => h.Key)) shown = shown[..at] + name + shown[at..].TrimStart(AsmLine.Hole);
            yield return shown;
        }
    }
}
