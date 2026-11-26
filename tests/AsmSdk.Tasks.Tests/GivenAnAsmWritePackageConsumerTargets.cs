using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWritePackageConsumerTargets, which writes the targets file an asm package carries for the
/// projects that consume it (PackageTests and NativeLayoutTests consume such packages end to
/// end), tested here on the file it writes and on the failure to write it (ASM0061).
/// </summary>
public sealed class GivenAnAsmWritePackageConsumerTargets : IDisposable
{
    /// <summary>The folder of the targets file.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>The package's targets file is an MSBuild project, written where asked.</summary>
    [Fact]
    public void It_writes_an_msbuild_targets_file()
    {
        var task = new AsmWritePackageConsumerTargets { BuildEngine = _engine, PackageId = "Test.Lib", PackageVersion = "1.0.0", OutputPath = _folder.File("build", "Test.Lib.targets") };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        Assert.StartsWith("<Project", File.ReadAllText(task.OutputPath).TrimStart(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A targets file that cannot be written gives ASM0061 at its path, and the task fails. Never
    /// raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0061_when_the_targets_cannot_be_written()
    {
        string output = _folder.Write("Test.Lib.targets", "<Project />");
        var task = new AsmWritePackageConsumerTargets { BuildEngine = _engine, PackageId = "Test.Lib", OutputPath = output };

        bool result;
        using (TestFolder.Lock(output))
        {
            result = task.Execute();
        }

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0061", error.Code);
        Assert.Equal(output, error.File);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
