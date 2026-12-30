using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AsmSdk.Tests.Infrastructure;
using Xunit;

namespace AsmSdk.Tests;

/// <summary>
/// AsmFoundation.Sdk.InlineAssembly, assembly inside C#, end to end: the package is packed from this checkout, projects are built with it, and
/// their programs run on this machine. Three do most of the work: tests/projects/InlineTour puts a text into every place that C# has,
/// tests/projects/InlineCorpus runs 650 texts whose results have to be the same on every machine, and <see cref="RandomPrograms"/> writes C# around texts.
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
        CommandResult pack = sdk.PackInlineAssembly;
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
            $"build/{Id}.props", $"build/{Id}.targets", "build/built.globalconfig", "support/InlineAssembly.cs", "generated/AsmInside.cs", $"tasks/netstandard2.0/{Id}.Tasks.dll",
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
    /// 150 random programs, each written once with texts and once with the same thing in C#, compute the same (<see cref="RandomPrograms"/>). Their texts are simple. What is tried is the C# around them:
    /// functions in functions, closures, loops, try, iterators, async methods, and variables without a value. With the package before 75a72b7 every tenth of them was wrong.
    /// </summary>
    /// <param name="configuration">Release or Debug.</param>
    /// <param name="seed">Which programs. To look for more, set the environment variable ASM_RANDOM_SEED to another number: it is added.</param>
    [Theory]
    [InlineData("Release", 1)]
    [InlineData("Debug", 2)]
    public void Random_programs_compute_the_same_with_texts_and_in_csharp(string configuration, int seed)
    {
        Pack();
        seed += int.TryParse(Environment.GetEnvironmentVariable("ASM_RANDOM_SEED"), out int more) ? more : 0;
        string folder = Own("random-" + configuration, [("App.csproj", OwnProject.Replace("<Nullable>", "<AllowUnsafeBlocks>true</AllowUnsafeBlocks><Nullable>", StringComparison.Ordinal)), .. RandomPrograms.Write(seed, 150)]);
        CommandResult build = sdk.DotnetIn(folder, ["build", "-c", configuration]);
        Assert.True(build.ExitCode == 0, $"seed {seed}: {build.Tail()}");
        foreach ((string setting, string running) in new[] { ("DOTNET_TieredPGO=1", Inside), ("DOTNET_TieredCompilation=0", Inside), ("ASM_INSIDE=0", Called) })
        {
            CommandResult run = Run(Path.Combine(folder, "bin", configuration, "net10.0", "App.dll"), [setting]);
            Assert.True(run.ExitCode == 0 && run.StdOut.Contains($"900 runs, 0 wrong; {running}", StringComparison.Ordinal), $"seed {seed}, {setting}: {run.Output}");
        }
    }

    /// <summary>
    /// Microsoft's tool for test coverage, which Visual Studio, VS Code and Azure DevOps use, writes a counter behind every call, and so between a text's own call and the room behind it. The texts
    /// stand inside all the same: otherwise a test that wants an exception of a text would end the whole test run. Mostly it is a debug build that is measured.
    /// </summary>
    /// <param name="configuration">Debug or Release.</param><param name="settings">Environment variables, parted by spaces.</param>
    [Theory]
    [InlineData("Debug", "")]
    [InlineData("Release", "")]
    [InlineData("Release", "DOTNET_TieredCompilation=0")]
    public void The_tour_passes_while_its_coverage_is_measured(string configuration, string settings)
    {
        Make("build", Project("InlineTour"), "-c", configuration);
        string folder = Published("counted-" + configuration), program = Path.Combine(folder, "InlineTour.dll");
        CommandResult counted = sdk.Once("count " + configuration, () =>
        {
            string built = Path.GetDirectoryName(Built("InlineTour", configuration))!;
            foreach (string file in Directory.GetFiles(built, "*", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(folder, Path.GetRelativePath(built, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy, overwrite: true);
            }
            return Command.Run(CoverageTool(), ["instrument", program], Repo.Root);
        });
        Assert.True(counted.ExitCode == 0, counted.Output);
        AssertTour(Run(program, settings.Split(' ', StringSplitOptions.RemoveEmptyEntries)), All);
    }

    /// <summary>In a report about test coverage a text is one line, which has run or has not, and the package's own types are not there.</summary>
    [Fact]
    public void A_text_is_one_line_of_a_coverage_report()
    {
        Pack();
        string[] lines =
        [
            "System.Console.WriteLine($\"{Work.Twice(20)} {Work.Sum(1, 1)}\"); // ran",
            "static class Work",
            "{",
            "    public static int Twice(int n) => asm[\"lea eax, [n + n]\"] ?? 2 * n; // ran",
            "    public static int Sum(int a, int b)",
            "    {",
            "        asm = \"add a, b\"; // ran",
            "        if (a > 5) asm = $\"sub {a}, {Two()}\"; else // ran",
            "        asm = \"shl a, 1\"; // ran",
            "        return a; // ran",
            "    }",
            "    private static int Two() => 2; // did not",
            "    public static void Never(int a) { }",
            "    public static int NeverEither(int a)",
            "    {",
            "        asm = \"inc a\"; // did not",
            "        return a; // did not",
            "    }",
            "}",
        ];
        string folder = Own("coverage", ("App.csproj", OwnProject), ("Program.cs", string.Join('\n', lines) + "\n"));
        CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release"]);
        Assert.True(build.ExitCode == 0, build.Tail());
        string program = Path.Combine(folder, "bin", "Release", "net10.0", "App.dll"), report = Path.Combine(folder, "report.xml"), tool = CoverageTool();
        CommandResult counted = Command.Run(tool, ["instrument", program], folder), run = Command.Run(tool, ["collect", "-f", "cobertura", "-o", report, "dotnet", program], folder);
        Assert.True(counted.ExitCode == 0 && run.ExitCode == 0, counted.Output + run.Output);
        Assert.Contains("40 4", run.StdOut, StringComparison.Ordinal);

        XElement[] classes = [.. XDocument.Load(report).Descendants("class")];
        Assert.Equal(["Program", "Work"], classes.Select(c => c.Attribute("name")!.Value).Order(StringComparer.Ordinal));
        Dictionary<int, bool> ran = classes.Descendants("line").GroupBy(l => (int)l.Attribute("number")!).ToDictionary(g => g.Key, g => g.Any(l => (int)l.Attribute("hits")! > 0));
        Assert.All(lines.Index().Where(l => l.Item.Contains("// ", StringComparison.Ordinal)), l => Assert.True(ran.TryGetValue(l.Index + 1, out bool found) && found == l.Item.EndsWith("// ran", StringComparison.Ordinal), $"line {l.Index + 1}: {l.Item}"));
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

        Make("pack", Repo.TestProjectPath("InlinePair", "Library", "InlinePair.Library.csproj"), "-c", "Release", "-p:IncludeSymbols=true", "-p:IncludeSource=true");
        using ZipArchive package = ZipFile.OpenRead(Path.Combine(Repo.Artifacts, "packages", "Test.InlinePair.1.0.0.nupkg")), sources = ZipFile.OpenRead(Path.Combine(Repo.Artifacts, "packages", "Test.InlinePair.1.0.0.symbols.nupkg"));
        Assert.Equal(3, package.Entries.Count(e => e.Name == "InlinePair.Library.dll"));
        // Whoever looks into the sources of a library wants to see what was written, and not what the compiler has got.
        Assert.Contains(sources.Entries, e => e.FullName.EndsWith("/Library/Sums.cs", StringComparison.Ordinal));
        Assert.DoesNotContain(sources.Entries, e => e.FullName.Contains("/copies/", StringComparison.Ordinal));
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
        Assert.Single(Directory.GetFiles(Path.Combine(own, "copies"), "*.cs", SearchOption.AllDirectories));
        File.WriteAllText(Path.Combine(folder, "Program.cs"), "System.Console.WriteLine($\"nothing {Other.Two}\");\n");
        Assert.Equal(("nothing 3", false), Build());
        Assert.Empty(Directory.GetFiles(Path.Combine(own, "copies"), "*", SearchOption.AllDirectories));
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

    /// <summary>
    /// What .NET's own analyzers have to say about a project, all of them, is the same whether its texts are still strings, as in an editor, or machine code, as in a build: at the same lines and
    /// columns, with the settings of each folder, and for a file that is not in UTF-8. Only a missing header is said in the editor alone, and no rule here asks for one.
    /// </summary>
    [Fact]
    public void Other_analyzers_say_the_same_with_and_without_the_build_step()
    {
        Pack();
        const string Program = "using System;\nconsole();\nstatic void console() { int some_name = 20; asm = \"add some_name, some_name\"; Console.WriteLine($\"{some_name} {(int)\"\u20ac\"[0]} {App.Older.Work.Run(1, null)}\"); }\n";
        // Each text has its lines for itself: beside other C# the analyzers are silent on them. And it is formatted as .NET wants it, but for one line, because behind a text the rule about
        // that may name the next line instead of the end of the one before.
        const string Work = "using System;\nnamespace App.Older;\n\npublic static class Work\n{\n    public static int Run(int a, int[] list)\n    {\n        int unused;\n        if (a > 0)\n            asm = \"add a, 1\";\n        else\n            a = list.Length;\n"
            + "        int Bad_name = asm[\"lea eax, [a + a]\"] ?? 2 * a; a += Bad_name;\n        asm = $\"\"\"\n            add {a}, {list?.Length ?? 1}\n            \"\"\";\n        return a;\n    }\n    public static int  Untidy(int a) => a;\n}\n";
        string folder = Own("others",
            ("App.csproj", OwnProject.Replace("<Nullable>enable</Nullable>", "<Nullable>enable</Nullable><AnalysisLevel>latest-all</AnalysisLevel><EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild><CodePage>1252</CodePage><TreatWarningsAsErrors>false</TreatWarningsAsErrors>")),
            (".editorconfig", "root = true\n[*.cs]\ndotnet_analyzer_diagnostic.severity = warning\n"), ("Program.cs", ""),
            ("Older/.editorconfig", "[*.cs]\ndotnet_diagnostic.CA1707.severity = none\ndotnet_diagnostic.CS0168.severity = suggestion\n"), ("Older/Work.cs", Work));
        // One character that would be another one in UTF-8, or none at all.
        File.WriteAllBytes(Path.Combine(folder, "Program.cs"), [.. Program.Select(c => c == '\u20ac' ? (byte)0x80 : (byte)c)]);

        string[] written = Heard("-p:_AsmInlineBuilds=false"), built = Heard("-p:_AsmInlineBuilds=true");
        Assert.Equal(written, built);
        Assert.Contains(written, w => w.StartsWith("Program.cs(3,", StringComparison.Ordinal));
        Assert.Contains(written, w => w.StartsWith("Work.cs(12,", StringComparison.Ordinal));
        Assert.Contains(written, w => w.StartsWith("Work.cs(19,", StringComparison.Ordinal));
        // What the folder's own .editorconfig has switched off.
        Assert.DoesNotContain(written, w => w.StartsWith("Work.cs", StringComparison.Ordinal) && (w.EndsWith("CA1707", StringComparison.Ordinal) || w.EndsWith("CS0168", StringComparison.Ordinal)));
        Assert.Equal("40 8364 7", Run(Path.Combine(folder, "bin", "Release", "net10.0", "App.dll"), []).StdOut.Trim());

        // The build's warnings, each once, in the files' order.
        string[] Heard(string property)
        {
            CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release", "--no-incremental", property]);
            Assert.True(build.ExitCode == 0, build.Tail());
            return [.. Regex.Matches(build.StdOut, @"(\w+\.cs\(\d+,\d+\)): warning (\w+)").Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value}").Distinct().Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// What source generators write comes too late for the build step: the C# of a .razor file, and a type that a text uses. Both are errors at the text, because it would do nothing.
    /// In the other half of a component's class a text works as everywhere.
    /// </summary>
    [Fact]
    public void A_text_that_comes_too_late_stops_the_build()
    {
        Pack();
        const string Code = "int Add(int a, int b)\n    {\n        asm = \"add a, b\";\n        return a;\n    }\n";
        string page = OwnProject.Replace("Microsoft.NET.Sdk\"", "Microsoft.NET.Sdk.Razor\"").Replace("<OutputType>Exe</OutputType>", "").Replace("<ItemGroup>", "<ItemGroup><FrameworkReference Include=\"Microsoft.AspNetCore.App\" />");
        string folder = Own("razor", ("App.csproj", page), ("Counter.razor", "@namespace App\n<p>@Add(1, 2)</p>\n"), ("Counter.razor.cs", $"namespace App;\npublic partial class Counter\n{{\n    public static {Code}}}\n"));
        CommandResult beside = sdk.DotnetIn(folder, ["build", "-c", "Release"]);
        Assert.True(beside.ExitCode == 0, beside.Tail());
        File.Delete(Path.Combine(folder, "Counter.razor.cs"));
        File.AppendAllText(Path.Combine(folder, "Counter.razor"), $"@code {{\n    {Code}}}\n");
        Assert.Matches(@"Counter\.razor\(6,9\): error ASM0227: .*Name\.razor\.cs", Refused(folder));

        // .NET's own generator for JSON writes the property Default.
        folder = Own("generated", ("App.csproj", OwnProject), ("Program.cs", "using System.Text.Json.Serialization;\nint n = 1;\nasm = $\"add {n}, {Names.Default.GetHashCode()}\";\nSystem.Console.WriteLine(n);\n[JsonSerializable(typeof(int))] internal sealed partial class Names : JsonSerializerContext;\n"));
        Assert.Matches(@"Program\.cs\(3,1\): error ASM0227: .*a type of C# itself", Refused(folder));

        // What the build says, which must be nothing else.
        string Refused(string project)
        {
            CommandResult build = sdk.DotnetIn(project, ["build", "-c", "Release"]);
            Assert.NotEqual(0, build.ExitCode);
            Assert.Equal(["ASM0227"], Regex.Matches(build.StdOut, @"error (\w+\d+):").Select(m => m.Groups[1].Value).Distinct());
            return build.StdOut;
        }
    }

    /// <summary>
    /// A project that maps its paths, as a CI build with Source Link does it, gives the same program byte by byte whatever its folder is called, debug information included. The generated C#, whose checksum is
    /// a part of that, may not say where it lies.
    /// </summary>
    [Fact]
    public void A_build_gives_the_same_program_in_every_folder()
    {
        Pack();
        const string Source = "int n = 19;\nasm = \"\"\"\n    add n, n\n    \"\"\"; asm = $\"add {n}, {Two()}\";\nSystem.Console.WriteLine(asm[\"lea eax, [n + 2]\"] ?? n + 2);\nstatic int Two([System.Runtime.CompilerServices.CallerFilePath] string? path = null) => path == \"/_/Program.cs\" ? 2 : 0;\n";
        string[] folders = [.. new[] { "same-one", "same-number-two" }.Select(name => Own(name, ("App.csproj", OwnProject), ("Program.cs", Source)))];
        foreach (string folder in folders)
        {
            CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release", $"-p:PathMap={folder}=/_"]);
            Assert.True(build.ExitCode == 0, build.Tail());
            Assert.Equal("42", Run(Path.Combine(folder, "bin", "Release", "net10.0", "App.dll"), []).StdOut.Trim());
        }
        foreach (string file in new[] { "App.dll", "App.pdb" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(folders[0], "bin", "Release", "net10.0", file)), File.ReadAllBytes(Path.Combine(folders[1], "bin", "Release", "net10.0", file)));
    }

    /// <summary>What a build says when the trouble is not in the texts: one code, whatever else is wrong, and nothing goes on from there. The message names what the project can change.</summary>
    /// <param name="properties">MSBuild properties, parted by spaces.</param><param name="expected">The only code in the output.</param><param name="names">What the message has to name.</param>
    [Theory]
    [InlineData("-p:AsmInlineToolsPath=nowhere/", "ASM0293", "The one that AsmInlineToolsPath names")]
    [InlineData("-p:AsmInlineToolsPath=../", "ASM0293", "The folder that AsmInlineToolsPath names")]
    [InlineData("-p:NETCoreSdkVersion=9.0.100", "ASM0294", "9.0.100")]
    [InlineData("-p:AllowUnsafeBlocks=false", "ASM0295", "AllowUnsafeBlocks")]
    [InlineData("-p:_AsmInlineStep=nothing.dll", "ASM0296", "-v:normal")]
    [InlineData("-p:LangVersion=11", "ASM0297", "C# 11")]
    public void A_project_hears_what_is_missing(string properties, string expected, string names)
    {
        Pack();
        string folder = Own("missing", ("App.csproj", OwnProject), ("Program.cs", "int n = 20;\nasm = \"add n, n\";\nSystem.Console.WriteLine(n);\n"));
        CommandResult build = sdk.DotnetIn(folder, ["build", "-c", "Release", .. properties.Split(' ')]);
        Assert.NotEqual(0, build.ExitCode);
        Assert.Equal([expected], Regex.Matches(build.StdOut, @"error (\w+\d+):").Select(m => m.Groups[1].Value).Distinct());
        Assert.Contains(names, build.StdOut);
    }

    /// <summary>
    /// Assemblers of the project's own, for a build machine that the package has none for, such as Alpine Linux. The folder is named from the project's, and the build is
    /// started from another one. That the build uses it and not the package's, the test above says: with a folder that lacks them it stops.
    /// </summary>
    [Fact]
    public void A_project_may_bring_its_own_assemblers()
    {
        Pack();
        string folder = Own("own-assemblers", ("App.csproj", OwnProject.Replace("<OutputType>", "<AsmInlineToolsPath>assemblers</AsmInlineToolsPath><OutputType>", StringComparison.Ordinal)), ("Program.cs", "int n = 20;\nasm = \"add n, n\";\nSystem.Console.WriteLine(n);\n"));
        string assemblers = Directory.CreateDirectory(Path.Combine(folder, "assemblers")).FullName, staged = Path.Combine(Repo.Artifacts, "toolchain", Repo.HostRid, "tools");
        foreach (string file in Directory.GetFiles(staged).Where(f => Path.GetFileNameWithoutExtension(f) is "nasm" or "llvm-mc")) File.Copy(file, Path.Combine(assemblers, Path.GetFileName(file)));
        CommandResult build = sdk.Dotnet("build", Path.Combine(folder, "App.csproj"), "-c", "Release");
        Assert.True(build.ExitCode == 0, build.Tail());
        Assert.Equal("40", Run(Path.Combine(folder, "bin", "Release", "net10.0", "App.dll"), []).StdOut.Trim());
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

    /// <summary>
    /// The shortest way to try it: one file, without a project. dotnet run has shortcuts for such a file: it starts nothing when the file is the same as before, and the
    /// compiler alone when only the file has changed. That one would compile what the build step had made of the file the last time.
    /// </summary>
    [Fact]
    public void A_program_of_a_single_file_needs_one_line_for_the_package()
    {
        Pack();
        string folder = Own("file", ("sum.cs", "int a = 40, b = 2;\na += b;\nConsole.WriteLine(a);\n")), file = Path.Combine(folder, "sum.cs");
        Assert.Equal("42", Said());
        File.WriteAllText(file, $"#!/usr/bin/env dotnet\n#:package {Id}@{sdk.Version}\nint a = 40, b = 2;\nasm = \"add a, b\";\nConsole.WriteLine($\"{{a}} {{asm.running}}\");\n");
        Assert.Equal($"42 {Inside}", Said());
        File.WriteAllText(file, File.ReadAllText(file).Replace("add a, b", "add a, b; add a, b"));
        Assert.Equal($"44 {Inside}", Said());
        File.WriteAllText(file, File.ReadAllText(file).Replace("{a} ", "{a + 100} "));
        Assert.Equal($"144 {Inside}", Said());
        Assert.Equal($"144 {Inside}", Said());

        // What the program says when somebody runs the file.
        string Said()
        {
            CommandResult run = sdk.DotnetCommandIn(folder, ["run", "sum.cs"]);
            Assert.True(run.ExitCode == 0, run.Tail());
            return run.StdOut.Trim();
        }
    }

    /// <summary>Microsoft's tool for test coverage. It puts its counters into a finished assembly and collects what they say. A fixed version: what it writes between .NET's instructions is what the tests are about.</summary>
    /// <returns>The path of its executable.</returns>
    private string CoverageTool()
    {
        string folder = Published("dotnet-coverage");
        CommandResult install = sdk.Once("install dotnet-coverage", () => sdk.DotnetCommand("tool", "install", "dotnet-coverage", "--version", "18.12.0", "--tool-path", folder, "--configfile", Repo.TestProjectPath("nuget.config")));
        Assert.True(install.ExitCode == 0, install.Tail());
        return Executable(folder, "dotnet-coverage");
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
    /// <param name="name">The folder's name.</param><param name="files">The files and what is in them. A name may begin with a folder of its own.</param>
    /// <returns>The new folder.</returns>
    private static string Own(string name, params (string Name, string Text)[] files)
    {
        string root = Directory.CreateDirectory(Path.Combine(Repo.Artifacts, "inline-projects")).FullName, folder = Path.Combine(root, name);
        foreach (string file in new[] { "nuget.config", "Directory.Build.props" }) File.Copy(Repo.TestProjectPath(file), Path.Combine(root, file), overwrite: true);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        foreach ((string file, string text) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
            File.WriteAllText(Path.Combine(folder, file), text);
        }
        return folder;
    }
}
