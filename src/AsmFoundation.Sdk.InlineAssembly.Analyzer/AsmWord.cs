using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>What a word of assembly is; the colours, the checks and the completion list all start from it.</summary>
public enum AsmKind
{
    /// <summary>An instruction that the assembler knows, or a prefix such as lock.</summary>
    Instruction,
    /// <summary>A word in an instruction's place that no assembler knows.</summary>
    UnknownInstruction,
    /// <summary>Data, alignment, or a line in NASM's own language.</summary>
    Directive,
    /// <summary>A label, where it is defined and where it is used.</summary>
    Label,
    /// <summary>A register.</summary>
    Register,
    /// <summary>A size, a condition, a shift: a word that belongs to the instruction.</summary>
    Word,
    /// <summary>A number, or a text in quotes among data.</summary>
    Number,
    /// <summary>A C# value: a variable by its name, or a hole.</summary>
    Operand,
    /// <summary>A name that the text makes up for the assembler (%define, .req), a macro's parameter, or a word that only the finished macro shows.</summary>
    Name,
    /// <summary>A name that means nothing here.</summary>
    UnknownName,
    /// <summary>A comment, up to the end of its line.</summary>
    Comment,
    /// <summary>A bracket, a comma, a sign: only the colours care.</summary>
    Punctuation,
}

/// <summary>What happens when a text has run.</summary>
public enum AsmFlow
{
    /// <summary>It runs off its end, and the next line of C# goes on.</summary>
    GoesOn,
    /// <summary>Every way through it ends in ret, and the C# method returns there. The C# below is for the other CPUs.</summary>
    Returns,
    /// <summary>Some ways end in ret, others run off the end: a quick answer in assembly, the hard cases in the C# below.</summary>
    Either,
}

/// <summary>One word of a text and its place in the C# file.</summary>
/// <param name="kind">What it is.</param>
/// <param name="span">Its place in the file.</param>
/// <param name="text">Its characters.</param>
/// <param name="line">The line of the text, counted from 0.</param>
/// <param name="at">Where it begins in that line.</param>
/// <param name="operand">Which operand of its instruction it stands in, counted from 0; -1 in front of the operands.</param>
/// <param name="address">True inside brackets or braces, where a register is read or listed instead of written.</param>
/// <param name="instruction">The instruction it belongs to, in lower case, or the macro as the text spells it; empty without one that is known.</param>
/// <param name="written">Whether the instruction may change it.</param>
public readonly struct AsmWord(AsmKind kind, TextSpan span, string text, int line, int at, int operand, bool address, string instruction = "", bool written = false)
{
    /// <summary>What it is.</summary>
    public AsmKind Kind { get; } = kind;
    /// <summary>Its place in the file. In a translated text that is the place of the instruction it was made from, so several words may share one.</summary>
    public TextSpan Span { get; } = span;
    /// <summary>Its characters; for a hole the C# in it, without the braces.</summary>
    public string Text { get; } = text;
    /// <summary>The line of the text, counted from 0.</summary>
    public int Line { get; } = line;
    /// <summary>Where it begins in its line, counted in characters. Together with <see cref="Line"/> it tells one word from another.</summary>
    public int At { get; } = at;
    /// <summary>Which operand of its instruction it stands in; -1 in front of the operands.</summary>
    public int Operand { get; } = operand;
    /// <summary>True inside brackets or braces.</summary>
    public bool Address { get; } = address;
    /// <summary>The instruction it belongs to, in lower case, or the macro as the text spells it; empty without one that is known.</summary>
    public string Instruction { get; } = instruction;
    /// <summary>Whether the instruction may change it. Only registers and C# values ever say yes.</summary>
    public bool Written { get; } = written;

    /// <summary>The same word with the answer to what its instruction does to it, which is known only once the whole line is read.</summary>
    /// <param name="written">Whether the instruction may change it.</param>
    /// <returns>A copy.</returns>
    public AsmWord With(bool written) => new(Kind, Span, Text, Line, At, Operand, Address, Instruction, written);
}

/// <summary>A C# value that a text works with. It has a register of its own while the text runs.</summary>
/// <param name="name">How the text spells it: a variable's name, or a hole's expression.</param>
/// <param name="type">Its type, which decides the kind of register.</param>
/// <param name="symbol">The variable behind it; null for any other expression in a hole.</param>
public sealed class AsmOperand(string name, ITypeSymbol? type, ISymbol? symbol)
{
    /// <summary>How the text spells it, without a hole's braces.</summary>
    public string Name { get; } = name;
    /// <summary>Its type; null while the C# around it does not compile yet.</summary>
    public ITypeSymbol? Type { get; } = type;
    /// <summary>The variable, parameter or field behind it. Without one a change could go nowhere.</summary>
    public ISymbol? Symbol { get; } = symbol;
    /// <summary>The type that is stored: an enum's number, or the type itself.</summary>
    public ITypeSymbol? Stored => Type is INamedTypeSymbol { TypeKind: TypeKind.Enum, EnumUnderlyingType: { } number } ? number : Type;
    /// <summary>True for floating-point values, which live in vector registers.</summary>
    public bool Vector => Type is { SpecialType: SpecialType.System_Single or SpecialType.System_Double };
    /// <summary>Its size in bytes, which names the part of the register: eax for an int, al for a byte. 0 for a type that no register holds.</summary>
    public int Size => Stored switch
    {
        IPointerTypeSymbol or IFunctionPointerTypeSymbol => 8,
        { SpecialType: SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Double } => 8,
        { SpecialType: SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Single } => 4,
        { SpecialType: SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char } => 2,
        { SpecialType: SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Boolean } => 1,
        _ => 0,
    };
    /// <summary>Why C# lets nobody assign it, in words for a message; null for what can be assigned.</summary>
    public string? Fixed => Symbol switch
    {
        ILocalSymbol { IsConst: true } => "a constant",
        ILocalSymbol { IsFixed: true } => "a fixed pointer",
        ILocalSymbol { IsForEach: true } => "a foreach variable",
        ILocalSymbol { IsUsing: true } => "a using variable",
        ILocalSymbol { RefKind: RefKind.In or RefKind.RefReadOnlyParameter } => "a readonly reference",
        IParameterSymbol { RefKind: RefKind.In or RefKind.RefReadOnlyParameter } => "an in parameter",
        IFieldSymbol { IsConst: true } => "a constant",
        IFieldSymbol { IsReadOnly: true } => "a readonly field",
        ILocalSymbol or IParameterSymbol or IFieldSymbol => null,
        IRangeVariableSymbol => "a variable of a query",
        _ => "not a variable",
    };
}
