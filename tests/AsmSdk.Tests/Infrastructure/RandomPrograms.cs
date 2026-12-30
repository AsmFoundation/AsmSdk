using System.Text.RegularExpressions;

namespace AsmSdk.Tests.Infrastructure;

/// <summary>
/// Random C# around small texts of assembly. Every program is written twice, once with texts and once with the same thing in C#, and a third file runs both and says where
/// they compute something different.
/// </summary>
/// <remarks>
/// What a single text does is the matter of tests/projects/InlineCorpus, so the texts are short here. This is about the C# around them: functions in functions, lambdas,
/// closures that run later, loops, try, iterators, async methods, and variables that get their value in all the ways that C# has. The build step hands each variable to the
/// text and takes it back, and it knows about them only what Roslyn says. That went wrong once without a word: with the package before 75a72b7, 24 of 240 such programs
/// computed something else than C#, and all tests of that time were green.
/// <para>
/// A seed always gives the same programs, on every machine, so a failure can be looked at again. A difference is always the package's fault, or this class's: what the texts
/// do has only one result in C#, and that is written beside each of them here.
/// </para>
/// </remarks>
internal sealed class RandomPrograms
{
    /// <summary>A type of C# whose values fit into a register.</summary>
    /// <param name="Name">C#'s name for it.</param>
    /// <param name="Size">How many bytes it has.</param>
    /// <param name="Result">The register in which a text returns a value of it.</param>
    /// <param name="NotGreater">The jump that is taken when the first of two compared values is not the greater one.</param>
    private sealed record Kind(string Name, int Size, string Result, string NotGreater)
    {
        /// <summary>Whether it is a floating-point type, whose values are in vector registers.</summary>
        public bool Real => Result == "xmm0";
        /// <summary>Whether its values are extended with their sign when they get wider.</summary>
        public bool Signed => NotGreater == "jle";

        /// <summary>A calculation, cut to this type as a register cuts it.</summary>
        /// <param name="value">C#.</param><returns>C# that never throws, whatever the project says about overflows.</returns>
        public string Of(string value) => Real ? $"({Name})({value})" : $"unchecked(({Name})({value}))";
    }

    /// <summary>All types that the programs use.</summary>
    private static readonly Kind[] s_kinds =
    [
        new("sbyte", 1, "al", "jle"), new("byte", 1, "al", "jbe"), new("short", 2, "ax", "jle"), new("ushort", 2, "ax", "jbe"), new("int", 4, "eax", "jle"), new("uint", 4, "eax", "jbe"),
        new("long", 8, "rax", "jle"), new("ulong", 8, "rax", "jbe"), new("float", 4, "xmm0", "jbe"), new("double", 8, "xmm0", "jbe"),
        new("char", 2, "ax", "jbe"), new("nint", 8, "rax", "jle"), new("nuint", 8, "rax", "jbe"),
    ];

    /// <summary>A variable that a program has.</summary>
    /// <param name="place">How C# names it. Anything but a simple name can stand only in the braces of a text.</param>
    /// <param name="kind">Its type.</param>
    /// <param name="changes">Whether it may be changed: not a constant, not the variable of a foreach.</param>
    /// <param name="plain">Whether functions in this function may use it. They may not use ref, in and out.</param>
    private sealed class Variable(string place, Kind kind, bool changes = true, bool plain = true)
    {
        /// <summary>How C# names it. What a text and a line of C# say is the same, but for the braces.</summary>
        public string Place => place;
        /// <summary>Its type. Only variables of one type meet in a text, or C# and the CPU would extend them differently.</summary>
        public Kind Kind => kind;
        /// <summary>Whether it may be changed. The package refuses a text that changes another one.</summary>
        public bool Changes => changes;
        /// <summary>Whether a function in this function may use it. C# refuses that for ref, in and out.</summary>
        public bool Plain => plain;
        /// <summary>Whether C# takes it for assigned at the place that is being written.</summary>
        public bool Assigned { get; set; } = true;
        /// <summary>Whether it is no simple name, so that only a text with braces can use it.</summary>
        public bool NeedsBraces => place.AsSpan().ContainsAny(".[ ") || char.IsUpper(place[0]);
        /// <summary>Its value as a whole number, for a sum of everything. A floating-point number keeps four bits behind the point.</summary>
        public string Number => kind.Real ? $"(long)({place} * 16)" : $"(long){place}";
    }

    /// <summary>What can be called: a local function, or a delegate in a variable.</summary>
    /// <param name="Name">Its name.</param>
    /// <param name="Parameters">For each parameter "", "ref", "in" or "out", and its type.</param>
    /// <param name="Returns">What comes back.</param>
    /// <param name="Way">'d' for a value, 'a' for a task with the value, 'i' for a row of values.</param>
    /// <param name="Deep">Whether it calls itself, as many times as its first argument says.</param>
    /// <param name="Needs">Variables from outside that have to be assigned where it is called. C# checks them there and not where the function stands.</param>
    private sealed record Callable(string Name, (string Way, Kind Kind)[] Parameters, Kind Returns, char Way, bool Deep, Variable[] Needs);

    /// <summary>What lies between a pair of braces and the ones around it.</summary>
    private enum Border
    {
        /// <summary>Nothing: a block.</summary>
        None,
        /// <summary>A function that may use the variables around it.</summary>
        Function,
        /// <summary>A static function, which may not.</summary>
        Static,
    }

    /// <summary>What was declared between a pair of braces.</summary>
    /// <param name="border">What the braces belong to.</param>
    private sealed class Scope(Border border)
    {
        /// <summary>What the braces belong to, which decides what can be seen through them.</summary>
        public Border Border => border;
        /// <summary>The variables, in the order of their declarations.</summary>
        public List<Variable> Variables { get; } = [];
        /// <summary>The functions that are written completely. One that is still being written is not among them, or it could call itself without an end.</summary>
        public List<Callable> Functions { get; } = [];
    }

    /// <summary>The function that is being written.</summary>
    /// <param name="returns">What it returns.</param><param name="way">As in <see cref="Callable"/>.</param>
    private sealed class Body(Kind returns, char way)
    {
        /// <summary>What it returns. A text may return from it only with a value of this type.</summary>
        public Kind Returns => returns;
        /// <summary>'d', 'a' or 'i', as in <see cref="Callable"/>. No text may return from an async method or an iterator.</summary>
        public char Way => way;
        /// <summary>How many blocks are around in which C# allows no return: finally.</summary>
        public int Finals { get; set; }
        /// <summary>How many blocks are around in which C# allows neither await nor yield: lock, unsafe, and for simplicity every try.</summary>
        public int Quiet { get; set; }
    }

    /// <summary>The only source of chance, which begins with the seed.</summary>
    private readonly Random _random;
    /// <summary>The lines of both files so far.</summary>
    private readonly List<string> _texts = [], _plain = [];
    /// <summary>The braces that are open, the outermost first.</summary>
    private readonly List<Scope> _scopes = [];
    /// <summary>The functions that are open, the outermost first.</summary>
    private readonly List<Body> _bodies = [];
    /// <summary>How many names there are, how far the next line is moved to the right, and how many statements the program may still get before only texts come.</summary>
    private int _names, _depth = 1, _left;

    /// <summary>Begins two empty files.</summary><param name="seed">What the programs come from.</param>
    private RandomPrograms(int seed) => _random = new Random(seed);

    /// <summary>Writes the programs of a seed.</summary>
    /// <param name="seed">Which ones.</param><param name="count">How many.</param>
    /// <returns>
    /// Three files of a C# project: the programs with texts, the same in C#, and a main program. It prints a line "wrong ..." for each program that computes something
    /// different with texts, then "N runs, M wrong; ..." with what the package says about its texts, and its exit code is M.
    /// </returns>
    public static (string Name, string Text)[] Write(int seed, int count)
    {
        var writer = new RandomPrograms(seed);
        string[] calls = [.. Enumerable.Range(0, count).Select(writer.Program)];
        return [("WithTexts.cs", Class("WithTexts", writer._texts)), ("InCSharp.cs", Class("InCSharp", writer._plain)), ("Program.cs", Comparison(calls))];
    }

    /// <summary>One of the two files with the programs. Both begin with the same few things that the programs use.</summary>
    /// <param name="name">The class's name.</param><param name="lines">The programs.</param><returns>C#.</returns>
    private static string Class(string name, List<string> lines) => $$"""
        #pragma warning disable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        static partial class {{name}}
        {
            static readonly object Gate = new();
            static int Shared = 3;
            static double Wide = 1.5;
            static readonly long[] Row = [4, -9, 1L << 33];
            sealed class Nothing : IDisposable { public void Dispose() { } }
            static void Give<T>(T given, out T got) => got = given;
            static T Same<T>(T one) => one;
            public static void Again() { Shared = 3; Wide = 1.5; }
        {{string.Join('\n', lines)}}
        }

        """;

    /// <summary>The file that runs both programs of each pair, with six sets of arguments, and compares what they return. An exception is a result, too.</summary>
    /// <param name="calls">For each program its call, with {0} in the place of the class.</param><returns>C#.</returns>
    private static string Comparison(string[] calls) => $$"""
        using System;
        int runs = 0, wrong = 0;
        {{string.Join('\n', calls.Select((call, number) => $"Compare({number}, (seed, other, real) => {string.Format(call, "WithTexts")}, (seed, other, real) => {string.Format(call, "InCSharp")});"))}}
        Console.WriteLine($"{runs} runs, {wrong} wrong; {asm.running}");
        return wrong;

        void Compare(int number, Func<int, long, double, object> texts, Func<int, long, double, object> plain)
        {
            foreach ((int seed, long other, double real) in new[] { (0, 0L, 0.5), (1, 5L, -2.25), (7, -3L, 1e6), (12, 1L << 40, 3.0), (-5, 77L, -0.125), (int.MaxValue, long.MinValue, 1e18) })
            {
                runs++;
                string got = Said(texts), wanted = Said(plain);
                if (got == wanted) continue;
                wrong++;
                Console.WriteLine($"wrong: program {number} for {seed}, {other}, {real} gives {got} with texts and {wanted} in C#");
                break;

                string Said(Func<int, long, double, object> what)
                {
                    WithTexts.Again();
                    InCSharp.Again();
                    try { return what(seed, other, real).ToString()!; } catch (Exception problem) { return problem.GetType().Name; }
                }
            }
        }

        """;

    /// <summary>Writes one program into both files: a method of one of five sorts.</summary>
    /// <param name="number">Its number, which is in its name.</param>
    /// <returns>A call of it, with {0} in the place of the class.</returns>
    private string Program(int number)
    {
        (string name, _left) = ($"F{number}", _random.Next(10, 36));
        Kind returns = One(s_kinds);
        int sort = _random.Next(8);
        _scopes.Add(new Scope(Border.None));
        // Fields are used in braces, from every depth. Shared and Wide are static, and the methods of the class Own have fields of an object, and a parameter of its constructor.
        Add(new Variable("Shared", Named("int")));
        Add(new Variable("Wide", Named("double")));
        Add(new Variable("Row[2]", Named("long"), changes: false));
        bool own = sort == 7;
        if (own)
        {
            Line($"public sealed class Own{number}(int three)");
            Open("");
            Line("private int _one = 5; private long _two = -6; private byte _small = 200;");
            foreach ((string field, string kind) in new[] { ("this._one", "int"), ("this._two", "long"), ("this._small", "byte") }) Add(new Variable(field, Named(kind)));
            Add(new Variable("three", Named("int")));
        }
        char way = sort switch { 4 => 'i', 5 => 'a', _ => 'd' };
        Line($"public {(own ? "" : "static ")}{Whole(returns, way)} {name}{(sort == 6 ? "<T>" : "")}(int seed, long other, double real{(sort == 6 ? ", T some" : "")})");
        Open("", Border.Function);
        _bodies.Add(new Body(returns, way));
        foreach ((string parameter, string kind) in new[] { ("seed", "int"), ("other", "long"), ("real", "double") }) Add(new Variable(parameter, Named(kind)));
        // Some locals from the beginning, so that the functions further in have something to use: what the build step knows about a local there is what once went wrong.
        Line("byte small = (byte)seed; ulong large = (ulong)other + 9; int count = seed ^ 5; long sum = other / 3; double half = real / 2;");
        foreach ((string local, string kind) in new[] { ("small", "byte"), ("large", "ulong"), ("count", "int"), ("sum", "long"), ("half", "double") }) Add(new Variable(local, Named(kind)));
        for (int i = _random.Next(5, 11); i > 0; i--) Statement();
        Return();
        _bodies.Clear();
        Close();
        if (own) Close();
        _scopes.Clear();
        return sort switch
        {
            4 => $"string.Join(' ', {{0}}.{name}(seed, other, real))",
            5 => $"{{0}}.{name}(seed, other, real).Result",
            6 => $"{{0}}.{name}(seed, other, real, \"some\")",
            7 => $"new {{0}}.Own{number}(seed + 1).{name}(seed, other, real)",
            _ => $"{{0}}.{name}(seed, other, real)",
        };
    }

    // ---- Lines ----

    /// <summary>Writes a line, or several, into both files.</summary>
    /// <param name="texts">The line with a text of assembly.</param><param name="plain">The same in C#; null when the line has no text.</param>
    private void Line(string texts, string? plain = null)
    {
        foreach ((List<string> file, string lines) in new[] { (_texts, texts), (_plain, plain ?? texts) })
            file.AddRange(lines.Split('\n').Select(line => new string(' ', 4 * _depth) + line));
    }

    /// <summary>Begins a block.</summary>
    /// <param name="head">What stands before the brace, or nothing when that is written already.</param><param name="border">What the block belongs to.</param>
    private void Open(string head, Border border = Border.None)
    {
        if (head.Length > 0) Line(head);
        Line("{");
        _depth++;
        _scopes.Add(new Scope(border));
    }

    /// <summary>Ends a block. What was declared in it is gone.</summary>
    /// <param name="tail">The brace, and what may follow it.</param>
    private void Close(string tail = "}")
    {
        _scopes.RemoveAt(_scopes.Count - 1);
        _depth--;
        Line(tail);
    }

    /// <summary>Writes a block that may not run, or run several times: what gets a value in it does not count as assigned behind it.</summary>
    /// <param name="head">What stands before the brace.</param><param name="inside">What to declare and write in it before some statements.</param><param name="behind">What to write in it behind them.</param>
    private void Block(string head, Action? inside = null, Action? behind = null)
    {
        Variable[] open = [.. _scopes.SelectMany(s => s.Variables).Where(v => !v.Assigned)];
        Open(head);
        inside?.Invoke();
        for (int i = _random.Next(1, 4); i > 0; i--) Statement();
        behind?.Invoke();
        Close();
        foreach (Variable variable in open) variable.Assigned = false;
    }

    // ---- Names ----

    /// <summary>One of several things.</summary>
    /// <typeparam name="T">What they are.</typeparam><param name="things">At least one.</param><returns>Any of them, each as likely as the others.</returns>
    private T One<T>(params T[] things) => things[_random.Next(things.Length)];

    /// <summary>A type by its name in C#.</summary><param name="name">The name.</param><returns>The type.</returns>
    private static Kind Named(string name) => s_kinds.Single(k => k.Name == name);

    /// <summary>A name that nothing else has.</summary><param name="stem">How it begins.</param><returns>The name.</returns>
    private string New(string stem) => $"{stem}{++_names}";

    /// <summary>Declares a variable for the rest of the block.</summary><param name="variable">The variable.</param><returns>The same one.</returns>
    private Variable Add(Variable variable)
    {
        _scopes[^1].Variables.Add(variable);
        return variable;
    }

    /// <summary>The variables that can be used here.</summary>
    /// <param name="kind">Only those of this type; null for all.</param><param name="changes">Only those that may be changed.</param><param name="assigned">False to get those without a value instead.</param>
    /// <returns>The innermost ones first. Without a type there is always one, also one that may be changed: the static fields are seen from everywhere.</returns>
    private Variable[] Known(Kind? kind = null, bool changes = false, bool assigned = true)
    {
        List<Variable> found = [];
        bool outside = false, closed = false;
        for (int i = _scopes.Count - 1; i >= 0; i--)
        {
            // Out of a static function only the static fields can be seen, which are in the outermost scope.
            if (closed && i > 0) continue;
            found.AddRange(_scopes[i].Variables.Where(v => (kind is null || v.Kind == kind) && (v.Changes || !changes) && v.Assigned == assigned && (v.Plain || !outside)));
            outside |= _scopes[i].Border != Border.None;
            closed |= _scopes[i].Border == Border.Static;
        }
        return [.. found];
    }

    /// <summary>A value of a type: a variable's, or a number.</summary>
    /// <param name="kind">The type.</param><returns>C#.</returns>
    private string Value(Kind kind) => Known(kind) is { Length: > 0 } some && _random.Next(3) > 0 ? One(some).Place : kind.Real ? $"({kind.Name}){_random.Next(-300, 300)}.25" : kind.Of($"{_random.Next(1, 5000)}");

    /// <summary>Something that is sometimes true.</summary><returns>C#.</returns>
    private string Condition() => Known() is { Length: > 0 } some && One(some) is var one ? One($"({one.Number} & {One(1, 2, 4, 8)}) == 0", $"{one.Place} > {_random.Next(100)}") : "Shared > 2";

    /// <summary>A sum of the variables, so that a wrong one shows in the result: of all at the end of a program, of some at the end of a function in it.</summary>
    /// <param name="kind">The sum's type.</param><returns>C#.</returns>
    private string Sum(Kind kind)
    {
        Variable[] known = Known();
        _random.Shuffle(known);
        string sum = string.Join(" ^ ", known.Take(_bodies.Count == 1 ? known.Length : 7).Select(v => $"{v.Number} * {One(1, 3, 5, 7)}"));
        return kind.Real ? $"({kind.Name})unchecked({sum}) / 16" : $"unchecked(({kind.Name})({sum}))";
    }

    // ---- Texts ----

    /// <summary>Writes one text, and the same in C#.</summary>
    private void Text()
    {
        Kind[] able = [.. s_kinds.Where(k => Known(k, changes: true).Length > 0)];
        Kind kind = One(able);
        Variable d = One(Known(kind, changes: true)), s = One(Known(kind)), t = One(Known(kind));
        bool braces = d.NeedsBraces || s.NeedsBraces || t.NeedsBraces || _random.Next(7) == 0;
        string x = d.Place, y = s.Place, z = t.Place, X = Spelled(d), Y = Spelled(s), Z = Spelled(t), label = New(".l");
        int k = _random.Next(1, 60);
        (string code, string same) = _random.Next(6) switch { 0 => InAnExpression(), 1 => Returning(), _ when kind.Real => OfFloatingPoint(), _ => OfWholeNumbers() };
        if (code.Length == 0) return;
        string dollar = braces ? "$" : "";
        if (!code.Contains('\n')) Line($"asm = {dollar}\"{code}\";", same);
        else Line($"asm = {dollar}\"\"\"\n        {code.Replace("\n", "\n        ")}\n    \"\"\";", same);

        // In a text with a dollar sign every value stands in braces.
        string Spelled(Variable variable) => braces ? $"{{{variable.Place}}}" : variable.Place;

        (string, string) OfWholeNumbers()
        {
            switch (_random.Next(13))
            {
                case 0: return ($"mov {X}, {Y}", $"{x} = {y};");
                case 1: return ($"not {X}", $"{x} = {kind.Of($"~{x}")};");
                case 2: return ($"neg {X}", $"{x} = {kind.Of($"0 - {x}")};");
                case 3 when Known(kind, changes: true) is var all && One(all) is var e && e != d && (braces || !e.NeedsBraces): return ($"xchg {X}, {Spelled(e)}", $"({x}, {e.Place}) = ({e.Place}, {x});");
                case 4 when !braces:
                    // A variable without a value, which only this text uses. C# reads what stands in braces itself, and would refuse it there.
                    string own = New("t");
                    Line($"{kind.Name} {own};");
                    return ($"mov {own}, {Y}; add {own}, {X}; mov {X}, {own}", $"{own} = {kind.Of($"{y} + {x}")}; {x} = {own};");
                case 5 or 6: return ($"cmp {X}, {Y}\n{kind.NotGreater} {label}\nmov {X}, {Y}\nadd {X}, {k}\n{label}:", $"if ({x} > {y}) {x} = {kind.Of($"{y} + {k}")};");
                case 7 when kind.Size > 1: return ($"imul {X}, {Y}, {k}", $"{x} = {kind.Of($"{y} * {k}")};");
                case 8 when kind.Size > 2: return ($"lea {X}, [{Y} + {Z} * 4 + {k}]", $"{x} = {kind.Of($"{y} + {z} * 4 + {k}")};");
                case 9 when s_kinds.Where(n => !n.Real && n.Size < kind.Size && n.Name != "uint").SelectMany(n => Known(n)).Where(v => braces || !v.NeedsBraces).ToArray() is { Length: > 0 } narrow:
                    Variable n = One(narrow);
                    return ($"{(n.Kind.Signed ? n.Kind.Size == 4 ? "movsxd" : "movsx" : "movzx")} {X}, {Spelled(n)}", $"{x} = {kind.Of(n.Place)};");
                default:
                    (string op, string sign) = One(("add", "+"), ("sub", "-"), ("xor", "^"), ("and", "&"), ("or", "|"));
                    return ($"{op} {X}, {Y}", $"{x} = {kind.Of($"{x} {sign} {y}")};");
            }
        }

        (string, string) OfFloatingPoint()
        {
            (string one, string move) = kind.Size == 8 ? ("sd", "movapd") : ("ss", "movaps");
            switch (_random.Next(8))
            {
                case 0: return ($"{move} {X}, {Y}", $"{x} = {y};");
                case 1 when !braces:
                    string own = New("t");
                    Line($"{kind.Name} {own};");
                    return ($"{move} {own}, {Y}; add{one} {own}, {X}; {move} {X}, {own}", $"{own} = {kind.Of($"{y} + {x}")}; {x} = {own};");
                case 2 or 3: return ($"comi{one} {X}, {Y}\njbe {label}\n{move} {X}, {Y}\n{label}:", $"if ({x} > {y}) {x} = {y};");
                case 4 when new[] { "int", "long" }.SelectMany(n => Known(Named(n))).Where(v => braces || !v.NeedsBraces).ToArray() is { Length: > 0 } whole && One(whole) is var n: return ($"cvtsi2{one} {X}, {Spelled(n)}", $"{x} = {n.Place};");
                default:
                    (string op, string sign) = One(("add", "+"), ("sub", "-"), ("mul", "*"));
                    return ($"{op}{one} {X}, {Y}", $"{x} = {kind.Of($"{x} {sign} {y}")};");
            }
        }

        // The sum of two variables and a number, in the register for results.
        (string Code, string Same) Added()
        {
            if (kind.Real) return (kind.Size == 8 ? $"movapd xmm0, {Y}; addsd xmm0, {Z}" : $"movaps xmm0, {Y}; addss xmm0, {Z}", kind.Of($"{y} + {z}"));
            return (kind.Size > 2 ? $"lea {kind.Result}, [{Y} + {Z} + {k}]" : $"mov {kind.Result}, {Y}; add {kind.Result}, {Z}; add {kind.Result}, {k}", kind.Of($"{y} + {z} + {k}"));
        }

        // A value in the middle of C#. What stands behind ?? is wrong on purpose: no machine here may need it.
        (string, string) InAnExpression()
        {
            (string added, string right) = Added();
            string value = $"(asm[{(braces ? "$" : "")}\"{added}\"] ?? {kind.Of($"{y} * 77 + 1")})", around = _random.Next(6) switch
            {
                0 => $"{x} = {Condition()} ? {{0}} : {y};",
                1 => $"{x} = Same({{0}});",
                2 => $"{x} = new[] {{{{ {y}, {{0}} }}}}[1];",
                3 when s.Plain && t.Plain => $"{x} = ((Func<{kind.Name}>)(() => {{0}}))();",
                4 => $"{x} += {{0}};",
                _ => $"{x} = {{0}};",
            };
            if (around.Contains("+=", StringComparison.Ordinal)) around = $"unchecked {{{{ {around} }}}}";
            Line(string.Format(around, value), string.Format(around, right));
            return ("", "");
        }

        // A text that may return from the function that it stands in.
        (string, string) Returning()
        {
            Body body = _bodies[^1];
            if (body.Returns != kind || body.Way != 'd' || body.Finals > 0) return kind.Real ? OfFloatingPoint() : OfWholeNumbers();
            (string added, string right) = Added();
            string lines = added.Replace("; ", "\n");
            return kind.Real ? ($"comi{(kind.Size == 8 ? "sd" : "ss")} {X}, {Y}\njbe {label}\n{lines}\nret\n{label}:", $"if ({x} > {y}) return {right};")
                : ($"test {Y}, 7\njnz {label}\n{lines}\nret\n{label}:", $"if (({y} & 7) == 0) return {right};");
        }
    }

    // ---- Statements ----

    /// <summary>Writes one statement, with whatever is in it.</summary>
    private void Statement()
    {
        Body body = _bodies[^1];
        if (--_left < 0 || _scopes.Count > 10)
        {
            Text();
            return;
        }
        switch (_random.Next(30))
        {
            case < 11: Text(); break;
            case < 13:
                Variable changed = One(Known(changes: true));
                Line($"{changed.Place} = {(changed.Kind.Real ? $"{changed.Place} / 3 + 1" : changed.Kind.Of($"{changed.Place} * {_random.Next(3, 99)} + {_random.Next(1, 999)}"))};");
                break;
            case < 16: Declare(); break;
            case 16:
                Block($"if ({Condition()})");
                if (_random.Next(2) == 0) Block("else");
                break;
            case 17:
                string i = New("i");
                Block($"for (int {i} = 0; {i} < {_random.Next(1, 5)}; {i}++)", () => Add(new Variable(i, Named("int"), changes: false)));
                break;
            case 18:
                Kind each = One(s_kinds);
                string e = New("e");
                Block($"foreach ({each.Name} {e} in new {each.Name}[] {{ {string.Join(", ", Enumerable.Range(0, _random.Next(1, 4)).Select(_ => Value(each)))} }})", () => Add(new Variable(e, each, changes: false)));
                break;
            case 19:
                string left = New("w");
                Line($"int {left} = {_random.Next(1, 4)};");
                if (_random.Next(2) == 0) Block($"while ({left}-- > 0)");
                else
                {
                    Block("do");
                    Line($"while (--{left} > 0);");
                }
                break;
            case 20:
                Line($"switch ({(Known(Named("int")) is { Length: > 0 } some ? One(some).Place : "Shared")} & 3)");
                Open("");
                foreach (string label in new[] { "case 0:", "case 2:", "default:" })
                {
                    Line(label);
                    Block("");
                    Line("break;");
                }
                Close();
                break;
            case 21: Try(body); break;
            case 22:
                body.Quiet++;
                Block(One("lock (Gate)", "using (new Nothing())", "unsafe", "checked", "unchecked"));
                body.Quiet--;
                break;
            case 23 or 24: Function(); break;
            case 25: Lambda(); break;
            case 26: Closures(); break;
            case 27:
                // An unsafe block reaches into the functions in it, so the functions around this one are asked, too.
                if (_bodies.Any(b => b.Quiet > 0) || body.Finals > 0 || body.Way == 'd') Text();
                else if (body.Way == 'a') Line("await Task.Yield();");
                else Line($"yield return {Sum(body.Returns)};");
                break;
            default: Call(); break;
        }
    }

    /// <summary>Writes a try with a finally or a catch.</summary><param name="body">The function around it.</param>
    private void Try(Body body)
    {
        body.Quiet++;
        if (_random.Next(2) == 0)
        {
            Block("try");
            body.Finals++;
            Block("finally");
            body.Finals--;
        }
        else
        {
            Block("try", behind: () => Line($"if ({Condition()}) throw new InvalidOperationException();"));
            Block("catch (InvalidOperationException)");
        }
        body.Quiet--;
    }

    /// <summary>Writes a new variable, in one of the ways in which C# gives it a value.</summary>
    private void Declare()
    {
        Kind kind = One(s_kinds);
        string name = New("v");
        switch (_random.Next(9))
        {
            case 0 or 1:
                // Now without a value, which it gets later on every way. Functions in between may use it all the same: C# looks at that where they are called.
                Line($"{kind.Name} {name};");
                Variable late = Add(new Variable(name, kind) { Assigned = false });
                if (_random.Next(4) > 0) Function();
                Line(_random.Next(2) == 0 ? $"{name} = {Value(kind)};" : $"if ({Condition()}) {name} = {Value(kind)}; else {name} = {Value(kind)};");
                late.Assigned = true;
                break;
            case 2:
                string second = New("v");
                Line($"({kind.Name} {name}, {kind.Name} {second}) = ({Value(kind)}, {Value(kind)});");
                Add(new Variable(name, kind));
                Add(new Variable(second, kind));
                break;
            case 3:
                Line($"const {kind.Name} {name} = ({kind.Name}){_random.Next(1, 100)};");
                Add(new Variable(name, kind, changes: false));
                break;
            case 4 when _bodies[^1].Way == 'd' && Known(kind, changes: true) is { Length: > 0 } some:
                Line($"ref {kind.Name} {name} = ref {One(some).Place};");
                Add(new Variable(name, kind, plain: false));
                break;
            case 5:
                Line($"Give({Value(kind)}, out {kind.Name} {name});");
                Add(new Variable(name, kind));
                break;
            case 6:
                Block($"if ((object){Value(kind)} is {kind.Name} {name})", () => Add(new Variable(name, kind)));
                break;
            default:
                Line($"{kind.Name} {name} = {Value(kind)};");
                Add(new Variable(name, kind));
                break;
        }
    }

    // ---- Functions in functions ----

    /// <summary>What a function says that it returns.</summary><param name="kind">The type of its values.</param><param name="way">As in <see cref="Callable"/>.</param><returns>C#.</returns>
    private static string Whole(Kind kind, char way) => way switch { 'a' => $"async Task<{kind.Name}>", 'i' => $"IEnumerable<{kind.Name}>", _ => kind.Name };

    /// <summary>Writes what stands at the end of a function.</summary>
    private void Return() => Line($"{(_bodies[^1].Way == 'i' ? "yield " : "")}return {Sum(_bodies[^1].Returns)};");

    /// <summary>Writes what is in a function in this one: its parameters are declared, then come some statements and the return.</summary>
    /// <param name="returns">What it returns.</param><param name="way">As in <see cref="Callable"/>.</param><param name="border">Whether it is static.</param><param name="head">What stands before the brace.</param><param name="tail">The closing brace and what follows it.</param>
    /// <param name="begin">Declares the parameters.</param><param name="end">Writes something before the return.</param>
    private void Inside(Kind returns, char way, Border border, string head, string tail, Action begin, Action? end = null)
    {
        // Late variables count as assigned in there, and after it they are what they were.
        Variable[] open = border == Border.Static ? [] : [.. Known(assigned: false).Where(v => v.Plain)];
        foreach (Variable variable in open) variable.Assigned = true;
        Open(head, border);
        _bodies.Add(new Body(returns, way));
        begin();
        for (int i = _random.Next(1, 6); i > 0; i--) Statement();
        end?.Invoke();
        Return();
        _bodies.RemoveAt(_bodies.Count - 1);
        Close(tail);
        foreach (Variable variable in open) variable.Assigned = false;
    }

    /// <summary>Writes a local function, and mostly a call of it.</summary>
    private void Function()
    {
        if (_bodies.Count > 3 || _left < 3)
        {
            Text();
            return;
        }
        (string name, Kind returns, char way, bool closed) = (New("L"), One(s_kinds), One('d', 'd', 'd', 'd', 'a', 'i'), _random.Next(7) == 0);
        bool deep = way == 'd' && _random.Next(5) == 0;
        // Neither a task nor an iterator can have a reference to a variable of somebody else.
        (string Way, Kind Kind)[] parameters = [.. Enumerable.Range(0, _random.Next(4)).Select(_ => (way == 'd' ? One("", "", "", "ref", "in", "out") : "", One(s_kinds)))];
        string[] names = [.. parameters.Select(_ => New("a"))];
        string left = New("n");
        string head = $"{(closed ? "static " : "")}{Whole(returns, way)} {name}({string.Join(", ", (deep ? [$"int {left}"] : Array.Empty<string>()).Concat(parameters.Zip(names, (p, n) => $"{p.Way} {p.Kind.Name} {n}".Trim())))})";
        int first = _texts.Count;
        Variable[] late = closed ? [] : [.. Known(assigned: false).Where(v => v.Plain)];
        Inside(returns, way, closed ? Border.Static : Border.Function, head, "}", () =>
        {
            if (deep) Add(new Variable(left, Named("int"), changes: false));
            foreach (((string Way, Kind Kind) parameter, string n) in parameters.Zip(names))
            {
                if (parameter.Way == "out") Line($"{n} = {Value(parameter.Kind)};");
                Add(new Variable(n, parameter.Kind, changes: parameter.Way != "in", plain: parameter.Way.Length == 0));
            }
        }, () =>
        {
            if (deep && Arguments(parameters) is { } said && Known(returns, changes: true) is { Length: > 0 } some) Line($"if ({left} > 0) {One(some).Place} = {name}({string.Join(", ", said.Prepend($"{left} - 1"))});");
        });
        // Which of the late variables it really uses. That is what C# asks for at the calls.
        string written = string.Join('\n', _texts.Skip(first));
        _scopes[^1].Functions.Add(new Callable(name, parameters, returns, way, deep, [.. late.Where(v => Regex.IsMatch(written, $@"\b{v.Place}\b"))]));
        if (_random.Next(5) > 0) Call();
    }

    /// <summary>Writes a lambda or an anonymous method in a variable, and mostly a call of it.</summary>
    private void Lambda()
    {
        if (_bodies.Count > 3 || _left < 3 || Known(assigned: false).Length > 0)
        {
            // C# wants everything assigned where a lambda is written, unlike a local function.
            Text();
            return;
        }
        (string name, string n, Kind returns, Kind kind) = (New("D"), New("a"), One(s_kinds), One(s_kinds));
        string head = $"Func<{kind.Name}, {returns.Name}> {name} = {One($"{n} =>", $"({kind.Name} {n}) =>", $"delegate ({kind.Name} {n})")}";
        Inside(returns, 'd', Border.Function, head, "};", () => Add(new Variable(n, kind)));
        _scopes[^1].Functions.Add(new Callable(name, [("", kind)], returns, 'd', false, []));
        if (_random.Next(5) > 0) Call();
    }

    /// <summary>Writes lambdas that are made in a loop and run behind it, each with a variable of its own beside the shared ones.</summary>
    private void Closures()
    {
        if (_bodies.Count > 3 || _left < 3 || Known(assigned: false).Length > 0)
        {
            Text();
            return;
        }
        (string name, string i, string own, string one, Kind kind, Kind returns) = (New("later"), New("i"), New("c"), New("one"), One(s_kinds), One(s_kinds));
        Line($"var {name} = new List<Func<{returns.Name}>>();");
        Open($"for (int {i} = 0; {i} < 3; {i}++)");
        Add(new Variable(i, Named("int"), changes: false));
        Line($"{kind.Name} {own} = {Value(kind)};");
        Add(new Variable(own, kind));
        Text();
        Inside(returns, 'd', Border.Function, $"{name}.Add(() =>", "});", () => { });
        Close();
        if (Known(returns, changes: true) is { Length: > 0 } some) Line($"foreach (var {one} in {name}) {One(some).Place} = {one}();");
    }

    /// <summary>The arguments of a call.</summary>
    /// <param name="parameters">What the function wants.</param>
    /// <returns>C#, or null when a reference to a variable is wanted and there is none.</returns>
    private List<string>? Arguments((string Way, Kind Kind)[] parameters)
    {
        List<string> said = [];
        foreach ((string way, Kind kind) in parameters)
        {
            if (way is "" or "in")
            {
                said.Add(Value(kind));
                continue;
            }
            // Never one variable twice: two references to it would make the order count in which a text's results are stored.
            if (Known(kind, changes: true).FirstOrDefault(v => !said.Any(s => s.EndsWith(" " + v.Place, StringComparison.Ordinal))) is not { } variable) return null;
            said.Add($"{way} {variable.Place}");
        }
        return said;
    }

    /// <summary>Calls a function that is declared here or further out, once everything that it uses has a value.</summary>
    private void Call()
    {
        List<Callable> able = [];
        for (int i = _scopes.Count - 1; i >= 0; i--)
        {
            able.AddRange(_scopes[i].Functions.Where(f => f.Needs.All(v => v.Assigned)));
            // A static function sees no function around it that is not static, and this does not look which one is.
            if (_scopes[i].Border == Border.Static) break;
        }
        if (able.Count == 0 || One([.. able]) is not { } called || Arguments(called.Parameters) is not { } said || Known(called.Returns, changes: true) is not { Length: > 0 } some)
        {
            Text();
            return;
        }
        if (called.Deep) said.Insert(0, $"{_random.Next(4)}");
        string call = $"{called.Name}({string.Join(", ", said)})", to = One(some).Place, e = New("e");
        Line(called.Way switch { 'a' => $"{to} = {call}.Result;", 'i' => $"foreach ({called.Returns.Name} {e} in {call}) {to} = {e};", _ => $"{to} = {call};" });
    }
}
