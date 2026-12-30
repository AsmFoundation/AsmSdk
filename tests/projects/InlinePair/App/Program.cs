using System;
using InlinePair;

// Prints "<sum> <saturated sum> <tripled> | <what the library runs> | <what the program runs>". The texts of both stand beside each other in one loop, so that
// the JIT compiles code with places of both assemblies in it.
int total = 0;
uint edge = 0;
for (int i = 0; i < 200_000; i++)
{
    asm = "add total, i";
    total -= Sums.Tripled(i) / 3;
    edge = Sums.Saturated(uint.MaxValue - 5, (uint)i);
    if (Sums.Saturated((uint)i, 1) != i + 1) throw new InvalidOperationException($"{i}");
}
Console.WriteLine($"{total} {edge} {Sums.Tripled(14)} | {Sums.Running()} | {asm.running}");
