# The suite, class by class

What each class of `tests/AsmSdk.Tests` proves, what a machine needs to run all of it, the
fixture's helpers, the switches, and every skip reason the sources can give. Counts are from
the full run of 2026-11-26 (520 cases); `--list-tests` gives today's.

## Contents

- [Classes](#classes)
- [The mirrored kinds and the in-process projects](#the-mirrored-kinds-and-the-in-process-projects)
- [The fixture and its helpers](#the-fixture-and-its-helpers)
- [The test framework of the mirrored tests](#the-test-framework-of-the-mirrored-tests)
- [Switches](#switches)
- [Skip reasons](#skip-reasons)

## Classes

"Needs" lists what makes some of the class's cases skip where it is missing. A dash means the
class runs everywhere the toolchain is staged.

| Class | Cases | What it proves | Needs |
|---|---|---|---|
| `CrossPlatformTests` | 79 | One `.asmproj` for all eight RIDs (`tests/projects/Everywhere*`), the .NET project that references it, its package, the RID rules (ASM0011, ASM0020, ASM0024, ...); the machine runs its own RID's build in-process, the musl build on Alpine, the x64 build under emulation | Docker with Linux containers (amd64/arm64); x64 emulation (Windows on Arm, Rosetta) |
| `ProgramTests` | 57 | Asm programs: the libraries they link reach the output with the run paths that find them; `dotnet run` on the host, through WSL or Docker, with `-e` and launch profiles; publish; a .NET app starting one | a WSL distribution (Windows); Docker; SDK 10.0.300+ for `-e` |
| `ImplicitUsingsTests` | 56 | What every source gets without writing it (`asmsdk.inc`, `default rel`, `asmsdk-gnu.inc`, `.note.GNU-stack`, ...), per RID and assembler | - |
| `WebAssemblyTests` | 54 | browser-wasm and wasi-wasm modules (read by the suite's own wasm reader), run in Node and wasmtime; .NET wasm apps linking asm (ASM0054, ASM0055); the run launcher | Node; wasmtime; .NET's wasm-tools and wasi-experimental workloads on an SDK that builds net10.0 apps; Windows for the launcher's stop tests |
| `NativeLayoutTests` | 29 | `BinariesCopyPath`: where a .NET output keeps its asm natives, and that the program loads them, in every way .NET deploys | NativeAOT's platform linker for its AOT cases |
| `ApiTests` | 26 | PROTO lines: the metadata section of each object, the API file per RID | - |
| `ExampleTests` | 22 | The docs' samples: Crc32C (packages, unit tests, benchmark self-check, NuGet consumer, browser), WordCount, HexDump; the Wasm Demos bit for bit | Linux or WSL to run the Linux programs; Node; the wasm workloads for Crc32C.Browser |
| `ExampleGalleryTests` | 65 | The three screensavers and fourteen small programs that open the docs' Examples, the screensavers and the last five in files of their own (`ExampleGalleryTests.<Sample>.cs`): Colors (SQL in SQLite, and `tests/projects/VecCheck`: every length to 300 at the edge of a closed page), Postcard (its bytes, HTTP over a raw socket, the page's publish command against the Dockerfile, its container), Gears (its `check.mjs` in Node, the server's headers, the page in a headless Chrome or Edge over the DevTools protocol with WebGPU in software, and every quotation and link of its README, which is the docs page too), Live (the page's own suggestions swapped into the running program), Guard (its xunit project and its report), Cycles (the table; one generator run for four RIDs), Fibers (the package; Rain's 300th picture by hash; `tests/projects/FiberStress`), Silk (the script; `tests/projects/OrbitCheck` bit for bit), Flame (`flame.cs` on `tests/projects/FlameCheck`, whose calls are known, and on the shop), Sprint (the zip; the function against the sample's own `Chart.cs`, with the test as AWS; the C# function), Clear (`tests/projects/ClearCheck` byte for byte; ffmpeg itself), Tracer (the line it names; `tests/projects/TraceCheck` for every register), Turbo (its functions against FFmpeg's own in four published builds, a second of film in two of them, two cores started at once, and the docs' copies), Carry (the script on the freshly packed `AsmFoundation.Sdk.InlineAssembly`; the digits of a Fibonacci number computed in another way), the screensavers (`Screensavers/check.mjs` in Node: one thread against four to the last bit, and each world's rules; the server's files and headers; all three played in a browser that has a graphics chip; the pages' player, with a small page in the saver's place); and `ExampleGalleryTests.Pages.cs` for what runs at the top of their pages: each WebAssembly version against a reference of its own (`check.mjs` next to it), the pages' copies of the samples' files, the page's assembler for Live against the SDK byte for byte, and every live figure tried in one headless browser, from the Markdown's own markup, with `docs/` served as GitHub Pages does | Node, and Chrome, Chromium or Edge, for Gears; x64 .NET for Live, Cycles, Silk, Flame, Clear and Tracer (AVX2 for Cycles and Silk, no Mac for Tracer); Linux x64 itself, not WSL, for Sprint's functions, and Native AOT's linker for the C# one; an ffmpeg with frei0r for one of Clear's; Linux or WSL for Postcard and the Linux programs; Docker with Linux containers for the container; Node and the jsDelivr CDN for Turbo; Node, and a browser with a real graphics chip, for the screensavers; x64 emulation on the Arm machines for Rain and FiberStress |
| `ProjectRuleTests` | 18 | `tests/projects` that must build or fail with their code: NU1201/NU1202, the replaced settings ASM0100-ASM0112, ASM0003, ASM0025, ... | - |
| `StructTests` | 18 | STRUCT lines: constants for the assembler, structs for C# | - |
| `ScenarioFormatTests` | 17 | The `scenario.json` reader's own rules (stderr, absent, `{version}`, a typo is an error) | - |
| `ScenarioTests` | 19 | `tests/scenarios`, one case per scenario, named by its commands (the four `Chain*` journeys: package chains three levels deep in C#, F# and VB) | Docker running linux/amd64 for KvAsmClient |
| `BindingsTests` | 14 | The generated C# bindings of a referenced asm project | - |
| `ElfOutputTests` | 14 | The samples' ELF outputs read with the bundled llvm-readobj: types, SONAMEs, DT_NEEDED, interpreters, symbols, archives | - |
| `ToolTests` | 13 | `PackAsTool`: install and run an asm program as a .NET tool, here and in the glibc and musl .NET SDK containers | Docker running linux/amd64 |
| `PackageBindingsTests` | 11 | The bindings an asm package carries | - |
| `WarningSwitchTests` | 10 | `NoWarn`, `WarningsAsErrors`, `WarningsNotAsErrors` reaching NASM by warning name | - |
| `TemplateTests` | 10 | The `dotnet new` templates: layout, version stamp, every name form | the wasm workloads for the browser template's build |
| `IdeIntegrationTests` | 10 | What IDEs see: items, design-time builds, the fast up-to-date check | - |
| `PackTests` | 7 | The SDK and toolchain packs; every consumer pins the version under test | - |
| `PackageTests` | 6 | Packages of `.asmproj` projects: layout per target framework, dependencies, consumption | - |
| `DotnetAppTests` | 6 | A .NET program through a RID-agnostic class library: build, `-o`, publish, single file | - |
| `RunTests` | 6 | The samples' Linux programs and the .NET sample that P/Invokes them | Linux or WSL; Linux or Docker |
| `CallerTests` | 5 | Crc32C from C++, Python, Rust, Go and Zig through the generated header | each language's tools (C++ and Go callers: Linux or macOS) |
| `IncrementalBuildTests` | 4 | A no-change rebuild runs no tool; include files and extra inputs are dependencies | - |
| `CHeaderTests` | 4 | The C header written from PROTO and STRUCT lines; a C program compiles against it | a C compiler (Linux or macOS) |
| `DiagnosticsTests` | 3 | Assembler errors as MSBuild errors at file and line; the System toolchain's checks | - |
| `InteropTests` | 3 | The interop tour (`tests/projects/Interop`): every way C# calls an asm library, run natively | - |
| `InlineAssemblyTests` | 49 | `AsmFoundation.Sdk.InlineAssembly`, assembly inside C#: the package's files; two programs, the tour (`tests/projects/InlineTour`: a text in every place that C# has) and the corpus (`InlineCorpus`: 650 texts, one list of results for all machines), built and published in every way of .NET 8, 10 and 11; 300 random C# programs that have to compute the same with texts and in C# (`Infrastructure/RandomPrograms.cs`; `ASM_RANDOM_SEED` gives others); every mistake at its line (`InlineMistakes`); a library for others, incremental builds, one-file programs, other analyzers, test coverage under `dotnet-coverage`, the same program from two folders. "0 places called" is a part of each result: the texts stand inside .NET's machine code | the native linker for the Native AOT rows; runtime 8 or SDK 11 for their rows |
| `WatchTests` | 2 | `dotnet watch` builds, runs, and restarts on an `.inc` edit | SDK 10.0.300+ for hot-reload mode (`--no-hot-reload` before) |
| `ReproducibleBuildTests` | 1 | Two checkouts, two NuGet caches: byte-identical Release outputs for all eight RIDs | - |

## The mirrored kinds and the in-process projects

Added 2026-11-26, each named after the dotnet/sdk class it mirrors (`GivenThatWeWantTo...`
with `It_...` methods; `GivenA<Thing>` for tasks and the generator). Everything here runs in
parallel; the classes above run alone afterwards (`InPlaceCollection`).

| Where | Class | What it proves |
|---|---|---|
| `AsmSdk.Tests/TestFrameworkTests` | `GivenThatWeWantToCopyTestAssets` | a copy brings its reference closure (samples too), leaves bin/obj out, makes the root files' paths absolute, gives each row its own folder; a written project builds |
| `AsmSdk.Tests/Build` | `GivenThatWeWantToBuildACrossTargetedLibrary` | freestanding;libc side by side, the whole output tree pinned; `-f` builds one framework |
| | `GivenThatWeWantToBuildWithGlobalJson` | the four ways to name the SDK and its version; MSB4236 without one |
| | `GivenThatWeWantToSetPropertiesInDirectoryBuildProps` | RIDs and symbols from Directory.Build.props; a late AssemblyName (Directory.Build.targets) renames no output (found the split-name bug) |
| | `GivenThatWeWantToUseReplacedSettings` | each replaced setting alone: its code, ASM0108, its replacement |
| | `GivenThatWeWantDiagnosticsWhenTheToolchainCannotBeFound` | ASM0001, ASM0002, ASM0004 (placeholder tool files that cannot start), ASM0006 (`-p:AsmHostRid=osx-x64`) |
| | `GivenThatWeWantToBuildWithMultithreadedMSBuild` | an app with asm references builds under `-mt` (SDK 11) |
| | `GivenThatWeWantToShutDownTheBuildServers` | a two-RID build with node reuse on (`Command.Run`, not `DotnetIn`) leaves MSBuild processes running (SDK 10: `dotnet` nodes; SDK 11: the MSBuild server and its nodes, `MSBuild`), found by their `MSBUILDDEBUGCOMM` trace files; `dotnet build-server shutdown --msbuild` stops each, and the next build runs no tool. A private `MSBUILDNODEHANDSHAKESALT` confines it to the test's own processes, so it is safe on a shared machine (measured: another salt's shutdown leaves them running); never the plain command, which stops the machine's C# compiler server |
| | `GivenThatWeWantStableLlvmMcWarningCodes` | llvm-mc's `.fill` warning on a linux-arm64 `.s` has the code `mc-fill-size-truncated` in every build, at the source's own line and column; `NoWarn`, `-nowarn:`, `TreatWarningsAsErrors`, `WarningsAsErrors`, `-warnaserror:` and `WarningsNotAsErrors` act on it as on NASM's names (`AsmLogLlvmMcMessages` applies the properties); a warning made an error deletes the object, and a changed setting assembles again (incremental builds) |
| | `GivenThatWeWantToBuildASolutionWithPlatforms` | a `.slnx` with Any CPU, x64 and ARM64 platforms: x64 and ARM64 each build all four RIDs of the library into `bin/<Platform>/Release/freestanding/`, the app delivers every RID and runs where the platform is the host's architecture (found NETSDK1032 for the other architecture's RIDs) |
| | `GivenThatWeWantToReferenceAnAsmLibraryFromNetFramework` | net48 apps. A program's `PlatformTarget` names its RID on every build machine (AsmSdk's `_AsmConsumerRuntimeIdentifier`; .NET's own only on Windows, x64 and x86): x64 and ARM64 get that build's `add.dll` beside the app (PE machine checked) with no loader at C# 7.3; x86 and ARM stop with ASM0040 naming `win-x86` and `win-arm`; a library built for ARM64 takes the AnyCPU way, ASM0058 "a .NET Framework library built for ARM64". Only the default asserts per OS: ASM0040 (.NET's win-x86) on Windows, ASM0058 (AnyCPU) elsewhere. A `RuntimeIdentifier` (win-x64, win-arm64) puts the library in `bin/Release/net48/<rid>/` on every OS; AnyCPU with C# 9+ gets the generated loader and runs; C# 7.3 stops with ASM0058; `Prefer32Bit` throws the loader's "has no build that fits this process (a 32-bit process". The programs run on Windows only |
| | `GivenThatWeWantToReferenceAnAsmLibraryFromFSharpAndVisualBasic` | an F# and a VB app with a `ProjectReference` to an `.asmproj` build, deliver the template's six RIDs and print `add_ints(40, 2) = 42` |
| | `GivenThatWeWantToBuildWithVisualStudiosMSBuild` | Visual Studio's own MSBuild.exe (.NET Framework, what its Build runs) restores and builds an asm library and a `net10.0` C# app that runs. Windows, where `vswhere` finds MSBuild and an SDK of .NET 10 or later accepts it (`minimumMSBuildVersion`: VS 2022 17.14 takes SDK 10, SDK 11 needs VS 2026); skips with the versions otherwise |
| | `GivenThatWeWantToSilenceAnLlvmMcWarning` | llvm-mc's `.fill` warning has the same code in two builds, read from the output rather than named, and `NoWarn` with it silences the warning in a third (OB-2 until f7e895c, retired 2026-11-28) |
| | `GivenThatWeWantAnAnyCpuAppToTakeTheFittingBuild` | the owner's "all payloads delivered, a fit runs, no fit throws": a library without this machine's RID throws the loader's message naming the carried builds; `OptionalOnUnlistedRuntimes` keeps .NET's own exception; a portable app in `mcr.microsoft.com/dotnet/runtime:10.0-alpine` (musl) runs on the freestanding linux build and gets the message when the library has no linux build (Docker with Linux containers) |
| `AsmSdk.Tests/Clean` | `GivenThatWeWantToCleanAnAsmProject` | every RID's build cleaned; the C header and API file too |
| `AsmSdk.Tests/Rebuild` | `GivenThatWeWantToRebuildAnAsmProject` | Rebuild links again, and stays incremental after |
| `AsmSdk.Tests/Evaluation` | `GivenThatWeWantTheSdkDefaults`, `GivenThereAreDefaultItems` | TargetFramework, toolchain, ImplicitUsings, DefineConstants per configuration/framework/RID, an executable hidden from the managed SDK; default Compile and None items |
| `AsmSdk.Tests/Publish` | `GivenThatWeWantToPublishAnAsmLibrary` | the library alone per RID (cross publish, Release by default), every RID into `publish/<rid>/`, CopyToPublishDirectory rules, the PDB and CopyOutputSymbolsToPublishDirectory |
| | `GivenThatWeWantToPublishIncrementally` | a second publish runs no tool and copies nothing; a changed source is published |
| | `GivenThatWeWantToPublishATrimmedApp` | a trimmed NetLayout publish lists this RID's library in its own deps.json and loads it with the generated loader off (found the publish deps.json bug) |
| | `PublishItemsOutputGroupTests` | the output group names what publish copies: one RID's build, and the RID outer build, whose group lists every RID's files under `<rid>/`, exactly what its `dotnet publish` then writes |
| | `GivenThatWeWantThePublishItemsOfEveryRuntimeIdentifier` | the RID outer build's group of a library alone names `linux-x64/libadd.so` and `win-x64/add.dll`, nothing else (OB-1 until 3dc9096, retired 2026-11-28) |
| | `GivenThatWeWantToPublishAContainer` | `-t:PublishContainer -r linux-x64` and `linux-arm64` into an image archive (`ContainerArchiveOutputPath`): the asm library is in the image's app layer (the archive and each layer may be gzip); where Docker runs Linux containers, the image is loaded, run and removed (`asmsdk-test-<hash>` repository names) |
| `AsmSdk.Tests/Pack` | `GivenThatWeWantToPackAnAsmLibrary` | the nuspec metadata (license, readme, repository), IsPackable=false, Release by default, `--no-build` after a build, and before one ASM0057 naming the missing files, GeneratePackageOnBuild once and not with `-r` (found the pack-on-build race) |
| | `GivenThatWeWantToConsumeAnAsmPackage` | a static library packed for linux-x64 only (`Test.Mirror.Asm0060` in the shared feed), referenced by a win-x64 program: ASM0060. C#, F# and VB apps and libraries that take an asm package by version (chains): every RID's library under `runtimes/<rid>/native/`, the deps.json entries, the generated bindings compiled into C# only, the app runs |
| | `SolutionPackTests` | one package per packable project of a .slnx |
| `AsmSdk.Tests/Integration` | `GivenThatWeWantToPackAWrapperOfAnAsmPackage` | C#, F# and VB wrappers, packed both ways. Depending on the asm package: a nuspec dependency with `exclude="Build,Analyzers"`, no native file, the bindings compiled into a C# wrapper only; a C# app two levels up gets the asm package's `buildTransitive` and no bindings, and runs. Embedding the asm project (`PrivateAssets="all"` on the ProjectReference): every RID's library and a `buildTransitive` targets file inside, no dependency, the asm project never packed. Two wrappers that embed one library give the app one copy (its deps.json keeps the files under one of them), on publish too |
| | `GivenThatWeWantToConsumeAnAsmPackageThroughAChain` | three-level chains (asm, wrapper, library, app): 11 pairwise rows over the three levels' languages, the three hops (package or project) and the wrapper's shape; `It_keeps_its_rows_pairwise` recomputes the 123 pairs and refuses a row that is a known bug (`IsKnownBug`: OB-4; OB-3's combination is a row since its fix) |
| | `GivenThatWeWantToMoveBinariesThroughAChain` | `BinariesCopyPath=native/{rid}` on an app two packages down (C#, F#, VB): the files, deps.json `localPath`, the loader in C# only, a RID publish; a C# wrapper's layout on its asm ProjectReference reaches C#, F# and VB apps in one solution; an F# NativeAOT app cannot load a laid-out library (the documented limit, pinned) and runs without the layout |
| | `GivenThatWeWantToPublishTheEndOfAChain` | the app three packages above the asm library, in C# and F#, in six forms (RID, self-contained, single file, NativeAOT, trimmed, ReadyToRun): the library beside the app, the program runs from its folder, no warning |
| | `GivenThatWeWantToConsumeAChainFromEveryTargetFramework` | net8.0, net10.0 and net11.0 apps (skips that name the missing SDK or runtime); a wrapper packed for `net8.0;net10.0` (an assembly and a dependency group per framework) taken by an app of each; a netstandard2.0 wrapper with its own `DllImport` |
| | `GivenThatWeWantToTestThroughAChain` | `dotnet test` of an xunit v3 project two packages above the asm library: on Microsoft.Testing.Platform (`xunit.v3.mtp-v2`, the copy's global.json opted in) and on VSTest (`xunit.v3.mtp-off`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`), the asmnet template's pins; the test passes |
| | `GivenThatWeWantToServeFromAChain` | an ASP.NET Core minimal API on `http://127.0.0.1:0` answers its own HTTP request with the asm result, built and published |
| | `GivenThatWeWantToRunAWorkerFromAChain` | a worker service (`Microsoft.NET.Sdk.Worker`, Microsoft.Extensions.Hosting 10.0.1) prints the asm result and stops the host, built and published |
| | `GivenThatWeWantToManageChainVersionsCentrally` | a chain under `Directory.Packages.props` (`chain.ManageVersionsCentrally()`: no version on any reference; F# levels name FSharp.Core) restores and runs; transitive pinning (`PinVersion`) lifts the asm package two levels down to a second package of the same id (`NextVersion()`, answering 43) |
| | `GivenThatWeWantToLockAChain` | `restore --use-lock-file` of a two-RID app: `net10.0` lists the wrapper (Direct) and the asm package (Transitive); each RID section lists the asm package alone (the package with RID-specific assets); `--locked-mode --force` stops with NU1403 after the locked hash changes (without `--force`, restore no-ops) |
| | `GivenThatWeWantToFloatChainVersions` | a range on the wrapper's reference: kept in its package, the app resolves the lowest asm package (42); a floating `1.0.*-*`: the wrapper resolves the newest and packs that version, so the app gets it too (43) |
| | `GivenThatWeWantToMapChainSources` | a decoy `Chain.Asm` of the same version on an unmapped source listed first is never used (42, not 47); `dotnet package list --include-transitive` and `dotnet nuget why` trace the asm package through two levels |
| | `GivenThatWeWantToChainAnAsmStaticLibrary` | a static library package (archives under `native/<rid>/freestanding/`, nothing under `runtimes/`) linked by an asm library through a private `PackageReference` (its package: every RID, no dependency on the archive), then a C# wrapper and an app: no file of the static library reaches .NET, the app prints `core_add`'s sum |
| | `GivenThatWeWantToChainAnAsmProgram` | an asm program package (`runtimes/<rid>/native/chainprog[.exe]`), a C# library that finds it (deps.json folders, then the app's) and starts it, an app over the library: the exit status is the answer, built and RID-published |
| | `GivenThatWeWantToChainAFreestandingAndLibcPackage` | a `freestanding;libc` package (`runtimes/<rid>/nativeassets/netstandard1.0/` and `netstandard2.0/`): .NET apps get the libc build (`LIBC` makes it answer 142) by package and by project alike |
| | `GivenThatWeWantFSharpBindings` | the F# baseline (phase 9): tests/projects/NetBindingsFs calls ApiProto's six functions and NetStructsFs fills ApiStruct's structs (the C# twins' lines, sizes equal F#'s `sizeof`); each shape compiles (Files/Folders/Flat, Static/Instance, Virtual, Sealed, Public; a marker line of `Apiproto.g.fs` per shape); `ASM0150` for ProtectedInternal and SpanOverloads; a package carries `contentFiles/cs` and `contentFiles/fs` and an F# app calls the package's baseline, static and instance |
| | `GivenThatWeWantToEmbedAnAsmPackageInAWrapper` | a C# wrapper with `PrivateAssets="all"` on its asm `PackageReference`: its package carries every RID's library under `runtimes/<rid>/native/`, no dependency, and the app over it runs; a wrapper for `net8.0;net10.0` packs them once (no NU5118 under `TreatWarningsAsErrors`) (OB-3 until its fix, retired 2026-11-28) |
| | `GivenThatWeWantTheBindingsInANetStandardWrapper` | a `netstandard2.0` C# wrapper that names the bindings fails with `ASM0151` (library, origin, framework, what to do) beside C#'s `CS0400`, by package and by project; one that declares `namespace Chainadd` with its own `DllImport` builds without it (OB-6 until its fix, retired 2026-11-28) |
| | `OpenBugs.Integration.cs` **[OpenBugs]** | OB-4, OB-5, OB-7 and OB-8, below |
| `AsmSdk.Tasks.Tests` | `GivenAn<Task>` (18 tasks) | each task's results and logged codes, its I/O failures (ASM0008, 0026, 0041, 0042, 0045, 0050, 0052, 0061, 0070, 0082, 0135, 0144) and the codes only a task can raise: ASM0046 (`GivenAnAsmResolveNativeLayouts`, which also checks `AsmOptional`), ASM0048 (`GivenAnAsmLayOutProgramDependencies`), ASM0094 (`GivenAnAsmSelectRunTarget`, alone in `ProcessEnvironmentCollection` because it changes `PATH`), ASM0148 (`GivenAnAsmWritePackageBindings`); `GivenAnAsmWriteNativeLibraryLoader` also compiles the .NET Framework loader |
| | `GivenThatWeHaveAsmCodes` | every code well formed, documented (ranges count), one meaning per code (`SharedCodes`), asserted or listed in `Untested` with the reason (empty since 2026-11-27: all 85 asserted) |
| | `GivenThatWeHaveAPublicSurface` | the public targets, properties, item types, tasks and codes equal `Surface.Shipped.txt` |
| | `GivenThatWeHaveOpenBugs` | `[OpenBugs]` adds `Category=OpenBugs`; the file rule row by row (`OpenBugs.cs` and `OpenBugs.<Area>.cs`, ordinal); the tag appears only in those files, and every class there carries it |
| `AsmSdk.Bindings.Tests` | `GivenABindingsGenerator` | the attribute; the baseline and copies against `Approved/`; ASM0140, 0141, 0142, 0143, 0144, 0146, 0147 |
| `AsmSdk.InlineAssembly.Tests` | `GivenAnAsmText`, `GivenAnAsmAnalyzer`, `GivenATextForAnotherSystem`, `GivenATranslationToWriteDown`, `GivenAPlan` | assembly inside C# without a build: how a text is read, every mark with its place (`AnalyzerCases.cs`), the translations for Windows and ARM64 line by line (`TranslationCases.cs`), what the light bulb writes down (`WrittenDown.md`), which registers the values get |
| | `GivenACopy`, `GivenABuildStep`, `GivenMachineCode`, `GivenOtherAnalyzers` | the C# files that the compiler gets instead (`Copies.md`), the step's settings, methods as .NET's JIT writes them before and after a text is put into them (`MachineCode.md`), the warnings of the compiler and of other analyzers |
| | `GivenAnEditor`, `GivenTheDocumentation`, `GivenAPublicSurface` | light bulbs, completion and colors in Roslyn's own services; the guide's examples and tables, and Carry's lists, against the package; the package's names equal `Surface.Shipped.txt` |
| | `GivenAnUnavailableBindingsAnalyzer` | `ASM0151` below .NET 7 (an API file marked `AsmBindingsUnavailable`): at a using, a qualified call and a `global::` call, beside the compiler's error; the first unbound part of a namespace the project shares (`Acme.Native`); a class named alone; nothing where the project declares the names, for members of types or values, or without the mark; the generator leaves a marked file alone (no `ASM0147` at C# 7.3) |

### Known bugs (OpenBugs)

Failing on purpose, left out of CI (`--filter-not-trait "Category=OpenBugs"`). The ledger with
every row is in the catalog plan `asmsdk/plans/dotnet-integration.md`. Retired, so no longer
here: OB-1 (fixed by 3dc9096), OB-2 (fixed by f7e895c), OB-3 and OB-6 (fixed 2026-11-28;
see the CHANGELOG's Fixed), whose tests are regression tests in `Publish/`, `Build/` and `Integration/`
since 2026-11-28 (above).

| Id | File | Test | The bug |
|---|---|---|---|
| OB-4 | `AsmSdk.Tests/Integration/OpenBugs.Integration.cs` | `GivenThatWeWantAPrivateAsmReferenceInAnFSharpOrVisualBasicWrapper.It_runs_an_app_that_references_the_wrapper_in_the_same_solution` | an F# or VB wrapper's private asm ProjectReference: an app of the same solution gets the files without deps.json entries and no loader, `DllNotFoundException` |
| OB-5 | `AsmSdk.Tests/Integration/OpenBugs.Integration.cs` | `GivenThatWeWantAWrappersLayoutToReachItsPackageUsers.It_lays_out_the_asm_library_where_the_wrappers_package_reference_says` | a wrapper's `BinariesCopyPath` on its asm `PackageReference` does not reach the wrapper's package users (a bug or not: the owner's call) |
| OB-7 | `AsmSdk.Tests/Integration/OpenBugs.Integration.cs` | `GivenThatWeWantTheFSharpBindingsInANetStandardWrapper.It_compiles_the_bindings_or_says_why_it_cannot` | an F# `netstandard2.0` wrapper that names the bindings fails with F#'s `FS0039`, no ASM code (`ASM0151` is a C# analyzer's) |
| OB-8 | `AsmSdk.Tests/Integration/OpenBugs.Integration.cs` | `GivenThatWeWantToEmbedAnAsmProjectInAWrapperForTwoFrameworks.It_packs_the_libraries_once` | a `net8.0;net10.0` wrapper with a private asm `ProjectReference` stops its pack with NU5118 (six, under `TreatWarningsAsErrors`): each framework packs every library again |

## The fixture and its helpers

All in `tests/AsmSdk.Tests/Infrastructure`. Read the member's XML docs before using it: they
say why each exists.

| Helper | What it gives a test |
|---|---|
| `SdkUnderTest` (the assembly fixture) | `Dotnet(...)`: an MSBuild command with the test environment, `-nologo -nodeReuse:false` added. `DotnetCommand(...)`: a non-MSBuild command (`tool install`, `nuget`), arguments as given. `DotnetRun(project, options, args)`: `dotnet run` with the program's arguments after `--`, optionally with extra variables. `Once(name, step)`: a step several tests share, run once. `BuildTestProject(name, args)`. `SdkVersion()` and `DotnetRunPassesEnvironmentToBuild()` for band-dependent tests. `ReadElf`, `ReadObj` (the bundled llvm-readobj), `PackageEntries(nupkg)`. `Version`, `Tools`, `StagedRids`, `SamplesBuild`, `TestEnvironment` |
| `Repo` | `Root`, `Samples`, `TestProjects`, `Scenarios`, `Artifacts`, `HostRid`, `Sample(...)`, `TestProject(name)`, `TestProjectPath(...)`, `SdkVersion()` (the AsmFoundation.Sdk version), `Relative(path)` |
| `Command` | `Run` (both pipes read concurrently; killed with its process tree after `Timeout`, 20 minutes), `RunCommandLine` (a raw command line, for `.cmd` files), `RunWithInput`, `OnPath(name)`; a result's `Tail()` for messages |
| `LinuxRunner` | `RunExecutable`, `RunShell`, `RunDotnetSample`, `RunDotnetProgram`: Linux programs natively, through WSL or in Docker, by `ASMSDK_TEST_RUN` / `ASMSDK_TEST_DOTNET_RUN`, skipping with the reason when neither is there |
| `Scenario`, `ScenarioRunner` | The strict `scenario.json` reader (placeholders, command splitting, display names) and the runner: a fresh copy in `artifacts/scenarios/<Name>`, a .NET CLI home of its own, services in Docker, `SkipReason(scenario)` |
| `MachO`, `WasmBinary` | Readers of the suite's own: Mach-O run paths; wasm imports, exports, custom sections and records |

Before it builds the samples, the fixture puts the packages it has just packed into that cache
(`SeedNuGetCache`) and stops when the cache names another source for them. `samples/nuget.config`
takes `AsmFoundation.*` from nuget.org, so that a visitor's clone builds, and NuGet asks no source for
a version that its cache holds. A sample restored with any other cache gets the published SDK.

The test environment `SdkUnderTest` builds: `NUGET_PACKAGES=artifacts/test-nuget`, no
`MSBUILD*` variable of the host, `DOTNET_CLI_TELEMETRY_OPTOUT=1`, `DOTNET_NOLOGO=1`, and on
Windows `ProgramFiles(x86)` restored with the Visual Studio Installer on `PATH` (NativeAOT finds
its linker through `vswhere.exe`, which a suite started from Git Bash could not find).
`DotnetRun` and the scenarios add `MSBUILDDISABLENODEREUSE=1`.

## The test framework of the mirrored tests

In `tests/AsmSdk.Tests/Infrastructure/TestFramework`, modelled on dotnet/sdk's
Microsoft.NET.TestFramework:

| Piece | Use |
|---|---|
| `sdk.CopyTestAsset(name, identifier)` | a fresh copy of `tests/projects/<name>` under `artifacts/tests/<method>-<hash>/`, laid out like the repository, with every folder its project files point into (`../X`, `../../../samples/Y`) and the root files, their relative paths made absolute. `test.txt` in the folder names the test |
| `sdk.CreateTestProject(new TestAsmProject { ... }, identifier)` | a project written from code: Name, TargetFramework(s), OutputType, RuntimeIdentifiers, AssemblyName, Properties, Files (default: the asmlib template's add.asm and add.s), ReferencedProjects |
| `TestAsset` | `ProjectFolder`, `ProjectFile`, `Path(...)`, `Folder(...)`, `OutputFolder(configuration, framework, rid)`, `WithProjectChanges(xml => ...)`, `WithProperty`, `WithFile` (relative paths may climb: `../global.json`) |
| `BuildCommand`, `RebuildCommand`, `CleanCommand`, `RestoreCommand`, `PublishCommand`, `PackCommand` | `.Execute(args)` in the project's folder with the fixture's environment (`sdk.DotnetIn`) |
| `GetValuesCommand` | `GetValues(args)` for a property (split at `;`), `GetItems(args)` for an item type with metadata; restores first unless `Restore = false` |
| `ShouldPass`, `ShouldFail`, `ShouldReport(code)`, `ShouldNotReport`, `ShouldHaveStdOutContaining`, `ShouldNotHaveStdOutContaining` | checks of a result, chained; failures show the output's tail |
| `ShouldOnlyHaveFiles`, `ShouldHaveFiles`, `ShouldNotHaveFiles` | checks of a folder (relative paths, forward slashes) |
| `ConsumerProjects.WriteCSharp`, `WriteFSharp`, `WriteVisualBasic` | a console app of an asm library in that language, which prints `ConsumerProjects.Expected` (`add_ints(40, 2) = 42`). The C# one compiles at C# 7.3, so .NET Framework projects can use it unchanged; `properties` adds project properties (`PlatformTarget`, `LangVersion`, `Prefer32Bit`) |
| `TestDotnetProject` | a general C#, F# or VB project: Sdk (plain, `.Web`, `.Worker`), OutputType, TargetFramework(s), Properties, `References` (`TestReference.Project(...)`, `.Package(id, version, metadata)`), `Sources` in compile order (F# lists them as Compile items; VB gets an empty RootNamespace) |
| `sdk.CreateChain(identifier)` | a package chain (`ChainAsset`). `.AddAsm(name, offset, assemblyName)` adds the bottom; `.AddLibrary(name, language, [new("Asm", Hop.Package, Shape.Embedded, binariesCopyPath)])` and `.AddApp(...)` add the levels above, bottom-up. `.PackAll()` packs every non-app level into the chain's own feed, `.PackRequired()` only what its package hops need (a level some level takes by package, and what a packed level's pack makes a dependency); `.Build(app)` and `.RunBuilt(app)` build and run; `.Publish(app, PublishForm.NativeAot)` and `.RunPublished(...)` publish; `.Package(name)` reads a packed level (`NuGetPackage`: entries, nuspec, dependencies with `exclude`) |
| `chain.OutputFolder(name)`, `AssemblyFile(name)`, `NativePaths(asm, folder)`, `BindingsType(asm)`, `DepsLibrary(name)`, `AsmRids(asm)` | where a level's build goes; the paths each RID's library gets under a layout (`runtimes/{rid}/native`, `native/{rid}`, `""`); the bindings' type (`Chainadd.Add`); a package's deps.json key (`Chain.Asm/<version>`) |
| `BuildOutput` | `NativeFiles(folder, stem)` (every build of a library in a folder), `DepsNativeAssets(depsFile, library)` (runtimeTargets/native with `localPath`), `DepsLibrariesWithNative(depsFile, stem)` (which package delivered it), `TypeNames(assembly)` (System.Reflection.Metadata, nothing loaded), `ImportedPackageBuildFiles(projectFile, id)` (the package's build/buildTransitive files NuGet imported), `NativeFileName(stem, rid)` |
| `chain.ExpectedLine(app)` | what the app prints: `chain: <sum>`. The asm level returns `a + b + offset`, and each library's `Chain.<Name>.Api.Add` returns the sum of the levels it references, so it is 42 per path to an asm level with offset 0. C# calls an asm level through its generated bindings unless `useBindings: false`; F# and VB through a DllImport of their own |

Packing in a copy: the copies share the local feed and the NuGet cache, so a test that packs
gives its package a version, or a folder, of its own. Otherwise a parallel test's package of the
same name and version would serve stale content from the shared cache. A chain does this
itself: its feed is `<root>/feed` (mapped to `Chain.*` in the copy's nuget.config), and every
level is packed under `1.0.0-t<the test's hash>`. Measured 2026-11-28: with the version pinned
to `1.0.0`, the second of two chains printed the first chain's answer (`chain: 42` for 43).
Pack each level once per chain: a second pack under the same version stays unseen behind the
cache.

## Switches

Environment variables of the test process. An unknown value stops the run with the variable's
name and the values it takes.

| Variable | Values | Default | CI |
|---|---|---|---|
| `ASMSDK_TEST_RUN` | `auto`, `native`, `wsl`, `none` | `auto`: native on Linux, WSL on Windows when `wsl` is on PATH, else none | `native` on linux-x64, `none` elsewhere |
| `ASMSDK_TEST_DOTNET_RUN` | `auto`, `native`, `docker`, `none` | `auto`: native on Linux, Docker when it answers now with Linux containers, else none | the same value as `ASMSDK_TEST_RUN` |
| `ASMSDK_TEST_WASM_APPS` | `auto`, `required`, `none`, or the RIDs `browser-wasm` and `wasi-wasm` | `auto`: run the .NET wasm app tests, or skip with .NET's own reason | `required` on linux-x64 and win-x64 (they install the workloads), `auto` elsewhere |
| `ASMSDK_TEST_CALLERS` | `auto`, `required`, `none` | `auto`: run each caller whose tools are on PATH | `required` on linux-x64 |
| `ASMSDK_TEST_MSBUILD_LOGGING_ARGS` | an `MSBUILD_LOGGING_ARGS` value (MSBuild 18: `-bl`, `-check` only) | unset: nothing changes | unset |

`required` turns the skips of a path into failures, so a machine meant to prove that path can
never pass without running it.

## Skip reasons

Every `Assert.Skip` in the sources on 2026-11-26, grouped by what provides the missing thing.
`{...}` is filled in at run time.

| Missing | Reason text |
|---|---|
| Linux to run Linux programs | `No Linux to run the executables on (ASMSDK_TEST_RUN=none, or neither Linux nor WSL)`; `No WSL with a Linux distribution here` |
| Docker | `No Docker running Linux containers here`; `No Docker running linux/amd64 containers here`; `Docker here runs no {platform} containers (no emulation for that CPU)`; `No Linux, nor a running Docker with Linux containers, to run {assembly} on (...)`; a scenario's `{Name} needs Docker for its {service} service (...)`: not installed, not running, or Windows containers |
| x64 emulation | `{rid} runs no x64 build under emulation (Windows on Arm and Apple silicon do)`; `Rosetta 2 is not installed on this Mac` |
| A runtime for wasm | `No wasmtime on PATH to run WASI programs here (https://wasmtime.dev)`; `No Node on PATH to run ...` |
| A browser | `No Chrome, Chromium or Edge to open the page of Gears with here`; `No Chrome, Chromium or Edge to open the example pages with here`; `The page's first three gears agree. Its fourth was not tried, because the page says: {reason}` (the browser offers no WebGPU, not even its software one) |
| .NET's wasm build | `The dotnet on PATH ({version}) has no native WebAssembly build for {project}: ...` (the workloads, or an SDK whose workloads serve net10.0 apps); `ASMSDK_TEST_WASM_APPS=none` |
| NativeAOT | `this machine lacks NativeAOT's platform linker (https://aka.ms/nativeaot-prerequisites)` |
| A caller's tools | `No C compiler (cc) here, or a Windows machine: ...`; `No C++ compiler (c++) on PATH, ...`; `No Go, or no C compiler (cc) for cgo, on PATH, ...`; `No Zig on PATH`; `ASMSDK_TEST_CALLERS=none` |
| The SDK band | `SDK {version}'s dotnet run passes -e to no build, so the SDK cannot ... (it can from SDK 10.0.300 on)`; `SDK {version}'s dotnet watch refuses a project that is not .NET 6 or later in its hot reload mode; ...` |
| The OS | `The launcher is a program on Windows only; elsewhere a shell script execs the command`; `.NET Framework programs run only on Windows; the build above ran here` |
| A supported build machine | `AsmSdk builds no library for this machine ({rid})`, `... no program ...`, `... nothing ...`: a host the SDK has no toolchain for |

On 2026-11-26 the run on the owner's Windows 11 x64 PC (SDK 11.0.100) skipped 20:
- 15 .NET wasm app cases: 11.0.100's workloads serve net11.0 apps, and these are net10.0;
- 4 compiler cases: the C++ and Go callers and the C header's C program, which run on Linux and
  macOS only, and the Zig caller (no Zig installed);
- the x64-emulation case, which only Arm64 machines run.

CI skipped 12 (linux-x64) to 47 (osx-arm64) per machine. The 4 WSL cases of `ProgramTests` ran
on no CI machine.
