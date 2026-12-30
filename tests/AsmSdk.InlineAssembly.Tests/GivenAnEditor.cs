namespace AsmSdk.InlineAssembly.Tests;

/// <summary>What an editor shows beside the marks: the light bulb's repairs, and the completion list inside a text.</summary>
public sealed class GivenAnEditor
{
    /// <summary>A mistyped word is replaced by the one that was meant, where it stands and nowhere else.</summary>
    /// <param name="signature">The method around the text.</param><param name="before">Its body.</param><param name="title">The offer.</param><param name="after">The body behind it.</param>
    /// <returns>A task that fails with the offers.</returns>
    [Theory]
    [InlineData("int M(int a)", "asm = \"movv eax, a; ret\"; return a;", "Change to 'mov'", "asm = \"mov eax, a; ret\"; return a;")]
    [InlineData("int M(int count)", "asm = \"mov eax, cuont; ret\"; return count;", "Change to 'count'", "asm = \"mov eax, count; ret\"; return count;")]
    [InlineData("int M(int count)", "asm = \"\"\"\n    .next:\n        dec count\n        jnz .nxet\n    \"\"\"; return count;", "Change to '.next'", "asm = \"\"\"\n    .next:\n        dec count\n        jnz .next\n    \"\"\"; return count;")]
    public async Task It_repairs_a_word(string signature, string before, string title, string after) =>
        Assert.Equal(AnalyzerCases.Method(signature, after), Assert.Single(await Editor.Fixes("$$" + AnalyzerCases.Method(signature, before)), f => f.Title == title).After);

    /// <summary>A text for one CPU alone, whose C# below would go on as if it had run everywhere, gets a ret or a question, whichever its author has forgotten.</summary>
    /// <param name="signature">The method around the text.</param><param name="text">The text.</param><param name="below">The C# below it.</param>
    /// <returns>A task that fails with the offers.</returns>
    [Theory]
    [InlineData("int M(int a)", "mov eax, a; inc eax", "return a + 1;")]
    [InlineData("void M(ref int a)", "inc a", "")]
    public async Task It_offers_a_way_for_the_other_CPUs(string signature, string text, string below)
    {
        // The second offer stops the program there: doing nothing would be the mistake that the warning is about.
        const string Question = "if (asm.skipped) throw " + "new System.PlatformNotSupportedException();";
        (string Title, string After)[] fixes = await Editor.Fixes("$$" + File($"asm.x64 = \"{text}\";"));
        Assert.Equal(["End the text with ret: the C# below is for the other CPUs", "Add if (asm.skipped) for the other CPUs"], fixes.Select(f => f.Title));
        Assert.Equal(File($"asm.x64 = \"{text}; ret\";"), fixes[0].After);
        Assert.Equal(File($"asm.x64 = \"{text}\";\n    {Question}"), fixes[1].After);

        string File(string block) => AnalyzerCases.Method(signature, $"\n    {block}\n    {below}\n");
    }

    /// <summary>Where an instruction begins the list has instructions, behind it the variables come first, then labels and free registers.</summary>
    /// <returns>A task that fails with the list.</returns>
    [Fact]
    public async Task It_completes_what_can_stand_at_the_caret()
    {
        const string Signature = "int M(int count, double real, string text)";
        string[] verbs = await Editor.Completions(AnalyzerCases.Method(Signature, "asm = \"mov eax, count; $$\"; return count;"));
        Assert.Contains("vfmadd231sd", verbs);
        Assert.DoesNotContain("count", verbs);

        string[] operands = await Editor.Completions(AnalyzerCases.Method(Signature, "asm = \"\"\"\n    .next:\n        mov eax, $$\n    \"\"\"; return count;"));
        // C#'s own words have no place in assembly, and rbx is not the text's to change.
        Assert.Equal(["count", "real", ".next"], operands.Take(3));
        Assert.Contains("rcx", operands);
        Assert.DoesNotContain("rbx", operands);
        Assert.Equal("text", operands[^1]);

        Assert.Contains("x9", await Editor.Completions(AnalyzerCases.Method(Signature, "asm.arm64 = \"mov w0, $$\"; return count;")));
        // Outside of assembly C# has its list for itself.
        Assert.DoesNotContain("vfmadd231sd", await Editor.Completions(AnalyzerCases.Method(Signature, "asm = \"mov eax, count; ret\"; $$return count;")));
    }
}
