using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>The word that a text is given to. It says where the text runs, and what is done with it on the way there.</summary>
/// <remarks>
/// The closest word wins: a text for exactly one system is there because somebody wanted that system to have it, whatever
/// stands beside it. So <c>asm = "..."</c> can be written once, and a single system can still get a text of its own.
/// </remarks>
public enum AsmTarget
{
    /// <summary><c>asm</c>: every CPU and every system. x64 assembly as on Linux, translated for Windows and for ARM64.</summary>
    Every,
    /// <summary><c>asm.x64</c>: every system on x64. Written as on Linux, and translated for Windows where that makes a difference.</summary>
    X64,
    /// <summary><c>asm.win_x64</c>: x64 on Windows, as it stands.</summary>
    WindowsX64,
    /// <summary><c>asm.unix_x64</c>: x64 on Linux and macOS, as it stands.</summary>
    UnixX64,
    /// <summary><c>asm.arm64</c>: ARM64 under every system, as it stands.</summary>
    Arm64,
}

/// <summary>How the package's words are spelled in C#. The editor's parts and the build step ask here, so that both find the same texts.</summary>
/// <remarks>
/// The spelling is asked before the meaning: it costs nothing, and nearly everything in a file fails it. What a name means in
/// the C# around it is <see cref="Ours"/>'s question.
/// </remarks>
public static class AsmSpelling
{
    /// <summary>The user-facing class whose property <c>asm</c> is, and the type of that property. Both are compiled into the project.</summary>
    private const string Home = "InlineAssembly", Texts = "AsmTexts";

    /// <summary>The word that an expression spells.</summary>
    /// <param name="place">The left side of an assignment, or what stands in front of an indexer's bracket.</param>
    /// <returns>The word for <c>asm</c> and <c>asm.x64</c> and their kind, also behind the full name of their class; null for everything else.</returns>
    public static AsmTarget? Target(ExpressionSyntax place) => place switch
    {
        IdentifierNameSyntax { Identifier.ValueText: "asm" } or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "asm" } => AsmTarget.Every,
        MemberAccessExpressionSyntax access when Last(access.Expression) == "asm" => access.Name.Identifier.ValueText switch
        {
            "x64" => AsmTarget.X64,
            "win_x64" => AsmTarget.WindowsX64,
            "unix_x64" => AsmTarget.UnixX64,
            "arm64" => AsmTarget.Arm64,
            _ => null,
        },
        _ => null,
    };

    /// <summary>How a word is written in C#.</summary>
    /// <param name="target">The word.</param>
    /// <returns><c>asm</c>, <c>asm.x64</c> and so on.</returns>
    public static string Name(AsmTarget target) => target switch
    {
        AsmTarget.X64 => "asm.x64",
        AsmTarget.WindowsX64 => "asm.win_x64",
        AsmTarget.UnixX64 => "asm.unix_x64",
        AsmTarget.Arm64 => "asm.arm64",
        _ => "asm",
    };

    /// <summary>The word for exactly one system, which wins over all others there.</summary>
    /// <param name="system">The system.</param>
    /// <returns>The word to write when only that system needs a text of its own.</returns>
    public static AsmTarget Closest(AsmSystem system) => system switch { AsmSystem.Windows => AsmTarget.WindowsX64, AsmSystem.SystemV => AsmTarget.UnixX64, _ => AsmTarget.Arm64 };

    /// <summary>How close a word is to a system.</summary>
    /// <param name="target">The word.</param><param name="system">The system.</param>
    /// <returns>3 for the system's own word, 2 for its CPU's, 1 for everybody's; 0 when a text under this word never runs there.</returns>
    public static int Closeness(AsmTarget target, AsmSystem system) => target == Closest(system) ? 3 : target switch
    {
        AsmTarget.X64 => system == AsmSystem.Arm64 ? 0 : 2,
        AsmTarget.Every => 1,
        _ => 0,
    };

    /// <summary>What a system is called in a message.</summary>
    /// <param name="system">The system.</param>
    /// <returns>Words that can follow "on".</returns>
    public static string Place(AsmSystem system) => system switch { AsmSystem.Windows => "Windows", AsmSystem.SystemV => "Linux and macOS", _ => "ARM64" };

    /// <summary>All systems, in the order in which the machine code is stored.</summary>
    public static IReadOnlyList<AsmSystem> Systems { get; } = [AsmSystem.Windows, AsmSystem.SystemV, AsmSystem.Arm64];

    /// <summary>The block of assembly that a statement is, going by its spelling.</summary>
    /// <param name="statement">Any statement.</param>
    /// <returns>The assignment in <c>asm = ...;</c>, <c>asm.x64 = ...;</c> and their kind; null for all others.</returns>
    public static AssignmentExpressionSyntax? Block(StatementSyntax statement) => statement is ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax set } && IsBlock(set) ? set : null;

    /// <summary>Whether an expression is spelled like a block of assembly.</summary>
    /// <param name="expression">Any expression.</param>
    /// <returns>True for <c>asm = ...</c>, <c>asm.x64 = ...</c> and their kind, whatever stands around it.</returns>
    public static bool IsBlock(ExpressionSyntax expression) => expression is AssignmentExpressionSyntax { RawKind: (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.SimpleAssignmentExpression } set && Target(set.Left) is not null;

    /// <summary>The word that a block is given to.</summary>
    /// <param name="block">An assignment for which <see cref="IsBlock"/> is true.</param>
    /// <returns>The word.</returns>
    public static AsmTarget Of(AssignmentExpressionSyntax block) => Target(block.Left)!.Value;

    /// <summary>Whether an expression is spelled like the question for the other CPUs.</summary>
    /// <param name="expression">Any expression.</param>
    /// <returns>True for <c>asm.skipped</c>.</returns>
    public static bool IsSkipped(ExpressionSyntax expression) => expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "skipped" } access && Last(access.Expression) == "asm";

    /// <summary>Whether a name in C# means the package's own word and not something that somebody else has called the same.</summary>
    /// <param name="symbol">What the name means.</param>
    /// <returns>True for the property <c>asm</c> and for the members of its type.</returns>
    public static bool Ours(ISymbol? symbol) => symbol is { ContainingType: { Name: Home or Texts, ContainingNamespace: { Name: "AsmFoundation", ContainingNamespace.IsGlobalNamespace: true } } };

    /// <summary>The last name of a path, so that a full name counts, too.</summary>
    /// <param name="path"><c>asm</c>, or <c>AsmFoundation.InlineAssembly.asm</c>.</param>
    /// <returns>The name behind the last dot; empty for anything that is no path.</returns>
    private static string Last(ExpressionSyntax path) => path switch
    {
        IdentifierNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => "",
    };
}
