using System.Text.RegularExpressions;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// The SDK's diagnostic codes as a registry, mirroring dotnet/sdk's GivenThatWeHaveErrorCodes
/// (Microsoft.NET.Build.Tasks.Tests), which checks every NETSDK code's format, uniqueness and
/// gaps. Here: every ASM code is well formed, documented, given one meaning wherever it is
/// raised, and either asserted by a test or listed below with the reason no test asserts it.
/// </summary>
/// <remarks>
/// <para>
/// The codes are read from the SDK's sources: <c>Code="ASMnnnn"</c> in its props and targets,
/// <c>"ASMnnnn"</c> in the tasks and the bindings generator. The numbering has gaps on purpose
/// (blocks per area: 00xx toolchain and sources, 004x layouts, 006x packages, 010x replaced
/// settings, 013x API, 014x bindings, 02xx assembly inside C#), so dotnet/sdk's "no gaps" rule
/// does not apply. AsmFoundation.Sdk.InlineAssembly shares the registry, because one build can
/// have both kinds of code: its analyzer names them as strings, and its build step prints them.
/// </para>
/// <para>
/// The two lists below are reviewed data. A code raised at a second place must be added to
/// <see cref="SharedCodes"/> with its one meaning. A code a test starts asserting must leave
/// <see cref="Untested"/>, and a new code no test asserts must join it with its reason. Either
/// way the change is deliberate, which is what the dotnet/sdk test buys for NETSDK codes.
/// </para>
/// </remarks>
public sealed partial class GivenThatWeHaveAsmCodes
{
    /// <summary>
    /// The codes raised at more than one place, each with the one meaning all its places share
    /// (checked by reading each site's message, 2026-11-26).
    /// </summary>
    private static readonly Dictionary<string, string> SharedCodes = new()
    {
        ["ASM0013"] = "a project lists no RuntimeIdentifiers, so a portable consumer or a publish or pack gets only the build machine's RID",
        ["ASM0026"] = "a file the SDK generates for a source (STRUCT constants, bindings, C header, prepared source) cannot be written",
        ["ASM0040"] = "no RID an asm project builds serves the RID asked for",
        ["ASM0041"] = "the runtime identifier graph cannot be read",
        ["ASM0043"] = "a BinariesCopyPath value is not a valid layout",
        ["ASM0044"] = "two files would land at one place of the output",
        ["ASM0051"] = "a packed program's dependencies are in subfolders",
        ["ASM0054"] = "a WebAssembly app links asm code but .NET's native build is missing (in a project, or through a package's props)",
        ["ASM0055"] = "RunAOTCompilation is set for a WebAssembly app that links asm code (in a project, or through a package's props)",
        ["ASM0061"] = "a file the SDK writes into a package (bindings, targets, props) cannot be written",
        ["ASM0130"] = "a PROTO or STRUCT line cannot be read",
        ["ASM0135"] = "an API file or a source's API records cannot be read",
        ["ASM0136"] = "a PROTO or STRUCT declaration conflicts with an earlier one",
        ["ASM0140"] = "an AsmBindings item names no asm library the project references (the targets and the generator)",
        ["ASM0143"] = "the generated bindings would not compile (a name collision)",
        ["ASM0144"] = "an API file cannot be read (tasks and the generator)",
        ["ASM0146"] = "bindings options that do not fit together",
        ["ASM0201"] = "an instruction in a text that no assembler knows (the analyzer, and its light bulb)",
        ["ASM0202"] = "a name in a text that is nothing in assembly and no C# variable (the analyzer, its light bulb, and the build where only the assembler can tell)",
        ["ASM0205"] = "a block of assembly in a place where the build step cannot take it, or whose brace is never closed (the analyzer and the build)",
        ["ASM0206"] = "the C# below a text goes on where the text has not run (the analyzer, and its light bulb)",
        ["ASM0217"] = "a text with an address, or with data in another section, that only a linker could put right",
        ["ASM0219"] = "a text cannot stand in the middle of C#'s own machine code (the analyzer, and the build where only the machine code shows it)",
        ["ASM0290"] = "the type of a C# value is none that a register holds, or is not known (the analyzer and the build)",
        ["ASM0291"] = "a text and its C# values want more registers than there are (the analyzer and the build)",
        ["ASM0293"] = "the package has no assemblers for the build machine (the targets and the build)",
        ["ASM0298"] = "a part of AsmFoundation.Sdk.InlineAssembly got something that no other part of it should have given it",
        ["ASM0299"] = "the checks of AsmFoundation.Sdk.InlineAssembly themselves have failed (the analyzer, and the build that runs it)",
    };

    /// <summary>
    /// The codes no test asserts (names in a string, a scenario.json or a test project), each
    /// with what it would take. None of AsmFoundation.Sdk's own since the round of 2026-11-27, which tested the last seven
    /// the coverage report of 2026-11-26 had found: ASM0004 and ASM0006
    /// (Build/GivenThatWeWantDiagnosticsWhenTheToolchainCannotBeFound), ASM0046
    /// (GivenAnAsmResolveNativeLayouts), ASM0048 (GivenAnAsmLayOutProgramDependencies), ASM0060
    /// (Pack/GivenThatWeWantToConsumeAnAsmPackage), ASM0094 (GivenAnAsmSelectRunTarget) and
    /// ASM0148 (GivenAnAsmWritePackageBindings). A new code goes here only with the reason no
    /// test can raise it yet.
    /// </summary>
    private static readonly Dictionary<string, string> Untested = new()
    {
        ["ASM0299"] = "says that AsmFoundation.Sdk.InlineAssembly's analyzer itself has failed; no text is known that makes it",
    };

    /// <summary>Every code the SDK defines, with the files that raise it.</summary>
    private static readonly Dictionary<string, SortedSet<string>> Defined = ReadDefinedCodes();

    /// <summary>
    /// Every code is <c>ASM</c> and four digits: a code with another number of digits would
    /// sort and search wrong (ASM008 next to ASM0080), and MSBuild's switches take it as a different code.
    /// </summary>
    [Fact]
    public void It_writes_every_code_as_ASM_and_four_digits()
    {
        var malformed = new List<string>();
        foreach (string file in SourceFiles())
        {
            foreach (Match match in AnyAsmCode().Matches(File.ReadAllText(file)))
            {
                if (match.Groups["digits"].Value.Length != 4)
                {
                    malformed.Add($"{Repository.Relative(file)}: {match.Value}");
                }
            }
        }

        Assert.Empty(malformed);
        Assert.NotEmpty(Defined);
    }

    /// <summary>
    /// Every code is in the docs, where a user who meets it looks (a literal code, or inside a
    /// documented range such as "ASM0100 to ASM0107").
    /// </summary>
    [Fact]
    public void It_documents_every_code()
    {
        HashSet<string> documented = DocumentedCodes();

        Assert.Empty(Defined.Keys.Where(code => !documented.Contains(code)).Order(StringComparer.Ordinal));
    }

    /// <summary>The docs name no code the SDK does not raise: a removed code leaves the docs with it.</summary>
    [Fact]
    public void It_documents_no_code_the_sdk_does_not_define()
    {
        Assert.Empty(DocumentedCodes().Where(code => !Defined.ContainsKey(code)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A code raised at more than one place is listed in <see cref="SharedCodes"/> with its one
    /// meaning, and every listed code is still shared: reusing a code for a new meaning is never
    /// an accident.
    /// </summary>
    [Fact]
    public void It_gives_each_shared_code_one_meaning()
    {
        string[] shared = Defined.Where(code => code.Value.Count > 1).Select(code => code.Key).Order(StringComparer.Ordinal).ToArray();

        Assert.Empty(shared.Where(code => !SharedCodes.ContainsKey(code)).Select(code => $"{code} in {string.Join(", ", Defined[code])}"));
        Assert.Empty(SharedCodes.Keys.Where(code => !shared.Contains(code)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every code is asserted by some test, or listed in <see cref="Untested"/> with the reason;
    /// a listed code that a test now asserts must leave the list, so the list stays the truth.
    /// </summary>
    [Fact]
    public void It_asserts_every_code_or_says_why_not()
    {
        HashSet<string> asserted = AssertedCodes();

        Assert.Empty(Defined.Keys.Where(code => !asserted.Contains(code) && !Untested.ContainsKey(code))
            .Order(StringComparer.Ordinal).Select(code => $"{code}: asserted by no test; assert it, or list it in Untested with the reason"));
        Assert.Empty(Untested.Keys.Where(asserted.Contains)
            .Select(code => $"{code}: a test asserts it now; remove it from Untested"));
        Assert.Empty(Untested.Keys.Where(code => !Defined.ContainsKey(code))
            .Select(code => $"{code}: the SDK no longer defines it; remove it from Untested"));
    }

    /// <summary>The SDK's source files that can raise a code: its props and targets, the tasks, the generator, and the same of the package for assembly inside C#.</summary>
    /// <returns>The files' full paths.</returns>
    private static IEnumerable<string> SourceFiles() =>
        Repository.Files("src/AsmFoundation.Sdk", ".props", ".targets")
            .Concat(Repository.Files("src/AsmFoundation.Sdk.Tasks", ".cs"))
            .Concat(Repository.Files("src/AsmFoundation.Sdk.Bindings", ".cs"))
            .Concat(Repository.Files("src/AsmFoundation.Sdk.InlineAssembly", ".props", ".targets"))
            .Concat(new[] { "Analyzer", "Editing", "Colors", "Build", "Tasks" }.SelectMany(part => Repository.Files("src/AsmFoundation.Sdk.InlineAssembly." + part, ".cs")));

    /// <summary>Reads every code the SDK defines, with the files that raise it.</summary>
    /// <returns>Code to file names.</returns>
    /// <remarks>
    /// Only codes in the forms that raise them count: <c>Code="..."</c> in MSBuild files, a string
    /// literal in C#, a message in MSBuild's form that a tool prints. A code mentioned in a comment is
    /// not a definition.
    /// </remarks>
    private static Dictionary<string, SortedSet<string>> ReadDefinedCodes()
    {
        var defined = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (string file in SourceFiles())
        {
            Regex form = file.EndsWith(".cs", StringComparison.Ordinal) ? RaisedCode() : CodeAttribute();
            foreach (Match match in form.Matches(File.ReadAllText(file)))
            {
                string code = match.Groups["code"].Value;
                if (!defined.TryGetValue(code, out SortedSet<string>? files))
                {
                    defined[code] = files = new SortedSet<string>(StringComparer.Ordinal);
                }

                files.Add(Path.GetFileName(file));
            }
        }

        return defined;
    }

    /// <summary>The codes the docs name: each literal code, and every code inside a documented range.</summary>
    /// <returns>The documented codes.</returns>
    /// <remarks>
    /// Ranges matter: the docs list the replaced settings as "ASM0100 to ASM0107", and a
    /// literal-only search called six documented codes missing (2026-11-26 coverage report).
    /// </remarks>
    private static HashSet<string> DocumentedCodes()
    {
        var documented = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Repository.Files("docs", ".md"))
        {
            string text = File.ReadAllText(file);
            foreach (Match match in LiteralCode().Matches(text))
            {
                documented.Add(match.Value);
            }

            foreach (Match match in CodeRange().Matches(text))
            {
                int low = int.Parse(match.Groups["low"].Value, System.Globalization.CultureInfo.InvariantCulture);
                int high = int.Parse(match.Groups["high"].Value, System.Globalization.CultureInfo.InvariantCulture);
                // A sane range only: two unrelated codes joined by a dash in prose are not one.
                if (high > low && high - low < 50)
                {
                    for (int n = low; n <= high; n++)
                    {
                        documented.Add($"ASM{n:D4}");
                    }
                }
            }
        }

        return documented;
    }

    /// <summary>
    /// The codes the tests assert: a code in a C# string literal of any test project, a mark in a
    /// case of the inline assembly tests, or a code anywhere in a scenario.json or a test project's
    /// MSBuild files.
    /// </summary>
    /// <returns>The asserted codes.</returns>
    /// <remarks>
    /// Two kinds of file are left out. This file, whose lists name every untested code, asserts
    /// none of them. The OpenBugs files (<c>OpenBugs.cs</c>, <c>OpenBugs.*.cs</c>) assert behavior
    /// that does not work yet (<see cref="OpenBugsAttribute"/>), so a code they name is not proven
    /// until their test passes and leaves that file.
    /// </remarks>
    private static HashSet<string> AssertedCodes()
    {
        var asserted = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in Repository.Files("tests", ".cs").Where(f => Path.GetFileName(f) != $"{nameof(GivenThatWeHaveAsmCodes)}.cs" && !GivenThatWeHaveOpenBugs.IsOpenBugsFile(f)))
        {
            foreach (Match match in AssertedCode().Matches(File.ReadAllText(file)))
            {
                asserted.Add(match.Groups["code"].Value);
            }
        }

        foreach (string file in Repository.Files("tests/scenarios", ".json").Concat(Repository.Files("tests/projects", ".asmproj", ".csproj", ".props", ".targets")))
        {
            foreach (Match match in LiteralCode().Matches(File.ReadAllText(file)))
            {
                asserted.Add(match.Value);
            }
        }

        return asserted;
    }

    /// <summary>A code attribute of an MSBuild Error or Warning: <c>Code="ASMnnnn"</c> (group "code").</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"Code=""(?<code>ASM\d{4})""")]
    private static partial Regex CodeAttribute();

    /// <summary>A code where C# raises it: a string literal, <c>"ASMnnnn"</c>, or a message in MSBuild's form that a tool prints, <c>error ASMnnnn:</c> (group "code").</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"""(?<code>ASM\d{4})""|(?:error|warning) (?<code>ASM\d{4}):")]
    private static partial Regex RaisedCode();

    /// <summary>
    /// A code where a test asserts it: a string literal, the mark of an analyzer case, <c>[|word|]{ASMnnnn}</c>, or the expectation beside a planted mistake,
    /// <c>// error ASMnnnn: word</c> (group "code").
    /// </summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"""(?<code>ASM\d{4})""|\|\]\{(?<code>ASM\d{4})\}|(?:error|warning) (?<code>ASM\d{4}):")]
    private static partial Regex AssertedCode();

    /// <summary>A code anywhere in text, as a whole word.</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"\bASM\d{4}\b")]
    private static partial Regex LiteralCode();

    /// <summary>Any ASM code in a raising form, with any number of digits (group "digits"), to find malformed ones.</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"(?:Code=|"")ASM(?<digits>\d+)""")]
    private static partial Regex AnyAsmCode();

    /// <summary>A documented range of codes: "ASM0100 to ASM0107", "ASM0109–ASM0112", with optional backticks (groups "low", "high").</summary>
    /// <returns>The regex.</returns>
    [GeneratedRegex(@"ASM(?<low>\d{4})`?\s*(?:to|–|—|-)\s*`?ASM(?<high>\d{4})")]
    private static partial Regex CodeRange();
}
