using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmResolveNativeLayouts, which decides where each asm library a .NET project deploys goes
/// (BinariesCopyPath), tested in-process as dotnet/sdk tests its decision tasks
/// (GivenAResolvePackageAssetsTask-style classes, Microsoft.NET.Build.Tasks.Tests): two .NET
/// libraries that disagree, and the optional flag the generated loader reads.
/// </summary>
public sealed class GivenAnAsmResolveNativeLayouts
{
    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// Two .NET libraries deploy one asm library, each with its own explicit BinariesCopyPath,
    /// and this project says nothing: the first report wins, with the warning ASM0046 that names
    /// both libraries, both values and how to choose. Never raised by the end-to-end suite
    /// (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_warns_ASM0046_when_two_libraries_disagree()
    {
        var task = new AsmResolveNativeLayouts
        {
            BuildEngine = _engine,
            ProjectFile = "App.csproj",
            Libraries = [Report("LibraryA", "native"), Report("LibraryB", "lib/{rid}")],
        };

        Assert.True(task.Execute());

        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("ASM0046", warning.Code);
        Assert.Contains("LibraryA deploys calc.asmproj with BinariesCopyPath 'native', LibraryB with 'lib/{rid}'", warning.Message, StringComparison.Ordinal);
        ITaskItem layout = Assert.Single(task.Layouts);
        Assert.Equal("native", layout.GetMetadata("BinariesCopyPath"));
        Assert.Equal("Library", layout.GetMetadata("BinariesCopyPathSource"));
    }

    /// <summary>
    /// A library whose project marks it OptionalOnUnlistedRuntimes (AsmOptional on the item) keeps
    /// the mark on its layout, which the generated loader and the referencing projects read; one
    /// without the metadata (an older report) stays required.
    /// </summary>
    [Fact]
    public void It_carries_the_optional_mark_to_the_layout()
    {
        ITaskItem optional = Library("calc");
        optional.SetMetadata("AsmOptional", "true");
        var task = new AsmResolveNativeLayouts { BuildEngine = _engine, ProjectFile = "App.csproj", Libraries = [optional, Library("other")] };

        Assert.True(task.Execute());

        Assert.Empty(_engine.Warnings);
        Assert.Equal("true", task.Layouts.Single(l => l.GetMetadata("AsmImportName") == "calc").GetMetadata("AsmOptional"));
        Assert.Equal("false", task.Layouts.Single(l => l.GetMetadata("AsmImportName") == "other").GetMetadata("AsmOptional"));
    }

    /// <summary>An asm library as this project's own reference reports it (no BinariesCopyPath of its own).</summary>
    /// <param name="name">Its AssemblyName; the item is "&lt;name&gt;.asmproj".</param>
    /// <returns>The item.</returns>
    private static ITaskItem Library(string name)
    {
        var item = new TaskItem(name + ".asmproj");
        item.SetMetadata("AsmImportName", name);
        return item;
    }

    /// <summary>The asm library calc as a .NET library reports it, with its explicit choice.</summary>
    /// <param name="by">The .NET library that reports it.</param>
    /// <param name="binariesCopyPath">Its choice, normalized.</param>
    /// <returns>The item.</returns>
    private static ITaskItem Report(string by, string binariesCopyPath)
    {
        ITaskItem item = Library("calc");
        item.SetMetadata("ReportedExplicit", "true");
        item.SetMetadata("ReportedBinariesCopyPath", binariesCopyPath);
        item.SetMetadata("ReportedBy", by);
        return item;
    }
}
