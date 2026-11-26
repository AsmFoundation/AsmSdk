using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmWriteCLibraryStub, which writes the stub a libc program links against in place of the
/// target's C library (a .def for Windows, a .tbd for macOS, an assembly file for Linux), tested
/// on what no build feeds it: extra symbols alone, an unknown format, a symbol list that cannot
/// be read (ASM0070).
/// </summary>
public sealed class GivenAnAsmWriteCLibraryStub : IDisposable
{
    /// <summary>The folder of the stub.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>Extra symbols (ExtraSymbols items) are exported by the stub, here as a Windows .def file.</summary>
    [Fact]
    public void It_exports_the_extra_symbols()
    {
        var task = new AsmWriteCLibraryStub
        {
            BuildEngine = _engine,
            Format = "Def",
            SymbolFiles = [],
            ExtraSymbols = [new TaskItem("my_extra_call")],
            LibraryName = "ucrtbase.dll",
            OutputPath = _folder.File("ucrt.def"),
        };

        Assert.True(task.Execute());
        Assert.Contains("my_extra_call", File.ReadAllText(task.OutputPath), StringComparison.Ordinal);
    }

    /// <summary>A format the SDK does not write gives ASM0070, which lists the formats.</summary>
    [Fact]
    public void It_reports_ASM0070_for_an_unknown_format()
    {
        var task = new AsmWriteCLibraryStub { BuildEngine = _engine, Format = "Elf", SymbolFiles = [], OutputPath = _folder.File("stub") };

        Assert.False(task.Execute());
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("ASM0070", error.Code);
        Assert.Contains("Nasm, Gnu, Tbd or Def", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A symbol list that cannot be read gives ASM0070, and no stub is written. Never raised by
    /// the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_reports_ASM0070_when_a_symbol_list_cannot_be_read()
    {
        var task = new AsmWriteCLibraryStub
        {
            BuildEngine = _engine,
            Format = "Nasm",
            SymbolFiles = [new TaskItem(_folder.File("glibc-symbols.txt"))],
            OutputPath = _folder.File("libc-stub.asm"),
        };

        Assert.False(task.Execute());
        Assert.Equal("ASM0070", Assert.Single(_engine.Errors).Code);
        Assert.False(File.Exists(task.OutputPath));
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();
}
