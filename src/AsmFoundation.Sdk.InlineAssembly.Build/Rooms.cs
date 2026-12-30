namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Where the way back to C# waits while a text runs as a function, and no register is left for it.</summary>
internal enum Keep
{
    /// <summary>No memory is needed: the way back is in a register.</summary>
    Nowhere,
    /// <summary>Windows: the 32 bytes at the stack pointer, which every function leaves to the ones that it calls.</summary>
    Home,
    /// <summary>System V: the 128 bytes below the stack pointer, which not even a signal handler writes to.</summary>
    Below,
    /// <summary>A local variable of the C# function. Its address comes as the last argument.</summary>
    Local,
}

/// <summary>What surrounds a text as a function on one system: the registers of its values, and the place of its way back to C#.</summary>
/// <remarks>
/// A text stands in the middle of .NET's code wherever the package can put it there. Until it is there, and in a process where it
/// cannot be, C# calls it. A call leaves its return address on the stack, and a function that needs room moves the stack pointer
/// further down. A text gets neither: the return address is taken off before the text's first line and put back behind its last
/// one, and it waits in memory that is there already. So the stack pointer in a text is always the C# function's own.
/// </remarks>
internal sealed class Room
{
    /// <summary>The registers of the text's values.</summary>
    public AsmPlan Plan { get; }
    /// <summary>The memory that is used.</summary>
    public Keep Keep { get; }
    /// <summary>The register that holds the way back to C# while the text runs; null when it waits in memory, or on ARM64 in x30, where it came.</summary>
    public string? Way { get; }
    /// <summary>The place of the way back in the kept memory; null when it is in a register.</summary>
    public int? WayAt { get; }
    /// <summary>The register that the local's address stays in; null when it has to be read from the stack once more at the end.</summary>
    public string? Address { get; }
    /// <summary>How many times eight bytes the local needs here, for results and for the way back. 0 without one.</summary>
    public int Longs { get; }
    /// <summary>Whether the local's address needs a place on the stack, because the text leaves no register for it.</summary>
    public bool Homeless { get; }

    /// <summary>Decides for one system.</summary>
    /// <param name="site">The place in C#.</param>
    /// <param name="system">The system.</param>
    /// <param name="fill">How many values without a meaning C# passes in front of the local's address.</param>
    /// <exception cref="AsmException">More values than registers. The analyzer says it first; this is so that a mistake there cannot become a wrong program.</exception>
    public Room(Site site, AsmSystem system, int fill)
    {
        AsmText text = site.Versions[system].Text!;
        Plan = new AsmPlan(text, system, text.ThroughMemory, fill);
        if (Plan.Missing is not null) throw new AsmException($"{site.File}({site.Line}): error ASM0291: No register is left for '{Plan.Missing.Operand?.Name ?? "the results"}' on {AsmSpelling.Place(system)}");
        Way = Free(Plan, text.ThroughMemory, text.CanStop);
        bool away = Way is null && Returns(Plan);
        if (!text.ThroughMemory)
        {
            // Best first: a register, then memory that costs nothing, then a local of the C# function.
            if (!away) return;
            if (system == AsmSystem.Windows && text.Stack.Use != AsmStackUse.Anything) Keep = Keep.Home;
            else if (system == AsmSystem.SystemV && text.Stack.Use == AsmStackUse.None) Keep = Keep.Below;
            else
            {
                Keep = Keep.Local;
                var with = new AsmPlan(text, system, true, fill);
                // The result's register is no place for the address: the result comes while the address is still needed. And one of C#'s own
                // registers is none for anything. Then the address waits on the stack, as in every text that calls a function.
                Homeless = with.Missing is not null || with.Address is "rax" or "x0" || with.Saved.Any(r => r != "x30");
                if (!Homeless) Plan = with;
                Way = Free(Plan, true, text.CanStop);
                away = Way is null && Returns(Plan);
            }
        }
        else Keep = Keep.Local;
        if (Keep == Keep.Local && !Homeless) Address = Plan.Address;

        // Results first, because C# reads them by their numbers. Below the stack pointer it goes downwards, and the first
        // place there is where the call has left its return address anyway.
        int at = Keep == Keep.Local && text.ThroughMemory ? 8 * (text.Back.Count + (text.Flow == AsmFlow.Either ? 1 : 0)) : 0;
        if (away)
        {
            WayAt = Keep == Keep.Below ? -8 : at;
            at += 8;
        }
        Longs = Keep == Keep.Local ? at / 8 : 0;
    }

    /// <summary>Whether the way back to C# has to be kept somewhere.</summary>
    /// <param name="plan">The registers.</param>
    /// <returns>Always on x64, where it lies on the stack; on ARM64 only when the text overwrites x30.</returns>
    private static bool Returns(AsmPlan plan) => plan.System != AsmSystem.Arm64 || plan.Saved.Contains("x30");

    /// <summary>A register for the way back: one that a called function may change, that the text does not touch, and that no value comes or stays in.</summary>
    /// <param name="plan">The registers of the text's values.</param>
    /// <param name="address">Whether the address of a local comes, too, and is still needed when the way back is put away.</param>
    /// <param name="stops">Whether the text says in x1 which exception C# shall throw, before the way back is needed.</param>
    /// <returns>Its name, or null when all are taken, as they are when the text calls a function, and when nothing has to be kept.</returns>
    private static string? Free(AsmPlan plan, bool address, bool stops)
    {
        if (!Returns(plan)) return null;
        // The result's register is set before the way back is needed; x17 is what the machine code around a text works with.
        return AsmPlan.Volatile(plan.System).FirstOrDefault(r => !AsmPlan.IsVector(r) && r is not ("rax" or "x0" or "x17" or "x30") && !(stops && r == "x1") && !plan.Touched.Contains(r)
            && !plan.Places.Any(p => p.Register == r || p.Source == r) && !(address && r == plan.Carrier.Source));
    }
}

/// <summary>What surrounds a text on every system of its CPU, and what the C# side has to do for that.</summary>
/// <remarks>The C# is compiled once and has to fit all of them, so what one system needs the other one gets, too, and ignores.</remarks>
internal sealed class Rooms
{
    /// <summary>One for each system.</summary>
    private readonly Dictionary<AsmSystem, Room> _rooms;

    /// <summary>The size of the local that C# passes the address of, in times of eight bytes; 0 when it passes none.</summary>
    public int Longs { get; }
    /// <summary>How many values without a meaning C# passes in front of that address, so that it comes on the stack: only for texts that leave no register for it.</summary>
    public int Fill { get; }

    /// <summary>Decides for a place in C#.</summary>
    /// <param name="site">The place.</param>
    /// <exception cref="AsmException">More values than registers.</exception>
    public Rooms(Site site)
    {
        AsmText text = site.Text;
        _rooms = site.Versions.Keys.ToDictionary(s => s, s => new Room(site, s, 0));
        if (_rooms.Values.Any(r => r.Homeless))
        {
            // Windows counts all values and has four registers for them, the others count integers and have six or eight.
            int integers = text.Operands.Count(o => !o.Vector);
            Fill = Math.Max(0, text.X64 ? Math.Max(4 - text.Operands.Count, 6 - integers) : 8 - integers);
            _rooms = site.Versions.Keys.ToDictionary(s => s, s => new Room(site, s, Fill));
        }
        Longs = _rooms.Values.Max(r => r.Longs);
    }

    /// <summary>The register in which one more value arrives behind all others.</summary>
    /// <param name="system">The system.</param><param name="text">The text.</param>
    /// <param name="bare">Whether the call goes without the address of a local, see <see cref="Site.Bare"/>.</param>
    /// <returns>The CPU's own number of the register: 0 to 3 for rax, rcx, rdx and rbx, 6 and 7 for rsi and rdi, then r8 and up; on ARM64 the number in its name. -1 when it comes on the stack.</returns>
    public int Last(AsmSystem system, AsmText text, bool bare)
    {
        int others = bare ? 0 : Fill + (Longs > 0 ? 1 : 0), integers = text.Operands.Count(o => !o.Vector) + others, all = text.Operands.Count + others;
        // Windows counts all values together, the others count integers.
        return system switch { AsmSystem.Windows => all < 4 ? new[] { 1, 2, 8, 9 }[all] : -1, AsmSystem.SystemV => integers < 6 ? new[] { 7, 6, 2, 1, 8, 9 }[integers] : -1, _ => integers < 8 ? integers : -1 };
    }

    /// <summary>What surrounds the text on one system.</summary>
    /// <param name="system">One of the place's systems.</param>
    /// <returns>The room.</returns>
    /// <exception cref="KeyNotFoundException">The place is not for that system.</exception>
    public Room this[AsmSystem system] => _rooms[system];
}
