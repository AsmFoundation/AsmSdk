using System.Text.RegularExpressions;
using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// Visual Studio's own MSBuild (MSBuild.exe on .NET Framework, what its Build command runs)
/// builds an asm library and a C# app that references it, and the app runs. Mirrors dotnet/sdk's
/// tests that run only under full-framework MSBuild (<c>FullMSBuildOnlyFact</c>); until this class,
/// every AsmSdk test built through <c>dotnet</c>, so the IDE's build path was never run.
/// </summary>
/// <remarks>
/// <para>
/// Windows only, where <c>vswhere</c> finds a Visual Studio (or Build Tools) with MSBuild:
/// GitHub's windows-2025 image ships Visual Studio 2022. Each .NET SDK names the oldest MSBuild it
/// accepts (<c>minimumMSBuildVersion</c> in its folder): 10.0.1xx accepts Visual Studio 2022's
/// 17.14, 11.0.100 needs 18.7 (Visual Studio 2026). Visual Studio's MSBuild resolves the newest SDK
/// it accepts, so the test runs where at least one installed SDK of .NET 10 or later accepts it,
/// and skips with the versions otherwise.
/// </para>
/// <para>
/// The SDK's tasks and the bindings generator target netstandard2.0, which is why they load in
/// .NET Framework MSBuild at all. Visual Studio 2022 warns NETSDK1233 (.NET's own: targeting
/// .NET 10 in 17.14 is unsupported); the app keeps it a warning.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed partial class GivenThatWeWantToBuildWithVisualStudiosMSBuild(SdkUnderTest sdk)
{
    /// <summary>
    /// MSBuild.exe restores and builds a <c>net10.0</c> C# app with a ProjectReference to an asm
    /// library for this machine's RID, and the app prints the library's result.
    /// </summary>
    [Fact]
    public void It_builds_an_asm_library_and_a_csharp_app_that_runs()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Visual Studio's MSBuild runs on Windows only");
        }

        string msbuild = FindVisualStudioMSBuild()
            ?? throw SkipException("no Visual Studio or Build Tools with MSBuild here (vswhere finds none)");
        Version msbuildVersion = MSBuildVersion(msbuild);
        string? sdkVersion = NewestAcceptingSdk(msbuildVersion);
        if (sdkVersion is null)
        {
            Assert.Skip($"no installed .NET SDK of 10 or later accepts Visual Studio's MSBuild {msbuildVersion} (each SDK's minimumMSBuildVersion; SDK 11 needs 18.7, Visual Studio 2026)");
        }

        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = Repo.HostRid });
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        // NETSDK1233 stays a warning: tests/projects make warnings errors, and Visual Studio 2022
        // 17.14 gives it for any net10.0 project, asm or not.
        string app = ConsumerProjects.WriteCSharp(projects, "App", "net10.0", "../Lib/Lib.asmproj",
            new Dictionary<string, string> { ["WarningsNotAsErrors"] = "$(WarningsNotAsErrors);NETSDK1233", ["MSBuildWarningsNotAsErrors"] = "$(MSBuildWarningsNotAsErrors);NETSDK1233" });

        Command.Run(msbuild, [app, "-restore", "-p:Configuration=Release", "-nologo", "-nodeReuse:false", "-v:m"], projects, sdk.TestEnvironment)
            .ShouldPass();

        string output = Path.Combine(projects, "App", "bin", "Release", "net10.0");
        Command.Run(Path.Combine(output, "App.exe"), [], output).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
    }

    /// <summary>Visual Studio's newest MSBuild.exe, found by the Visual Studio Installer's vswhere.</summary>
    /// <returns>The path, or null when no Visual Studio or Build Tools with MSBuild is installed.</returns>
    private static string? FindVisualStudioMSBuild()
    {
        string vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere))
        {
            return null;
        }

        CommandResult found = Command.Run(vswhere,
            ["-latest", "-prerelease", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-find", @"MSBuild\**\Bin\MSBuild.exe"], Repo.Root);
        string? path = found.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return found.ExitCode == 0 && path is not null && File.Exists(path) ? path : null;
    }

    /// <summary>An MSBuild.exe's version, from <c>-version</c> (its last line, "17.14.60.43110").</summary>
    /// <param name="msbuild">The MSBuild.exe.</param>
    /// <returns>The version.</returns>
    /// <exception cref="FormatException">MSBuild printed no version.</exception>
    private static Version MSBuildVersion(string msbuild)
    {
        CommandResult result = Command.Run(msbuild, ["-version", "-nologo"], Repo.Root);
        string last = result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Last();
        return Version.Parse(last);
    }

    /// <summary>
    /// The newest installed .NET SDK of 10 or later whose <c>minimumMSBuildVersion</c> this MSBuild
    /// meets: the one Visual Studio's MSBuild will resolve for the test's projects.
    /// </summary>
    /// <param name="msbuild">Visual Studio's MSBuild version.</param>
    /// <returns>The SDK's version, or null when none accepts it.</returns>
    private static string? NewestAcceptingSdk(Version msbuild)
    {
        CommandResult sdks = Command.Run("dotnet", ["--list-sdks"], Repo.Root);
        var accepting = new List<(Version Version, string Text)>();
        foreach (Match line in SdkLine().Matches(sdks.StdOut))
        {
            string version = line.Groups["version"].Value;
            string minimumFile = Path.Combine(line.Groups["root"].Value, version, "minimumMSBuildVersion");
            if (!Version.TryParse(version.Split('-')[0], out Version? parsed) || parsed.Major < 10 || !File.Exists(minimumFile))
            {
                continue;
            }

            if (Version.TryParse(File.ReadAllText(minimumFile).Trim(), out Version? minimum) && msbuild >= minimum)
            {
                accepting.Add((parsed, version));
            }
        }

        return accepting.Count == 0 ? null : accepting.MaxBy(s => s.Version).Text;
    }

    /// <summary>A line of <c>dotnet --list-sdks</c>: "10.0.101 [C:\Program Files\dotnet\sdk]".</summary>
    /// <returns>The regex (groups "version" and "root").</returns>
    [GeneratedRegex(@"^(?<version>\S+) \[(?<root>[^\]]+)\]", RegexOptions.Multiline)]
    private static partial Regex SdkLine();

    /// <summary>xunit's skip, as an exception to throw where an expression is expected.</summary>
    /// <param name="reason">Why the test cannot run here.</param>
    /// <returns>Never returns: Assert.Skip throws.</returns>
    private static Exception SkipException(string reason)
    {
        Assert.Skip(reason);
        return new InvalidOperationException("unreachable: Assert.Skip throws");
    }
}
