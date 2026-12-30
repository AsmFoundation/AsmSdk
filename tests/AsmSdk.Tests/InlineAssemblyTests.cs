using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

/// <summary>
/// AsmFoundation.Sdk.InlineAssembly, assembly inside C#, end to end: the package is packed from this checkout, projects are built with it, and
/// their programs run on this machine. Two of them do most of the work: tests/projects/InlineTour puts a text into every place that C# has, and
/// tests/projects/InlineCorpus runs 650 texts whose results have to be the same on every machine.
/// </summary>
/// <remarks>
/// What the reader, the checks and the translators do with a single text is the matter of tests/AsmSdk.InlineAssembly.Tests, which needs seconds. Here is what only
/// a real build shows, and what only a real CPU shows: on the ARM64 machines nearly all texts are translations.
/// <para>
/// "0 places called" is a part of every result: the package counts the places where it could not put a text into .NET's machine code and had to
/// leave a call. The results are right then, too, but nobody has asked for a call.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture), which has the local feed and the isolated NuGet cache.</param>
[Collection(InPlaceCollection.Name)]
public sealed partial class InlineAssemblyTests(SdkUnderTest sdk)
{
    /// <summary>What a program says when its texts stand in the middle of .NET's machine code, and when they are called.</summary>
    private const string Inside = "machine code inside C#'s own", Called = "machine code, called";
    /// <summary>How many checks the tour has at least, and without those about exceptions of the CPU, which need a text inside.</summary>
    private const int All = 114, WithoutFaults = 90;
    /// <summary>The same for "InlineTour often", which makes all but three of the checks a hundred times.</summary>
    private const int Often = 100 * (All - 3) + 3, OftenWithoutFaults = 100 * (WithoutFaults - 3) + 3;

    /// <summary>The package's name.</summary>
    private const string Id = "AsmFoundation.Sdk.InlineAssembly";

    /// <summary>The summary line of the tour.</summary>
    /// <returns>A match with the groups passed, failed, running and called.</returns>
    [GeneratedRegex(@"^(?<passed>\d+) passed, (?<failed>\d+) failed on .*?; (?<running>.*?), (?<called>\d+) places called", RegexOptions.Multiline)]
    private static partial Regex Summary { get; }

    /// <summary>The place of a mark in a source file of InlineMistakes, and what it has to be about.</summary>
    /// <returns>Matches with the groups kind, code and about.</returns>
    [GeneratedRegex(@"(?<kind>error|warning) (?<code>ASM\d{4}): (?<about>.+?)(?= \| |\r?$)", RegexOptions.Multiline)]
    private static partial Regex Mark { get; }

    /// <summary>MSBuild's form of an error or a warning, with a range of characters.</summary>
    /// <returns>Matches with the groups file, line, from, to, kind and code.</returns>
    [GeneratedRegex(@"(?<file>\w+\.cs)\((?<line>\d+),(?<from>\d+),\k<line>,(?<to>\d+)\): (?<kind>error|warning) (?<code>ASM\d{4}):")]
    private static partial Regex Said { get; }

    /// <summary>The packed package. Packing it is the first step of every test here, because the projects restore it.</summary>
    /// <returns>The path of the .nupkg in the local feed.</returns>
    private string Pack()
    {
        CommandResult pack = sdk.Once("pack " + Id, () => sdk.Dotnet("pack", $"src/{Id}/{Id}.csproj", "-c", "Release"));
        Assert.True(pack.ExitCode == 0, pack.Tail());
        return Path.Combine(Repo.Artifacts, "packages", $"{Id}.{sdk.Version}.nupkg");
    }

    /// <summary>Builds or publishes a project, once, and stops the test when that fails.</summary>
    /// <param name="verb">build, publish or pack.</param><param name="project">The project file.</param><param name="arguments">More arguments.</param>
    /// <returns>The command's result.</returns>
    private CommandResult Make(string verb, string project, params string[] arguments)
    {
        Pack();
        CommandResult result = sdk.Once($"{verb} {project} {string.Join(' ', arguments)}", () => sdk.Dotnet([verb, project, .. arguments]));
        if (verb == "publish" && arguments.Contains("-p:PublishAot=true")) NativeLayoutTests.SkipWithoutNativeAotLinker(result);
        Assert.True(result.ExitCode == 0, result.Tail());
        return result;
    }

    /// <summary>Runs a program that a test has built.</summary>
    /// <param name="program">A .dll, which dotnet starts, or an executable.</param><param name="settings">Environment variables, each as NAME=value.</param><param name="arguments">The program's arguments.</param>
    /// <returns>The program's result.</returns>
    private static CommandResult Run(string program, string[] settings, params string[] arguments)
    {
        Dictionary<string, string?> environment = settings.Select(s => s.Split('=', 2)).ToDictionary(s => s[0], s => (string?)s[1]);
        return program.EndsWith(".dll", StringComparison.Ordinal) ? Command.Run("dotnet", [program, .. arguments], Repo.Root, environment) : Command.Run(program, arguments, Repo.Root, environment);
    }

    /// <summary>Checks the tour's summary line.</summary>
    /// <param name="run">The program's result.</param><param name="least">How many checks there have to be.</param><param name="running">What the program has to say about its texts.</param>
    private static void AssertTour(CommandResult run, int least, string running = Inside)
    {
        Match summary = Summary.Match(run.StdOut);
        Assert.True(run.ExitCode == 0 && summary.Success, run.Output);
        Assert.Equal(("0", running, "0"), (summary.Groups["failed"].Value, summary.Groups["running"].Value, summary.Groups["called"].Value));
        Assert.True(int.Parse(summary.Groups["passed"].Value) >= least, run.Output);
    }

    /// <summary>Checks the corpus's lines against the ones that every machine gives.</summary>
    /// <param name="run">The program's result.</param><param name="running">What the program has to say about its texts.</param>
    private static void AssertCorpus(CommandResult run, string running = Inside)
    {
        Assert.True(run.ExitCode == 0, run.Output);
        // A text whose division the CPU stops has no result where it is only called: that would end the program.
        string[] results = File.ReadAllLines(Repo.TestProjectPath("InlineCorpus", "results.txt")), found = run.StdOut.TrimEnd().Split('\n', StringSplitOptions.TrimEntries),
            expected = [.. results.Select(l => running == Called && l.Split(' ') is [var number, _, "stops"] ? $"{number} stops" : l), $"running: {running}, 0 of them called"];
        // Only the numbers that differ: InlineCorpus <number> shows one text state by state.
        Assert.Empty(expected.Except(found));
        Assert.Equal(expected.Length, found.Length);
    }

    /// <summary>The project file of one of the programs.</summary><param name="name">Its name.</param><returns>The full path.</returns>
    private static string Project(string name) => Repo.TestProjectPath(name, name + ".csproj");

    /// <summary>What a build puts into its output folder.</summary><param name="name">The program's name.</param><param name="configuration">Debug or Release.</param><param name="framework">The target framework.</param><returns>The .dll.</returns>
    private static string Built(string name, string configuration = "Release", string framework = "net10.0") => Repo.TestProjectPath(name, "bin", configuration, framework, name + ".dll");

    /// <summary>A folder for a published program.</summary><param name="name">The folder's name.</param><returns>The full path under artifacts/test-run, which each run of the suite starts without.</returns>
    private static string Published(string name) => Path.Combine(Repo.Artifacts, "test-run", "inline-" + name);

    /// <summary>A published program's own executable.</summary><param name="folder">The folder.</param><param name="name">The program's name.</param><returns>Its path on this system.</returns>
    private static string Executable(string folder, string name) => Path.Combine(folder, name + (OperatingSystem.IsWindows() ? ".exe" : ""));

    /// <summary>
    /// The package has the words, the checks, the build step and this machine's assemblers, wants nothing else from NuGet, and is a tool for
    /// building only: nobody who uses a library made with it gets it, too.
    /// </summary>
    [Fact]
    public void The_package_has_all_that_a_project_needs()
    {
        using ZipArchive package = ZipFile.OpenRead(Pack());
        HashSet<string> files = [.. package.Entries.Select(e => e.FullName)];
        string[] machines = [.. sdk.StagedRids.Intersect(["win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-arm64"])];
        Assert.Contains(Repo.HostRid, machines);
        string[] expected =
        [
            .. new[] { "Analyzer", "Editing", "Colors" }.Select(p => $"analyzers/dotnet/cs/{Id}.{p}.dll"),
            $"build/{Id}.props", $"build/{Id}.targets", "support/InlineAssembly.cs", "generated/AsmInside.cs", $"tasks/netstandard2.0/{Id}.Tasks.dll",
            $"tools/net10.0/{Id}.Build.dll", $"tools/net10.0/{Id}.Build.runtimeconfig.json", $"tools/net10.0/{Id}.Analyzer.dll", "README.md", "LICENSE", "icon.png",
            .. machines.SelectMany(m => new[] { "nasm", "llvm-mc" }.Select(t => $"tools/{m}/{t}{(m.StartsWith("win", StringComparison.Ordinal) ? ".exe" : "")}").Concat([$"tools/{m}/LICENSE.nasm.txt", $"tools/{m}/LICENSE.llvm.txt"])),
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), files.Where(f => !f.StartsWith("_rels/", StringComparison.Ordinal) && !f.StartsWith("package/", StringComparison.Ordinal) && f != "[Content_Types].xml" && !f.EndsWith(".nuspec", StringComparison.Ordinal)).Order(StringComparer.Ordinal));

        using Stream nuspec = package.GetEntry(Id + ".nuspec")!.Open();
        XElement metadata = XDocument.Load(nuspec).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
        Assert.Equal("true", metadata.Elements().Single(e => e.Name.LocalName == "developmentDependency").Value);
        Assert.Equal("BSD-2-Clause AND Apache-2.0 WITH LLVM-exception AND Apache-2.0", metadata.Elements().Single(e => e.Name.LocalName == "license").Value);
        Assert.DoesNotContain(metadata.Descendants(), e => e.Name.LocalName == "dependency");
    }

    /// <summary>
    /// The tour on this machine, in all the ways in which .NET makes machine code: step by step, at once with all optimizations, a hundred times over until every step
    /// has come, with and without the profile that .NET takes meanwhile, and while the garbage collector stops all threads all the time. And without
    /// the part of the package that looks at .NET's code: then every text is called and gives the same results.
    /// </summary>
    /// <param name="arguments">The program's arguments, parted by spaces.</param><param name="settings">Environment variables, parted by spaces.</param>
    /// <param name="least">How many checks there have to be.</param><param name="running">What the program has to say about its texts.</param>
    [Theory]
    [InlineData("", "", All, Inside)]
    [InlineData("", "DOTNET_TieredCompilation=0", All, Inside)]
    [InlineData("often", "", Often, Inside)]
    [InlineData("often", "DOTNET_TieredPGO=0", Often, Inside)]
    [InlineData("stress", "", All + 1, Inside)]
    [InlineData("stress", "DOTNET_TieredCompilation=0 DOTNET_gcServer=1", All + 1, Inside)]
    [InlineData("often", "ASM_INSIDE=0", OftenWithoutFaults, Called)]
    public void The_tour_passes_on_this_machine(string arguments, string settings, int least, string running)
    {
        Make("build", Project("InlineTour"), "-c", "Release");
        AssertTour(Run(Built("InlineTour"), settings.Split(' ', StringSplitOptions.RemoveEmptyEntries), arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)), least, running);
    }

    /// <summary>A debug build, where .NET keeps every variable in memory and optimizes nothing, however often a method runs.</summary>
    [Fact]
    public void The_tour_passes_in_a_debug_build()
    {
        Make("build", Project("InlineTour"), "-c", "Debug");
        AssertTour(Run(Built("InlineTour", "Debug"), [], "often"), Often);
    }

    /// <summary>
    /// The newest .NET on this machine runs the program that was built for .NET 10. The package knows the inside of .NET 10 and .NET 11, and leaves the texts called on
    /// one that comes later; this is the test that will say so.
    /// </summary>
    [Fact]
    public void The_tour_passes_on_the_newest_runtime()
    {
        Make("build", Project("InlineTour"), "-c", "Release");
        CommandResult run = Command.Run("dotnet", ["--roll-forward", "LatestMajor", Built("InlineTour"), "often"], Repo.Root);
        if (run.StdOut.Contains("with .NET 10.", StringComparison.Ordinal)) Assert.Skip("this machine has no .NET runtime that is newer than 10");
        AssertTour(run, Often);
    }

    /// <summary>A project for .NET 8. Nothing is known about the inside of that one, so its texts are called.</summary>
    [Fact]
    public void The_tour_passes_with_an_older_target_framework()
    {
        CommandResult runtimes = Command.Run("dotnet", ["--list-runtimes"], Repo.Root);
        if (!runtimes.StdOut.Contains("Microsoft.NETCore.App 8.", StringComparison.Ordinal)) Assert.Skip("net8.0 programs need the .NET 8 runtime, which this machine lacks (dotnet --list-runtimes)");
        string folder = Published("net8.0");
        Make("publish", Project("InlineTour"), "-c", "Release", "-p:TourFramework=net8.0", "-o", folder);
        AssertTour(Run(Path.Combine(folder, "InlineTour.dll"), [], "often"), OftenWithoutFaults, Called);
    }

    /// <summary>
    /// The ways to publish a program. Compiled ahead of time in part (ReadyToRun), methods with a text still have to go through the JIT, and the package sees to
    /// that. Trimmed, the package's own methods have to stay. In one file with .NET in it nobody can reach the JIT, so the texts are called.
    /// </summary>
    /// <param name="name">A word for the folder.</param><param name="switches">MSBuild properties, parted by spaces.</param><param name="alone">Whether .NET comes along.</param><param name="running">What the program has to say about its texts.</param>
    [Theory]
    [InlineData("ready", "-p:PublishReadyToRun=true", false, Inside)]
    [InlineData("ready-alone", "-p:PublishReadyToRun=true", true, Inside)]
    [InlineData("single", "-p:PublishSingleFile=true", false, Inside)]
    [InlineData("trimmed", "-p:PublishTrimmed=true", true, Inside)]
    [InlineData("single-alone", "-p:PublishSingleFile=true", true, Called)]
    public void The_tour_passes_when_it_is_published(string name, string switches, bool alone, string running)
    {
        string folder = Published(name);
        Make("publish", Project("InlineTour"), ["-c", "Release", "-r", Repo.HostRid, alone ? "--self-contained" : "--no-self-contained", .. switches.Split(' '), "-o", folder]);
        int least = running == Inside ? All : WithoutFaults;
        AssertTour(Run(Executable(folder, "InlineTour"), []), least, running);
        AssertTour(Run(Executable(folder, "InlineTour"), ["DOTNET_TieredCompilation=0"]), least, running);
        AssertTour(Run(Executable(folder, "InlineTour"), [], "often"), running == Inside ? Often : OftenWithoutFaults, running);
    }

    /// <summary>
    /// NativeAOT: there is no JIT, and the build puts the texts into the finished program. Not on a Mac, where a program is signed when it is linked: its texts
    /// are called. Skipped on a machine without the linker that NativeAOT needs.
    /// </summary>
    [Fact]
    public void The_tour_and_the_corpus_pass_as_native_programs()
    {
        string running = OperatingSystem.IsMacOS() ? Called : Inside, tour = Published("native-tour"), corpus = Published("native-corpus");
        Make("publish", Project("InlineTour"), "-c", "Release", "-r", Repo.HostRid, "-p:PublishAot=true", "-o", tour);
        Make("publish", Project("InlineCorpus"), "-c", "Release", "-r", Repo.HostRid, "-p:PublishAot=true", "-o", corpus);
        AssertTour(Run(Executable(tour, "InlineTour"), []), running == Inside ? All : WithoutFaults, running);
        AssertTour(Run(Executable(tour, "InlineTour"), [], "stress"), running == Inside ? All + 1 : WithoutFaults, running);
        AssertCorpus(Run(Executable(corpus, "InlineCorpus"), []), running);
    }

    /// <summary>
    /// 650 texts, each from twelve states, leave the same registers, values and memory on every machine. On x64 they run as they are (on Windows some with other registers), on ARM64 as
    /// translations. tests/projects/InlineCorpus/results.txt is from Windows on x64.
    /// </summary>
    /// <param name="settings">Environment variables, parted by spaces.</param><param name="running">What the program has to say about its texts.</param>
    [Theory]
    [InlineData("", Inside)]
    [InlineData("DOTNET_TieredCompilation=0", Inside)]
    [InlineData("ASM_INSIDE=0", Called)]
    public void The_same_text_gives_the_same_result_on_every_machine(string settings, string running)
    {
        Make("build", Project("InlineCorpus"), "-c", "Release");
        AssertCorpus(Run(Built("InlineCorpus"), settings.Split(' ', StringSplitOptions.RemoveEmptyEntries)), running);
    }

    /// <summary>
    /// A library and a program that both have texts, with InternalsVisibleTo between them: the words and the generated types of one do not get into the other's way, both sets of texts stand
    /// inside, and a text goes along when .NET puts the library's method into the program's. The library also builds for .NET 8 and .NET Standard, and its package names no
    /// dependency on the one that it was built with.
    /// </summary>
    [Fact]
    public void Two_assemblies_with_texts_get_along()
    {
        Make("build", Repo.TestProjectPath("InlinePair", "App", "InlinePair.App.csproj"), "-c", "Release");
        string program = Repo.TestProjectPath("InlinePair", "App", "bin", "Release", "net10.0", "InlinePair.App.dll");
        foreach (string setting in new[] { "DOTNET_TieredPGO=1", "DOTNET_TieredCompilation=0" })
        {
            CommandResult run = Run(program, [setting]);
            Assert.True(run.ExitCode == 0, run.Output);
            Assert.Equal($"0 4294967295 42 | {Inside} | {Inside}", run.StdOut.Trim());
        }

        Make("pack", Repo.TestProjectPath("InlinePair", "Library", "InlinePair.Library.csproj"), "-c", "Release");
        using ZipArchive package = ZipFile.OpenRead(Path.Combine(Repo.Artifacts, "packages", "Test.InlinePair.1.0.0.nupkg"));
        Assert.Equal(3, package.Entries.Count(e => e.Name == "InlinePair.Library.dll"));
        using Stream nuspec = package.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal)).Open();
        Assert.DoesNotContain(XDocument.Load(nuspec).Descendants(), e => e.Name.LocalName == "dependency");
    }

    /// <summary>
    /// The build answers every mistake of tests/projects/InlineMistakes with the code that stands behind it, at exactly the words that it is about, and says nothing else.
    /// What the checks find stops the build before an assembler is asked, so there are two files.
    /// </summary>
    /// <param name="which">Checks or Assemblers.</param>
    [Theory]
    [InlineData("Checks")]
    [InlineData("Assemblers")]
    public void Every_mistake_is_marked_where_it_is(string which)
    {
        Pack();
        CommandResult build = sdk.Dotnet("build", Project("InlineMistakes"), "-c", "Release", $"-p:Which={which}");
        Assert.NotEqual(0, build.ExitCode);
        string[] lines = File.ReadAllLines(Repo.TestProjectPath("InlineMistakes", which + ".cs"));
        string[] expected = [.. lines.SelectMany((line, i) => Mark.Matches(line).Select(m => $"line {i + 1}: {m.Groups["kind"].Value} {m.Groups["code"].Value}: {m.Groups["about"].Value.TrimEnd()}"))];
        string[] found = [.. Said.Matches(build.Output).Where(m => m.Groups["file"].Value == which + ".cs").Select(m =>
        {
            int line = int.Parse(m.Groups["line"].Value), from = int.Parse(m.Groups["from"].Value) - 1;
            return $"line {line}: {m.Groups["kind"].Value} {m.Groups["code"].Value}: {lines[line - 1][from..(int.Parse(m.Groups["to"].Value) - 1)]}";
        }).Distinct()];
        Assert.True(expected.Length > 0 && expected.Order().SequenceEqual(found.Order()), $"expected\n{string.Join('\n', expected.Order())}\nfound\n{string.Join('\n', found.Order())}\n{build.Tail()}");
    }

    /// <summary>Assembly in braces, which is no C# and which only the build understands: with else for the other systems, comments with braces in them, and an exception at the right line.</summary>
    [Fact]
    public void Braces_are_another_spelling()
    {
        Make("build", Project("InlineBraces"), "-c", "Release");
        CommandResult run = Run(Built("InlineBraces"), []);
        Assert.True(run.ExitCode == 0, run.Output);
        // A text is one statement, so the exception is at its first line.
        int line = Array.FindIndex(File.ReadAllLines(Repo.TestProjectPath("InlineBraces", "Program.cs")), l => l.Contains("mov first, [p]", StringComparison.Ordinal));
        Assert.Matches($@"^21 100 107 -107 \(4, 3\)\r?\nat .*Program\.cs:line {line}\r?\n?$", run.StdOut);
    }

    /// <summary>
    /// What a second build does: nothing when nothing has changed, the step again when a file has changed, and a program without texts when the last one is gone. dotnet clean leaves none of the
    /// step's files.
    /// </summary>
    [Fact]
    public void A_second_build_does_only_what_is_necessary()
    {
        Pack();
        string folder = Own("incremental", ("App.csproj", OwnProject), ("Program.cs", "int n = 20;\nasm = \"add n, n\";\nSystem.Console.WriteLine($\"{n} {Other.Two}\");\n"), ("Other.cs", "static class Other { public const int Two = 2; }\n"));
        Assert.Equal(("40 2", true), Build());
        Assert.Equal(("40 2", false), Build());
        Change("Other.cs", "Two = 2", "Two = 3");
        Assert.Equal(("40 3", true), Build());
        Change("Program.cs", "add n, n", "add n, 1; add n, n");
        Assert.Equal(("42 3", true), Build());
        Change("App.csproj", "<Nullable>enable</Nullable>", "<Nullable>enable</Nullable><DefineConstants>$(DefineConstants);MORE</DefineConstants>");
        Change("Program.cs", "asm = ", "#if MORE\nasm = \"add n, 100\";\n#endif\nasm = ");
        Assert.Equal(("242 3", true), Build());
        string own = Path.Combine(folder, "obj", "Release", "net10.0", "asm");
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(own, "copies")));
        File.WriteAllText(Path.Combine(folder, "Program.cs"), "System.Console.WriteLine($\"nothing {Other.Two}\");\n");
        Assert.Equal(("nothing 3", false), Build());
        Assert.Empty(Directory.GetFiles(Path.Combine(own, "copies")));
        CommandResult clean = sdk.DotnetIn(folder, ["clean", "-c", "Release"]);
        Assert.True(clean.ExitCode == 0, clean.Tail());
        Assert.True(!Directory.Exists(own) || Directory.GetFiles(own, "*", SearchOption.AllDirectories).Length == 0, "dotnet clean has left files of the assembly step");

        // The program's line, and whether the step has made machine code.
        (string, bool) Build()
        {
            CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release", "-v:n"]);
            Assert.True(build.ExitCode == 0, build.Tail());
            return (Run(Path.Combine(folder, "bin", "Release", "net10.0", "App.dll"), []).StdOut.Trim(), Regex.IsMatch(build.StdOut, @"\d+ places? with assembly in \d+ files?"));
        }

        void Change(string file, string old, string other)
        {
            string path = Path.Combine(folder, file), text = File.ReadAllText(path);
            Assert.Contains(old, text);
            File.WriteAllText(path, text.Replace(old, other));
        }
    }

    /// <summary>What a build says when the trouble is not in the texts: one code, whatever else is wrong, and nothing goes on from there.</summary>
    /// <param name="properties">MSBuild properties, parted by spaces.</param><param name="expected">The only code in the output.</param>
    [Theory]
    [InlineData("-p:AsmInlineToolsPath=nowhere/", "ASM0293")]
    [InlineData("-p:AsmInlineToolsPath=../", "ASM0293")]
    [InlineData("-p:NETCoreSdkVersion=9.0.100", "ASM0294")]
    [InlineData("-p:AllowUnsafeBlocks=false", "ASM0295")]
    [InlineData("-p:_AsmInlineStep=nothing.dll", "ASM0296")]
    [InlineData("-p:LangVersion=11", "ASM0297")]
    public void A_project_hears_what_is_missing(string properties, string expected)
    {
        Pack();
        string folder = Own("missing", ("App.csproj", OwnProject), ("Program.cs", "int n = 20;\nasm = \"add n, n\";\nSystem.Console.WriteLine(n);\n"));
        CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release", .. properties.Split(' ')]);
        Assert.NotEqual(0, build.ExitCode);
        Assert.Equal([expected], Regex.Matches(build.StdOut, @"error (\w+\d+):").Select(m => m.Groups[1].Value).Distinct());
    }

    /// <summary>An address that is right in one place in memory only. Nobody knows where the text will stand, so the build stops, on every machine and for either CPU.</summary>
    /// <param name="text">The text with its word in front.</param>
    [Theory]
    [InlineData("asm.x64 = \"mov rax, .table; movzx eax, byte [rax]; mov n, eax; jmp .done; .table: db 1; .done:\"")]
    [InlineData("asm.arm64 = \"adr x9, table; ldr x9, [x9]; mov n, w9; b done; table: .quad table; done:\"")]
    public void A_text_that_only_one_address_suits_stops_the_build(string text)
    {
        Pack();
        string folder = Own("address", ("App.csproj", OwnProject), ("Program.cs", $"int n = 20;\n{text};\nif (asm.skipped) n = 1;\nSystem.Console.WriteLine(n);\n"));
        CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release"]);
        Assert.NotEqual(0, build.ExitCode);
        Assert.Matches(@"Program\.cs\(2\): error ASM0217: ", build.StdOut);
    }

    /// <summary>What a project wants to hear about a rule: from its .editorconfig, and with NoWarn, as with every other analyzer.</summary>
    /// <param name="config">A line of .editorconfig.</param><param name="property">An MSBuild property.</param><param name="expected">error or warning, or nothing at all.</param>
    [Theory]
    [InlineData("", "", "warning")]
    [InlineData("dotnet_diagnostic.ASM0206.severity = error", "", "error")]
    [InlineData("dotnet_diagnostic.ASM0206.severity = none", "", "")]
    [InlineData("", "-p:NoWarn=ASM0206", "")]
    [InlineData("", "-p:TreatWarningsAsErrors=true", "error")]
    public void A_project_decides_how_bad_a_warning_is(string config, string property, string expected)
    {
        Pack();
        string folder = Own("severity", ("App.csproj", OwnProject), (".editorconfig", $"root = true\n[*.cs]\n{config}\n"), ("Program.cs", "int n = 20;\nasm.x64 = \"add n, n\";\nSystem.Console.WriteLine(n);\n"));
        CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release", property.Length > 0 ? property : "-p:TreatWarningsAsErrors=false"]);
        Assert.Equal(expected, Regex.Match(build.StdOut, @"Program\.cs\(2,1,2,8\): (error|warning) ASM0206").Groups[1].Value);
        Assert.Equal(expected == "error", build.ExitCode != 0);
    }

    /// <summary>The shortest way to try it: one file, without a project.</summary>
    [Fact]
    public void A_program_of_a_single_file_needs_one_line_for_the_package()
    {
        Pack();
        string folder = Own("file", ("sum.cs", $"#!/usr/bin/env dotnet\n#:package {Id}@{sdk.Version}\nint a = 40, b = 2;\nasm = \"add a, b\";\nConsole.WriteLine($\"{{a}} {{asm.running}}\");\n"));
        CommandResult run = sdk.DotnetCommandIn(folder, ["run", "sum.cs"]);
        Assert.True(run.ExitCode == 0, run.Tail());
        Assert.Equal($"42 {Inside}", run.StdOut.Trim());
    }

    /// <summary>A project that a test writes itself.</summary>
    private string OwnProject => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
          </PropertyGroup>
          <ItemGroup><PackageReference Include="{Id}" Version="{sdk.Version}" /></ItemGroup>
        </Project>
        """;

    /// <summary>Writes a small project of a test's own, beside a copy of the shared files of tests/projects, at the same depth: nuget.config names the local feed by a relative path.</summary>
    /// <param name="name">The folder's name.</param><param name="files">The files and what is in them.</param>
    /// <returns>The new folder.</returns>
    private static string Own(string name, params (string Name, string Text)[] files)
    {
        string root = Directory.CreateDirectory(Path.Combine(Repo.Artifacts, "inline-projects")).FullName, folder = Path.Combine(root, name);
        foreach (string file in new[] { "nuget.config", "Directory.Build.props" }) File.Copy(Repo.TestProjectPath(file), Path.Combine(root, file), overwrite: true);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        foreach ((string file, string text) in files) File.WriteAllText(Path.Combine(folder, file), text);
        return folder;
    }
}
