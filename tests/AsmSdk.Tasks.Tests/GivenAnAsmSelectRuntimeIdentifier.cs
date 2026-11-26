using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmSelectRuntimeIdentifier, which picks the RID of a referenced asm project that serves a .NET
/// project built for one RID, mirroring dotnet/sdk's GivenAPickBestRid
/// (Microsoft.NET.Build.Tasks.Tests): a runtime graph of the test's own, then each outcome.
/// </summary>
/// <remarks>
/// The graph holds the fallbacks of the .NET SDK's portable RID graph for the RIDs used here:
/// linux-musl-arm64 falls back to linux-musl and linux-arm64, then linux, unix, any.
/// </remarks>
public sealed class GivenAnAsmSelectRuntimeIdentifier : IDisposable
{
    /// <summary>A runtime graph in runtime.json's format, as RuntimeIdentifierGraphPath names it.</summary>
    private const string Graph = """
        {
          "runtimes": {
            "base": { "#import": [] },
            "any": { "#import": ["base"] },
            "unix": { "#import": ["any"] },
            "linux": { "#import": ["unix"] },
            "linux-arm64": { "#import": ["linux", "unix-arm64"] },
            "linux-musl": { "#import": ["linux"] },
            "linux-musl-arm64": { "#import": ["linux-musl", "linux-arm64"] },
            "win": { "#import": ["any"] },
            "win-x64": { "#import": ["win"] }
          }
        }
        """;

    /// <summary>The folder of this test's graph file.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>An exact match wins without the graph being read (the graph path may even be empty).</summary>
    [Fact]
    public void It_picks_the_exact_rid_without_reading_the_graph()
    {
        AsmSelectRuntimeIdentifier task = Task("linux-x64", ["win-x64", "linux-x64"], graphPath: "");

        Assert.True(task.Execute());
        Assert.Equal("linux-x64", task.Selected);
        Assert.Empty(_engine.Errors);
    }

    /// <summary>
    /// Without an exact match, the first RID of NuGet's fallback order that the asm project
    /// builds: linux-musl-arm64 is served by linux-arm64, and the message names the order.
    /// </summary>
    [Fact]
    public void It_picks_the_first_rid_of_the_fallback_order()
    {
        AsmSelectRuntimeIdentifier task = Task("linux-musl-arm64", ["win-x64", "linux-arm64"], _folder.Write("runtime.json", Graph));

        Assert.True(task.Execute());
        Assert.Equal("linux-arm64", task.Selected);
        Assert.Contains(_engine.Messages, m => m.Message!.Contains("linux-musl-arm64, linux-musl, linux-arm64", StringComparison.Ordinal));
    }

    /// <summary>
    /// A graph that cannot be read gives ASM0041 at the graph's path, and the task fails. An
    /// exact match would not read the graph at all, so this asks for a RID only the graph could
    /// serve. Never raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    /// <param name="graphState">What is wrong with the graph: "missing", "empty path", "not a graph".</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("empty path")]
    [InlineData("not a graph")]
    public void It_reports_ASM0041_when_the_graph_cannot_be_read(string graphState)
    {
        string path = graphState switch
        {
            "missing" => _folder.File("missing.json"),
            "empty path" => "",
            _ => _folder.Write("runtime.json", """{ "something": "else" }"""),
        };
        AsmSelectRuntimeIdentifier task = Task("linux-musl-arm64", ["linux-arm64"], path);

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0041", error.Code);
        Assert.Contains("Everywhere", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// No RID of the fallback order is built: ASM0040, which lists what the project builds and
    /// what the .NET project could use, and the task fails.
    /// </summary>
    [Fact]
    public void It_reports_ASM0040_when_no_rid_serves()
    {
        AsmSelectRuntimeIdentifier task = Task("linux-musl-arm64", ["win-x64"], _folder.Write("runtime.json", Graph));

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0040", error.Code);
        Assert.Contains("It builds win-x64", error.Message, StringComparison.Ordinal);
        Assert.Equal("", task.Selected);
    }

    /// <summary>
    /// An optional asm project (OptionalOnUnlistedRuntimes) that serves no RID gives the warning
    /// ASM0049 instead of an error, selects nothing, and the build goes on.
    /// </summary>
    [Fact]
    public void It_warns_ASM0049_and_selects_nothing_for_an_optional_project()
    {
        AsmSelectRuntimeIdentifier task = Task("linux-musl-arm64", ["win-x64"], _folder.Write("runtime.json", Graph));
        task.Optional = true;

        Assert.True(task.Execute());
        Assert.Equal("ASM0049", Assert.Single(_engine.Warnings).Code);
        Assert.Empty(_engine.Errors);
        Assert.Equal("", task.Selected);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>The task for a .NET project's RID and the RIDs an asm project called Everywhere builds.</summary>
    /// <param name="rid">The .NET project's RID.</param>
    /// <param name="available">The asm project's RIDs.</param>
    /// <param name="graphPath">The runtime graph file.</param>
    /// <returns>The task, ready to execute.</returns>
    private AsmSelectRuntimeIdentifier Task(string rid, string[] available, string graphPath) => new()
    {
        BuildEngine = _engine,
        RuntimeIdentifier = rid,
        AvailableRuntimeIdentifiers = available.Select(r => (ITaskItem)new TaskItem(r)).ToArray(),
        RuntimeIdentifierGraphPath = graphPath,
        ProjectName = "Everywhere",
    };
}
