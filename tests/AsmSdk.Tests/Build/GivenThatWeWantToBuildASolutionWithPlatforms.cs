using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;
using static AsmSdk.Tests.TestFrameworkTests.GivenThatWeWantToCopyTestAssets;

namespace AsmSdk.Tests.Build;

/// <summary>
/// A solution that declares x64 and ARM64 platforms, as Visual Studio solutions with native or
/// platform-specific projects do, and maps configurations and platforms per project, as
/// Visual Studio's Configuration Manager writes them; mirroring dotnet/sdk's
/// GivenThatWeWantToBuildASolutionWithNonAnyCPUPlatform (Microsoft.NET.Build.Tests).
/// </summary>
/// <remarks>
/// Until the round of 2026-11-27 such a build failed: Microsoft.NET.Sdk copies the solution
/// platform into PlatformTarget, and every RID of the other architecture stopped with
/// NETSDK1032, so the app that referenced the library was never built. The owner chose "Every
/// RID, any platform": each RID's build names its own architecture (Properties.targets), every
/// RID builds under every platform, and the outputs move to bin/&lt;Platform&gt;/ as a
/// .csproj's do.
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToBuildASolutionWithPlatforms(SdkUnderTest sdk)
{
    /// <summary>
    /// Both architectures, both object syntaxes, so either platform has RIDs of the other; and
    /// the RID of every CI machine (win-arm64 too), so each one runs the app where a test runs it.
    /// </summary>
    private static readonly string[] Rids = ["linux-arm64", "linux-x64", "osx-arm64", "win-arm64", "win-x64"];

    /// <summary>
    /// <c>dotnet build Platforms.slnx -p:Platform=&lt;x64|ARM64&gt;</c>: the asm library builds all
    /// five RIDs into bin/&lt;platform&gt;/Release/freestanding/, the app gets every RID's library,
    /// and on a machine of that architecture (whose RID the library lists) it runs.
    /// </summary>
    /// <param name="platform">The solution platform.</param>
    [Theory]
    [InlineData("x64")]
    [InlineData("ARM64")]
    public void It_builds_every_runtime_identifier_under_a_solution_platform(string platform)
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = string.Join(";", Rids) }, identifier: platform);
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        ConsumerProjects.WriteCSharp(projects, "App", "net10.0", "../Lib/Lib.asmproj");
        // The .asmproj names the generic MSBuild project type, as samples/Samples.slnx does.
        File.WriteAllText(Path.Combine(projects, "Platforms.slnx"), """
            <Solution>
              <Configurations>
                <Platform Name="Any CPU" />
                <Platform Name="x64" />
                <Platform Name="ARM64" />
              </Configurations>
              <Project Path="Lib/Lib.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129" />
              <Project Path="App/App.csproj" />
            </Solution>
            """);

        sdk.DotnetIn(projects, ["build", "Platforms.slnx", "-c", "Release", $"-p:Platform={platform}"])
            .ShouldPass()
            .ShouldNotHaveStdOutContaining("NETSDK1032");

        asset.Folder("bin", platform, "Release", "freestanding").ShouldHaveFiles(Rids.Select(rid => $"{rid}/{Library(rid, "add")}").ToArray());
        string app = Path.Combine(projects, "App", "bin");
        Assert.Equal(Rids, DeliveredRids(app));
        // An x64 app runs only as an x64 process, an ARM64 app only as an Arm64 one: run it where
        // the platform is the machine's own CPU, and the library has a build for the machine (an
        // Intel Mac, osx-x64, has none here and would get the loader's no-fit exception).
        if (string.Equals(platform, Repo.HostRid[(Repo.HostRid.LastIndexOf('-') + 1)..], StringComparison.OrdinalIgnoreCase)
            && Rids.Contains(Repo.HostRid, StringComparer.Ordinal))
        {
            string dll = Directory.GetFiles(app, "App.dll", SearchOption.AllDirectories).Single();
            Command.Run("dotnet", [dll], Path.GetDirectoryName(dll)!).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
        }
    }

    /// <summary>
    /// A solution configuration and platform that the .slnx maps per project: under
    /// <c>-c Staging -p:Platform=x64</c> the asm library builds as Release|x64 (its
    /// <c>BuildType</c> mapping) and the C# app as Staging|Any CPU (its <c>Platform</c> mapping).
    /// The app still gets every RID's library through its reference, which MSBuild builds with the
    /// library's mapped configuration, and it runs.
    /// </summary>
    /// <remarks>
    /// Measured by hand first (2026-11-27, SDK 11.0.100): Staging|x64 and Debug|ARM64 put the
    /// library under bin/&lt;platform&gt;/&lt;mapped configuration&gt;/ only and the app under
    /// bin/&lt;configuration&gt;/ with every RID. The test pins that no other configuration folder
    /// exists: one would mean the app's reference built the library a second time with the
    /// solution's own configuration instead of the mapped one.
    /// </remarks>
    [Fact]
    public void It_maps_a_solution_configuration_and_platform_to_each_project()
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = string.Join(";", Rids) }, identifier: "mapped");
        string projects = Path.GetDirectoryName(asset.ProjectFolder)!;
        ConsumerProjects.WriteCSharp(projects, "App", "net10.0", "../Lib/Lib.asmproj");
        // Staging is a solution configuration of the solution's own: the library maps it to
        // Release, the app keeps it. The app stays Any CPU under the x64 solution platform, as
        // Visual Studio maps a portable C# project by default.
        File.WriteAllText(Path.Combine(projects, "Mapped.slnx"), """
            <Solution>
              <Configurations>
                <BuildType Name="Debug" />
                <BuildType Name="Release" />
                <BuildType Name="Staging" />
                <Platform Name="Any CPU" />
                <Platform Name="x64" />
              </Configurations>
              <Project Path="Lib/Lib.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129">
                <BuildType Solution="Staging|*" Project="Release" />
              </Project>
              <Project Path="App/App.csproj">
                <Platform Solution="*|x64" Project="Any CPU" />
              </Project>
            </Solution>
            """);

        sdk.DotnetIn(projects, ["build", "Mapped.slnx", "-c", "Staging", "-p:Platform=x64"])
            .ShouldPass()
            .ShouldNotHaveStdOutContaining("NETSDK1032");

        string libraryBin = Path.Combine(asset.ProjectFolder, "bin");
        Assert.Equal(["x64"], Directory.GetDirectories(libraryBin).Select(d => Path.GetFileName(d)));
        Assert.Equal(["Release"], Directory.GetDirectories(Path.Combine(libraryBin, "x64")).Select(d => Path.GetFileName(d)));
        asset.Folder("bin", "x64", "Release", "freestanding").ShouldHaveFiles(Rids.Select(rid => $"{rid}/{Library(rid, "add")}").ToArray());
        // Any CPU: no platform folder, as for any portable .NET project.
        string app = Path.Combine(projects, "App", "bin");
        Assert.Equal(["Staging"], Directory.GetDirectories(app).Select(d => Path.GetFileName(d)));
        Assert.Equal(Rids, DeliveredRids(app));
        if (Rids.Contains(Repo.HostRid, StringComparer.Ordinal))
        {
            string dll = Path.Combine(app, "Staging", "net10.0", "App.dll");
            Command.Run("dotnet", [dll], Path.GetDirectoryName(dll)!).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
        }
    }

    /// <summary>The RIDs whose build of the library "add" sits under an output folder (runtimes/&lt;rid&gt;/native/).</summary>
    /// <param name="folder">The app's bin/ folder.</param>
    /// <returns>The RIDs, sorted.</returns>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    internal static string[] DeliveredRids(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) is "add.dll" or "libadd.so" or "libadd.dylib")
            .Select(f => Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f))!)!)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
}
