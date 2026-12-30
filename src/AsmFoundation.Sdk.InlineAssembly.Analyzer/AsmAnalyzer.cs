using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Reads the assembly inside C# strings while it is typed and marks what cannot be right.</summary>
/// <remarks>
/// It knows names, not operand forms: the assembler still has the last word when the project builds. What it adds is
/// speed, and the checks that no assembler can make, because they are about the C# around the text: what other CPUs do
/// (ASM0206), what survives from one block to the next (ASM0209), and what a method returns (ASM0210).
/// <para>
/// A text is looked at once as it stands, and once for each system that it runs on: a translation has other registers, and
/// what fits on Linux may not fit on Windows (ASM0219, ASM0221, ASM0222, ASM0291).
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsmAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The property of a diagnostic that carries the words it may have meant, parted by spaces, for the fix.</summary>
    public const string Near = "near";
    /// <summary>The property of a diagnostic that is there when a ret could end the method, so that the fix can offer one.</summary>
    public const string CanReturn = "ret";
    /// <summary>The key of the configuration file that the package's targets add to a real build. There the compiler gets copies without any text, so one that is still there was missed.</summary>
    public const string Built = "asm_inline_built";

    private static readonly DiagnosticDescriptor s_instruction = Rule("ASM0201", "Unknown instruction", "'{0}' is not an instruction of {1}{2}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_name = Rule("ASM0202", "Unknown name", "'{0}' is {1}{2}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_register = Rule("ASM0203", "The register belongs to the system", "x18 belongs to the operating system on Windows and macOS. Use another register.", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_sizes = Rule("ASM0204", "Different sizes", "'{0}' has {1} bits here and '{2}' has {3}, and {4} wants the same on both sides. {5}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_place = Rule("ASM0205", "The text stands where it cannot work", "The text has to be written out where it is used: asm = \"...\"; or asm[\"...\"] ?? C#. {0}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_others = Rule("ASM0206", "Other CPUs", "The C# below runs after this text, too, and {0} has done nothing here. {1}", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_skipped = Rule("ASM0207", "No text above", "asm.skipped asks about the texts right above its statement, and there are none", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_fixed = Rule("ASM0208", "The change is lost", "The text changes '{0}', but {1}: C# keeps the old value", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_unset = Rule("ASM0209", "Nothing has set it yet", "'{0}' reads {1}, and nothing in this text has set {2}. Registers and flags do not survive from one block to the next: keep a value in a C# variable and name it.", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_result = Rule("ASM0210", "No result", "{0} takes its result from {1}, and nothing in this text puts one there", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_return = Rule("ASM0211", "ret cannot end this method", "ret would end {0}, {1}. Let the text run off its end instead, and leave the result in a C# variable.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_doubt = Rule("ASM0212", "Variable or register", "'{0}' is a register, too. Here it means the C# variable.", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_index = Rule("ASM0213", "The index is too narrow", "An address needs 64 bits, and '{0}' has {1} once this text has changed it{2}. Declare it nint.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_moved = Rule("ASM0214", "The stack has moved", "{0} the stack is {1} bytes {2} than {3}. It is the C# function's own: the text has to put back what it takes, and take away what it puts there.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_crooked = Rule("ASM0215", "The stack is no multiple of 16", "Here the stack is {0} bytes {1} than C# left it. A called function expects a multiple of 16 and may crash without it. C# keeps that, so a call needs no change of the stack at all.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_whose = Rule("ASM0216", "Whose ret is it", "Nobody can tell whether this ret ends the text's own subroutine or the C# method. Write it where only one of them gets, and outside of macros.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_cut = Rule("ASM0218", "The result is cut", "{0} holds 64 bits, but the C# behind ?? makes the whole expression {1}, and the upper bits are lost. Give that C# 64 bits, too: 0L, or (long) in front of it.", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_outside = Rule("ASM0219", "The text cannot stand inside", "This text cannot stand in the middle of C#'s own machine code{0}: {1}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_managed = Rule("ASM0220", "A C# function is called", "'{0}' is a C# function, and a text can only call native ones: .NET has to know every place where C# calls C#, or a garbage collection meanwhile ends the process. Call it from C#, above or below the text.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_windows = Rule("ASM0221", "No translation for Windows", "This cannot be translated for Windows: {0}. A text for Windows alone goes into asm.win_x64 beside it.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_arm64 = Rule("ASM0222", "No translation for ARM64", "This cannot be translated for ARM64: {0}. A text for ARM64 alone goes into asm.arm64 beside it; asm.x64 leaves ARM64 to C#.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_part = Rule("ASM0223", "Some systems run only a part", "On {0} this text has nothing to run, but its neighbours have: asm.skipped is false there, and only a part of the work is done. Give it a text for {0}, too, or put C# between the two.", DiagnosticSeverity.Warning);
    private static readonly DiagnosticDescriptor s_below = Rule("ASM0224", "Below the stack pointer", "Windows may write below the stack pointer at any moment. Take the room first: sub rsp, 16, and add rsp, 16 at the end.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_late = Rule("ASM0227", "The build step comes too early for the text", "The build step for assembly runs before the compiler, and {0}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_empty = Rule("ASM0228", "The variable may have no value", "C#'s variable '{0}' may have no value here, and the text reads it. Give it one in C#, where it is declared. A text above does not count, because some CPUs skip it.", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_type = Rule("ASM0290", "No register holds it", "Assembly gets numbers and pointers, and '{0}' is {1}{2}", DiagnosticSeverity.Error);
    private static readonly DiagnosticDescriptor s_many = Rule("ASM0291", "Too many values", "No register is left {0}: {1}", DiagnosticSeverity.Error);

    private static readonly DiagnosticDescriptor s_broken = Rule("ASM0299", "A check has failed", "The check of this text has failed, which is a mistake of the package and not of the text: {0}", DiagnosticSeverity.Warning);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(s_instruction, s_name, s_register, s_sizes, s_place, s_others, s_skipped, s_fixed, s_unset, s_result, s_return, s_doubt, s_index, s_moved, s_crooked, s_whose, s_cut, s_outside, s_managed, s_windows, s_arm64, s_part, s_below, s_late, s_empty, s_type, s_many, s_broken);

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">Never from Roslyn; the check is what analyzers owe their callers.</exception>
    public override void Initialize(AnalysisContext context)
    {
        if (context is null) throw new ArgumentNullException(nameof(context));
        // Generated C# is looked at only for texts that came too late.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(Built, out _))
            {
                // The build step has checked everything else already.
                start.RegisterSyntaxNodeAction(c => Guarded(c, CheckLate), SyntaxKind.IdentifierName);
                return;
            }
            Written(CheckValue, SyntaxKind.StringLiteralExpression, SyntaxKind.InterpolatedStringExpression);
            Written(CheckAssignment, SyntaxKind.SimpleAssignmentExpression);
            Written(CheckSkipped, SyntaxKind.SimpleMemberAccessExpression);
            Written(CheckName, SyntaxKind.IdentifierName);

            // For C# that somebody has written.
            void Written(Action<SyntaxNodeAnalysisContext> check, params SyntaxKind[] kinds) => start.RegisterSyntaxNodeAction(c => { if (!c.IsGeneratedCode) Guarded(c, check); }, kinds);
        });
    }

    /// <summary>Runs one check and says so at the place when the check itself fails.</summary>
    /// <remarks>An editor tells nobody about an analyzer that throws: the marks would just be missing, and a wrong text would look right.</remarks>
    /// <param name="context">The node and where to report.</param>
    /// <param name="check">The check.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static void Guarded(SyntaxNodeAnalysisContext context, Action<SyntaxNodeAnalysisContext> check)
    {
        try { check(context); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            context.ReportDiagnostic(Diagnostic.Create(s_broken, context.Node.GetLocation(), e.ToString().Replace('\r', ' ').Replace('\n', ' ')));
        }
    }

    /// <summary>Checks one string that is a value in an expression. A block is checked as the whole assignment.</summary>
    /// <param name="context">The string and where to report.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static void CheckValue(SyntaxNodeAnalysisContext context)
    {
        if (context.Node.Parent is not ArgumentSyntax || AsmText.Read((ExpressionSyntax)context.Node, context.SemanticModel, context.CancellationToken) is not { } text) return;
        Check(context, text);

        // "long x = asm["..."] ?? 0": an int behind ?? makes an int of everything in front of it, and C# says nothing.
        if (context.Node.Parent.Parent?.Parent is not ElementAccessExpressionSyntax value) return;
        ExpressionSyntax whole = AsmText.Chain(value);
        TypeInfo type = context.SemanticModel.GetTypeInfo(whole, context.CancellationToken);
        AsmWord wide = text.Words.LastOrDefault(w => w.Kind == AsmKind.Register && w.Written && w.Text.Equals(text.X64 ? "rax" : "x0", StringComparison.OrdinalIgnoreCase));
        if (wide.Text is null || whole == value || type.Type is not { } narrow || type.ConvertedType is not { SpecialType: SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr }) return;
        string name = narrow.ToDisplayString();
        if (new AsmOperand("", narrow, null).Size is > 0 and < 8) context.ReportDiagnostic(Diagnostic.Create(s_cut, Place(text, wide), wide.Text, $"{(name[0] == 'i' ? "an" : "a")} {name}"));
    }

    /// <summary>Checks one text.</summary>
    /// <param name="context">Where to report. Its node has to contain all of the text's marks: editors drop the others without a word.</param>
    /// <param name="text">The assembly.</param>
    private static void Check(SyntaxNodeAnalysisContext context, AsmText text)
    {
        Words(context, text);
        Registers(context, text);
        Unassigned(context, text);
        Stack(context, text);
        if (text.Block) Surroundings(context, text);
        else Value(context, text);
        // One that nobody has written yet, or that has mistakes already, needs no advice about other systems.
        if (Sizes(context, text) && text.Words.Any(w => w.Kind == AsmKind.Instruction) && !text.Words.Any(w => w.Kind is AsmKind.UnknownInstruction or AsmKind.UnknownName)) Versions(context, text);
        foreach (AsmOperand operand in text.Operands.Where(o => o.Type is not null and not IErrorTypeSymbol && o.Size == 0))
        {
            string hint = operand.Type is IArrayTypeSymbol or { Name: "Span" or "ReadOnlySpan" or "String" } ? ". Pin it with fixed, and use the pointer" : operand.Type!.IsUnmanagedType ? ". Use its address" : "";
            context.ReportDiagnostic(Diagnostic.Create(s_type, Place(text, First(text, operand)), operand.Name, operand.Type!.ToMinimalDisplayString(context.SemanticModel, text.Value.SpanStart), hint));
        }
    }

    /// <summary>Marks a variable without a value that the text reads. To C# nobody reads it, so the compiler could only say it in a build, and there about C# that nobody has written.</summary>
    /// <param name="context">Where to report.</param><param name="text">The assembly.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static void Unassigned(SyntaxNodeAnalysisContext context, AsmText text)
    {
        // A variable in a hole is read by C# itself, which says so itself.
        if (!text.Plain) return;
        AsmOperand[] open = [.. text.Operands.Where(o => Open(o.Symbol) && text.Needs(o))];
        // Asked only now, because this goes through the whole method, and nearly every variable gets a value where it is declared.
        if (open.Length == 0 || context.SemanticModel.AnalyzeDataFlow((ExpressionSyntax?)text.Assignment ?? text.Value) is not { Succeeded: true } flow) return;
        foreach (AsmOperand operand in open.Where(o => !flow.DefinitelyAssignedOnEntry.Contains(o.Symbol!, SymbolEqualityComparer.Default)))
            context.ReportDiagnostic(Diagnostic.Create(s_empty, Place(text, First(text, operand)), operand.Name));

        // Whether it is declared without a value, and in the function that the text stands in. What a variable from outside holds in a local function is decided where that is called, and there C# looks at it.
        bool Open(ISymbol? symbol) => symbol is IParameterSymbol { RefKind: RefKind.Out } || (symbol is ILocalSymbol { IsConst: false }
            && symbol.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(context.CancellationToken) is VariableDeclaratorSyntax { Initializer: null, Parent.Parent: LocalDeclarationStatementSyntax } declared
            && !text.Value.Ancestors().TakeWhile(n => !n.Span.Contains(declared.Span)).Any(n => n is LocalFunctionStatementSyntax));
    }

    /// <summary>x64: instructions whose first two operands have the same size.</summary>
    private static readonly Regex s_x64Even = new("^(mov|add|adc|sub|sbb|and|or|xor|cmp|test|xchg|xadd|cmpxchg|imul|cmov\\w+|bs[fr]|popcnt|[lt]zcnt|bt[src]?|sh[lr]d)$");
    /// <summary>ARM64: instructions whose integer registers are all w or all x.</summary>
    private static readonly Regex s_arm64Even = new("^(mov|mvn|negs?|adds?|subs?|ands?|or[rn]|eo[rn]|bics?|cm[pn]|ccm[pn]|tst|mul|mneg|m(add|sub)|[su]div|cs(el|inc|inv|neg)|c(inc|inv|neg)|ls[lr]|asr|ror|cl[zs]|rbit|rev|(adc|sbc)s?|extr|bfi|bfxil|[su]bf(x|iz))$");

    /// <summary>Marks operands of different size. In plain assembly their names show it (eax, cx); a C# variable does not, and the assembler would only speak of a wrong combination.</summary>
    /// <param name="context">Where to report.</param><param name="text">The assembly.</param>
    /// <returns>True when there was nothing to report.</returns>
    private static bool Sizes(SyntaxNodeAnalysisContext context, AsmText text)
    {
        bool fine = true;
        // What stands in a macro has its size only where the macro is used.
        foreach (IGrouping<int, AsmWord> line in text.Words.GroupBy(w => w.Line).Where(l => !text.Own(l.Key)))
        {
            AsmWord verb = line.LastOrDefault(w => w.Kind == AsmKind.Instruction && w.Operand < 0);
            if (verb.Text is null || !(text.X64 ? s_x64Even : s_arm64Even).IsMatch(verb.Instruction)) continue;
            // "add x0, x1, w2, sxtw" says itself what happens to the narrow one.
            if (!text.X64 && line.Any(w => w.Kind == AsmKind.Word && Regex.IsMatch(w.Text, "^[su]xt[bhwx]$", RegexOptions.IgnoreCase))) continue;
            List<(AsmWord Word, int Bytes)> sized = [.. line.Where(w => !w.Address && w.Operand >= 0 && (!text.X64 || w.Operand < 2)).Select(w => (w, Bytes(w))).Where(s => s.Item2 > 0)];
            int other = sized.FindIndex(s => s.Bytes != sized[0].Bytes);
            if (other < 0) continue;
            fine = false;
            (AsmWord a, int wide) = sized[0];
            (AsmWord b, int narrow) = sized[other];
            context.ReportDiagnostic(Diagnostic.Create(s_sizes, Place(text, b), b.Text, 8 * narrow, a.Text, 8 * wide, verb.Text, (text.X64, wide > narrow) switch
            {
                (true, true) when wide == 8 && narrow == 4 => $"movsxd makes it 64 bits wide and keeps its sign; a number without one only needs mov eax, {b.Text}, which clears the upper half of rax.",
                (true, true) => $"movsx makes it wider and keeps its sign, movzx does it for a number without one.",
                (true, false) => $"Take it into a register first: mov {AsmPlan.Part("rax", narrow)}, {b.Text}. Then {AsmPlan.Part("rax", wide)} is its lower part.",
                (false, true) => $"Say how to make it wider: sxtw x9, {b.Text}. Behind add, sub and cmp it can stand there: {b.Text}, sxtw.",
                _ => $"Take it into a register first: mov x9, {b.Text}. Then w9 is its lower half.",
            }));
        }
        return fine;

        // A memory operand has a size only when somebody has written one in front of it: dword [p].
        int Bytes(AsmWord word) => word.Kind switch
        {
            AsmKind.Register => text.Bytes(word.Text),
            AsmKind.Operand when text.Named(word) is { Vector: false, Size: > 0 and var size } => text.X64 ? size : Math.Max(4, size),
            AsmKind.Word when text.X64 => word.Text.ToLowerInvariant() switch { "byte" => 1, "word" => 2, "dword" => 4, "qword" => 8, _ => 0 },
            _ => 0,
        };
    }

    /// <summary>Checks a value: what it leaves for C#, and that nothing is expected back which cannot come.</summary>
    /// <param name="context">Where to report.</param><param name="text">The value's text.</param>
    private static void Value(SyntaxNodeAnalysisContext context, AsmText text)
    {
        // An expression gets its value the way a method gets its result. An empty text is one that somebody is about to type.
        if (text.Words.Count > 0 && !text.Words.Any(w => w.Kind == AsmKind.UnknownInstruction) && !Sets(text, text.Answer))
            context.ReportDiagnostic(Diagnostic.Create(s_result, Place(text, text.Words[0]), "The expression", Result(text, text.Answer)));
        // In a hole stands a value, and everybody expects a copy. A name looks like the variable itself.
        if (!text.Plain) return;
        foreach (AsmOperand operand in text.Operands)
            foreach (AsmWord word in text.Words.Where(w => w.Kind == AsmKind.Operand && w.Text == operand.Name && text.Certain(w)).Take(1))
                context.ReportDiagnostic(Diagnostic.Create(s_fixed, Place(text, word), operand.Name, "a text in an expression has only a copy of it and gives back one value"));
    }

    /// <summary>Checks a block. It has to be a statement, or all of a method, with its text in place: the build step reads the source and knows no values.</summary>
    /// <param name="context">An assignment and where to report.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static void CheckAssignment(SyntaxNodeAnalysisContext context)
    {
        var set = (AssignmentExpressionSyntax)context.Node;
        if (AsmSpelling.Target(set.Left) is null || !AsmSpelling.Ours(context.SemanticModel.GetSymbolInfo(set.Left, context.CancellationToken).Symbol)) return;
        AsmText? text = AsmText.Read(set.Right, context.SemanticModel, context.CancellationToken);
        string? wrong = !AsmText.IsText(set.Right) ? "The build step reads the source and does not know what a constant or a method holds."
            : set.Ancestors().Any(n => n is InterpolatedStringExpressionSyntax other && AsmText.Read(other, context.SemanticModel, context.CancellationToken) is not null) ? "It stands in a hole of another text. Do this first, and name the result in the hole."
            : text is not { Assignment: null } ? null : set.Parent is LambdaExpressionSyntax ? "Here C# wants the lambda to have a result. Put the text into braces: () => { asm = \"...\"; }." : "Here it is part of an expression. Give it a line of its own.";
        if (wrong is not null) context.ReportDiagnostic(Diagnostic.Create(s_place, set.GetLocation(), wrong));
        if (text is not null) Check(context, text);
    }

    /// <summary>asm.skipped has a meaning only behind blocks.</summary>
    /// <param name="context">A member access and where to report.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static void CheckSkipped(SyntaxNodeAnalysisContext context)
    {
        var access = (ExpressionSyntax)context.Node;
        if (AsmSpelling.IsSkipped(access) && AsmSpelling.Ours(context.SemanticModel.GetSymbolInfo(access, context.CancellationToken).Symbol) && AsmGroup.Above(access) is null)
            context.ReportDiagnostic(Diagnostic.Create(s_skipped, access.GetLocation()));
    }

    /// <summary>The word asm means something only where the build step finds it: in front of a text, or in one of the questions.</summary>
    /// <remarks>Without this a text in a constant would be no error at all: the value would be null, and the program would always take the C# behind it.</remarks>
    /// <param name="context">A name and where to report.</param>
    /// <exception cref="OperationCanceledException">The editor no longer needs the answer.</exception>
    private static void CheckName(SyntaxNodeAnalysisContext context)
    {
        if (Word(context) is not { } word || word.Parent is AssignmentExpressionSyntax set && set.Left == word) return;
        string wrong = word.Parent is not ElementAccessExpressionSyntax access || access.Expression != word ? "Here nobody gives it a text."
            : access.ArgumentList.Arguments.Count == 1 && AsmText.IsText(access.ArgumentList.Arguments[0].Expression) ? "" : "The build step reads the source and does not know what a constant or a method holds.";
        if (wrong.Length > 0) context.ReportDiagnostic(Diagnostic.Create(s_place, (word.Parent is ElementAccessExpressionSyntax ? word.Parent : word).GetLocation(), wrong));
    }

    /// <summary>In a real build every text has become machine code before the compiler starts. One that it still sees would do nothing, or throw.</summary>
    /// <param name="context">A name and where to report.</param>
    /// <exception cref="OperationCanceledException">Nobody needs the answer any more.</exception>
    private static void CheckLate(SyntaxNodeAnalysisContext context)
    {
        if (Word(context)?.Parent is not { } text || text is not (AssignmentExpressionSyntax or ElementAccessExpressionSyntax)) return;
        ExpressionSyntax? value = text is AssignmentExpressionSyntax set ? set.Right : ((ElementAccessExpressionSyntax)text).ArgumentList.Arguments.FirstOrDefault()?.Expression;
        // The step leaves a text alone when C# does not know the type of a value in it. If that is still so, it is a mistake in the C#, and the compiler names it.
        if (value is not null && AsmText.Read(value, context.SemanticModel, context.CancellationToken) is { } read && read.Operands.Any(o => o.Size == 0)) return;
        context.ReportDiagnostic(Diagnostic.Create(s_late, text.GetLocation(), context.IsGeneratedCode
            ? "a source generator has written the C# around this text only now, as it does for .razor and .cshtml files. Put the method into a .cs file; for a component that is Name.razor.cs, the other half of its class."
            : "a source generator has written the type of a value in this text only now. Declare the variable with a type of C# itself, such as int."));
    }

    /// <summary>The word that a text can be given to, when a name is a part of one.</summary>
    /// <param name="context">Any name.</param>
    /// <returns><c>asm</c>, or <c>asm.x64</c> and its kind, with the full name that may stand in front of it; null for all other names, and for the questions <c>asm.skipped</c> and <c>asm.running</c>.</returns>
    /// <exception cref="OperationCanceledException">Nobody needs the answer any more.</exception>
    private static ExpressionSyntax? Word(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not IdentifierNameSyntax { Identifier.ValueText: "asm" } name || !AsmSpelling.Ours(context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol)) return null;
        ExpressionSyntax word = name.Parent is MemberAccessExpressionSyntax whole && whole.Name == name ? whole : name;
        return word.Parent is not MemberAccessExpressionSyntax one || one.Expression != word ? word : one.Name.Identifier.ValueText is "skipped" or "running" ? null : one;
    }

    /// <summary>Marks words that mean nothing, and words that mean two things.</summary>
    /// <param name="context">Where to report.</param><param name="text">The assembly.</param>
    private static void Words(SyntaxNodeAnalysisContext context, AsmText text)
    {
        string[]? names = null;
        foreach (AsmWord word in text.Words)
        {
            if (word.Kind == AsmKind.UnknownInstruction) Report(s_instruction, word, Suggest(word.Text, text.Defined.Concat(text.Instructions)), word.Text, text.X64 ? "x64" : "ARM64");
            if (word.Kind != AsmKind.UnknownName) continue;
            // In a text with holes the values are C#, which C# itself checks; only a plain block names them.
            names ??= text.Plain ? [.. text.Reach().Select(o => o.Name)] : [];
            // After a rename C# has a variable that the text does not know, and the text a name that C# does not know.
            string[] unused = [.. names.Where(o => !text.Words.Any(w => w.Kind == AsmKind.Operand && w.Text == o))];
            Report(s_name, word, [.. Suggest(word.Text, names.Concat(text.Labels).Concat(text.Defined)).Concat(unused.Length == 1 ? unused : []).Distinct().Take(3)], word.Text, "no register, no label of this text and no " + (text.Plain ? "C# variable above it" : "hole in braces"));
        }
        foreach (AsmWord word in text.Words.Where(w => w.Kind == AsmKind.Label && w.Operand >= 0 && text.Stack.Misses(w)))
            Report(s_name, word, [.. text.Labels.Where(l => l != word.Text && l.EndsWith(word.Text, StringComparison.Ordinal)).Take(3)], word.Text,
                word.Text[0] == '.' ? "no label here: a name with a dot belongs to the last label without one" : $"no label here: no '{word.Text.Substring(0, word.Text.Length - 1)}:' stands {(word.Text.EndsWith("b", StringComparison.Ordinal) ? "in front of" : "behind")} this line");
        foreach (AsmWord word in text.Doubtful) context.ReportDiagnostic(Diagnostic.Create(s_doubt, Place(text, word), word.Text));
        // The type is all there is to go by: in an nint, or behind an address in memory, there may be any function.
        foreach (AsmWord word in text.Words.Where(w => w.Kind == AsmKind.Operand && w.Operand == 0 && !w.Address && (AsmEffects.Calls(text.X64, w.Instruction) || AsmEffects.Leaves(text.X64, w.Instruction))
            && text.Named(w)?.Type is IFunctionPointerTypeSymbol { Signature.CallingConvention: System.Reflection.Metadata.SignatureCallingConvention.Default }))
            context.ReportDiagnostic(Diagnostic.Create(s_managed, Place(text, word), word.Text));
        // One mark a variable: the text has to be thought over as a whole then, not word by word.
        foreach (AsmWord word in text.Words.Where(w => w.Kind == AsmKind.Operand && w.Address && text.Named(w) is { Size: > 0 and < 8 } o && text.Changes(o) && text.Width(w, o) < 8 && Beside(w)).GroupBy(w => w.Text).Select(g => g.First()))
            context.ReportDiagnostic(Diagnostic.Create(s_index, Place(text, word), word.Text, $"{8 * text.Named(word)!.Size} bits",
                text.Words.Any(w => w.Text == word.Text && text.Certain(w)) ? "" : ", which a macro or a name of its own may do"));

        // On ARM64 a narrow index is fine where the address says how to extend it; on x64 where all of the address is narrow.
        bool Beside(AsmWord word)
        {
            List<AsmWord> line = [.. text.Words.Where(w => w.Line == word.Line && w.Span.Start >= word.Span.Start)];
            if (!text.X64) return !(line.Count > 2 && Regex.IsMatch(line[2].Text, "^[su]xtw$", RegexOptions.IgnoreCase));
            return text.Words.Any(w => w.Line == word.Line && w.Address && (w.Kind == AsmKind.Register ? text.Whole(w.Text) == w.Text.ToLowerInvariant() : w.Kind == AsmKind.Operand && text.Named(w) is { Size: 8 }));
        }

        void Report(DiagnosticDescriptor what, AsmWord word, IReadOnlyList<string> near, params string[] details) => context.ReportDiagnostic(Diagnostic.Create(what, Place(text, word),
            ImmutableDictionary<string, string?>.Empty.Add(Near, string.Join(" ", near)), [.. details, near.Count == 0 ? "" : $"; did you mean {string.Join(" or ", near)}?"]));
    }

    /// <summary>Follows the registers from the first line on: what is read before anything set it, and whether there is room for all values.</summary>
    /// <param name="context">Where to report.</param><param name="text">The assembly.</param>
    private static void Registers(SyntaxNodeAnalysisContext context, AsmText text)
    {
        foreach (AsmWord word in text.Words.Where(w => !text.X64 && w.Kind == AsmKind.Register && text.Whole(w.Text) == "x18")) context.ReportDiagnostic(Diagnostic.Create(s_register, Place(text, word)));

        // Up to the first jump that is always taken: below it the lines no longer run in the order in which they stand.
        // What a macro does shows only where it is used, and a name of the text's own may stand for a register: all of theirs count as set.
        HashSet<string> set = [.. text.Unsaid, .. text.Words.Where(w => w.Kind == AsmKind.Register && text.Own(w.Line)).Select(w => text.Whole(w.Text))];
        AsmWord[] steps = [.. text.Words.Where(w => w.Kind == AsmKind.Instruction && text.Own(w.Line))];
        bool flags = steps.Length > 0, leaves = steps.Any(w => AsmEffects.Ends(text.X64, w.Instruction) || AsmEffects.Jumps(text.X64, w.Instruction));
        foreach (IGrouping<int, AsmWord> line in text.Words.GroupBy(w => w.Line).Where(l => !text.Definition(l.Key)))
        {
            foreach (AsmWord verb in line.Where(w => w.Kind == AsmKind.Instruction))
            {
                string instruction = verb.Instruction;
                if (AsmEffects.ReadsFlags(text.X64, instruction) && !flags) { Report(verb, instruction, "the flags", "them"); flags = true; }
                // "rep ret" repeats nothing: the prefix was there for the size of an old CPU's jumps.
                (IReadOnlyList<string> reads, IReadOnlyList<string> writes) = line.Any(text.Returns) ? ([], []) : AsmEffects.Silent(text.X64, instruction, text.Count(line.Key));
                foreach (string register in reads.Where(r => Matters(r) && !(r == "rdx" && Bytes(line)))) if (set.Add(register)) Report(verb, instruction, register, "it");
                List<AsmWord> own = [.. line.Where(w => w.Kind == AsmKind.Register && w.Instruction == instruction)];
                // xor eax, eax and its kin give the same result whatever was there.
                bool same = own.Count >= 2 && own.All(w => text.Whole(w.Text) == text.Whole(own[0].Text)) && Regex.IsMatch(instruction, "^(xor|sub|sbb|eor|sbcs?|v?p?xor[pdq]?[sd]?|v?pcmpeq[bwdq]|v?psub[bwdq])$");
                foreach (AsmWord word in own)
                {
                    string whole = text.Whole(word.Text);
                    // What is written first is not read; only for a few common instructions is it sure that they do both.
                    bool read = word.Address ? !AsmPlan.IsVector(whole) : !word.Written || (text.X64 && word.Operand == 0 && Regex.IsMatch(instruction, "^(add|sub|adc|sbb|and|or|xor|sh[lr]|sa[lr]|ro[lr]|inc|dec|neg|not|bswap)$"))
                        || (instruction == "imul" && word.Operand == 0 && text.Count(line.Key) == 2);
                    // Saving a register reads what the caller has in it; that is the point. A single one is saved with str on ARM64: [sp, #-16]!
                    bool saves = Regex.IsMatch(instruction, "^(push|st[np]?p)$") || (instruction == "str" && line.Any(w => w.Address && w.Written && text.Whole(w.Text) == "sp"));
                    if (read && !same && Matters(whole) && !saves && set.Add(whole)) Report(word, instruction, word.Text, "it");
                }
                // An instruction reads before it writes: in "add w0, w0, w1" the first w0 sets nothing for the second.
                set.UnionWith(own.Select(w => text.Whole(w.Text)));
                set.UnionWith(writes);
                if (writes.Contains("*")) return;
                flags |= AsmEffects.SetsFlags(text.X64, instruction);
                if (AsmEffects.Ends(text.X64, instruction) || (leaves && text.Defined.Contains(instruction))) return;
            }
        }

        // The registers that nobody else needs, and those that values arrive in on some system: who reads one of them expects a
        // value there. The caller's others are read to save them, and there is always something in the stack pointer.
        bool Matters(string register) => text.X64 ? Regex.IsMatch(register, @"^(rax|rcx|rdx|rsi|rdi|r8|r9|r1[01]|xmm[0-5])$") : Regex.IsMatch(register, @"^(x([0-9]|1[0-7])|v([0-7]|1[6-9]|2\d|3[01]))$");
        // A division by a byte takes its number from ax alone.
        bool Bytes(IEnumerable<AsmWord> line) => line.Any(w => w.Operand == 0 && (w.Kind == AsmKind.Operand ? text.Named(w)?.Size == 1 : Regex.IsMatch(w.Text, "^([abcd][lh]|(si|di|bp|sp)l|r\\d+b|byte)$", RegexOptions.IgnoreCase)));
        void Report(AsmWord word, string instruction, string what, string it) => context.ReportDiagnostic(Diagnostic.Create(s_unset, Place(text, word), instruction, what, it));
    }

    /// <summary>Checks that every way through the text leaves the stack where C# has it, and that a called function finds it in order.</summary>
    /// <param name="context">Where to report.</param><param name="text">The assembly.</param>
    private static void Stack(SyntaxNodeAnalysisContext context, AsmText text)
    {
        foreach (AsmShift shift in text.Stack.Shifted)
        {
            string where = shift.Kind switch { AsmShiftKind.End => "At the end of the text", AsmShiftKind.Taken => $"Behind this {shift.Word.Text}", _ => $"At this {shift.Word.Text}" };
            context.ReportDiagnostic(Diagnostic.Create(s_moved, Place(text, shift.Word), where, Math.Abs(shift.Bytes), Side(shift.Bytes), shift.Kind == AsmShiftKind.Subroutine ? "at the subroutine's beginning" : "at the text's beginning"));
        }
        foreach ((AsmWord word, int bytes) in text.Stack.Crooked) context.ReportDiagnostic(Diagnostic.Create(s_crooked, Place(text, word), Math.Abs(bytes), Side(bytes)));
        foreach (AsmWord word in text.Stack.Unclear) context.ReportDiagnostic(Diagnostic.Create(s_whose, Place(text, word)));

        static string Side(int bytes) => bytes > 0 ? "lower" : "higher";
    }

    /// <summary>Checks a text for each system that it runs on: whether it can be translated, whether its values find registers, and whether it can stand inside.</summary>
    /// <param name="context">Where to report.</param><param name="text">The assembly, without unknown words.</param>
    private static void Versions(SyntaxNodeAnalysisContext context, AsmText text)
    {
        IReadOnlyList<AsmVersion> versions = AsmVersion.Of(text);
        // A system is named only where the others have no trouble; otherwise the text itself is the reason.
        bool everywhere = versions.All(v => v.Refusal is null && (v.Plan.Missing is not null || AsmInlining.Obstacle(v) is not null));
        foreach (AsmVersion version in versions)
        {
            if (version.Refusal is { } refusal) context.ReportDiagnostic(Diagnostic.Create(version.System == AsmSystem.Arm64 ? s_arm64 : s_windows, Place(text, refusal.Word), refusal.Why));
            // Once is enough: what is wrong with the text as it stands would come back in every translation of it.
            else if (!Fits(context, version, versions.Count == 1 || everywhere ? "" : $" on {AsmSpelling.Place(version.System)}")) break;
        }
        // Windows interrupts a thread on its own stack, and what lies below the pointer is gone then. The others leave 128 bytes alone.
        if (text.Target == AsmTarget.WindowsX64 && text.Stack.Below is { } below) context.ReportDiagnostic(Diagnostic.Create(s_below, Place(text, below)));
    }

    /// <summary>Checks one version of a text.</summary>
    /// <param name="context">Where to report.</param><param name="version">A version that could be made.</param>
    /// <param name="where">Which system is meant, beginning with a space; empty when it makes no difference.</param>
    /// <returns>True when there was nothing to report.</returns>
    private static bool Fits(SyntaxNodeAnalysisContext context, AsmVersion version, string where)
    {
        AsmText text = version.Text!;
        if (version.Plan.Missing is { } missing)
        {
            context.ReportDiagnostic(Diagnostic.Create(s_many, Place(text, missing.Operand is null ? text.Words[0] : First(text, missing.Operand)),
                (missing.Operand is null ? "for the address of the results" : $"for '{missing.Operand.Name}'") + where,
                missing.Operand is not null && text.Lives.Outlives(missing.Operand) ? "it is needed on both sides of a call, and a called function may change every register that could hold it. Keep it on the stack meanwhile."
                    : $"the text itself uses {text.Touched(version.System).Count}, and {version.Plan.Places.Count} values need one each. Put some of them into a struct or an array and use its address."));
            return false;
        }
        if (AsmInlining.Obstacle(version) is not { } obstacle) return true;
        context.ReportDiagnostic(Diagnostic.Create(s_outside, Place(text, obstacle.Word), where, obstacle.Why));
        return false;
    }

    /// <summary>Checks how a block fits into the C# around it: what follows it, what it returns, and what comes back.</summary>
    /// <param name="context">Where to report.</param><param name="text">The block.</param>
    private static void Surroundings(SyntaxNodeAnalysisContext context, AsmText text)
    {
        // Part of an expression: that has its own message, and nothing below would make sense.
        if (text.Assignment is not { } block) return;

        AsmGroup group = AsmGroup.Of(block);
        if (text.Needed && !group.Asked)
        {
            AsmSystem[] without = [.. AsmSpelling.Systems.Where(s => !group.Works.Any(w => AsmGroup.Covers(w, s)))];
            // Where a neighbour can end the method, the C# below is the same work for those that do not get it from a text. Then nobody may arrive there from here.
            bool mixed = group.Blocks.Any(b => b != block && AsmText.Read(b.Right, context.SemanticModel, context.CancellationToken) is { Needed: false, Flow: not AsmFlow.GoesOn });
            if (without.Length > 0 || mixed)
            {
                // Behind a text that is all of its method there is no C#.
                bool can = block.Parent is StatementSyntax && Refusal(context, text, block) is null;
                context.ReportDiagnostic(Diagnostic.Create(s_others, block.Left.GetLocation(), can ? ImmutableDictionary<string, string?>.Empty.Add(CanReturn, "") : null,
                    without.Length > 0 ? string.Join(" and ", without.Select(AsmSpelling.Place)) : "every other CPU",
                    can ? "End the text with ret if the C# below is the same work for the others; if it is not, write their work behind the texts: if (asm.skipped) ..." : "Write the others' work behind the texts: if (asm.skipped) ..."));
            }
        }
        // One of several pieces of work that stand together. The question behind them is one for all.
        if (group.Works.Count > 1 && group.Works.First(w => w.Contains(block)) is var work && work[0] == block
            && AsmSpelling.Systems.FirstOrDefault(s => !AsmGroup.Covers(work, s) && group.Works.Any(w => AsmGroup.Covers(w, s))) is var missed && !AsmGroup.Covers(work, missed) && group.Works.Any(w => AsmGroup.Covers(w, missed)))
            context.ReportDiagnostic(Diagnostic.Create(s_part, block.Left.GetLocation(), AsmSpelling.Place(missed)));

        if (text.Flow != AsmFlow.Returns)
            // A fixed pointer is left out: walking along pinned memory is what it is for, and nobody expects C#'s own to move.
            foreach (AsmOperand operand in text.Operands.Where(o => o.Fixed is not null && o.Symbol is not ILocalSymbol { IsFixed: true }))
                foreach (AsmWord word in text.Words.Where(w => w.Kind == AsmKind.Operand && w.Text == operand.Name && text.Certain(w)).Take(1))
                    context.ReportDiagnostic(Diagnostic.Create(s_fixed, Place(text, word), operand.Name, $"that is {operand.Fixed}"));

        if (text.Flow == AsmFlow.GoesOn || text.Home is not { } home) return;
        AsmWord end = text.Words.FirstOrDefault(w => w.Kind == AsmKind.Instruction && AsmEffects.Returns(text.X64, w.Instruction));
        // A text that leaves by a jump has no ret to mark.
        if (end.Text is null) end = text.Words[0];
        string who = home.MethodKind switch { MethodKind.AnonymousFunction => "this lambda", MethodKind.PropertyGet or MethodKind.PropertySet => $"'{home.AssociatedSymbol?.Name}'", _ when home.Name.StartsWith("<", StringComparison.Ordinal) => "the program", _ => $"'{home.Name}'" };
        if (Refusal(context, text, block) is { } why) context.ReportDiagnostic(Diagnostic.Create(s_return, Place(text, end), who, why));
        else if (!home.ReturnsVoid && new AsmOperand("", home.ReturnType, null) is { Size: > 0 } result && !text.Words.Any(w => w.Kind == AsmKind.UnknownInstruction) && !Sets(text, result))
            context.ReportDiagnostic(Diagnostic.Create(s_result, Place(text, end), char.ToUpperInvariant(who[0]) + who.Substring(1), Result(text, result)));
    }

    /// <summary>Why no ret can end the method around a block.</summary>
    /// <param name="context">Gives the types' names.</param><param name="text">The block's text.</param><param name="block">The block.</param>
    /// <returns>The reason, to follow the method's name; null when a ret can.</returns>
    private static string? Refusal(SyntaxNodeAnalysisContext context, AsmText text, AssignmentExpressionSyntax block) => text.Home is not { } home ? null
        : home.IsAsync ? "which is async" : AsmGroup.IsIterator(block) ? "which is an iterator" : home.ReturnsByRef || home.ReturnsByRefReadonly ? "which returns a reference"
        : !home.ReturnsVoid && home.ReturnType is not IErrorTypeSymbol && new AsmOperand("", home.ReturnType, null).Size == 0 ? $"which returns {home.ReturnType.ToMinimalDisplayString(context.SemanticModel, text.Value.SpanStart)}" : null;

    /// <summary>The register that a result is expected in.</summary>
    /// <param name="text">Decides the CPU.</param><param name="result">The result, as if it were a value.</param>
    /// <returns>eax, rax, xmm0, w0, x0, s0 or d0.</returns>
    private static string Result(AsmText text, AsmOperand result) => AsmPlan.Part(text.X64 ? result.Vector ? "xmm0" : "rax" : result.Vector ? "v0" : "x0", Math.Max(4, result.Size));

    /// <summary>Whether a text puts anything into the register of the result.</summary>
    /// <param name="text">The text.</param><param name="result">The result, as if it were a value.</param>
    /// <returns>True when some instruction writes it, by name or silently, or may do so inside braces, and when the text ends in a function, whose result it is then.</returns>
    private static bool Sets(AsmText text, AsmOperand result)
    {
        string register = text.Whole(Result(text, result));
        return text.Words.Any(w => w.Kind == AsmKind.Register && (w.Written || (w.Address && AsmPlan.IsVector(register))) && text.Whole(w.Text) == register
            || text.LeavesFor(w)
            || w.Kind == AsmKind.Instruction && AsmEffects.Silent(text.X64, w.Instruction, text.Count(w.Line)).Writes is var writes && (writes.Contains(register) || writes.Contains("*")));
    }

    /// <summary>Where an operand stands first in the text.</summary><param name="text">The text.</param><param name="operand">The operand.</param><returns>The word.</returns>
    private static AsmWord First(AsmText text, AsmOperand operand) => text.Words.First(w => w.Kind == AsmKind.Operand && w.Text == operand.Name);

    /// <summary>A word's place, for a diagnostic.</summary><param name="text">The text.</param><param name="word">The word.</param><returns>The place in the C# file.</returns>
    private static Location Place(AsmText text, AsmWord word) => Location.Create(text.Value.SyntaxTree, word.Span);

    /// <summary>One rule of the category that all of them share.</summary>
    /// <param name="id">Its number.</param><param name="title">Its name.</param><param name="message">What it says, with places for details.</param><param name="severity">How bad it is.</param>
    /// <returns>The rule, switched on.</returns>
    private static DiagnosticDescriptor Rule(string id, string title, string message, DiagnosticSeverity severity) => new(id, title, message, "AsmFoundation.InlineAssembly", severity, true);

    /// <summary>The nearest names to a mistyped one.</summary>
    /// <param name="word">What was typed.</param>
    /// <param name="names">The names that exist.</param>
    /// <returns>At most three, the nearest first.</returns>
    private static IReadOnlyList<string> Suggest(string word, IEnumerable<string> names)
    {
        word = word.ToLowerInvariant();
        string letters = Sorted(word);
        // One letter is one edit away from every other letter, so it says nothing.
        int limit = word.Length < 2 ? 0 : 1 + word.Length / 4;
        // Among equally near ones the same letters in another order come first: they are a slip of the fingers.
        return [.. names.Select(n => (Name: n, Distance: Distance(word, n.ToLowerInvariant()))).Where(n => n.Distance <= limit)
            .OrderBy(n => n.Distance).ThenBy(n => Sorted(n.Name) == letters ? 0 : 1).ThenBy(n => n.Name[0] == word[0] ? 0 : 1)
            .ThenBy(n => n.Name.Length).ThenBy(n => n.Name, StringComparer.Ordinal).Take(3).Select(n => n.Name)];

        static string Sorted(string s) => string.Concat(s.OrderBy(c => c));
    }

    /// <summary>Edits between two words: letters added, dropped, changed or swapped with their neighbour.</summary>
    /// <param name="a">One word.</param>
    /// <param name="b">The other.</param>
    /// <returns>The count; a large number when the lengths alone rule them out.</returns>
    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 2) return 99;
        var table = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) table[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) table[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int best = Math.Min(Math.Min(table[i - 1, j], table[i, j - 1]) + 1, table[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) best = Math.Min(best, table[i - 2, j - 2] + 1);
                table[i, j] = best;
            }
        return table[a.Length, b.Length];
    }
}
