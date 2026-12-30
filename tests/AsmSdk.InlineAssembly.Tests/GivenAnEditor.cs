using System.ComponentModel;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;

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
        // What no register can hold comes last, with the reason.
        Assert.Equal(["qword", "word", "yword", "text"], operands.TakeLast(4));

        string[] others = await Editor.Completions(AnalyzerCases.Method(Signature, "asm.arm64 = \"mov w0, $$\"; return count;"));
        Assert.Contains("x9", others);
        Assert.DoesNotContain("dword", others);
        // Outside of assembly C# has its list for itself.
        Assert.DoesNotContain("vfmadd231sd", await Editor.Completions(AnalyzerCases.Method(Signature, "asm = \"mov eax, count; ret\"; $$return count;")));
    }

    /// <summary>Behind <c>asm.</c> an editor offers the words, which is where somebody finds out what there is. The types behind them are in no list.</summary>
    /// <remarks>Roslyn leaves out a type of a namespace without a using when it is marked as nothing to browse, also one of the same project. Methods it always shows, so the three that the compiler calls for a text with holes stay visible.</remarks>
    /// <returns>A task that fails with the list, or with the type that has no mark.</returns>
    [Fact]
    public async Task Its_list_has_the_words_and_none_of_the_types_behind_them()
    {
        string[] words = await Editor.Completions(AnalyzerCases.Method("void M(int a)", "bool other = asm.$$skipped;"));
        Assert.Equal(["arm64", "running", "skipped", "unix_x64", "win_x64", "x64"], words.Where(w => char.IsLower(w[0]) && !w.StartsWith("this", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        INamespaceSymbol ours = Harness.Compile("").GlobalNamespace.GetNamespaceMembers().Single(n => n.Name == "AsmFoundation");
        INamedTypeSymbol[] behind = [.. ours.GetTypeMembers().Where(t => t.Name != "InlineAssembly")];
        Assert.Equal(5, behind.Length);
        Assert.All(behind, t => Assert.Contains(t.GetAttributes(), a => a.AttributeClass!.Name == "EditorBrowsableAttribute" && a.ConstructorArguments[0].Value is (int)EditorBrowsableState.Never));
    }

    /// <summary>
    /// The list never changes what somebody has typed: neither a comma nor a blank takes a word out of it. With C#'s own rules VS Code made "alpha," of "al,"
    /// here, because the list has only the whole registers, and "alpha" is its only word that begins like that.
    /// </summary>
    /// <returns>A task that fails with the first item that breaks the rule.</returns>
    [Fact]
    public async Task Its_list_leaves_alone_what_is_typed()
    {
        CompletionItem[] list = await Editor.List(AnalyzerCases.Method("void M(int alpha)", "asm = \"mov al$$\";"));
        Assert.Equal("alpha", Assert.Single(list, i => i.DisplayText.StartsWith("al", StringComparison.Ordinal)).DisplayText);
        Assert.Contains("dword", list.Select(i => i.DisplayText));
        // An empty set of characters in place of C#'s own. Enter behind a word that is already there goes on to the editor.
        Assert.All(list, i => Assert.Equal((CharacterSetModificationKind.Replace, 0, EnterKeyRule.AfterFullyTypedWord),
            (Assert.Single(i.Rules.CommitCharacterRules).Kind, i.Rules.CommitCharacterRules[0].Characters.Length, i.Rules.EnterKeyRule)));
    }

    /// <summary>The list opens by itself where a word has to come, and nowhere else: also behind a blank and a quotation mark, which is all that VS Code asks about inside a string.</summary>
    /// <param name="body">The method's body up to the caret and behind it.</param><param name="first">The first word of the list, or nothing when there may be none.</param>
    /// <returns>A task that fails with the list.</returns>
    [Theory]
    [InlineData("asm = \"$$\";", "adc")]
    [InlineData("asm.arm64 = $\"$$\";", "abs")]
    [InlineData("asm = \"add a, b; $$\";", "adc")]
    [InlineData("asm = \"add $$\";", "a")]
    [InlineData("asm = \"add a, $$\";", "a")]
    [InlineData("asm = \"add a, [$$\";", "a")]
    [InlineData("asm = \"add a, dword $$\";", "a")]
    [InlineData("asm = \"lock $$\";", "adc")]
    [InlineData("asm = \"\"\"\n    .next: $$\n    dec a\n    \"\"\";", "adc")]
    [InlineData("asm.arm64 = \"add a, a, $$\";", "a")]
    [InlineData("asm = \"add a, b $$\";", null)]
    [InlineData("asm = \"add a, 1 $$\";", null)]
    [InlineData("asm = \"add a, b\"$$;", null)]
    [InlineData("asm = \"\"$$;", null)]
    [InlineData("asm = \"\"\"\n    add a, b ; a $$\n    \"\"\";", null)]
    [InlineData("string words = \"$$\";", null)]
    [InlineData("string words = \"add $$\";", null)]
    public async Task Its_list_opens_where_a_word_has_to_come(string body, string? first)
    {
        // The body is C# without the word that is to come, too: a text may be wrong while it is written.
        string file = AnalyzerCases.Method("void M(int a, int b)", body);
        string[] list = await Editor.Completions(file, file[file.IndexOf("$$", StringComparison.Ordinal) - 1]);
        Assert.Equal(first, list.FirstOrDefault());
    }
}
