# Inline assembly reference

> [!NOTE]
> Not released yet: the package comes with the next release.

The details behind [Assembly inside C#](inline-assembly.md): what a text gets and may use, what is translated, what
cannot be done, and every code that the build can answer with.

## Values

A text gets local variables and parameters by name. In a text with `$` in front every value stands in braces, the
variables too, and there it may be any expression: `$"add {sum}, {words[i]}"`. Each value has a register of its own,
whose name depends on the value's size:

| C# | x64 | ARM64 (`asm.arm64`) |
|---|---|---|
| `long` `ulong` `nint` `nuint`, pointers, function pointers | `rcx` | `x9` |
| `int` `uint` | `ecx` | `w9` |
| `short` `ushort` `char` | `cx` | `w9` |
| `byte` `sbyte` `bool` | `cl` | `w9` |
| `double` | `xmm1` | `d16` |
| `float` | `xmm1` | `s16` |

- **The whole register is set.** C# extends every value to 64 bits as its type wants it, so `[p + i*4]` is right for a
  negative `int i` too, until the text itself changes `i`.
- **An instruction can want another part of a value than its own size**: write `movzx eax, b` for a `byte`, or a cast in a
  hole, `{(byte)n}`.
- **`ref`, `out` and `in` parameters** are used like others. A new value is stored when the text has ended.
- **What a text may change:** locals, parameters, and fields in a hole. A constant, a `readonly` field, an `in`
  parameter and the variable of a `foreach` can be read only (`ASM0208`).
- **Give a variable its value in C#**, also one that a text sets: `int r = 0;`. C# does not see what a text does, and a
  CPU without the text skips it. A variable without a value that a text reads is marked (`ASM0228`). One that the same
  text writes first needs none, and is a way to get a register without choosing it: `int t; asm = "imul t, a, 3; add sum, t";`.
- **A variable that has a register's name** (`int al`) is the variable, and the check says so (`ASM0212`).

What the text leaves behind:

| | x64 | ARM64 |
|---|---|---|
| a block that runs off its end | the changed variables | the same |
| a value, `asm["..."] ?? C#` | `rax` or its part, `xmm0` for `float` and `double` | `x0`, `v0` |
| `ret` | the method's result: `rax`, `xmm0` | `x0`, `v0` |

As a value, `bool` is whether `al` is not zero, and every other small type takes its lowest bits.

## Registers

| | Free for the text | A called function gets its values in | It keeps |
|---|---|---|---|
| `asm`, `asm.x64`, `asm.unix_x64` | `rax` `rcx` `rdx` `rsi` `rdi` `r8` to `r11`, `xmm0` to `xmm15` | `rdi` `rsi` `rdx` `rcx` `r8` `r9`, `xmm0` to `xmm7` | `rbx` `rbp` `r12` to `r15` |
| `asm.win_x64` | `rax` `rcx` `rdx` `r8` to `r11`, `xmm0` to `xmm5` | `rcx` `rdx` `r8` `r9`, `xmm0` to `xmm3` | also `rsi` `rdi`, `xmm6` to `xmm15` |
| `asm.arm64` | `x0` to `x17`, `v0` to `v7`, `v16` to `v31` | `x0` to `x7`, `v0` to `v7` | `x19` to `x29`, the lower halves of `v8` to `v15` |

- C#'s values get registers from the same groups, those that the text does not name. When none is left, the check says
  how many the text uses itself (`ASM0291`). An array and its address need one register for any number of values.
- The registers in the last column belong to the C# around the text. They cannot be saved and restored either: .NET may
  look at them at any instruction. That is why `cpuid` is impossible, which always changes `rbx`. C# has
  `X86Base.CpuId` for it.
- `x18` belongs to Windows and macOS (`ASM0203`).
- On Windows a called function also gets 32 bytes at the stack pointer that it may write to. When an `asm.win_x64` begins,
  they are there. Behind a `push` or a `sub rsp` of its own the text has to make them again.
- The direction flag, the rounding of floating-point numbers and the x87 stack have to be as they were at the end.

## Limits

| What | Why, and what to do instead |
|---|---|
| 512 bytes of machine code for one text | The room for it stands in the C# method. Longer code belongs into an [assembly project](projects.md), or into two texts |
| `align` and jumps through a table inside the text (`ASM0219`, `ASM0217`) | Nobody knows at which address the text will stand. Distances work: `dd .one - .table` |
| `push`, `pop` and `sub rsp` in a value, in a `catch` and in a `finally` | .NET cannot find its way out of the method there. In a block, also in a `try`, they work |
| a call of a C# function (`ASM0220`) | .NET has to know every place where C# calls C# |
| `ret` in an async method, in an iterator, and where the result is an object (`ASM0211`) | Let the text run off its end |
| `.razor` and `.cshtml` files (`ASM0227`) | Their C# is written in the middle of the build, behind the step that reads the texts. A method in the other half of a component's class, `Name.razor.cs`, works |
| WebAssembly, 32-bit processes, .NET Framework | There is no text for them: `asm.skipped` is true, or the library's C# does the work |

In async methods and iterators texts need C# 13, which `net9.0` and later have.

## One text on Windows

A text for x64 is translated for Windows only where it has to be:

- `rsi`, `rdi` and `xmm6` to `xmm15` become registers that are free on Windows. Seven general registers and six vector
  registers are, C#'s values among them.
- In front of a call the values move from Linux's registers to those of Windows, and the 32 bytes of room are made. For
  that the type of the function has to be known: a C# variable `delegate* unmanaged<int, int>`. Of an address in an
  `nint` or in memory nobody knows what it takes.
- Memory below the stack pointer, which Linux leaves alone, is not safe on Windows (`ASM0221`, `ASM0224`).
- `movsb`, `stosb` and their kind work with `rsi` and `rdi` and no other registers, so they need `asm.unix_x64` and a
  loop for Windows.

## What is translated for ARM64

The vector instructions of this table can also be written as AVX has them, with a `v` in front and a target of their own:
`vaddps xmm0, xmm1, xmm2`. What works with `ymm` or `zmm` has no translation, because a vector of ARM64 has 128 bits.
Integers have 32 or 64 bits; 8 and 16 bits work in arithmetic, moves and comparisons.

| | |
|---|---|
| Moves | `mov` `movabs` `movzx` `movsx` `movsxd` `movbe` `lea` `xchg` `bswap` `push` `pop` `cbw` `cwde` `cdqe` `cwd` `cdq` `cqo` |
| Arithmetic | `add` `adc` `sub` `sbb` `inc` `dec` `neg` `cmp` `imul` `mul` `mulx` `div` `idiv` `crc32` |
| Bits | `and` `or` `xor` `not` `test` `andn` `shl` `sal` `shr` `sar` `shlx` `shrx` `sarx` `rol` `ror` `rorx` `rcl` `rcr` `shld` `shrd` `bt` `bts` `btr` `btc` `bsf` `bsr` `tzcnt` `lzcnt` `popcnt` `blsr` `blsi` `blsmsk` |
| Jumps and conditions | `jmp` `jcc` `setcc` `cmovcc` `loop` `jrcxz` `jecxz` `call` `ret` `retn` `retq` `clc` `stc` `cmc`: every condition but the parity flag |
| Blocks of memory, also with `rep` | `movsb` `movsw` `movsd` `movsq` `stosb` `stosw` `stosd` `stosq` `lodsb` `lodsw` `lodsd` `lodsq` `cld` |
| Threads | `xadd` `cmpxchg`, and `lock` in front of these two, `add` `sub` `and` `or` `xor` `inc` `dec` `neg` `not`; `mfence` `lfence` `sfence` `pause` |
| Others | `nop` `endbr64` `ud2` `int3` `vzeroupper` `prefetcht0` `prefetcht1` `prefetcht2` `prefetchnta` `prefetchw` |
| Floating point: moves | `movss` `movsd` `movaps` `movapd` `movups` `movupd` `movlps` `movlpd` `movhps` `movhpd` `movlhps` `movhlps` `movddup` `movshdup` `movsldup` `movmskps` `movmskpd` `movntps` `movntpd` `vbroadcastss` `vbroadcastsd` |
| Floating point: arithmetic | `addss` `addsd` `addps` `addpd` `subss` `subsd` `subps` `subpd` `mulss` `mulsd` `mulps` `mulpd` `divss` `divsd` `divps` `divpd` `sqrtss` `sqrtsd` `sqrtps` `sqrtpd` `minss` `minsd` `minps` `minpd` `maxss` `maxsd` `maxps` `maxpd` `haddps` `haddpd` `roundss` `roundsd` `roundps` `roundpd` |
| Fused multiply-add | `vfmadd`, `vfmsub`, `vfnmadd` and `vfnmsub`, each with `132`, `213` and `231` and with `ss`, `sd`, `ps` and `pd` |
| Floating point: comparisons and bits | `comiss` `comisd` `ucomiss` `ucomisd` `cmpss` `cmpsd` `cmpps` `cmppd` (also as `cmpeq`, `cmplt`, `cmple`, `cmpunord`, `cmpneq`, `cmpnlt`, `cmpnle`, `cmpord`) `andps` `andpd` `andnps` `andnpd` `orps` `orpd` `xorps` `xorpd` |
| Floating point: order | `shufps` `shufpd` `unpcklps` `unpcklpd` `unpckhps` `unpckhpd` `blendps` `blendpd` `blendvps` `blendvpd` |
| Conversions | `cvtsi2ss` `cvtsi2sd` `cvtss2si` `cvtsd2si` `cvttss2si` `cvttsd2si` `cvtss2sd` `cvtsd2ss` `cvtps2pd` `cvtpd2ps` `cvtdq2ps` `cvtdq2pd` `cvtps2dq` `cvttps2dq` |
| Integer vectors: moves | `movd` `movq` `movdqa` `movdqu` `lddqu` `movntdq` `movntdqa` `pmovmskb` `pextrb` `pextrw` `pextrd` `pextrq` `pinsrb` `pinsrw` `pinsrd` `pinsrq` `vpbroadcastb` `vpbroadcastw` `vpbroadcastd` `vpbroadcastq` `pmovzxbw` `pmovzxwd` `pmovzxdq` `pmovsxbw` `pmovsxwd` `pmovsxdq` |
| Integer vectors: arithmetic | `paddb` `paddw` `paddd` `paddq` `paddsb` `paddsw` `paddusb` `paddusw` `psubb` `psubw` `psubd` `psubq` `psubsb` `psubsw` `psubusb` `psubusw` `pmullw` `pmulld` `pmulhw` `pmulhuw` `pmuludq` `pmuldq` `pmaddwd` `phaddw` `phaddd` `pabsb` `pabsw` `pabsd` `pavgb` `pavgw` `psadbw` |
| Integer vectors: the larger and the smaller | `pmaxsb` `pmaxsw` `pmaxsd` `pmaxub` `pmaxuw` `pmaxud` `pminsb` `pminsw` `pminsd` `pminub` `pminuw` `pminud` |
| Integer vectors: comparisons and bits | `pcmpeqb` `pcmpeqw` `pcmpeqd` `pcmpeqq` `pcmpgtb` `pcmpgtw` `pcmpgtd` `pcmpgtq` `ptest` `pand` `pandn` `por` `pxor` `psllw` `pslld` `psllq` `psrlw` `psrld` `psrlq` `psraw` `psrad` `pslldq` `psrldq` |
| Integer vectors: order | `pshufb` `pshufd` `pshuflw` `pshufhw` `palignr` `punpcklbw` `punpcklwd` `punpckldq` `punpcklqdq` `punpckhbw` `punpckhwd` `punpckhdq` `punpckhqdq` `packsswb` `packssdw` `packuswb` `packusdw` `pblendw` `pblendvb` |
| Cryptography | `aesenc` `aesenclast` `aesdec` `aesdeclast` `aesimc` `pclmulqdq` |

Labels, comments, and tables of `db`, `dw`, `dd` and `dq` behind the code come along.

**What has no translation** stops the build with `ASM0222` at the word that it is about:

- an instruction that is not in the table, and every vector of more than 128 bits;
- what asks the CPU or the system something: `cpuid`, `rdtsc`, `rdrand`, `syscall`;
- estimates (`rcpps`, `rsqrtss`), because every CPU guesses something else;
- two flags of one instruction, or the flags of two instructions, where ARM64 has only one set of them;
- a text in NASM's own language (`%macro`, `%define`, `times`);
- a jump or a call to an address that only the run knows, unless the C# variable says what the function takes.

**What the same result means.** The registers, the variables and the memory that somebody reads afterwards hold the same
bits as on x64, for every input. These things may differ, and none of them is something that x64 or C# promises:

- the bits inside of a `NaN`, as in C# itself;
- what an x64 instruction leaves undefined, such as the flags after `mul`;
- an SSE instruction that wants memory at a multiple of 16 and gets another address: x64 stops, ARM64 goes on;
- the order in which other threads see plain reads and writes. It is that of C#, as in the lines around the text.
  `lock`, `xchg` and `mfence` order everything on both;
- memory on the stack that the text reads without having written it.

Instructions of one extension (`crc32`, `aesenc`, `popcnt`) need a CPU that has it on ARM64 as on x64. C# can ask:
`Sse42.IsSupported || Crc32.IsSupported`.

## Properties

| Property | |
|---|---|
| `AsmInlineToolsPath` | A folder with `nasm` and `llvm-mc` that the build uses instead of the package's own. For machines that the package has none for: Alpine Linux, a Mac with an Intel processor. Programs run there without it |
| `AllowUnsafeBlocks` | The package sets it to `true` when the project says nothing. The C# that it generates is unsafe, yours need not be |

To build on Alpine Linux, take its own assemblers (these are the names in Alpine 3.24):

```sh
apk add nasm llvm22
mkdir ~/asm-tools
ln -s /usr/bin/nasm /usr/lib/llvm22/bin/llvm-mc ~/asm-tools
dotnet build -p:AsmInlineToolsPath=$HOME/asm-tools
```

`ASM_INSIDE=0` in a program's environment makes it call every text instead of having it inside. If something is wrong
with it and right without, please report that.

`dotnet build -v:n` tells how many texts were found, and in `obj/<Configuration>/<framework>/asm/` lie the assembler's
sources: `x64-unix.asm`, `x64-windows.asm` and `arm64.s`, with registers in the places of C#'s variables and with
the translations. The folder `copies` beside them has the C# files as the compiler gets them. A build with `PathMap`, or
with Source Link in CI, gives the same program byte by byte from every folder, as it does without assembly.

For a program in a single file the package switches off a shortcut of `dotnet run`, which would start the compiler without
the build step. So each run goes through MSBuild, which takes about a second.

## Codes

A code is an error unless this table says that it is a warning. `.editorconfig` and `NoWarn` decide about them as about
any other rule: `dotnet_diagnostic.ASM0206.severity = none`.

| Code | It says | What to do |
|---|---|---|
| `ASM0201` | The CPU has no instruction of that name | The light bulb offers the nearest names |
| `ASM0202` | The name is no register, no label of the text and no C# variable, or the label stands where the assembler does not look for it | In a text with `$`, C#'s values stand in braces. In NASM a label with a dot belongs to the last one without |
| `ASM0203` (warning) | `x18` is used, which belongs to Windows and macOS | Take another register |
| `ASM0204` | The two sides of an instruction have different sizes | `movzx`, `movsxd`, or another type in C# |
| `ASM0205` | The text stands where the build cannot take it: in the middle of an expression, or in a constant. Or a `{` of `asm { }` is never closed | Write the text out where it is used |
| `ASM0206` (warning) | The C# below runs after the text, and some system has no text | Ask `if (asm.skipped)`, or end the text with `ret` when the C# below does the same work |
| `ASM0207` | `asm.skipped` has no text right above it | Put it behind the texts that it asks about |
| `ASM0208` (warning) | The text changes something that C# does not take back | Copy it into a variable first |
| `ASM0209` (warning) | A register or a flag is read, and nothing in the text has set it | Values come by the names of variables |
| `ASM0210` (warning) | The method wants a result, and nothing puts one into the register for it | `mov eax, result` in front of `ret` |
| `ASM0211` | `ret` cannot end this method | Let the text run off its end |
| `ASM0212` (warning) | A C# variable has the name of a register | Give the variable another name |
| `ASM0213` | An index of less than 64 bits is used after the text has changed it | Declare it `nint` |
| `ASM0214` | The stack pointer is not where C# left it | Take away what was pushed, on every way through the text |
| `ASM0215` | The stack is no multiple of 16 at a call | Take room in steps of 16 |
| `ASM0216` | Nobody can tell whether a `ret` ends a subroutine of the text or the C# method | Give each its own |
| `ASM0217` | The text has an address in it that is right in one place in memory only | `lea` instead of `mov`, distances in tables |
| `ASM0218` (warning) | The value has 64 bits and the C# behind `??` has fewer | `0L`, or `(long)` in front |
| `ASM0219` | The text cannot stand inside C#'s machine code | The message says what is in the way |
| `ASM0220` | A C# function is called | Call it from C# |
| `ASM0221` | There is no translation for Windows | The message says why. `asm.win_x64` beside it, or another way to write it |
| `ASM0222` | There is no translation for ARM64 | The message says why. `asm.arm64` beside it, or `asm.x64` and C# for the others |
| `ASM0223` (warning) | Of two texts in a row some system has only one | A text for that system in both, or C# in between |
| `ASM0224` | A text for Windows uses memory below the stack pointer | `sub rsp, 16` first |
| `ASM0225` | The assembler has refused an instruction | Its own words, and what it got: registers in the places of the variables |
| `ASM0226` (warning) | The assembler warns, and has no name for it. NASM's warnings mostly have one, which is the code then | |
| `ASM0227` | A source generator has written the C# around the text while the project was compiled, as from a `.razor` or `.cshtml` file, or the type of a value in the text. The build step runs before that | Put the method into a `.cs` file, for a component into `Name.razor.cs`; or declare the variable with a type of C# itself |
| `ASM0228` | The text reads a variable that has no value yet, at least not on every way or on every CPU | `int r = 0;` where it is declared |
| `ASM0290` | The value's type fits into no register | Its address, or a type that does |
| `ASM0291` | The text and its values need more registers than there are | Several values in one array or struct, by its address |
| `ASM0292` | Native AOT has made a program that is neither for Windows nor for Linux, or its file ends too early | |
| `ASM0293` | The package has no assemblers for the machine that builds, or the project's own folder lacks them | `AsmInlineToolsPath`, above |
| `ASM0294` | The .NET SDK is older than 10 | Install a newer one. The project's target framework may stay |
| `ASM0295` | The project sets `AllowUnsafeBlocks` to `false` | Leave it out |
| `ASM0296` | The build step could not start | `dotnet build -v:n` shows why |
| `ASM0297` | The project asks for a C# older than 12 | Leave `LangVersion` out |
| `ASM0298` | A part of the package has made a mistake | Please report it |
| `ASM0299` (warning) | A check has failed at a text, which is no mistake of the text | Please report it |

## Braces

A build also takes assembly without quotes, with `else` for the others:

```text
asm.x64
{
    mov     eax, [p]        ; NASM's comment
    add     sum, eax
}
else sum += *p;
```

It is no C#, so every editor marks it as an error, and the checks and the light bulbs are silent about it. For
programs that are only built.

## How it works

1. **In front of the compiler** a build step reads the project's C# files. It gives each text a register plan and has
   it assembled three times: for x64 on Windows, for x64 elsewhere, and for ARM64. The compiler then gets copies of the
   files in which a call stands in the place of each text, with a few instructions behind it that do nothing. This adds
   about a second to a build when a C# file has changed, two seconds in a project with 350,000 lines of C#, and nothing
   when no file has changed. Only very many texts take longer: 4,000 of them 13 seconds (Core i9-13900K).
2. **When the program starts**, the package's part in the assembly puts itself in front of .NET's compiler. Of every method that is
   made, it looks for those calls, takes them out, and writes the text over the instructions behind them. The values are in the
   right registers already, because the call wanted them there, and .NET keeps nothing in the others, because a
   call could have changed them. If anything looks different from what the package knows, the call stays.
3. **Native AOT** has no compiler in the program. There the build step does the same with the finished file.

A garbage collection waits until every thread has stopped. A loop in C# around a text can stop: behind each text .NET is
asked whether it wants that. A loop inside of one text goes on to its end, and all other threads wait for it meanwhile. So
one text should not run for seconds.
