using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// A portable (AnyCPU) .NET app carries every build of its asm library and loads the one that
/// fits the machine it runs on; when none fits, it fails with an exception that says why. The
/// owner's rule of 2026-11-27: "we can have all payloads delivered and if theres a fit we are
/// good and if no then we throw an exception. For example: I want a C# AnyCPU to run smoothly
/// on musl alphine container". Mirrors dotnet/sdk's runtime-asset tests
/// (GivenThatWeWantToBuildAnAppWithLibrariesAndRid and kin, Microsoft.NET.Build.Tests).
/// </summary>
/// <remarks>
/// <para>
/// The exception comes from the generated loader (NativeLoaderSource): when .NET's own lookup
/// found nothing, the loader finds the library's builds in runtimes/&lt;rid&gt;/native/, none
/// for this process, and throws a DllNotFoundException that names this machine's RID and the
/// builds the app carries. A library its project marks OptionalOnUnlistedRuntimes is left to
/// the app (it copes without it), which then sees .NET's own exception.
/// </para>
/// <para>
/// NativeLibrary.TryLoad raises the same resolving event as a [DllImport] call, so the exception
/// reaches TryLoad's caller too, unless the library is optional (then TryLoad returns false).
/// CI run 46701351085 found it on its ARM64 machines, where the interop tour's TryLoad of an
/// x64-only library ended in a TypeInitializationException; the owner's choice of 2026-12-04
/// keeps the exception and lets an optional library opt out, and the message says so. The two
/// TryLoad rows pin both sides on every machine.
/// </para>
/// <para>
/// The Alpine rows run the app in mcr.microsoft.com/dotnet/runtime:10.0-alpine (musl), and skip
/// where Docker runs no Linux containers. Measured by hand first: the freestanding linux-x64
/// build loads there (its linux-musl RID falls back to linux), and a library without a Linux
/// build names win-x64 and osx-arm64 as what the app carries.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantAnAnyCpuAppToTakeTheFittingBuild(SdkUnderTest sdk)
{
    /// <summary>The words that open the loader's no-fit message.</summary>
    private const string NoFit = "has no build that fits this process";

    /// <summary>
    /// The library builds only RIDs this machine is not (macOS on Windows and Linux, the reverse
    /// on macOS): the app runs, and its first call fails with the loader's message, which lists
    /// the two builds the app carries.
    /// </summary>
    [Fact]
    public void It_names_the_builds_it_carries_when_none_fits()
    {
        (string rids, string carried) = ForeignRids();
        string output = BuildApp(rids, optional: false);

        CommandResult run = Command.Run("dotnet", [Path.Combine(output, "App.dll")], output);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(NoFit, run.Output);
        Assert.Contains($"The app carries builds for: {carried}.", run.Output);
    }

    /// <summary>
    /// The same library marked OptionalOnUnlistedRuntimes: the loader leaves it to the app, so
    /// the failure is .NET's own DllNotFoundException, which code that copes without the library
    /// already catches (or avoids with NativeLibrary.TryLoad).
    /// </summary>
    [Fact]
    public void It_leaves_an_optional_library_to_the_app()
    {
        (string rids, _) = ForeignRids();
        string output = BuildApp(rids, optional: true);

        CommandResult run = Command.Run("dotnet", [Path.Combine(output, "App.dll")], output);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("DllNotFoundException", run.Output);
        Assert.DoesNotContain(NoFit, run.Output);
    }

    /// <summary>
    /// NativeLibrary.TryLoad of a library none of whose builds fits, and which is not optional:
    /// the loader's exception reaches TryLoad's caller (the resolving event cannot tell TryLoad
    /// from a [DllImport] call), and its message names the switch for an app that copes without
    /// the library, OptionalOnUnlistedRuntimes.
    /// </summary>
    /// <remarks>
    /// The behaviour CI run 46701351085 met on ARM64 (the interop tour's QaLibc), here on any
    /// machine: the library builds only RIDs this machine is not. The message's last sentence is
    /// the fix's own text, so this row fails without it (the negative control of 2026-12-04).
    /// </remarks>
    [Fact]
    public void It_throws_the_no_fit_exception_to_TryLoad_for_a_library_that_is_not_optional()
    {
        (string rids, _) = ForeignRids();
        string output = BuildApp(rids, optional: false, program: TryLoadProgram);

        CommandResult run = Command.Run("dotnet", [Path.Combine(output, "App.dll")], output);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("TryLoad threw DllNotFoundException: ", run.Output);
        Assert.Contains(NoFit, run.Output);
        Assert.Contains("set OptionalOnUnlistedRuntimes=true in its project.", run.Output);
    }

    /// <summary>
    /// The same library marked OptionalOnUnlistedRuntimes: the loader leaves it to the app, and
    /// NativeLibrary.TryLoad returns false, as .NET's contract says, the way code that copes
    /// without an optional component probes for it.
    /// </summary>
    [Fact]
    public void It_lets_TryLoad_return_false_for_an_optional_library()
    {
        (string rids, _) = ForeignRids();
        string output = BuildApp(rids, optional: true, program: TryLoadProgram);

        CommandResult run = Command.Run("dotnet", [Path.Combine(output, "App.dll")], output);

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("TryLoad: False", run.Output);
        Assert.DoesNotContain(NoFit, run.Output);
    }

    /// <summary>
    /// The owner's example: an AnyCPU app with a freestanding library (the six template RIDs, no
    /// musl build) runs in an Alpine container: its linux build serves musl.
    /// </summary>
    [Fact]
    public void It_runs_an_AnyCPU_app_in_an_Alpine_container()
    {
        string output = BuildApp("win-x64;win-arm64;linux-x64;linux-arm64;osx-x64;osx-arm64", optional: false);

        RunInAlpine(output).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
    }

    /// <summary>
    /// In Alpine an app whose library has no Linux build fails with the loader's message, which
    /// names the musl RID it looked for and the builds the app carries.
    /// </summary>
    [Fact]
    public void It_names_the_builds_in_an_Alpine_container_when_none_fits()
    {
        string output = BuildApp("win-x64;osx-arm64", optional: false);

        CommandResult run = RunInAlpine(output);

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains(NoFit + " (linux-musl-", run.Output);
        Assert.Contains("The app carries builds for: win-x64, osx-arm64.", run.Output);
    }

    /// <summary>Two RIDs this machine is not, and how the loader's message lists them.</summary>
    /// <returns>The RuntimeIdentifiers value and the message's list.</returns>
    private static (string Rids, string Carried) ForeignRids() =>
        OperatingSystem.IsMacOS() ? ("win-x64;linux-x64", "win-x64, linux-x64") : ("osx-x64;osx-arm64", "osx-x64, osx-arm64");

    /// <summary>
    /// A program that probes the asm library "add" with NativeLibrary.TryLoad, as an app that
    /// copes without an optional component does, and prints "TryLoad: True" or "TryLoad: False",
    /// or the exception TryLoad let through ("TryLoad threw DllNotFoundException: ..."). It exits
    /// with 0 either way: the test reads the line, not the status.
    /// </summary>
    private const string TryLoadProgram = """
        using System;
        using System.Runtime.InteropServices;

        /// <summary>Probes the asm library "add" and prints what TryLoad did.</summary>
        internal static class Program
        {
            /// <summary>Probes once; the generated loader's module initializer ran before this.</summary>
            /// <returns>0 always: the printed line is the result.</returns>
            private static int Main()
            {
                try
                {
                    bool loaded = NativeLibrary.TryLoad("add", typeof(Program).Assembly, null, out _);
                    Console.WriteLine("TryLoad: " + loaded);
                }
                catch (Exception exception)
                {
                    // What a probe must never see from TryLoad for an optional library.
                    Console.WriteLine("TryLoad threw " + exception.GetType().Name + ": " + exception.Message);
                }

                return 0;
            }
        }

        """;

    /// <summary>Builds a portable net10.0 C# app that references an asm library of the given RIDs.</summary>
    /// <param name="rids">The library's RuntimeIdentifiers.</param>
    /// <param name="optional">The library's OptionalOnUnlistedRuntimes.</param>
    /// <param name="program">
    /// The app's Program.cs in place of the default one (which calls add_ints through a
    /// [DllImport]); null keeps the default.
    /// </param>
    /// <param name="testMethod">The calling test (filled in by the compiler), which names the copy's folder.</param>
    /// <returns>The app's output folder (bin/Release/net10.0).</returns>
    /// <exception cref="Xunit.Sdk.XunitException">The build failed.</exception>
    /// <exception cref="IOException">The program's source cannot be written.</exception>
    private string BuildApp(string rids, bool optional, string? program = null, [System.Runtime.CompilerServices.CallerMemberName] string testMethod = "")
    {
        var library = new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = rids };
        if (optional)
        {
            library.Properties["OptionalOnUnlistedRuntimes"] = "true";
        }

        TestAsset asset = sdk.CreateTestProject(library, testMethod: testMethod);
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        ConsumerProjects.WriteCSharp(projects, "App", "net10.0", "../Lib/Lib.asmproj");
        if (program is not null)
        {
            // Replaced before the first build, so the app compiles only this program.
            File.WriteAllText(Path.Combine(projects, "App", "Program.cs"), program);
        }

        new BuildCommand(sdk, asset, "../App/App.csproj").Execute("-c", "Release").ShouldPass();
        return Path.Combine(projects, "App", "bin", "Release", "net10.0");
    }

    /// <summary>Runs the app with .NET's Alpine (musl) runtime image, its output folder mounted.</summary>
    /// <param name="output">The app's output folder.</param>
    /// <returns>The run's result.</returns>
    /// <exception cref="Exception">Xunit's skip exception where Docker runs no Linux containers.</exception>
    private static CommandResult RunInAlpine(string output)
    {
        if (!LinuxRunner.DockerRunsLinuxContainers())
        {
            Assert.Skip("No Docker running Linux containers here");
        }

        return Command.Run("docker", ["run", "--rm", "-v", $"{output}:/app:ro", "-w", "/app", "mcr.microsoft.com/dotnet/runtime:10.0-alpine", "dotnet", "App.dll"], output);
    }
}
