using System.Text.Json;
using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmMergeApi, which merges a library's per-RID API files into the one its bindings and
/// package use, after checking every RID declares each function alike, tested in-process
/// (ApiTests proves it end to end with real objects).
/// </summary>
public sealed class GivenAnAsmMergeApi : IDisposable
{
    /// <summary>The folder of the per-RID files and the merged one.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// RIDs that declare add_ints alike merge into one file, without each RID's own source field
    /// (add.asm for x64, add.s for ARM64), and the task names the file it wrote.
    /// </summary>
    [Fact]
    public void It_merges_rids_that_agree_into_one_file()
    {
        AsmMergeApi task = Task(
            ("linux-x64", ApiFiles.AddInts("linux-x64", source: "add.asm")),
            ("linux-arm64", ApiFiles.AddInts("linux-arm64", source: "add.s")));

        Assert.True(task.Execute());
        Assert.Equal(task.ApiFile, task.Written);
        using JsonDocument merged = JsonDocument.Parse(File.ReadAllText(task.ApiFile));
        JsonElement function = Assert.Single(merged.RootElement.GetProperty("functions").EnumerateArray().ToArray());
        Assert.Equal("add_ints", function.GetProperty("name").GetString());
        Assert.False(function.TryGetProperty("source", out _));
        Assert.False(merged.RootElement.TryGetProperty("runtimeIdentifier", out _));
    }

    /// <summary>
    /// RIDs that declare a function differently get ASM0133, which names each RID's prototype:
    /// the bindings are one class for every RID.
    /// </summary>
    [Fact]
    public void It_reports_ASM0133_when_rids_declare_a_function_differently()
    {
        AsmMergeApi task = Task(
            ("linux-x64", ApiFiles.AddInts("linux-x64", returns: "int32_t")),
            ("linux-arm64", ApiFiles.AddInts("linux-arm64", returns: "int64_t", source: "add.s")));

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0133", error.Code);
        Assert.Contains("linux-arm64: int64_t add_ints", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(task.ApiFile));
    }

    /// <summary>
    /// A RID's API file that cannot be read gives ASM0135 at its path. Never raised by the
    /// end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    /// <param name="content">The broken file's content: not JSON, or JSON without the functions array.</param>
    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{ "format": 1, "library": "add" }""")]
    public void It_reports_ASM0135_when_a_rid_file_cannot_be_read(string content)
    {
        AsmMergeApi task = Task(("linux-x64", content));

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0135", error.Code);
        Assert.EndsWith("linux-x64.api.json", error.File, StringComparison.Ordinal);
    }

    /// <summary>
    /// When no RID wrote an API file (a library without PROTO lines), a merged file left by an
    /// earlier build is deleted: a stale API would give the library bindings it no longer has.
    /// </summary>
    [Fact]
    public void It_deletes_a_stale_merged_file_when_no_rid_has_an_api()
    {
        string merged = _folder.Write("add.api.json", ApiFiles.AddInts("linux-x64"));
        var task = new AsmMergeApi { BuildEngine = _engine, RuntimeIdentifiers = [new TaskItem("linux-x64")], ApiFiles = [], ApiFile = merged };

        Assert.True(task.Execute());
        Assert.False(File.Exists(merged));
        Assert.Equal("", task.Written);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>The task over per-RID API files written into the test's folder.</summary>
    /// <param name="files">Each RID with its file's content.</param>
    /// <returns>The task, ready to execute, writing add.api.json.</returns>
    private AsmMergeApi Task(params (string Rid, string Content)[] files)
    {
        var items = new List<ITaskItem>();
        foreach ((string rid, string content) in files)
        {
            var item = new TaskItem(_folder.Write(Path.Combine("rids", rid + ".api.json"), content));
            item.SetMetadata("RuntimeIdentifier", rid);
            items.Add(item);
        }

        return new AsmMergeApi
        {
            BuildEngine = _engine,
            RuntimeIdentifiers = files.Select(f => (ITaskItem)new TaskItem(f.Rid)).ToArray(),
            ApiFiles = items.ToArray(),
            ApiFile = _folder.File("add.api.json"),
        };
    }
}
