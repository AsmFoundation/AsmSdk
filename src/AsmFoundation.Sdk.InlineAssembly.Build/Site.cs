namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>One text at one place in C#, for one CPU: the call that C# makes there, and the machine code for each system of that CPU.</summary>
/// <remarks>
/// C# is compiled once for all systems. So a text that several systems run has one place for each CPU, and the versions of a
/// place, the text itself and its translation for Windows, take the same values and give back the same ones. Where they do not,
/// each version gets a place of its own, see <see cref="Interface"/>.
/// </remarks>
/// <param name="index">Its number in the images' tables and in the generated names.</param>
/// <param name="versions">What runs on each system of its CPU, the one that the text was written for first.</param>
/// <param name="file">The C# file.</param>
/// <param name="line">The line there, counted from 1.</param>
internal sealed class Site(int index, IReadOnlyList<AsmVersion> versions, string file, int line)
{
    /// <summary>Its number in the images' tables and in the generated names.</summary>
    public int Index { get; } = index;
    /// <summary>The C# file, for the assembler's messages.</summary>
    public string File { get; } = file;
    /// <summary>The line of the text's first line there, counted from 1.</summary>
    public int Line { get; } = line;
    /// <summary>What runs on each system of the place's CPU.</summary>
    public IReadOnlyDictionary<AsmSystem, AsmVersion> Versions { get; } = versions.ToDictionary(v => v.System);
    /// <summary>The text that stands for all versions wherever only their values matter, which are the same.</summary>
    public AsmText Text { get; } = versions[0].Text!;
    /// <summary>True for x64, false for ARM64.</summary>
    public bool X64 => Text.X64;

    /// <summary>Whether a block stands in an async method or an iterator. Its memory for changed values needs a type then that C# cannot move away from the stack.</summary>
    public bool Held { get; set; }
    /// <summary>Whether a value in an expression declares the local itself whose address its text wants when it is called. In a query C# allows no declaration, and where it moves the code to another method the address would not last.</summary>
    public bool Passes { get; set; }
    /// <summary>Whether its text may have something on the stack in the middle of .NET's code, because the function around it can be given a stackalloc and is where that helps, see <see cref="Blocks.Steady"/>.</summary>
    public bool Steady { get; set; }
    /// <summary>The number by which its place is found again in .NET's machine code.</summary>
    public ulong Key { get; set; }
    /// <summary>How many instructions without a meaning C# leaves behind the call, so that the text has room there.</summary>
    public int Spare { get; set; }
    /// <summary>The text's own machine code on each system: how long it is, and whether it is the same wherever it lies.</summary>
    public Dictionary<AsmSystem, (int Length, bool Same)> Bodies { get; } = [];
    /// <summary>Whether the call that marks a block's place goes without the address of the C# local that the function wants.</summary>
    /// <remarks>The function keeps its way back there. A text in the middle of .NET's code has none, and only changed values that go back through memory need the local in both cases.</remarks>
    public bool Bare => Text is { Block: true, ThroughMemory: false } && Rooms.Longs > 0;
    /// <summary>Writes the C# that takes the text's place. It can be asked only when the machine code is there, because that says how much room C# has to leave.</summary>
    public Func<string>? Write { get; set; }

    /// <summary>What has to be kept while the text runs as a function, and where. Both halves of the generated code follow it: the machine code around the text, and the C# that calls it.</summary>
    /// <exception cref="AsmException">More values than registers.</exception>
    public Rooms Rooms => field ??= new Rooms(this);

    /// <summary>What a text allows on one system: the numbers of AsmTraits in the package's AsmInside.cs.</summary>
    /// <param name="system">The system.</param>
    /// <returns>1 when it can stand in the middle of .NET's code, 2 when it moves the stack pointer, 4 when the call with its key takes the same values as its function; 0 for a system that the place is not for.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public int Traits(AsmSystem system)
    {
        if (!Versions.TryGetValue(system, out AsmVersion? version)) return 0;
        // A value in a place where its method has to declare the local: the call with the key lacks the address then, so neither of the two can be put in the other's place.
        if (!Text.Block && Rooms.Longs > 0 && !Passes) return 0;
        bool direct = !Text.Block || Rooms.Longs == 0 || Text.ThroughMemory;
        return 1 | (version.Text!.Stack.Moves ? 2 : 0) | (direct ? 4 : 0);
    }

    /// <summary>Why the text cannot stand in the middle of .NET's code, where only the machine code shows it.</summary>
    /// <param name="system">The system.</param>
    /// <returns>The reason, to follow "because"; null when it can.</returns>
    /// <exception cref="AsmException">More values than registers.</exception>
    public string? Obstacle(AsmSystem system)
    {
        (int length, bool same) = Bodies[system];
        // The analyzer has asked for everything else already. These two stay: a mistake there must not become a wrong program.
        AsmText text = Versions[system].Text!;
        return length > AsmInlining.Longest ? $"it has {length} bytes, and there is room for {AsmInlining.Longest}. Put it into a function of its own, with AsmFoundation.Sdk for example, or part it in two"
            : !same ? "it comes out different in another place, as with align. Nobody knows yet where in C#'s machine code it will be"
            : text.Stack.Moves && !Steady ? "it moves the stack pointer where .NET cannot follow"
            : (Traits(system) & 1) == 0 ? "it calls a function in the middle of an expression, in a query, an async method or an iterator. Write it as a statement: asm = \"...\";"
            : null;
    }

    /// <summary>All that the C# around a text has to know about it. Two versions can share a place when this is the same.</summary>
    /// <param name="text">The text of a version.</param>
    /// <returns>Its values, the ones that come back, and how the text ends, in one string.</returns>
    public static string Interface(AsmText text) =>
        $"{(text.X64 ? "x64" : "arm64")}|{text.Flow}|{text.ThroughMemory}|{string.Join("\u0002", text.Operands.Select(o => o.Name))}|{string.Join("\u0002", text.Back.Select(o => o.Name))}";
}

/// <summary>A failure that is worded as a diagnostic already, so that MSBuild and editors show it at the right place.</summary>
/// <param name="message">The diagnostics, one a line.</param>
internal sealed class AsmException(string message) : Exception(message);
