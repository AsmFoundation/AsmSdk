using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmLogNasmMessages, which turns the messages NASM writes to its -Z file into MSBuild errors
/// and warnings with NASM's warning names as codes, tested on the file's lines themselves
/// (dotnet/sdk's task tests feed a task its inputs the same way, Microsoft.NET.Build.Tasks.Tests).
/// </summary>
/// <remarks>
/// The lines are NASM 3.02's, as the task's remarks list them (measured there). End to end,
/// WarningSwitchTests and DiagnosticsTests prove the task inside a build; here every shape of
/// line is fed on its own, with the unreadable file (ASM0008) no build produces.
/// </remarks>
public sealed class GivenAnAsmLogNasmMessages : IDisposable
{
    /// <summary>The folder of this test's messages files.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>A warning keeps its place and gets its warning name as its code, the bracket dropped from the text.</summary>
    [Fact]
    public void It_logs_a_warning_with_its_name_as_its_code()
    {
        bool result = Run("src/sum.asm(12) : warning: numeric constant 0x100 does not fit in 8 bits [-w+number-overflow]");

        Assert.True(result);
        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("number-overflow", warning.Code);
        Assert.Equal("src/sum.asm", warning.File);
        Assert.Equal(12, warning.LineNumber);
        Assert.Equal("numeric constant 0x100 does not fit in 8 bits", warning.Message);
        Assert.Empty(_engine.Errors);
    }

    /// <summary>A warning NASM made an error (<c>[-w+error=name]</c>) is an error with the warning's name, and the task fails.</summary>
    [Fact]
    public void It_logs_a_warning_made_an_error_as_an_error_with_its_name()
    {
        bool result = Run("sum.asm(3) : error: label alone on a line without a colon might be in error [-w+error=label-orphan]");

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("label-orphan", error.Code);
        Assert.Equal(3, error.LineNumber);
        Assert.Equal("label alone on a line without a colon might be in error", error.Message);
    }

    /// <summary>NASM's own errors, and its fatal and panic messages, have no name: errors without a code.</summary>
    /// <param name="category">The category NASM wrote.</param>
    [Theory]
    [InlineData("error")]
    [InlineData("fatal")]
    [InlineData("panic")]
    public void It_logs_errors_fatals_and_panics_as_errors_without_a_code(string category)
    {
        bool result = Run($"sum.asm(4) : {category}: symbol `missing' not defined");

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.True(string.IsNullOrEmpty(error.Code), $"Expected no code, got {error.Code}");
        Assert.Equal("symbol `missing' not defined", error.Message);
    }

    /// <summary>
    /// A context line (a place without a category: where the macro that held the message lives)
    /// joins the message before it, so an IDE's list shows both in one entry.
    /// </summary>
    [Fact]
    public void It_adds_the_macro_context_to_the_message_before_it()
    {
        Run(
            "sum.asm(10) : warning: register size specification ignored [-w+other]",
            "include/macros.inc(2) : ... from macro `ADD3' defined here");

        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("register size specification ignored (include/macros.inc(2): from macro `ADD3' defined here)", warning.Message);
        Assert.DoesNotContain(_engine.Messages, m => m.Importance == MessageImportance.High);
    }

    /// <summary>A message with no place of its own (a missing input file) belongs to the source being assembled.</summary>
    [Fact]
    public void It_puts_a_message_without_a_place_at_the_source()
    {
        bool result = Run("nasm : fatal: unable to open input file `gone.asm' No such file or directory");

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("sum.asm", error.File);
        Assert.Equal(0, error.LineNumber);
    }

    /// <summary>Anything else NASM wrote is logged as it is, at high importance: nothing it said is lost.</summary>
    [Fact]
    public void It_logs_any_other_line_as_a_message()
    {
        bool result = Run("nasm: something NASM prints without a category");

        Assert.True(result);
        Assert.Contains(_engine.Messages, m => m.Importance == MessageImportance.High && m.Message == "nasm: something NASM prints without a category");
    }

    /// <summary>The text goes in as a format argument: braces NASM quotes from the source stay as they are.</summary>
    [Fact]
    public void It_keeps_braces_in_the_text()
    {
        Run("sum.asm(1) : warning: `{0}' and `{x}' quoted from the source [-w+other]");

        Assert.Equal("`{0}' and `{x}' quoted from the source", Assert.Single(_engine.Warnings).Message);
    }

    /// <summary>No messages file means NASM said nothing (or never ran): nothing is logged, and the task succeeds.</summary>
    [Fact]
    public void It_logs_nothing_when_there_is_no_messages_file()
    {
        var task = new AsmLogNasmMessages { BuildEngine = _engine, MessagesFile = _folder.File("none.txt"), SourceFile = "sum.asm" };

        Assert.True(task.Execute());
        Assert.Empty(_engine.Errors);
        Assert.Empty(_engine.Warnings);
    }

    /// <summary>
    /// A messages file that exists but cannot be read gives the warning ASM0008, which names the
    /// file and the reason, and leaves NASM's verdict to its exit code (ASM0007): the task
    /// still succeeds. Never raised by the end-to-end suite (2026-11-26 coverage report).
    /// </summary>
    [Fact]
    public void It_warns_ASM0008_when_the_messages_file_cannot_be_read()
    {
        string messages = _folder.Write("sum.messages", "sum.asm(1) : warning: unread [-w+other]");
        var task = new AsmLogNasmMessages { BuildEngine = _engine, MessagesFile = messages, SourceFile = "sum.asm" };

        bool result;
        using (TestFolder.Lock(messages))
        {
            result = task.Execute();
        }

        Assert.True(result);
        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("ASM0008", warning.Code);
        Assert.Equal("sum.asm", warning.File);
        Assert.Contains(messages, warning.Message, StringComparison.Ordinal);
    }

    /// <summary>Deletes the test's folder.</summary>
    public void Dispose() => _folder.Dispose();

    /// <summary>Writes NASM's lines to a messages file and runs the task on it for the source sum.asm.</summary>
    /// <param name="lines">The lines, as NASM wrote them.</param>
    /// <returns>What Execute returned.</returns>
    private bool Run(params string[] lines)
    {
        string messages = _folder.Write("sum.messages", string.Join("\n", lines) + "\n");
        return new AsmLogNasmMessages { BuildEngine = _engine, MessagesFile = messages, SourceFile = "sum.asm" }.Execute();
    }
}
