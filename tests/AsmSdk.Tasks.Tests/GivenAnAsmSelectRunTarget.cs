using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// The tests that change this process's environment (PATH), which every other test of the
/// assembly shares: xunit runs them alone, after the parallel collections.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    /// <summary>The collection's name, for [Collection].</summary>
    public const string Name = "Process environment (PATH)";
}

/// <summary>
/// AsmSelectRunTarget, which picks the build dotnet run starts and how (this machine, wasmtime,
/// WSL, Docker), tested in-process as dotnet/sdk tests its run-argument tasks
/// (GivenAComputeRunArguments-style classes): the launcher that hands a launch profile's
/// arguments to a program run through another command.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public sealed class GivenAnAsmSelectRunTarget : IDisposable
{
    /// <summary>The folder of the program, the fake wasmtime, the launch settings and the launcher.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// A wasi-wasm program run through wasmtime, in a project with launch settings, needs the
    /// launcher; where its file cannot be written (a folder is in the way), the program still
    /// runs through wasmtime directly, without a profile's arguments, and the warning ASM0094
    /// says so. Never raised by the end-to-end suite: only dotnet run's own build starts this task
    /// (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_warns_ASM0094_when_the_launcher_cannot_be_written()
    {
        string program = _folder.Write("bin/app.wasm", "\0asm");
        // wasmtime is looked up on PATH by name only (File.Exists): an empty file stands in.
        string tools = Path.GetDirectoryName(_folder.Write(OperatingSystem.IsWindows() ? "tools/wasmtime.exe" : "tools/wasmtime", ""))!;
        string settings = _folder.Write("Properties/launchSettings.json", """{ "profiles": { "App": { "commandName": "Project" } } }""");
        string launcher = _folder.File("obj", "launcher");
        // Folders where the launcher's file goes: on Windows the task writes "<launcher>.run" for
        // the prebuilt launcher, elsewhere the shell script "<launcher>" itself.
        Directory.CreateDirectory(launcher);
        Directory.CreateDirectory(launcher + ".run");
        var built = new TaskItem(program);
        built.SetMetadata("AsmOs", "Wasi");
        built.SetMetadata("RuntimeIdentifier", "wasi-wasm");
        var task = new AsmSelectRunTarget
        {
            BuildEngine = _engine,
            Programs = [built],
            RunIn = "Wasi",
            ProjectName = "App",
            ProjectFile = "App.asmproj",
            LaunchSettingsFile = settings,
            LauncherFile = launcher,
        };

        string? path = Environment.GetEnvironmentVariable("PATH");
        bool result;
        try
        {
            Environment.SetEnvironmentVariable("PATH", tools + Path.PathSeparator + path);
            result = task.Execute();
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
        }

        Assert.True(result);
        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("ASM0094", warning.Code);
        Assert.Contains("the launcher that passes a launch profile's arguments to a program run through Wasi could not be written", warning.Message, StringComparison.Ordinal);
        Assert.False(task.LauncherUsed);
        Assert.StartsWith(tools, task.RunCommand, StringComparison.Ordinal);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
