using AsmFoundation.Sdk.InlineAssembly.Build;

namespace AsmSdk.InlineAssembly.Tests;

/// <summary>The registers that C#'s values get, and the moves that bring them there.</summary>
public sealed class GivenAPlan
{
    /// <summary>
    /// Texts with their values, the registers that those get, and the moves in front of the text's first line. The first three signs of a system are enough: Win, Sys, Arm.
    /// The registers of a, b and c are given in this order.
    /// </summary>
    private static readonly (string Name, string System, string Signature, string Text, string Registers, string Moves)[] s_cases =
    [
        ("nothing in the way", "Windows", "void M(long a, long b, long* c)", "add a, b; mov [c], a", "rcx rdx r8", ""),
        ("a register that the text wants for itself", "Windows", "void M(long a, long b, long* c)", "mov rcx, 5; add a, rcx; mov [c], a", "r11 rdx", "mov r11, rcx"),
        ("a value from the stack", "Windows", "void M(long a, long b, long c, long d, long e)", "add a, b; add a, c; add a, d; add a, e", "rcx rdx r8 r9 r11", "mov r11, [rsp + 32]"),
        ("two that want each other's register: Windows", "Windows", "void M(long a, long b, long* c)", $"mov rax, 1; mov r9, 2; mov r10, 3; mov r11, 4; {Ring("rcx", "rdx")}; add rax, r9; add rax, r10; add rax, r11; mov [c + 8], rax", "rdx rcx r8", "xchg rdx, rcx"),
        ("two that want each other's register: Linux", "SystemV", "void M(long a, long b, long* c)", $"mov rax, 1; mov rcx, 1; mov r8, 1; mov r9, 2; mov r10, 3; mov r11, 4; {Ring("rdi", "rsi")}; add rax, rcx; add rax, r8; add rax, r9; add rax, r10; add rax, r11; mov [c + 8], rax", "rsi rdi rdx", "xchg rsi, rdi"),
        ("the same with floating point", "Windows", "void M(double a, double b, long* c)", "pcmpeqd xmm2, xmm2; pcmpeqd xmm3, xmm3; pcmpeqd xmm4, xmm4; pcmpeqd xmm5, xmm5; cmp dword [c], 0; je .second; movsd xmm0, [c]; addsd xmm0, a; movsd [c], xmm0; jmp .done; "
            + ".second: movsd xmm1, [c]; addsd xmm1, b; movsd [c], xmm1; .done: addpd xmm2, xmm3; addpd xmm2, xmm4; addpd xmm2, xmm5; movupd [c + 16], xmm2", "xmm1 xmm0 r8", "xorps xmm1, xmm0; xorps xmm0, xmm1; xorps xmm1, xmm0"),
        ("ARM64 has a register for it that nobody else uses", "Arm64", "void M(long a, long b, long* c)", $"{string.Join("; ", Enumerable.Range(3, 13).Select(i => $"mov x{i}, #1"))}; ldr w3, [c]; cbz w3, second; mov x0, #7; add x0, x0, a; str x0, [c]; b done; second: mov x1, #8; add x1, x1, b; str x1, [c]; done: "
            + $"{string.Join("; ", Enumerable.Range(4, 12).Select(i => $"add x3, x3, x{i}"))}; str x3, [c, #8]", "x1 x0 x2", "mov x17, x1; mov x1, x0; mov x0, x17"),
    ];

    /// <summary>One way of a text needs a while it uses the first register for itself, the other way needs b while it uses the second one.</summary>
    /// <param name="first">Where a comes in.</param><param name="second">Where b comes in.</param><returns>The lines for x64.</returns>
    private static string Ring(string first, string second) => $"cmp dword [c], 0; je .second; mov {first}, 7; add {first}, a; mov [c], {first}; jmp .done; .second: mov {second}, 8; add {second}, b; mov [c], {second}; .done:";

    /// <summary>The names of the cases.</summary>
    public static TheoryData<string> Names => [.. s_cases.Select(c => c.Name)];

    /// <summary>The values get the expected registers, by the expected moves.</summary>
    /// <param name="name">The case.</param>
    [Theory]
    [MemberData(nameof(Names))]
    public void It_finds_a_register_for_every_value(string name)
    {
        (_, string system, string signature, string text, string registers, string moves) = s_cases.Single(c => c.Name == name);
        AsmSystem on = Enum.Parse<AsmSystem>(system);
        string word = on switch { AsmSystem.Windows => "win_x64", AsmSystem.SystemV => "unix_x64", _ => "arm64" };
        AsmText read = Harness.Text(Harness.Valid(AnalyzerCases.Method(signature, $"asm.{word} = \"\"\"\n{string.Join('\n', text.Split("; "))}\n\"\"\"; if (asm.skipped) return;")));
        var site = new Site(0, [AsmVersion.For(read, on)], "Test.cs", 1);
        Assert.Equal(registers, string.Join(' ', site.Rooms[on].Plan.Places.Where(p => p.Operand is not null).Select(p => p.Register)));
        var listing = new Listing();
        if (on == AsmSystem.Arm64) Frames.Arm64(listing, site);
        else Frames.X64(listing, site, on);
        string[] lines = [.. listing.ToString().Split('\n').SkipWhile(l => l != "asm$0$in:").Skip(1).TakeWhile(l => !l.StartsWith("%idefine", StringComparison.Ordinal) && !l.StartsWith(".macro", StringComparison.Ordinal))];
        Assert.Equal(moves, string.Join("; ", lines));
    }

    /// <summary>Whatever has to move where: when all steps are done, each value is where it belongs. Tried with every kind of chain and ring that a few thousand random ones have.</summary>
    [Fact]
    public void Its_moves_destroy_nothing()
    {
        var random = new Random(1);
        for (int round = 0; round < 20_000; round++)
        {
            string[] registers = [.. Enumerable.Range(0, 2 + random.Next(9)).Select(i => $"r{i}")], from = [.. registers], to = [.. registers];
            random.Shuffle(from);
            random.Shuffle(to);
            int count = random.Next(registers.Length + 1);
            // Some come on the stack, and some are where they belong and must stay there.
            AsmPlace[] places = [.. Enumerable.Range(0, count).Select(i => new AsmPlace(null, random.Next(4) == 0 ? null : from[i], 8 * i, to[i]))];
            Dictionary<string, int> now = places.Select((p, i) => (p.Source, i)).Where(p => p.Source is not null).ToDictionary(p => p.Source!, p => p.i);
            foreach ((AsmPlace place, string? source, bool swap) in AsmPlan.Order(places.Where(p => p.Source != p.Register)))
            {
                int waiting = now.GetValueOrDefault(place.Register!, -1), value = source is null ? place.Offset / 8 : now[source];
                now[place.Register!] = value;
                if (swap) now[source!] = waiting;
            }
            Assert.All(places, (place, i) => Assert.Equal(i, now[place.Register!]));
        }
    }
}
