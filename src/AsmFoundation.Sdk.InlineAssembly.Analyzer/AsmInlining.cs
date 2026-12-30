using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Finds what keeps a text from standing in the middle of C#'s own machine code.</summary>
/// <remarks>
/// A text is inlined or it does not build: nobody should have to look up which of the two has happened to theirs. .NET may stop a
/// thread at any instruction and then looks into the registers and at the stack, so a text may change only what .NET does not
/// expect to find unchanged at a place behind a call.
/// <para>
/// The build step knows two reasons more, because they show only in the machine code: a text of more than <see cref="Longest"/>
/// bytes, and one that comes out different in another place, as with align.
/// </para>
/// </remarks>
public static class AsmInlining
{
    /// <summary>The longest text, in bytes. The room for it stands in the C# as instructions without a meaning, which cost nothing at run time but space.</summary>
    public const int Longest = 512;

    /// <summary>The first version of C# in which an async method and an iterator may have unsafe code and the address of a local.</summary>
    private const LanguageVersion CSharp13 = (LanguageVersion)1300;

    /// <summary>What speaks against a text on one system.</summary>
    /// <param name="version">The text there. All of its values must have found registers.</param>
    /// <returns>The first reason, or null when the text can stand inside as far as the source shows.</returns>
    public static AsmObstacle? Obstacle(AsmVersion version)
    {
        AsmText text = version.Text!;
        AsmWord first = text.Words.FirstOrDefault(w => w.Kind == AsmKind.Instruction);
        // Nothing runs, so nothing has to stand anywhere.
        if (first.Text is null) return null;
        // x30 has nothing in it behind a call, for .NET's own calls have just used it.
        HashSet<string> kept = [.. version.Plan.Saved.Where(r => r != "x30")];
        if (kept.Count > 0) return Kept(version, kept, first);

        if (text.Statement is not { } statement)
            return text.Stack.Moves ? new AsmObstacle(first, "it moves the stack pointer in the middle of an expression, where .NET cannot follow. Write it as a statement: asm = \"...\";") : Handed(text, first);
        if ((text.Home?.IsAsync == true || AsmGroup.IsIterator(statement)) && statement.SyntaxTree.Options is CSharpParseOptions { LanguageVersion: < CSharp13 })
            return new AsmObstacle(first, "C# allows it in an async method or an iterator since C# 13. Set LangVersion to 13 or later, or put the text into a method of its own");
        if (text.Stack.Moves && statement.Ancestors().TakeWhile(n => !AsmGroup.IsHome(n)).Any(n => n is CatchClauseSyntax or FinallyClauseSyntax))
            return new AsmObstacle(first, "it moves the stack pointer in a catch or finally, where .NET cannot follow. Do that part of the work in the try, or in a method of its own");
        return Handed(text, first);
    }

    /// <summary>Whether somebody else could run a part of the text later.</summary>
    /// <param name="text">The text.</param><param name="first">Its first instruction.</param>
    /// <returns>The reason, or null.</returns>
    private static AsmObstacle? Handed(AsmText text, AsmWord first) => !text.Stack.Handed ? null
        : new AsmObstacle(text.Stack.Taken ?? first, "it gives away the address of one of its own instructions. Whoever runs that later would run the middle of a C# method");

    /// <summary>Says which register is in the way, and what can be done about it.</summary>
    /// <param name="version">The text.</param><param name="kept">The registers that C# may have something in, and that the text or one of its values uses.</param><param name="first">The text's first instruction.</param>
    /// <returns>The reason, at the word that is most likely to be changed.</returns>
    private static AsmObstacle Kept(AsmVersion version, HashSet<string> kept, AsmWord first)
    {
        AsmText text = version.Text!;
        AsmWord named = text.Words.FirstOrDefault(w => w.Kind == AsmKind.Register && kept.Contains(text.Whole(w.Text)));
        if (named.Text is not null) return new AsmObstacle(named, $"C# may have a value of its own in {named.Text}. {Free(version.System)}");

        // cpuid is the known one: it answers in four registers, and rbx is one of them.
        foreach (AsmWord verb in text.Words.Where(w => w.Kind == AsmKind.Instruction))
            if (AsmEffects.Silent(text.X64, verb.Instruction, text.Count(verb.Line)).Writes.FirstOrDefault(kept.Contains) is { } silent)
                return new AsmObstacle(verb, $"{verb.Text} changes {silent}, where C# may have a value of its own{(verb.Instruction == "cpuid" ? ". C# asks the CPU itself: X86Base.CpuId(...)" : "")}");

        // A value on both sides of a call is what people can change: one more variable, or a second text behind the call.
        AsmOperand? late = version.Plan.Places.Where(p => p.Register is not null && kept.Contains(p.Register)).Select(p => p.Operand).FirstOrDefault(o => o is not null && text.Lives.Outlives(o));
        if (late is not null)
            return new AsmObstacle(text.Words.First(w => w.Kind == AsmKind.Operand && w.Text == late.Name), $"'{late.Name}' is needed on both sides of a call, and a called function may change every register that a text may use. Keep it on the stack meanwhile, or do the rest in a second text");
        int own = text.Touched(version.System).Count(r => !AsmPlan.IsVector(r) || kept.Any(AsmPlan.IsVector));
        return new AsmObstacle(first, $"it needs more registers than there are for it: {own} for itself and one for each of {version.Plan.Places.Count} values. {Free(version.System)}");
    }

    /// <summary>The registers that a text may use for itself.</summary>
    /// <param name="system">The system.</param><returns>A sentence with their names.</returns>
    private static string Free(AsmSystem system) => system switch
    {
        AsmSystem.Windows => "Free are rax, rcx, rdx, r8 to r11 and xmm0 to xmm5",
        AsmSystem.SystemV => "Free are rax, rcx, rdx, rsi, rdi, r8 to r11 and xmm0 to xmm15",
        _ => "Free are x0 to x17, v0 to v7 and v16 to v31",
    };
}
