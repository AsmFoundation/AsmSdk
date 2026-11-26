# Getting started

This page builds three things:

1. a shared library written in assembly, for eight platforms;
2. a program that prints through the C library, for the same eight;
3. a C# program that calls the library through the bindings the SDK writes, and runs on any
   of them.

All three go in one solution, built with `dotnet build`.

**The quick way:** the same solution, with tests, comes from a template:

```sh
dotnet new install AsmFoundation.Templates
dotnet new asmnet -n Demo          # a C# app, the asm library it calls, and xunit tests
cd Demo
dotnet run --project Demo.App      # add_ints(40, 2) = 42
dotnet test
```

`asmlib`, `asmexe` and `asmstatic` create one project each: a shared library, a program, a
static library. Their projects list no `RuntimeIdentifiers`, so they build for the machine
building them (`win-x64` on Windows x64, `osx-arm64` on an Apple silicon Mac) until you list
the platforms to ship; a portable publish or a pack that would carry one platform only warns
`ASM0013`. See [Projects](projects.md#templates) for the templates' options. The steps below
build the same things by hand.

## What you need

- **The .NET 10 or .NET 11 SDK.** AsmSdk supports both, every .NET 10 band included: its CI
  builds and tests with SDK 10.0.4xx and 11.0.100, and the test suite has also been run with
  10.0.101. A few CLI features depend on the band (`dotnet run -e` through wasmtime, WSL and
  Docker from 10.0.300 on; `dotnet watch` needs `--no-hot-reload` before 10.0.300): see
  [The dotnet CLI](dotnet-cli.md).
- **A build machine with a bundled toolchain:** Windows (x64 or Arm64), Linux (x64 or ARM64,
  glibc) or an Apple silicon Mac. For anything else, see
  [supported build machines](../toolchain/index.md#supported-build-machines).

You don't install an assembler or a linker: restore downloads them. Every build machine builds
for all eight platforms (and for [WebAssembly](webassembly.md)). What it can *run* is its own platform's build, plus the x64 builds
under emulation on Windows on Arm and on Apple silicon (Rosetta 2).

## 1. Name the SDK

Create `global.json` next to where your solution will be:

```json
{ "msbuild-sdks": { "AsmFoundation.Sdk": "0.4.0" } }
```

MSBuild resolves `<Project Sdk="AsmFoundation.Sdk">` through this entry, from nuget.org.

A project can also name the version itself, on its first line, and then needs no `global.json`:

```xml
<Project Sdk="AsmFoundation.Sdk/0.4.0">
```

That version wins over `global.json`'s. It suits a project that stands alone, or is copied
between repositories; the templates write projects this way, as Microsoft's own
`dotnet new mstest --sdk` writes `Sdk="MSTest.Sdk/4.2.3"`. `global.json` suits a solution with
several asm projects: one line to change on an upgrade. Either way the version is exact:
MSBuild's NuGet SDK resolver takes no `*`, range or `latest` (measured: each fails with "no
version specified").

## 2. A shared library

`Hello/Hello.asmproj`:

```xml
<Project Sdk="AsmFoundation.Sdk">
  <PropertyGroup>
    <AssemblyName>hello</AssemblyName>
    <RuntimeIdentifiers>win-x64;win-arm64;linux-x64;linux-arm64;linux-musl-x64;linux-musl-arm64;osx-x64;osx-arm64</RuntimeIdentifiers>
  </PropertyGroup>
</Project>
```

`Hello/hello.asm`, the x64 code:

```nasm
PROTO int32_t hello_add(int32_t a, int32_t b)
FUNCTION hello_add, 2
    lea     eax, [ARG1 + ARG2]  ; rcx + rdx on Windows, rdi + rsi elsewhere
    RETURN
ENDFUNCTION
```

`Hello/hello.s`, the ARM64 code:

```asm
PROTO int32_t hello_add(int32_t a, int32_t b)
FUNCTION hello_add
    add     w0, w0, w1          // the same registers on Windows, Linux and macOS
    ret
ENDFUNCTION hello_add
```

Build it:

```sh
dotnet build Hello/Hello.asmproj
```

The first build restores `AsmFoundation.Sdk` and the toolchain package for your machine.
It then builds each platform into its own folder:

```text
Hello/bin/Debug/freestanding/win-x64/hello.dll
Hello/bin/Debug/freestanding/win-arm64/hello.dll
Hello/bin/Debug/freestanding/linux-x64/libhello.so
Hello/bin/Debug/freestanding/linux-arm64/libhello.so
Hello/bin/Debug/freestanding/linux-musl-x64/libhello.so
Hello/bin/Debug/freestanding/linux-musl-arm64/libhello.so
Hello/bin/Debug/freestanding/osx-x64/libhello.dylib
Hello/bin/Debug/freestanding/osx-arm64/libhello.dylib
```

A Windows DLL also gets its import library, `hello.dll.lib`, for native code that links it, and in
Debug its `hello.pdb`. Next to the platform folders, `hello.api.json` records the `PROTO` line,
which the C# bindings come from (step 4), and `hello.h` declares the function for C.

- **The properties are .NET's own.** `AssemblyName` names the output, as it names a
  `.csproj`'s DLL; each OS adds its own prefix and extension. `RuntimeIdentifiers` lists the
  platforms, by .NET's runtime identifiers. A project lists the ones its code supports. A
  project that lists none is built for what its referencing projects ask for, or for the
  build machine's own.
- **The target framework is `freestanding`** when the project sets none: the code links no
  C library. It is the `freestanding` folder in the output path, as `net10.0` is in a
  `.csproj`'s.
- **The file name picks the platforms.** Every `*.asm` and `*.s` in the project folder is a
  source, the way every `*.cs` is compiled in a `.csproj`. `.asm` files are NASM, and build
  the x64 platforms. `.s` files are GNU syntax, assembled by `llvm-mc`, and build the ARM64
  ones. A qualifier narrows a file further (`hello.linux.asm`, `hello.win-arm64.s`): see
  [Sources per platform](platforms.md#sources-per-platform).
- **`asmsdk.inc` and `asmsdk-gnu.inc` are the platform layer,** which `ImplicitUsings` (on
  by default) puts in front of every source, with `default rel` and, on Linux, the
  `.note.GNU-stack` section. `FUNCTION` declares and exports a function the way each OS does.
  In x64 code, `ARG1` and `ARG2` are the first two argument registers of the OS being built.
  ARM64 needs no such names: all three OSes pass arguments in `x0`-`x7`.
- **`PROTO` is the function's C prototype.** The SDK checks it against the `FUNCTION` on every
  platform, and every platform must declare the same.
- **A second `dotnet build` with no changes runs no tool at all.**

> [!TIP]
> `default rel` and the Linux-only `.note.GNU-stack` matter more than they look, which is why
> the SDK writes them for you. They are two of the rules in
> [Writing NASM for AsmSdk](writing-nasm.md): the first decides whether code links into a
> shared library, and the second whether it assembles for macOS.

## 3. A program

`HelloApp/HelloApp.asmproj`:

```xml
<Project Sdk="AsmFoundation.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>libc</TargetFramework>
    <AssemblyName>hello-app</AssemblyName>
    <RuntimeIdentifiers>win-x64;win-arm64;linux-x64;linux-arm64;linux-musl-x64;linux-musl-arm64;osx-x64;osx-arm64</RuntimeIdentifiers>
  </PropertyGroup>
</Project>
```

`HelloApp/main.asm`: an ordinary C `main` that prints a line with `puts`.

```nasm
extern puts

section .rodata
message:    db "hello from assembly", 0

section .text
FUNCTION main                       ; int main(void)
    sub     rsp, SHADOW_SPACE + 8   ; rsp 16-aligned for the call, plus Windows' shadow space
    lea     ARG1, [message]
    call    puts PLT
    add     rsp, SHADOW_SPACE + 8
    xor     eax, eax                ; exit status 0
    RETURN
ENDFUNCTION
```

`HelloApp/main.s`: the same program for ARM64.

```asm
RODATA
message:    .asciz "hello from assembly"

FUNCTION main                       // int main(void)
    stp     x29, x30, [sp, #-16]!   // save the frame pointer and the return address
    mov     x29, sp
    ADDRESS x0, message
    CALL    puts
    mov     w0, #0                  // exit status 0
    ldp     x29, x30, [sp], #16
    ret
ENDFUNCTION main
```

`dotnet build HelloApp/HelloApp.asmproj` writes `HelloApp/bin/Debug/libc/<rid>/hello-app`
(`hello-app.exe` on Windows). Each one is linked against its platform's C library: the
Universal C Runtime on Windows, glibc or musl on Linux, libSystem on macOS. Run the one for
your machine:

```sh
./HelloApp/bin/Debug/libc/win-x64/hello-app.exe      # Windows x64
./HelloApp/bin/Debug/libc/osx-arm64/hello-app        # Apple silicon
./HelloApp/bin/Debug/libc/linux-x64/hello-app        # Linux x64
```

**From Windows, the Linux build runs in a container.** Files built on Windows have no execute
bit, so set it first:

```sh
docker run --rm -v "$PWD:/w" -w /w mcr.microsoft.com/dotnet/runtime:10.0 \
  sh -c 'chmod +x HelloApp/bin/Debug/libc/linux-x64/hello-app && ./HelloApp/bin/Debug/libc/linux-x64/hello-app'
```

**Or let `dotnet run` do it:** `dotnet run --project HelloApp` builds the program and runs the
build for this machine, and `dotnet run --project HelloApp -r linux-x64` runs a Linux build
through WSL or in Docker. `dotnet publish` writes one folder per RID, and `PackAsTool` packs
the program as a .NET tool. See [Programs](programs.md).

- **`SHADOW_SPACE`** is 32 on Windows and 0 elsewhere. An x64 call needs `rsp` 16-byte aligned,
  and on Windows the caller also reserves 32 bytes above the return address for the callee.
  `puts PLT` calls through the PLT on Linux, and is a plain call elsewhere.
- **`ADDRESS` and `CALL`** spell an address and a call the way the OS's object format wants
  them. Mach-O, for one, names C functions with a leading underscore.
- **A `freestanding` program** links no C library and talks to the OS itself: system calls on
  Linux, kernel32 on Windows. macOS supports no programs without libSystem. See
  [Runtimes and linking](runtimes-and-linking.md) and
  [the C library per platform](platforms.md#the-c-library-per-platform).

## 4. Call it from C#

`App/App.csproj`: a normal console app with a `ProjectReference` to the assembly project.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="../Hello/Hello.asmproj" />
  </ItemGroup>
</Project>
```

`App/Program.cs`:

```csharp
Console.WriteLine(Hello.Hello.HelloAdd(40, 2));
```

`Hello.Hello.HelloAdd` is the binding the SDK writes from the `PROTO` line: the namespace is
the library's name, the class the source file's, the method the function's, in PascalCase.
Nothing is declared by hand. The same call written by hand, for a library without `PROTO`
lines, is a `[LibraryImport]` (see [Calling assembly from .NET](interop.md)):

```csharp
internal static partial class Native
{
    // "hello": hello.dll on Windows, libhello.so on Linux, libhello.dylib on macOS
    [LibraryImport("hello", EntryPoint = "hello_add")]
    internal static partial int HelloAdd(int a, int b);
}
```

**What the reference does:**

- it builds `Hello` first, for each of its platforms;
- it writes the C# bindings of `Hello`'s `PROTO` lines into the app's compilation (see
  [Generated bindings](interop.md#generated-bindings));
- it copies each platform's library into `runtimes/<rid>/native/` beside `App.dll`, and lists
  them in `App.deps.json`, on build and on `dotnet publish`. The .NET host loads the one for
  the machine it runs on, as it does for a NuGet package's native libraries;
- it adds no assembly reference.

A build for one platform (`dotnet publish -r linux-arm64`, or a `RuntimeIdentifier` in the
`.csproj`) gets that platform's library alone, copied beside `App.dll`, and NuGet's RID rules
pick it. See [Calling assembly from .NET](interop.md#net-in-the-same-solution). To keep the
libraries somewhere else, such as `native/<rid>/`, set `BinariesCopyPath` on the reference
([Where the binaries go](interop.md#where-the-binaries-go-binariescopypath)).

**Running it** works on any of the eight platforms:

```sh
dotnet run --project App
```

It prints `42`. From Windows, the Linux build runs in a container as well:

```sh
docker run --rm -v "$PWD:/w" -w /w mcr.microsoft.com/dotnet/runtime:10.0 dotnet App/bin/Debug/net10.0/App.dll
```

## 5. One solution

`App.slnx`:

```xml
<Solution>
  <Project Path="Hello/Hello.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129" />
  <Project Path="HelloApp/HelloApp.asmproj" Type="13B669BE-BB05-4DDF-9536-439F39A36129" />
  <Project Path="App/App.csproj" />
</Solution>
```

- **The `Type` GUID is required.** It is the generic MSBuild project type. Without it,
  `dotnet build App.slnx` fails with `MSB4025 … ProjectType '' not found`.
- **`dotnet sln App.slnx add Hello/Hello.asmproj` writes it for you.** The SDK names the
  project type (`DefaultProjectTypeGuid`), and the CLI writes the `Type` above itself.
- **`dotnet add reference` still refuses an `.asmproj`** ("incompatible targeted
  frameworks"): the CLI parses the `TargetFramework` text and doesn't know NuGet's aliases
  (`freestanding`, `libc`), reported as
  [dotnet/sdk#57317](https://github.com/dotnet/sdk/issues/57317). Write the `ProjectReference`
  line as in step 4.

`dotnet build App.slnx` now builds everything.

## Next steps

- [Platforms and runtime identifiers](platforms.md): which file builds which platform, the
  calling-convention macros, exports, and the C library of each OS.
- [Examples](../examples/index.md): complete programs built the same way: a CRC-32C library
  with hardware paths for x64 and ARM64, called from C# and shipped through NuGet; a `wc` on
  glibc; an `xxd` without libc.
- [Projects](projects.md): output kinds, include folders, defines and configurations.
- [References and packages](references-and-packages.md): share a library between
  projects, or as a NuGet package by version.
- [The Claude Code plugin](../ecosystem/claude-code.md): `new_asmproj.py` scaffolds
  any of the projects above, and `check_asmproj.py` lints them.
