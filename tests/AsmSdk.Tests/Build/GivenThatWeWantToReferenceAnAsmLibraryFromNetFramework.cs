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
/// .NET names a .NET Framework program's RuntimeIdentifier itself only on Windows, and only for
/// PlatformTarget x64 (win-x64) and x86 or none (win-x86)
/// (Microsoft.NET.RuntimeIdentifierInference.targets; measured 2026-11-27 with SDK 11.0.100 on
/// Windows and 10.0.404 on Linux). Round 2 pinned what that did: PlatformTarget ARM64 anywhere,
/// and any PlatformTarget on Linux or macOS, took the AnyCPU way (the loader, C# 9). Since
/// 2026-11-28 AsmSdk serves the RID a program's PlatformTarget names (x64, x86, ARM64, ARM) on
/// every build machine, as .NET does on Windows for x64 and x86, so those cases build alike
/// everywhere; only the default (no PlatformTarget, .NET's own win-x86 on Windows) still differs
/// by build machine. A RuntimeIdentifier works the same on every build machine.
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
    /// A PlatformTarget that names a CPU AsmSdk builds for is that CPU's Windows RID on every
    /// build machine: the RID's build of the library, and no other, goes next to the app in
    /// .NET's RID-less output folder (bin/Release/net48/), with no loader, so the program's
    /// default C# 7.3 compiles. The app runs where the RID is the machine's own.
    /// </summary>
    /// <remarks>
    /// The regression test of the footgun round 2 pinned (until 2026-11-28 ARM64 on any machine,
    /// and x64 on Linux and macOS, took the AnyCPU way and stopped at C# 7.3 with ASM0058, "FxApp
    /// builds for ARM64, but .NET names no RuntimeIdentifier for it"). On Windows, x64 is .NET's
    /// own win-x64 (which this row keeps covering); ARM64 is AsmSdk's alone everywhere, and the
    /// PE machine type proves the app got the ARM64 build, not the x64 one.
    /// </remarks>
    /// <param name="platformTarget">The program's PlatformTarget.</param>
    /// <param name="rid">The RID it names.</param>
    /// <param name="machine">The machine type of that RID's build of the library.</param>
    [Theory]
    [InlineData("x64", "win-x64", System.Reflection.PortableExecutable.Machine.Amd64)]
    [InlineData("ARM64", "win-arm64", System.Reflection.PortableExecutable.Machine.Arm64)]
    public void It_takes_the_runtime_identifier_its_platform_target_names_on_every_build_machine(string platformTarget, string rid, System.Reflection.PortableExecutable.Machine machine)
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = platformTarget }, identifier: platformTarget);

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldPass();

        string folder = Path.Combine(Path.GetDirectoryName(asset.ProjectFolder)!, "FxApp");
        string output = Path.Combine(folder, "bin", "Release", "net48");
        Assert.Equal([Path.Combine(output, "add.dll")], Directory.GetFiles(Path.Combine(folder, "bin"), "add.dll", SearchOption.AllDirectories));
        using (var library = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(Path.Combine(output, "add.dll"))))
        {
            Assert.Equal(machine, library.PEHeaders.CoffHeader.Machine);
        }

        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "obj"), "AsmNativeLibraryLoader.g.cs", SearchOption.AllDirectories));
        if (rid == Repo.HostRid)
        {
            RunOnWindows(Path.Combine(output, "FxApp.exe")).ShouldPass().ShouldHaveStdOutContaining(ConsumerProjects.Expected);
        }
    }

    /// <summary>
    /// A PlatformTarget that names a CPU AsmSdk builds nothing for (32-bit x86 and ARM) stops
    /// the build with ASM0040 naming its RID, on every build machine, as .NET's own win-x86 does
    /// on Windows: a 32-bit process could load no build the library has, and before
    /// 2026-11-28 a program built on Linux or macOS took the AnyCPU way instead and failed only
    /// when it ran.
    /// </summary>
    /// <param name="platformTarget">The program's PlatformTarget.</param>
    /// <param name="rid">The RID it names.</param>
    [Theory]
    [InlineData("x86", "win-x86")]
    [InlineData("ARM", "win-arm")]
    public void It_stops_with_ASM0040_when_its_platform_target_names_a_runtime_identifier_without_a_build(string platformTarget, string rid)
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = platformTarget }, identifier: platformTarget);

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldFail()
            .ShouldReport("ASM0040")
            .ShouldHaveStdOutContaining(rid);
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
    /// A .NET Framework library built for one CPU (PlatformTarget ARM64) gets no RID from it, as
    /// from .NET, so it takes the AnyCPU way: at C# 7.3, ASM0058 calls it a library built for
    /// ARM64 without a RuntimeIdentifier (not AnyCPU, which would send its author to a
    /// PlatformTarget already set), and names the RID as the way out.
    /// </summary>
    [Fact]
    public void It_says_a_library_built_for_one_cpu_without_a_runtime_identifier_takes_the_AnyCPU_way()
    {
        (TestAsset asset, string app) = Create(new Dictionary<string, string> { ["PlatformTarget"] = "ARM64", ["OutputType"] = "Library" });

        new BuildCommand(sdk, asset, app).Execute("-c", "Release").ShouldFail()
            .ShouldReport("ASM0058")
            .ShouldHaveStdOutContaining("FxApp is a .NET Framework library built for ARM64 without a RuntimeIdentifier")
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
