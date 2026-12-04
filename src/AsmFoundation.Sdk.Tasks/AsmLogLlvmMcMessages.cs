using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace AsmFoundation.Sdk.Tasks;

/// <summary>
/// Logs llvm-mc's messages for one GNU-syntax source (ARM64, WebAssembly, any <c>.s</c>) as
/// MSBuild errors and warnings with stable codes, and applies .NET's warning properties to its
/// warnings, as NASM's switches do to NASM's: the lines llvm-mc printed, which the assemble
/// step captures (Exec's ConsoleOutput) instead of letting MSBuild read them.
/// </summary>
/// <remarks>
/// <para>
/// Why: llvm-mc's warnings have no names. Read by Exec's canonical error format, MSBuild 18 gave
/// each one a code it made up anew in every build ("G" and eight hex digits; six builds of one
/// warning, six codes, measured 2026-11-28 with SDKs 10.0.101 and 11.0.100), so neither
/// <c>-nowarn:</c>, <c>NoWarn</c> nor <c>-warnaserror:</c> could name one, and the .NET warning
/// properties never reached llvm-mc, which has no per-warning switches. Item 4 of the owner's
/// list of 2026-11-28: each warning llvm-mc is known to give gets a name of its own, the rest the
/// code <c>llvm-mc</c>.
/// </para>
/// <para>
/// What llvm-mc 23.1.5 prints (measured), and what each becomes:
/// <list type="bullet">
/// <item><c>file:line:col: warning: text</c>, then the source line and a caret line: a warning at
/// that place, its code from <see cref="KnownWarnings"/> (a <c>.warning</c> directive's own text is
/// <c>mc-user</c>, told by the source line), else <c>llvm-mc</c>.</item>
/// <item><c>file:line:col: error: text</c>: an error with the code <c>llvm-mc</c>, which no
/// switch can turn off (an error), but which is the same in every build.</item>
/// <item><c>&lt;instantiation&gt;:line:col: ...</c>, followed by
/// <c>file:line:col: note: while in macro instantiation</c>: inside a macro, whose expanded text
/// has no file. The message moves to the first note with a real place (where the source invokes
/// the macro), and says that it came from a macro. Other notes are added to their message in
/// parentheses, as AsmLogNasmMessages adds NASM's macro context.</item>
/// <item><c>&lt;path&gt;llvm-mc(.exe): error: text</c> (no place: a missing input file, a bad
/// option) and <c>LLVM ERROR: text</c> (report_fatal_error: the wasm object writer's crashes,
/// see ASM0019 in the targets): an error at the source being assembled.</item>
/// </list>
/// The lines after a message (its source and caret, a crash's stack dump) belong to it and are
/// not logged here: the assemble step logs every line at low importance, so a detailed log has
/// them all. A line before any message is logged as it is, at normal importance, so nothing
/// unexpected is lost.
/// </para>
/// <para>
/// The warning properties, applied as NASM's switches act (measured with NASM 3.02):
/// <c>NoWarn</c> wins over everything (the warning is logged as a low-importance message);
/// otherwise <c>WarningsNotAsErrors</c> keeps it a warning; otherwise
/// <c>TreatWarningsAsErrors</c> or <c>WarningsAsErrors</c> makes it an error. Here, not by
/// MSBuild's own mapping of these properties (MSBuildWarningsAsMessages and the others, which
/// would also act on the logged warning): an error must make this task fail, so that the
/// assemble step deletes the object llvm-mc wrote; a build that only turned the logged warning
/// into an error would leave an up-to-date object behind, and the next build would skip the
/// source and pass. The command line's <c>-nowarn:</c> and <c>-warnaserror:</c> still act on
/// what this task logs, as they do on NASM's.
/// </para>
/// <para>
/// The task logs and returns: whether llvm-mc failed is the caller's question (its exit code,
/// ASM0007). Returns false when it logged an error (llvm-mc's own, or a warning made one), as
/// MSBuild expects of a task.
/// </para>
/// </remarks>
public sealed class AsmLogLlvmMcMessages : Task
{
    /// <summary>The lines llvm-mc printed, in order (the assemble step's ConsoleOutput); none when it said nothing.</summary>
    public ITaskItem[] Output { get; set; } = [];

    /// <summary>
    /// The project's source, where a message without a place belongs (llvm-mc's own
    /// "llvm-mc: error:" lines, and a wasm writer crash's "LLVM ERROR").
    /// </summary>
    /// <remarks>
    /// The targets pass the source's full path, not the file llvm-mc was given: with
    /// ImplicitUsings, WebAssembly or STRUCT lines that is a generated wrapper in obj/, and a
    /// message at it would send the user to a file they never wrote (0.5.0's first builds did:
    /// "obj/.../asm/implicit/sum.wasm.s : error llvm-mc: ... absolute addressing not
    /// supported!"). Located messages need no help: the wrapper's line marker carries the
    /// source's full path, which llvm-mc reports them at.
    /// </remarks>
    [Required]
    public string SourceFile { get; set; } = "";

    /// <summary>The project's TreatWarningsAsErrors: every warning not in <see cref="WarningsNotAsErrors"/> is an error.</summary>
    public bool TreatWarningsAsErrors { get; set; }

    /// <summary>
    /// NoWarn's codes, whose warnings are not reported: the targets pass the entries shaped like
    /// a warning name, the list NASM gets (entries are also split on "," here, and any case
    /// matches, as MSBuild matches codes).
    /// </summary>
    public string[] NoWarn { get; set; } = [];

    /// <summary>WarningsAsErrors' codes, whose warnings are errors (passed and read as <see cref="NoWarn"/>).</summary>
    public string[] WarningsAsErrors { get; set; } = [];

    /// <summary>WarningsNotAsErrors' codes, whose warnings stay warnings under TreatWarningsAsErrors and WarningsAsErrors (passed and read as <see cref="NoWarn"/>).</summary>
    public string[] WarningsNotAsErrors { get; set; } = [];

    /// <summary>
    /// Whether this run logged an error (llvm-mc's own, or a warning the properties made one):
    /// then the assemble step deletes the object llvm-mc may have written. An output, not only the
    /// task's result, because a target cannot read MSBuildLastTaskResult under a condition on the
    /// source's metadata (MSB4191, measured), and MSBuild gathers outputs whether the task
    /// returned true or false.
    /// </summary>
    [Output]
    public bool LoggedErrors { get; private set; }

    /// <summary>The code of every llvm-mc message no entry of <see cref="KnownWarnings"/> names, and of its errors.</summary>
    public const string FallbackCode = "llvm-mc";

    /// <summary>The code of a <c>.warning</c> directive's own warning (NASM's <c>%warning</c> is its <c>user</c>).</summary>
    public const string UserWarningCode = "mc-user";

    /// <summary>
    /// The warnings llvm-mc 23.1.5 gives, each measured with the bundled llvm-mc, and their
    /// names: the text, whole, and the code. Lower case with hyphens, as NASM's names are, so the
    /// same NoWarn entry passes the SDK's NASM filter harmlessly (NASM ignores a name it does not
    /// know, measured), and prefixed <c>mc-</c>, so no name means a NASM warning too. A text this
    /// table does not hold gets <see cref="FallbackCode"/>: a new llvm-mc that words a warning
    /// differently still has a stable code.
    /// </summary>
    internal static readonly IReadOnlyList<(string Text, string Code)> KnownWarnings =
    [
        ("'.fill' directive with size greater than 8 has been truncated to 8", "mc-fill-size-truncated"),
        ("'.fill' directive pattern has been truncated to 32-bits", "mc-fill-pattern-truncated"),
        ("'.fill' directive with negative repeat count has no effect", "mc-fill-negative-count"),
        ("'.fill' directive with negative size has no effect", "mc-fill-negative-size"),
        ("macro defined with named parameters which are not used in macro body, possible positional parameter found in body which will have no effect", "mc-macro-positional"),
        (".warning directive invoked in source file", UserWarningCode),
    ];

    /// <summary>A message with its place: <c>file:line:col: category: text</c> (a drive letter's colon stays in the file).</summary>
    private static readonly Regex Located = new(@"^(?<file>.+?):(?<line>\d+):(?<column>\d+): (?<category>error|warning|note|remark): (?<text>.*)$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A message of llvm-mc itself, without a place: <c>&lt;path&gt;llvm-mc.exe: error: text</c>.
    /// Anchored on the program's name, so that a source line that happens to read
    /// <c>x: error: y</c> (a context line) is never taken for one.
    /// </summary>
    private static readonly Regex Unlocated = new(@"^(?<origin>.*llvm-mc(?:\.exe)?): (?<category>error|warning): (?<text>.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>report_fatal_error's line: <c>LLVM ERROR: text</c>.</summary>
    private static readonly Regex Fatal = new(@"^LLVM ERROR: (?<text>.*)$", RegexOptions.CultureInvariant);

    /// <summary>The file llvm-mc gives the text a macro expands to.</summary>
    private const string Instantiation = "<instantiation>";

    /// <summary>Reads llvm-mc's lines and logs what they say.</summary>
    /// <returns>False when an error was logged, true otherwise.</returns>
    public override bool Execute()
    {
        var noWarn = Codes(NoWarn);
        var asErrors = Codes(WarningsAsErrors);
        var notAsErrors = Codes(WarningsNotAsErrors);
        foreach (McMessage message in Parse(Output))
        {
            Report(message, noWarn, asErrors, notAsErrors);
        }

        LoggedErrors = Log.HasLoggedErrors;
        return !LoggedErrors;
    }

    /// <summary>One message to log.</summary>
    /// <param name="File">The file it is about; empty for plain output.</param>
    /// <param name="Line">Its line; 0 for none.</param>
    /// <param name="Column">Its column; 0 for none.</param>
    /// <param name="Category">warning, error, remark, or "" for plain output.</param>
    /// <param name="Text">What llvm-mc said, with any note added: what is logged.</param>
    /// <param name="SourceLine">The source line llvm-mc printed under it, trimmed; empty when none.</param>
    /// <param name="RawText">What llvm-mc said, as it said it: what the code is looked up by (a note added to <paramref name="Text"/> must not hide a known warning).</param>
    private sealed record McMessage(string File, int Line, int Column, string Category, string Text, string SourceLine, string RawText);

    /// <summary>
    /// Turns llvm-mc's lines into messages: a message line starts one, a note joins the message
    /// before it, the first line after a message is its source line, and the rest belong to it.
    /// </summary>
    /// <param name="lines">The lines, as items (their item spec is the line).</param>
    /// <returns>The messages, in llvm-mc's order.</returns>
    private List<McMessage> Parse(IEnumerable<ITaskItem> lines)
    {
        var messages = new List<McMessage>();
        // Whether the next line is the source line of the last message (true right after it),
        // and whether lines now belong to a message at all (false before the first one).
        bool expectSourceLine = false;
        bool inMessage = false;
        foreach (ITaskItem item in lines)
        {
            string line = item.ItemSpec.TrimEnd('\r');
            if (line.Trim().Length == 0)
            {
                continue;
            }

            Match located = Located.Match(line);
            if (located.Success)
            {
                string file = located.Groups["file"].Value;
                int lineNumber = int.Parse(located.Groups["line"].Value, CultureInfo.InvariantCulture);
                int column = int.Parse(located.Groups["column"].Value, CultureInfo.InvariantCulture);
                string category = located.Groups["category"].Value;
                string text = located.Groups["text"].Value;
                if (category == "note" && messages.Count != 0)
                {
                    messages[messages.Count - 1] = WithNote(messages[messages.Count - 1], file, lineNumber, column, text);
                    // The note's own source and caret lines follow; they are not the message's.
                    expectSourceLine = false;
                    inMessage = true;
                    continue;
                }

                messages.Add(new McMessage(file, lineNumber, column, category == "note" ? "remark" : category, text, "", text));
                expectSourceLine = true;
                inMessage = true;
                continue;
            }

            Match unlocated = Unlocated.Match(line);
            Match fatal = unlocated.Success ? Match.Empty : Fatal.Match(line);
            if (unlocated.Success || fatal.Success)
            {
                // No place of its own: it belongs to the source being assembled.
                string category = unlocated.Success ? unlocated.Groups["category"].Value.ToLowerInvariant() : "error";
                string text = (unlocated.Success ? unlocated : fatal).Groups["text"].Value;
                messages.Add(new McMessage(SourceFile, 0, 0, category, text, "", text));
                expectSourceLine = false;
                inMessage = true;
                continue;
            }

            if (expectSourceLine)
            {
                // The source line under a message: what a .warning directive is told by.
                McMessage last = messages[messages.Count - 1];
                messages[messages.Count - 1] = last with { SourceLine = line.Trim() };
                expectSourceLine = false;
                continue;
            }

            if (!inMessage)
            {
                // Before any message: output nobody expected, kept visible.
                messages.Add(new McMessage("", 0, 0, "", line, "", line));
            }

            // Otherwise a caret line, a note's source, or a crash's stack dump: the low-importance
            // log of the assemble step has it.
        }

        return messages;
    }

    /// <summary>A message with a note of llvm-mc's joined to it.</summary>
    /// <param name="message">The message before the note.</param>
    /// <param name="file">The note's file.</param>
    /// <param name="line">The note's line.</param>
    /// <param name="column">The note's column.</param>
    /// <param name="text">The note's text.</param>
    /// <returns>
    /// The message moved to the note's place when it sat in a macro's expansion and the note has
    /// a real place (the macro's invocation), with "in a macro" said; otherwise the message with
    /// the note in parentheses.
    /// </returns>
    private static McMessage WithNote(McMessage message, string file, int line, int column, string text)
    {
        if (message.File == Instantiation && file != Instantiation)
        {
            return message with { File = file, Line = line, Column = column, Text = $"{message.Text} (in a macro invoked here)" };
        }

        if (file == Instantiation)
        {
            // A macro invoked inside another macro's expansion: the outer invocation's note,
            // which has a real place, comes next.
            return message;
        }

        return message with { Text = $"{message.Text} ({file}({line},{column}): {text})" };
    }

    /// <summary>A warning's code: its name in <see cref="KnownWarnings"/>, a .warning directive's, or the fallback.</summary>
    /// <param name="text">The warning's text as llvm-mc wrote it (compared whole and with case: llvm-mc's wording is fixed per version).</param>
    /// <param name="sourceLine">The source line llvm-mc printed under it, trimmed; empty when none.</param>
    /// <returns>The code, never empty.</returns>
    internal static string WarningCode(string text, string sourceLine)
    {
        // A .warning directive's own text is the user's, so the directive is told by its line.
        if (sourceLine.StartsWith(".warning", StringComparison.OrdinalIgnoreCase))
        {
            return UserWarningCode;
        }

        foreach ((string known, string code) in KnownWarnings)
        {
            if (string.Equals(text, known, StringComparison.Ordinal))
            {
                return code;
            }
        }

        return FallbackCode;
    }

    /// <summary>Logs one message as an MSBuild error, warning or plain message, the warning properties applied.</summary>
    /// <param name="message">The message.</param>
    /// <param name="noWarn">The NoWarn codes.</param>
    /// <param name="asErrors">The WarningsAsErrors codes.</param>
    /// <param name="notAsErrors">The WarningsNotAsErrors codes.</param>
    /// <remarks>
    /// The text goes in as a format argument, never as the format: llvm-mc quotes source text,
    /// which may hold braces.
    /// </remarks>
    private void Report(McMessage message, HashSet<string> noWarn, HashSet<string> asErrors, HashSet<string> notAsErrors)
    {
        switch (message.Category)
        {
            case "warning":
                string code = WarningCode(message.RawText, message.SourceLine);
                if (noWarn.Contains(code))
                {
                    Log.LogMessage(MessageImportance.Low, "{0}({1},{2}): warning {3}: {4} (not reported: NoWarn)", message.File, message.Line, message.Column, code, message.Text);
                }
                else if ((TreatWarningsAsErrors || asErrors.Contains(code)) && !notAsErrors.Contains(code))
                {
                    Log.LogError(null, code, null, message.File, message.Line, message.Column, 0, 0, "{0}", message.Text);
                }
                else
                {
                    Log.LogWarning(null, code, null, message.File, message.Line, message.Column, 0, 0, "{0}", message.Text);
                }

                break;
            case "error":
                Log.LogError(null, FallbackCode, null, message.File, message.Line, message.Column, 0, 0, "{0}", message.Text);
                break;
            case "remark":
                Log.LogMessage(null, FallbackCode, null, message.File, message.Line, message.Column, 0, 0, MessageImportance.Normal, "{0}", message.Text);
                break;
            default:
                Log.LogMessage(MessageImportance.Normal, "{0}", message.Text);
                break;
        }
    }

    /// <summary>
    /// The codes of a warning property: its entries split on ";" (MSBuild's split) and on ","
    /// (which a NoWarn written for the C# compiler may hold), trimmed, compared without case as
    /// MSBuild compares warning codes.
    /// </summary>
    /// <param name="entries">The property's entries.</param>
    /// <returns>The codes.</returns>
    private static HashSet<string> Codes(string[] entries)
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string entry in entries ?? [])
        {
            foreach (string code in entry.Split([';', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                if (code.Trim().Length != 0)
                {
                    codes.Add(code.Trim());
                }
            }
        }

        return codes;
    }
}
