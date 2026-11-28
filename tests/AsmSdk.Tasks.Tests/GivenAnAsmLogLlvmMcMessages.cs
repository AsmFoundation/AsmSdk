using AsmFoundation.Sdk.Tasks;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using Xunit;

namespace AsmSdk.Tasks.Tests;

/// <summary>
/// AsmLogLlvmMcMessages, which turns the lines llvm-mc prints into MSBuild errors and warnings
/// with stable codes and applies .NET's warning properties to its warnings, tested on the lines
/// themselves (dotnet/sdk's task tests feed a task its inputs the same way,
/// Microsoft.NET.Build.Tasks.Tests).
/// </summary>
/// <remarks>
/// Every line here is what the bundled llvm-mc 23.1.5 printed for a source that holds the
/// warning or error (measured 2026-11-28, ARM64 and its macro, the missing input file), with the
/// source line and the caret line llvm-mc prints under each message. End to end,
/// Build/GivenThatWeWantStableLlvmMcWarningCodes and DiagnosticsTests prove the task inside a
/// build.
/// </remarks>
public sealed class GivenAnAsmLogLlvmMcMessages
{
    /// <summary>The engine the task logs to.</summary>
    private readonly MockBuildEngine _engine = new();

    /// <summary>
    /// Each warning llvm-mc is known to give gets its name as its code, at its file, line and
    /// column, with llvm-mc's text: a code that is the same in every build.
    /// </summary>
    /// <param name="text">llvm-mc's text.</param>
    /// <param name="code">The code it must get.</param>
    [Theory]
    [InlineData("'.fill' directive with size greater than 8 has been truncated to 8", "mc-fill-size-truncated")]
    [InlineData("'.fill' directive pattern has been truncated to 32-bits", "mc-fill-pattern-truncated")]
    [InlineData("'.fill' directive with negative repeat count has no effect", "mc-fill-negative-count")]
    [InlineData("'.fill' directive with negative size has no effect", "mc-fill-negative-size")]
    [InlineData("macro defined with named parameters which are not used in macro body, possible positional parameter found in body which will have no effect", "mc-macro-positional")]
    [InlineData(".warning directive invoked in source file", "mc-user")]
    public void It_logs_a_known_warning_with_its_name_as_its_code(string text, string code)
    {
        bool result = Run([], $"src/w.s:7:14: warning: {text}", "    .fill 1, 9, 0", "             ^");

        Assert.True(result);
        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal(code, warning.Code);
        Assert.Equal("src/w.s", warning.File);
        Assert.Equal(7, warning.LineNumber);
        Assert.Equal(14, warning.ColumnNumber);
        Assert.Equal(text, warning.Message);
        Assert.Empty(_engine.Errors);
    }

    /// <summary>
    /// A .warning directive's own words are the user's, so the directive is told by the source
    /// line llvm-mc prints under the message: code mc-user, as NASM's %warning is its "user".
    /// </summary>
    [Fact]
    public void It_gives_a_warning_directive_the_user_code()
    {
        Run([], "w.s:11:5: warning: my own words", "    .warning \"my own words\"", "    ^");

        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("mc-user", warning.Code);
        Assert.Equal("my own words", warning.Message);
    }

    /// <summary>A warning the table does not name gets llvm-mc's code, which is still the same in every build.</summary>
    [Fact]
    public void It_logs_an_unknown_warning_with_the_fallback_code()
    {
        Run([], "w.s:2:1: warning: something a newer llvm-mc says", "    .foo", "    ^");

        Assert.Equal("llvm-mc", Assert.Single(_engine.Warnings).Code);
    }

    /// <summary>An error is an error at its place with the code llvm-mc, and the task fails.</summary>
    [Fact]
    public void It_logs_an_error_at_its_place_with_the_llvm_mc_code()
    {
        bool result = Run([], "K:/repo/GnuError/gnuerror.s:4:5: error: unrecognized instruction mnemonic", "    bogus x0", "    ^");

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("llvm-mc", error.Code);
        Assert.Equal("K:/repo/GnuError/gnuerror.s", error.File);
        Assert.Equal(4, error.LineNumber);
        Assert.Equal(5, error.ColumnNumber);
        Assert.Equal("unrecognized instruction mnemonic", error.Message);
    }

    /// <summary>
    /// A Windows path with its drive letter keeps its colon in the file, and the place is read
    /// after it.
    /// </summary>
    /// <remarks>
    /// Forward slashes, as the SDK passes paths to llvm-mc: a TaskItem turns backslashes into
    /// slashes on Linux and macOS (FixFilePath), which would test MSBuild there, not the task.
    /// </remarks>
    [Fact]
    public void It_reads_a_windows_path_with_its_drive_letter()
    {
        Run([], "C:/src/w.s:3:2: warning: '.fill' directive with negative size has no effect", "    .fill 1, -1, 0", "     ^");

        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("C:/src/w.s", warning.File);
        Assert.Equal(3, warning.LineNumber);
        Assert.Equal(2, warning.ColumnNumber);
    }

    /// <summary>
    /// A warning inside a macro's expansion (file &lt;instantiation&gt;) moves to where the
    /// source invokes the macro (the note's place), and says it came from a macro.
    /// </summary>
    [Fact]
    public void It_moves_a_macro_expansions_warning_to_the_invocation()
    {
        Run([],
            "<instantiation>:1:10: warning: '.fill' directive with size greater than 8 has been truncated to 8",
            ".fill 1, 9, 0",
            "         ^",
            "w.s:15:5: note: while in macro instantiation",
            "    m",
            "    ^");

        BuildWarningEventArgs warning = Assert.Single(_engine.Warnings);
        Assert.Equal("mc-fill-size-truncated", warning.Code);
        Assert.Equal("w.s", warning.File);
        Assert.Equal(15, warning.LineNumber);
        Assert.Equal(5, warning.ColumnNumber);
        Assert.Equal("'.fill' directive with size greater than 8 has been truncated to 8 (in a macro invoked here)", warning.Message);
    }

    /// <summary>
    /// llvm-mc's own error without a place (a missing input file, a bad option) is an error at
    /// the source being assembled.
    /// </summary>
    [Fact]
    public void It_logs_llvm_mcs_own_error_at_the_source()
    {
        bool result = Run([], @"K:\toolchain\tools\llvm-mc.exe: error: missing.s: no such file or directory");

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("w.s", error.File);
        Assert.Equal("missing.s: no such file or directory", error.Message);
    }

    /// <summary>
    /// report_fatal_error's line (the wasm object writer's crash) is an error at the source; the
    /// stack dump after it is left to the low-importance log, not logged again.
    /// </summary>
    [Fact]
    public void It_logs_a_fatal_error_and_leaves_its_stack_dump()
    {
        bool result = Run([],
            "LLVM ERROR: data symbols must have a size set with .size: buf",
            "PLEASE submit a bug report to https://github.com/llvm/llvm-project/issues/ and include the crash backtrace.",
            "Stack dump:",
            "0.\tProgram arguments: llvm-mc --triple=wasm32");

        Assert.False(result);
        BuildErrorEventArgs error = Assert.Single(_engine.Errors);
        Assert.Equal("w.s", error.File);
        Assert.Equal("data symbols must have a size set with .size: buf", error.Message);
        Assert.Empty(_engine.Warnings);
        Assert.DoesNotContain(_engine.Messages, m => (m.Message ?? "").Contains("Stack dump", StringComparison.Ordinal));
    }

    /// <summary>
    /// Output before any message is nobody's: logged as it is at normal importance, so nothing
    /// unexpected is lost.
    /// </summary>
    [Fact]
    public void It_keeps_unexpected_output_visible()
    {
        Run([], "something llvm-mc printed first");

        BuildMessageEventArgs message = Assert.Single(_engine.Messages);
        Assert.Equal("something llvm-mc printed first", message.Message);
        Assert.Equal(MessageImportance.Normal, message.Importance);
    }

    /// <summary>
    /// The warning properties, as NASM's switches act (measured with NASM 3.02): NoWarn wins over
    /// everything (a low-importance message, no warning); WarningsNotAsErrors keeps a warning one
    /// under TreatWarningsAsErrors and WarningsAsErrors; either of those makes it an error, and
    /// the task fails then, so the targets delete the object.
    /// </summary>
    /// <param name="treat">TreatWarningsAsErrors.</param>
    /// <param name="noWarn">NoWarn's entries.</param>
    /// <param name="asErrors">WarningsAsErrors' entries.</param>
    /// <param name="notAsErrors">WarningsNotAsErrors' entries.</param>
    /// <param name="expected">warning, error, or none.</param>
    [Theory]
    [InlineData(false, "", "", "", "warning")]
    [InlineData(true, "", "", "", "error")]
    [InlineData(false, "mc-fill-size-truncated", "", "", "none")]
    [InlineData(true, "mc-fill-size-truncated", "", "", "none")]
    [InlineData(false, "mc-fill-size-truncated", "mc-fill-size-truncated", "", "none")]
    [InlineData(false, "", "mc-fill-size-truncated", "", "error")]
    [InlineData(false, "", "mc-fill-size-truncated", "mc-fill-size-truncated", "warning")]
    [InlineData(true, "", "", "mc-fill-size-truncated", "warning")]
    [InlineData(true, "", "", "llvm-mc", "error")]
    [InlineData(false, "CS1591, MC-FILL-SIZE-TRUNCATED", "", "", "none")]
    public void It_applies_the_warning_properties_as_nasm_does(bool treat, string noWarn, string asErrors, string notAsErrors, string expected)
    {
        var task = new AsmLogLlvmMcMessages
        {
            BuildEngine = _engine,
            SourceFile = "w.s",
            Output = Lines("w.s:7:14: warning: '.fill' directive with size greater than 8 has been truncated to 8", "    .fill 1, 9, 0", "             ^"),
            TreatWarningsAsErrors = treat,
            NoWarn = Entries(noWarn),
            WarningsAsErrors = Entries(asErrors),
            WarningsNotAsErrors = Entries(notAsErrors),
        };

        bool result = task.Execute();

        Assert.Equal(expected == "error" ? 1 : 0, _engine.Errors.Count);
        Assert.Equal(expected == "warning" ? 1 : 0, _engine.Warnings.Count);
        Assert.Equal(expected != "error", result);
        // What the assemble step deletes the object by.
        Assert.Equal(expected == "error", task.LoggedErrors);
        if (expected == "error")
        {
            Assert.Equal("mc-fill-size-truncated", _engine.Errors[0].Code);
        }

        if (expected == "none")
        {
            // Kept in a detailed log, with its code and the reason.
            Assert.Contains(_engine.Messages, m => m.Importance == MessageImportance.Low
                && (m.Message ?? "").Contains("warning mc-fill-size-truncated:", StringComparison.Ordinal)
                && (m.Message ?? "").EndsWith("(not reported: NoWarn)", StringComparison.Ordinal));
        }
    }

    /// <summary>A message's text goes in as a format argument: braces llvm-mc quotes from the source are not a format.</summary>
    [Fact]
    public void It_logs_braces_in_the_text_as_they_are()
    {
        Run([], "w.s:1:1: warning: '{0}' and '{x}' quoted from the source", "    .x", "    ^");

        Assert.Equal("'{0}' and '{x}' quoted from the source", Assert.Single(_engine.Warnings).Message);
    }

    /// <summary>No lines (llvm-mc said nothing): nothing logged, success.</summary>
    [Fact]
    public void It_logs_nothing_for_no_output()
    {
        Assert.True(Run([]));
        Assert.Empty(_engine.Errors);
        Assert.Empty(_engine.Warnings);
        Assert.Empty(_engine.Messages);
    }

    /// <summary>Runs the task on lines, with no warning property set.</summary>
    /// <param name="noWarn">NoWarn's entries.</param>
    /// <param name="lines">llvm-mc's lines, in order.</param>
    /// <returns>The task's result.</returns>
    private bool Run(string[] noWarn, params string[] lines) =>
        new AsmLogLlvmMcMessages { BuildEngine = _engine, SourceFile = "w.s", Output = Lines(lines), NoWarn = noWarn }.Execute();

    /// <summary>Lines as the assemble step hands them over: one item per line, as Exec's ConsoleOutput.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The items.</returns>
    private static ITaskItem[] Lines(params string[] lines) => lines.Select(line => (ITaskItem)new TaskItem(line)).ToArray();

    /// <summary>A property's entries as MSBuild hands a string[] parameter over: split on ";", empty for "".</summary>
    /// <param name="value">The property's value.</param>
    /// <returns>The entries.</returns>
    private static string[] Entries(string value) => value.Split(';', StringSplitOptions.RemoveEmptyEntries);
}
