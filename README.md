<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/readme/byte-a-dark.svg">
    <img src="docs/images/readme/byte-a.svg" alt="AsmSdk" width="150" height="143">
  </picture>
</p>

<h1 align="center">AsmSdk</h1>

<p align="center">
  <strong>Enterprise-grade project, dependency and build management for assembly</strong><br>
  Build x64, ARM64 and WebAssembly assembly with dotnet build, projects on MSBuild and NuGet
</p>

<p align="center">
  <a href="https://github.com/AsmFoundation/AsmSdk/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/AsmFoundation/AsmSdk/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://www.nuget.org/packages/AsmFoundation.Sdk"><img alt="NuGet: AsmFoundation.Sdk" src="https://img.shields.io/nuget/v/AsmFoundation.Sdk.svg?label=AsmFoundation.Sdk"></a>
  <a href="https://asmfoundation.github.io/AsmSdk/"><img alt="Documentation" src="https://img.shields.io/badge/docs-asmfoundation.github.io%2FAsmSdk-06706d.svg"></a>
  <a href="docs/guide/platforms.md"><img alt="Platforms: 10 runtime identifiers" src="https://img.shields.io/badge/platforms-10%20RIDs-0e7490.svg"></a>
  <a href="docs/toolchain/index.md"><img alt="Toolchain: NASM 3.02, LLVM 23.1.5" src="https://img.shields.io/badge/toolchain-NASM%203.02%20%C2%B7%20LLVM%2023.1.5-0e7490.svg"></a>
  <a href="#security-review-with-claude-mythos"><img alt="Security review: Claude Mythos" src="https://img.shields.io/badge/security%20review-Claude%20Mythos-D97757.svg?logo=claude&logoColor=white"></a>
  <a href="LICENSE"><img alt="License: Apache-2.0" src="https://img.shields.io/badge/license-Apache--2.0-blue.svg"></a>
</p>

<p align="center">
  AsmSdk turns assembly into shared libraries, static libraries, programs and WebAssembly modules<br>
  for Windows, Linux and macOS on x64 and ARM64, with <code>dotnet build</code>. An <code>.asmproj</code> sits next to your<br>
  <code>.csproj</code>, shares code as versioned NuGet packages, and brings its own assembler and linker.
</p>

<p align="center">
  The compatibility target is <strong>the .NET SDK</strong>. An <code>.asmproj</code> takes .NET's own properties, items and<br>
  commands with their .NET meaning, and its tests mirror the .NET SDK's own kinds. When AsmSdk<br>
  and the .NET SDK differ, the .NET SDK is the source of truth and AsmSdk aligns.
</p>

## What is AsmSdk?

An `.asmproj` is to assembly what a `.csproj` is to C#, and AsmSdk is the MSBuild SDK behind it,
[`AsmFoundation.Sdk`](https://www.nuget.org/packages/AsmFoundation.Sdk) on NuGet. It is a product of
its own, part of the [AsmFoundation](https://github.com/AsmFoundation), for any assembly codebase
that wants the project, dependency and build management the .NET world takes for granted.

- **`dotnet build`** assembles and links it, for every platform it lists.
- **`ProjectReference` and `PackageReference`** share code between projects, with the same version
  resolution and transitive restore as any .NET project.
- **`dotnet pack`** turns it into a versioned NuGet package that assembly and .NET projects both
  consume.
- **It sits in the same solution** as the C# that calls it: a C# project that references it gets
  the library of the platform it runs on, and calls it through bindings the SDK writes.
- **`dotnet run`** starts a program, **`dotnet new`** creates projects, **`dotnet test`** runs their
  tests.

## How a build works

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/readme/build-dark.svg">
    <img src="docs/images/readme/build.svg" alt="How a build works: you write sources, include files and references; dotnet build restores the toolchain, assembles, links and writes the bindings; you get libraries, programs, WebAssembly modules and NuGet packages, used from .NET, C, C++, Python, Rust, Go, Zig and JavaScript" width="800">
  </picture>
</p>

## Features

- **Ten platforms from any machine** - Windows, Linux (glibc and musl) and macOS on x64 and ARM64,
  and WebAssembly for browsers and WASI: one `dotnet build` builds every one of them, on any build
  machine.
- **Nothing to install** - restore downloads the toolchain as a NuGet package (NASM 3.02, and LLVM
  23.1.5's `llvm-mc`, `lld`, `llvm-ar` and `llvm-readobj`), pinned by version and SHA-256; the SDK
  writes the C library stand-ins itself, so no sysroot or platform SDK is needed.
- **.NET's own project model** - `RuntimeIdentifiers`, `TargetFramework` (`freestanding` or `libc`),
  `OutputType`, `AssemblyName`, `DefineConstants`, `NoWarn`, `ImplicitUsings`, and the `Compile`,
  `None` and `NativeLibrary` items, each with its .NET meaning.
- **Generated bindings** - a `PROTO` line beside each `FUNCTION` gives C# and F# a typed API and C a
  header, checked against every platform's binary; a package carries them, so its consumers need no
  AsmSdk.
- **Assembly inside C#** (not released yet) - `asm = "add low, n; adc high, 0"` between two lines of
  C#, with C#'s variables by their names. One x64 text serves ARM64 too, and stands in the middle of
  .NET's machine code: see [the guide](docs/guide/inline-assembly.md).
- **Packages** - asm libraries are versioned NuGet packages with transitive restore, for asm and
  .NET projects alike; a portable .NET build gets every platform's library in
  `runtimes/<rid>/native/`.
- **Programs** - `dotnet run` starts them on this machine, through WSL, Docker or wasmtime;
  `dotnet publish` writes a folder per platform; `PackAsTool` makes a .NET tool.
- **Plug and play** - `dotnet new asmnet` makes a C# app, its asm library and xunit tests; `asmlib`,
  `asmexe`, `asmstatic`, `asmwasm` and `asmwasmapp` make one project each.
- **Exact, reproducible builds** - a rebuild without changes starts no tool, an edited include file
  reassembles only the sources that can include it, and Release builds are byte-identical in any
  folder.
- **IDEs** - Rider, Visual Studio and VS Code show an `.asmproj` like a `.csproj`; design-time builds
  never assemble, and IntelliSense knows the generated bindings.
- **Diagnostics with codes** - every SDK error has an `ASM` code and a reference entry, and NASM's
  and llvm-mc's warnings carry codes that `NoWarn` and `-warnaserror:` take.

## Languages

| Language | How it reaches an asm library | Example |
|---|---|---|
| **Assembly** | `.asmproj` projects that reference each other and ship as NuGet packages: NASM for x64, GNU syntax for ARM64, LLVM's for WebAssembly | [the samples](samples) |
| **C#, F#, Visual Basic**<br>First-class support | a `ProjectReference` or `PackageReference` brings each platform's library; C# and F# call it through the bindings the SDK writes from `PROTO` lines, Visual Basic through `<DllImport>` | [Crc32C.Net](samples/Crc32C.Net) |
| **C and C++** | the header the SDK writes, `<name>.h` | [C++](samples/callers/cpp) |
| **Python** | `ctypes`, or `cffi` reading the same header; a wheel that carries the library | [Python](samples/callers/python) |
| **Rust, Go, Zig** | their C FFI over the same libraries | [Rust](samples/callers/rust), [Go](samples/callers/go), [Zig](samples/callers/zig) |
| **JavaScript** | WebAssembly modules, in browsers, Node, Deno and Bun | [the Wasm Demos](https://asmfoundation.github.io/AsmSdk/demos/) |

## What it builds

| RID | Shared library | Static library | Program | C library (`libc`) |
|---|---|---|---|---|
| `win-x64`, `win-arm64` | `<name>.dll` + `<name>.dll.lib` | `<name>.lib` | `<name>.exe` | the Universal C Runtime |
| `linux-x64`, `linux-arm64` | `lib<name>.so` | `lib<name>.a` | `<name>` | glibc 2.34+ |
| `linux-musl-x64`, `linux-musl-arm64` | `lib<name>.so` | `lib<name>.a` | `<name>` | musl (Alpine) |
| `osx-x64`, `osx-arm64` | `lib<name>.dylib` | `lib<name>.a` | `<name>` (`libc` only) | libSystem |
| `browser-wasm` | `<name>.wasm` + `<name>.a` | `<name>.a` | none | none: `freestanding` |
| `wasi-wasm` | `<name>.wasm` + `<name>.a` | `<name>.a` | `<name>.wasm`, a WASI command | none: `freestanding` |

x64 code is NASM (`.asm`), ARM64 code GNU syntax (`.s`), and WebAssembly code LLVM's WebAssembly
assembly (`.wasm.s`). One x64 source serves every OS through `asmsdk.inc`, whose `FUNCTION` macro
exports a function the way each object format does.

## Security review with Claude Mythos

AsmSdk uses [Claude Mythos](https://www.anthropic.com/claude/mythos), Anthropic's model for cyber
defense, through Anthropic's
[Cyber Verification Program](https://support.claude.com/en/articles/14604842-cyber-verification-program),
to find vulnerabilities in its code and harden it against them.

## Wasm Demos

Six programs written by hand in WebAssembly assembly, built with AsmSdk, running in the page:
[try them](https://asmfoundation.github.io/AsmSdk/demos/).

<p align="center">
  <a href="https://asmfoundation.github.io/AsmSdk/demos/life.html"><img src="docs/images/cards/life.jpg" alt="Life, 16 million cells" width="262"></a>
  <a href="https://asmfoundation.github.io/AsmSdk/demos/ray.html"><img src="docs/images/cards/ray.jpg" alt="Ray-marched scene" width="262"></a>
  <a href="https://asmfoundation.github.io/AsmSdk/demos/swarm.html"><img src="docs/images/cards/swarm.jpg" alt="Particle swarm" width="262"></a>
  <br>
  <a href="https://asmfoundation.github.io/AsmSdk/demos/galaxy.html"><img src="docs/images/cards/galaxy.jpg" alt="Galaxy collision" width="262"></a>
  <a href="https://asmfoundation.github.io/AsmSdk/demos/cloth.html"><img src="docs/images/cards/cloth.jpg" alt="Cloth you can tear" width="262"></a>
  <a href="https://asmfoundation.github.io/AsmSdk/demos/fluid.html"><img src="docs/images/cards/fluid.jpg" alt="Fluid you stir" width="262"></a>
</p>

## Quick start

The templates make a whole solution: a C# app, the asm library it calls (x64 and ARM64) and xunit
tests.

```sh
dotnet new install AsmFoundation.Templates
dotnet new asmnet -n Demo
cd Demo
dotnet test
dotnet run --project Demo.App
```

### How it works

`global.json`, next to your solution:

```json
{ "msbuild-sdks": { "AsmFoundation.Sdk": "0.5.0" } }
```

`Hello/Hello.asmproj` and `Hello/hello.asm`:

```xml
<Project Sdk="AsmFoundation.Sdk">
  <PropertyGroup>
    <AssemblyName>hello</AssemblyName>
    <RuntimeIdentifiers>win-x64;linux-x64;osx-x64</RuntimeIdentifiers>
  </PropertyGroup>
</Project>
```

```nasm
PROTO int32_t hello_add(int32_t a, int32_t b)
FUNCTION hello_add, 2
    lea     eax, [ARG1 + ARG2]  ; rcx + rdx on Windows, rdi + rsi elsewhere
    RETURN
ENDFUNCTION
```

```sh
dotnet build Hello
```

```text
Hello -> Hello/bin/Debug/freestanding/win-x64/hello.dll
Hello -> Hello/bin/Debug/freestanding/linux-x64/libhello.so
Hello -> Hello/bin/Debug/freestanding/osx-x64/libhello.dylib
```

A C# app that references it calls the binding the SDK writes from the `PROTO` line:

```xml
<ProjectReference Include="../Hello/Hello.asmproj" />
```

```csharp
Console.WriteLine(Hello.Hello.HelloAdd(40, 2));   // 42
```

The [getting started guide](https://asmfoundation.github.io/AsmSdk/guide/getting-started.html)
builds a library, a program and a C# caller for eight platforms.

## Limits

- **x64 code is NASM, ARM64 code GNU syntax, WebAssembly code LLVM's WebAssembly assembly.** One x64
  file serves every OS through `asmsdk.inc`; ARM64 shares one calling convention across the three
  OSes.
- **WebAssembly is `freestanding`,** and its sources take no `STRUCT` lines.
- **libc programs need glibc 2.34+** on glibc Linux: that is when the `pthread_*` and `dl*`
  functions moved into `libc.so.6`.
- **macOS has no freestanding programs** (Apple supports no static executables): a macOS program is
  `libc` (`ASM0015`). Freestanding libraries are fine.
- **Build machines without a toolchain package** (Intel Macs, Alpine) use `AsmToolchain=System` with
  their own `nasm`, `llvm` and `lld` (`ASM0006`).
- **Each machine runs its own platform's outputs,** plus the x64 ones under emulation on Windows on
  Arm and Apple silicon; Linux outputs built elsewhere run in WSL or a container.

## Development

Only the .NET SDK (10 or 11, both supported) is needed:

```sh
dotnet run toolchain/fetch.cs -- --rid win-x64                                  # or win-arm64, linux-x64, linux-arm64, osx-arm64: stages the tools
dotnet test --project tests/AsmSdk.Tasks.Tests/AsmSdk.Tasks.Tests.csproj        # the MSBuild tasks in-process, the ASM code registry, the SDK's surface: seconds
dotnet test --project tests/AsmSdk.Bindings.Tests/AsmSdk.Bindings.Tests.csproj  # the bindings generator against approved sources: seconds
dotnet test --project tests/AsmSdk.InlineAssembly.Tests/AsmSdk.InlineAssembly.Tests.csproj  # assembly inside C#, read, checked and translated: a minute
dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj                    # packs, builds the samples and test projects, checks and runs them
dotnet run tests/qa/delivery-matrix.cs                                          # before a release: every delivery path, RID and layout
```

The test projects mirror the .NET SDK's own: in-process tests of the tasks, the bindings generator
and assembly inside C#, and end-to-end kinds (`Build/`, `Clean/`, `Rebuild/`, `Evaluation/`, `Publish/`, `Pack/`)
whose tests each build their own copy of a project, in parallel. CI builds the toolchain on each of
the five build machines, then runs the four projects on each: Windows x64 and Arm, Linux x64 and
ARM64, and Apple silicon, so every platform's outputs run natively somewhere. Releases are tags:
`vX.Y.Z` publishes to nuget.org through trusted publishing
([release.yml](.github/workflows/release.yml)).

Known bugs that are not fixed yet are tests too: each asserts the right behavior, fails, and carries
`[OpenBugs]` in an `OpenBugs.<Area>.cs` file of its kind's folder. CI leaves them out with
`--filter-not-trait "Category=OpenBugs"`, and `--filter-trait "Category=OpenBugs"` runs only them. A
fix removes the attribute, and the test stays as a regression test.

[`tests/scenarios`](tests/scenarios) holds whole small repositories, one per folder: a `.slnx` with
`.csproj` and `.asmproj` projects, and a `scenario.json` that lists the commands to run on it
(`dotnet build`, `run`, `test`, `publish`, `pack`, `tool install`, the programs they produce) and
what each must print and leave. One scenario runs alone with
`dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj --filter-trait "Scenario=<Name>"`. See
[Scenario tests](https://asmfoundation.github.io/AsmSdk/ecosystem/scenarios.html).

[`tests/qa/delivery-matrix.cs`](tests/qa/delivery-matrix.cs) is the delivery QA for .NET consumers,
run by hand before a release rather than in CI, because its Linux cases need Docker (and QEMU for
ARM64). It builds and publishes every way a .NET project gets an asm library, for every RID and
`BinariesCopyPath` layout, checks each output's files, object format and `deps.json`, and runs the
programs where the machine can.

## Documentation

The documentation site, [asmfoundation.github.io/AsmSdk](https://asmfoundation.github.io/AsmSdk/):

- **Start here** -
  [What is AsmSdk](https://asmfoundation.github.io/AsmSdk/guide/index.html) ·
  [Getting started](https://asmfoundation.github.io/AsmSdk/guide/getting-started.html) ·
  [The `.asmproj` reference](docs/asmproj.md)
- **Guides** -
  [Projects](https://asmfoundation.github.io/AsmSdk/guide/projects.html) ·
  [Platforms](https://asmfoundation.github.io/AsmSdk/guide/platforms.html) ·
  [Writing NASM](https://asmfoundation.github.io/AsmSdk/guide/writing-nasm.html) ·
  [WebAssembly](https://asmfoundation.github.io/AsmSdk/guide/webassembly.html) ·
  [Runtimes and linking](https://asmfoundation.github.io/AsmSdk/guide/runtimes-and-linking.html) ·
  [References and packages](https://asmfoundation.github.io/AsmSdk/guide/references-and-packages.html) ·
  [Programs](https://asmfoundation.github.io/AsmSdk/guide/programs.html) ·
  [The dotnet CLI](https://asmfoundation.github.io/AsmSdk/guide/dotnet-cli.html) ·
  [Calling assembly from .NET, Python and C](https://asmfoundation.github.io/AsmSdk/guide/interop.html) ·
  [Assembly inside C#](https://asmfoundation.github.io/AsmSdk/guide/inline-assembly.html) ·
  [.NET languages and package chains](https://asmfoundation.github.io/AsmSdk/guide/dotnet-languages-and-chains.html) ·
  [IDEs](https://asmfoundation.github.io/AsmSdk/guide/ides.html) ·
  [CI and releases](https://asmfoundation.github.io/AsmSdk/guide/ci-and-release.html) ·
  [Extending the build](https://asmfoundation.github.io/AsmSdk/guide/extending.html) ·
  [Troubleshooting](https://asmfoundation.github.io/AsmSdk/guide/troubleshooting.html)
- **[Examples](https://asmfoundation.github.io/AsmSdk/examples/index.html)** -
  [a world of 33 million grains](https://asmfoundation.github.io/AsmSdk/examples/pixels.html) ·
  [a million of the undead at a wall](https://asmfoundation.github.io/AsmSdk/examples/horde.html) ·
  [a painting in which a million soldiers fight](https://asmfoundation.github.io/AsmSdk/examples/war.html) ·
  [an effect for ffmpeg](https://asmfoundation.github.io/AsmSdk/examples/clear.html) ·
  [a faster ffmpeg.wasm](https://asmfoundation.github.io/AsmSdk/examples/turbo.html) ·
  [a profiler inside .NET](https://asmfoundation.github.io/AsmSdk/examples/flame.html) ·
  [a function for SQLite](https://asmfoundation.github.io/AsmSdk/examples/colors.html) ·
  [a website in one file](https://asmfoundation.github.io/AsmSdk/examples/postcard.html) ·
  [a function for AWS Lambda](https://asmfoundation.github.io/AsmSdk/examples/sprint.html) ·
  [the whole computer from a web page](https://asmfoundation.github.io/AsmSdk/examples/gears.html) ·
  [a picture of where every number goes](https://asmfoundation.github.io/AsmSdk/examples/tracer.html) ·
  [code that changes while it runs](https://asmfoundation.github.io/AsmSdk/examples/live.html) ·
  [a test that catches lost registers](https://asmfoundation.github.io/AsmSdk/examples/guard.html) ·
  [assembly written by C#](https://asmfoundation.github.io/AsmSdk/examples/cycles.html) ·
  [new words from a package](https://asmfoundation.github.io/AsmSdk/examples/fibers.html) ·
  [an engine for a C# script](https://asmfoundation.github.io/AsmSdk/examples/silk.html) ·
  [assembly between two lines of C#](https://asmfoundation.github.io/AsmSdk/examples/carry.html)
- **Examples in depth** -
  [Crc32C](https://asmfoundation.github.io/AsmSdk/examples/crc32c.html) ·
  [Shipping to .NET through NuGet](https://asmfoundation.github.io/AsmSdk/examples/nuget-for-dotnet.html) ·
  [Testing and measuring from C#](https://asmfoundation.github.io/AsmSdk/examples/testing-and-benchmarks.html) ·
  [Crc32C from C++, Python, Rust, Go and Zig](https://asmfoundation.github.io/AsmSdk/examples/callers.html) ·
  [WordCount](https://asmfoundation.github.io/AsmSdk/examples/wordcount.html) ·
  [HexDump](https://asmfoundation.github.io/AsmSdk/examples/hexdump.html) ·
  [the Wasm Demos](https://asmfoundation.github.io/AsmSdk/demos/)
- **For AI tools** -
  [llms.txt](https://asmfoundation.github.io/AsmSdk/llms.txt) ·
  [llms-full.txt](https://asmfoundation.github.io/AsmSdk/llms-full.txt) ·
  [the asmsdk plugin for Claude Code](https://asmfoundation.github.io/AsmSdk/ecosystem/claude-code.html)

## License

[Apache-2.0](LICENSE). The toolchain packages and the one for assembly inside C# also contain NASM
(BSD-2-Clause) and LLVM's tools (Apache-2.0 WITH LLVM-exception); see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Related AsmFoundation projects

- [HttpAsm](https://github.com/AsmFoundation/HttpAsm) - an HTTP and networking library in assembly,
  built with AsmSdk
- [KvAsm](https://github.com/AsmFoundation/KvAsm) - a gRPC key-value server in assembly
- [GrpcAsm](https://github.com/AsmFoundation/GrpcAsm) - a gRPC server and client in assembly
- [AsmClaudeMarketplace](https://github.com/AsmFoundation/AsmClaudeMarketplace) - the asmsdk
  plugin, which teaches Claude Code the SDK
- [AsmFoundation](https://asmfoundation.github.io) - Free Open Source Assembly Software
