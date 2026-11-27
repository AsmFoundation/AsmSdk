using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmLayOutProgramDependencies, which decides what an asm program copies next to itself (the
/// shared libraries it links, the programs it starts), tested in-process as dotnet/sdk tests its
/// copy-list tasks (GivenAResolveCopyLocalAssets-style classes, Microsoft.NET.Build.Tasks.Tests).
/// </summary>
public sealed class GivenAnAsmLayOutProgramDependencies
{
    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// A Windows program links a package's import library (calc.dll.lib) whose package does not
    /// say where calc.dll is (one packed by AsmSdk 0.3.0): nothing can be copied, so the warning
    /// ASM0048 says the program will not start without it, and how to fix that. Never raised by
    /// the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_warns_ASM0048_for_an_import_library_whose_dll_is_unknown()
    {
        var link = new TaskItem(Path.Combine(Path.GetTempPath(), "packages", "test.calc", "calc.dll.lib"));
        link.SetMetadata("AsmOrigin", "Package");
        link.SetMetadata("AsmPackage", "Test.Calc");
        var task = new AsmLayOutProgramDependencies
        {
            BuildEngine = _engine,
            LinkLibraries = [link],
            RuntimeIdentifier = "win-x64",
            TargetOs = "Windows",
            ProjectFile = "Program.asmproj",
        };

        Assert.True(task.Execute());

        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("ASM0048", warning.Code);
        Assert.Contains("links calc.dll.lib, the import library of calc.dll, but the package Test.Calc does not say where calc.dll is", warning.Message, StringComparison.Ordinal);
        Assert.Empty(task.Files);
    }
}
