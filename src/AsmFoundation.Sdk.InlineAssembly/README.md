# Assembly inside C#

```csharp
static UInt128 Sum(ReadOnlySpan<ulong> numbers)
{
    ulong low = 0, high = 0;
    foreach (ulong n in numbers) asm = "add low, n; adc high, 0";
    return new UInt128(high, low);
}
```

The text uses C#'s variables by their names, reads them and changes them. The build makes machine code of it, and that
stands in the middle of the machine code that .NET makes of the C# around it: no call, no library to load, nothing to
install where the program runs.

- **One text serves every machine.** It is x64 assembly, written as on Linux. On Windows and on ARM64 a translation of it runs,
  with the same result, or the build says what it cannot translate. A CPU or a system can have a text of its own:
  `asm.arm64 = "..."`, `asm.win_x64 = "..."`.
- **Checked while you write**, in Visual Studio, VS Code and Rider: unknown instructions and names, sizes that do not
  match, registers that nothing has set, a stack that is not put back.
- **Mistakes are exceptions.** A null pointer in a text is a `NullReferenceException`, and `catch` and `finally` work.

## Start

```sh
dotnet add package AsmFoundation.Sdk.InlineAssembly
```

Or in a program of a single file, started with `dotnet run sum.cs`:

```csharp
#:package AsmFoundation.Sdk.InlineAssembly@*
int a = 40, b = 2;
asm = "add a, b";
Console.WriteLine(a);
```

A text can also be a value, in front of C# that does the same where no text can run:

```csharp
static double Root(double x) => asm["sqrtsd xmm0, x"] ?? Math.Sqrt(x);
```

## What it takes

- To build: the .NET SDK 10 or later, on Windows or Linux with x64 or ARM64, or on a Mac with ARM64.
- The project: C# 12 or later, for `net8.0` or later. On .NET 10 and 11 the texts stand inside C#'s machine code. On .NET 8 and 9, and
  in a few kinds of published programs, they are called, with the same results.
- Your users need nothing. The package is a tool for building, like an analyzer.

## More

- [The guide](https://asmfoundation.github.io/AsmSdk/guide/inline-assembly.html): variables, values, other CPUs, calls, publishing
- [The reference](https://asmfoundation.github.io/AsmSdk/guide/inline-assembly-reference.html): registers, translated
  instructions, limits, every error code
- [Source and issues](https://github.com/AsmFoundation/AsmSdk)

For whole functions in assembly, and for libraries that C++ and Python use too, there is
[AsmFoundation.Sdk](https://www.nuget.org/packages/AsmFoundation.Sdk).

The package holds two assemblers, [NASM](https://www.nasm.us) (BSD-2-Clause) and `llvm-mc` of
[LLVM](https://llvm.org) (Apache-2.0 WITH LLVM-exception). Everything else is under Apache-2.0.
