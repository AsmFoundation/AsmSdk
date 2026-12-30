using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Writes the C# that takes a text's place: C#'s variables go in by value, and the changed ones come back as assignments.</summary>
/// <remarks>
/// C# can only say "call this". The call stands in the user's own function, together with the place's key, by which the package
/// finds it again in the machine code and puts the text there (generated/AsmInside.cs). In a process where that is not
/// possible the call stays, and it is a direct one in every build and in every place, so that the text runs on the user's
/// function's stack all the same.
/// <para>
/// The function gets plain values and plain assignments, and no address of one of its variables: the JIT keeps them in
/// registers then. Async methods and iterators, whose code C# moves to another method, take all of that from C# 13 on.
/// </para>
/// </remarks>
internal static class Blocks
{
    /// <summary>The namespace of everything that the build step writes.</summary>
    private const string Generated = "global::AsmFoundation.Generated";

    /// <summary>What stands behind a call: a look whether the runtime wants this thread to stop, for a garbage collection most of the time.</summary>
    /// <remarks>
    /// A collection stops a thread where .NET knows its references, and in a loop of texts that is nowhere: without a look
    /// collections waited up to half a second for a loop of single instructions and seconds for one of long texts, and all
    /// other threads with them. It is what .NET itself writes behind a call of unmanaged code: one comparison with memory.
    /// </remarks>
    private const string Look = $" {Generated}.AsmBlocks.Look();";

    /// <summary>The statement that stands in the C# where the block stood.</summary>
    /// <remarks>One pair of braces around all of it: the block may stand behind an if without any, and an else behind it must stay that if's.</remarks>
    /// <param name="sites">The block's places, one for each CPU, or more where the systems need different C#.</param>
    /// <param name="model">The file's meaning: which variables have a value yet, and what types are called here.</param>
    /// <param name="spell">Writes a hole's expression, which may hold another text.</param>
    /// <param name="read">Writes it where it is evaluated, and is told whether that is the first time: the compiler warns about it only once.</param>
    /// <param name="behind">C# to run behind the block, for a process that none of the texts beside it is for; empty when nobody asks for that.</param>
    /// <returns>One statement, on one line but for what <paramref name="read"/> writes. It does nothing in a process without the block's machine code.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public static string Statement(IEnumerable<Site> sites, SemanticModel model, Func<ExpressionSyntax, string> spell, Func<ExpressionSyntax, bool, string> read, string behind) =>
        $"unsafe {{ {string.Concat(sites.Select((s, i) => Statement(s, model, spell, hole => read(hole, i == 0))))}{behind}}}";

    /// <summary>The C# of a block in one of its places.</summary>
    /// <remarks>
    /// Where the text is called, the pointer passes for one of managed code, because that is what .NET always calls
    /// directly. In front of unmanaged code it puts a stub of its own in debug builds, inside try, and where its profile has
    /// never seen the code running, and the text would run on the stub's stack.
    /// </remarks>
    /// <param name="site">The place, with its key and its room, which are known only after its machine code.</param>
    /// <param name="model">The file's meaning.</param>
    /// <param name="spell">Writes a hole's expression, which may hold another text.</param>
    /// <param name="read">Writes it where it is evaluated.</param>
    /// <returns>One if, with a space behind it.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    private static string Statement(Site site, SemanticModel model, Func<ExpressionSyntax, string> spell, Func<ExpressionSyntax, string> read)
    {
        AsmText text = site.Text;
        DataFlowAnalysis flow = model.AnalyzeDataFlow(text.Assignment!)!;
        string prefix = $"asm{site.Index}_", frame = prefix + "frame";
        ITypeSymbol? result = text.Flow == AsmFlow.GoesOn || text.Home!.ReturnsVoid ? null : text.Home.ReturnType;
        bool either = text.Flow == AsmFlow.Either;
        int count = text.Back.Count, longs = site.Rooms.Longs;

        // What the call itself answers: the method's result after a ret, or the one changed variable.
        string got = prefix + "result", kind = Result(site);
        // Nothing but moves may stand between the key and the call. So whatever takes more is done before: a branch for a bool, a method in a hole.
        AsmOperand[] first = [.. text.Operands.Where(o => o.Symbol is not (ILocalSymbol or IParameterSymbol) || o.Type!.SpecialType == SpecialType.System_Boolean)];
        string before = string.Concat(first.Select((o, i) => $"{(o.Vector ? Keyword(o) : "long")} {prefix}value{i} = {Bits(o, Value(text, o, flow, read))}; ")) + (site.Held && longs > 0 && !site.Bare ? $"long* {prefix}at = {frame}.At; " : "");
        string body = $"{before}{Run(site, kind, got, key => Call(site, text.Operands.Select(o => Array.IndexOf(first, o) is >= 0 and int i ? $"{prefix}value{i}" : Bits(o, Value(text, o, flow, spell))), site.Held ? prefix + "at" : "(long*)&" + frame, key), !site.Bare ? "" : site.Held ? $"{Held(site, frame)} long* {prefix}at = {frame}.At; " : $"{Generated}.AsmFrame{longs} {frame}; ")}{Look}";
        string on = $"{frame}.S{count} != 0";
        // C# may take an address from its variables in a method like any other. Where it moves the code, only a type that cannot be moved has one that lasts.
        string start = longs == 0 || site.Bare ? "" : site.Held ? Held(site, frame) + " " : $"{Generated}.AsmFrame{longs} {frame}; {(either ? $"{frame}.S{count} = 0; " : "")}";

        string end = result is null ? " return;" : $" return {From(result, got)};";
        if (!text.ThroughMemory) body += text.Flow != AsmFlow.GoesOn ? end : text.Back is [AsmOperand one] ? $" {Target(text, one, spell)} = {From(one.Type!, site.Held && one.Vector ? Real(one, got) : got)};" : "";
        else
        {
            string back = string.Concat(text.Back.Select((o, i) => $" {Target(text, o, spell)} = {From(o.Type!, Slot(o, frame, i, site.Held))};"));
            // After a ret the changes are there only when somebody outside waits for them; otherwise nobody may look at them.
            body += either ? text.Back.Any(text.Outlives) ? $"{back} if (!({on})){end}" : $" if (!({on})){end}{back}" : text.Flow == AsmFlow.Returns ? back + end : back;
        }
        return $"if ({Generated}.AsmImage.F{site.Index} != 0) {{ {start}{body} }} ";
    }

    /// <summary>The declaration of a block's local in an async method or an iterator.</summary>
    /// <param name="site">The block.</param><param name="frame">The local's name.</param><returns>A statement.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    private static string Held(Site site, string frame) => $"{Generated}.AsmHeld{site.Rooms.Longs} {frame} = default;";

    /// <summary>What stands in a copy where <c>asm["..."]</c> stands in the file: a call with the values that the text names.</summary>
    /// <remarks>
    /// An expression has no room for "unsafe", and a pointer cannot be called without that. So it calls a method of the package
    /// that has the text's place in it. .NET optimizes that call away, and then the place is in the user's own function.
    /// <para>
    /// To the other analyzers of a project it is a call like any other. Its name is as long as it takes for the call to end where the text ended, so that
    /// everything behind it keeps its column.
    /// </para>
    /// </remarks>
    /// <param name="number">Makes the method's name, which no other value and no question may have.</param>
    /// <param name="length">How many characters the expression has in the file.</param>
    /// <param name="sites">The value's places.</param>
    /// <param name="spell">Writes a hole's expression, which may hold another text.</param>
    /// <param name="harmless">Whether nobody notices that a hole's expression is evaluated.</param>
    /// <returns>
    /// An expression of the type AsmResult?, null in a process without the text's machine code, and the source of what it calls. Such a process
    /// evaluates the holes only where nobody can notice.
    /// </returns>
    public static (string Call, string Members) Value(int number, int length, IReadOnlyList<Site> sites, Func<ExpressionSyntax, string> spell, Func<ExpressionSyntax, bool> harmless)
    {
        const string Answer = "global::AsmFoundation.AsmResult";
        // The versions of a text have the same values, but not always in the same order.
        List<(AsmText Text, AsmOperand Operand)> takes = [.. sites.SelectMany(s => s.Text.Operands.Select(o => (Text: s.Text, Operand: o))).DistinctBy(t => t.Operand.Name)];
        string arguments = string.Join(", ", takes.Select(t => Typed(t.Operand, Target(t.Text, t.Operand, spell))));
        // A method in a hole must not run twice: where no text runs, the C# behind ?? does its work.
        (string skipped, string question) = takes.All(t => t.Text.Plain || harmless(Hole(t.Text, t.Operand))) ? ("", "") : Question(number, 0, sites);
        string head = skipped.Length > 0 ? $"({skipped} ? null : " : "", tail = skipped.Length > 0 ? "))" : ")";
        string name = Called('v', number, length - head.Length - 1 - arguments.Length - tail.Length);
        string member = "        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining), global::System.Diagnostics.StackTraceHidden]\n"
            + $"        internal static {Answer}? {name}({string.Join(", ", takes.Select((t, i) => $"{Keyword(t.Operand)} p{i}"))}) => {string.Concat(sites.Select(Asked))}default({Answer}?);\n";
        return ($"{head}{name}({arguments}{tail}", member + question);

        string Asked(Site site)
        {
            string got = $"AsmBlocks.Look(AsmBlocks.B{site.Index}({string.Join(", ", site.Text.Operands.Select(o => Bits(o, "p" + takes.FindIndex(t => t.Operand.Name == o.Name))))}))";
            // The register's bits, whichever register it is. The conversion behind it turns them back, and the JIT drops both.
            string bits = Result(site) switch { "double" => $"global::System.BitConverter.DoubleToInt64Bits({got})", "float" => $"global::System.BitConverter.SingleToInt32Bits({got})", _ => got };
            return $"AsmImage.F{site.Index} != 0 ? new {Answer}({bits}) : ";
        }
    }

    /// <summary>What stands in a copy where <c>asm.skipped</c> stands in the file: a name of the same length.</summary>
    /// <param name="number">Makes the name, which no other question and no value may have.</param>
    /// <param name="length">How many characters the question has in the file.</param>
    /// <param name="sites">The places of the texts that it asks about.</param>
    /// <returns>An expression of the type bool that the JIT takes for a constant, and the source of what it names.</returns>
    public static (string Name, string Member) Question(int number, int length, IReadOnlyCollection<Site> sites)
    {
        string name = Called('s', number, length);
        return (name, $"        internal static bool {name} {{ [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)] get => {None(sites)}; }}\n");
    }

    /// <summary>The question whether none of some places has machine code in this process.</summary>
    /// <param name="sites">The places.</param><returns>An expression that the JIT takes for a constant.</returns>
    public static string None(IReadOnlyCollection<Site> sites) => sites.Count == 0 ? "true" : string.Join(" && ", sites.Select(s => $"{Generated}.AsmImage.F{s.Index} == 0"));

    /// <summary>The addresses of some places' machine code, put together.</summary>
    /// <param name="sites">The places; one at least.</param><returns>An expression that is 0 in a process with none of them. There is no condition in it, so a tool for test coverage counts none.</returns>
    public static string Any(IEnumerable<Site> sites) => string.Join(" | ", sites.Select(s => $"{Generated}.AsmImage.F{s.Index}"));

    /// <summary>A generated name of a certain length.</summary>
    /// <param name="kind">v for a value, s for a question.</param><param name="number">What tells it from all others.</param>
    /// <param name="length">The length that is wanted. The name gets longer when the number needs that.</param>
    /// <returns>The name. Nobody else's begins like that.</returns>
    private static string Called(char kind, int number, int length) => $"asm_{kind}{number.ToString().PadLeft(Math.Max(0, length - 5), '0')}";

    /// <summary>The statement that stands at the beginning of a function in which a text moves the stack pointer.</summary>
    /// <remarks>
    /// It takes nothing from the stack. But .NET finds its way out of a function with a stackalloc by another register than the
    /// stack pointer, and then it may stop the thread, and look for the way out, while the text has something on the stack.
    /// </remarks>
    /// <param name="number">Makes the name of the variable.</param>
    /// <returns>One statement on one line.</returns>
    public static string Steady(int number) => $"unsafe {{ byte* asm{number}_steady = stackalloc byte[{Generated}.AsmImage.None]; {Generated}.AsmBlocks.Keep(asm{number}_steady); }}";

    /// <summary>The generated method with the place of a value's text, see <see cref="Value(int, int, IReadOnlyList{Site}, Func{ExpressionSyntax, string}, Func{ExpressionSyntax, bool})"/>.</summary>
    /// <remarks>
    /// Until the JIT has optimized the code around it, it is a method of its own, and the text stands in that. So a mistake in the text is an
    /// exception there, too: .NET makes one only of what happens in the middle of its own code. No stack trace shows the method.
    /// </remarks>
    /// <param name="site">A value's place.</param>
    /// <returns>Its source.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public static string Method(Site site)
    {
        string result = Result(site);
        string call = Run(site, result, "r", key => Call(site, site.Text.Operands.Select((_, i) => "p" + i), "(long*)&frame", key), site.Bare ? $"AsmFrame{site.Rooms.Longs} frame; " : "");
        // Inlined by force: otherwise every value makes a detour through a second call.
        return "        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining), global::System.Runtime.CompilerServices.SkipLocalsInit, global::System.Diagnostics.StackTraceHidden]\n"
            + $"        internal static {result} B{site.Index}({string.Join(", ", site.Text.Operands.Select((o, i) => $"{(o.Vector ? Keyword(o) : "long")} p{i}"))}) {{ {call} return r; }}\n";
    }

    /// <summary>The generated method whose call is a place for the text.</summary>
    /// <remarks>
    /// Nobody runs it: the text takes the place of its call. It is there for the calls that look different from what the package
    /// knows. A method and not the pointer itself, because NativeAOT writes two calls for a pointer to managed code, one of them
    /// for generic methods, and a question in front of them. For a method it writes one.
    /// </remarks>
    /// <param name="site">The place.</param>
    /// <returns>Its source.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public static string Place(Site site)
    {
        AsmText text = site.Text;
        // The same values in the same registers as the machine code's function, and the key behind them.
        IEnumerable<string> takes = text.Operands.Select((o, i) => $"{(o.Vector ? Keyword(o) : "long")} p{i}").Concat(site.Bare ? [] : [.. Enumerable.Range(0, site.Rooms.Fill).Select(i => $"long e{i}"), .. site.Rooms.Longs > 0 ? new[] { "long* frame" } : []]).Concat(text.X64 ? ["ulong key"] : []);
        string call = Call(site, text.Operands.Select((_, i) => "p" + i), site.Bare ? "(long*)&frame" : "frame", null);
        return $"        [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]\n        internal static {Returned(site)} C{site.Index}({string.Join(", ", takes)}) {(site.Bare ? $"{{ AsmFrame{site.Rooms.Longs} frame; {(Returned(site) == "void" ? "" : "return ")}{call}; }}" : $"=> {call};")}\n";
    }

    /// <summary>The call with everything that turns it into a place for the text.</summary>
    /// <remarks>
    /// Instructions without a meaning stand behind the call. They are written over. They are there only where somebody does
    /// that, so the question comes first: a branch between the call and them would bring the counters of .NET's profile in
    /// between. Everything is spelled out, because in a debug build the JIT puts no method in the place of its call.
    /// <para>
    /// Where the text is only called, a call of AsmJit.Leave stands in front of that. It does nothing, but for its sake the whole method is left out when a
    /// program is compiled ahead of time in part (ReadyToRun): nobody looks for keys in such code. The JIT makes nothing of it.
    /// </para>
    /// <para>
    /// The key is the call's last value on x64. On ARM64 the JIT would load a number of that size in front of a loop, so there two
    /// parts of it are written to memory in front of the call. Numbers of 16 bits are too cheap to be moved, and the field is
    /// volatile, so nothing passes by.
    /// </para>
    /// <para>
    /// Between the call and the instructions without a meaning only its result may be put away. In async methods and iterators a debug build makes a field of every
    /// variable, and would load the object in between. It cannot do that with a variable of a ref struct, so there the call gives back one of those.
    /// </para>
    /// </remarks>
    /// <param name="site">The place.</param>
    /// <param name="kind">What <see cref="Result(Site)"/> gives.</param>
    /// <param name="name">The variable for the answer.</param>
    /// <param name="call">Writes the call, see <see cref="Call"/> for what it is given.</param>
    /// <param name="local">Declares the local that only the function wants, in front of its call; empty when there is none, or when it is there already.</param>
    /// <returns>Statements that declare the variable, unless the kind is void, and give it a value. Behind a text that can stop they throw what it has asked for.</returns>
    private static string Run(Site site, string kind, string name, Func<string?, string> call, string local)
    {
        bool stops = site.Text.CanStop;
        // The answer is the result itself, or a struct with the result in it.
        string type = Returned(site), got = type == kind || type == "long" ? name : name + "_and", take = type == "void" ? "" : got + " = ", why = kind != "void" ? got + ".Stop" : type == "long" ? got : got + ".Value";
        bool x64 = site.X64;
        string spare = string.Concat(Enumerable.Repeat(x64 ? " global::System.Runtime.Intrinsics.X86.Sse.StoreFence();" : " global::System.Runtime.Intrinsics.Arm.ArmBase.Yield();", site.Spare));
        string marks = x64 ? "" : $"{Generated}.AsmMarks.Mark = 0x{site.Key & 0xFFFF:X4}; {Generated}.AsmMarks.Mark = 0x{site.Key >> 32 & 0xFFFF:X4}; ";
        return $"{(type == "void" ? "" : $"{type} {got}; ")}if ({Generated}.AsmImage.I{site.Index}) {{ {marks}{take}{call(x64 ? Key(site) : "")};{spare} }} else {{ {Generated}.AsmJit.Leave(); {local}{take}{call(null)}; }}"
            + (stops ? $" if ({why} != 0) {Generated}.AsmBlocks.Stopped((long){why});" : "") + (kind == "void" || got == name ? "" : $" {kind} {name} = {got}.Value;");
    }

    /// <summary>A place's key as C# writes it.</summary><param name="site">The place.</param><returns>The number; 0 for one that has none, so that nobody looks for it.</returns>
    private static string Key(Site site) => site.Key == 0 ? "0" : $"0x{site.Key:X}UL";

    /// <summary>The call of the machine code itself, or the one that is a place for the text.</summary>
    /// <remarks>Managed and unmanaged code get numbers and pointers in the same registers, so nothing but the kind of the call depends on what the pointer passes for.</remarks>
    /// <param name="site">The place.</param>
    /// <param name="values">Its values, as <see cref="Bits"/> writes them.</param>
    /// <param name="address">The address of the local for changed values and for the way back; not used when the text needs none.</param>
    /// <param name="key">Null for the machine code itself. For a place its key, which comes behind everything that the text looks at, or nothing on ARM64, where marks in front of the call do the same.</param>
    /// <returns>An expression of the type that <see cref="Returned"/> names. It needs an unsafe context.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    private static string Call(Site site, IEnumerable<string> values, string address, string? key)
    {
        AsmText text = site.Text;
        Rooms rooms = site.Rooms;
        string all = string.Join(", ", values.Concat(key is not null && site.Bare ? [] : [.. Enumerable.Repeat("0", rooms.Fill), .. rooms.Longs > 0 ? new[] { address } : []]).Concat(string.IsNullOrEmpty(key) ? [] : [key]));
        if (key is not null) return $"{Generated}.AsmBlocks.C{site.Index}({all})";
        IEnumerable<string> types = text.Operands.Select(o => o.Vector ? Keyword(o) : "long").Concat(Enumerable.Repeat("long", rooms.Fill)).Concat(rooms.Longs > 0 ? ["long*"] : []).Append(Returned(site));
        return $"((delegate*<{string.Join(", ", types)}>){Generated}.AsmImage.F{site.Index})({all})";
    }

    /// <summary>What the machine code hands back in the result's register.</summary>
    /// <param name="site">The place.</param>
    /// <returns>float, double, long or void: the method's own result after ret, the value of an expression, otherwise the one changed variable that needs no memory. In an async
    /// method or an iterator the bits of a floating-point number come as a long: the systems do not agree about the register of a struct with a double in it.</returns>
    internal static string Result(Site site) => Result(site.Text) is var result && site.Held && result != "void" ? "long" : result;

    /// <summary>The same without a look at the C# around the place.</summary><param name="text">The text.</param><returns>float, double, long or void.</returns>
    private static string Result(AsmText text) => !text.Block ? Native(text.Answer.Type!)
        : text.Flow == AsmFlow.GoesOn ? text.Back is [AsmOperand one] && !text.ThroughMemory ? Native(one.Type!) : "void"
        : text.Home!.ReturnsVoid ? "void" : Native(text.Home.ReturnType);

    /// <summary>What a call of the machine code gives back: the result, and in the register beside it the exception that C# shall throw, when the text can ask for one.</summary>
    /// <remarks>Two registers and no memory, because .NET returns a struct of two numbers like that on ARM64, which is the only CPU with such texts. So it works in every place, also in a query or an async method.</remarks>
    /// <param name="site">The place.</param>
    /// <returns>What <see cref="Result(Site)"/> gives, or one of the structs that <see cref="ImageWriter"/> writes; for a text without a result that can stop the exception alone.</returns>
    private static string Returned(Site site) => (Result(site), site.Text.CanStop) switch
    {
        ("void", false) => "void",
        ("void", true) or ("long", false) => site.Held ? $"{Generated}.AsmOne" : "long",
        (var real, false) => real,
        ("long", true) => $"{Generated}.AsmLong",
        ("double", true) => $"{Generated}.AsmDouble",
        _ => $"{Generated}.AsmSingle",
    };

    /// <summary>A changed value where the machine code has left it.</summary>
    /// <param name="operand">The value.</param><param name="frame">The local's name.</param><param name="place">The value's number among the changed ones.</param>
    /// <param name="held">Whether the local is in an async method or an iterator, where C# takes no address of it.</param>
    /// <returns>An expression of the type <see cref="Native"/> gives.</returns>
    private static string Slot(AsmOperand operand, string frame, int place, bool held) => !operand.Vector ? $"{frame}.S{place}" : held ? Real(operand, $"{frame}.S{place}") : $"*({Native(operand.Type!)}*)&{frame}.S{place}";

    /// <summary>A floating-point number from its bits.</summary>
    /// <param name="operand">The value that it is for.</param><param name="bits">An expression of the type long.</param>
    /// <returns>An expression of the type double or float.</returns>
    private static string Real(AsmOperand operand, string bits) => operand.Size == 8 ? $"global::System.BitConverter.Int64BitsToDouble({bits})" : $"global::System.BitConverter.Int32BitsToSingle(unchecked((int){bits}))";

    /// <summary>A value as C# has it at the block.</summary>
    /// <remarks>
    /// C# refuses to read a variable that has no value yet, and a text may be what gives it one: "int r; asm = "mov r, 5"". Then the text gets a zero that it does
    /// not look at. Where it may look, the variable itself is written, and C# judges as it does about its own code. It has to: in a local function it takes no
    /// variable from outside for assigned, whatever is in it, because it checks that at the function's calls. A zero there would be a wrong result without a word.
    /// </remarks>
    /// <param name="text">The block.</param>
    /// <param name="operand">The value.</param>
    /// <param name="flow">What C# knows about variables at the block.</param>
    /// <param name="spell">Writes a hole's expression.</param>
    /// <returns>An expression that fits a parameter of the type <see cref="Keyword"/> gives.</returns>
    private static string Value(AsmText text, AsmOperand operand, DataFlowAnalysis flow, Func<ExpressionSyntax, string> spell) =>
        operand.Symbol is ILocalSymbol { RefKind: RefKind.None, IsConst: false } or IParameterSymbol { RefKind: RefKind.Out }
            && !flow.DefinitelyAssignedOnEntry.Contains(operand.Symbol, SymbolEqualityComparer.Default) && !text.Needs(operand) ? "default"
            : Typed(operand, Target(text, operand, spell));

    /// <summary>A value in a type that the generated code can name.</summary>
    /// <param name="operand">The value.</param><param name="value">An expression for it.</param>
    /// <returns>The expression, with a cast for the types that only the user's code knows.</returns>
    private static string Typed(AsmOperand operand, string value) => operand.Type is not INamedTypeSymbol { TypeKind: TypeKind.Enum } ? value
        // A name needs no brackets, and there are analyzers that say so.
        : $"({Keyword(operand)}){(value.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '@') ? value : $"({value})")}";

    /// <summary>A value as it goes into a register: 64 bits, extended the way C# extends its type.</summary>
    /// <param name="operand">The value.</param>
    /// <param name="value">What <see cref="Typed"/> writes for it, or a parameter that has received that.</param>
    /// <returns>An expression of the type long; float and double stay what they are.</returns>
    private static string Bits(AsmOperand operand, string value) => operand.Vector || value == "default" || Keyword(operand) == "long" ? value
        : operand.Type!.SpecialType == SpecialType.System_Boolean ? $"({value}) ? 1 : 0" : $"unchecked((long)({value}))";

    /// <summary>An operand as C# spells it.</summary>
    /// <param name="text">The block.</param><param name="operand">The value.</param><param name="spell">Writes a hole's expression.</param>
    /// <returns>The hole's expression, or the variable's name; with @ for a variable that is called like a word of C#.</returns>
    private static string Target(AsmText text, AsmOperand operand, Func<ExpressionSyntax, string> spell) => !text.Plain ? spell(Hole(text, operand))
        : SyntaxFacts.GetKeywordKind(operand.Name) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(operand.Name) != SyntaxKind.None ? "@" + operand.Name : operand.Name;

    /// <summary>The expression of the first hole that names a value.</summary>
    /// <param name="text">A text with holes.</param><param name="operand">The value.</param><returns>The expression as it stands in the file.</returns>
    private static ExpressionSyntax Hole(AsmText text, AsmOperand operand) => ((InterpolatedStringExpressionSyntax)text.Value).Contents.OfType<InterpolationSyntax>().First(h => h.Expression.ToString() == operand.Name).Expression;

    /// <summary>Turns the contents of a register into a value.</summary>
    /// <param name="type">The type that is wanted.</param>
    /// <param name="bits">An expression of the type <see cref="Native"/> gives.</param>
    /// <returns>An expression of that type. Never checked: the upper bits of a narrow value mean nothing.</returns>
    private static string From(ITypeSymbol type, string bits) => type.SpecialType switch
    {
        SpecialType.System_Boolean => $"unchecked((byte){bits}) != 0",
        SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Int64 => bits,
        _ => $"unchecked(({type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}){bits})",
    };

    /// <summary>How a type travels between C# and the machine code.</summary>
    /// <param name="type">A type that a register can hold.</param>
    /// <returns>float, double, or long for everything in an integer register.</returns>
    private static string Native(ITypeSymbol type) => type.SpecialType switch { SpecialType.System_Single => "float", SpecialType.System_Double => "double", _ => "long" };

    /// <summary>The type of a value in the generated code, which cannot see the user's private types.</summary>
    /// <param name="operand">The value.</param>
    /// <returns>A keyword of C#; void* for every pointer, the number's type for an enum.</returns>
    private static string Keyword(AsmOperand operand) => operand.Stored is IPointerTypeSymbol or IFunctionPointerTypeSymbol ? "void*" : operand.Stored!.SpecialType switch
    {
        SpecialType.System_IntPtr => "nint",
        SpecialType.System_UIntPtr => "nuint",
        _ => operand.Stored.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
    };
}
