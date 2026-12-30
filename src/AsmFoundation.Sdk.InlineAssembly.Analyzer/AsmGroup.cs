using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>Blocks that stand one after the other: the same work for several systems, and the question behind them whether any of it ran.</summary>
/// <remarks>
/// Blocks under different words are the same work, so of them each system runs one: the closest. A word that comes a second time
/// begins a new piece of work, which runs after the first: <c>asm.x64 = A; asm.arm64 = B; asm.x64 = C;</c> is A and then C on x64.
/// <para>
/// <c>asm.skipped</c> means the blocks right above it and nothing else. That keeps it readable, and it lets the build
/// step replace it by a constant of the process.
/// </para>
/// </remarks>
public sealed class AsmGroup
{
    /// <summary>The blocks, in the file's order. Never empty.</summary>
    public IReadOnlyList<AssignmentExpressionSyntax> Blocks { get; }

    /// <summary>The same blocks, parted into the pieces of work: in each of them no word stands twice, and a system runs one block of it at most.</summary>
    public IReadOnlyList<IReadOnlyList<AssignmentExpressionSyntax>> Works { get; }

    /// <summary>The statement behind the last block, or null at the end of the braces and behind a block that is all of its method.</summary>
    public StatementSyntax? Next { get; }

    /// <summary>Whether the statement behind the blocks asks <c>asm.skipped</c>, so that its author has thought of the systems without a text.</summary>
    public bool Asked => Next is not null && Next.DescendantNodesAndSelf().Any(n => n is ExpressionSyntax e && AsmSpelling.IsSkipped(e));

    /// <summary>Parts blocks that stand together into pieces of work.</summary>
    /// <param name="blocks">The blocks, in the file's order.</param>
    /// <param name="next">What stands behind them.</param>
    private AsmGroup(IReadOnlyList<AssignmentExpressionSyntax> blocks, StatementSyntax? next)
    {
        Blocks = blocks;
        Next = next;
        var works = new List<List<AssignmentExpressionSyntax>>();
        foreach (AssignmentExpressionSyntax block in Blocks)
        {
            if (works.Count == 0 || works[works.Count - 1].Any(other => AsmSpelling.Of(other) == AsmSpelling.Of(block))) works.Add([]);
            works[works.Count - 1].Add(block);
        }
        Works = works;
    }

    /// <summary>Collects the run of blocks around one of them.</summary>
    /// <param name="around">All statements of the same braces.</param>
    /// <param name="index">A block among them.</param>
    /// <returns>The group.</returns>
    private static AsmGroup Run(IReadOnlyList<StatementSyntax> around, int index)
    {
        int first = index, last = index;
        while (first > 0 && AsmSpelling.Block(around[first - 1]) is not null) first--;
        while (last + 1 < around.Count && AsmSpelling.Block(around[last + 1]) is not null) last++;
        return new AsmGroup([.. around.Skip(first).Take(last - first + 1).Select(s => AsmSpelling.Block(s)!)], last + 1 < around.Count ? around[last + 1] : null);
    }

    /// <summary>The group that a block belongs to.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The group; at least the block itself, and nothing else where the block is all of its method: <c>=> asm = "..."</c>.</returns>
    public static AsmGroup Of(AssignmentExpressionSyntax block)
    {
        if (block.Parent is not ExpressionStatementSyntax statement) return new AsmGroup([block], null);
        IReadOnlyList<StatementSyntax> around = Around(statement);
        return Run(around, Index(around, statement));
    }

    /// <summary>The group that an <c>asm.skipped</c> asks about.</summary>
    /// <param name="skipped">The question, anywhere inside a statement.</param>
    /// <returns>The blocks right above the statement, or null where there are none and the question has no meaning.</returns>
    public static AsmGroup? Above(ExpressionSyntax skipped)
    {
        foreach (StatementSyntax statement in skipped.Ancestors().OfType<StatementSyntax>())
        {
            IReadOnlyList<StatementSyntax> around = Around(statement);
            int index = Index(around, statement);
            if (index > 0 && AsmSpelling.Block(around[index - 1]) is not null) return Run(around, index - 1);
        }
        return null;
    }

    /// <summary>The systems on which a block runs: those that no closer block of the same work is there for.</summary>
    /// <param name="block">One of <see cref="Blocks"/>.</param>
    /// <returns>The systems, none when all of them have a closer one.</returns>
    public IReadOnlyList<AsmSystem> Systems(AssignmentExpressionSyntax block)
    {
        IReadOnlyList<AssignmentExpressionSyntax> work = Works.First(w => w.Contains(block));
        AsmTarget target = AsmSpelling.Of(block);
        return [.. AsmSpelling.Systems.Where(system => AsmSpelling.Closeness(target, system) is > 0 and int own && work.All(other => AsmSpelling.Closeness(AsmSpelling.Of(other), system) <= own))];
    }

    /// <summary>The systems on which a value is asked for: those that no closer text is there for in the same chain of ??.</summary>
    /// <remarks>
    /// As with blocks the order means nothing: in <c>asm["A"] ?? asm.arm64["B"] ?? C#</c> ARM64 gets B. Everywhere else A is null then, or B. Of two texts under the
    /// same word the first one has an answer, and nobody ever asks the second.
    /// </remarks>
    /// <param name="value">An indexer that is spelled like a value: <c>asm["..."]</c>.</param>
    /// <returns>The systems, none when all of them have another text.</returns>
    public static IReadOnlyList<AsmSystem> Systems(ElementAccessExpressionSyntax value)
    {
        var chain = new List<ElementAccessExpressionSyntax>();
        Collect(AsmText.Chain(value));
        int place = chain.IndexOf(value);
        AsmTarget target = AsmSpelling.Target(value.Expression)!.Value;
        return [.. AsmSpelling.Systems.Where(system => AsmSpelling.Closeness(target, system) is > 0 and int own
            && chain.Select((other, i) => (Closeness: AsmSpelling.Closeness(AsmSpelling.Target(other.Expression)!.Value, system), Place: i)).All(o => o.Closeness < own || (o.Closeness == own && o.Place >= place)))];

        // Only what stands between the ?? itself: a text inside a condition or a call may never be asked.
        void Collect(ExpressionSyntax part)
        {
            while (part is ParenthesizedExpressionSyntax inner) part = inner.Expression;
            if (part is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } two)
            {
                Collect(two.Left);
                Collect(two.Right);
            }
            else if (part is ElementAccessExpressionSyntax { ArgumentList.Arguments.Count: 1 } one && AsmSpelling.Target(one.Expression) is not null) chain.Add(one);
        }
    }

    /// <summary>Whether a system has a text in one piece of work.</summary>
    /// <param name="work">One of <see cref="Works"/>.</param><param name="system">The system.</param>
    /// <returns>False where nothing of it runs there.</returns>
    public static bool Covers(IReadOnlyList<AssignmentExpressionSyntax> work, AsmSystem system) => work.Any(block => AsmSpelling.Closeness(AsmSpelling.Of(block), system) > 0);

    /// <summary>Whether the method around a part of it yields.</summary>
    /// <param name="part">A statement or an expression.</param><returns>True for an iterator: no ret can end it, and C# takes no address of its variables.</returns>
    public static bool IsIterator(SyntaxNode part)
    {
        SyntaxNode? home = part.Ancestors().FirstOrDefault(IsHome);
        return home?.DescendantNodes(n => n == home || !IsHome(n)).Any(n => n is YieldStatementSyntax) == true;
    }

    /// <summary>Whether a part of the file is a method of any kind, so that nothing outside of it repeats or yields what is inside.</summary>
    /// <param name="node">Any part.</param>
    /// <returns>True for methods, constructors, operators, local functions, lambdas, and the halves of a property.</returns>
    public static bool IsHome(SyntaxNode node) => node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax;

    /// <summary>All statements that stand beside one.</summary>
    /// <param name="statement">Any statement.</param>
    /// <returns>Those of the same braces, of the same case, or of the program itself; the statement alone behind an if without braces.</returns>
    private static IReadOnlyList<StatementSyntax> Around(StatementSyntax statement) => statement.Parent switch
    {
        // The cast gives all arms their type. Without it [statement] would become Roslyn's own immutable list, and stay empty.
        BlockSyntax block => (IReadOnlyList<StatementSyntax>)block.Statements,
        SwitchSectionSyntax section => section.Statements,
        GlobalStatementSyntax { Parent: CompilationUnitSyntax program } => [.. program.Members.OfType<GlobalStatementSyntax>().Select(g => g.Statement)],
        _ => [statement],
    };

    /// <summary>A statement's place among its neighbours.</summary>
    /// <param name="around">The neighbours, itself included.</param>
    /// <param name="statement">The statement.</param>
    /// <returns>Its index.</returns>
    private static int Index(IReadOnlyList<StatementSyntax> around, StatementSyntax statement) => Enumerable.Range(0, around.Count).First(i => around[i] == statement);
}
