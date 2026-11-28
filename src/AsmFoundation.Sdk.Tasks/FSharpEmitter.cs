using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AsmFoundation.Sdk.Bindings;

/// <summary>
/// Writes the F# bindings' baseline of an asm library: the same namespaces, the same names and the
/// same layouts as the C# baseline (<see cref="CSharpEmitter"/>), in F#'s forms. A function class
/// is a module of <c>extern</c> declarations (the static shape), or a class whose members call
/// externs kept in a private module beside it (the instance shape); a STRUCT is a sequential
/// <c>[&lt;Struct&gt;]</c> type of <c>val mutable</c> fields.
/// </summary>
/// <remarks>
/// <para>
/// The names are the C# baseline's on purpose (Chainadd.Add.AddInts in both languages, AnswerAsm
/// for a file with a function of its own name, Api for Flat): a library's users read one set of
/// docs, and a C# and an F# project of one solution call the same names. So the collisions are
/// the C# baseline's too: the same layout rules run here.
/// </para>
/// <para>
/// What F# writes differently, measured with the F# compiler of SDK 11.0.100 on 2026-11-28 (each
/// construct compiled with TreatWarningsAsErrors):
/// </para>
/// <list type="bullet">
/// <item>An extern's pointer is C-style (<c>int32*</c>, <c>byte*</c>: an extern refuses
/// <c>nativeptr&lt;byte&gt;</c> as its return type, FS0010); a member's or a field's is
/// <c>nativeptr&lt;T&gt;</c>. A <c>void*</c> and a function pointer are <c>nativeint</c>: F# has no
/// unmanaged function pointer type.</item>
/// <item>A <c>bool</c> and a <c>const char*</c> parameter are marshalled by the runtime
/// (<c>MarshalAs</c> U1 and LPUTF8Str), not converted in a wrapper as the C# baseline does,
/// except in a fast function: SuppressGCTransition allows no marshalling, so there the extern is
/// blittable, kept in the private module, and a <c>let</c> function converts.</item>
/// <item>An array field becomes one field per element (<c>H0</c> to <c>H7</c>): F# has no
/// fixed-size buffers, and the sequential layout puts the elements where C does.</item>
/// <item>A bool field carries <c>MarshalAs</c> U1, so a struct passed by value is marshalled as
/// C's one-byte bool.</item>
/// <item>No span overloads: F# passes a span's memory through <c>fixed</c> itself.</item>
/// <item>F# has no protected access: a ProtectedInternal baseline is public (the caller reports
/// it, ASM0150).</item>
/// </list>
/// <para>
/// Every file the callers write starts with <c>#nowarn "9"</c>: native pointers are
/// "unverifiable" to F# (FS0009), which a consumer's TreatWarningsAsErrors would turn into errors.
/// The directive covers this file only.
/// </para>
/// </remarks>
internal static class FSharpEmitter
{
    /// <summary>The interop namespace, fully qualified (no open in generated code).</summary>
    private const string Interop = "global.System.Runtime.InteropServices";

    /// <summary>The F# keywords and reserved words a C parameter name may collide with: written in double backticks.</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "and", "as", "assert", "base", "begin", "class", "default", "delegate", "do", "done", "downcast",
        "downto", "elif", "else", "end", "exception", "extern", "false", "finally", "fixed", "for", "fun", "function",
        "global", "if", "in", "inherit", "inline", "interface", "internal", "lazy", "let", "match", "member", "module",
        "mutable", "namespace", "new", "not", "null", "of", "open", "or", "override", "private", "public", "rec",
        "return", "select", "sig", "static", "struct", "then", "to", "true", "try", "type", "upcast", "use", "val",
        "void", "when", "while", "with", "yield", "const", "asr", "land", "lor", "lsl", "lsr", "lxor", "mod", "atomic",
        "break", "checked", "component", "constraint", "constructor", "continue", "eager", "event", "external",
        "functor", "include", "method", "mixin", "object", "parallel", "process", "protected", "pure", "sealed",
        "tailcall", "trait", "virtual", "volatile", "params",
    };

    /// <summary>
    /// The symbol a package's F# baseline tests for one setting's value: the package's token
    /// prefix, then the setting and the value (<c>asmbindings_Test_Calc_NESTING_Files</c>). The
    /// package's targets add these to the F# consumer's DefineConstants, since F# has no #define.
    /// </summary>
    /// <param name="tokenPrefix">The package's token prefix ("asmbindings_Test_Calc_").</param>
    /// <param name="setting">NESTING, KIND, FUNCTIONS, VIRTUAL or SEALED.</param>
    /// <param name="value">The value as the targets spell it (Files, Static, true, ...).</param>
    /// <returns>The symbol.</returns>
    internal static string Symbol(string tokenPrefix, string setting, string value) => tokenPrefix + setting + "_" + value;

    /// <summary>
    /// Writes a library's F# baseline for one shape: the structs in the root namespace, then a
    /// module (static) or a class (instance) per C# baseline class, in the C# baseline's
    /// namespaces.
    /// </summary>
    /// <param name="output">Where to write (namespace fragments are appended; the caller writes the header and <c>#nowarn "9"</c>).</param>
    /// <param name="library">The library.</param>
    /// <param name="shape">The shape (namespace, nesting, members). Its Access is "internal" or "public"; ProtectedInternal is the caller's to turn into public.</param>
    /// <param name="structs">Every struct's C name and F# type, fully qualified (<c>global.Ns.Point</c>).</param>
    /// <param name="collisions">Receives each name F# could not hold twice; the class concerned is left out.</param>
    /// <param name="writeStructs">False leaves the structs out (a package's baseline writes them once, before its layouts).</param>
    /// <param name="symbols">For a package's baseline, the prefix of the VIRTUAL and SEALED symbols an instance class tests (null for a build-time baseline, whose shape decides).</param>
    /// <exception cref="ArgumentException">An API file the SDK did not write: an unknown C type, or a struct it does not declare.</exception>
    internal static void WriteBaseline(StringBuilder output, ApiLibraryModel library, BaselineShape shape,
        IReadOnlyDictionary<string, string> structs, List<string> collisions, bool writeStructs = true, string? symbols = null)
    {
        SortedDictionary<string, SortedDictionary<string, (string Source, List<ApiFunctionModel> Functions)>> namespaces = Layout(library, shape, collisions);
        if ((!writeStructs || library.Structs.Count == 0) && namespaces.Values.All(classes => classes.Count == 0))
        {
            return;
        }

        string access = shape.Members.TypeAccess;
        // In the structs' own namespace a struct is named plainly: F# cannot resolve
        // global.<Namespace>.Point inside the fragment that is still declaring <Namespace>
        // (measured 2026-11-28: FS0039 on every such field, and FS0001 "not an unmanaged type"
        // after). A folder's namespace, a later fragment, names it in full.
        Dictionary<string, string> local = Local(library);
        IEnumerable<string> order = new[] { shape.Namespace }.Concat(namespaces.Keys.Where(k => k != shape.Namespace));
        foreach (string ns in order)
        {
            namespaces.TryGetValue(ns, out var classes);
            bool root = ns == shape.Namespace;
            bool hasClasses = classes is not null && classes.Count > 0;
            if (!hasClasses && !(root && writeStructs && library.Structs.Count > 0))
            {
                continue;
            }

            IReadOnlyDictionary<string, string> names = root ? local : structs;
            output.Append("namespace ").Append(ns).Append("\n\n");
            if (root && writeStructs)
            {
                WriteStructs(output, library.Structs, access, local, collisions);
            }

            foreach (KeyValuePair<string, (string Source, List<ApiFunctionModel> Functions)> cls in classes ?? new SortedDictionary<string, (string, List<ApiFunctionModel>)>())
            {
                if (shape.Members.Static)
                {
                    WriteModule(output, library, cls.Key, cls.Value.Source, cls.Value.Functions, access, names);
                }
                else
                {
                    WriteClass(output, library, cls.Key, cls.Value.Source, cls.Value.Functions, access, shape, names, symbols);
                }
            }
        }
    }

    /// <summary>Every struct's C name and its F# name unqualified, for code in the structs' own namespace.</summary>
    /// <param name="library">The library.</param>
    /// <returns>C name to PascalCase name.</returns>
    private static Dictionary<string, string> Local(ApiLibraryModel library) =>
        library.Structs.ToDictionary(s => s.Name, s => CSharpEmitter.Pascal(s.Name), StringComparer.Ordinal);

    /// <summary>
    /// Writes the F# baseline an asm package carries (<c>contentFiles/fs/net7.0/AsmBindings/&lt;library&gt;.fs.pp</c>):
    /// the structs once, then every layout and kind, each under <c>#if</c> of the symbols the
    /// package's targets define for the consumer (<see cref="Symbol"/>), the namespace and the
    /// access as NuGet tokens.
    /// </summary>
    /// <param name="output">Where to write (after the header and <c>#nowarn "9"</c>).</param>
    /// <param name="library">The library, from the API file packed with it.</param>
    /// <param name="tokenPrefix">The tokens' and symbols' prefix ("asmbindings_Test_Calc_").</param>
    /// <param name="layoutCollisions">Receives, per nesting, each name F# cannot hold twice in that layout.</param>
    /// <param name="structCollisions">Receives each field name generated twice in one struct.</param>
    /// <remarks>
    /// F# has neither #define nor #elif nor #error, measured: the symbols come from the consumer's
    /// DefineConstants, the chain is nested #if/#else, and a layout whose names collide is written
    /// as it is: a consumer that chooses it gets F#'s own duplicate-name error, after the packer
    /// was warned (ASM0148, the same collisions as the C# baseline's). The instance classes test
    /// the VIRTUAL and SEALED symbols member by member, since those change F# syntax, not a token.
    /// </remarks>
    /// <exception cref="ArgumentException">An API file the SDK did not write.</exception>
    internal static void WritePackageBaseline(StringBuilder output, ApiLibraryModel library, string tokenPrefix,
        IDictionary<Nesting, List<string>> layoutCollisions, List<string> structCollisions)
    {
        string Token(string suffix) => "$" + tokenPrefix + suffix + "$";
        string ns = Token("namespace");
        string typeAccess = Token("typeaccess");
        var structs = library.Structs.ToDictionary(s => s.Name, s => "global." + ns + "." + CSharpEmitter.Pascal(s.Name), StringComparer.Ordinal);
        if (library.Structs.Count > 0)
        {
            output.Append("namespace ").Append(ns).Append("\n\n");
            WriteStructs(output, library.Structs, typeAccess, Local(library), structCollisions);
        }

        if (library.Functions.Count == 0)
        {
            return;
        }

        output.Append("#if ").Append(Symbol(tokenPrefix, "FUNCTIONS", "true")).Append('\n');
        int open = 0;
        foreach (Nesting nesting in CSharpEmitter.PackageLayouts)
        {
            var collisions = new List<string>();
            foreach (bool isStatic in new[] { true, false })
            {
                output.Append("#if ").Append(Symbol(tokenPrefix, "NESTING", nesting.ToString())).Append(" && ")
                    .Append(Symbol(tokenPrefix, "KIND", isStatic ? "Static" : "Instance")).Append('\n');
                open++;
                // The token is the access: the placeholders make TypeAccess return it as it is
                // (without them, an access other than "internal" reads as "public").
                var members = new MemberShape(typeAccess, isStatic, Virtual: false) { Tokens = new Placeholders(typeAccess, typeAccess, typeAccess, typeAccess, "") };
                var shape = new BaselineShape(ns, nesting, SpanOverloads: false, members, Sealed: false, Functions: true);
                var found = new List<string>();
                WriteBaseline(output, library, shape, structs, found, writeStructs: false, symbols: tokenPrefix);
                if (isStatic)
                {
                    // The instance variant declares the same names: its collisions are the same.
                    collisions.AddRange(found);
                }

                output.Append("#else\n");
            }

            layoutCollisions[nesting] = collisions;
        }

        // The last #else: a combination no layout knows, which only a consumer that defines the
        // symbols by hand reaches (the package's targets check every value first, ASM0146). F#
        // has no #error: the name of a value that does not exist carries the message, and the
        // compile fails with it (FS0039).
        output.Append("namespace ").Append(ns).Append("\n\n");
        output.Append("module private AsmBindingsCheck =\n");
        output.Append("    let private unchecked = ``ASM0146: the AsmBindings settings of ").Append(library.Library)
            .Append(" reached the F# baseline unchecked; restore and build instead of defining its symbols by hand``\n\n");
        for (int i = 0; i < open; i++)
        {
            output.Append("#endif\n");
        }

        output.Append("#endif\n");
    }

    /// <summary>
    /// The baseline's layout, by the C# baseline's rules (the same names, so the same collisions):
    /// namespace to class to the functions it holds and what it stands for.
    /// </summary>
    /// <param name="library">The library.</param>
    /// <param name="shape">The shape.</param>
    /// <param name="collisions">Receives each name that cannot be held twice; the class concerned is left out.</param>
    /// <returns>The namespaces, each with its classes, sorted ordinally.</returns>
    private static SortedDictionary<string, SortedDictionary<string, (string Source, List<ApiFunctionModel> Functions)>> Layout(
        ApiLibraryModel library, BaselineShape shape, List<string> collisions)
    {
        var namespaces = new SortedDictionary<string, SortedDictionary<string, (string Source, List<ApiFunctionModel> Functions)>>(StringComparer.Ordinal);
        if (!shape.Functions)
        {
            return namespaces;
        }

        foreach (ApiFunctionModel function in library.Functions)
        {
            string[] path = function.File.Split('/');
            string[] folders = path.Take(path.Length - 1).ToArray();
            (string ns, string cls, string source) = shape.Nesting switch
            {
                Nesting.Files => (Join(shape.Namespace, folders), CSharpEmitter.Pascal(path[path.Length - 1]), function.File),
                Nesting.Folders when folders.Length > 0 => (Join(shape.Namespace, folders.Take(folders.Length - 1)), CSharpEmitter.Pascal(folders[folders.Length - 1]), string.Join("/", folders)),
                _ => (shape.Namespace, CSharpEmitter.RootClassName, "the library " + library.Library),
            };
            if (!namespaces.TryGetValue(ns, out var classes))
            {
                classes = new SortedDictionary<string, (string, List<ApiFunctionModel>)>(StringComparer.Ordinal);
                namespaces[ns] = classes;
            }

            if (!classes.TryGetValue(cls, out var entry))
            {
                entry = (source, new List<ApiFunctionModel>());
                classes[cls] = entry;
            }

            entry.Functions.Add(function);
        }

        // The C# baseline's suffix rule (answer.asm's class is AnswerAsm), then its two checks:
        // a class named like a struct of the root namespace, a class named like a namespace beside it.
        foreach (var ns in namespaces)
        {
            foreach (string cls in ns.Value.Keys.ToList())
            {
                var entry = ns.Value[cls];
                string name = CSharpEmitter.ClassName(cls, entry.Functions);
                if (name == cls)
                {
                    continue;
                }

                ns.Value.Remove(cls);
                if (ns.Value.TryGetValue(name, out var taken))
                {
                    collisions.Add($"{entry.Source} becomes the class {ns.Key}.{name}, and so does {taken.Source}");
                    continue;
                }

                ns.Value[name] = entry;
            }
        }

        var structNames = new HashSet<string>(library.Structs.Select(s => CSharpEmitter.Pascal(s.Name)), StringComparer.Ordinal);
        foreach (var ns in namespaces)
        {
            foreach (string cls in ns.Value.Keys.ToList())
            {
                string full = ns.Key + "." + cls;
                if (ns.Key == shape.Namespace && structNames.Contains(cls))
                {
                    collisions.Add($"{ns.Value[cls].Source} becomes the class {full}, the name of a struct");
                    ns.Value.Remove(cls);
                }
                else if (namespaces.Keys.Any(other => other == full || other.StartsWith(full + ".", StringComparison.Ordinal)))
                {
                    collisions.Add($"{ns.Value[cls].Source} becomes the class {full}, and a folder the namespace {full}");
                    ns.Value.Remove(cls);
                }
            }
        }

        return namespaces;
    }

    /// <summary>
    /// Writes the static shape's module: each function an <c>extern</c> (direct, as the C#
    /// baseline's), except a fast function that needs marshalling, whose blittable extern goes to
    /// a private module before it and which a <c>let</c> function converts for.
    /// </summary>
    /// <param name="output">Where to write.</param>
    /// <param name="library">The library (its import name).</param>
    /// <param name="name">The module's name.</param>
    /// <param name="source">What it stands for, for its summary.</param>
    /// <param name="functions">Its functions.</param>
    /// <param name="access">"internal" or "public" (or the package's token).</param>
    /// <param name="structs">The structs' F# types.</param>
    private static void WriteModule(StringBuilder output, ApiLibraryModel library, string name, string source, List<ApiFunctionModel> functions,
        string access, IReadOnlyDictionary<string, string> structs)
    {
        List<ApiFunctionModel> converted = functions.Where(f => f.Fast && NeedsMarshalling(f)).ToList();
        string native = "``__" + name + "Native``";
        if (converted.Count > 0)
        {
            output.Append("/// <summary>The blittable externs behind the fast functions of ").Append(Xml(source)).Append(" that convert bools or strings.</summary>\n");
            output.Append("module private ").Append(native).Append(" =\n");
            foreach (ApiFunctionModel function in converted)
            {
                WriteExtern(output, 1, library.Library, function, CSharpEmitter.Pascal(function.Name), blittable: true, structs);
            }

            output.Append('\n');
        }

        output.Append("/// <summary>The functions of ").Append(Xml(source)).Append(" (the asm library ").Append(Xml(library.Library)).Append(").</summary>\n");
        output.Append("module ").Append(access).Append(' ').Append(name).Append(" =\n");
        foreach (ApiFunctionModel function in functions)
        {
            string method = CSharpEmitter.Pascal(function.Name);
            if (function.Fast && NeedsMarshalling(function))
            {
                Summary(output, 1, function);
                Indent(output, 1).Append("let ").Append(method).Append(" (").Append(Parameters(function, structs)).Append(") : ")
                    .Append(ManagedType(function.Returns, structs)).Append(" =\n");
                WriteConvertingBody(output, 2, function, native + "." + method);
                output.Append('\n');
            }
            else
            {
                WriteExtern(output, 1, library.Library, function, method, blittable: false, structs);
            }
        }

        output.Append('\n');
    }

    /// <summary>
    /// Writes the instance shape's class: its externs in a private module before it, then a
    /// class whose members call them (overridable when the shape is virtual: <c>abstract</c> with
    /// a <c>default</c>; <c>[&lt;Sealed&gt;]</c> when it is sealed). In a package's baseline both
    /// are under the symbols' <c>#if</c>.
    /// </summary>
    /// <param name="output">Where to write.</param>
    /// <param name="library">The library (its import name).</param>
    /// <param name="name">The class's name.</param>
    /// <param name="source">What it stands for, for its summary.</param>
    /// <param name="functions">Its functions.</param>
    /// <param name="access">"internal" or "public" (or the package's token).</param>
    /// <param name="shape">The shape (Virtual, Sealed).</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <param name="symbols">A package's symbol prefix, or null.</param>
    private static void WriteClass(StringBuilder output, ApiLibraryModel library, string name, string source, List<ApiFunctionModel> functions,
        string access, BaselineShape shape, IReadOnlyDictionary<string, string> structs, string? symbols)
    {
        string native = "``__" + name + "Native``";
        output.Append("/// <summary>The externs behind the class ").Append(name).Append(".</summary>\n");
        output.Append("module private ").Append(native).Append(" =\n");
        foreach (ApiFunctionModel function in functions)
        {
            // Blittable when the function is fast (no marshalling under SuppressGCTransition): the
            // member converts. Otherwise the runtime marshals, as in the static shape.
            WriteExtern(output, 1, library.Library, function, CSharpEmitter.Pascal(function.Name), blittable: function.Fast, structs);
        }

        output.Append('\n');
        if (symbols is not null)
        {
            output.Append("#if ").Append(Symbol(symbols, "SEALED", "true")).Append('\n').Append("[<Sealed>]\n").Append("#endif\n");
        }
        else if (shape.Sealed)
        {
            output.Append("[<Sealed>]\n");
        }

        output.Append("/// <summary>The functions of ").Append(Xml(source)).Append(" (the asm library ").Append(Xml(library.Library)).Append("), as instance members.</summary>\n");
        output.Append("type ").Append(access).Append(' ').Append(name).Append("() =\n");
        foreach (ApiFunctionModel function in functions)
        {
            string method = CSharpEmitter.Pascal(function.Name);
            string target = native + "." + method;
            if (symbols is not null)
            {
                output.Append("#if ").Append(Symbol(symbols, "VIRTUAL", "true")).Append('\n');
                WriteMember(output, function, method, target, isVirtual: true, structs);
                output.Append("#else\n");
                WriteMember(output, function, method, target, isVirtual: false, structs);
                output.Append("#endif\n");
            }
            else
            {
                WriteMember(output, function, method, target, shape.Members.Virtual, structs);
            }
        }

        output.Append('\n');
    }

    /// <summary>Writes one instance member (or an abstract member and its default) that calls the extern.</summary>
    /// <param name="output">Where to write.</param>
    /// <param name="function">The function.</param>
    /// <param name="method">The member's name.</param>
    /// <param name="target">The extern it calls, qualified by its private module.</param>
    /// <param name="isVirtual">Overridable: <c>abstract</c> with a <c>default</c>.</param>
    /// <param name="structs">The structs' F# types.</param>
    private static void WriteMember(StringBuilder output, ApiFunctionModel function, string method, string target, bool isVirtual, IReadOnlyDictionary<string, string> structs)
    {
        string returns = ManagedType(function.Returns, structs);
        Summary(output, 1, function);
        if (isVirtual)
        {
            string signature = function.Parameters.Count == 0
                ? "unit"
                : string.Join(" * ", function.Parameters.Select((p, i) => ParameterName(p, i) + ": " + ParameterType(p.Type, structs)));
            Indent(output, 1).Append("abstract ").Append(method).Append(": ").Append(signature).Append(" -> ").Append(returns).Append('\n');
            Indent(output, 1).Append("default _.").Append(method).Append('(').Append(Parameters(function, structs)).Append(") : ").Append(returns).Append(" =\n");
        }
        else
        {
            Indent(output, 1).Append("member _.").Append(method).Append('(').Append(Parameters(function, structs)).Append(") : ").Append(returns).Append(" =\n");
        }

        if (function.Fast && NeedsMarshalling(function))
        {
            WriteConvertingBody(output, 2, function, target);
        }
        else
        {
            Indent(output, 2).Append(target).Append('(').Append(string.Join(", ", function.Parameters.Select((p, i) => ParameterName(p, i)))).Append(")\n");
        }
    }

    /// <summary>
    /// Writes an <c>extern</c> declaration: C-style types, the runtime's marshalling for bool and
    /// <c>const char*</c> (or, blittable, a byte and a byte pointer), SuppressGCTransition for a
    /// fast function.
    /// </summary>
    /// <param name="output">Where to write.</param>
    /// <param name="indent">The indentation.</param>
    /// <param name="library">The import name.</param>
    /// <param name="function">The function.</param>
    /// <param name="method">The extern's name.</param>
    /// <param name="blittable">True for the blittable form (bool as byte, const char* as byte*), which a fast function needs.</param>
    /// <param name="structs">The structs' F# types.</param>
    private static void WriteExtern(StringBuilder output, int indent, string library, ApiFunctionModel function, string method, bool blittable,
        IReadOnlyDictionary<string, string> structs)
    {
        Summary(output, indent, function);
        Indent(output, indent).Append("[<").Append(Interop).Append(".DllImport(\"").Append(library).Append("\", EntryPoint = \"")
            .Append(function.Name).Append("\", ExactSpelling = true)>]\n");
        if (function.Fast)
        {
            Indent(output, indent).Append("[<").Append(Interop).Append(".SuppressGCTransition>]\n");
        }

        Indent(output, indent).Append("extern ");
        if (!blittable && IsBool(function.Returns))
        {
            output.Append("[<return: ").Append(Interop).Append(".MarshalAs(").Append(Interop).Append(".UnmanagedType.U1)>] ");
        }

        output.Append(blittable && IsBool(function.Returns) ? "byte" : ExternType(function.Returns, structs)).Append(' ').Append(method).Append('(');
        for (int i = 0; i < function.Parameters.Count; i++)
        {
            ApiTypeModel type = function.Parameters[i].Type;
            output.Append(i == 0 ? "" : ", ");
            if (IsBool(type))
            {
                output.Append(blittable ? "byte" : "[<" + Interop + ".MarshalAs(" + Interop + ".UnmanagedType.U1)>] bool");
            }
            else if (IsString(type))
            {
                output.Append(blittable ? "byte*" : "[<" + Interop + ".MarshalAs(" + Interop + ".UnmanagedType.LPUTF8Str)>] string");
            }
            else
            {
                output.Append(ExternType(type, structs));
            }

            output.Append(' ').Append(ParameterName(function.Parameters[i], i));
        }

        output.Append(")\n\n");
    }

    /// <summary>
    /// Writes the body that converts for a blittable extern: each string to UTF-8 in unmanaged
    /// memory (freed whatever the call does), each bool to 1 or 0, a bool result read as non-zero.
    /// </summary>
    /// <param name="output">Where to write.</param>
    /// <param name="indent">The body's indentation.</param>
    /// <param name="function">The function.</param>
    /// <param name="target">The blittable extern, qualified.</param>
    private static void WriteConvertingBody(StringBuilder output, int indent, ApiFunctionModel function, string target)
    {
        int[] strings = Enumerable.Range(0, function.Parameters.Count).Where(i => IsString(function.Parameters[i].Type)).ToArray();
        foreach (int i in strings)
        {
            Indent(output, indent).Append("let __s").Append(i).Append(" = ").Append(Interop).Append(".Marshal.StringToCoTaskMemUTF8(")
                .Append(ParameterName(function.Parameters[i], i)).Append(")\n");
        }

        var arguments = new List<string>();
        for (int i = 0; i < function.Parameters.Count; i++)
        {
            ApiTypeModel type = function.Parameters[i].Type;
            string name = ParameterName(function.Parameters[i], i);
            arguments.Add(IsString(type) ? "global.Microsoft.FSharp.NativeInterop.NativePtr.ofNativeInt<byte> __s" + i
                : IsBool(type) ? "(if " + name + " then 1uy else 0uy)"
                : name);
        }

        string call = target + "(" + string.Join(", ", arguments) + ")";
        string result = IsBool(function.Returns) ? call + " <> 0uy" : call;
        if (strings.Length == 0)
        {
            Indent(output, indent).Append(result).Append('\n');
            return;
        }

        Indent(output, indent).Append("try\n");
        Indent(output, indent + 1).Append(result).Append('\n');
        Indent(output, indent).Append("finally\n");
        foreach (int i in strings)
        {
            Indent(output, indent + 1).Append(Interop).Append(".Marshal.FreeCoTaskMem(__s").Append(i).Append(")\n");
        }
    }

    /// <summary>
    /// Writes the library's STRUCTs: sequential F# structs of <c>val mutable</c> fields, an array
    /// as one field per element, a bool marshalled as one byte. Each summary states the C line, the
    /// size and every offset, as the C# baseline's do.
    /// </summary>
    /// <param name="output">Where to write.</param>
    /// <param name="library">The library's structs.</param>
    /// <param name="access">"internal" or "public" (or the package's token).</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <param name="collisions">Receives each field name generated twice in one struct (an expanded element's name among them).</param>
    private static void WriteStructs(StringBuilder output, IEnumerable<ApiStructModel> library, string access,
        IReadOnlyDictionary<string, string> structs, List<string> collisions)
    {
        foreach (ApiStructModel model in library)
        {
            string name = CSharpEmitter.Pascal(model.Name);
            output.Append("/// <summary><c>STRUCT ").Append(Xml(model.Declaration)).Append("</c>: ").Append(model.Size)
                .Append(" bytes, aligned to ").Append(model.Alignment).Append(".</summary>\n");
            output.Append("[<Struct; ").Append(Interop).Append(".StructLayout(").Append(Interop).Append(".LayoutKind.Sequential)>]\n");
            output.Append("type ").Append(access).Append(' ').Append(name).Append(" =\n");
            var fieldNames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ApiStructFieldModel field in model.Fields)
            {
                string fieldName = CSharpEmitter.Pascal(field.Name);
                if (fieldName == name)
                {
                    fieldName = "Value";
                }

                string type = ManagedType(field.Type, structs);
                string[] names = field.Count is int count ? Enumerable.Range(0, count).Select(i => fieldName + i).ToArray() : new[] { fieldName };
                for (int i = 0; i < names.Length; i++)
                {
                    if (fieldNames.TryGetValue(names[i], out string? other))
                    {
                        collisions.Add($"the fields {other} and {field.Name} of struct {model.Name} both become {name}.{names[i]}");
                        continue;
                    }

                    fieldNames[names[i]] = field.Name;
                    output.Append("    /// <summary><c>").Append(Xml(Spelling(field))).Append("</c>")
                        .Append(field.Count is null ? "" : ", element " + i)
                        .Append(", at offset ").Append(field.Offset + (i * ElementSize(field.Type))).Append(".</summary>\n");
                    if (IsBool(field.Type))
                    {
                        output.Append("    [<field: ").Append(Interop).Append(".MarshalAs(").Append(Interop).Append(".UnmanagedType.U1)>]\n");
                    }

                    // A pointer, and a struct that may hold one, "admits no default" to F#, which
                    // then refuses the struct's zero constructor (FS0688, measured with a
                    // nativeptr field); DefaultValue(false) says zero is fine, as C has it.
                    if (type.StartsWith("nativeptr<", StringComparison.Ordinal) || field.Type.IsStruct)
                    {
                        output.Append("    [<global.Microsoft.FSharp.Core.DefaultValue(false)>]\n");
                    }

                    output.Append("    val mutable ").Append(names[i]).Append(": ").Append(type).Append('\n');
                }
            }

            output.Append('\n');
        }
    }

    /// <summary>The size of an array element, for an expanded element's offset: the C type's, or a pointer's.</summary>
    /// <param name="type">The element type (arrays hold primitive scalars only: the SDK refuses others).</param>
    /// <returns>The size in bytes.</returns>
    private static int ElementSize(ApiTypeModel type) =>
        type.Callback is not null || type.Pointers > 0 ? IntPtr.Size : type.Base switch
        {
            "bool" or "char" or "int8_t" or "uint8_t" => 1,
            "int16_t" or "uint16_t" => 2,
            "int32_t" or "uint32_t" or "float" => 4,
            "int64_t" or "uint64_t" or "double" => 8,
            _ => IntPtr.Size,
        };

    /// <summary>A field's C declaration, for its summary ("uint32_t h[8]", "const uint8_t* data").</summary>
    /// <param name="field">The field.</param>
    /// <returns>The declaration.</returns>
    private static string Spelling(ApiStructFieldModel field)
    {
        if (field.Type.Callback is not null)
        {
            return "function pointer " + field.Name;
        }

        return (field.Type.Const ? "const " : "") + field.Type.Base + new string('*', field.Type.Pointers) + " " + field.Name
            + (field.Count is int n ? "[" + n + "]" : "");
    }

    /// <summary>The parameters of a let function or a member: "a: int32, b: int32".</summary>
    /// <param name="function">The function.</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <returns>The parameter list's text.</returns>
    private static string Parameters(ApiFunctionModel function, IReadOnlyDictionary<string, string> structs) =>
        string.Join(", ", function.Parameters.Select((p, i) => ParameterName(p, i) + ": " + ParameterType(p.Type, structs)));

    /// <summary>A parameter's F# type in a member or let function: a const char* is a string, a bool a bool, the rest as <see cref="ManagedType"/>.</summary>
    /// <param name="type">The type.</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <returns>The F# type.</returns>
    private static string ParameterType(ApiTypeModel type, IReadOnlyDictionary<string, string> structs) =>
        IsString(type) ? "string" : ManagedType(type, structs);

    /// <summary>A type in F# type syntax: <c>nativeptr&lt;T&gt;</c> per pointer level, <c>nativeint</c> for void* and function pointers, unit for void.</summary>
    /// <param name="type">The type.</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <returns>The F# type.</returns>
    private static string ManagedType(ApiTypeModel type, IReadOnlyDictionary<string, string> structs)
    {
        if (type.Callback is not null)
        {
            return "nativeint";
        }

        (string baseType, int pointers) = VoidPointer(type, structs);
        if (pointers == 0 && baseType == "void")
        {
            return "unit";
        }

        string spelled = baseType;
        for (int i = 0; i < pointers; i++)
        {
            spelled = "nativeptr<" + spelled + ">";
        }

        return spelled;
    }

    /// <summary>A type in an extern's C-style syntax: <c>int32*</c>, <c>byte*</c>, <c>nativeint</c> for void* and function pointers.</summary>
    /// <param name="type">The type.</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <returns>The F# extern type.</returns>
    private static string ExternType(ApiTypeModel type, IReadOnlyDictionary<string, string> structs)
    {
        if (type.Callback is not null)
        {
            return "nativeint";
        }

        (string baseType, int pointers) = VoidPointer(type, structs);
        return baseType + new string('*', pointers);
    }

    /// <summary>A type's F# base and pointer count, a void pointer folded into nativeint (<c>void*</c> is nativeint, <c>void**</c> a pointer to one).</summary>
    /// <param name="type">The type (not a function pointer).</param>
    /// <param name="structs">The structs' F# types.</param>
    /// <returns>The base and the pointer levels left.</returns>
    /// <exception cref="ArgumentException">A struct the library does not declare, or an unknown C type.</exception>
    private static (string Base, int Pointers) VoidPointer(ApiTypeModel type, IReadOnlyDictionary<string, string> structs)
    {
        if (type.IsStruct)
        {
            return structs.TryGetValue(type.Base, out string? name)
                ? (name, type.Pointers)
                : throw new ArgumentException($"the struct '{type.Base}' is not declared in the API file", nameof(type));
        }

        return type.Base == "void" && type.Pointers > 0 ? ("nativeint", type.Pointers - 1) : (BaseType(type.Base), type.Pointers);
    }

    /// <summary>The F# type of a C base type: same size and signedness (the C# baseline's mapping, in F#'s names).</summary>
    /// <param name="baseType">The C base type.</param>
    /// <returns>The F# type.</returns>
    /// <exception cref="ArgumentException">A base type the SDK's parser does not produce.</exception>
    internal static string BaseType(string baseType) => baseType switch
    {
        "void" => "void",
        "bool" => "bool",
        "char" => "byte",
        "int8_t" => "sbyte",
        "uint8_t" => "byte",
        "int16_t" => "int16",
        "uint16_t" => "uint16",
        "int32_t" => "int32",
        "uint32_t" => "uint32",
        "int64_t" => "int64",
        "uint64_t" => "uint64",
        "size_t" => "unativeint",
        "ptrdiff_t" => "nativeint",
        "intptr_t" => "nativeint",
        "uintptr_t" => "unativeint",
        "float" => "float32",
        "double" => "double",
        _ => throw new ArgumentException($"unknown C base type '{baseType}'", nameof(baseType)),
    };

    /// <summary>A parameter's F# name: its C name (in double backticks when it is an F# keyword), or arg0, arg1, ... for an unnamed one.</summary>
    /// <param name="parameter">The parameter.</param>
    /// <param name="index">Its position.</param>
    /// <returns>The name.</returns>
    private static string ParameterName(ApiParameterModel parameter, int index) =>
        parameter.Name is null ? "arg" + index : Keywords.Contains(parameter.Name) ? "``" + parameter.Name + "``" : parameter.Name;

    /// <summary>Whether a function's signature needs the runtime's marshalling in the direct form: a bool anywhere, or a const char* parameter.</summary>
    /// <param name="function">The function.</param>
    /// <returns>True when a fast function must convert in F# code instead.</returns>
    private static bool NeedsMarshalling(ApiFunctionModel function) =>
        IsBool(function.Returns) || function.Parameters.Any(p => IsBool(p.Type) || IsString(p.Type));

    /// <summary>Whether a type is a const char* (a C string).</summary>
    /// <param name="type">The type.</param>
    /// <returns>True for const char*.</returns>
    private static bool IsString(ApiTypeModel type) => type.Callback is null && type.Base == "char" && type.Const && type.Pointers == 1;

    /// <summary>Whether a type is a plain bool.</summary>
    /// <param name="type">The type.</param>
    /// <returns>True for bool.</returns>
    private static bool IsBool(ApiTypeModel type) => type.Callback is null && type.Base == "bool" && type.Pointers == 0;

    /// <summary>Writes a binding's summary: the C prototype.</summary>
    /// <param name="output">Where to write.</param>
    /// <param name="indent">The indentation.</param>
    /// <param name="function">The function.</param>
    private static void Summary(StringBuilder output, int indent, ApiFunctionModel function) =>
        Indent(output, indent).Append("/// <summary><c>").Append(Xml(function.Prototype)).Append("</c></summary>\n");

    /// <summary>A namespace and the PascalCase names of folders under it.</summary>
    /// <param name="root">The namespace.</param>
    /// <param name="folders">The folders, outermost first.</param>
    /// <returns>"Demo.Native.Simd" for ("Demo.Native", ["simd"]).</returns>
    private static string Join(string root, IEnumerable<string> folders) =>
        string.Join(".", new[] { root }.Concat(folders.Select(CSharpEmitter.Pascal)));

    /// <summary>Escapes text for an XML doc comment.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The escaped text.</returns>
    private static string Xml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>Appends the indentation of a level (four spaces each, F#'s offside rule needs them consistent).</summary>
    /// <param name="output">Where to write.</param>
    /// <param name="level">The level.</param>
    /// <returns>The output, for chaining.</returns>
    private static StringBuilder Indent(StringBuilder output, int level) => output.Append(' ', level * 4);
}
