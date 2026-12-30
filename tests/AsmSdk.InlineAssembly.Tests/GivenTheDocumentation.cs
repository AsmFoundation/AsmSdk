using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>What the documentation says about assembly inside C#: its examples, its table of translated instructions and its list of codes, against the package itself.</summary>
/// <remarks>A page that has gone stale fails here, and not in front of a reader. The pages are resources of this project, see its project file.</remarks>
public sealed partial class GivenTheDocumentation
{
    /// <summary>The pages with C# in them.</summary>
    private static readonly string[] s_pages = ["inline-assembly.md", "inline-assembly-reference.md", "carry.md", "README.md"];

    /// <summary>What stands in front of each instruction: some want flags from somewhere.</summary>
    private const string Begin = "cmp eax, ecx\n";

    /// <summary>Operands in all the forms that x64 instructions take. An instruction counts as translated when it is with one of them.</summary>
    private static readonly string[] s_forms =
    [
        "", "al", "eax", "rax", "eax, ecx", "rax, rcx", "eax, 1", "eax, 5", "rax, 5", "eax, cl", "eax, cx", "eax, ecx, 5", "eax, ecx, cl", "eax, ecx, edx", "rax, rcx, rdx",
        "[p], eax", "[p], rax", "eax, [p]", "rax, [p]", "dword [p]", "qword [p]", "byte [p]", "rax, ecx", ".at", "f",
        "xmm0, xmm1", "xmm0, xmm1, xmm2", "xmm0, xmm1, 1", "xmm0, xmm1, xmm2, 1", "xmm0, xmm1, xmm2, xmm3", "xmm0, xmm1, xmm0", "xmm0, [p]", "[p], xmm0", "xmm0, eax", "xmm0, rax", "eax, xmm0", "rax, xmm0",
        "xmm0, 5", "xmm0, eax, 1", "xmm0, xmm1, eax, 1", "eax, xmm0, 1", "xmm0, xmm1, [p]", "xmm0, xmm1, eax", "xmm0, xmm1, rax",
        "rcx\npop rcx", "rcx",
    ];

    /// <summary>Operands that no instruction takes, or hardly any. A text looks like that while it is typed, and nothing may break then.</summary>
    private static readonly string[] s_nonsense =
    [
        "5", "5, eax", "5, xmm0", "5, 5", "xmm0", "xmm0, 5, 5", "xmm0, xmm1, 5, 5", "[p]", "[p], [p]", "[p], 5", "al, xmm0", "xmm0, al, 5", "rsp", "rsp, rsp", "eax, rsp, 5", ".at, .at", "eax, .at", "xmm0, .at", "f, f", "xmm0, f", "f, xmm0, 5",
        "eax, ecx, edx, esi", "xmm0, xmm1, xmm2, xmm3, xmm4", "ymm0, ymm1, ymm2", "xmm0,", ", xmm0", "eax,,",
    ];

    /// <summary>A block of C# in a page.</summary>
    /// <returns>Matches with the block's text in the group "code".</returns>
    [GeneratedRegex(@"^```csharp\r?\n(?<code>.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Block { get; }

    /// <summary>Every block of C# in the pages, by its page and its number there.</summary>
    public static TheoryData<string, int> Examples
    {
        get
        {
            var data = new TheoryData<string, int>();
            foreach (string page in s_pages)
                for (int i = 0; i < Block.Count(Page(page)); i++) data.Add(page, i);
            return data;
        }
    }

    /// <summary>A page.</summary>
    /// <param name="name">Its file's name.</param><returns>Its Markdown, with the line ends of this checkout.</returns>
    private static string Page(string name)
    {
        using var reader = new StreamReader(typeof(GivenTheDocumentation).Assembly.GetManifestResourceStream("docs/" + name)!);
        return reader.ReadToEnd();
    }

    /// <summary>Every example is C# that compiles as it stands, and the package has nothing against the assembly in it.</summary>
    /// <param name="page">The page.</param><param name="number">Which of its blocks, counted from 0.</param>
    /// <returns>A task that fails with what is wrong.</returns>
    [Theory]
    [MemberData(nameof(Examples))]
    public async Task Its_examples_are_right(string page, int number)
    {
        // Lines such as "#:package" are for dotnet run and not for the compiler.
        string code = Regex.Replace(Block.Matches(Page(page))[number].Groups["code"].Value, @"^#[:!].*$", "", RegexOptions.Multiline);
        CSharpParseOptions options = Harness.Parsing.WithPreprocessorSymbols("NET", "NET8_0_OR_GREATER", "NET10_0_OR_GREATER");
        CSharpCompilation compilation = Harness.Compile(code, options);
        // Functions without a class around them are a program's.
        if (compilation.SyntaxTrees[0].GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<GlobalStatementSyntax>().Any())
            compilation = compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.ConsoleApplication));
        string[] errors = [.. compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).Concat(await Harness.Marks(compilation)).Select(d => d.ToString())];
        Assert.True(errors.Length == 0, $"{code}\n{string.Join('\n', errors)}");
    }

    /// <summary>
    /// The example Carry has its text in four places: in the program, on its page, and in the script that goes through it there step by step, which has
    /// the translation for ARM64 as well. Who changes the program finds out here what else has to change.
    /// </summary>
    [Fact]
    public void Its_page_about_Carry_shows_the_program_and_the_translation()
    {
        string page = Page("carry.md"), script = Page("carry.js");
        AsmText program = Only(Page("carry.cs"));
        string x64 = Harness.Normal(Harness.Lines(program)), arm64 = Harness.Normal(Harness.Lines(AsmVersion.For(program, AsmSystem.Arm64).Text!));
        Assert.Equal(x64, Harness.Normal(Harness.Lines(Only(Block.Match(page).Groups["code"].Value))));
        Assert.Equal(arm64, Harness.Normal(Regex.Match(page, @"^```text\r?\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value.Split('\n')));
        Assert.Equal((x64, arm64), (Steps("x64"), Steps("arm64")));

        // The only text of a file. Whether the file is right as C# is a question for others.
        static AsmText Only(string code) => Assert.Single(Harness.Texts(Harness.Compile(Regex.Replace(code, "^#:.*$", "", RegexOptions.Multiline))));

        // The script has a list for each CPU. A step begins with its instruction in quotation marks.
        string Steps(string cpu) => Harness.Normal(Regex.Matches(Regex.Match(script, $@"^  {cpu}: \[\r?\n(.*?)^  \],", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value, @"^    \[""([^""]*)""", RegexOptions.Multiline).Select(s => s.Groups[1].Value));
    }

    /// <summary>The table of translated instructions names those that the translator knows, all of them and no others.</summary>
    [Fact]
    public void Its_table_of_translated_instructions_is_the_translators()
    {
        string[] conditions = ["a", "ae", "b", "be", "c", "e", "g", "ge", "l", "le", "na", "nae", "nb", "nbe", "nc", "ne", "ng", "nge", "nl", "nle", "no", "ns", "nz", "o", "s", "z"], types = ["ss", "sd", "ps", "pd"];
        string page = Page("inline-assembly-reference.md");
        string[] rows = [.. page[page.IndexOf("## What is translated for ARM64", StringComparison.Ordinal)..].Split('\n').SkipWhile(l => !l.StartsWith("|---", StringComparison.Ordinal)).Skip(1).TakeWhile(l => l.StartsWith('|'))];
        var said = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string row in rows)
        {
            string[] words = [.. Regex.Matches(row, "`([^`]+)`").Select(m => m.Groups[1].Value)];
            string[] orders = [.. words.Where(w => char.IsDigit(w[0]))];
            foreach (string word in words)
                // The families that the page writes with one word: conditions, comparisons, and the orders and types of the fused instructions.
                if (word.EndsWith("cc", StringComparison.Ordinal)) said.UnionWith(conditions.Select(c => word[..^2] + c));
                else if (orders.Length > 0 && word.StartsWith("vf", StringComparison.Ordinal)) said.UnionWith(orders.SelectMany(o => types.Select(t => word + o + t)));
                else if (Regex.IsMatch(word, "^cmpn?(eq|lt|le|ord|unord)$")) said.UnionWith(types.Select(t => word + t));
                else if (orders.Length == 0 && word is not ("rep" or "lock")) said.Add(word);
        }

        HashSet<string> translated = Translated();
        // The editor's list has the same knowledge as plus signs in x64.txt.
        AsmText any = Harness.Text(Harness.Valid("class C { void M(int a) => asm = \"inc a\"; }"));
        if (Environment.GetEnvironmentVariable("ASMSDK_TEST_ACCEPT") == "1") File.WriteAllText(Path.Combine(Path.GetDirectoryName(Here())!, "../../src/AsmFoundation.Sdk.InlineAssembly.Analyzer/x64.txt"), string.Join('\n', any.Instructions.Order(StringComparer.Ordinal).Select(n => translated.Contains(n) ? "+" + n : n)) + "\n");
        else Assert.True(translated.SetEquals(any.Instructions.Where(any.IsTranslated)), $"x64.txt has other plus signs than the translator has instructions. With ASMSDK_TEST_ACCEPT=1 this test writes them: {string.Join(' ', translated.Except(any.Instructions.Where(any.IsTranslated)).Concat(any.Instructions.Where(any.IsTranslated).Except(translated)))}");
        // The AVX spelling of the others is one sentence above the table, and nothing in it.
        string[] known = [.. translated.Where(n => n[0] != 'v' || !translated.Contains(n[1..])).Order(StringComparer.Ordinal)];
        Assert.True(known.SequenceEqual(said), $"missing in the page: {string.Join(' ', known.Except(said))}\nnot translated: {string.Join(' ', said.Except(known))}");
        // "about 360", see the guide.
        Assert.InRange(known.Count(n => !n.StartsWith("cmov", StringComparison.Ordinal) && !n.StartsWith("set", StringComparison.Ordinal) && !Regex.IsMatch(n, "^(v?cmpn?(eq|lt|le|ord|unord)..|j[a-z]{1,3})$")), 355, 365);
    }

    /// <summary>The place of this file.</summary><param name="here">The compiler fills it in.</param><returns>The full path.</returns>
    private static string Here([CallerFilePath] string here = "") => here;

    /// <summary>Tries every instruction of x64 with all forms of operands, and with some that make no sense: the translators have to answer, whatever is written.</summary>
    /// <returns>Those that the translator for ARM64 takes with at least one real form.</returns>
    private static HashSet<string> Translated()
    {
        // Any text for x64 knows them all.
        string[] names = [.. Harness.Text(Harness.Valid("class C { void M(int a) => asm = \"inc a\"; }")).Instructions];
        var found = new ConcurrentDictionary<string, bool>();
        Parallel.ForEach(names.Chunk(40), chunk =>
        {
            // One file for many texts: a compilation costs more than reading them.
            var file = new StringBuilder("static unsafe class C {\n");
            var tried = new List<string>();
            foreach (string name in chunk)
                // Four pieces of nonsense for each, always the same ones: instructions of one family meet all of them.
                foreach (string form in s_forms.Concat(Enumerable.Range(0, 4).Select(i => s_nonsense[(name.Sum(c => c) + 7 * i) % s_nonsense.Length])))
                {
                    file.Append($"static void M{tried.Count}(int* p, delegate* unmanaged<int, int> f) {{ asm.x64 = \"\"\"\n{Begin}{(name == "pop" ? "push rcx\n" : "")}{name} {form}\n{(form == ".at" ? ".at:\nnop\n" : "")}\"\"\"; if (asm.skipped) return; }}\n");
                    tried.Add(s_nonsense.Contains(form) ? "" : name);
                }
            CSharpCompilation compilation = Harness.Compile(file.Append('}').ToString());
            SyntaxTree tree = compilation.SyntaxTrees[0];
            SemanticModel model = compilation.GetSemanticModel(tree);
            foreach (MethodDeclarationSyntax method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                string name = tried[int.Parse(method.Identifier.Text[1..])];
                if (found.ContainsKey(name)) continue;
                // What is left out by the table's question must be asked all the same when it is nonsense.
                AsmText text = method.DescendantNodes().OfType<ExpressionSyntax>().Select(e => AsmText.Read(e, model, default)).First(t => t is not null)!;
                AsmVersion arm64 = AsmVersion.For(text, AsmSystem.Arm64);
                _ = AsmVersion.For(text, AsmSystem.Windows).Refusal;
                if (name.Length > 0 && !text.Words.Any(w => w.Kind is AsmKind.UnknownInstruction or AsmKind.UnknownName) && arm64.Refusal is null) found[name] = true;
            }
        });
        return [.. found.Keys];
    }

    /// <summary>The list of codes says of each one what it is without any setting: an error or a warning.</summary>
    [Fact]
    public void Its_codes_are_as_bad_as_it_says()
    {
        MatchCollection rows = Regex.Matches(Page("inline-assembly-reference.md"), @"^\| `(ASM\d{4})`( \(warning\))? \|", RegexOptions.Multiline);
        Dictionary<string, bool> said = rows.ToDictionary(r => r.Groups[1].Value, r => r.Groups[2].Success);
        // The codes above 0224 that the checks do not have come from the build, which has its own tests.
        foreach (DiagnosticDescriptor rule in new AsmAnalyzer().SupportedDiagnostics)
            Assert.Equal((rule.Id, rule.DefaultSeverity == DiagnosticSeverity.Warning), (rule.Id, said[rule.Id]));
    }
}
