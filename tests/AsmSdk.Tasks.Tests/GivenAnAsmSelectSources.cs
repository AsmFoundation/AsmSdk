using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmSelectSources, which picks the sources that build one RID (NASM .asm files for x64, GNU
/// .s files for ARM64, file-name qualifiers such as <c>.linux.asm</c> for one OS), tested on
/// item lists alone, mirroring dotnet/sdk's GivenASelectRuntimeIdentifierSpecificItems
/// (Microsoft.NET.Build.Tasks.Tests). CrossPlatformTests proves the same rules with real builds.
/// </summary>
public sealed class GivenAnAsmSelectSources
{
    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>A .asm source builds the x64 RIDs and a .s source the ARM64 ones: each RID gets one of the pair.</summary>
    /// <param name="rid">The RID built.</param>
    /// <param name="expected">The source it gets.</param>
    [Theory]
    [InlineData("linux-x64", "add.asm")]
    [InlineData("win-x64", "add.asm")]
    [InlineData("linux-arm64", "add.s")]
    [InlineData("osx-arm64", "add.s")]
    public void It_gives_each_cpu_its_own_source(string rid, string expected)
    {
        Assert.Equal([expected], Select(rid, "add.asm", "add.s"));
    }

    /// <summary>
    /// A file-name qualifier wins over the unqualified source for its OS (the most specific
    /// name), and an OS without one gets the unqualified source.
    /// </summary>
    /// <param name="rid">The RID built.</param>
    /// <param name="expected">The source it gets.</param>
    [Theory]
    [InlineData("linux-x64", "osname.linux.asm")]
    [InlineData("linux-musl-x64", "osname.linux-musl.asm")]
    [InlineData("win-x64", "osname.win.asm")]
    [InlineData("osx-x64", "osname.asm")]
    public void It_prefers_the_most_specific_qualifier(string rid, string expected)
    {
        Assert.Equal([expected], Select(rid, "osname.asm", "osname.linux.asm", "osname.linux-musl.asm", "osname.win.asm"));
    }

    /// <summary>
    /// A RID the SDK does not build gives ASM0022, which lists the RIDs it does build. A build
    /// stops earlier at ASM0011 for a project's own RIDs, so no end-to-end test reaches this
    /// guard (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0022_for_a_rid_the_sdk_does_not_build()
    {
        var task = new AsmSelectSources { BuildEngine = _engine, RuntimeIdentifier = "linux-riscv64", Sources = [new TaskItem("add.asm")] };

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0022", error.Code);
        Assert.Contains("linux-x64", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The same source listed twice (the default glob and an explicit item) gives ASM0024, which names it.</summary>
    [Fact]
    public void It_reports_ASM0024_for_a_source_listed_twice()
    {
        var task = new AsmSelectSources { BuildEngine = _engine, RuntimeIdentifier = "linux-x64", Sources = [new TaskItem("add.asm"), new TaskItem("add.asm")] };

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0024", error.Code);
        Assert.Equal("add.asm", error.File);
    }

    /// <summary>Runs the task for a RID over some sources and returns what it selected.</summary>
    /// <param name="rid">The RID.</param>
    /// <param name="sources">The project's sources.</param>
    /// <returns>The selected sources' names.</returns>
    private string[] Select(string rid, params string[] sources)
    {
        var task = new AsmSelectSources { BuildEngine = _engine, RuntimeIdentifier = rid, Sources = sources.Select(s => (ITaskItem)new TaskItem(s)).ToArray() };
        Assert.True(task.Execute(), string.Join("; ", _engine.Errors.Select(e => $"{e.Code}: {e.Message}")));
        return task.Selected.Select(s => s.ItemSpec).ToArray();
    }
}
