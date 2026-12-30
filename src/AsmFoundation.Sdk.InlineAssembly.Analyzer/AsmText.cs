using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>A string of assembly in C#: a block, <c>asm = """ ... """;</c>, or a value, <c>asm["..."]</c>.</summary>
/// <remarks>
/// It reads the file's own characters instead of the string's value, so a place in the assembly is a place in the
/// file and nothing has to be mapped back. The editor's parts and the build step share it: what is coloured as a C#
/// variable is what the machine code gets.
/// <para>
/// A translation for another system is a text of the same kind, with lines that the translator has written, see <see cref="Translated"/>.
/// All questions about it are answered in the same way, so nothing that follows has to know the difference.
/// </para>
/// </remarks>
public sealed class AsmText
{
    /// <summary>x64 registers.</summary>
    private static readonly Regex s_x64Register = new(@"^([er]?(ax|bx|cx|dx|si|di|bp|sp)|[abcd][lh]|(si|di|bp|sp)l|r([89]|[12]\d|3[01])[dwb]?|[xyz]mm([12]?\d|3[01])|t?mm[0-7]|k[0-7]|[cdefgs]s|[cd]r\d|st\d?)$", RegexOptions.IgnoreCase);
    /// <summary>x64: the names of the second byte of a register, which only the four oldest ones have.</summary>
    private static readonly Regex s_second = new("^[abcd]h$", RegexOptions.IgnoreCase);
    /// <summary>x64's sizes and the words that shape an address or a jump.</summary>
    private static readonly Regex s_x64Word = new("^(byte|word|dword|qword|[toyz]word|ptr|rel|abs|short|near|far|strict|nosplit|\\$\\$?)$", RegexOptions.IgnoreCase);
    /// <summary>ARM64 registers, with their lanes, and the system registers.</summary>
    private static readonly Regex s_arm64Register = new(@"^([wxbhsdqvz]([12]?\d|3[01])(\.\d*[bhsdq])?|p\d+(\.[bhsd]|/[mz])?|[wx]zr|w?sp|lr|fp|\w+_el\d|nzcv|fp[cs]r)$", RegexOptions.IgnoreCase);
    /// <summary>ARM64's conditions. They mean one only in the last operand of certain instructions; anywhere else such a word is a name.</summary>
    private static readonly Regex s_arm64Condition = new("^(eq|ne|cs|hs|cc|lo|mi|pl|vs|vc|hi|ls|ge|lt|gt|le|al)$", RegexOptions.IgnoreCase);
    /// <summary>ARM64's shifts and hints.</summary>
    private static readonly Regex s_arm64Word = new("^(ls[lr]|asr|ror|msl|[su]xt[bhwx]|lo12|(i|n|o)?sh(ld|st)?|sy|ld|st|p(ld|st)l[123](keep|strm)|\\.)$", RegexOptions.IgnoreCase);
    /// <summary>ARM64's shifts, which are never a C# name: a number or the end of the address follows them.</summary>
    private static readonly Regex s_arm64Shift = new("^(ls[lr]|asr|ror|msl|[su]xt[bhwx])$", RegexOptions.IgnoreCase);
    /// <summary>Names of data and layout that stand where an instruction would.</summary>
    private static readonly HashSet<string> s_directives = ["db", "dw", "dd", "dq", "dt", "do", "align", "times", "equ", ".word", ".hword", ".float", ".double", ".quad", ".byte", ".align", ".p2align", ".ascii", ".asciz", ".zero", ".space"];
    /// <summary>Matches a label at the start of a line, with its colon.</summary>
    private static readonly Regex s_label = new(@"^\s*([.\w$]+)\s*:");
    /// <summary>Data under a name without a colon, which NASM accepts: "table dq 1, 2".</summary>
    private static readonly Regex s_data = new(@"^\s*([.\w$]+)\s+(d[bwdqto]|times|equ)\b", RegexOptions.IgnoreCase);
    /// <summary>A word that the assembler puts together while it unfolds a macro: %1, %%again, xmm%1, r%{1}d; \n, v\n\().4s, again\@.</summary>
    private const string Pieced = "(?:" + Chunk + @"(?:\s*%\+(?!\d)\s*" + Chunk + @")+|(?>(?:[\w.$]*" + Piece + @")+)[\w.$]*)";
    /// <summary>One thing that the assembler replaces: a parameter, a name that every use of a macro gets anew, a number that it counts itself.</summary>
    private const string Piece = @"(?:%(?:%|\$+)?[\w.?]+|%[+\-*]\d+|%\{[^}\r\n]*\}|%\[[^\]\r\n]*\]|\\(?:[\w$]+|@|\(\)))";
    /// <summary>What can stand beside NASM's "%+", which joins two words: "r %+ i %+ d". The d there is a letter, even where C# has a variable d.</summary>
    private const string Chunk = @"(?>(?:[\w.$]+|" + Piece + ")+)";
    /// <summary>A line in the assembler's own language: a definition, a condition, a loop, the ends of a macro. GNU's may begin with the new name.</summary>
    private static readonly Regex s_x64Command = new(@"^\s*(?<word>%[A-Za-z]\w*)"),
        s_arm64Command = new(@"^\s*(?:(?<name>[\w$.]+)\s*(?<word>\.req\b|=(?!=))|(?<word>\.(?:macro|endm|endmacro|purgem|equiv?|set|if\w*|else\w*|endif|rept|irpc?|endr|unreq)\b))", RegexOptions.IgnoreCase);
    /// <summary>The commands that give something a name, with that name and, for NASM's macros, their number of parameters.</summary>
    private static readonly Regex s_define = new(@"^\s*(?:(?<how>%i?(?:x?define|assign|defstr|deftok|r?macro)|%(?:strlen|substr|strcat)|\.equiv?|\.set|\.macro)\s+(?<name>[\w$.@?~#]+)[\s,]*(?<count>[\d\-*+]*)|(?<name>[\w$.]+)\s*(?<how>\.req\b|=(?!=)))", RegexOptions.IgnoreCase);
    /// <summary>Signs of the assembler's own language in the middle of a line. A remainder ("8 % 3") has a space behind its sign.</summary>
    private static readonly Regex s_x64Pieces = new(@"%[\w{%$+\[?!*]"), s_arm64Pieces = new(@"\\");
    /// <summary>The beginning of a register whose number only the assembler knows: "xmm%1", "r %+ i", "v\n".</summary>
    private static readonly Regex s_x64Half = new(@"(?<![\w.$%])([xyz]mm|r)(?=%[\w{\[]|\s*%\+)", RegexOptions.IgnoreCase), s_arm64Half = new(@"(?<![\w.$\\])([wxbhsdqv])(?=\\)", RegexOptions.IgnoreCase);
    /// <summary>A macro's own label, which every use of the macro gets anew.</summary>
    private static readonly Regex s_macroLabel = new(@"^\s*(" + Pieced + @")\s*:");
    /// <summary>x64's words in front of an instruction.</summary>
    private static readonly Regex s_prefix = new("^(rep|repn?[ez]|lock|xacquire|xrelease|bnd|notrack|[ao](16|32|64))$", RegexOptions.IgnoreCase);
    /// <summary>x64's wish for an encoding, in braces in front of an instruction: {evex} vaddps ...</summary>
    private static readonly Regex s_encoding = new(@"\G\s*(\{)(vex[23]?|evex|rex2?|nf|zu|disp(?:8|32)|load|store)(\})", RegexOptions.IgnoreCase);
    /// <summary>A name in an instruction's place.</summary>
    private static readonly Regex s_verb = new(@"[A-Za-z_.][\w.]*");
    /// <summary>One word, number, text in quotes, hole or sign behind the instruction.</summary>
    private static readonly Regex s_part = new(Hole + @"|'[^']*'|""[^""]*""|`(?:\\.|[^`\\])*`|" + Pieced + @"|\d[\w.]*|[A-Za-z_.$][\w.$]*(/[mzMZ])?|\S");
    /// <summary>A backslash in "..." or $"..." with everything that belongs to it.</summary>
    private static readonly Regex s_escape = new(@"\G\\(?:u[0-9A-Fa-f]{4}|U[0-9A-Fa-f]{8}|x[0-9A-Fa-f]{1,4}|.)", RegexOptions.Singleline);
    /// <summary>The instructions of both CPUs, as the bundled assemblers list them, without those that only 32-bit code can have.</summary>
    private static readonly HashSet<string> s_x64 = Names("x64"), s_arm64 = Names("arm64");
    /// <summary>The instructions of x64 that have a translation for ARM64, all of them or with some operands: a plus in x64.txt, which a test compares with the translator.</summary>
    private static readonly HashSet<string> s_translated = Names("x64", "+");
    /// <summary>The mask of a hole, see <see cref="AsmLine.Hole"/>.</summary>
    private const string Hole = "\u0001";

    /// <summary>Answers what a name means in the C# around the text.</summary>
    private readonly SemanticModel _model;
    /// <summary>The lines of assembly.</summary>
    private readonly IReadOnlyList<AsmLine> _lines;
    /// <summary>The words of each line. Many questions are about one line, and a text may have thousands.</summary>
    private readonly List<AsmWord>[] _words;
    /// <summary>For each line whether it belongs to a macro, and whether it uses the assembler's own language at all.</summary>
    private readonly bool[] _macro, _own;
    /// <summary>The names that the text makes up for the assembler. What stands behind them is not looked up, so the worst is assumed.</summary>
    private readonly HashSet<string> _defined;
    /// <summary>The names of the C# values whose register some instruction writes.</summary>
    private readonly HashSet<string> _changed;
    /// <summary>The words that were looked up as C# names, with what they are; null for a word that is none.</summary>
    private readonly Dictionary<string, AsmOperand?> _names = [];

    /// <summary>The string that holds the assembly.</summary>
    public ExpressionSyntax Value { get; }
    /// <summary>The word that the text is given to. For a translation the word that the same text would stand under if somebody had written it.</summary>
    public AsmTarget Target { get; }
    /// <summary>True for x64, false for ARM64.</summary>
    public bool X64 => Target != AsmTarget.Arm64;
    /// <summary>The system whose calling convention the text follows. x64 is written as on Linux, unless it is for Windows alone.</summary>
    public AsmSystem System => Target switch { AsmTarget.Arm64 => AsmSystem.Arm64, AsmTarget.WindowsX64 => AsmSystem.Windows, _ => AsmSystem.SystemV };
    /// <summary>The text that this one was translated from; null for one that stands in the file.</summary>
    public AsmText? Original { get; }
    /// <summary>True for a block, false for a value in the middle of an expression.</summary>
    public bool Block { get; }
    /// <summary>True for a text without holes, which names C#'s variables directly.</summary>
    public bool Plain => Value is LiteralExpressionSyntax;
    /// <summary>Whether a word may be a C# variable by its name alone. In a translation the translator marks the values like holes: a register that it has chosen may be called like a variable.</summary>
    private bool ByName => Plain && Original is null;
    /// <summary>The assignment that a block is; null for a value, and for a block that is a part of an expression, where the build step has no place for it.</summary>
    /// <remarks>
    /// It is a statement, or all of a method, a setter or a lambda: <c>void Pause() => asm = "pause";</c>. A lambda whose value somebody wants
    /// is no such place, and C# may want it without a word: Task.Run(() => asm = "...") takes the lambda for one with a result.
    /// </remarks>
    public AssignmentExpressionSyntax? Assignment => Block && Value.Parent is AssignmentExpressionSyntax set && (set.Parent is ExpressionStatementSyntax
        || (set.Parent is ArrowExpressionClauseSyntax or LambdaExpressionSyntax && Home is { } home && (home.ReturnsVoid || (home.IsAsync && home.ReturnType is INamedTypeSymbol { IsGenericType: false })))) ? set : null;
    /// <summary>The method, property, lambda or program that the text stands in: ret returns from it.</summary>
    public IMethodSymbol? Home { get; }
    /// <summary>The C# values that the text uses, in the order in which they were declared; for a text with holes in the holes' order.</summary>
    public IReadOnlyList<AsmOperand> Operands { get; }
    /// <summary>The words of the text, in the file's order.</summary>
    public IReadOnlyList<AsmWord> Words { get; }
    /// <summary>The names by which the text's labels can be used. NASM's with a dot have two: ".done", and from everywhere in the text "first.done".</summary>
    public IReadOnlyCollection<string> Labels { get; }
    /// <summary>What the text does to the stack, which is the C# function's own while it runs.</summary>
    public AsmStack Stack { get; }
    /// <summary>What happens when the text has run.</summary>
    public AsmFlow Flow { get; }

    /// <summary>Reads the assembly in a string, when it holds any.</summary>
    /// <param name="value">Any string of the file.</param>
    /// <param name="model">Decides whether the property or the method is ours, and gives the values' types.</param>
    /// <param name="cancellation">Roslyn's wish to stop.</param>
    /// <returns>The text, or null for a string that has nothing to do with assembly, and for anything that is no string: what a constant or a method holds, nobody knows here.</returns>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    public static AsmText? Read(ExpressionSyntax value, SemanticModel model, CancellationToken cancellation = default)
    {
        // The spelling is asked first: it is cheap, and nearly every string of a file ends here.
        (ExpressionSyntax? place, bool block) = value.Parent switch
        {
            AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } set when set.Right == value => (set.Left, true),
            ArgumentSyntax { Parent: BracketedArgumentListSyntax { Arguments.Count: 1, Parent: ElementAccessExpressionSyntax access } } => (access.Expression, false),
            _ => ((ExpressionSyntax?)null, false),
        };
        if (place is null || !IsText(value) || AsmSpelling.Target(place) is not { } target) return null;
        SymbolInfo info = model.GetSymbolInfo(place, cancellation);
        // While something is being typed the name may not fit yet; the candidate is still the one that is meant.
        if (!AsmSpelling.Ours(info.Symbol ?? info.CandidateSymbols.FirstOrDefault())) return null;
        InterpolationSyntax[] holes = value is InterpolatedStringExpressionSyntax text ? [.. text.Contents.OfType<InterpolationSyntax>()] : [];
        return new AsmText(value, target, block, null, Split(value, holes, target != AsmTarget.Arm64), model, cancellation);
    }

    /// <summary>Whether an expression is a string that is written out, so that its characters are there to be read.</summary>
    /// <param name="value">Any expression.</param><returns>True for a string with or without holes.</returns>
    public static bool IsText(ExpressionSyntax value) => value is InterpolatedStringExpressionSyntax or LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression };

    /// <summary>A text for another system, made from this one.</summary>
    /// <param name="target">The word that the lines would stand under: the one for exactly that system.</param>
    /// <param name="lines">The translator's lines. They may name the same C# values as this text, and no others.</param>
    /// <returns>A text that stands in the same place in C# and has the same values.</returns>
    /// <exception cref="OperationCanceledException">Never: a translation is not interrupted.</exception>
    internal AsmText Translated(AsmTarget target, IReadOnlyList<AsmLine> lines) => new(Value, target, Block, this, lines, _model, default);

    /// <summary>Reads lines that are known to be assembly.</summary>
    /// <param name="value">The string in C#.</param><param name="target">The word that it is given to.</param><param name="block">Whether it is a block.</param>
    /// <param name="original">The text that the lines were translated from; null when they stand in the file.</param><param name="lines">The lines.</param>
    /// <param name="model">The file's meaning.</param><param name="cancellation">Roslyn's wish to stop.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private AsmText(ExpressionSyntax value, AsmTarget target, bool block, AsmText? original, IReadOnlyList<AsmLine> lines, SemanticModel model, CancellationToken cancellation)
    {
        Value = value;
        Target = target;
        Block = block;
        Original = original;
        _model = model;
        _lines = lines;
        bool x64 = X64;
        Home = model.GetEnclosingSymbol(value.SpanStart, cancellation) as IMethodSymbol;
        Labels = new HashSet<string>(LabelNames());
        _macro = Macros();
        _own = [.. _lines.Select((_, i) => Command(i).Success || (x64 ? s_x64Pieces : s_arm64Pieces).IsMatch(Code(i)))];
        Match[] defines = [.. _lines.Select(l => s_define.Match(l.Text)).Where(m => m.Success)];
        // NASM tells upper and lower case apart unless the command begins with an i; GNU's assembler never does for registers.
        _defined = new HashSet<string>(defines.Select(m => m.Groups["name"].Value), x64 && !defines.Any(m => m.Groups["how"].Value.StartsWith("%i", StringComparison.OrdinalIgnoreCase)) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        _words = [.. Enumerable.Range(0, _lines.Count).Select(line => Judge([.. Scan(line)]).ToList())];
        Words = [.. _words.SelectMany(line => line)];
        _changed = [.. Words.Where(w => w.Kind == AsmKind.Operand && w.Written).Select(w => w.Text)];
        cancellation.ThrowIfCancellationRequested();
        // Only what the text uses travels: a parameter that it does not name costs nothing and may be of any type. In the
        // order of declaration most values are in their registers already when the method begins.
        HashSet<string> used = [.. Words.Where(w => w.Kind == AsmKind.Operand).Select(w => w.Text)];
        // A hole is C# that somebody has written to be read once, so all of them travel, also one behind a comment sign. A translation gets
        // the same values in the same order, so that the C# around it is the same for all systems, but for those that it has no use for.
        Operands = original is not null ? [.. original.Operands.Where(o => used.Contains(o.Name))]
            : Plain ? [.. used.Select(n => _names[n]!).OrderBy(o => o.Symbol!.Locations[0].SourceSpan.Start)]
            : [.. ((InterpolatedStringExpressionSyntax)value).Contents.OfType<InterpolationSyntax>().GroupBy(h => h.Expression.ToString()).Select(g => new AsmOperand(g.Key, model.GetTypeInfo(g.First().Expression, cancellation).Type, Variable(g.First().Expression, cancellation)))];
        Stack = new AsmStack(this);
        Flow = Follow();
    }

    /// <summary>How many lines the text has.</summary>
    internal int Lines => _lines.Count;

    /// <summary>The words of one line.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>Its words, left to right.</returns>
    internal IReadOnlyList<AsmWord> Line(int line) => _words[line];

    /// <summary>What a line in the assembler's own language tells the assembler to do.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>%define, .req, = and so on, as the text spells them; empty for a line of assembly.</returns>
    internal string Order(int line) => Command(line).Groups["word"].Value;

    /// <summary>A line from one of its words on.</summary>
    /// <param name="word">Where to begin.</param>
    /// <returns>The characters up to the end of the line or to its comment; the C# in holes is masked.</returns>
    internal string From(AsmWord word) => Code(word.Line).Substring(word.At).TrimEnd();

    /// <summary>A line as it is, with its comment.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>The line; what it says about its place in the file is the same for the lines that a translator makes from it.</returns>
    internal AsmLine Raw(int line) => _lines[line];

    /// <summary>Whether an instruction jumps to an address that C# has given it: a function, which returns to whoever called.</summary>
    /// <remarks>
    /// The text has no return address for that function. So the jump is made a call, and the text ends when the function
    /// returns, which is what such a jump means. A jump to an address in a register stays inside the text, as far as
    /// anybody can tell: that is how a table of jumps works, also when a C# value counts its entries.
    /// </remarks>
    /// <param name="verb">An instruction.</param>
    /// <returns>True for "jmp f", "jmp [table_of_functions + 8]" and "br f", where nothing but C# values and numbers says where it goes.</returns>
    internal bool LeavesFor(AsmWord verb) => verb.Kind == AsmKind.Instruction && AsmEffects.Leaves(X64, verb.Instruction)
        && _words[verb.Line].FindAll(w => w.Operand == 0 && w.Kind is AsmKind.Operand or AsmKind.Register or AsmKind.Label) is { Count: > 0 } goal && goal.TrueForAll(w => w.Kind == AsmKind.Operand);

    /// <summary>Whether an instruction ends a function: ret, and on ARM64 the jump to x30, which is the same thing in longer words.</summary>
    /// <param name="verb">An instruction.</param>
    /// <returns>True whether it ends the C# method or a subroutine of the text's own; <see cref="AsmStack.Ends"/> tells them apart.</returns>
    internal bool Returns(AsmWord verb) => verb.Kind == AsmKind.Instruction && (AsmEffects.Returns(X64, verb.Instruction)
        || (!X64 && verb.Instruction == "br" && _words[verb.Line].Any(w => w.Kind == AsmKind.Register && w.Operand == 0 && Whole(w.Text) == "x30")));

    /// <summary>Which exception an instruction stands for: ARM64's brk with one of two numbers.</summary>
    /// <remarks>
    /// A division without a result stops an x64 CPU, and C# throws. ARM64 divides on and answers 0, so there a text has to ask first, and says with one of
    /// these that C# shall throw. The text ends with it, so the stack has to be where the text has found it. 0xF004 is what
    /// Windows itself takes for a division by zero; the other one is this package's. Every other brk is a breakpoint and ends the process when no debugger is there.
    /// </remarks>
    /// <param name="verb">An instruction.</param>
    /// <returns>1 for "brk #0xf004", a DivideByZeroException; 2 for "brk #0xf005", an OverflowException; 0 for all others.</returns>
    public int Stops(AsmWord verb) => X64 || verb.Kind != AsmKind.Instruction || verb.Instruction != "brk" || _words[verb.Line].Find(w => w.Kind == AsmKind.Number) is not { Text: { } number } ? 0
        : X64Line.Value(number) switch { 0xF004 => 1, 0xF005 => 2, _ => 0 };

    /// <summary>Whether the text may end with an exception, see <see cref="Stops"/>. Then it says at each end which one, or that there is none, and the C# around it looks at that.</summary>
    public bool CanStop => _canStop ??= Words.Any(w => Stops(w) != 0);
    /// <summary>The answer to that, once it was asked for.</summary>
    private bool? _canStop;

    /// <summary>Every instruction of the text's CPU, in lower case.</summary>
    public IReadOnlyCollection<string> Instructions => X64 ? s_x64 : s_arm64;

    /// <summary>Whether an instruction of x64 has a translation for ARM64, at least with some operands. These are the common ones: the others are for the kernel, for large vectors and for the past.</summary>
    /// <param name="instruction">Its name in lower case.</param>
    /// <returns>False for every instruction of ARM64 itself.</returns>
    public bool IsTranslated(string instruction) => X64 && s_translated.Contains(instruction);

    /// <summary>Whether a word means something to ARM64's assembler, so that no label can have it as its name.</summary>
    /// <param name="word">The word.</param><returns>True for registers, instructions, conditions and shifts.</returns>
    internal static bool Means(string word) => s_arm64Register.IsMatch(word) || s_arm64Condition.IsMatch(word) || s_arm64Word.IsMatch(word) || s_arm64.Contains(word.ToLowerInvariant());

    /// <summary>The names that the text makes up for the assembler: shorter words for registers and values, and macros.</summary>
    public IReadOnlyCollection<string> Defined => _defined;

    /// <summary>Whether a line does nothing where it stands: a definition, or a part of a macro, which runs where the macro is used.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>True for a line that is no step of the text.</returns>
    public bool Definition(int line) => _macro[line] || Command(line).Success;

    /// <summary>Whether a line is written in the assembler's own language, at least in part.</summary>
    /// <remarks>Such a line may do anything to what it names, and the package takes the worst for granted.</remarks>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>True for definitions, macros, and lines with words like %1 and \n.</returns>
    public bool Own(int line) => _macro[line] || _own[line];

    /// <summary>Whether it is certain, and not only possible, that a word is changed.</summary>
    /// <remarks>What a definition names or a macro gets counts as changed because nobody can tell. For the machine code that is safe; for a reproach it is not enough.</remarks>
    /// <param name="word">A register or a C# value.</param>
    /// <returns>True when a known instruction writes it.</returns>
    public bool Certain(AsmWord word) => word.Written && !_own[word.Line] && !_defined.Contains(word.Instruction);

    /// <summary>The C# variables that a text could use at its place: parameters and locals declared above it, in that order.</summary>
    /// <returns>Their names and types, whether or not a register can hold them.</returns>
    public IEnumerable<AsmOperand> Reach() => _model.LookupSymbols(Value.SpanStart).Where(Usable).OrderBy(s => s.Locations[0].SourceSpan.Start).Select(s => new AsmOperand(s.Name, TypeOf(s), s));

    /// <summary>The words that are a C# variable here and a register's name as well. The variable wins; the reader may think otherwise.</summary>
    public IEnumerable<AsmWord> Doubtful => ByName ? Words.Where(w => w.Kind == AsmKind.Operand && (X64 ? s_x64Register : s_arm64Register).IsMatch(w.Text)) : [];

    /// <summary>Whether somebody could take a register of a translation for a C# variable, or the other way round: x1 is a register for the translator, and a good name in C#.</summary>
    /// <remarks>If such a translation stood in the file by its names alone, the variable would win, and the text would do something else.</remarks>
    internal bool Mistakable => !ByName && (Words.Any(w => w.Kind is AsmKind.Register or AsmKind.Word && Find(w.Text) is not null) || Operands.Any(o => (X64 ? s_x64Register : s_arm64Register).IsMatch(o.Name)));

    /// <summary>Whether the text may change its copy of a C# value.</summary>
    /// <param name="operand">One of the operands.</param>
    /// <returns>True when an instruction writes the register that holds it.</returns>
    public bool Changes(AsmOperand operand) => _changed.Contains(operand.Name);

    /// <summary>The C# variables that get a new value from the block.</summary>
    /// <remarks>
    /// When the method ends with the block, only changes count that somebody can still see: ref and out parameters, fields, and
    /// the variables of a method around a lambda. A value in an expression has copies, so nothing comes back from it.
    /// </remarks>
    public IReadOnlyList<AsmOperand> Back => !Block ? [] : [.. Operands.Where(o => o.Fixed is null && Changes(o) && (Flow != AsmFlow.Returns || Outlives(o)))];

    /// <summary>What a value in an expression has to leave for C#, as if it were a variable: its type decides between the register for numbers and the one for floating point.</summary>
    /// <remarks>The C# around it decides the type, as everywhere: <c>asm["sqrtsd xmm0, x"] ?? Math.Sqrt(x)</c> is a double. Without any other word it is 64 bits.</remarks>
    public AsmOperand Answer => _answer ??= new AsmOperand("", Block || Value.Parent?.Parent?.Parent is not ElementAccessExpressionSyntax access ? null : Asked(Chain(access)), null);
    /// <summary>The answer to that, once it was asked for.</summary>
    private AsmOperand? _answer;

    /// <summary>The whole expression that a value belongs to: the text, everything behind ?? and the parentheses around it.</summary>
    /// <param name="value">The indexer with the text.</param>
    /// <returns>The outermost of these expressions; the indexer itself when it stands alone.</returns>
    public static ExpressionSyntax Chain(ExpressionSyntax value)
    {
        while (value.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } or ParenthesizedExpressionSyntax) value = (ExpressionSyntax)value.Parent;
        return value;
    }

    /// <summary>The type of number that C# makes of an expression with a text in it.</summary>
    /// <param name="whole">The expression, see <see cref="Chain"/>.</param>
    /// <returns>float or double where C# makes one of those, otherwise long, whose register holds all others.</returns>
    private ITypeSymbol Asked(ExpressionSyntax whole)
    {
        TypeInfo info = whole.Parent is CastExpressionSyntax cast ? _model.GetTypeInfo(cast) : _model.GetTypeInfo(whole);
        // Alone the text is a nullable result of the package's own type, and what it is assigned to tells what is wanted.
        ITypeSymbol? type = Bare(info.Type) is { Name: "AsmResult", ContainingNamespace.Name: "AsmFoundation" } ? Bare(info.ConvertedType) : Bare(info.Type);
        return type is { SpecialType: SpecialType.System_Single or SpecialType.System_Double } ? type : _model.Compilation.GetSpecialType(SpecialType.System_Int64);

        // double? is a double here: nobody asks a text whether it has an answer, only whether it could run.
        static ITypeSymbol? Bare(ITypeSymbol? type) => type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } maybe ? maybe.TypeArguments[0] : type;
    }

    /// <summary>Whether the C# below a block counts on the block having run.</summary>
    /// <remarks>
    /// Where it has not, that C# would go on as if the work had been done. A text that ends in ret on every way leaves the same work to the C#
    /// below, and so does one that may return quickly and otherwise changes nothing. A text without an instruction is one that somebody has just begun.
    /// </remarks>
    public bool Needed => Flow != AsmFlow.Returns && Words.Any(w => w.Kind == AsmKind.Instruction)
        && (Flow == AsmFlow.GoesOn || Back.Any(o => Words.Any(w => w.Kind == AsmKind.Operand && w.Text == o.Name && Certain(w))));

    /// <summary>Whether the changed values go back to C# through memory. One value goes back in the result register, which is quicker.</summary>
    /// <remarks>A text that may return or go on needs memory even without changes: it has to say which of the two it did.</remarks>
    public bool ThroughMemory => Block && (Flow == AsmFlow.Either || Back.Count > (Flow == AsmFlow.Returns ? 0 : 1));

    /// <summary>Whether a variable lives on when the method around the block has returned.</summary>
    /// <param name="operand">An operand with a variable behind it.</param>
    /// <returns>True when a change is seen from outside.</returns>
    public bool Outlives(AsmOperand operand) => operand.Symbol is IFieldSymbol or IParameterSymbol { RefKind: not RefKind.None } or ILocalSymbol { RefKind: not RefKind.None }
        || !SymbolEqualityComparer.Default.Equals(operand.Symbol?.ContainingSymbol, Home);

    /// <summary>Whether the text may look at what was in a C# variable before it. If not, C# need not have given the variable a value.</summary>
    /// <remarks>
    /// A translation does what its original does, so the original is asked. Then the answer is the same for every system.
    /// </remarks>
    /// <param name="operand">One of the operands.</param>
    /// <returns>True in every case of doubt.</returns>
    public bool Needs(AsmOperand operand) => Original is null ? Lives.Needs(operand) : Original.Operands.FirstOrDefault(o => o.Name == operand.Name) is not { } said || Original.Needs(said);

    /// <summary>Whether a place in the file is where an instruction would begin.</summary>
    /// <param name="position">A place inside the text.</param>
    /// <returns>True in front of the first word of a line's instruction and inside it, null for a place outside the lines or in a comment.</returns>
    public bool? IsInstruction(int position) => Before(position) is { } before ? s_first.IsMatch(before) : null;

    /// <summary>Whether a word has to come at a place: an instruction, or an operand that the line has not got yet.</summary>
    /// <remarks>An editor asks this before it opens its list by itself behind a blank. Behind <c>add a, b</c> nothing has to come, and a list would be in the way.</remarks>
    /// <param name="position">A place inside the text.</param>
    /// <returns>False behind a finished operand, in a comment and outside of the lines.</returns>
    public bool WantsWord(int position)
    {
        if (Before(position)?.TrimEnd() is not { } before) return false;
        if (before.Length == 0 || before[before.Length - 1] is ',' or ':' or '[' or '(' or '{' or '+' or '-' or '*' or '/') return true;
        // Behind the instruction alone come its operands, and behind a size that what has it.
        return s_first.IsMatch(before) || X64 && s_x64Word.IsMatch(Regex.Match(before, @"\w+$").Value);
    }

    /// <summary>What stands in front of a place in its line.</summary>
    /// <param name="position">A place inside the text.</param>
    /// <returns>Null for a place outside the lines or in a comment.</returns>
    private string? Before(int position)
    {
        // An empty text has no line yet. Between its quotes the first one begins.
        if (_lines.Count == 0) return Characters(Value, []).Places is { Length: 1 } places && places[0] == position ? "" : null;
        (int line, int? at) = Enumerable.Range(0, _lines.Count).Select(i => (i, _lines[i].At(position))).FirstOrDefault(l => l.Item2 is not null);
        if (at is null) return null;
        string before = _lines[line].Text.Substring(0, at.Value);
        return Comment(before) >= 0 ? null : before;
    }

    /// <summary>The beginning of a line up to the end of its instruction, or to any place in front of that: a label, a prefix, the instruction.</summary>
    private static readonly Regex s_first = new(@"^\s*([.\w$]+\s*:)?\s*((rep|repe|repz|repne|repnz|lock)\s+)?[\w.]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The registers that the text uses in any way: names in it, those that instructions use silently, and what called functions may change.</summary>
    /// <param name="system">Decides what a called function may change.</param>
    /// <returns>64-bit and vector names. No C# value may wait in one of them.</returns>
    public ISet<string> Touched(AsmSystem system)
    {
        var touched = new HashSet<string>(Words.Where(w => w.Kind == AsmKind.Register).Select(w => Whole(w.Text)));
        foreach (AsmWord word in Words.Where(w => w.Kind == AsmKind.Instruction))
        {
            (IReadOnlyList<string> reads, IReadOnlyList<string> writes) = AsmEffects.Silent(X64, word.Instruction, Count(word.Line));
            touched.UnionWith(reads);
            // What a subroutine of the text's own changes stands in the text; only ARM64's call itself has an effect, on x30.
            bool inside = writes.Contains("*") && _words[word.Line].Any(w => w.Kind == AsmKind.Label && w.Operand >= 0 && !w.Address);
            touched.UnionWith(inside ? X64 ? [] : ["x30"] : writes.Contains("*") || LeavesFor(word) ? AsmPlan.Volatile(system) : writes);
        }
        touched.UnionWith(Unsaid);
        return touched;
    }

    /// <summary>x64: whether a line names the second byte of a register: ah, bh, ch or dh.</summary>
    /// <remarks>No instruction can name one of them and one of the registers that came with 64 bits: r8 to r15, and the lowest bytes of rsi, rdi, rbp and rsp.</remarks>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>False for nearly every line.</returns>
    internal bool HasSecondByte(int line) => X64 && _words[line].Exists(IsSecondByte);

    /// <summary>x64: whether a word is ah, bh, ch or dh.</summary><param name="word">A word of a text for x64.</param><returns>False for the other parts of the same registers.</returns>
    internal static bool IsSecondByte(AsmWord word) => word.Kind == AsmKind.Register && s_second.IsMatch(word.Text);

    /// <summary>The registers that a C# value cannot have, because it stands in one instruction with ah, bh, ch or dh.</summary>
    /// <param name="operand">One of the operands.</param>
    /// <returns>64-bit names; none for nearly every value.</returns>
    internal IReadOnlyCollection<string> Unfit(AsmOperand operand)
    {
        AsmWord[] beside = [.. Words.Where(w => w.Kind == AsmKind.Operand && w.Text == operand.Name && HasSecondByte(w.Line))];
        return beside.Length == 0 ? [] : [.. AsmPlan.Family(true, "r"), .. beside.Any(w => !w.Address) ? new[] { "rsi", "rdi", "rbp" } : []];
    }

    /// <summary>At which lines each value needs its register. Asked only for texts that would not have enough of them otherwise.</summary>
    internal AsmLives Lives => _lives ??= new AsmLives(this);
    /// <summary>The answer to that, once it was asked for.</summary>
    private AsmLives? _lives;

    /// <summary>The registers that the text may use without saying which: "xmm%1" is any of its kind until the assembler has put the name together.</summary>
    /// <remarks>So no C# value waits in any of them. That costs a few saves and moves, or it leaves no register at all and is an error; it is never a wrong result.</remarks>
    public IEnumerable<string> Unsaid => _own.SelectMany((own, line) => own ? (X64 ? s_x64Half : s_arm64Half).Matches(Code(line)).Cast<Match>().SelectMany(half => AsmPlan.Family(X64, half.Groups[1].Value)) : []);

    /// <summary>How many operands a line's instruction has.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>The count; 0 for a line without any.</returns>
    public int Count(int line) => _words[line].Select(w => w.Operand + 1).DefaultIfEmpty(0).Max();

    /// <summary>The one name for all parts of a register: al, ax and eax are rax; w3 is x3; q2, d2 and v2.4s are v2.</summary>
    /// <param name="register">Any register.</param>
    /// <returns>The 64-bit or vector name in lower case; anything else comes back as it is.</returns>
    public string Whole(string register)
    {
        register = register.ToLowerInvariant();
        if (!X64)
        {
            if (register is "lr" or "fp") return register == "lr" ? "x30" : "x29";
            return Regex.Match(register, @"^(?:([wx])|[bhsdqvz])(\d+)(\..*)?$") is { Success: true } arm ? (arm.Groups[1].Success ? "x" : "v") + arm.Groups[2].Value : register;
        }
        if (Regex.Match(register, @"^[xyz]mm(\d+)$") is { Success: true } vector) return "xmm" + vector.Groups[1].Value;
        if (Regex.Match(register, @"^(r\d+)[dwb]$") is { Success: true } numbered) return numbered.Groups[1].Value;
        if (Regex.Match(register, @"^([abcd])[lh]$") is { Success: true } half) return "r" + half.Groups[1].Value + "x";
        return Regex.Match(register, @"^e?(ax|bx|cx|dx|si|di|bp|sp)l?$") is { Success: true } old ? "r" + old.Groups[1].Value : register;
    }

    /// <summary>How many bytes of an integer register a name stands for.</summary>
    /// <param name="register">Any register of the text's CPU.</param>
    /// <returns>1, 2, 4 or 8; 0 for vectors and everything else.</returns>
    internal int Bytes(string register)
    {
        Match name = Regex.Match(register, X64 ? @"^(?:(?<b>[abcd][lh]|(?:si|di|bp|sp)l|r\d+b)|(?<w>[abcd]x|si|di|bp|sp|r\d+w)|(?<d>e(?:[abcd]x|si|di|bp|sp)|r\d+d)|(?<q>r(?:[abcd]x|si|di|bp|sp)|r\d+))$" : @"^(?:(?<d>w(?:\d+|sp|zr))|(?<q>x(?:\d+|zr)|sp|lr|fp))$", RegexOptions.IgnoreCase);
        return name.Groups["b"].Success ? 1 : name.Groups["w"].Success ? 2 : name.Groups["d"].Success ? 4 : name.Groups["q"].Success ? 8 : 0;
    }

    /// <summary>How many bytes of a value's register a word stands for.</summary>
    /// <param name="word">A C# value in the text.</param>
    /// <param name="operand">The value.</param>
    /// <returns>
    /// The type's size; in an address 8, because the CPU wants whole registers there and C# has filled the upper half.
    /// Once the text has changed a 32-bit value its upper half is gone, and the word stays what it is.
    /// </returns>
    public int Width(AsmWord word, AsmOperand operand)
    {
        if (!word.Address || operand.Vector || operand.Size == 8) return operand.Size;
        List<AsmWord> line = _words[word.Line];
        int at = line.FindIndex(w => w.At == word.At), open = line.FindLastIndex(at, w => w.Text == "["), close = line.FindIndex(at, w => w.Text == "]");
        // Braces list registers; nothing is computed there.
        if (open < 0) return operand.Size;
        // ARM64 extends an index itself when it is told to, and wants the narrow name then.
        if (!X64) return at + 2 < line.Count && Regex.IsMatch(line[at + 2].Text, "^[su]xtw$", RegexOptions.IgnoreCase) || Changes(operand) ? 4 : 8;
        List<AsmWord> address = line.GetRange(open, (close < 0 ? line.Count : close) - open);
        bool Narrow(AsmWord w) => w.Kind == AsmKind.Operand && Named(w) is { Size: < 8 } o && Changes(o);
        // lea with 32-bit values only is 32-bit arithmetic, and stays that as soon as one of them has changed.
        bool wide = address.Any(w => w.Kind == AsmKind.Register ? Whole(w.Text) == w.Text.ToLowerInvariant() : w.Kind == AsmKind.Operand && Named(w) is { Size: 8 });
        return wide ? (Changes(operand) ? operand.Size : 8) : address.Any(Narrow) ? 4 : 8;
    }

    /// <summary>The operand that a word names.</summary>
    /// <param name="word">A word of the kind <see cref="AsmKind.Operand"/>.</param>
    /// <returns>The operand; null only for words of other kinds.</returns>
    public AsmOperand? Named(AsmWord word) => Operands.FirstOrDefault(o => o.Name == word.Text);

    /// <summary>The text as the assembler gets it: registers in the places of C#'s values.</summary>
    /// <param name="plan">The registers.</param>
    /// <param name="suffix">Makes the labels the text's own, so that another text can use the same names. NASM does that itself for names with a dot.</param>
    /// <param name="end">The label behind the text, where every ret goes that ends the C# method: the stack is C#'s own and holds no return address.</param>
    /// <param name="stopped">Gives the instructions for an exception, by the numbers of <see cref="Stops"/>. Needed only for a text that <see cref="CanStop"/>.</param>
    /// <returns>Each line with the place in the C# file that it belongs to; several with the same place where one instruction became more.</returns>
    /// <exception cref="InvalidOperationException">The text can stop, and nobody has said how.</exception>
    public IEnumerable<(TextSpan Place, string Line)> Render(AsmPlan plan, string suffix, string end, Func<int, IReadOnlyList<string>>? stopped = null)
    {
        string jump = $"{(X64 ? "jmp" : "b")} {end}";
        for (int number = 0; number < _lines.Count; number++)
        {
            var text = new StringBuilder(_lines[number].Text);
            bool last = Stack.Ends(number) && _words[number].Any(Returns), leaves = _words[number].Any(LeavesFor);
            int why = _words[number].Select(Stops).DefaultIfEmpty(0).Max();
            IReadOnlyList<string> stop = why == 0 ? [] : stopped?.Invoke(why) ?? throw new InvalidOperationException("this text can end with an exception");
            // From the end, so that the places in front stay right.
            foreach (AsmWord word in Enumerable.Reverse(_words[number]))
            {
                string? other = word.Kind switch
                {
                    AsmKind.Operand => plan.Name(Named(word)!, Width(word, Named(word)!)),
                    // In "first.done" it is the part in front of the dot that gets another name where it is defined.
                    AsmKind.Label when X64 && word.Text.IndexOf('.') is > 0 and var dot && !Stack.Defines(word.Text) => word.Text.Insert(dot, suffix),
                    AsmKind.Label when !char.IsDigit(word.Text[0]) && !(X64 && word.Text[0] == '.') => word.Text + suffix,
                    AsmKind.Comment => null,
                    AsmKind.Instruction when last && Returns(word) => jump,
                    // "rep ret" and "bnd ret" were made for certain CPUs. The prefix does nothing, and what the ret becomes takes none.
                    AsmKind.Instruction when X64 && s_prefix.IsMatch(word.Text) && _words[number].Any(Returns) => "",
                    // "ret x30", "ret 8": where it returns to, and what it does to the stack, is no longer the text's to say.
                    _ when last && word.Operand >= 0 => "",
                    AsmKind.Instruction when why != 0 => stop[0],
                    _ when why != 0 && word.Operand >= 0 => "",
                    // jmp and call, br and blr, braa and blraa.
                    AsmKind.Instruction when leaves && LeavesFor(word) => X64 ? "call" : "bl" + word.Instruction.Substring(1),
                    _ => null,
                };
                if (other is not null) text.Remove(word.At, Length(word)).Insert(word.At, other);
            }
            // What a message shall mark: the instruction with its operands, without the label in front of it and the comment behind it.
            AsmWord[] marked = [.. _words[number].Where(w => w.Kind != AsmKind.Comment).SkipWhile(w => w.Operand < 0 && w.Kind is AsmKind.Label or AsmKind.Punctuation)];
            TextSpan place = marked.Length == 0 ? _lines[number].Place(0, 0) : TextSpan.FromBounds(marked[0].Span.Start, marked[marked.Length - 1].Span.End);
            yield return (place, text.Replace(Hole, " ").ToString());
            if (leaves) yield return (place, jump);
            foreach (string more in stop.Skip(1)) yield return (place, more);
        }
    }

    /// <summary>How many characters of its line a word covers.</summary>
    /// <param name="word">One of the text's words.</param>
    /// <returns>Its length; 1 for a hole, whose mask is one character: the word's text is the C# in it.</returns>
    internal int Length(AsmWord word) => _lines[word.Line].Holes.ContainsKey(word.At) ? 1 : word.Text.Length;

    /// <summary>The type of an address, for values that C# passes by reference.</summary>
    internal ITypeSymbol Pointer => _model.Compilation.CreatePointerTypeSymbol(_model.Compilation.GetSpecialType(SpecialType.System_Void));

    /// <summary>What makes the assembler forget the text's own names, so that the next text can use them for something else.</summary>
    /// <returns>Lines to stand behind the text.</returns>
    public IEnumerable<string> Forget()
    {
        foreach (Match define in _lines.Select(l => s_define.Match(l.Text)).Where(m => m.Success))
        {
            string how = define.Groups["how"].Value.ToLowerInvariant(), name = define.Groups["name"].Value;
            string? line = how switch
            {
                // NASM tells macros apart by their number of parameters, too.
                "%macro" or "%imacro" or "%rmacro" or "%irmacro" => $"%un{how.Substring(1)} {name} {define.Groups["count"].Value}",
                ".macro" => $".purgem {name}",
                ".req" => $".unreq {name}",
                // A number (.set, =) can simply be set again.
                _ => how[0] == '%' ? $"%undef {name}" : null,
            };
            if (line is not null) yield return line;
        }
    }

    /// <summary>Looks up a word in the C# around the text.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The variable, or null for a word that is none.</returns>
    private AsmOperand? Find(string word)
    {
        if (_names.TryGetValue(word, out AsmOperand? known)) return known;
        ISymbol? symbol = _model.LookupSymbols(Value.SpanStart, name: word).FirstOrDefault(Usable);
        return _names[word] = symbol is null ? null : new AsmOperand(word, TypeOf(symbol), symbol);
    }

    /// <summary>Whether a symbol is a variable that a text can name.</summary>
    /// <param name="symbol">Anything that is in scope.</param>
    /// <returns>
    /// True for parameters, for the variables of a query, and for locals declared above the text in this method or in one around it. C# finds
    /// others, too, only to refuse them: later ones, and in every class of the project the variables of a program without a Main.
    /// </returns>
    private bool Usable(ISymbol symbol)
    {
        if (symbol is IParameterSymbol or IRangeVariableSymbol) return symbol.Locations.Length > 0;
        if (symbol is not ILocalSymbol || symbol.Locations.Length == 0 || symbol.Locations[0].SourceSpan.End > Value.SpanStart) return false;
        for (ISymbol? home = Home; home is IMethodSymbol; home = home.ContainingSymbol)
            if (SymbolEqualityComparer.Default.Equals(home, symbol.ContainingSymbol)) return true;
        return false;
    }

    /// <summary>A variable's type.</summary><param name="symbol">A parameter, a local or a query's variable.</param><returns>The type; null for anything else.</returns>
    private ITypeSymbol? TypeOf(ISymbol symbol) => symbol switch
    {
        IParameterSymbol p => p.Type,
        ILocalSymbol l => l.Type,
        // A query's variable does not say what it is. C# is asked what the name would be in the text's place.
        IRangeVariableSymbol q => _model.GetSpeculativeTypeInfo(Value.SpanStart, SyntaxFactory.IdentifierName(q.Name), SpeculativeBindingOption.BindAsExpression).Type,
        _ => null,
    };

    /// <summary>The variable that a hole consists of.</summary>
    /// <param name="hole">The hole's expression.</param><param name="cancellation">Roslyn's wish to stop.</param>
    /// <returns>A local, a parameter or a field of this object; null for everything that is computed, where a change could go nowhere.</returns>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private ISymbol? Variable(ExpressionSyntax hole, CancellationToken cancellation) =>
        hole is IdentifierNameSyntax or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } && _model.GetSymbolInfo(hole, cancellation).Symbol is { } symbol and (ILocalSymbol or IParameterSymbol or IFieldSymbol) ? symbol : null;

    /// <summary>A line without its comment.</summary><param name="line">The line, counted from 0.</param><returns>What the assembler reads.</returns>
    private string Code(int line)
    {
        string text = _lines[line].Text;
        int end = Comment(text);
        return end < 0 ? text : text.Substring(0, end);
    }

    /// <summary>The command of the assembler's own language that a line consists of.</summary>
    /// <param name="line">The line, counted from 0.</param>
    /// <returns>A match with the groups word and, for ".req" and "=", name; no success for a line of assembly.</returns>
    private Match Command(int line) => (X64 ? s_x64Command : s_arm64Command).Match(_lines[line].Text);

    /// <summary>The label that a line begins with.</summary>
    /// <param name="line">The line's text.</param>
    /// <returns>A match with the name in its first group; no success for a line without one.</returns>
    private Match Labelled(string line)
    {
        Match match = s_label.Match(line);
        if (match.Success || !X64) return match;
        // NASM needs no colon in front of data. But "add times, 1" is an instruction, and a C# variable called times.
        match = s_data.Match(line);
        return match.Success && s_x64.Contains(match.Groups[1].Value.ToLowerInvariant()) ? Match.Empty : match;
    }

    /// <summary>Collects the names of all labels.</summary>
    /// <returns>Each label as it is written, and one of NASM's with a dot also behind the last label without one, which is its whole name.</returns>
    private IEnumerable<string> LabelNames()
    {
        string parent = "";
        foreach (string name in _lines.Select(l => Labelled(l.Text)).Where(m => m.Success).Select(m => m.Groups[1].Value))
        {
            yield return name;
            if (!X64) continue;
            if (name[0] != '.') parent = name;
            else if (parent.Length > 0) yield return parent + name;
        }
    }

    /// <summary>Finds the lines of macros, from the one with the name to the one that ends it.</summary>
    /// <returns>For each line whether it belongs to a macro.</returns>
    private bool[] Macros()
    {
        bool[] inside = new bool[_lines.Count];
        int depth = 0;
        for (int line = 0; line < inside.Length; line++)
        {
            string word = Command(line).Groups["word"].Value.ToLowerInvariant();
            if (word is "%macro" or "%imacro" or "%rmacro" or "%irmacro" or ".macro") depth++;
            inside[line] = depth > 0;
            if (word is "%endmacro" or "%endm" or ".endm" or ".endmacro") depth = Math.Max(0, depth - 1);
        }
        return inside;
    }

    /// <summary>Whether the assembler puts a word together from pieces, so that nobody can look it up before.</summary>
    /// <param name="part">A word as the text spells it.</param><returns>True for %1, xmm%1, \n and their kind; false for a lone sign and for text in quotes.</returns>
    private static bool IsPieced(string part) => part.Length > 1 && part[0] is not ('\'' or '"' or '`') && part.IndexOfAny(['%', '\\']) >= 0;

    /// <summary>Tells the words of one line apart.</summary>
    /// <param name="number">The line, counted from 0.</param>
    /// <returns>Its words, left to right.</returns>
    private IEnumerable<AsmWord> Scan(int number)
    {
        AsmLine whole = _lines[number];
        string line = whole.Text, code = Code(number), instruction = "";
        int from = 0;
        bool own = _own[number], directive = false;
        if (Command(number) is { Success: true } command)
        {
            if (command.Groups["name"] is { Success: true } name) yield return Word(AsmKind.Name, name.Index, name.Length, -1, false);
            Group how = command.Groups["word"];
            yield return Word(AsmKind.Directive, how.Index, how.Length, -1, false);
            from = how.Index + how.Length;
            directive = true;
        }
        else
        {
            Match label = Labelled(code), macro = own && !label.Success ? s_macroLabel.Match(code) : Match.Empty;
            if (label.Success || macro.Success)
            {
                Group name = (label.Success ? label : macro).Groups[1];
                yield return Word(label.Success ? AsmKind.Label : AsmKind.Name, name.Index, name.Length, -1, false);
                from = name.Index + name.Length;
                if (from < code.Length && code.Substring(from).TrimStart().StartsWith(":", StringComparison.Ordinal))
                {
                    yield return Word(AsmKind.Punctuation, code.IndexOf(':', from), 1, -1, false);
                    from = code.IndexOf(':', from) + 1;
                }
            }

            if (own && s_part.Match(code, from) is { Success: true } first && IsPieced(first.Value))
            {
                // "%1 eax, ebx", "j%1 .again": which instruction that is shows only where the macro is used.
                yield return Word(AsmKind.Name, first.Index, first.Length, -1, false);
                from = first.Index + first.Length;
            }
            else
            {
                if (X64 && s_encoding.Match(code, from) is { Success: true } encoding)
                {
                    for (int i = 1; i <= 3; i++) yield return Word(i == 2 ? AsmKind.Word : AsmKind.Punctuation, encoding.Groups[i].Index, encoding.Groups[i].Length, -1, false);
                    from = encoding.Index + encoding.Length;
                }
                // A prefix stands before the real instruction: "rep movsb", "lock xadd".
                for (bool prefix = true; prefix && s_verb.Match(code, from) is { Success: true } name;)
                {
                    string lower = name.Value.ToLowerInvariant();
                    prefix = X64 && s_prefix.IsMatch(lower);
                    // GNU's directives all begin with a dot; which ones there are is the assembler's business. ".inst" is an instruction in numbers.
                    directive = s_directives.Contains(lower) || (!X64 && lower[0] == '.' && lower != ".inst");
                    // b.ne, b.eq: the condition is part of ARM64's spelling, not of the name.
                    bool named = _defined.Contains(name.Value), known = named || prefix || Instructions.Contains(lower) || (!X64 && (lower == ".inst" || lower.StartsWith("b.", StringComparison.Ordinal)));
                    instruction = directive || !known ? "" : named ? name.Value : lower;
                    yield return Word(directive ? AsmKind.Directive : known ? AsmKind.Instruction : own ? AsmKind.Name : AsmKind.UnknownInstruction, name.Index, name.Length, -1, false);
                    from = name.Index + name.Length;
                }
            }
        }

        int operand = 0, brackets = 0, braces = 0;
        for (Match part = s_part.Match(code, from); part.Success; part = part.NextMatch())
        {
            char first = part.Value[0];
            bool text = part.Length > 1 && first is '\'' or '"' or '`', word = char.IsLetterOrDigit(first) || first is '_' or '.' or '$' || first == Hole[0];
            AsmKind kind = text ? AsmKind.Number : IsPieced(part.Value) ? AsmKind.Name : word ? Kind(part.Value, code.Substring(part.Index + part.Length), instruction, braces > 0, directive) : AsmKind.Punctuation;
            // Parameters of macros and what a macro is given ("until eax, nz"): whether they are right, only the assembler knows.
            if (kind == AsmKind.UnknownName && (own || _defined.Contains(instruction))) kind = AsmKind.Name;
            if (kind == AsmKind.Instruction)
            {
                // "times 4 add a, b", "%define step add a, b": behind the directive an instruction begins, with operands of its own.
                instruction = part.Value.ToLowerInvariant();
                directive = X64 && s_prefix.IsMatch(instruction);
                operand = 0;
            }
            yield return Word(kind, part.Index, part.Length, kind == AsmKind.Instruction ? -1 : operand, brackets + braces > 0);
            switch (first)
            {
                // The commas of an address or of a register list part no operands.
                case ',': if (brackets + braces == 0) operand++; break;
                case '[': brackets++; break;
                case ']': brackets--; break;
                case '{': braces++; break;
                case '}': braces--; break;
            }
        }
        if (code.Length < line.Length) yield return Word(AsmKind.Comment, code.Length, line.TrimEnd().Length - code.Length, -1, false);

        AsmWord Word(AsmKind kind, int at, int length, int operand, bool address)
        {
            string text = line.Substring(at, length);
            // Behind the mask is the hole's C#, without its braces.
            if (whole.Holes.TryGetValue(at, out string? hole)) text = hole;
            return new AsmWord(kind, whole.Place(at, length), text, number, at, operand, address, instruction);
        }
    }

    /// <summary>What a word behind the instruction is.</summary>
    /// <param name="word">The word.</param>
    /// <param name="rest">What follows it on the line.</param>
    /// <param name="instruction">The instruction, in lower case.</param>
    /// <param name="braces">True inside braces, where x64 has words of its own such as {z} and {rn-sae}.</param>
    /// <param name="directive">True behind a directive, where another one or an instruction may follow: "times 4 nop".</param>
    /// <returns>Its kind.</returns>
    private AsmKind Kind(string word, string rest, string instruction, bool braces, bool directive)
    {
        if (word[0] == Hole[0]) return AsmKind.Operand;
        if (char.IsDigit(word[0])) return !X64 && Regex.IsMatch(word, @"^\d+[bf]$") ? AsmKind.Label : AsmKind.Number;
        // The nearest meaning wins: a label of this text, then a variable of the C# around it, then the CPU's registers.
        if (Labels.Contains(word)) return AsmKind.Label;
        if (_defined.Contains(word)) return AsmKind.Name;
        if (directive && s_directives.Contains(word.ToLowerInvariant())) return AsmKind.Directive;
        // Only NASM puts an instruction behind a directive. "%define total test" at the end of its line means a variable, if there is one.
        if (directive && X64 && Instructions.Contains(word.ToLowerInvariant()) && !(ByName && rest.Trim().Length == 0 && Find(word) is not null)) return AsmKind.Instruction;
        // "word [x]" is a size even where C# has a variable called word; "add eax, word" is the variable.
        if (X64 ? s_x64Word.IsMatch(word) && Regex.IsMatch(rest, @"^\s*[^\s,\]+\-*/)]") : s_arm64Shift.IsMatch(word)) return AsmKind.Word;
        // hi and lo are what everybody calls the halves of a product, and two of ARM64's conditions.
        if (AsmEffects.HasCondition(X64, instruction) && rest.IndexOf(',') < 0 && s_arm64Condition.IsMatch(word)) return AsmKind.Word;
        if (ByName && Find(word) is not null) return AsmKind.Operand;
        if ((X64 ? s_x64Register : s_arm64Register).IsMatch(word)) return AsmKind.Register;
        return (X64 ? s_x64Word : s_arm64Word).IsMatch(word) || (X64 && braces) ? AsmKind.Word : AsmKind.UnknownName;
    }

    /// <summary>Notes for each register and C# value of a line whether the instruction may change it.</summary>
    /// <param name="line">The line's words.</param>
    /// <returns>The same words.</returns>
    private IEnumerable<AsmWord> Judge(List<AsmWord> line)
    {
        int count = line.Select(w => w.Operand + 1).DefaultIfEmpty(0).Max();
        // A value behind a name of the text's own, or in the hands of a macro, may be changed anywhere.
        bool own = line.Count > 0 && _own[line[0].Line];
        for (int i = 0; i < line.Count; i++)
        {
            AsmWord word = line[i];
            if (word.Kind is not (AsmKind.Operand or AsmKind.Register)) { yield return word; continue; }
            // ARM64 moves a pointer along in the same instruction: [x], #8 and [x, #8]! and x!.
            int close = word.Address && i > 0 && line[i - 1].Text == "[" ? line.FindIndex(i, w => w.Text == "]") : word.Address ? -1 : i;
            bool moved = !X64 && close >= 0 && close + 1 < line.Count && (line[close + 1].Text == "!" || (close > i && line[close + 1].Text == ","));
            yield return word.With(moved || (!word.Address && (own || _defined.Contains(word.Instruction) || AsmEffects.Changes(X64, word.Instruction, word.Operand, count))));
        }
    }

    /// <summary>Finds out whether the text can run off its end, and whether it can return.</summary>
    /// <returns>The answer; in doubt the one that works in both cases.</returns>
    private AsmFlow Follow()
    {
        bool returns = false, falls = true, data = false, open = true;
        for (int number = _lines.Count - 1; number >= 0; number--)
        {
            List<AsmWord> line = _words[number].FindAll(w => w.Kind != AsmKind.Comment);
            bool runs = line.Any(w => w.Operand < 0 && w.Kind is AsmKind.Instruction or AsmKind.UnknownInstruction) || (_own[number] && line.Any(w => w.Kind == AsmKind.Name));
            string instruction = line.LastOrDefault(w => w.Operand < 0 && w.Kind == AsmKind.Instruction).Instruction ?? "";
            // A jump to an address in a register leaves the text for good, as ret does. "%%next" is a macro's own label.
            // The ret of a subroutine inside the text does not count.
            if ((AsmEffects.Returns(X64, instruction) && Stack.Ends(number)) || (AsmEffects.Leaves(X64, instruction) && !line.Any(w => w.Operand >= 0 && (w.Kind == AsmKind.Label || w.Text.StartsWith("%%", StringComparison.Ordinal))))) returns = true;
            // A definition is no step, wherever it stands; what a macro does counts where the macro is used.
            if (!open || line.Count == 0 || Definition(number)) continue;

            // From the last line up to the first one that runs. Data is not run, and a label right in front of data is the data's.
            if (!runs && line.Any(w => w.Kind == AsmKind.Directive)) data = true;
            else if (!runs && data) data = false;
            else
            {
                // A label at the very end is there to be jumped to.
                falls = !runs || !(AsmEffects.Ends(X64, instruction) || line.Exists(w => Stops(w) != 0));
                open = false;
            }
        }
        return falls ? returns ? AsmFlow.Either : AsmFlow.GoesOn : returns ? AsmFlow.Returns : AsmFlow.GoesOn;
    }

    /// <summary>Where a line's comment begins.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The place of ; or //, or -1. The same characters inside a text in quotes are data.</returns>
    private int Comment(string line) => Find(line, 0, X64 ? ";" : "//");

    /// <summary>Where a sign stands in a line for the first time outside of quotes.</summary>
    /// <param name="line">The line.</param><param name="from">Where to begin, outside of quotes.</param><param name="sign">One character or two.</param>
    /// <returns>The place, or -1.</returns>
    public static int Find(string line, int from, string sign)
    {
        char quote = '\0';
        for (int i = from; i < line.Length; i++)
        {
            if (quote != '\0') { if (line[i] == quote) quote = '\0'; }
            else if (line[i] is '\'' or '"' or '`') quote = line[i];
            else if (string.CompareOrdinal(line, i, sign, 0, sign.Length) == 0) return i;
        }
        return -1;
    }

    /// <summary>The text's lines with their places in the file; a text of one line is parted at its semicolons.</summary>
    /// <param name="value">The string.</param>
    /// <param name="holes">Its holes, which are masked.</param>
    /// <param name="x64">Whether a semicolon begins a comment, which it does in a text of several lines for x64.</param>
    /// <returns>The lines; none for an expression that is no string.</returns>
    private static List<AsmLine> Split(ExpressionSyntax value, InterpolationSyntax[] holes, bool x64)
    {
        (string whole, int[] places) = Characters(value, holes);
        // An empty text, and a value that is no string, has no line at all.
        if (whole.Length == 0) return [];
        Dictionary<int, string> named = holes.ToDictionary(h => h.SpanStart, h => h.Expression.ToString());
        // A text of one line has no room for comments, so its semicolons part instructions. ARM64's always do.
        bool parted = !x64 || whole.IndexOf('\n') < 0;
        var lines = new List<AsmLine>();
        // What ends with a line break has no line behind it.
        for (int start = 0, next; start < whole.Length; start = next + 1)
        {
            next = whole.IndexOf('\n', start);
            if (next < 0) next = whole.Length;
            string line = whole.Substring(start, next - start).TrimEnd('\r');
            for (int from = 0; from <= line.Length;)
            {
                int comment = x64 ? -1 : Find(line, from, "//"), part = parted ? Find(line, from, ";") : -1;
                if (part < 0 || (comment >= 0 && part > comment)) part = line.Length;
                int first = start + from, length = part - from;
                var masks = new Dictionary<int, string>();
                for (int i = 0; i < length; i++) if (whole[first + i] == AsmLine.Hole) masks[i] = named[places[first + i]];
                // Nearly every line stands in the file as it is, and then nobody has to look its places up.
                bool same = places[first + length] - places[first] == length;
                lines.Add(new AsmLine(line.Substring(from, length), places[first], null, masks, same ? null : new ArraySegment<int>(places, first, length + 1)));
                from = part + 1;
            }
        }
        return lines;
    }

    /// <summary>What C# makes of the characters between a string's quotes, with the place of each of them in the file.</summary>
    /// <remarks>Who comes from GCC writes "mov eax, a\n\tret", and a quote is \" or "" or stands there alone, depending on the kind of string. The assembler gets what C# would give it.</remarks>
    /// <param name="value">The string.</param>
    /// <param name="holes">Its holes. Each becomes one <see cref="AsmLine.Hole"/>.</param>
    /// <returns>The characters, and one place more than there are characters: the last one is the end. Nothing for an expression that is no string.</returns>
    private static (string Text, int[] Places) Characters(ExpressionSyntax value, InterpolationSyntax[] holes)
    {
        SyntaxToken opening = value switch
        {
            InterpolatedStringExpressionSyntax text => text.StringStartToken,
            LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } text => text.Token,
            _ => default,
        };
        string whole = value.ToString();
        int open = whole.IndexOf('"');
        // Something that is no string (a constant, a call) has no text here to look at.
        if (opening.RawKind == 0 || open < 0) return ("", []);
        SyntaxKind kind = opening.Kind();
        bool raw = kind is SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.InterpolatedSingleLineRawStringStartToken or SyntaxKind.InterpolatedMultiLineRawStringStartToken;
        bool verbatim = !raw && whole.IndexOf('@', 0, open) >= 0, braces = !raw && value is InterpolatedStringExpressionSyntax;
        // Only a raw string begins with more than one quote; behind the first one of @"..." they belong to the text.
        int quotes = raw ? whole.Skip(open).TakeWhile(c => c == '"').Count() : 1, start = open + quotes, end = whole.Length - quotes;
        if (kind is SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.InterpolatedMultiLineRawStringStartToken)
        {
            // The lines with the quotes hold no assembly.
            start = whole.IndexOf('\n', start) + 1;
            end = end <= start ? start : Math.Max(start, whole.LastIndexOf('\n', end - 1) + 1);
        }
        // An empty string, or one whose end is not typed yet. Its first character would stand here.
        if (end <= start) return ("", [value.SpanStart + start]);

        var result = new StringBuilder(end - start);
        var places = new List<int>(end - start + 1);
        for (int at = start, hole = 0; at < end;)
        {
            int length = 1;
            string meaning = whole[at] == AsmLine.Hole ? "\uFFFD" : whole.Substring(at, 1);
            if (hole < holes.Length && holes[hole].SpanStart == value.SpanStart + at)
            {
                length = holes[hole++].Span.Length;
                meaning = Hole;
            }
            // In @"..." a quote is written twice, and in $"..." a brace.
            else if (at + 1 < end && whole[at + 1] == whole[at] && ((verbatim && whole[at] == '"') || (braces && whole[at] is '{' or '}'))) length = 2;
            else if (!raw && !verbatim && whole[at] == '\\' && s_escape.Match(whole, at) is { Success: true } escape && at + escape.Length <= end)
            {
                length = escape.Length;
                // C# itself says what it means. One that it does not know stays as it is, and C# marks it.
                string known = SyntaxFactory.ParseToken($"\"{escape.Value}\"").ValueText;
                meaning = known.Length > 0 && known[0] != AsmLine.Hole ? known : escape.Value;
            }
            result.Append(meaning);
            // An escape may stand for two characters; both are at its place.
            places.AddRange(Enumerable.Repeat(value.SpanStart + at, meaning.Length));
            at += length;
        }
        places.Add(value.SpanStart + end);
        return (result.ToString(), [.. places]);
    }

    /// <summary>Reads a list of instruction names from this assembly.</summary>
    /// <param name="cpu">x64 or arm64.</param><param name="mark">The sign in front of the wanted names; all of them when it is empty.</param>
    /// <returns>The names, without a sign.</returns>
    private static HashSet<string> Names(string cpu, string mark = "")
    {
        using var reader = new StreamReader(typeof(AsmText).Assembly.GetManifestResourceStream(cpu)!);
        return [.. reader.ReadToEnd().Split('\n').Select(name => name.Trim()).Where(name => name.Length > 0 && name.StartsWith(mark, StringComparison.Ordinal)).Select(name => name.TrimStart('+'))];
    }
}
