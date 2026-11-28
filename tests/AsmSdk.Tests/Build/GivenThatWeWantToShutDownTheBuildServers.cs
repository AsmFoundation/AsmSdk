using System.Diagnostics;
using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// <c>dotnet build-server shutdown</c> after an asm build: the command that stops the MSBuild
/// processes a build leaves running (its reused nodes, and with the .NET 11 SDK the MSBuild
/// server), for example so that the next build loads a rebuilt SDK package instead of the task
/// assembly an idle one still holds. dotnet/sdk's BuildServerShutdownCommandTests (dotnet.Tests)
/// runs the command against mocked servers; this test runs it against what a real asm build
/// left.
/// </summary>
/// <remarks>
/// <para>An asm build starts MSBuild processes and no other server: it compiles no C#, so no C#
/// compiler server (VBCSCompiler), and no Razor server. <c>--msbuild</c> therefore stops every
/// server the build used. The test never runs the command without it: the plain command also
/// stops the machine's C# compiler server, which every build on the machine shares (other
/// sessions' and the suite's parallel tests alike), and which no handshake salt can isolate.</para>
/// <para>Isolation: every command here runs with a handshake salt of its own
/// (<c>MSBUILDNODEHANDSHAKESALT</c>, which MSBuild mixes into the handshake of each connection
/// to a node), so the shutdown reaches only this test's nodes and no other build reuses them.
/// Measured 2026-11-28 with SDK 11.0.100 on Windows and 10.0.103 on Linux: a shutdown under
/// another salt left two reused nodes running (their trace said "Handshake failed ... Probably
/// the client is a different MSBuild build"), and one under the same salt stopped both within
/// 200 ms. Attempting a handshake with each node is what every build's node discovery does
/// anyway, so the shutdown disturbs no other build's nodes.</para>
/// <para>What stays running depends on the SDK (measured 2026-11-28 on Windows, with
/// <c>dotnet build</c> and <c>dotnet msbuild</c> alike): the .NET 10 SDK (10.0.101) leaves its
/// worker nodes, <c>dotnet</c> processes; the .NET 11 SDK (11.0.100) builds in the MSBuild
/// server by default ("Server was not running. Starting server now."), which stays running
/// with its worker nodes, all <c>MSBuild</c> processes (the SDK's MSBuild.exe apphost). The
/// shutdown stops both kinds, and the server holds the build's state and the SDK's task
/// assembly as a node does.</para>
/// <para>The processes are found through MSBuild's communication trace
/// (<c>MSBUILDDEBUGCOMM=1</c> with <c>MSBUILDDEBUGPATH</c>): each MSBuild process writes
/// <c>MSBuild_CommTrace_PID_&lt;pid&gt;.txt</c> there, and once the build has exited, those that
/// still run are its server and nodes (measured on Windows and Linux).</para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed partial class GivenThatWeWantToShutDownTheBuildServers(SdkUnderTest sdk)
{
    /// <summary>How long the nodes get to exit after the shutdown asked them to (they took 200 ms here).</summary>
    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A two-RID library builds with node reuse (a user's default) and leaves MSBuild processes
    /// running; <c>dotnet build-server shutdown --msbuild</c> exits 0 and each of them exits; the
    /// next build passes and runs no tool, because the build's state lives on disk, not in the
    /// stopped processes.
    /// </summary>
    /// <remarks>
    /// <c>-m:2</c> makes the two inner builds (one per RID) run in parallel on two nodes on any
    /// machine: with one CPU, the default <c>-m</c> of the .NET 10 SDK would build in the entry
    /// process and leave nothing to stop. The suite's other commands pass <c>-nodeReuse:false</c>
    /// (<see cref="SdkUnderTest.Dotnet"/>); these run through <see cref="Command.Run"/> without
    /// it, so reuse stays on as for a user.
    /// </remarks>
    [Fact]
    public void It_stops_the_nodes_an_asm_build_left_running_and_the_next_build_stays_incremental()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = "linux-x64;win-x64" });
        // Beside the project folder, not in it: the project's None glob (**/*) would list the
        // trace files of the first build as items of the second.
        string trace = Path.Combine(asset.Root, "msbuild-comm-trace");
        Directory.CreateDirectory(trace);
        var environment = new Dictionary<string, string?>(sdk.TestEnvironment, StringComparer.OrdinalIgnoreCase)
        {
            ["MSBUILDNODEHANDSHAKESALT"] = "asmsdk-test-" + Guid.NewGuid().ToString("N"),
        };
        // Only the first build traces: its files name its nodes, and the later commands would
        // add PIDs of their own to the folder.
        var traced = new Dictionary<string, string?>(environment, StringComparer.OrdinalIgnoreCase)
        {
            ["MSBUILDDEBUGCOMM"] = "1",
            ["MSBUILDDEBUGPATH"] = trace,
        };

        try
        {
            CommandResult first = Command.Run("dotnet", ["build", asset.ProjectFile, "-m:2", "-v:n"], asset.ProjectFolder, traced).ShouldPass();
            // The control for the last step: this build did assemble and link, in the shape
            // the incremental check looks for.
            Assert.NotEmpty(IncrementalBuildTests.ToolRun.Matches(first.StdOut));

            int[] nodes = RunningMSBuildProcesses(trace);
            Assert.True(nodes.Length > 0,
                $"the build left no MSBuild process running (node reuse off?): {Directory.GetFiles(trace).Length} trace files in {trace}, none of a running dotnet or MSBuild process");

            Command.Run("dotnet", ["build-server", "shutdown", "--msbuild"], asset.ProjectFolder, environment).ShouldPass();

            int[] running = WaitForExit(nodes, ExitGrace);
            Assert.True(running.Length == 0,
                $"dotnet build-server shutdown --msbuild left {running.Length} of the build's {nodes.Length} nodes running after {ExitGrace.TotalSeconds:0} s: PIDs {string.Join(", ", running)}");

            CommandResult again = Command.Run("dotnet", ["build", asset.ProjectFile, "-m:2", "-v:n"], asset.ProjectFolder, environment).ShouldPass();
            Assert.Empty(IncrementalBuildTests.ToolRun.Matches(again.StdOut).Select(m => m.Value));
        }
        finally
        {
            // The second build left nodes of its own, and a failed assertion above may have left
            // the first build's: each would idle for 15 minutes holding the SDK's task assembly
            // from the suite's NuGet cache, which the next run's fixture deletes first (and could
            // not, on Windows). The salt confines this shutdown to this test's nodes as well.
            Command.Run("dotnet", ["build-server", "shutdown", "--msbuild"], asset.ProjectFolder, environment);
        }
    }

    /// <summary>The PID in a communication trace file's name (<c>MSBuild_CommTrace_PID_1234.txt</c>).</summary>
    /// <returns>The pattern, with the PID as the <c>pid</c> group.</returns>
    [GeneratedRegex(@"^MSBuild_CommTrace_PID_(?<pid>\d+)\.txt$")]
    private static partial Regex TraceFile();

    /// <summary>
    /// The names an MSBuild process runs under: the dotnet host (the entry build, and the .NET
    /// 10 SDK's nodes, MSBuild.dll in dotnet) and the .NET 11 SDK's MSBuild apphost (its server
    /// and nodes, measured 2026-11-28).
    /// </summary>
    private static readonly string[] MSBuildProcessNames = ["dotnet", "MSBuild"];

    /// <summary>The PIDs named by the trace folder's files whose process is a running MSBuild process.</summary>
    /// <param name="trace">The MSBUILDDEBUGPATH folder of a build that has exited.</param>
    /// <returns>The PIDs, ascending: the build's reused nodes, and its MSBuild server when it ran in one.</returns>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <remarks>
    /// The process name guards against a PID the OS gave to another program after the build's
    /// own process exited (its trace file is in the folder too).
    /// </remarks>
    private static int[] RunningMSBuildProcesses(string trace) =>
        Directory.GetFiles(trace)
            .Select(file => TraceFile().Match(Path.GetFileName(file)))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Groups["pid"].Value, System.Globalization.CultureInfo.InvariantCulture))
            .Where(pid => IsRunning(pid, out string? name) && MSBuildProcessNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Order()
            .ToArray();

    /// <summary>Waits until every process of a list has exited, or the time is up.</summary>
    /// <param name="pids">The processes (not children of this one: the build that started them has exited).</param>
    /// <param name="timeout">How long to wait in all.</param>
    /// <returns>The PIDs still running when the time was up; empty when all exited.</returns>
    /// <remarks>
    /// Polled rather than waited on: <see cref="Process.WaitForExit()"/> of a process that is
    /// not a child of this one is not something every OS offers the same way, and the shutdown
    /// returns before its nodes have finished exiting.
    /// </remarks>
    private static int[] WaitForExit(int[] pids, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        int[] running = pids;
        while (running.Length > 0 && clock.Elapsed < timeout)
        {
            Thread.Sleep(100);
            running = running.Where(pid => IsRunning(pid, out _)).ToArray();
        }

        return running;
    }

    /// <summary>Whether a process runs, and its name.</summary>
    /// <param name="pid">The process ID.</param>
    /// <param name="name">The process's name when it runs (dotnet, for an MSBuild node); null otherwise.</param>
    /// <returns>True when a live process has that ID.</returns>
    /// <remarks>
    /// On Linux a node that exited stays a zombie until its new parent reaps it: the build that
    /// started it is gone, so that is init or the nearest subreaper, which a container may not
    /// have. A zombie still answers <see cref="Process.GetProcessById(int)"/> and runs nothing,
    /// so its state in <c>/proc/&lt;pid&gt;/stat</c> (Z, or X while it is being removed) counts as
    /// exited.
    /// </remarks>
    private static bool IsRunning(int pid, out string? name)
    {
        name = null;
        try
        {
            using Process process = Process.GetProcessById(pid);
            // The name first: it needs no access rights, and HasExited may refuse a process of
            // another user (below).
            string processName = process.ProcessName;
            if (process.HasExited)
            {
                return false;
            }

            if (OperatingSystem.IsLinux())
            {
                // The state is the first field after the command name, which is in parentheses
                // and may itself contain spaces and parentheses: hence the last ')'.
                string stat = File.ReadAllText($"/proc/{pid}/stat");
                char state = stat[(stat.LastIndexOf(')') + 2)..].FirstOrDefault();
                if (state is 'Z' or 'X')
                {
                    return false;
                }
            }

            name = processName;
            return true;
        }
        catch (ArgumentException)
        {
            // No process has that ID (any more).
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // It runs, as a user this one may not query (Windows: access denied): the OS gave
            // the PID to another user's program, so it is no node of this test's build, whose
            // nodes run as this user. Running and nameless, so RunningMSBuildProcesses never
            // takes it for one of them.
            return true;
        }
        catch (InvalidOperationException)
        {
            // It exited between the lookup and the questions asked of it.
            return false;
        }
        catch (IOException)
        {
            // Its /proc entry went away while it was read: it has just been reaped.
            return false;
        }
    }
}
