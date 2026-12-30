using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AsmFoundation.Sdk.InlineAssembly;

/// <summary>What instructions do beyond their spelling: which operands they change, and which registers they use without naming them.</summary>
/// <remarks>
/// The x64 half agrees with a disassembler's access lists for every instruction that both know (effects/survey.py); the
/// ARM64 half follows the architecture manual. In doubt an operand counts as changed: taking back a C# value that did
/// not change costs one move, and not taking back one that did would be an error that nobody sees.
/// </remarks>
internal static class AsmEffects
{
    /// <summary>ARM64's conditions, for the older spelling of its jumps without a dot: beq, bne, blt.</summary>
    private const string Conditions = "(eq|ne|cs|hs|cc|lo|mi|pl|vs|vc|hi|ls|ge|lt|gt|le|al|nv)";
    /// <summary>x64 instructions that only read their first operand.</summary>
    private static readonly Regex s_x64Reads = new(@"^(cmp|test|bt|call|j\w+|push2?p?|i?div|v?u?com[ix]s[sdh]|v?ptest|vtestp[sd]|prefetch\w*|nop|hint_nop\w*|inv\w+|lldt|lmsw|ltr|movdir(i|64b)|ptwrite|tpause|umwait|umonitor|ver[rw]|wr[fg]sbase|incssp[dq]|enqcmds?|senduipi|out)$");
    /// <summary>ARM64 instructions that only read their first operand: compares, jumps, stores, and the atomics whose old value comes back in the second.</summary>
    private static readonly Regex s_arm64Reads = new(@"^(cmpp?|cmn|tst|f?ccmpe?|ccmn|fcmpe?|cb\w+|tbn?z|b|bc?\..+|b" + Conditions + @"|bl\w*|br\w*|ret\w*|str\w*|sttr\w*|stur\w*|st(n|t|tn|g|l|il)?p|stll?r\w*|stlur\w*|stz?2?gm?|st64b|stt?(add|clr|eor|set|[su]max|[su]min)\w*|(ldt?(add|clr|eor|set|[su]max|[su]min)|swpt?|rcws?(clr|set|swp))(a|l|al)?[bh]?|msrr?|r?prfu?m|wf[ei]t|gcs(pushm|ss1|t?str)|trcit|apas)$");
    /// <summary>x64 instructions that change their second operand, too.</summary>
    private static readonly Regex s_x64Second = new(@"^(xchg|xadd|mulx|pop2p?|cmp\w+xadd)$");
    /// <summary>ARM64 instructions that change their second operand: paired loads, and the atomics.</summary>
    private static readonly Regex s_arm64Second = new(@"^(ldn?p|ldpsw|ldtn?p|lda?xp|ldiapp|ldapp?|mrrs|casp\w*|rcws?casp\w*|(ldclr|ldset|swp|rcws?(clr|set|swp))p(a|l|al)?|(ldt?(add|clr|eor|set|[su]max|[su]min)|swpt?|rcws?(clr|set|swp))(a|l|al)?[bh]?)$");
    /// <summary>x64 instructions that leave the flags as they are, as far as they matter in front of an instruction that reads them.</summary>
    private static readonly Regex s_x64KeepsFlags = new(@"^(mov\w*|lea|push|pop|xchg|bswap|not|nop|cmov\w+|set\w+|cbw|cwde?|cdqe?|cqo|rdtscp?|prefetch\w*|(rep|lods|stos)\w*)$");
    /// <summary>x64 instructions that read the flags: add with carry, and everything with a condition.</summary>
    private static readonly Regex s_x64ReadsFlags = new(@"^(adc|sbb|adcx|adox|rc[lr]|j(?!mp|r?e?cxz)\w+|set\w+|cmov\w+|lahf|pushfq?|cmc)$");
    /// <summary>ARM64 instructions that set the flags; no others do.</summary>
    private static readonly Regex s_arm64SetsFlags = new(@"^(adds|subs|adcs|sbcs|negs|ngcs|ands|bics|cmpp?|cmn|tst|f?ccmpe?|ccmn|fcmpe?|msr|setf\d+|rmif|cfinv|subps|ldx?r\w*test)$");
    /// <summary>ARM64 instructions that read the flags.</summary>
    private static readonly Regex s_arm64ReadsFlags = new(@"^(adcs?|sbcs?|ngcs?|bc?\..+|b" + Conditions + @"|cs(el|inc|inv|neg|etm?)|c(inc|inv|neg)|f?ccmpe?|ccmn|fcsel)$");
    /// <summary>ARM64 instructions whose last operand is a condition: there lo and hi are no C# names.</summary>
    private static readonly Regex s_arm64Condition = new(@"^(cs(el|inc|inv|neg|etm?)|c(inc|inv|neg)|f?ccmpe?|ccmn|fcsel)$");

    /// <summary>Registers that x64 instructions use without naming them: what they read, and what they write.</summary>
    private static readonly Dictionary<string, (string Reads, string Writes)> s_implied = Implied();

    /// <summary>Whether an instruction changes one of its operands.</summary>
    /// <param name="x64">Which CPU.</param>
    /// <param name="instruction">Its name in lower case; empty for one that is not known.</param>
    /// <param name="operand">The operand's place, counted from 0. An address changes nothing itself and must not be asked about.</param>
    /// <param name="count">How many operands there are: with one, mul reads it; with two, NASM takes it for imul, which writes the first.</param>
    /// <returns>True when the operand may be different afterwards.</returns>
    public static bool Changes(bool x64, string instruction, int operand, int count) => operand switch
    {
        0 => instruction.Length > 0 && !(x64 ? s_x64Reads : s_arm64Reads).IsMatch(instruction) && !(x64 && count == 1 && instruction is "mul" or "imul"),
        1 => (x64 ? s_x64Second : s_arm64Second).IsMatch(instruction),
        _ => false,
    };

    /// <summary>The registers that an instruction uses without naming them.</summary>
    /// <param name="x64">Which CPU.</param>
    /// <param name="instruction">Its name in lower case.</param>
    /// <param name="count">How many operands it was given.</param>
    /// <returns>What it reads and what it writes, by 64-bit names; "*" stands for everything a called function may change.</returns>
    public static (IReadOnlyList<string> Reads, IReadOnlyList<string> Writes) Silent(bool x64, string instruction, int count)
    {
        // A called function, and the operating system, keep only what the calling convention makes them keep.
        if (Regex.IsMatch(instruction, x64 ? "^(call|syscall|sysenter|int|vmcall|vmmcall|enclu|encls)$" : "^(bl|blr\\w*|svc|hvc|smc)$")) return ([], ["*"]);
        // The same letters are a vector instruction when operands follow.
        if (count == 0 && instruction is "movsd" or "cmpsd") instruction = "movsq";
        if (!x64 || (instruction is "mul" or "imul" && count > 1) || !s_implied.TryGetValue(instruction, out (string Reads, string Writes) use)) return ([], []);
        return (use.Reads.Split([' '], StringSplitOptions.RemoveEmptyEntries), use.Writes.Split([' '], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Whether an instruction reads the flags that an earlier one left.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for conditions and for arithmetic with carry.</returns>
    public static bool ReadsFlags(bool x64, string instruction) => (x64 ? s_x64ReadsFlags : s_arm64ReadsFlags).IsMatch(instruction);

    /// <summary>Whether the flags have a meaning after an instruction.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True when it sets them, or when nobody here knows that it does not.</returns>
    public static bool SetsFlags(bool x64, string instruction) => x64 ? !s_x64KeepsFlags.IsMatch(instruction) : s_arm64SetsFlags.IsMatch(instruction);

    /// <summary>Whether the last operand of an instruction is a condition such as lo or hi.</summary>
    /// <param name="x64">Which CPU; x64 has its conditions in the instructions' names.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for ARM64's conditional instructions.</returns>
    public static bool HasCondition(bool x64, string instruction) => !x64 && s_arm64Condition.IsMatch(instruction);

    /// <summary>Whether an instruction jumps somewhere for sure, so that the line below it is not next.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for returns and unconditional jumps.</returns>
    public static bool Ends(bool x64, string instruction) => Returns(x64, instruction) || (x64 ? instruction == "jmp" : Regex.IsMatch(instruction, "^(b|br|bra[ab]z?)$"));

    /// <summary>Whether an instruction returns to the caller, which here is the C# method's own end.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for ret and its variants.</returns>
    public static bool Returns(bool x64, string instruction) => Regex.IsMatch(instruction, x64 ? "^(ret[nfq]?|iret[qd]?)$" : "^(ret(a[ab])?|eret)$");

    /// <summary>Whether an instruction can jump to an address in a register, out of the text.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for jmp and br. Jumps with a condition know only labels, and a text has only its own.</returns>
    public static bool Leaves(bool x64, string instruction) => Regex.IsMatch(instruction, x64 ? "^jmp$" : "^bra?[ab]?z?$") && instruction != "b";

    /// <summary>Whether an instruction calls what its operand names.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for call, and for bl and blr with their variants.</returns>
    public static bool Calls(bool x64, string instruction) => Regex.IsMatch(instruction, x64 ? "^call$" : @"^blr?(a[ab]z?)?$");

    /// <summary>Whether an instruction may go somewhere else than the line below.</summary>
    /// <param name="x64">Which CPU.</param><param name="instruction">Its name in lower case.</param>
    /// <returns>True for every jump, with or without a condition; false for calls, which come back.</returns>
    public static bool Jumps(bool x64, string instruction) => Regex.IsMatch(instruction, x64 ? @"^(j\w+|loop\w*)$" : @"^(b|bc?\..+|b" + Conditions + @"|br|bra[ab]z?|cb\w+|tbn?z)$");

    /// <summary>Fills the table of registers that x64 instructions use without naming them.</summary>
    /// <returns>The table by instruction.</returns>
    private static Dictionary<string, (string, string)> Implied()
    {
        var table = new Dictionary<string, (string, string)>();
        void Add(string names, string reads, string writes)
        {
            foreach (string name in names.Split(' ')) table[name] = (reads, writes);
        }
        Add("rdtsc", "", "rax rdx");
        Add("rdtscp", "", "rax rcx rdx");
        Add("rdpmc rdmsr xgetbv rdpkru rdpru", "rcx", "rax rdx");
        Add("wrmsr xsetbv wrpkru monitor monitorx mwait mwaitx", "rax rcx rdx", "");
        Add("cpuid", "rax", "rax rbx rcx rdx");
        Add("mul imul", "rax", "rax rdx");
        // The upper half has to be there before the division; forgetting it is the classic crash.
        Add("div idiv", "rax rdx", "rax rdx");
        Add("mulx", "rdx", "");
        Add("cbw cwde cdqe", "rax", "rax");
        Add("cwd cdq cqo", "rax", "rdx");
        Add("lodsb lodsw lodsd lodsq", "rsi", "rax rsi");
        Add("stosb stosw stosd stosq", "rax rdi", "rdi");
        Add("movsb movsw movsq cmpsb cmpsw cmpsq", "rsi rdi", "rsi rdi");
        Add("scasb scasw scasd scasq", "rax rdi", "rdi");
        Add("insb insw insd", "rdx rdi", "rdi");
        Add("outsb outsw outsd", "rdx rsi", "rsi");
        Add("rep repe repz repne repnz", "rcx", "rcx");
        Add("loop loope loopz loopne loopnz jcxz jecxz jrcxz", "rcx", "rcx");
        Add("cmpxchg", "rax", "rax");
        Add("cmpxchg8b cmpxchg16b", "rax rbx rcx rdx", "rax rdx");
        Add("lahf xbegin", "", "rax");
        Add("sahf", "rax", "");
        Add("xlat xlatb", "rax rbx", "rax");
        Add("enter leave leaveq leavew", "rbp", "rbp");
        // Rare, and listed all the same: what is missing here would be a variable that changes on its own.
        Add("getsec", "rax rbx rcx rdx", "rax rbx rcx rdx");
        Add("xcryptecb xcryptcbc xcryptctr xcryptcfb xcryptofb xsha1 xsha256 xstore montmul", "rax rbx rcx rdx rsi rdi", "rax rcx rdx rsi rdi");
        Add("maskmovdqu vmaskmovdqu maskmovq", "rdi", "");
        Add("tpause umwait xsave xsave64 xsavec xsavec64 xsaveopt xsaveopt64 xsaves xsaves64 xrstor xrstor64 xrstors xrstors64", "rax rdx", "");
        Add("pcmpestri vpcmpestri", "rax rdx", "rcx");
        Add("pcmpestrm vpcmpestrm", "rax rdx", "xmm0");
        Add("pcmpistri vpcmpistri", "", "rcx");
        Add("pcmpistrm vpcmpistrm", "", "xmm0");
        Add("blendvpd blendvps pblendvb sha256rnds2", "xmm0", "");
        Add("vzeroall", "", string.Join(" ", Enumerable.Range(0, 16).Select(i => "xmm" + i)));
        return table;
    }
}
