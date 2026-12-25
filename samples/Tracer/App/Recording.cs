using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Iced.Intel;

namespace Samples.Tracing;

/// <summary>A place that holds one 32-bit number: a slot of the watched memory, or a lane of an xmm register.</summary>
/// <param name="Register">The xmm register's number, or -1 for memory.</param>
/// <param name="Lane">The lane, 0 to 3, or the memory slot.</param>
public readonly record struct Place(int Register, int Lane)
{
    /// <summary>The place's name as a person writes it.</summary>
    /// <returns><c>xmm3 lane 2</c>, or <c>memory slot 5</c>.</returns>
    public override string ToString() => Register < 0 ? $"memory slot {Lane}" : $"xmm{Register} lane {Lane}";
}

/// <summary>Everything one call of an assembly function did, instruction by instruction.</summary>
/// <remarks>
/// The recorded function really runs, on this CPU, and really writes to <c>memory</c>. Only the low 128 bits of a
/// vector register are kept, so an AVX function's upper halves are not seen.
/// </remarks>
public sealed unsafe class Recording
{
    private readonly Tracer.TraceStep[] _steps;
    private readonly Instruction[] _instructions;
    private readonly InstructionInfoFactory _info = new();
    private readonly ulong _function, _memory;
    private readonly int _slots;

    /// <summary>How many instructions ran. The state after the last one is <c>Value(Length, ...)</c>.</summary>
    public int Length { get; }

    /// <summary>How long the recorded call took, in milliseconds: a few microseconds an instruction.</summary>
    public double Milliseconds { get; }

    /// <summary>.NET prepares an import at its first call; done here, the preparation does not count as recording.</summary>
    static Recording() => Marshal.Prelink(typeof(Tracer.Tracer).GetMethod(nameof(Tracer.Tracer.TraceCall), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!);

    /// <summary>Calls <paramref name="function"/> with a pointer to <paramref name="memory"/> and records it.</summary>
    /// <param name="function">The function's address, from <see cref="NativeLibrary.GetExport"/>.</param>
    /// <param name="memory">Its only argument, up to 32 numbers. The function changes them.</param>
    /// <param name="most">The room for records, 528 bytes each.</param>
    /// <exception cref="InvalidOperationException">The function ran more than <paramref name="most"/> instructions.</exception>
    public Recording(nint function, int[] memory, int most = 100_000)
    {
        _function = (ulong)function;
        _slots = memory.Length;
        var steps = new Tracer.TraceStep[most];
        long count;
        fixed (int* m = memory)
        fixed (Tracer.TraceStep* s = steps)
        {
            ulong* arguments = stackalloc ulong[6];
            arguments[0] = _memory = (ulong)m;
            long started = Stopwatch.GetTimestamp();
            count = Tracer.Tracer.TraceCall((void*)function, arguments, m, (nuint)memory.Length * 4, s, most);
            Milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        if (count > most) throw new InvalidOperationException($"the function ran {count:N0} instructions; there was room for {most:N0}");
        _steps = steps[..(int)count];
        Length = (int)count - 1;                            // the last record is the state it returned with
        _instructions = new Instruction[Length];
        for (int i = 0; i < Length; i++)
        {
            var decoder = Decoder.Create(64, new ByteArrayCodeReader(new ReadOnlySpan<byte>((void*)_steps[i].Rip, 15).ToArray()));
            decoder.IP = _steps[i].Rip;
            decoder.Decode(out _instructions[i]);
        }
    }

    /// <summary>The number in a place just before instruction <paramref name="step"/> ran.</summary>
    /// <param name="step">0 to <see cref="Length"/>; the last one is the state after the return.</param>
    /// <param name="place">Where to look.</param>
    /// <returns>The 32 bits there.</returns>
    public int Value(int step, Place place)
    {
        fixed (Tracer.TraceStep* s = &_steps[step])
            return place.Register < 0 ? ((int*)s->Memory)[place.Lane] : ((int*)s->Xmm)[place.Register * 4 + place.Lane];
    }

    /// <summary>How far into the function an instruction lies.</summary>
    /// <param name="step">The instruction.</param>
    /// <returns>Its offset in bytes.</returns>
    public int Offset(int step) => (int)(_steps[step].Rip - _function);

    /// <summary>An instruction as NASM would write it.</summary>
    /// <param name="step">The instruction.</param>
    /// <returns>Its text, as in <c>punpckldq xmm0, xmm1</c>.</returns>
    public string Text(int step)
    {
        var output = new StringOutput();
        new NasmFormatter { Options = { SpaceAfterOperandSeparator = true } }.Format(_instructions[step], output);
        return output.ToString();
    }

    /// <summary>Every place a number can be in: the watched memory, then the sixteen xmm registers.</summary>
    /// <returns>The places, memory first.</returns>
    public IEnumerable<Place> Places()
    {
        for (int slot = 0; slot < _slots; slot++) yield return new Place(-1, slot);
        for (int lane = 0; lane < 64; lane++) yield return new Place(lane / 4, lane % 4);
    }

    /// <summary>The places an instruction read, or the ones it wrote: registers, and the watched memory it touched.</summary>
    /// <param name="step">The instruction.</param>
    /// <param name="written"><see langword="true"/> for what it wrote, <see langword="false"/> for what it read.</param>
    /// <returns>Whole registers and whole rows of memory, in the order the operands name them.</returns>
    public IEnumerable<Place> Touched(int step, bool written)
    {
        // An address is worked out from the registers as they were when the instruction ran.
        ulong Register(Register register, int element, int size)
        {
            var full = register.GetFullRegister();
            fixed (Tracer.TraceStep* s = &_steps[step]) return full.IsGPR64() ? s->Gpr[full - Iced.Intel.Register.RAX] : 0;
        }

        bool Wanted(OpAccess access) => written ? access is OpAccess.Write or OpAccess.ReadWrite : access is OpAccess.Read or OpAccess.ReadWrite;

        ref readonly var info = ref _info.GetInfo(_instructions[step]);
        var places = new List<Place>();
        foreach (var used in info.GetUsedMemory())
        {
            if (!Wanted(used.Access)) continue;
            long slot = (long)(used.GetVirtualAddress(0, Register) - _memory) / 4;
            for (int i = 0; i < used.MemorySize.GetSize() / 4; i++)
                if (slot + i >= 0 && slot + i < _slots) places.Add(new Place(-1, (int)slot + i));
        }

        foreach (var used in info.GetUsedRegisters())
        {
            if (!used.Register.IsVectorRegister() || !Wanted(used.Access)) continue;
            for (int lane = 0; lane < 4; lane++) places.Add(new Place(used.Register.GetNumber(), lane));
        }

        return places;
    }
}
