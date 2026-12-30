namespace AsmFoundation.Sdk.InlineAssembly.Build;

/// <summary>Writes the machine code around a text: values in, results out, and the way back to C# for the times when it is called.</summary>
/// <remarks>
/// While the text runs, the stack pointer is the C# function's own: nothing lies between the text and C#'s stack. The call's
/// return address is taken off first and put back last, as the same pair of call and ret that the CPU expects, and waits
/// where <see cref="Room"/> says. The rest is added only where the text asks for it: a move for a value whose register the
/// text uses itself, a way back for changed variables.
/// <para>
/// Between the marks $in and $out stands everything that is the text's own. That part alone goes into the middle of .NET's code:
/// there is no return address then.
/// </para>
/// </remarks>
internal static class Frames
{
    /// <summary>x64: the ret of a subroutine inside a text, with a prefix that means nothing to the CPU.</summary>
    /// <remarks>
    /// .NET may stop a thread at any instruction in the middle of its code and then looks for the way out of the method. Windows does that for
    /// it, and .NET's own code for Linux does the same: when the next instruction is a ret, or pops and then a ret, the thread must be at the very
    /// end of the method, and the way out is at the stack pointer. In a subroutine of a text that is wrong, and a garbage collection at
    /// this moment ended the process. 40 C3 is the same instruction, and none of them knows it.
    /// </remarks>
    public const string Back = "%macro asm$back 0-1\n%if %0 = 0\ndb 0x40, 0xC3\n%else\ndb 0x40, 0xC2\ndw %1\n%endif\n%endmacro\n";

    /// <summary>The function for x64.</summary>
    /// <param name="code">Receives it, as NASM's source.</param>
    /// <param name="site">The place in C#.</param>
    /// <param name="system">Windows or System V.</param>
    /// <exception cref="AsmException">More values than registers.</exception>
    public static void X64(Listing code, Site site, AsmSystem system)
    {
        AsmText text = site.Versions[system].Text!;
        Room room = site.Rooms[system];
        AsmPlan plan = room.Plan;
        string name = "asm$" + site.Index, end = name + "$end";
        code.Add($"align 16, int3\n{name}:\n");

        // Where the kept memory is: at the stack pointer, or at an address that has come as the last argument.
        string at = "rsp";
        if (room.Keep == Keep.Local)
        {
            // rax brings nothing in, in no calling convention.
            at = plan.Carrier.Source ?? "rax";
            if (plan.Carrier.Source is null) code.Add($"mov rax, [rsp + {plan.Carrier.Offset}]\n");
        }
        // The return address comes off. From here on the stack pointer is the C# function's, and 8 more than when the arguments were counted.
        code.Add(room.Way is not null ? $"pop {room.Way}\n" : room.Keep == Keep.Below ? "add rsp, 8\n" : $"pop qword [{at} + {room.WayAt}]\n");
        // The address is the function's own business, unless changed values go there. No value waits in the register that it gets.
        AsmPlace[] moved = [.. plan.Places.Where(p => p.Register != p.Source)];
        code.Add(string.Concat(AsmPlan.Order(moved.Where(p => p.Operand is null && !text.ThroughMemory)).Select(Move)));
        code.Add($"{name}$in:\n");
        code.Add(string.Concat(AsmPlan.Order(moved.Where(p => p.Operand is not null || text.ThroughMemory)).Select(Move)));

        // A ret that the reader could not see, because a macro gets it as an argument, must not take C#'s stack for a return address either.
        // In a text with subroutines their own ones are left, and get a form that .NET does not take for the end of the method, see Back.
        string[] returns = ["ret", "retn", "retq", "retnq"];
        foreach (string word in returns) code.Add($"%idefine {word} {(text.Stack.Mixed ? "asm$back" : "jmp " + end)}\n");
        code.Add(text, text.Render(plan, "$_" + site.Index, end));
        code.Add(string.Concat(text.Forget().Select(l => l + "\n")));
        foreach (string word in returns) code.Add($"%undef {word}\n");

        // After a ret the changes matter only when somebody outside of the method waits for them.
        bool always = text.Flow != AsmFlow.Either || text.Back.Any(text.Outlives);
        if (text.ThroughMemory && !always) Results();
        if (text.Flow == AsmFlow.Either) code.Add($"mov qword [{room.Address} + {8 * text.Back.Count}], 1\n");
        code.Add($"{end}:\n");
        if (text.ThroughMemory && always) Results();
        else if (!text.ThroughMemory && text.Flow == AsmFlow.GoesOn && text.Back is [AsmOperand one])
            code.Add(!one.Vector ? $"mov rax, {plan.Name(one, 8)}\n" : !site.Held ? $"movaps xmm0, {plan.Name(one, 8)}\n" : $"{(one.Size == 8 ? "movq rax" : "movd eax")}, {plan.Name(one, 8)}\n");
        code.Add($"{name}$out:\n");

        if (room.Keep == Keep.Local)
        {
            at = room.Address ?? "r11";
            // The address has waited on the stack because the text left it no register. Now all are free but the result's.
            if (room.Address is null) code.Add($"mov r11, [rsp + {plan.Carrier.Offset - 8}]\n");
        }
        code.Add(room.Way is not null ? $"push {room.Way}\n" : room.Keep == Keep.Below ? "sub rsp, 8\n" : $"push qword [{at} + {room.WayAt}]\n");
        code.Add("ret\n");

        // The stack pointer is C#'s own by now, 8 more than when the arguments were counted.
        static string Move((AsmPlace Place, string? Source, bool Swap) step) => (step.Source, step.Place.Operand?.Vector == true) switch
        {
            (null, false) => $"mov {step.Place.Register}, [rsp + {step.Place.Offset - 8}]\n",
            (null, true) => $"{(step.Place.Operand!.Size == 8 ? "movsd" : "movss")} {step.Place.Register}, [rsp + {step.Place.Offset - 8}]\n",
            (_, false) => $"{(step.Swap ? "xchg" : "mov")} {step.Place.Register}, {step.Source}\n",
            // Two vector registers change places without a third one: there may be none left.
            (_, true) => step.Swap ? $"xorps {step.Place.Register}, {step.Source}\nxorps {step.Source}, {step.Place.Register}\nxorps {step.Place.Register}, {step.Source}\n" : $"movaps {step.Place.Register}, {step.Source}\n",
        };

        void Results()
        {
            foreach ((AsmOperand operand, int i) in text.Back.Select((o, i) => (o, i)))
                code.Add($"{(operand.Vector ? operand.Size == 8 ? "movsd" : "movss" : "mov")} [{room.Address} + {8 * i}], {plan.Name(operand, 8)}\n");
        }
    }

    /// <summary>The function for ARM64.</summary>
    /// <remarks>Its call leaves the stack alone and the return address in x30, so there is nothing to take off, and x30 waits elsewhere only when the text overwrites it.</remarks>
    /// <param name="code">Receives it, as GNU source.</param>
    /// <param name="site">The place in C#.</param>
    /// <exception cref="AsmException">More values than registers.</exception>
    public static void Arm64(Listing code, Site site)
    {
        AsmText text = site.Text;
        Room room = site.Rooms[AsmSystem.Arm64];
        AsmPlan plan = room.Plan;
        string name = "asm$" + site.Index, end = name + "$end", kind = Blocks.Result(site);
        // The second half of a result has a register of its own. Without a result the answer is the result.
        string status = kind == "void" ? "x0" : kind == "long" ? "x1" : AsmPlan.Part("v1", kind == "double" ? 8 : 4);
        // The local's address may be in there, and behind the text the way back is read from it.
        bool crowded = text.CanStop && room.WayAt is not null && room.Address == status;
        code.Add($".p2align 4\n{name}:\n");

        // x17 is nobody's: no value ever comes or lives there.
        string at = plan.Carrier.Source ?? "x17";
        if (room.Keep == Keep.Local && plan.Carrier.Source is null) code.Add($"ldr x17, [sp, #{plan.Carrier.Offset}]\n");
        if (room.Way is not null) code.Add($"mov {room.Way}, x30\n");
        if (room.WayAt is int away) code.Add($"str x30, [{at}, #{away}]\n");
        // The address is the function's own business, unless changed values go there. No value waits in the register that it gets.
        AsmPlace[] moved = [.. plan.Places.Where(p => p.Register != p.Source)];
        code.Add(string.Concat(AsmPlan.Order(moved.Where(p => p.Operand is null && !text.ThroughMemory)).Select(Move)));
        code.Add($"{name}$in:\n");
        code.Add(string.Concat(AsmPlan.Order(moved.Where(p => p.Operand is not null || text.ThroughMemory)).Select(Move)));

        // A ret that the reader could not see, because a macro gets it as an argument, must not leave without the lines below.
        if (!text.Stack.Mixed) code.Add($".macro ret to\n.ifnb \\to\n.endif\nb {end}\n.endm\n");
        code.Add(text, text.Render(plan, "$_" + site.Index, end, why => [.. Status(why), $"b {name}$out"]));
        // A text may end with data of any length.
        code.Add(".p2align 2\n" + string.Concat(text.Forget().Select(l => l + "\n")));
        if (!text.Stack.Mixed) code.Add(".purgem ret\n");

        // After a ret the changes matter only when somebody outside of the method waits for them.
        bool always = text.Flow != AsmFlow.Either || text.Back.Any(text.Outlives);
        if (text.ThroughMemory && !always) Results();
        if (text.Flow == AsmFlow.Either) code.Add($"mov x17, #1\nstr x17, [{room.Address}, #{8 * text.Back.Count}]\n");
        code.Add($"{end}:\n");
        if (text.ThroughMemory && always) Results();
        else if (!text.ThroughMemory && text.Flow == AsmFlow.GoesOn && text.Back is [AsmOperand one])
            code.Add(one.Vector ? $"fmov {AsmPlan.Part(site.Held ? "x0" : "v0", one.Size)}, {plan.Name(one, one.Size)}\n" : $"mov x0, {plan.Name(one, 8)}\n");
        if (text.CanStop) code.Add(string.Concat(Status(0).Select(l => l + "\n")));
        code.Add($"{name}$out:\n");

        at = room.Address is null || crowded ? "x17" : room.Address;
        // The address has waited on the stack because the text left it no register.
        if (room.Keep == Keep.Local && room.Address is null) code.Add($"ldr x17, [sp, #{plan.Carrier.Offset}]\n");
        if (room.Way is not null) code.Add($"mov x30, {room.Way}\n");
        if (room.WayAt is int back) code.Add($"ldr x30, [{at}, #{back}]\n");
        code.Add("ret\n");

        // What a text that can stop says at each of its ends: 0, or the exception that C# shall throw.
        IEnumerable<string> Status(int why)
        {
            if (crowded) yield return $"mov x17, {status}";
            yield return status[0] == 'x' ? $"mov {status}, #{why}" : why == 0 ? "movi d1, #0" : $"fmov {status}, #{why}.0";
        }

        static string Move((AsmPlace Place, string? Source, bool Swap) step)
        {
            bool vector = step.Place.Operand?.Vector == true;
            int bytes = vector ? step.Place.Operand!.Size : 8;
            string home = AsmPlan.Part(step.Place.Register!, bytes);
            if (step.Source is null) return $"ldr {home}, [sp, #{step.Place.Offset}]\n";
            if (!step.Swap) return $"{(vector ? "fmov" : "mov")} {home}, {AsmPlan.Part(step.Source, bytes)}\n";
            // Two vector registers change places without a third one: there may be none left. For the others there is x17, which no value ever has.
            string a = step.Place.Register + ".16b", b = step.Source + ".16b";
            return vector ? $"eor {a}, {a}, {b}\neor {b}, {b}, {a}\neor {a}, {a}, {b}\n" : $"mov x17, {home}\nmov {home}, {step.Source}\nmov {step.Source}, x17\n";
        }

        void Results()
        {
            foreach ((AsmOperand operand, int i) in text.Back.Select((o, i) => (o, i))) code.Add($"str {plan.Name(operand, operand.Vector ? operand.Size : 8)}, [{room.Address}, #{8 * i}]\n");
        }
    }
}
