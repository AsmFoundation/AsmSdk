// =============================================================================================
// test-log-summary.cs: what a run of tests/AsmSdk.Tests said, on one screen. A .NET 10
// file-based app, like toolchain/fetch.cs: it needs the .NET SDK only.
//
// Usage (from the repository root):
//   dotnet run .claude/skills/testing/scripts/test-log-summary.cs -- <log> [--job <name>] [--classes] [--all]
//     <log>         the output of `dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj`,
//                   at any verbosity (`--output detailed` also lists the passed cases), finished
//                   or still being written; or a CI log as `gh run view <id> --log` prints it
//                   (job, step and timestamp columns, colour codes), or a job's raw log download
//     --job <name>  only that CI job ("linux-x64", ...): a run's log holds all five, and each
//                   is summarized on its own when no job is named
//     --classes     also print passed / skipped / failed per test class
//     --all         name every case of a skip reason, not only the first three
//
// It prints the run's own totals, each failed case with the first lines of its message, and
// the skipped cases grouped by reason, per CI job when the log holds several. Exit status: 0
// when the log shows no failure, 1 when it does, 2 for a usage error or an unreadable file.
//
// Why a tool and not a grep: two things in these logs mislead a quick look.
//   - Tests that run `dotnet test` themselves (the plug-and-play scenarios, AsmUnitTests) print
//     their child's "Test run summary", indented, inside the log; the first match of
//     "total:" is then a child's ("total: 32"). The run's own summary is the LAST one at
//     column 0.
//   - ScenarioTests names each case by its commands ('CliBuild: dotnet build ... (scenario:
//     "CliBuild")'), not 'AsmSdk.Tests....', so a filter on the namespace drops every scenario.
// =============================================================================================
using System.Text;
using System.Text.RegularExpressions;

return TestLogSummary.Run(args);

/// <summary>
/// Reads one test log and prints its totals, failures and skips (see the file's header for the
/// command line). All state is local to <see cref="Run"/>: the type only groups the parsing
/// helpers and their patterns.
/// </summary>
internal static class TestLogSummary
{
    /// <summary>The usage text printed for -h, --help and every usage error.</summary>
    private const string Usage =
        "usage: dotnet run .claude/skills/testing/scripts/test-log-summary.cs -- <log> [--job <name>] [--classes] [--all]";

    /// <summary>
    /// The timestamp column CI puts before every line ("2026-11-26T14:20:35.7377886Z "), with
    /// the byte order mark GitHub writes at the start of each step's first line.
    /// </summary>
    private static readonly Regex Timestamp =
        new(@"^\uFEFF?\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z ?", RegexOptions.CultureInvariant);

    /// <summary>
    /// ANSI colour sequences: the test platform colours "skipped", "failed" and the summary on
    /// CI ("\e[33mskipped\e[m AsmSdk.Tests..."), which hides the words from a plain match.
    /// </summary>
    private static readonly Regex Ansi = new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.CultureInvariant);

    /// <summary>
    /// One case's result line at column 0: the outcome, the case's display name, and the
    /// duration a case that ran ends with ("(2s 543ms)", "(1m 18s 878ms)", "(9ms)"). Indented
    /// result lines belong to a nested run's output and do not match.
    /// </summary>
    private static readonly Regex Outcome = new(
        @"^(passed|skipped|failed) (.+?)(?: \((?:\d+h )?(?:\d+m )?(?:\d+s )?\d+ms\))?$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The end of a scenario case's display name, 'scenario: "Name"' in parentheses
    /// (ScenarioTests.cs sets it with WithTestDisplayName).
    /// </summary>
    private static readonly Regex ScenarioName = new(@"\(scenario: ""([^""]+)""\)\s*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A file or project name inside a skip reason. Replaced by "*" so that one reason given
    /// for several projects ("no native WebAssembly build for WasmBrowserApp.csproj", "... for
    /// Crc32C.Browser.csproj") is counted as one group.
    /// </summary>
    private static readonly Regex FileToken = new(
        @"[\w.+-]+\.(?:csproj|asmproj|fsproj|vbproj|slnx|sln|dll|exe|so|dylib|wasm|nupkg)\b",
        RegexOptions.CultureInvariant);

    /// <summary>A stack frame line of a failure ("at AsmSdk.Tests.X.Y() in ...:line 175").</summary>
    private static readonly Regex StackFrame = new(@"^at \S+.*\)( in .*)?$", RegexOptions.CultureInvariant);

    /// <summary>One case as the log reported it.</summary>
    /// <param name="Outcome">"passed", "skipped" or "failed".</param>
    /// <param name="Class">The test class ("ProgramTests"; "ScenarioTests" for a scenario).</param>
    /// <param name="Name">The case without the namespace ("ProgramTests.Method(arg: 1)", "ScenarioTests[CliBuild]").</param>
    /// <param name="Detail">The indented lines under the result: a skip's reason, a failure's message and stack.</param>
    private sealed record Case(string Outcome, string Class, string Name, List<string> Detail);

    /// <summary>One line of the log after normalization.</summary>
    /// <param name="Job">The CI job it came from (`gh run view --log`'s first column), or "" for a local log.</param>
    /// <param name="Text">The line as the test platform wrote it.</param>
    private readonly record struct LogLine(string Job, string Text);

    /// <summary>Parses the command line, reads the log and prints the summary.</summary>
    /// <param name="args">The command line (see the file's header).</param>
    /// <returns>0 when no case failed, 1 when one did, 2 for a usage error or an unreadable log.</returns>
    /// <remarks>Never throws for a bad argument or file: both are reported on stderr with status 2.</remarks>
    public static int Run(string[] args)
    {
        // xunit's messages hold "↑" and the clipped lines end in "…": on Windows the console's
        // code page turned both into other characters (measured in Git Bash). UTF-8 is what a
        // terminal or a pipe reading this output expects. Without a console the setter can
        // fail, and the default encoding is then the only one there is.
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
        }

        string? path = null, job = null;
        bool classes = false, all = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--classes":
                    classes = true;
                    break;
                case "--all":
                    all = true;
                    break;
                case "--job" when i + 1 < args.Length:
                    job = args[++i];
                    break;
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    if (args[i].StartsWith('-') || path is not null)
                    {
                        Console.Error.WriteLine($"unexpected argument '{args[i]}'");
                        Console.Error.WriteLine(Usage);
                        return 2;
                    }

                    path = args[i];
                    break;
            }
        }

        if (path is null)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        List<LogLine> lines;
        try
        {
            lines = ReadLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"cannot read {path}: {ex.Message}");
            return 2;
        }

        // A run's log from `gh run view --log` holds every job, one after the other; each job is
        // its own test run, with its own summary, so mixing them would print the last job's
        // totals over every job's skips. GroupBy keeps the order in which the jobs first appear.
        List<IGrouping<string, LogLine>> jobs = lines.GroupBy(l => l.Job).ToList();
        if (job is not null)
        {
            jobs = jobs.Where(g => g.Key == job).ToList();
            if (jobs.Count == 0)
            {
                string known = string.Join(", ", lines.Select(l => l.Job).Where(j => j.Length > 0).Distinct());
                Console.Error.WriteLine($"no job '{job}' in {path}" + (known.Length > 0 ? $" (it has: {known})" : " (it has no job column)"));
                return 2;
            }
        }

        bool failed = false;
        foreach (IGrouping<string, LogLine> group in jobs)
        {
            List<string> text = group.Select(l => l.Text).ToList();
            List<Case> cases = ParseCases(text);
            Dictionary<string, string> summary = ParseSummary(text, out string verdict);
            if (group.Key.Length > 0 && cases.Count == 0 && summary.Count == 0)
            {
                // A job of the workflow without a test step's output (none in ci.yml today).
                continue;
            }

            Print(group.Key.Length > 0 ? $"{path} [{group.Key}]" : path, cases, summary, verdict, classes, all);
            Console.WriteLine();
            failed |= cases.Any(c => c.Outcome == "failed")
                || (summary.TryGetValue("failed", out string? count) && count != "0");
        }

        return failed ? 1 : 0;
    }

    /// <summary>Reads every line of the log, normalized to what the test platform printed.</summary>
    /// <param name="path">The log file.</param>
    /// <returns>The lines without CI's columns, timestamps and colour codes, each with its CI job.</returns>
    /// <exception cref="IOException">The file does not exist or cannot be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The file may not be read.</exception>
    /// <remarks>
    /// The file is opened with every sharing mode, because the usual case is a log that a
    /// background run is still writing: the shell holds it open for writing, and a default
    /// open (read sharing only) would fail on Windows with a sharing violation.
    /// </remarks>
    private static List<LogLine> ReadLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = new List<LogLine>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(Normalize(line));
        }

        return lines;
    }

    /// <summary>Removes what CI adds around the test platform's text, keeping the job's name.</summary>
    /// <param name="line">A raw line.</param>
    /// <returns>The job ("" for a local log) and the line as the test platform wrote it.</returns>
    /// <remarks>
    /// `gh run view --log` writes "job TAB step TAB timestamp text". The two columns are
    /// dropped only when the third field starts with a timestamp, so a local line that happens
    /// to hold tabs is left alone.
    /// </remarks>
    private static LogLine Normalize(string line)
    {
        string job = "";
        string[] fields = line.Split('\t', 3);
        if (fields.Length == 3 && Timestamp.IsMatch(fields[2]))
        {
            job = fields[0];
            line = fields[2];
        }

        line = Timestamp.Replace(line, "");
        return new LogLine(job, Ansi.Replace(line, ""));
    }

    /// <summary>Collects every case's result line and the indented block under it.</summary>
    /// <param name="lines">The normalized log.</param>
    /// <returns>The cases in log order.</returns>
    private static List<Case> ParseCases(List<string> lines)
    {
        var cases = new List<Case>();
        Case? current = null;
        foreach (string line in lines)
        {
            Match m = Outcome.Match(line);
            if (m.Success)
            {
                (string cls, string name) = Identify(m.Groups[2].Value);
                current = new Case(m.Groups[1].Value, cls, name, []);
                cases.Add(current);
            }
            else if (current is not null && line.StartsWith("  ", StringComparison.Ordinal))
            {
                current.Detail.Add(line.Trim());
            }
            else
            {
                // Any other line at column 0 (a progress line, the summary) ends the block.
                current = null;
            }
        }

        return cases;
    }

    /// <summary>Splits a display name into the test class and a short name.</summary>
    /// <param name="display">The display name from the result line.</param>
    /// <returns>The class ("(other)" for a name of no known shape) and the name without the namespace.</returns>
    private static (string Class, string Name) Identify(string display)
    {
        Match scenario = ScenarioName.Match(display);
        if (scenario.Success)
        {
            return ("ScenarioTests", $"ScenarioTests[{scenario.Groups[1].Value}]");
        }

        // A fully qualified name: Namespace.Class.Method, optionally with a theory row's
        // arguments in parentheses, which may hold dots and spaces of their own. The class is
        // the segment before the method, wherever the namespace ends: the mirrored kinds live
        // in folders (AsmSdk.Tests.Build.GivenThatWeWantTo....It_...), and the unit tests in
        // other projects (AsmSdk.Tasks.Tests.GivenA...).
        int arguments = display.IndexOf('(');
        string qualified = arguments < 0 ? display : display[..arguments];
        string[] segments = qualified.Split('.');
        if (segments.Length >= 2 && !qualified.Contains(' ', StringComparison.Ordinal))
        {
            string cls = segments[^2];
            int start = display.IndexOf(cls + "." + segments[^1], StringComparison.Ordinal);
            return (cls, start >= 0 ? display[start..] : display);
        }

        return ("(other)", display);
    }

    /// <summary>Reads the run's own summary: the last "Test run summary:" at column 0.</summary>
    /// <param name="lines">The normalized log.</param>
    /// <param name="verdict">The verdict after the colon ("Passed!", "Failed!"), or "" without a summary.</param>
    /// <returns>The summary's fields (total, failed, succeeded, skipped, duration); empty when the
    /// run has not finished, or was stopped before it printed one.</returns>
    private static Dictionary<string, string> ParseSummary(List<string> lines, out string verdict)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        verdict = "";
        int head = lines.FindLastIndex(l => l.StartsWith("Test run summary:", StringComparison.Ordinal));
        if (head < 0)
        {
            return fields;
        }

        verdict = lines[head]["Test run summary:".Length..].Trim();
        for (int i = head + 1; i < lines.Count && lines[i].StartsWith("  ", StringComparison.Ordinal); i++)
        {
            string field = lines[i].Trim();
            int colon = field.IndexOf(':');
            if (colon > 0)
            {
                fields[field[..colon]] = field[(colon + 1)..].Trim();
            }
        }

        return fields;
    }

    /// <summary>Prints the summary, the failures, the skips and optionally the classes.</summary>
    /// <param name="path">The log's path, as the first line.</param>
    /// <param name="cases">The cases the log lists.</param>
    /// <param name="summary">The run's own summary fields (may be empty).</param>
    /// <param name="verdict">The summary's verdict.</param>
    /// <param name="classes">Whether to print the counts per class.</param>
    /// <param name="all">Whether to name every case of a skip reason.</param>
    private static void Print(string path, List<Case> cases, Dictionary<string, string> summary, string verdict, bool classes, bool all)
    {
        int passed = cases.Count(c => c.Outcome == "passed");
        int skipped = cases.Count(c => c.Outcome == "skipped");
        int failedCount = cases.Count(c => c.Outcome == "failed");

        Console.WriteLine(path);
        if (summary.Count == 0)
        {
            Console.WriteLine("  summary   none yet: the run is still going, or it stopped before its summary");
        }
        else
        {
            Console.WriteLine($"  summary   {verdict} {Field(summary, "total")} total, {Field(summary, "succeeded")} passed, "
                + $"{Field(summary, "skipped")} skipped, {Field(summary, "failed")} failed, {Field(summary, "duration")}");
        }

        string listed = $"{passed} passed, {skipped} skipped, {failedCount} failed";
        if (passed == 0 && skipped + failedCount > 0)
        {
            // Normal verbosity (CI's) lists only skips and failures.
            Console.WriteLine($"  listed    {listed} (passed cases are listed only with --output detailed)");
        }
        else if (summary.TryGetValue("total", out string? total) && int.TryParse(total, out int expected) && expected != cases.Count)
        {
            Console.WriteLine($"  listed    {listed}: {cases.Count} of the summary's {expected}. The log was cut, or a case was printed in a shape this tool does not read");
        }
        else
        {
            Console.WriteLine($"  listed    {listed}");
        }

        Console.WriteLine();
        List<Case> failures = cases.Where(c => c.Outcome == "failed").ToList();
        Console.WriteLine(failures.Count == 0 ? "failed: none" : $"failed: {failures.Count}");
        foreach (Case failure in failures)
        {
            Console.WriteLine($"  {failure.Name}");
            foreach (string line in Message(failure).Take(4))
            {
                Console.WriteLine($"      {Clip(line, 150)}");
            }
        }

        Console.WriteLine();
        List<IGrouping<string, Case>> reasons = cases.Where(c => c.Outcome == "skipped")
            .GroupBy(c => FileToken.Replace(Message(c).FirstOrDefault() ?? "(no reason given)", "*"))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        Console.WriteLine(skipped == 0 ? "skipped: none" : $"skipped: {skipped}, by reason");
        foreach (IGrouping<string, Case> reason in reasons)
        {
            Console.WriteLine($"  {reason.Count(),3} x {Clip(reason.Key, 150)}");
            List<string> names = reason.Select(c => c.Name).ToList();
            IEnumerable<string> shown = all ? names : names.Take(3);
            string more = !all && names.Count > 3 ? $" (+{names.Count - 3} more)" : "";
            Console.WriteLine($"        {string.Join("; ", shown)}{more}");
        }

        if (classes)
        {
            Console.WriteLine();
            Console.WriteLine("by class (passed / skipped / failed)");
            // As wide as the longest class name: the mirrored classes' names run to 45 characters.
            int width = cases.Count == 0 ? 0 : cases.Max(c => c.Class.Length);
            foreach (IGrouping<string, Case> cls in cases.GroupBy(c => c.Class).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                Console.WriteLine($"  {cls.Key.PadRight(width)} {cls.Count(c => c.Outcome == "passed"),4} {cls.Count(c => c.Outcome == "skipped"),4} {cls.Count(c => c.Outcome == "failed"),4}");
            }
        }
    }

    /// <summary>The message lines of a case: its block without the "from ..." line and stack frames.</summary>
    /// <param name="c">The case.</param>
    /// <returns>The skip reason or the failure message, line by line.</returns>
    private static IEnumerable<string> Message(Case c) =>
        c.Detail.Where(l => l.Length > 0 && !l.StartsWith("from ", StringComparison.Ordinal) && !StackFrame.IsMatch(l));

    /// <summary>A summary field, or "?" when the summary lacks it.</summary>
    /// <param name="summary">The summary's fields.</param>
    /// <param name="name">The field.</param>
    /// <returns>Its value or "?".</returns>
    private static string Field(Dictionary<string, string> summary, string name) =>
        summary.TryGetValue(name, out string? value) ? value : "?";

    /// <summary>Shortens a line for the terminal.</summary>
    /// <param name="text">The text.</param>
    /// <param name="width">The longest result.</param>
    /// <returns>The text, or its start and an ellipsis.</returns>
    private static string Clip(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";
}
