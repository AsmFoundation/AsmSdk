using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Build;

/// <summary>
/// A .NET Framework 4.8 app that references an asm library, mirroring dotnet/sdk's .NET
/// Framework build tests (GivenThatWeWantToBuildANetFrameworkApp-style classes in
/// Microsoft.NET.Build.Tests): what each platform target and RID gets, and the owner's choice of
/// 2026-11-27 for AnyCPU ("Support AnyCPU too": every build delivered, the loader takes the one
/// that fits the process, and an exception says why when none does).
/// </summary>
/// <remarks>
/// <para>
/// Measured before the change: the implicit win-x86 stopped with ASM0040 (AsmSdk builds no
/// 32-bit code), x64 worked, and AnyCPU built without a warning and failed at its first call
/// with DllNotFoundException, because .NET Framework reads no runtimes/ folder.
/// </para>
/// <para>
/// Footgun these tests pin, measured 2026-11-27 (SDK 11.0.100 on Windows, 10.0.404 on Linux):
/// .NET names a .NET Framework program's RuntimeIdentifier itself only on Windows, and only for
/// PlatformTarget x64 (win-x64) and x86 or none (win-x86)
/// (Microsoft.NET.RuntimeIdentifierInference.targets). PlatformTarget ARM64 anywhere, and any
/// PlatformTarget on Linux or macOS, leaves the program without a RID, so it takes the AnyCPU
/// way (the loader, C# 9). A RuntimeIdentifier works the same on every build machine.
/// </para>
/// <para>
/// The builds run on every machine (the SDK brings .NET Framework's reference assemblies from
/// NuGet); the programs run only on Windows, the one OS .NET Framework runs on.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToReferenceAnAsmLibraryFromNetFramework(SdkUnderTest sdk)
{
    /// <summary>The library's RIDs: both Windows CPUs, and one that .NET Framework never takes.</summary>
    private const string Rids = "win-x64;win-arm64;linux-x64";

    /// <summary>
    /// The SDK's default platform target fits no build either way: on Windows .NET names win-x86,
    /// a 32-bit build, and AsmSdk builds no x86 code, so the build stops with ASM0040 naming the
    /// RID; elsewhere .NET names no RID, the program is AnyCPU, and its default C# 7.3 cannot
    /// compile the loader, so the build stops with ASM0058.
    /// </summary>
    [Fact]
    public void It_stops_with_the_default_platform_target()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string>());

        CommandResult build = new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldFail();

        if (OperatingSystem.IsWindows())
        {
            build.ShouldReport("ASM0040").ShouldHaveStdOutContaining("win-x86");
        }
        else
        {
            build.ShouldReport("ASM0058").ShouldHaveStdOutContaining("FxApp is an AnyCPU .NET Framework project");
        }
    }

    /// <summary>
    /// PlatformTarget x64: on Windows .NET names win-x64 for it, so the library goes next to the
    /// app, which runs; on Linux and macOS .NET names no RID, so the program takes the AnyCPU way,
    /// and at C# 7.3 ASM0058 says that it builds for x64 without a RID, not that it is AnyCPU.
    /// </summary>
    [Fact]
    public void It_takes_PlatformTarget_x64_as_win_x64_on_Windows_only()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = "x64" });

        if (!OperatingSystem.IsWindows())
        {
            new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldFail()
                .ShouldReport("ASM0058")
                .ShouldHaveStdOutContaining("FxApp builds for x64, but .NET names no RuntimeIdentifier for it")
                .ShouldHaveStdOutContaining("<RuntimeIdentifier>win-x64</RuntimeIdentifier>");
            return;
        }

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldPass();

        string output = Path.Combine(Path.GetDirectoryName(asset.ProjectFolder)!, "FxApp", "bin", "Release", "net48");
        Assert.True(File.Exists(Path.Combine(output, "add.dll")), "add.dll is not next to the app");
        Command.Run(Path.Combine(output, "FxApp.exe"), [], output).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
    }

    /// <summary>
    /// A RuntimeIdentifier is the same on every build machine: the RID's library goes next to the
    /// app, in .NET's RID output folder (bin/Release/net48/&lt;rid&gt;/), with no loader; the
    /// app runs where the RID is the machine's own.
    /// </summary>
    /// <param name="rid">The app's RuntimeIdentifier.</param>
    [Theory]
    [InlineData("win-x64")]
    [InlineData("win-arm64")]
    public void It_puts_the_library_next_to_an_app_for_one_runtime_identifier(string rid)
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["RuntimeIdentifier"] = rid }, identifier: rid);

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldPass();

        string folder = Path.Combine(Path.GetDirectoryName(asset.ProjectFolder)!, "FxApp");
        string output = Path.Combine(folder, "bin", "Release", "net48", rid);
        Assert.True(File.Exists(Path.Combine(output, "add.dll")), $"add.dll is not next to the app in {output}");
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "obj"), "AsmNativeLibraryLoader.g.cs", SearchOption.AllDirectories));
        if (rid == Repo.HostRid)
        {
            RunOnWindows(Path.Combine(output, "FxApp.exe")).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
        }
    }

    /// <summary>
    /// PlatformTarget ARM64 gets no RID from .NET, on Windows too, so the program takes the AnyCPU
    /// way: at C# 7.3, ASM0058 says that it builds for ARM64 without a RID (not that it is
    /// AnyCPU, which would send its author to a PlatformTarget already set), and names the RID.
    /// </summary>
    [Fact]
    public void It_says_an_ARM64_app_without_a_runtime_identifier_takes_the_AnyCPU_way()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = "ARM64" });

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldFail()
            .ShouldReport("ASM0058")
            .ShouldHaveStdOutContaining("FxApp builds for ARM64, but .NET names no RuntimeIdentifier for it")
            .ShouldHaveStdOutContaining("<RuntimeIdentifier>win-x64</RuntimeIdentifier> or win-arm64");
    }

    /// <summary>
    /// An AnyCPU app with C# 9 or later: every build goes to runtimes/&lt;rid&gt;/native/, the SDK
    /// writes the .NET Framework loader, and the app loads the build that fits its process.
    /// </summary>
    [Fact]
    public void It_loads_the_fitting_build_in_an_AnyCPU_app()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = "AnyCPU", ["LangVersion"] = "latest" });

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldPass();

        string folder = Path.Combine(Path.GetDirectoryName(asset.ProjectFolder)!, "FxApp");
        Assert.Equal(["linux-x64", "win-arm64", "win-x64"], GivenThatWeWantToBuildASolutionWithPlatforms.DeliveredRids(Path.Combine(folder, "bin")));
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "obj"), "AsmNativeLibraryLoader.g.cs", SearchOption.AllDirectories));
        RunOnWindows(Path.Combine(folder, "bin", "Release", "net48", "FxApp.exe")).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
    }

    /// <summary>
    /// An AnyCPU app compiled as C# 7.3 (a .NET Framework project's default): the loader is a
    /// module initializer, which needs C# 9, so the build stops with ASM0058, which calls the
    /// project AnyCPU and names both ways out: the C# version, or one RID.
    /// </summary>
    [Fact]
    public void It_stops_with_ASM0058_below_CSharp_9()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = "AnyCPU", ["LangVersion"] = "7.3" });

        new BuildCommand(sdk, asset, app).Execute("-c", "Release")
            .ShouldFail()
            .ShouldReport("ASM0058")
            .ShouldHaveStdOutContaining("FxApp is an AnyCPU .NET Framework project")
            .ShouldHaveStdOutContaining("<LangVersion>latest</LangVersion>")
            .ShouldHaveStdOutContaining("<RuntimeIdentifier>win-x64</RuntimeIdentifier>");
    }

    /// <summary>
    /// An AnyCPU app that runs as a 32-bit process (Prefer32Bit) fits no build: the loader stops
    /// it at once with a DllNotFoundException that says so and lists the builds it carries.
    /// </summary>
    [Fact]
    public void It_says_why_when_no_build_fits_a_32_bit_process()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = "AnyCPU", ["LangVersion"] = "latest", ["Prefer32Bit"] = "true" });

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldPass();

        CommandResult run = RunOnWindows(Path.Combine(Path.GetDirectoryName(asset.ProjectFolder)!, "FxApp", "bin", "Release", "net48", "FxApp.exe"));
        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("has no build that fits this process (a 32-bit process", run.Output);
        Assert.Contains("The app carries builds for: win-x64, win-arm64, linux-x64", run.Output);
    }

    /// <summary>The asm library (three RIDs) and a .NET Framework 4.8 C# program that references it.</summary>
    /// <param name="properties">The program's extra properties (PlatformTarget, RuntimeIdentifier, LangVersion, Prefer32Bit).</param>
    /// <param name="identifier">Tells a theory's rows apart, so that each gets a copy of its own; null for a fact.</param>
    /// <param name="testMethod">The calling test (filled in by the compiler), which names the copy's folder.</param>
    /// <returns>The library's copy, and the program's project relative to the library's folder.</returns>
    /// <exception cref="IOException">The files cannot be written.</exception>
    private (TestAsset Asset, string App) Create(Dictionary<string, string> properties, string? identifier = null,
        [System.Runtime.CompilerServices.CallerMemberName] string testMethod = "")
    {
        TestAsset asset = sdk.CreateTestProject(new TestAsmProject { Name = "Lib", AssemblyName = "add", RuntimeIdentifiers = Rids }, identifier: identifier, testMethod: testMethod);
        ConsumerProjects.WriteCSharp(Path.GetDirectoryName(asset.ProjectFolder)!, "FxApp", "net48", "../Lib/Lib.asmproj", properties);
        return (asset, "../FxApp/FxApp.csproj");
    }

    /// <summary>Runs a .NET Framework program, which only Windows can (x64 natively or emulated on Arm; AnyCPU as the machine's CPU).</summary>
    /// <param name="exe">The program.</param>
    /// <returns>The run's result.</returns>
    /// <exception cref="Exception">Xunit's skip exception off Windows.</exception>
    private static CommandResult RunOnWindows(string exe)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip(".NET Framework programs run only on Windows; the build above ran here");
        }

        return Command.Run(exe, [], Path.GetDirectoryName(exe)!);
    }
}
