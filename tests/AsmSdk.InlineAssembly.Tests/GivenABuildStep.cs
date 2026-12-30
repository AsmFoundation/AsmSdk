using System.Buffers.Binary;
using System.Text.RegularExpressions;
using AsmFoundation.Sdk.InlineAssembly.Build;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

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
        Assert.Equal((_folder, "C:/a folder with spaces", LanguageVersion.CSharp13), (settings.Output, settings.Tools, settings.Options.LanguageVersion));
        Assert.Equal(["TRACE"], settings.Options.PreprocessorSymbolNames);
        Assert.Equal([reference], settings.References);
        // A project with its package folder inside finds the package's own sources twice.
        Assert.Equal([one, two], settings.Files);
        Assert.Equal("One.cs", settings.Name(one));
        // A property without a value is as good as none.
        Assert.Equal("warning", settings.Severities.Of("ASM0226"));
        // A version of C# that is newer than this program is read as the newest that it knows.
        Assert.Equal(LanguageVersion.Preview, Settings.Read(Write("settings.txt", "language 99")).Options.LanguageVersion);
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

    /// <summary>A copy has the same lines as its file and says which one it stands for. Files without a text get none.</summary>
    [Fact]
    public void It_keeps_every_line_where_it_was()
    {
        string some = Write("Some.cs", "#!/usr/bin/env dotnet\n#:package A@1\nint n = 1;\nasm = \"\"\"\n    add n, 1\n    add n, 2\n    \"\"\"; n++;\n// asm\n"), none = Write("None.cs", "class None { int asm; }\n");
        var rewriter = new SourceRewriter(References, Harness.Parsing, Plain);
        Dictionary<string, string> drafts = rewriter.Read([some, none, .. Words]);
        KeyValuePair<string, string> draft = Assert.Single(drafts);
        Assert.Equal(some, draft.Key);
        string[] lines = draft.Value.Split('\n');
        Assert.Equal($"#line 1 \"{some}\"", lines[0]);
        // The first line is the directive's, and the two that only a program of a single file may begin with are empty.
        Assert.Equal((10, "", "", "int n = 1;", "// asm"), (lines.Length, lines[1], lines[2], lines[3], lines[8]));
        Assert.Equal(" n++;", lines[7]);
        Site site = Assert.Single(rewriter.Sites, s => s.X64);
        Assert.Equal((some, 4), (site.File, site.Line));
    }

    /// <summary>The type of a variable that C# itself does not know yet is named as the reason: a source generator writes too late for this step.</summary>
    [Fact]
    public void It_says_that_a_type_is_not_known()
    {
        string path = Write("Some.cs", "class C { void M(Generated value) { asm = \"mov eax, value\"; } }\n");
        AssertSays("ASM0290", $"{path}(1): error ASM0290: The type of 'value' is not known", () => new SourceRewriter(References, Harness.Parsing, Plain).Read([path, .. Words]));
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
        // The smallest file that passes for a program for Linux: a head, and one part that is loaded as code.
        byte[] file = new byte[1024];
        "\u007fELF\u0002"u8.CopyTo(file);
        (file[0x12], file[0x20], file[0x36], file[0x38]) = (0x3E, 0x40, 0x38, 1);
        const int Code = 256, Stamp = 512, Table = 640;
        (file[0x40], file[0x44], file[0x40 + 32]) = (1, 5, 128);
        Number(0x40 + 8, Code);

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
