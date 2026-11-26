// binlog-coverage <binlog folder> <output.json>
//
// Replays every *.binlog of a test run (one log per build, ASMSDK_TEST_MSBUILD_LOGGING_ARGS)
// and writes, as JSON:
//   - targets: each target defined in AsmFoundation.Sdk's own files (a path under the
//     "asmfoundation.sdk" package folder), as "file|name" relative to the package, with how often
//     it ran and how often a skip was logged;
//   - generatedTargets: "_Asm*"/"Asm*" targets of files the SDK writes into packages it packs;
//   - tasks: every task by name, with how often it ran (keep the SDK's own: see the UsingTask
//     elements of src/AsmFoundation.Sdk);
//   - diagnostics: every error and warning whose code starts with "ASM", with one sample message;
//   - rids: the RuntimeIdentifier global property of each .asmproj build (which RIDs really built).
// It prints one line of totals, and exits 0, or 1 when a log could not be read at all (the
// others still count; a log cut short by a killed build gives what it holds).
//
// What a log cannot show (read references/coverage.md before concluding "never runs"):
//   - MSBuild 18 does not log a target skipped because its condition was false;
//   - dotnet run evaluates and builds in-process, where MSBUILD_LOGGING_ARGS does not reach, so
//     the run targets (ComputeRunArguments and its dependencies) never appear;
//   - the path filter also matches the SDK's own pack project (src/AsmFoundation.Sdk), whose
//     targets are not the package's: intersect with the targets the package defines.
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Build.Locator;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: binlog-coverage <binlog folder> <output.json>");
    return 2;
}

// Before any MSBuild type is touched: the replay must use the installed SDK's MSBuild (the
// version that wrote the logs), not the package's reference assemblies.
MSBuildLocator.RegisterDefaults();
return Analysis.Run(args[0], args[1]);

/// <summary>
/// The replay and the tallies. A type of its own, called after the registration, because the
/// JIT resolves MSBuild's types when it compiles a method that uses them: code in the top-level
/// statements would load MSBuild before MSBuildLocator could point at the SDK's copy.
/// </summary>
internal static class Analysis
{
    /// <summary>A target's tallies across the logs (incremented from several threads).</summary>
    private sealed class TargetTally
    {
        /// <summary>Runs (TargetStarted).</summary>
        public int Executed;

        /// <summary>Logged skips because its condition was false (MSBuild 18 logs none).</summary>
        public int ConditionFalse;

        /// <summary>Other logged skips: already built in this build, outputs up to date.</summary>
        public int OtherSkips;
    }

    /// <summary>A diagnostic code's tallies across the logs (incremented from several threads).</summary>
    private sealed class DiagnosticTally
    {
        /// <summary>Times it was an error.</summary>
        public int Errors;

        /// <summary>Times it was a warning.</summary>
        public int Warnings;

        /// <summary>The first message it was raised with, to tell what it says.</summary>
        public string Sample = "";
    }

    /// <summary>Replays every log of a folder in parallel and writes the tallies as JSON.</summary>
    /// <param name="folder">The folder of *.binlog files.</param>
    /// <param name="output">The JSON file to write (replaced if it exists).</param>
    /// <returns>0; 1 when at least one log could not be read at all (listed under "unreadable").</returns>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="IOException">The output cannot be written.</exception>
    /// <remarks>
    /// NoInlining keeps this method's MSBuild types out of the top-level code's compilation
    /// (see the type's summary). The logs are independent, so each gets its own replay source on
    /// the thread pool; every tally is a concurrent dictionary or an interlocked counter.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Run(string folder, string output)
    {
        var targets = new ConcurrentDictionary<string, TargetTally>(StringComparer.Ordinal);
        var generated = new ConcurrentDictionary<string, TargetTally>(StringComparer.Ordinal);
        var tasks = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var diagnostics = new ConcurrentDictionary<string, DiagnosticTally>(StringComparer.Ordinal);
        var rids = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var failed = new ConcurrentBag<string>();
        string[] logs = Directory.GetFiles(folder, "*.binlog");
        int projects = 0;

        Parallel.ForEach(logs, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, log =>
        {
            var source = new Microsoft.Build.Logging.BinaryLogReplayEventSource();
            source.TargetStarted += (_, e) => Count(e.TargetFile, e.TargetName, tally => Interlocked.Increment(ref tally.Executed));
            source.MessageRaised += (_, e) =>
            {
                if (e is Microsoft.Build.Framework.TargetSkippedEventArgs skipped)
                {
                    bool falseCondition = skipped.SkipReason == Microsoft.Build.Framework.TargetSkipReason.ConditionWasFalse;
                    Count(skipped.TargetFile, skipped.TargetName, tally =>
                    {
                        if (falseCondition)
                        {
                            Interlocked.Increment(ref tally.ConditionFalse);
                        }
                        else
                        {
                            Interlocked.Increment(ref tally.OtherSkips);
                        }
                    });
                }
            };
            source.TaskStarted += (_, e) => tasks.AddOrUpdate(e.TaskName, 1, (_, n) => n + 1);
            source.ErrorRaised += (_, e) => Diagnose(e.Code, e.Message, error: true);
            source.WarningRaised += (_, e) => Diagnose(e.Code, e.Message, error: false);
            source.ProjectStarted += (_, e) =>
            {
                Interlocked.Increment(ref projects);
                if (e.ProjectFile is { } file && file.EndsWith(".asmproj", StringComparison.OrdinalIgnoreCase)
                    && e.GlobalProperties is { } globals && globals.TryGetValue("RuntimeIdentifier", out string? rid) && !string.IsNullOrEmpty(rid))
                {
                    rids.AddOrUpdate(rid, 1, (_, n) => n + 1);
                }
            };
            try
            {
                source.Replay(log);
            }
            catch (Exception ex)
            {
                // A log cut short (a build the test killed, as dotnet watch's are) still gave
                // what it held before the exception; one that cannot be opened is listed, and
                // the run goes on with the others.
                failed.Add($"{Path.GetFileName(log)}: {ex.GetType().Name}: {ex.Message}");
            }
        });

        var result = new
        {
            binlogs = logs.Length,
            projectsStarted = projects,
            unreadable = failed.OrderBy(f => f, StringComparer.Ordinal).ToArray(),
            targets = targets.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => Describe(t.Key, t.Value)).ToArray(),
            generatedTargets = generated.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => Describe(t.Key, t.Value)).ToArray(),
            tasks = tasks.OrderBy(t => t.Key, StringComparer.Ordinal).ToDictionary(t => t.Key, t => t.Value),
            diagnostics = diagnostics.OrderBy(d => d.Key, StringComparer.Ordinal).ToDictionary(d => d.Key, d => new { errors = d.Value.Errors, warnings = d.Value.Warnings, sample = d.Value.Sample }),
            rids = rids.OrderBy(r => r.Key, StringComparer.Ordinal).ToDictionary(r => r.Key, r => r.Value),
        };
        File.WriteAllText(output, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"{logs.Length} logs, {projects} projects, {targets.Count} SDK targets seen, {tasks.Count} task names, {diagnostics.Count} ASM codes, {failed.Count} unreadable");
        return failed.IsEmpty ? 0 : 1;

        // Tallies a target of the SDK package's own files (by path, made package-relative and
        // version-free, so every version folder of the test cache counts as one file) or of a
        // file the SDK generated into a package (by its _Asm/Asm name).
        void Count(string? file, string? name, Action<TargetTally> add)
        {
            if (file is null || name is null)
            {
                return;
            }

            string normalized = file.Replace('\\', '/');
            int at = normalized.IndexOf("/asmfoundation.sdk/", StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                // "<version>/targets/X.targets": drop the version folder.
                string rest = normalized[(at + "/asmfoundation.sdk/".Length)..];
                int slash = rest.IndexOf('/');
                string relative = slash >= 0 ? rest[(slash + 1)..] : rest;
                add(targets.GetOrAdd(relative + "|" + name, _ => new TargetTally()));
            }
            else if (name.StartsWith("_Asm", StringComparison.Ordinal) || name.StartsWith("Asm", StringComparison.Ordinal))
            {
                add(generated.GetOrAdd(Path.GetFileName(file) + "|" + name, _ => new TargetTally()));
            }
        }

        // Tallies an ASM diagnostic by kind and keeps the first message seen for it.
        void Diagnose(string? code, string? message, bool error)
        {
            if (code is null || !code.StartsWith("ASM", StringComparison.Ordinal))
            {
                return;
            }

            DiagnosticTally tally = diagnostics.GetOrAdd(code, _ => new DiagnosticTally { Sample = message ?? "" });
            if (error)
            {
                Interlocked.Increment(ref tally.Errors);
            }
            else
            {
                Interlocked.Increment(ref tally.Warnings);
            }
        }
    }

    /// <summary>A target's tallies as a JSON object: the file, the target and the three counts.</summary>
    /// <param name="key">"file|target", as <c>Count</c> built it.</param>
    /// <param name="tally">The counts.</param>
    /// <returns>An anonymous object for the serializer.</returns>
    private static object Describe(string key, TargetTally tally)
    {
        string[] parts = key.Split('|');
        return new { file = parts[0], name = parts[1], executed = tally.Executed, conditionFalse = tally.ConditionFalse, otherSkips = tally.OtherSkips };
    }
}
