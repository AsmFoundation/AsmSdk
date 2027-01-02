# Samples

The [`samples/`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples) folder of the
AsmSdk repository covers every kind of project. CI builds and checks all of them on five
build machines: Windows x64 and Windows on Arm, Linux x64 and ARM64, and Apple silicon. Crc32C
is built for all eight native RIDs and the two WebAssembly ones. The `Hello.*` samples and
WordCount are Linux x64 code (Linux system calls, or glibc), and say so with
`<RuntimeIdentifiers>linux-x64</RuntimeIdentifiers>`; HexDump is Linux x64 code and a WASI
command (`linux-x64;wasi-wasm`).

In a clone, `dotnet build` and `dotnet run` work in the folder at once: its `global.json` names a
published version of the SDK, and nuget.org has it.

**The gallery** opens the [Examples](../examples/index.md): three screensavers and fourteen small programs, each
showing one thing that assembly can do with the SDK.

| Sample | Shows | Runs on |
|---|---|---|
| `Screensavers` ([`Pixels`](../examples/pixels.md), [`Horde`](../examples/horde.md), [`War`](../examples/war.md), `Web`) | three worlds in a web page, moved by every core: a million bodies or 33 million grains sixty times a second; three WebAssembly modules that share include files (`AsmIncludeDirectory`), macros that give names to WebAssembly's numbered locals, and a crew of threads that any module can take over | browsers with WebGL 2; the modules in Node |
| [`Clear`](../examples/clear.md) | a video effect that ffmpeg and MLT load (a frei0r plugin): a library whose file name and nine functions its host decides, two `STRUCT` lines for what the host asks, `malloc` through the PLT | Windows and Linux x64 |
| [`Turbo`](../examples/turbo.md) | functions that take the places of FFmpeg's own in a published ffmpeg.wasm: a module that lives in another program's memory (`--import-memory`, no data), macros that make 84 functions out of a few, and JavaScript that writes into a running program's table | WebAssembly: every browser with SIMD, Node.js |
| [`Flame`](../examples/flame.md) (`Profiler`, `flame.cs`, `Shop`) | a .NET profiler: COM objects laid out in assembly, two functions that leave every register as it was, notes from many threads without a lock, a file mapped into memory; a C# file that runs it, through `#:project` | Windows and Linux x64, .NET 10 and later |
| [`Colors`](../examples/colors.md) (`Vec`, `App`) | a SQLite extension of a few kilobytes, used from plain SQL: a library whose name, export and function table its host decides, the table as a `STRUCT` line, x64 and ARM64 sources | Windows, Linux and macOS, x64 and ARM64 |
| [`Postcard`](../examples/postcard.md) | a web server with its pages inside, one static file of about 5 KB, alone in its container: content compressed into the program by a C# file during the build | Linux x64 |
| [`Sprint`](../examples/sprint.md) (`Lambda`, `Bars`, `Function`) | a function for AWS Lambda of about 4 KB, and the same static library linked into a C# function with Native AOT; a `dotnet publish` that ends with a zip | Linux x64 |
| [`Gears`](../examples/gears.md) (`Gravity`, `Relaxed`, `Web`) | a web page that uses SIMD, every core and the graphics chip, with a guide to each: one WebAssembly source built with shared memory, and once more with relaxed SIMD; a WebGPU shader over the module's arrays; a server that sends the headers threads need | browsers; Node without the graphics chip |
| [`Tracer`](../examples/tracer.md) (`Tracer`, `Sort`, `Slip`, `App`) | a function stepped through from inside its own process, and every number's way through the registers drawn afterwards; NASM's listing read back, from a byte of code to its source line | Windows and Linux x64 |
| [`Live`](../examples/live.md) (`Scene`, `Host`) | a library that is built again and swapped while the program that calls it goes on running | x64 |
| [`Guard`](../examples/guard.md) (`Guard`, `Suspects`, `Check`, `Guard.Tests`) | a test that sees a broken calling convention: lost registers, flags left set, reads past the end of the data | Windows, Linux and macOS, x64 and ARM64 |
| [`Cycles`](../examples/cycles.md) (`Probes`, `App`) | assembly written by a C# file during the build, once for all platforms and only when its list changes; the time each instruction takes | x64 |
| [`Fibers`](../examples/fibers.md), [`consumers/Rain`](../examples/fibers.md) | a package that gives assembly new words: macros in an include file, a static library per platform, used by version | x64 |
| [`Silk`](../examples/silk.md) (`silk.cs`, `Orbit`) | one C# file with an assembly engine behind it, through `#:project` | x64 |
| [`Carry`](../examples/carry.md) (`carry.cs`) | assembly in the middle of a C# method, from the package `AsmFoundation.Sdk.InlineAssembly` (not released yet): one x64 text, translated for ARM64 | Windows and Linux, x64 and ARM64, and Macs with ARM64 |

Where the table says x64 alone, the project builds for Windows, Linux (glibc and musl) and macOS.

**Outside the gallery,** with a README instead of a page:

| Sample | Shows | Runs on |
|---|---|---|
| [`ElectricSheep`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/ElectricSheep) (`Sheep`, `Dream`) | fractal flames: a C# program invents them, and one assembly function moves eight points at a time, two billion jumps for a picture; a check that compares it with two versions in C#, cell for cell | x64 with AVX2 |
| [`RubberDucks`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/RubberDucks) (`Flotsam`, `Ducks`) | a million bath toys on their way through all oceans, from a day in 1992 on: a table that C# makes of fetched currents, ice and winds and one assembly function reads, for eight toys at a time; two `STRUCT` lines that both sides share | x64 with AVX2 |
| [`StarryNight`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/StarryNight) (`Night`) | van Gogh's night, repainted in the names of its colors: the SQLite extension of `Colors` in a second program, which references its project, beside the same function as a C# lambda and with C# function pointers | Windows, Linux and macOS, x64 and ARM64 |

**A WebAssembly version** of most of the gallery runs at the top of their page. It is a small project in the sample's
folder `Page`, and shows one more way for a module to meet its host:

| Sample | Its WebAssembly version |
|---|---|
| `Clear/Page` | the whole effect, in a memory that the page brings |
| `Colors/Page` | a guest in SQLite's own memory and table of functions (`--import-memory`, no data) |
| `Postcard/Page` | the server's half that reads requests, with the pages packed in by the same C# file (`.incbin`) |
| `Sprint/Page` | the chart function, started from nothing for every call |
| `Live/Page` | a picture, one of whose functions the page replaces while it runs |
| `Cycles/Page` | 48 functions that a C# file writes from a list during the build |
| `Fibers/Page` | routines that sleep in the middle of a loop (`--export-table`, and a function of JavaScript's that answers with a promise) |
| `Silk/Orbit` | the engine itself: `browser-wasm` is one more platform in its project |

Three of these folders are inside the folder of the sample's own project. As in .NET, a project takes every file below
its folder, so `Clear`, `Fibers` and `Postcard` leave `Page` out with `DefaultItemExcludes`.

**The small `Hello.*` samples** show one kind of project each, in a few lines:

| Sample | Shows |
|---|---|
| [`Hello.Library`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Hello.Library) | a shared library (`libhello.so`) with a public `include/` file, built for both target frameworks (`TargetFrameworks=freestanding;libc`): one source, `%ifdef LIBC` |
| [`Hello.Static`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Hello.Static) | a static library (`libhellostatic.a`) with public includes, packed as the NuGet package `Hello.Static` 1.0.0 |
| [`Hello.App`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Hello.App) | a freestanding executable that links `Hello.Static` through a `ProjectReference` |
| [`Hello.Libc`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Hello.Libc) | a `main()` program on glibc that calls `printf` |
| [`Hello.LibcLibrary`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Hello.LibcLibrary) | a shared library that calls `strlen` through its PLT |
| [`consumers/Hello.Consumer`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/consumers/Hello.Consumer) | an executable that consumes the `Hello.Static` package by version |
| [`Hello.Net`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Hello.Net) | a C# program that P/Invokes both shared libraries, and checks that it was given the `libc` build of `Hello.Library` |

**The realistic samples** are complete programs, each walked through in the
[Examples](../examples/index.md):

| Sample | Shows |
|---|---|
| [`Crc32C`](../examples/crc32c.md) | CRC-32C as a freestanding shared library for the eight native RIDs: x64 in NASM through `asmsdk.inc`, ARM64 in GNU syntax, `ExportsFile`, `PROTO` lines, run-time CPU dispatch on each OS, constants computed by the assemblers, a 3-way kernel (SSE4.2 + PCLMULQDQ, or CRC32 + PMULL); and `browser-wasm` and `wasi-wasm` (`crc32c.wasm.s`, slicing-by-8) |
| [`Crc32C.Net`](../examples/crc32c.md#calling-it-from-c), [`Crc32C.Tests`](../examples/testing-and-benchmarks.md), [`Crc32C.Bench`](../examples/testing-and-benchmarks.md) | its C# API (`[LibraryImport]`, `SuppressGCTransition`), its xunit tests, its BenchmarkDotNet benchmark (which also times the binding the SDK writes from the `PROTO` lines) |
| [`consumers/Crc32C.App`](../examples/nuget-for-dotnet.md) | a .NET program that uses the library through two NuGet packages, by version |
| [`callers/`](../examples/callers.md) (`cpp`, `python`, `rust`, `go`, `zig`) | the library called from C++, Python, Rust, Go and Zig. C++, Go and Zig read `crc32c.h`, the header the SDK writes from the `PROTO` lines. The Python package's wheel carries the library and is tagged for its platform |
| [`WordCount`](../examples/wordcount.md) | `wc` on glibc: PLT calls, a libc data object through the GOT, `AsmLibcSymbol`, SSE2 counting |
| [`HexDump`](../examples/hexdump.md) | `xxd` with no libc: `_start`, raw system calls, a static executable of about 4 KB; and `wasi-wasm` (`main.wasi.s`, a WASI command of about 2.5 KB) |

`Samples.slnx` holds them all, with four exceptions: the projects under `consumers/`, because the
packages they use must be packed first; `callers/`, which build with their own languages' tools;
`silk.cs`, `flame.cs` and `carry.cs`, which are files and not projects (the assembly of the first two is in the solution); and
Sprint's C# function with the other versions it is compared with, which Native AOT compiles on Linux.

**The [WebAssembly](../guide/webassembly.md) samples** run in a browser, Node or wasmtime:

| Sample | Shows |
|---|---|
| [`Crc32C.Browser`](../examples/crc32c.md#in-webassembly) | the Crc32C library in a .NET WebAssembly app, through the unchanged `Crc32C.Net`: checks it against .NET's own CRC-32C, times both in Node and Chrome with the C# interpreted and AOT-compiled, and has a page that checksums a dropped file |
| [`WasmDemos`](../demos/index.md) (`Life`, `Ray`, `Swarm`, `Galaxy`, `Cloth`, `Fluid`) | the [Wasm Demos](../demos/index.md) this site runs: Conway's Life on 67 million cells (bit-sliced, 128 cells per instruction), a ray-marched scene (four rays per `f32x4`, lane masks, progressive passes), a swarm of up to 500,000 particles, a galaxy collision (all pairs of gravity, one body against four), a cloth you can tear (20,352 springs in four independent sets, a rasterizer in the module) and a fluid you stir (Stam's stable fluids on 480 by 270 cells, with a fan), each a `browser-wasm` module that simulates and draws its own frame; `check.mjs` holds each against a reference |

`Crc32C.Browser` needs the `wasm-tools` workload, so it is outside `Samples.slnx` too. The six
`WasmDemos` kernels need nothing but the SDK, and are in it.

## How they are checked

[`tests/AsmSdk.Tests`](https://github.com/AsmFoundation/AsmSdk/tree/main/tests/AsmSdk.Tests),
an xunit v3 project, packs the SDK and the toolchain, puts them into a fresh NuGet cache of its
own, and builds the samples with them: with the SDK of the checkout, not the published one. Each of
its tests (712 at 0.5.0, besides 5 that pin known bugs) checks one expectation:

- **the eight native RIDs** (`CrossPlatformTests`): one project's object format, exports and
  qualified sources per RID; the C library of each OS; programs that export what their
  `ExportsFile` lists; the .NET consumer, portable and per RID; the package layout; the RID
  errors; the image checks (`ASM0080`, `ASM0081`). Each machine also runs its own platform's
  build, and the x64 one under emulation on Windows on Arm and Apple silicon;
- **the ELF properties of every Linux output:** type, SONAME, `DT_NEEDED`, interpreter,
  exports and archive members;
- **that the executables run,** and that the C# program's calls into both libraries return
  the right values;
- **incremental builds:** a rebuild without changes runs no tool, and an include-file
  change reassembles what depends on it;
- **the package layouts** of a single-target and a multi-target library;
- **the projects in [`tests/projects`](https://github.com/AsmFoundation/AsmSdk/tree/main/tests/projects),**
  which cover what the samples cannot: the target framework compatibility errors (`NU1201`,
  `NU1202`), the errors for settings removed in 0.2.0, `StartupObject`, `ExportsFile`,
  `LinkerArg`, `DefineConstants` and `DebugSymbols`;
- **IDE integration:** the item types, that every file of a project folder is one item, the
  up-to-date inputs and outputs, that a design-time build runs no tool, and what Rider's and
  Visual Studio's design-time builds hand their C# engines of the generated bindings (see
  [IDEs](../guide/ides.md));
- **the generated bindings and the C header** (`ApiTests`, `BindingsTests`, `StructTests`,
  `PackageBindingsTests`, `CHeaderTests`): the API file on every RID, every C type and struct
  field kind called from C#, the asm code reading back what C# wrote, packages with their
  bindings and no SDK dependency, and a C program compiled against the header (where a C
  compiler is);
- **the gallery** (`ExampleGalleryTests`): what its pages say. The names SQLite finds, and every
  vector length up to 300; Postcard's answers, its size and its container; new code in a program
  that goes on running, a typo included; the web page's gears against double precision, its threads
  against one thread bit for bit, the page in a browser, and every piece of code its guide quotes;
  the screensavers' worlds, in which nothing gets lost, equal to the last bit for one thread and for four;
  the exact mistakes the guard names on each platform; one run of the generator for four platforms;
  the Fibers package, and Rain's picture, equal on Windows, Linux and macOS; Silk's engine, bit for
  bit against C#; the digits of Carry's sum on every CPU, and its page's lists against the program; ElectricSheep's films in assembly
  and C#, and the flock its README shows; RubberDucks' ways through the water, in assembly and C#, bit for bit; StarryNight's words, with SQLite's function in assembly and C#; the calls that Flame's profiler notes, against a program whose calls are known;
  Sprint's zip, and its pictures against C#; Clear's pictures, byte for byte against C#; the line
  that Tracer names, and every register it saw; Turbo's functions against the ones they replace in
  four builds of FFmpeg, and a film converted with both; the WebAssembly versions against the same
  references as the originals, and every example's page tried in a browser without a window;
- **the realistic samples** (`ExampleTests`): Crc32C's exports, constants, packages, own unit
  tests and NuGet consumer; WordCount's imports, counts and errors; HexDump's size, output and
  errors (see [Examples](../examples/index.md#how-they-are-checked));
- **whole small repositories** (`ScenarioTests`): each folder of
  `tests/scenarios` is a solution taken through the `dotnet` commands its `scenario.json`
  lists. Asm libraries in C# apps, in unit tests, beside NumSharp, OptunaSharp and
  KvAsm.Client; asm programs that link libraries, that a C# app starts, and that are packed as
  .NET tools (see [Scenario tests](scenarios.md)).

Three more projects test the parts in-process, as the .NET SDK tests its own (since the
round of 2026-11-26, after 0.4.0). `tests/AsmSdk.Tasks.Tests` runs the MSBuild tasks with a
mock build engine, including the errors a full build never reaches (a file that cannot be read
or written), checks every `ASM` code (documented, one meaning, asserted by a test), and keeps
the SDK's public surface as a reviewed baseline. `tests/AsmSdk.Bindings.Tests` runs the
bindings generator in Roslyn's driver and compares the C# it writes with approved files.
`tests/AsmSdk.InlineAssembly.Tests` runs the reader, the checks and the translators of assembly
inside C# over thousands of texts; what only a real CPU can show about them is in the end-to-end
project (`InlineAssemblyTests`), where 650 texts have to give the same result on all five machines. The
end-to-end project's newer tests are grouped by the .NET SDK's kinds (`Build/`, `Clean/`,
`Rebuild/`, `Evaluation/`, `Publish/`, `Pack/`), and each builds its own copy of its project,
so they run in parallel.

The .NET programs (Crc32C's tests, its benchmark's check, the NuGet consumer) run natively on
every machine: their portable output carries every RID's library. The Linux x64 programs run
natively on Linux x64, and elsewhere through WSL or Docker when available. Where neither is,
those tests are skipped with the reason (`ASMSDK_TEST_RUN` and `ASMSDK_TEST_DOTNET_RUN`
choose explicitly). `WebAssemblyTests` and the WebAssembly cases of `ExampleTests` run the modules in Node and the WASI programs in wasmtime wherever those are on
`PATH`, and link the .NET WebAssembly apps where the workloads are; `ASMSDK_TEST_WASM_APPS`
chooses for the apps: `auto` (run, or skip with the reason), `required` (fail instead of
skipping), `none`, or the RIDs whose app tests must run (`browser-wasm`, as on CI's Windows x64).
Only the .NET SDK is needed:

```sh
dotnet run toolchain/fetch.cs -- --rid win-x64                 # or win-arm64, linux-x64, linux-arm64, osx-arm64: stages the tools
dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj   # packs, builds the samples, checks and runs them
```

## Bytes on the home page

The block A on the home page is labelled with machine code from these functions:

- **the mint blocks** are `hello_add` from `Hello.Library`: `lea eax, [rdi + rsi]` assembles
  to `8D 04 37`, and `ret` to `C3`;
- **the teal blocks** are the first bytes of `sum_i32`, the freestanding template in
  [Writing NASM for AsmSdk](../guide/writing-nasm.md#templates), as assembled for Linux and
  macOS: `xor eax, eax` (`31 C0`), `test rsi, rsi` (`48 85 F6`), `jle` (`7E 0F`), then
  `movsxd r8, …` (`4C 63 …`).
