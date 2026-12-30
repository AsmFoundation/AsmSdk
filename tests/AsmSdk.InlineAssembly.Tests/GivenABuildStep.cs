using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AsmFoundation.Sdk.InlineAssembly.Build;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The parts of the build step that can be asked without a build: what it takes from the project, the copies that it writes, and what it does with files that others have written.</summary>
/// <remarks>Whether the machine code in between is right only a CPU can tell, and that is the end-to-end suite's question.</remarks>
public sealed class GivenABuildStep : IDisposable
{
    /// <summary>A folder of this test's own.</summary>
    private readonly string _folder = Directory.CreateTempSubdirectory("asm-inline-").FullName;

    /// <summary>Removes the folder.</summary>
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Writes a file into the folder.</summary><param name="name">Its name.</param><param name="text">What is in it.</param><returns>Its full path.</returns>
    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>The settings file says all that the step needs to know, and each file keeps the name that the project gave it.</summary>
    [Fact]
    public void It_reads_the_projects_settings()
    {
        string one = Write("One.cs", ""), two = Write("Two.cs", ""), reference = Write("Some.dll", "");
        Settings settings = Settings.Read(Write("settings.txt", $"""
            out {_folder}
            tools C:/a folder with spaces
            language 13
            define TRACE
            define
            ref {reference}
            ref {Path.Combine(_folder, "missing.dll")}
            strict

            file {one}|One.cs
            file {two}
            file {one}|again/One.cs
            """));
        Assert.Equal((_folder, "C:/a folder with spaces", LanguageVersion.CSharp13, false), (settings.Output, settings.Tools, settings.Options.LanguageVersion, settings.Movable));
        Assert.Equal(["TRACE"], settings.Options.PreprocessorSymbolNames);
        Assert.Equal([reference], settings.References);
        // A project with its package folder inside finds the package's own sources twice.
        Assert.Equal([one, two], settings.Files);
        Assert.Equal("One.cs", settings.Name(one));
        // A property without a value is as good as none.
        Assert.Equal("warning", settings.Severities.Of("ASM0226"));
        // A version of C# that is newer than this program is read as the newest that it knows.
        Assert.Equal(LanguageVersion.Preview, Settings.Read(Write("settings.txt", "language 99")).Options.LanguageVersion);
        Assert.True(Settings.Read(Write("settings.txt", "movable true")).Movable);
    }

    /// <summary>A line that nobody has written on purpose is a mistake of the package, and it is said so.</summary>
    [Fact]
    public void It_does_not_guess_what_a_line_means()
    {
        string path = Write("settings.txt", "colour blue");
        AssertSays("ASM0298", $"{path} : error ASM0298: Nobody knows what 'colour' means", () => Settings.Read(path));
    }

    /// <summary>A warning becomes what the project's properties say, in the compiler's own order: NoWarn wins over all, and a list of codes over TreatWarningsAsErrors.</summary>
    /// <param name="lines">Lines of the settings.</param><param name="expected">What becomes of the warning; null when nobody wants to hear it.</param>
    [Theory]
    [InlineData("", "warning")]
    [InlineData("strict true", "error")]
    [InlineData("strict TRUE\nwarning CS0168,number-overflow", "warning")]
    [InlineData("error number-overflow", "error")]
    [InlineData("error NUMBER-overflow, other\nquiet number-overflow", null)]
    [InlineData("strict true\nquiet 1701 number-overflow", null)]
    [InlineData("strict false\nquiet number", "warning")]
    public void It_weighs_warnings_as_the_compiler_does(string lines, string? expected) => Assert.Equal(expected, Settings.Read(Write("settings.txt", lines)).Severities.Of("number-overflow"));

    /// <summary>
    /// A file is read as the compiler reads it: a byte order mark wins, then the project's CodePage, then UTF-8, and what is none of them is the system's old code page.
    /// Otherwise a string in a file with assembly would lose its characters, and no build would say so.
    /// </summary>
    /// <param name="page">The project's CodePage; empty when it says nothing.</param><param name="mark">Whether the file begins with a byte order mark.</param><param name="written">The encoding in which the file is written.</param>
    [Theory]
    [InlineData("", false, 65001)]
    [InlineData("", true, 65001)]
    [InlineData("", true, 1200)]
    [InlineData("1252", false, 1252)]
    [InlineData("1252", true, 65001)]
    [InlineData("437", false, 437)]
    [InlineData("nonsense", false, 65001)]
    [InlineData("99999", false, 65001)]
    public void It_reads_files_as_the_compiler_does(string page, bool mark, int written)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        // Characters that all of these have.
        const string Text = "string s = \"\u00FC\u00DF\";";
        var encoding = Encoding.GetEncoding(written);
        byte[] bytes = [.. mark ? encoding.GetPreamble() : [], .. encoding.GetBytes(Text)];
        string path = Path.Combine(_folder, "Old.cs");
        File.WriteAllBytes(path, bytes);
        SourceText read = Settings.Read(Write("settings.txt", $"codepage {page}")).Reader.Read(path);
        Assert.Equal((Text, Convert.ToHexString(SHA256.HashData(bytes))), (read.ToString(), Convert.ToHexString([.. read.GetChecksum()])));
    }

    /// <summary>What is neither UTF-8 nor marked is read with the system's own code page, as the compiler does it: on Linux that is UTF-8 again, with question marks.</summary>
    [Fact]
    public void It_reads_old_files_with_the_systems_code_page()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        byte[] bytes = [.. "// "u8, 0xFC, 0xDF];
        string path = Path.Combine(_folder, "Old.cs");
        File.WriteAllBytes(path, bytes);
        Assert.Equal(Encoding.GetEncoding(0).GetString(bytes), new SourceReader(null).Read(path).ToString());
    }

    /// <summary>A copy lies in another folder than its file. What the project says about the file counts for it all the same, but for the rules that a copy cannot keep.</summary>
    [Fact]
    public void Its_copies_hear_what_counts_for_their_files()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Old"));
        Directory.CreateDirectory(Path.Combine(_folder, "copies"));
        string all = Write(".editorconfig", "root = true\n[*.cs]\nindent_size = 2\ndotnet_diagnostic.CA1000.severity = error\ndotnet_diagnostic.MA0051.severity = error\ncsharp_style_var = true:warning\n[copies/**]\ndotnet_diagnostic.CA2000.severity = error\n"),
            old = Write("Old/.editorconfig", "[*.cs]\nindent_style = tab\ndotnet_diagnostic.CA1000.severity = none\ndotnet_analyzer_diagnostic.category-Style.severity = suggestion # a remark\n"),
            global = Write("some.globalconfig", $"is_global = true\nbuild_property.Everywhere = 1\n[{Path.Combine(_folder, "Old", "One.cs").Replace('\\', '/')}]\nbuild_metadata.Compile.Here = 2\n");
        var severities = new Severities(false, [], [], [], [all, old, global]);
        Assert.Equal(("\t", "  ", "    "), (severities.Step(Path.Combine(_folder, "Old", "One.cs")), severities.Step(Path.Combine(_folder, "Two.cs")), new Severities(false, [], [], [], []).Step(Path.Combine(_folder, "Two.cs"))));

        // What the compiler makes of the lines is asked, not the lines.
        string copies = Write("copies/.editorconfig", $"root = true\n[0/*]\n{string.Join('\n', severities.Section(Path.Combine(_folder, "Old", "One.cs")))}\n");
        AnalyzerConfigSet before = Set(all, old, global), after = Set(all, old, global, copies);
        AnalyzerConfigOptionsResult file = before.GetOptionsForSourcePath(Path.Combine(_folder, "Old", "One.cs")), copy = after.GetOptionsForSourcePath(Path.Combine(_folder, "copies", "0", "One.cs"));
        Assert.Equal(file.AnalyzerOptions.OrderBy(o => o.Key, StringComparer.Ordinal), copy.AnalyzerOptions.OrderBy(o => o.Key, StringComparer.Ordinal));
        Assert.Equal((ReportDiagnostic.Suppress, ReportDiagnostic.Suppress, ReportDiagnostic.Suppress), (copy.TreeOptions["CA1000"], copy.TreeOptions["MA0051"], copy.TreeOptions["IDE0130"]));
        Assert.False(copy.TreeOptions.ContainsKey("CA2000"));
        Assert.True(copy.AnalyzerOptions.ContainsKey("build_metadata.compile.here"));

        static AnalyzerConfigSet Set(params string[] paths) => AnalyzerConfigSet.Create(paths.Select(p => AnalyzerConfig.Parse(File.ReadAllText(p), p)).ToList());
    }

    /// <summary>Blocks in braces become strings, and everything around them stays in its line and, where there is room, in its column.</summary>
    /// <param name="before">C# with braces.</param><param name="after">What the compiler can read. An else behind an if without braces stays that if's.</param>
    [Theory]
    [InlineData("asm { add n, 1 }", "asm=@\"add n, 1 \";")]
    [InlineData("    asm arm64 { ld1 {v0.4s}, [x0] }", "    asm.arm64=@\"ld1 {v0.4s}, [x0] \";")]
    [InlineData("asm x64\n{\n    ; a brace } in a comment, and a \"\n    mov eax, 1\n}\nelse { n = 1; }", "asm.x64\n=@\"\n    ; a brace } in a comment, and a \"\"\n    mov eax, 1\n\";\nif (asm.skipped) { n = 1; }")]
    [InlineData("if (a) asm { nop } else { b(); }", "if (a) asm=@\"nop \"; else { b(); }")]
    [InlineData("do asm { dec n } while (n > 0);", "do asm=@\"dec n \"; while (n > 0);")]
    public void It_spells_braces_as_strings(string before, string after) => Assert.Equal(after, Braces.Take(before, "Test.cs", Harness.Parsing));

    /// <summary>Somebody else's asm has braces, too, and in comments, in strings and in what #if leaves out the word means nothing.</summary>
    /// <param name="text">C# without a block.</param>
    [Theory]
    [InlineData("class asm { }")]
    [InlineData("class C { int asm { get; } }")]
    [InlineData("var x = new asm { };")]
    [InlineData("// asm { nop }\nstring s = \"asm { nop }\";")]
    [InlineData("#if NEVER\nasm { nop }\n#endif\n")]
    [InlineData("asm somebody { nop }")]
    public void It_leaves_other_braces_alone(string text) => Assert.Equal(text, Braces.Take(text, "Test.cs", Harness.Parsing));

    /// <summary>A block without its closing brace is said at its line, and not at the end of the file.</summary>
    [Fact]
    public void It_names_a_brace_that_is_never_closed() => AssertSays("ASM0205", "Test.cs(2): error ASM0205: The brace of this block is never closed", () => Braces.Take("\nasm { nop\n}}".Replace("}", ""), "Test.cs", Harness.Parsing));

    /// <summary>A file with a text gets a copy, without the lines that only a program of a single file may begin with. The others get none. How a copy looks is <see cref="GivenACopy"/>'s question.</summary>
    [Fact]
    public void It_copies_only_files_with_a_text()
    {
        string some = Write("Some.cs", "#!/usr/bin/env dotnet\n#:package A@1\nint n = 1;\nasm = \"\"\"\n    add n, 1\n    add n, 2\n    \"\"\"; n++;\n// asm\n"), none = Write("None.cs", "class None { int asm; }\n");
        var rewriter = new SourceRewriter(References, Harness.Parsing, Plain, new SourceReader(null));
        Dictionary<string, string> drafts = rewriter.Read([some, none, .. Words]);
        KeyValuePair<string, string> draft = Assert.Single(drafts);
        Assert.Equal(some, draft.Key);
        Assert.Contains($"\n#line 1 \"{some}\"\n\n\nint n = 1;\n", draft.Value);
        Assert.EndsWith("\nn++;\n#pragma warning restore\n#line 8 \"" + some + "\"\n// asm\n", draft.Value);
        Site site = Assert.Single(rewriter.Sites, s => s.X64);
        Assert.Equal((some, 4), (site.File, site.Line));
    }

    /// <summary>
    /// A text with a value whose type C# does not know stays in the copy as it is. The compiler comes next, and it says best what is wrong with a name or a type; and when a source
    /// generator writes the type in the meantime, the analyzer says that. The other texts of the file become machine code all the same.
    /// </summary>
    /// <param name="line">The text in question.</param>
    [Theory]
    [InlineData("asm = \"mov eax, value\";")]
    [InlineData("asm = $\"mov eax, {nope}\";")]
    [InlineData("a = asm[$\"mov eax, {Nope()}\"] ?? 0;")]
    [InlineData("asm = $\"mov eax, {value.Some[a]}\"; if (asm.skipped) a = 0;")]
    public void It_leaves_a_text_alone_when_a_type_is_not_known(string line)
    {
        string alone = Write("Alone.cs", $"class C {{ void M(Generated value, int a) {{\n{line}\n}} }}\n"), mixed = Write("Mixed.cs", $"class D {{ void M(Generated value, int a) {{\nasm = \"inc a\";\n{line}\n}} }}\n");
        var rewriter = new SourceRewriter(References, Harness.Parsing, Plain, new SourceReader(null));
        Dictionary<string, string> copies = rewriter.Write(rewriter.Read([alone, mixed, .. Words]));
        // The question whether it has run may have its answer already.
        string text = line.Split(" if ")[0];
        Assert.True(!copies.TryGetValue(alone, out string? copy) || copy.Contains($"\n{text}", StringComparison.Ordinal), copy);
        Assert.Contains($"\n{text}", copies[mixed], StringComparison.Ordinal);
        Assert.DoesNotContain("\"inc a\"", copies[mixed], StringComparison.Ordinal);
        Assert.All(rewriter.Sites, s => Assert.Equal((mixed, 2), (s.File, s.Line)));
    }

    /// <summary>
    /// In the generated C# nothing stands behind the machine code, and nothing in front of it gets longer with it. C#'s parser clears the room of its longest list after every later one, however short that is:
    /// with the machine code in front of the methods, a build with 2,000 texts took half a minute.
    /// </summary>
    /// <param name="length">How many bytes the images have. The last number of a list is not always full.</param>
    [Theory]
    [InlineData(6400)]
    [InlineData(6403)]
    public void Its_generated_file_ends_with_the_machine_code(int length)
    {
        var rewriter = new SourceRewriter(References, Harness.Parsing, Plain, new SourceReader(null));
        rewriter.Read([Write("Some.cs", "int n = 1, m = 2;\nasm = \"add n, m\";\nn = asm[\"lea eax, [n + m]\"] ?? 3;\n"), .. Words]);
        byte[] image = [.. Enumerable.Range(1, length).Select(i => (byte)i)];
        (string before, ClassDeclarationSyntax code) = Generated(image);
        Assert.Equal(Generated(image[..8]).Before, before);
        Assert.Equal(["X64Windows", "X64Unix", "Arm64"], code.Members.Cast<PropertyDeclarationSyntax>().Select(p => p.Identifier.Text));
        byte[][] written = [.. code.Members.Select(m => m.DescendantNodes().OfType<LiteralExpressionSyntax>().SelectMany(l => BitConverter.GetBytes(Convert.ToUInt64(l.Token.Value, null))).ToArray())];
        Assert.Equal([.. image, .. new byte[-length & 7]], written[0]);
        Assert.Empty(written[1]);
        Assert.Equal(written[0], written[2]);

        // The file's last class, and everything in front of it.
        (string Before, ClassDeclarationSyntax Code) Generated(byte[] image)
        {
            SyntaxNode file = CSharpSyntaxTree.ParseText(ImageWriter.Write(rewriter.Sites, new Images(image, [], image, 1), rewriter.Members), Harness.Parsing).GetRoot();
            Assert.Empty(file.GetDiagnostics());
            ClassDeclarationSyntax last = file.DescendantNodes().OfType<ClassDeclarationSyntax>().Last();
            return (file.ToFullString()[..last.SpanStart], last);
        }
    }

    /// <summary>
    /// Four times the texts are four times the work and not sixteen times: a value in braces is written with its own place in the file, and for each of them the step once went through the whole file. Memory is
    /// measured and not time, because it is the same on every machine and in every run.
    /// </summary>
    [Fact]
    public void Its_work_grows_no_faster_than_the_texts()
    {
        // What is only made once, in the first copy of all, belongs to neither.
        Written(1);
        long few = Written(50), many = Written(200);
        Assert.True(many < 6 * few, $"50 texts take {few:N0} bytes, and 200 take {many:N0}");

        // What the second half of the work takes for so many texts, each with a remark in front of it that nobody has to read more than once, and each in a function of its own: which variables have a
        // value at a text's place only C# itself can say, and it looks at the whole function for that.
        long Written(int texts)
        {
            var rewriter = new SourceRewriter(References, Harness.Parsing, Plain, new SourceReader(null));
            string remark = "// " + new string('-', 1000);
            string functions = string.Concat(Enumerable.Range(0, texts).Select(i => $"{remark}\nvoid F{i}(int n, int[] row) {{ asm = $\"add {{n}}, {{row[0]}}\"; }}\n"));
            Dictionary<string, string> drafts = rewriter.Read([Write($"Some{texts}.cs", $"class C\n{{\n{functions}}}\n"), .. Words]);
            long before = GC.GetAllocatedBytesForCurrentThread();
            rewriter.Write(drafts);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    /// <summary>What is no object file of the assembler's is not read as one.</summary>
    [Fact]
    public void It_reads_no_other_files_as_objects() => AssertSays("ASM0298", "error ASM0298: This is no ELF object", () => ObjectFile.Read(Write("code.o", new string('x', 100))));

    /// <summary>Texts go into programs for Windows and Linux and into nothing else, and a program without any stays as it is.</summary>
    [Fact]
    public void It_leaves_programs_alone_that_it_does_not_know()
    {
        string other = Write("program", new string('x', 100)), own = Path.Combine(_folder, "own.dll");
        AssertSays("ASM0292", $"{other} : error ASM0292: Texts can be put into programs for Windows and Linux only", () => Finished.Patch(other));
        // Every .NET assembly is a program for Windows as far as its outside goes.
        byte[] before = File.ReadAllBytes(typeof(AsmText).Assembly.Location);
        File.WriteAllBytes(own, before);
        Finished.Patch(own);
        Assert.Equal(before, File.ReadAllBytes(own));
    }

    /// <summary>A program whose linker was stopped names parts that its file does not have. The search for calls goes by addresses, so it must not even begin.</summary>
    /// <param name="percent">How much of the program is there: most of it, half of it, and only a piece of its head.</param>
    [Theory]
    [InlineData(90)]
    [InlineData(50)]
    [InlineData(1)]
    public void It_says_that_a_program_ends_too_early(int percent)
    {
        // An assembly of .NET is a program for Windows as far as its outside goes, and its first part, which is nearly all of it, counts as code.
        byte[] windows = File.ReadAllBytes(typeof(AsmText).Assembly.Location), linux = Linux(256, 768);
        foreach ((byte[] whole, string name) in new[] { (windows, "cut.dll"), (linux, "cut") })
        {
            string path = Write(name, "");
            File.WriteAllBytes(path, whole);
            Finished.Patch(path);
            // Less than 65 bytes are no program of any kind.
            File.WriteAllBytes(path, whole[..Math.Max(0x41, whole.Length * percent / 100)]);
            AssertSays("ASM0292", $"{path} : error ASM0292: This program ends too early", () => Finished.Patch(path));
        }
    }

    /// <summary>The smallest file that passes for a program for Linux: a head, and one part that is loaded as code.</summary>
    /// <param name="at">Where the code begins.</param><param name="length">Its length. The file has 1024 bytes.</param>
    /// <returns>The file, with nothing but zeros for code.</returns>
    private static byte[] Linux(int at, int length)
    {
        byte[] file = new byte[1024];
        "\u007fELF\u0002"u8.CopyTo(file);
        (file[0x12], file[0x20], file[0x36], file[0x38]) = (0x3E, 0x40, 0x38, 1);
        (file[0x40], file[0x44]) = (1, 5);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x40 + 8), at);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x40 + 32), length);
        return file;
    }

    /// <summary>
    /// A finished program of NativeAOT: the text goes behind the place of its call, the call goes, and the stamp says so. A key that stands where no call follows changes
    /// nothing but the count of places that are called, and doing it all again changes nothing at all.
    /// </summary>
    /// <param name="call">Whether the code looks as .NET writes it: key, call, room.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_puts_a_text_into_a_finished_program(bool call)
    {
        const ulong Key = 0x1234_5678_9ABC_DEF1, Nothing = 0x2345_6789_9ABC_DEF1;
        const int Code = 256, Stamp = 512, Table = 640;
        byte[] file = Linux(Code, 128);

        // mov rsi, key; call [rip + 0]; sfence; sfence; ret. Or a ret in the place of the call.
        byte[] code = [0x48, 0xBE, .. BitConverter.GetBytes(Key), .. call ? new byte[] { 0xFF, 0x15, 0, 0, 0, 0 } : [0xC3, 0x90, 0x90, 0x90, 0x90, 0x90], 0x0F, 0xAE, 0xF8, 0x0F, 0xAE, 0xF8, 0xC3];
        code.CopyTo(file, Code);
        // The package's stamp: 16 bytes that nobody else has, the table's last key, the number of its other entries, and three numbers for the answer.
        byte[] magic = [0x9E, 0x41, 0xD3, 0x7C, 0x05, 0xB8, 0x62, 0xEF, 0x1A, 0x94, 0x3D, 0xC7, 0x50, 0x2B, 0xE6, 0x88];
        magic.CopyTo(file, Stamp);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(Stamp + 16), Nothing);
        Number(Stamp + 24, 1);
        // One text, an inc edi that may stand inside with room for two spare instructions, whose key comes in rsi; and the function that does nothing, in an image for Linux.
        Entry(Table, 96, 97, 2, 1, 2, 6, Key);
        Entry(Table + 32, 112, 0, 0, 0, 2, 0, Nothing);
        new byte[] { 0xFF, 0xC7 }.CopyTo(file, Table + 97);
        new byte[] { 0x31, 0xC0, 0xC3 }.CopyTo(file, Table + 112);

        string path = Path.Combine(_folder, "program");
        File.WriteAllBytes(path, file);
        Finished.Patch(path);
        byte[] after = File.ReadAllBytes(path);
        Assert.Equal((1, call ? 1 : 0, call ? 0 : 1), (after[Stamp + 28], after[Stamp + 32], after[Stamp + 36]));
        Assert.Equal(file[..Code], after[..Code]);
        if (!call) Assert.Equal(code, after[Code..(Code + code.Length)]);
        else
        {
            // Where the call has ended the text begins, and what was left of the room says nothing any more.
            Assert.Equal([0xFF, 0xC7], after[(Code + 16)..(Code + 18)]);
            Assert.Equal(-1, after.AsSpan(Code, code.Length).IndexOf(new byte[] { 0xFF, 0x15 }));
            Assert.Equal(-1, after.AsSpan(Code, code.Length).IndexOf(new byte[] { 0x0F, 0xAE, 0xF8 }));
            Assert.Equal(0xC3, after[Code + code.Length - 1]);
        }

        Finished.Patch(path);
        Assert.Equal(after, File.ReadAllBytes(path));

        void Number(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);

        void Entry(int at, int function, int start, int length, int traits, int spare, int register, ulong key)
        {
            foreach ((int value, int i) in new[] { function, start, length, traits, spare, register }.Select((v, i) => (v, i))) Number(at + 4 * i, value);
            BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(at + 24), key);
        }
    }

    /// <summary>No property and no file that says anything about warnings.</summary>
    private static Severities Plain => new(false, [], [], [], []);

    /// <summary>.NET's own assemblies, by their paths.</summary>
    private static IReadOnlyList<string> References => [.. Harness.Compile("").References.Select(r => r.Display!)];

    /// <summary>The words as files, as a project has them.</summary>
    private IEnumerable<string> Words => Harness.Compile("").SyntaxTrees.Skip(1).Select(t => Write(t.FilePath, t.ToString()));

    /// <summary>Checks a refusal: its code, which the registry of codes looks for in the tests, and its words.</summary>
    /// <param name="code">The code.</param><param name="message">A part of the message.</param><param name="work">What has to be refused.</param>
    private static void AssertSays(string code, string message, Action work)
    {
        string said = Assert.Throws<AsmException>(work).Message;
        Assert.Contains(code, said);
        Assert.Contains(message, said);
        // MSBuild makes an error of it only in this form, with a file or a name in front.
        Assert.Matches(@"^.+?(\(\d+\))? ?: error ASM\d{4}: ", said);
    }
}
