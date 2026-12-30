# Assembly inside C#

> [!NOTE]
> Not released yet: the package comes with the next release.

The package `AsmFoundation.Sdk.InlineAssembly` lets you write assembly between two lines of C#:

```csharp
static UInt128 Sum(ReadOnlySpan<ulong> numbers)
{
    ulong low = 0, high = 0;
    foreach (ulong n in numbers) asm = "add low, n; adc high, 0";
    return new UInt128(high, low);
}
```

The text uses C#'s variables by their names, reads them and changes them. The build makes machine code of
it, and that stands in the middle of the machine code that .NET makes of the C# around it. There is no
call, no library to load, and nothing to install where the program runs.

**One text serves every machine.** It is x64 assembly in NASM's syntax, written as on Linux. On Windows and
on ARM64 a translation of it runs, which the build has made and which gives the same result. Where there is
no such translation, the build says so ([more](#one-text-for-every-machine)).

Use it for what C# has no word for: the carry of the line above, two numbers shifted as one, a few lines that
must not become a branch. For a single instruction look at C# first, which has `BitOperations`,
`Math.BigMul` and `Vector128`. For whole functions, and for all that C++ or Python shall call too, there are
[assembly projects](projects.md).

## Getting started

```sh
dotnet add package AsmFoundation.Sdk.InlineAssembly
```

Every file of the project then has the word `asm`. A program in a single file needs one line for the
package:

```csharp
#:package AsmFoundation.Sdk.InlineAssembly@*
int a = 40, b = 2;
asm = "add a, b";
Console.WriteLine(a);
```

`dotnet run sum.cs` prints 42. It takes about a second each time, also when nothing has changed.

| What it takes | |
|---|---|
| To build | The .NET SDK 10 or later, on Windows or Linux with x64 or ARM64, or on a Mac with ARM64. [Elsewhere](inline-assembly-reference.md#properties) with your own NASM and llvm-mc |
| The project | C# 12 or later, for `net8.0` or later. A library may have `netstandard2.0` beside that ([below](#in-a-library)) |
| To run | Nothing. The assembly holds the machine code for x64 and ARM64, so one build runs everywhere |

## Variables

A name in the text is the local variable or the parameter with that name. .NET keeps it in a register, and
the text gets that register. So you never load a variable, and you never write one back:

```csharp
static int Middle(int a, int b)
{
    asm = "add a, b; shr a, 1";
    return a;
}
```

**The size is the variable's own.** An `int` has 32 bits in the text, as `eax` has, and a `byte` has 8, as
`al` has. Two different sizes in one instruction are an error, as they are in assembly. `movzx` and
`movsxd` make a small number wide:

```csharp
static long Add(long sum, int small)
{
    asm = "movsxd rax, small; add sum, rax";
    return sum;
}
```

| In C# | In the text |
|---|---|
| `long`, `ulong`, `nint`, `nuint`, a pointer | 64 bits, like `rax` |
| `int`, `uint` | 32 bits, like `eax` |
| `short`, `ushort`, `char` | 16 bits, like `ax` |
| `byte`, `sbyte`, `bool` | 8 bits, like `al` |
| `double`, `float` | the lowest part of an `xmm` register |
| an `enum` | the number that it is |

**Memory needs a pointer.** Strings, arrays, structs and vectors do not fit into a register, so the text gets
their address:

```csharp
static unsafe int Largest(int[] numbers)
{
    int found = int.MinValue;
    fixed (int* p = numbers)
        for (nint i = 0; i < numbers.Length; i++)
            asm = "cmp [p + i*4], found; cmovg found, [p + i*4]";
    return found;
}
```

An index in brackets is `nint` here, because an address has 64 bits. After an `int` that the text itself has
changed, the upper half of the register is whatever the instruction has left there (`ASM0213`).

**Fields and expressions go into holes.** In a text with `$` in front, whatever stands in braces is C#:

```csharp
class Bits
{
    private long _ones;

    public void Count(ulong[] words, int i) => asm = $"popcnt rax, {words[i]}; add {_ones}, rax";
}
```

In such a text the variables stand in braces, too: a name without them is marked (`ASM0202`). A variable or a field in
braces can be changed. Any other expression is a value that the text can only read.

**The text may use other registers for itself:** `rax`, `rcx`, `rdx`, `rsi`, `rdi`, `r8` to `r11`, and all of `xmm0` to
`xmm15`. .NET keeps C#'s values out of them. On Windows a function has fewer, so `rsi`, `rdi` and `xmm6` to `xmm15`
become others there. A text that needs more than seven registers at once, or more than six `xmm` registers, C#'s
values among them, has no translation for Windows, and the build says so.

**Nothing in a register survives the text**, and neither do the flags: before the next text C# has work to do
in the same registers. Keep a value in a variable, and put what needs the carry into one text.

## More than one line

A semicolon ends an instruction, and so does the end of a line. Longer texts read best as a raw string, with
labels and comments as in any NASM source:

```csharp
static unsafe nint Length(byte* text)
{
    nint length = 0;
    asm = """
                mov     rax, text
        .next:  cmp     byte [rax], 0       ; the zero at the end?
                je      .end
                inc     rax
                jmp     .next
        .end:   sub     rax, text
                mov     length, rax
        """;
    return length;
}
```

A loop inside the text keeps its registers from turn to turn, which a text inside a C# loop cannot. That is
what makes a [chain of carries](../examples/carry.md) more than twice as fast as C#.

## A text as a value

Where C# wants a value, a text can stand in front of C# that does the same:

```csharp
static int Middle(int a, int b) => asm["lea eax, [a + b]; shr eax, 1"] ?? (a + b) >> 1;

static double Root(double x) => asm["sqrtsd xmm0, x"] ?? Math.Sqrt(x);
```

The value is what the text leaves in `eax`, or in `rax` when C# wants 64 bits, or in `xmm0` for a `float` and a
`double`. The names in the text are copies, so nothing else changes. Behind `??` stands what C# does where no
text can run. It also tells C# the type of the whole.

## One text for every machine

The text is written as on Linux with x64, where a called function gets its values in `rdi`, `rsi`, `rdx`, `rcx`,
`r8` and `r9`. The build makes two translations of it:

- **For Windows** it moves the values of calls to where Windows wants them, and gives `rsi` and `rdi` other names.
- **For ARM64** it writes every instruction anew. It knows [about 360 of them](inline-assembly-reference.md#what-is-translated-for-arm64),
  from `adc` to `vfmadd231ps`.

A translation gives the same result as the text for every input, also where the two CPUs differ: when a number
does not fit, when a `NaN` meets `min`, when a division fails. If it cannot do that, the build stops and says at
which word: `cpuid`, for one, asks an x64 CPU about itself.

### A text for one CPU or one system

Then that CPU gets a text of its own. The closest one runs, in whatever order they stand:

```csharp
static ulong Ticks()
{
    ulong now = 0;
    asm.x64 = "rdtsc; shl rdx, 32; or rax, rdx; mov now, rax";
    asm.arm64 = "mrs now, cntvct_el0";
    return now;
}
```

| Word | The text runs | It is written |
|---|---|---|
| `asm` | everywhere | in x64 as on Linux |
| `asm.x64` | on every x64 system | in x64 as on Linux |
| `asm.win_x64` | on Windows with x64 | in x64, as it stands |
| `asm.unix_x64` | on Linux and macOS with x64 | in x64, as it stands |
| `asm.arm64` | on ARM64 under every system | in the [GNU syntax](platforms.md), as it stands |

`asm.arm64` is also the way to something better than the translation, which goes from instruction to instruction. In the
editor, a light bulb on the text writes its translation down as a beginning ([below](#in-the-editor)).

### C# for the others

A text for one CPU leaves the others without. They get C#, with the question whether the texts right above have
been skipped:

```csharp
static uint Reverse(uint n)
{
    asm.arm64 = "rbit n, n";
    if (asm.skipped)
    {
        uint result = 0;
        for (int i = 0; i < 32; i++, n >>= 1) result = result << 1 | n & 1;
        n = result;
    }
    return n;
}
```

The answer is a constant for .NET, so the question costs nothing. As values, texts for several CPUs stand
in one chain: `asm.x64["..."] ?? asm.arm64["..."] ?? C#`.

## ret ends the method

A text ends where it runs off its last line, and C# goes on below it. With `ret` it ends the C# method instead, and
the result is what the method's own `ret` would give back: `eax` or `rax`, or `xmm0`.

```csharp
static int Compare(long a, long b)
{
    asm.x64 = "xor eax, eax; xor ecx, ecx; cmp a, b; setg al; setl cl; sub eax, ecx; ret";
    return a.CompareTo(b);
}
```

For x64 the last line never runs, for ARM64 it is all of the method. `finally` and `using` around the text still get
their turn. In an async method, in an iterator and in a method that returns an object, `ret` is an error
(`ASM0211`).

## The stack, and calls of functions

The stack is the C# method's own, and the text uses it as any function does: `push` and `pop`, or `sub rsp, 32`
for some room. In front of the text it is a multiple of 16. The text has to put it back, and the build counts along
on every way through the text (`ASM0214`).

A native function is called by its address. Its type says what it takes, so the translations know where the
values have to go. On Windows `edi` becomes `ecx` here, and on ARM64 `w0`:

```csharp
static unsafe int Distance(int a, int b, delegate* unmanaged<int, int> abs)
{
    asm = """
            mov     edi, a
            sub     edi, b
            call    abs
            mov     a, eax
        """;
    return a;
}
```

A called function may change every register that a text may use, so what is needed behind the call waits on the
stack meanwhile. C# functions cannot be called from a text (`ASM0220`): .NET has to know each place where C# calls C#.

## Mistakes are exceptions

The text is a part of the C# method, so what goes wrong in it is an exception of that method, with its line in the stack
trace. `catch`, `finally` and `using` work:

```csharp
static unsafe int First(int* numbers)
{
    int first = 0;
    try { asm = "mov first, [numbers]"; }
    catch (NullReferenceException) { first = -1; }
    return first;
}
```

A null pointer is a `NullReferenceException`, and a division by zero a `DivideByZeroException`, on ARM64 too. An address
that belongs to nobody ends the process, as in all C# with pointers.

## In the editor

<figure class="ex-shot">
<video src="../images/guide/editor.mp4" poster="../images/guide/editor.jpg" width="1200" height="676" autoplay muted loop playsinline controls aria-label="Somebody types a text into VS Code. A list offers the instructions and then C#'s variables. The mistyped variable lwo gets a red line and the message: did you mean low? The light bulb corrects it, and then writes the ARM64 text below it."></video>
<figcaption>VS Code with the C# extension. The list, the mark, its correction and the ARM64 text come from the package.</figcaption>
</figure>

A text is checked while you write it, in Visual Studio, VS Code and Rider:

- **Mistakes are marked at the word**: an instruction that does not exist, a name that is no variable, two sizes in
  one instruction, a register that nothing has set, a stack that is not put back. All of them have a code
  ([the list](inline-assembly-reference.md#codes)), and `.editorconfig` can change how much each one matters.
- **A light bulb corrects** a mistyped word, and writes the question for the other CPUs behind a text for one.
- **It also writes a translation down**: "Write the ARM64 translation down as asm.arm64" puts the text for ARM64 below
  the other one, to read it or to make it better by hand.
- **Names and instructions are completed** as you type. In Visual Studio and VS Code the list opens behind the quotation
  mark, and behind a blank where a word has to follow; for the first word of a line in a longer text press Ctrl+Space.
  Rider takes the list from packages since its version 2025.2.
- **The parts of a text have colors** in Visual Studio and VS Code: instructions, registers, C#'s variables, numbers.

The checks of the build are the same, and what only an assembler knows, such as operands that an instruction does not
take, comes from NASM and llvm-mc with its place in the C# file.

**Other analyzers get along with it.** To them a text is a string like any other. Where the compiler, the code style of
.NET, StyleCop, Roslynator, Sonar or Meziantou would call a variable unused that only a text uses, or constant although a
text changes it, or a local function fit to be `static` although its text uses a variable from outside, the package keeps them
silent. Everything else that they have to say about the file stays, in the
editor and in the build, at the same line and column. Of a file with assembly only the editor says that its header is
missing, that its namespace does not fit its folder, and that a method is too long or too complicated. And on a line that
a text shares with other C#, the build passes on what the compiler itself says, and nothing else.

**Rider also has inspections of its own**, and nobody can tell those about a text. They call a variable unused that only
a text reads, and a condition always true that a text has changed. In a hole, as in `$"add {sum}, {n}"`, they see that a variable is
read. For the rest there is `// ReSharper disable once UnusedVariable`.

## Building and publishing

| The program | Its texts stand |
|---|---|
| `dotnet run`, `dotnet build`, `dotnet publish`, `dotnet test` | inside C#'s machine code |
| published with `PublishReadyToRun`, `PublishTrimmed` or `PublishSingleFile` | inside |
| a single file with .NET in it (`--self-contained` with `PublishSingleFile`) | called |
| Native AOT for Windows and Linux | inside |
| Native AOT for macOS | called |
| on .NET 8 and 9 | called |

.NET 10 and .NET 11 are the versions whose compiler the package knows. On any other, and where it cannot reach the
compiler, the program calls the same machine code instead. The results are the same. Two things differ:

- a call costs about a nanosecond: `asm = "add a, b"` in a loop takes 0.4 ns inside and 1.4 ns called (Core i9-13900K);
- **a null pointer or a division by zero then ends the process**, because .NET makes exceptions only of what
  happens in its own code.

`asm.running` says which it is, for a log or a test: `machine code inside C#'s own`, or `machine code, called`.

**Hot reload** changes files without assembly in the running program. For a file with assembly `dotnet watch` builds
and starts the program again.

### Debugging and test coverage

To a debugger a text is one step. A breakpoint on any of its lines stops in front of it, and behind it C#'s variables show
what the text has left in them. An exception in a text has the text's file and line in its stack trace.

To a tool that measures **test coverage** a text is one line, which has run or has not. coverlet works, and so does
Microsoft's tool, which Visual Studio, VS Code and Azure DevOps use. If you count branches: a text has eight, and four of
them are never taken on one machine, because they ask which CPU it is and whether the text stands inside.

### In a library

The package is a tool for building, like an analyzer, and nobody who uses your library needs it. `dotnet add package`
writes the reference that says so:

```xml
<PackageReference Include="AsmFoundation.Sdk.InlineAssembly" Version="x.y.z" PrivateAssets="all" />
```

Without `PrivateAssets="all"` your package names this one as a dependency, and everybody downloads two assemblers
for five machines.

A library for `netstandard2.0` or .NET Framework as well has C# for those:

```csharp
static uint Sum(uint a, uint b)
{
#if NET8_0_OR_GREATER
    asm = "add a, b";
#else
    a += b;
#endif
    return a;
}
```

## See also

- [Inline assembly reference](inline-assembly-reference.md): registers, the translated instructions, limits, codes.
- [Carry](../examples/carry.md): numbers of 100,000 digits, added by a loop of six instructions between two lines of C#.
- [Writing NASM for AsmSdk](writing-nasm.md): the syntax, and assembly in files of its own.
