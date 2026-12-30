#:package AsmFoundation.Sdk.InlineAssembly@0.5.0
#:property Optimize=true

// carry.cs - adds numbers of a hundred thousand digits, with a loop of six instructions between two lines of C#.
//
//   dotnet run carry.cs                 the 500,000th Fibonacci number, made in four ways
//   dotnet run carry.cs -- 1000000      another one
//
// Every Fibonacci number is the sum of the two before it, so the 500,000th takes half a million additions. The
// numbers are arrays of 64-bit parts. What does not fit into one part is carried into the next, and a CPU has a
// flag for that. C# does not, so it has to find out each time whether there was something to carry.
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;     // for the bars
int which = args.Length > 0 ? int.Parse(args[0], NumberStyles.AllowThousands) : 500_000;
if (which < 1)
{
    Console.Error.WriteLine("carry: the first Fibonacci number is number 1");
    return 1;
}

// Each way twice, and the faster run counts: the first one also waits for .NET to optimize the method.
(string Name, Func<int, BigInteger> Make)[] ways = [("assembly", With(Assembly)), ("C#, UInt128", With(Wide)), ("C#, ulong", With(Narrow)), ("BigInteger", Large)];
(string Name, BigInteger Number, double Seconds)[] results = [.. ways.Select(way => new[] { Run(way.Name, way.Make, which), Run(way.Name, way.Make, which) }.MinBy(run => run.Seconds))];
if (results.Any(result => result.Number != results[0].Number))
{
    Console.Error.WriteLine("carry: the four ways do not agree");
    return 1;
}

string digits = results[0].Number.ToString();
Console.WriteLine($"Fibonacci number {which:N0} has {digits.Length:N0} digits:");
Console.WriteLine($"{(digits.Length > 50 ? $"{digits[..22]} ... {digits[^22..]}" : digits)}\n");
double slowest = results.Max(result => result.Seconds);
foreach ((string name, _, double seconds) in results)
{
    // Green for the assembly and yellow for the others, unless the output goes to a file.
    string line = $"{name,-12} {seconds,6:0.00} s  ", bar = new('█', Math.Max(1, (int)(seconds / slowest * 30)));
    Console.WriteLine(Console.IsOutputRedirected ? line + bar : name == "assembly" ? $"\e[92m{line}{bar}\e[0m" : $"{line}\e[33m{bar}\e[0m");
}

Console.WriteLine($"\nthe assembly: {asm.running}");
return 0;

// The text is one for every CPU. lea and dec do not touch the carry flag, so it lives from one turn of the loop to the next.
static unsafe ulong Assembly(ulong[] left, ulong[] right, int parts)
{
    ulong carry = 0;
    nint count = parts;
    fixed (ulong* sum = left, other = right)
    {
        ulong* to = sum, from = other;
        asm = """
                    clc                             ; nothing to carry yet
            .next:  mov     rax, [from]
                    adc     [to], rax               ; to += from, with the carry of the part before
                    lea     from, [from + 8]
                    lea     to, [to + 8]
                    dec     count
                    jnz     .next
                    adc     carry, 0                ; what is left behind the last part
            """;
    }

    return carry;
}

// Numbers of 128 bits have room for the carry. .NET makes good code of this.
static unsafe ulong Wide(ulong[] left, ulong[] right, int parts)
{
    UInt128 carry = 0;
    fixed (ulong* sum = left, other = right)
    {
        for (nint i = 0; i < parts; i++)
        {
            carry += (UInt128)sum[i] + other[i];
            sum[i] = (ulong)carry;
            carry >>= 64;
        }
    }

    return (ulong)carry;
}

// The usual way: a sum that is smaller than one of its parts has lost a carry.
static unsafe ulong Narrow(ulong[] left, ulong[] right, int parts)
{
    ulong carry = 0;
    fixed (ulong* sum = left, other = right)
    {
        for (nint i = 0; i < parts; i++)
        {
            ulong part = sum[i] + carry;
            carry = part < carry ? 1ul : 0;
            part += other[i];
            carry += part < other[i] ? 1ul : 0;
            sum[i] = part;
        }
    }

    return carry;
}

// .NET's own type for large numbers, which makes a new one for each sum.
static BigInteger Large(int which)
{
    BigInteger last = 0, next = 1;
    for (int i = 0; i < which; i++) (last, next) = (next, last + next);
    return last;
}

// The same with two arrays and one of the three functions above, which add the second to the first and give back what is left to carry.
static Func<int, BigInteger> With(Func<ulong[], ulong[], int, ulong> add) => which =>
{
    // A Fibonacci number has 0.6942 bits more than the one before.
    ulong[] last = new ulong[(int)(which * 0.69424 / 64) + 2], next = new ulong[last.Length];
    next[0] = 1;
    int parts = 1;
    for (int i = 0; i < which; i++)
    {
        ulong carry = add(last, next, parts);
        if (carry != 0) last[parts++] = carry;
        (last, next) = (next, last);
    }

    return new BigInteger(MemoryMarshal.AsBytes(last.AsSpan(0, parts)), isUnsigned: true);
};

// Runs one way and looks at the clock.
static (string Name, BigInteger Number, double Seconds) Run(string name, Func<int, BigInteger> make, int which)
{
    var clock = Stopwatch.StartNew();
    BigInteger number = make(which);
    return (name, number, clock.Elapsed.TotalSeconds);
}
