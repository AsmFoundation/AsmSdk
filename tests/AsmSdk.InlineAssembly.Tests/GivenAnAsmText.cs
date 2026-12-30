using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>What the reader knows about a text although no mark shows it: a mistake here would be a wrong program in a few cases.</summary>
public sealed class GivenAnAsmText
{
    /// <summary>The numbers of the cases about the stack.</summary>
    public static TheoryData<int, string> Stacks => [.. ReaderCases.Stack.Select((c, i) => new TheoryDataRow<int, string>(i, $"{c.Cpu}: {c.Text}"))];
    /// <summary>The numbers of the cases about registers.</summary>
    public static TheoryData<int, string> Values => [.. ReaderCases.Lives.Select((c, i) => new TheoryDataRow<int, string>(i, $"{c.System}: '{c.Value}' in {c.Text}"))];

    /// <summary>The numbers of the cases about strings.</summary>
    public static TheoryData<int, string> Strings => [.. StringCases.All.Select((c, i) => new TheoryDataRow<int, string>(i, c.Literal.Trim().ReplaceLineEndings("¶")))];

    /// <summary>The assembler gets what C# would make of a string, and each word knows its place in the file.</summary>
    /// <param name="index">The case.</param><param name="text">What it is, for the list of tests.</param>
    [Theory]
    [MemberData(nameof(Strings))]
    public void It_reads_every_kind_of_string_as_CSharp_does(int index, string text)
    {
        (string cpu, string literal, string lines, string words) = StringCases.All[index];
        CSharpCompilation compilation = Harness.Valid(AnalyzerCases.Method("void M(int a, int b, int* p)", $"asm.{cpu} = {literal.Trim()}; if (asm.skipped) a = 0;"));
        AsmText read = Harness.Text(compilation);
        string source = compilation.SyntaxTrees[0].ToString();
        AsmLine[] found = [.. Enumerable.Range(0, read.Lines).Select(read.Raw)];
        Assert.True(lines == string.Join('¶', found.Select(l => string.Concat(l.Text.Select((c, i) => l.Holes.TryGetValue(i, out string? hole) ? $"⟨{hole}⟩" : c == '\t' ? "⇥" : c.ToString())))), text);
        Assert.Equal(words, string.Join('|', read.Words.Select(w => source.Substring(w.Span.Start, w.Span.Length))));
        // C# says itself what a string without holes means. Parted lines have lost their semicolons, and raw ones have kept their indentation.
        if (compilation.GetSemanticModel(compilation.SyntaxTrees[0]).GetConstantValue(read.Value, TestContext.Current.CancellationToken) is { Value: string value })
            Assert.Equal(Bare(value), Bare(string.Concat(found.Select(l => l.Text))));
        // Every place in the file leads back to the character that stands there.
        Assert.All(found, line => Assert.All(Enumerable.Range(0, line.Text.Length), i => Assert.Equal(i, line.At(line.Place(i, 1).Start))));

        static string Bare(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c) && c != ';'));
    }

    /// <summary>Whether a text moves the stack pointer, and whether it gives away the address of its code.</summary>
    /// <param name="index">The case.</param><param name="text">What it is, for the list of tests.</param>
    [Theory]
    [MemberData(nameof(Stacks))]
    public void It_knows_what_a_text_does_to_the_stack(int index, string text)
    {
        (string expected, string cpu, string assembly) = ReaderCases.Stack[index];
        AsmStack stack = Harness.Text(Harness.Valid(AnalyzerCases.Method("void M(int a, int b, int* p, nint f)", $"asm.{cpu} = \"{assembly}\"; if (asm.skipped) a = 0;"))).Stack;
        Assert.True(expected == (stack.Moves ? "moves" : "still") + (stack.Handed ? " handed" : ""), text);
    }

    /// <summary>Which registers a value cannot have at the lines where the text needs both.</summary>
    /// <param name="index">The case.</param><param name="text">What it is, for the list of tests.</param>
    [Theory]
    [MemberData(nameof(Values))]
    public void It_keeps_a_value_out_of_the_registers_that_would_disturb_it(int index, string text)
    {
        (string system, string assembly, string value, string against) = ReaderCases.Lives[index];
        AsmText read = Harness.Text(Harness.Valid(AnalyzerCases.Method("long M(long a, long b, int n, byte c, double d, nint f)",
            $"asm.{(system == "Arm64" ? "arm64" : "x64")} = \"\"\"\n{string.Join('\n', assembly.Split("; "))}\n\"\"\"; if (asm.skipped) a = 0; return a;")));
        ISet<string> found = read.Lives.Against(read.Operands.Single(o => o.Name == value), Enum.Parse<AsmSystem>(system));
        Assert.True(against == string.Join(' ', found.Order(StringComparer.Ordinal)), $"{text}: {string.Join(' ', found)}");
    }
}
