using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The light bulb that writes a translation down as C#: the new text is the translation, line for line, and it has a place where C# takes it.</summary>
public sealed partial class GivenATranslationToWriteDown
{
    /// <summary>The names of all texts for which there is a translation.</summary>
    public static TheoryData<string, bool> Translated => [.. TranslationCases.Windows.Where(HasOne).Select(c => (c.Name, false)), .. TranslationCases.Arm64.Where(HasOne).Select(c => (c.Name, true))];

    /// <summary>Whether a case has a translation.</summary><param name="one">The case.</param><returns>False for a text that stays as it is, and for a refused one.</returns>
    private static bool HasOne((string, string, string, string Expected) one) => one.Expected != TranslationCases.Same && !one.Expected.StartsWith(TranslationCases.Refused, StringComparison.Ordinal);

    /// <summary>What is written down reads like the translation: the same lines with the same values, and the same machine code.</summary>
    /// <param name="name">The case.</param><param name="arm64">Whether it is one of those for ARM64.</param>
    [Theory]
    [MemberData(nameof(Translated))]
    public void It_reads_like_the_translation(string name, bool arm64)
    {
        (_, string signature, string text, _) = (arm64 ? TranslationCases.Arm64 : TranslationCases.Windows).Single(c => c.Name == name);
        string lines = string.Join('\n', text.Split("; "));
        // In several lines, in one, and with holes, which C# writes differently.
        AssertSame(AnalyzerCases.Method(signature, $"asm.x64 = \"\"\"\n{lines}\n\"\"\"; if (asm.skipped) return;"), arm64);
        if (!text.Contains('"')) AssertSame(AnalyzerCases.Method(signature, $"asm.x64 = \"{text}\"; if (asm.skipped) return;"), arm64);
    }

    /// <summary>The same for the 650 texts whose results the end-to-end suite compares on every machine, for both systems.</summary>
    /// <param name="arm64">For ARM64 or for Windows.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void All_texts_of_the_corpus_do_as_well(bool arm64)
    {
        Assert.InRange(AssertSame(Resource("Texts.cs"), arm64), 100, 650);
    }

    /// <summary>Writes every text of a file down for one system, reads the new file, and compares.</summary>
    /// <param name="source">The file.</param><param name="arm64">For ARM64 or for Windows.</param>
    /// <returns>How many texts have a translation.</returns>
    private static int AssertSame(string source, bool arm64)
    {
        AsmSystem system = arm64 ? AsmSystem.Arm64 : AsmSystem.Windows;
        CSharpCompilation before = Harness.Valid(source);
        List<AsmVersion> versions = [.. Harness.Texts(before).Select(t => AsmVersion.For(t, system)).Where(v => v.Text?.Original is not null)];
        // From the end, so that the places in front stay right.
        foreach (AsmVersion version in versions.OrderByDescending(v => v.Text!.Value.SpanStart))
        {
            SyntaxNode block = version.Text!.Assignment!;
            source = source[..block.SpanStart] + AsmSource.Write(version, "    ", "\n") + source[block.Span.End..];
        }
        List<AsmText> after = [.. Harness.Texts(Harness.Valid(source)).Where(t => t.Target == AsmSpelling.Closest(system))];
        Assert.Equal(versions.Count, after.Count);
        foreach ((AsmVersion version, AsmText text) in versions.Zip(after))
        {
            Assert.Equal(Normal(Harness.Lines(version.Text!)), Normal(Harness.Lines(text)));
            // The registers that C#'s values get follow their order in the text or in the file, so only names keep them.
            if (text.Plain) Assert.Equal(Normal(Rendered(version.Text!, version.Plan)), Normal(Rendered(text, AsmVersion.For(text, system).Plan)));
        }
        return versions.Count;

        static IEnumerable<string> Rendered(AsmText text, AsmPlan plan) => text.Render(plan, "", "end", why => [$"stop {why}"]).Select(l => l.Line);

        // Spaces, remarks and lines without anything mean nothing, and a label may stand in front of its instruction or above it.
        static string Normal(IEnumerable<string> lines) => string.Join('\n', lines.Select(l => Regex.Replace(l, "(;|//).*$", "")).SelectMany(l => Regex.Split(l, @"(?<=^\s*[\w.$]+:)")).Select(l => Regex.Replace(l.Trim(), @"\s+", " ")).Where(l => l.Length > 0));
    }

    /// <summary>One case of WrittenDown.md: its name, the offer, the version of C#, and the file before and after it.</summary>
    /// <returns>Matches with the groups name, word, version, before and after.</returns>
    [GeneratedRegex(@"^## (?<name>.+)\n\n(?<word>asm\.\w+), C# (?<version>\d+)\n\n```csharp\n(?<before>[\s\S]*?)\n```\n\n```csharp\n(?<after>[\s\S]*?)\n?```$", RegexOptions.Multiline)]
    private static partial Regex Case { get; }

    /// <summary>The cases by their names.</summary>
    private static readonly Dictionary<string, Match> s_cases = Case.Matches(Resource("WrittenDown.md")).ToDictionary(c => c.Groups["name"].Value);

    /// <summary>The names of the cases.</summary>
    public static TheoryData<string> Names => [.. s_cases.Keys];

    /// <summary>The new text gets a place beside the old one, whatever stands around that, and the file is still C# without a mark.</summary>
    /// <param name="name">The case.</param>
    /// <returns>A task that fails with both files.</returns>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task It_gets_a_place(string name)
    {
        GroupCollection one = s_cases[name].Groups;
        string word = one["word"].Value, before = Members(one["before"].Value);
        var options = new CSharpParseOptions((LanguageVersion)(100 * int.Parse(one["version"].Value)));
        string found = Assert.Single(await Editor.Refactorings(before, options), o => o.Title.EndsWith(" as " + word, StringComparison.Ordinal)).After;
        Assert.Equal(Members(one["after"].Value), found);
        Assert.Empty((await Harness.Marks(Harness.Valid(found, options))).Select(m => m.ToString()));
        // The system has its own text now, so nobody offers that again. The caret stands in the old text as before.
        string again = found.Insert(found.IndexOf(Regex.Match(before, @"\S*(?=\$\$)").Value, StringComparison.Ordinal), "$$");
        Assert.DoesNotContain(await Editor.Refactorings(again, options), o => o.Title.EndsWith(" as " + word, StringComparison.Ordinal));
    }

    /// <summary>A file that is compiled into the tests.</summary><param name="name">Its name.</param><returns>Its text, with \n between the lines.</returns>
    private static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(GivenATranslationToWriteDown).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>Texts for which nothing is offered.</summary>
    /// <param name="body">A method's body, with the caret.</param>
    /// <returns>A task that fails with the offers.</returns>
    [Theory]
    [InlineData("asm.$$arm64 = \"add a, a, #1\"; if (asm.skipped) a++; return a;")]
    [InlineData("asm = \"$$add a, 1\"; asm.arm64 = \"add a, a, #1\"; return a;")]
    [InlineData("asm = \"$$cpuid\"; return a;")]
    [InlineData("asm = \"ad$$ a, 1\"; return a;")]
    [InlineData("asm = \"$$\"; return a;")]
    [InlineData("asm = \"add a, 1\"; return $$a;")]
    [InlineData("string other = \"add a, $$1\"; return other.Length;")]
    [InlineData("return asm.arm64[\"add w0, a, #1\"] ?? asm[\"lea eax, [a + $$1]\"] ?? a + 1;")]
    public async Task Nothing_is_offered_where_there_is_no_translation(string body) => Assert.Empty((await Editor.Refactorings(AnalyzerCases.Method("int M(int a)", body))).Select(o => o.Title));

    /// <summary>A class around some members.</summary><param name="members">The members.</param><returns>A file.</returns>
    private static string Members(string members) => $"static unsafe class C\n{{\n{Regex.Replace(members, "(?m)^(?=.)", "    ")}\n}}\n";
}
