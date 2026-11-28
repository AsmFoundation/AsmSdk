using AsmSdk.Tests.Infrastructure;
using AsmSdk.Tests.Infrastructure.TestFramework;
using Xunit;

namespace AsmSdk.Tests.Integration;

/// <summary>
/// Package chains across target frameworks: apps for .NET 8, 10 and 11 over the same asm
/// package, a wrapper packed for <c>net8.0;net10.0</c> and taken from both, and a
/// <c>netstandard2.0</c> wrapper. Mirrors dotnet/sdk's GivenThatWeWantToPackACrossTargetedLibrary
/// (Microsoft.NET.Pack.Tests) and its multi-targeting build tests, with native code at the bottom.
/// </summary>
/// <remarks>
/// <para>
/// An app runs on the runtime of its framework, so each row needs that runtime installed, and
/// <c>net11.0</c> needs a .NET 11 SDK as well; a row skips with the reason when this machine
/// lacks either (CI's machines get the runtimes from setup-dotnet).
/// </para>
/// <para>
/// A <c>netstandard2.0</c> C# wrapper gets no generated bindings (they ship as
/// <c>contentFiles/cs/net7.0</c>), and its build fails without an ASM code: that is OB-6
/// (<c>OpenBugs.Integration.cs</c>). The wrapper here declares its import itself, which every
/// framework accepts.
/// </para>
/// </remarks>
/// <param name="sdk">The SDK under test (assembly fixture).</param>
public sealed class GivenThatWeWantToConsumeAChainFromEveryTargetFramework(SdkUnderTest sdk)
{
    /// <summary>
    /// A C# app for one framework takes the asm package by version (through its bindings), and
    /// an F# app for the same framework takes it through a C# wrapper package; both build and
    /// run on that framework's runtime.
    /// </summary>
    /// <param name="framework">The apps' target framework.</param>
    [Theory]
    [InlineData("net8.0")]
    [InlineData("net10.0")]
    [InlineData("net11.0")]
    public void It_runs_apps_of_each_framework_over_the_asm_package(string framework)
    {
        SkipWithoutFramework(framework);
        ChainAsset chain = sdk.CreateChain(framework)
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")], configure: wrap => wrap.TargetFramework = framework)
            .AddApp("AppCs", DotnetLanguage.CSharp, [new("Asm")], configure: app => app.TargetFramework = framework)
            .AddApp("AppFs", DotnetLanguage.FSharp, [new("Wrap")], configure: app => app.TargetFramework = framework);
        chain.PackRequired();

        foreach (string app in new[] { "AppCs", "AppFs" })
        {
            chain.Build(app).ShouldPass();
            Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), BuildOutput.NativeFiles(chain.OutputFolder(app), "chainadd"));
            chain.RunBuilt(app).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine(app));
        }
    }

    /// <summary>
    /// A C# wrapper packed for <c>net8.0;net10.0</c>: its package has an assembly and a
    /// dependency group on the asm package per framework, and a .NET 8 app and a .NET 10 app
    /// that take it each get the asm library and run (each on its own runtime).
    /// </summary>
    [Fact]
    public void It_packs_a_wrapper_for_two_frameworks_and_runs_an_app_of_each()
    {
        SkipWithoutFramework("net8.0");
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")], configure: wrap =>
            {
                wrap.TargetFramework = null;
                wrap.TargetFrameworks = "net8.0;net10.0";
            })
            .AddApp("App8", DotnetLanguage.CSharp, [new("Wrap")], configure: app => app.TargetFramework = "net8.0")
            .AddApp("App10", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        NuGetPackage wrap = chain.Package("Wrap");
        Assert.Contains("lib/net8.0/Wrap.dll", wrap.Entries);
        Assert.Contains("lib/net10.0/Wrap.dll", wrap.Entries);
        foreach (string framework in new[] { "net8.0", "net10.0" })
        {
            Assert.Contains(new NuGetDependency(framework, ChainAsset.PackageId("Asm"), chain.Version, "Build,Analyzers"), wrap.Dependencies);
        }

        foreach (string app in new[] { "App8", "App10" })
        {
            chain.Build(app).ShouldPass();
            Assert.Equal(chain.NativePaths("Asm", "runtimes/{rid}/native"), BuildOutput.NativeFiles(chain.OutputFolder(app), "chainadd"));
            chain.RunBuilt(app).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine(app));
        }
    }

    /// <summary>
    /// A <c>netstandard2.0</c> C# wrapper that declares the asm export with <c>DllImport</c> (at
    /// its default C# 7.3, which the chain's sources are written for) is packed, and a .NET 8 app
    /// and a .NET 10 app that take it get the asm library and run.
    /// </summary>
    [Fact]
    public void It_runs_apps_over_a_netstandard_wrapper_that_imports_the_library_itself()
    {
        SkipWithoutFramework("net8.0");
        ChainAsset chain = sdk.CreateChain()
            .AddAsm()
            .AddLibrary("Wrap", DotnetLanguage.CSharp, [new("Asm")], useBindings: false, configure: wrap => wrap.TargetFramework = "netstandard2.0")
            .AddApp("App8", DotnetLanguage.CSharp, [new("Wrap")], configure: app => app.TargetFramework = "net8.0")
            .AddApp("App10", DotnetLanguage.CSharp, [new("Wrap")]);
        chain.PackRequired();

        // NuGet writes a .NET Standard group in its old form, ".NETStandard2.0" (net5.0 and later
        // keep their short names, "net10.0"; measured 2026-11-28).
        Assert.Contains(new NuGetDependency(".NETStandard2.0", ChainAsset.PackageId("Asm"), chain.Version, "Build,Analyzers"), chain.Package("Wrap").Dependencies);
        foreach (string app in new[] { "App8", "App10" })
        {
            chain.Build(app).ShouldPass();
            chain.RunBuilt(app).ShouldPass().ShouldHaveStdOutContaining(chain.ExpectedLine(app));
        }
    }

    /// <summary>
    /// Skips a row when this machine cannot build or run its framework: <c>net11.0</c> needs a
    /// .NET 11 SDK (the SDK under test is the newest installed, as global.json allows), and every
    /// app needs its framework's runtime (Microsoft.NETCore.App of that major version).
    /// </summary>
    /// <param name="framework">A <c>netX.Y</c> framework.</param>
    /// <exception cref="Exception">Xunit's skip exception, naming what is missing.</exception>
    internal static void SkipWithoutFramework(string framework)
    {
        int major = int.Parse(framework["net".Length..framework.IndexOf('.')], System.Globalization.CultureInfo.InvariantCulture);
        CommandResult sdks = Command.Run("dotnet", ["--version"], Repo.Root);
        int sdkMajor = int.Parse(sdks.StdOut.Trim().Split('.')[0], System.Globalization.CultureInfo.InvariantCulture);
        if (sdkMajor < major)
        {
            Assert.Skip($"{framework} needs a .NET {major} SDK; this machine builds with {sdks.StdOut.Trim()}");
        }

        CommandResult runtimes = Command.Run("dotnet", ["--list-runtimes"], Repo.Root);
        if (!runtimes.StdOut.Split('\n').Any(line => line.StartsWith($"Microsoft.NETCore.App {major}.", StringComparison.Ordinal)))
        {
            Assert.Skip($"{framework} apps need the .NET {major} runtime, which this machine lacks (dotnet --list-runtimes)");
        }
    }
}
