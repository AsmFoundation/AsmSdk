using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWriteCHeader, which writes a library's C header from its API file, tested in-process:
/// the header it writes, and both of its failures. The least covered task of the end-to-end
/// suite (53% of its lines on 2026-11-26), where CHeaderTests' C program runs only on Linux and
/// macOS.
/// </summary>
public sealed class GivenAnAsmWriteCHeader : IDisposable
{
    /// <summary>The folder of the API file and the header.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>The header declares each function of the API file with its C prototype.</summary>
    [Fact]
    public void It_declares_each_function_with_its_prototype()
    {
        var task = new AsmWriteCHeader { BuildEngine = _engine, ApiFile = _folder.Write("add.api.json", ApiFiles.AddInts("linux-x64")), HeaderFile = _folder.File("include", "add.h") };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        Assert.Contains("int32_t add_ints(int32_t a, int32_t b);", File.ReadAllText(task.HeaderFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// An API file that cannot be read (missing, not JSON, locked) gives ASM0144 at its path, and
    /// no header is written. Never raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    /// <param name="state">"missing", "not json" or "locked".</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("not json")]
    [InlineData("locked")]
    public void It_reports_ASM0144_when_the_api_file_cannot_be_read(string state)
    {
        string api = state == "missing" ? _folder.File("add.api.json") : _folder.Write("add.api.json", state == "not json" ? "{ not json" : ApiFiles.AddInts("linux-x64"));
        var task = new AsmWriteCHeader { BuildEngine = _engine, ApiFile = api, HeaderFile = _folder.File("add.h") };

        bool result;
        using (state == "locked" ? TestFolder.Lock(api) : null)
        {
            result = task.Execute();
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0144", error.Code);
        Assert.Equal(api, error.File);
        Assert.False(File.Exists(task.HeaderFile));
    }

    /// <summary>
    /// A header that cannot be written gives ASM0026 at the header's path. Never raised by the
    /// end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0026_when_the_header_cannot_be_written()
    {
        string header = _folder.Write("add.h", "/* an older header */");
        var task = new AsmWriteCHeader { BuildEngine = _engine, ApiFile = _folder.Write("add.api.json", ApiFiles.AddInts("linux-x64")), HeaderFile = header };

        bool result;
        using (TestFolder.Lock(header))
        {
            result = task.Execute();
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0026", error.Code);
        Assert.Equal(header, error.File);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
