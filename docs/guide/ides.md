# IDEs

An `.asmproj` opens in Rider and Visual Studio next to `.csproj` projects in the same solution,
and the IDE shows it the way it shows a `.csproj`: its files, by folder, with a build action
each. VS Code shows its files in its own Explorer, while the C# Dev Kit lists it as not
supported ([below](#per-ide)). Building from the IDE runs the same `dotnet build` targets as the
command line.

| What the IDE shows | Item type | Default |
|---|---|---|
| `.asm` and `.s` sources | `Compile` | `**/*.asm;**/*.s` (`EnableDefaultCompileItems`) |
| `.inc` include files, and every other file: a linker version script, a C header, a README | `None` | `**/*` minus the sources (`EnableDefaultNoneItems`) |

`bin/`, `obj/`, the project file and the other `DefaultItemExcludes` are never items, exactly as
in a `.csproj`.

> **Before 0.2.0** an `.asmproj` looked empty in Rider and Visual Studio, and opening a solution
> assembled and linked every asm project. 0.2.0 fixed both; the sections below say how.

## Why the files show

IDEs build their project tree from MSBuild items, but only from item types they know: their
built-in ones (`Compile`, `None`, `Content`, `EmbeddedResource`, …) and the names listed in the
project's `AvailableItemName` items. The sources are `Compile` items and the include files
`None` items, so every IDE shows them without being told, and the **Build Action** says
`Compile`, as for C#. 0.2.0 and 0.3.0 used item types of their own (`AsmSource`, `AsmInclude`)
and had to declare them as `AvailableItemName` items.

No C# engine compiles them as C#, measured before the switch: Rider's engine (ReSharper
InspectCode 2026.3) never analyzes a `.asm` or `.s` `Compile` item as C#, though it does a
`.cs` one in the same project, and Visual Studio's C# language service needs the `CSharp` and
`Managed` capabilities, which an `.asmproj` does not have (a test checks they stay absent).

The `None` glob is the SDK's own, not `Microsoft.NET.Sdk`'s. The managed glob removes
`**/*$(DefaultLanguageSourceExtension)` from `None` right after including `**/*`, and an
`.asmproj` has no language source extension, so that removal would take every file away again.

## Design-time builds

IDEs run *design-time builds* whenever a project loads or its file changes: a partial build that
reports references, items and compiler arguments, without producing anything. Rider calls
`Compile` and `CoreCompile` with `DesignTimeBuild=true` and `SkipCompilerExecution=true`;
Visual Studio sets the same two properties.

In an `.asmproj`, `CoreCompile` is the assemble and link step, so it does nothing when either
property is `true`, the way the C# compiler task honors `SkipCompilerExecution`. Running the
tools there would:

- make every project load slow;
- race the real build for the same `obj/` files;
- fail when a referenced project has not been built yet. Rider then reports lld's
  `cannot open .../libgrpcasm.a: no such file or directory` as a project warning, as 0.1.0 did.

Your own targets that run tools should skip design-time builds too: see
[Extending the build](extending.md).

## Building from the IDE

The IDE's **Build** runs the normal targets: NASM per out-of-date source, then the link. Before
calling MSBuild at all, Visual Studio and Rider run a *fast up-to-date check*. The SDK hands
them its inputs and outputs:

- `UpToDateCheckInput`: the `Compile` items, the `None` items ending in `.inc`, the
  `CustomAdditionalCompileInputs` items and the `ExportsFile`;
- `UpToDateCheckBuilt`: the output of each RID the project builds (none for
  `OutputType=Objects`).

So editing a `.asm` file makes the IDE build, and an unchanged project is skipped. Both item
types carry `Visible="false"`: they name files that are already shown.

**Errors you can click:** NASM's and llvm-mc's errors and warnings are MSBuild diagnostics at
their file and line, each warning with its name as its code (`label-orphan`,
`mc-fill-size-truncated`), so the IDE's error list links them: the SDK runs NASM in Visual
Studio's message format (`-Xvc`) and logs what it writes, and reads llvm-mc's output itself.
lld's messages are diagnostics too.

## Per IDE

- **Rider:** opens `.sln` and `.slnx` solutions with `.asmproj` projects. Rider has no NASM
  language support; a TextMate grammar for x86 or NASM syntax adds highlighting
  (**Settings | Editor | TextMate Bundles**).
- **Visual Studio:** a `.slnx` lists an `.asmproj` with the generic MSBuild project type,
  `Type="13B669BE-BB05-4DDF-9536-439F39A36129"` (see [Projects](projects.md)), which
  `dotnet sln add` writes itself. A solution with x64 and ARM64 platforms builds every RID of
  an asm project whichever platform is chosen; the outputs go to `bin/<Platform>/`, as a
  `.csproj`'s do (before 0.5.0, every RID of the other architecture stopped with
  NETSDK1032). The Configuration Manager's per-project mappings (a solution configuration that
  builds the asm project as Release, a C# project kept at Any CPU under the x64 platform) reach
  an `.asmproj` as they reach a `.csproj`, and a reference builds with the mapped pair too.
  Visual Studio 2022's own MSBuild builds `.asmproj` projects with the .NET 10 SDK (measured
  with 17.14 and SDK 10.0.101, and tested where Visual Studio is installed:
  `Build/GivenThatWeWantToBuildWithVisualStudiosMSBuild`). The .NET 11 SDK needs Visual Studio
  2026: each SDK names the oldest MSBuild it accepts (`minimumMSBuildVersion` in its folder),
  and 11.0.100's is 18.7. Visual Studio 2022's warning NETSDK1233 for a `net10.0` project is
  .NET's own, not the asm project's.
- **VS Code with the C# Dev Kit** (measured 2026-11-27: VS Code 1.148, C# Dev Kit 3.40.215, the
  C# extension 2.160.4, .NET SDK 10.0.404, Windows 11):
  - The Dev Kit's project system loads C# projects only. Its **C# Project Details** view (which
    replaced the Solution Explorer in Dev Kit 3.40) lists an `.asmproj` as "(not supported)",
    and VS Code's own Explorer shows its files.
  - The solution's context menu in C# Project Details offers **Build**, **Rebuild**, **Clean**,
    **Restore** and **Publish**. **Build** (the one measured) runs as a VS Code task with
    `dotnet build`'s output and builds every RID of the asm project. **Run** (Ctrl+F5, the
    "C#: App" configuration) starts the C# app under the debugger, and the app loads the
    library.
  - **The C# bindings of a referenced library need one window reload.** The Dev Kit runs the
    app's design-time build when the folder opens, before the library's first build, so there is
    no binding yet, and it runs none after a build: run **Developer: Reload Window** once after
    the first build. After that, each build's changes to the library's API reach IntelliSense
    without a reload (measured: a new `PROTO` line, then a build, and the call to it compiled).
  - Highlighting comes from a NASM or x86 grammar extension.

## C# bindings in the IDE

A C# project that references an asm library gets its [generated bindings](interop.md#generated-bindings)
in IntelliSense too, from the same design-time builds:

- **A referenced `.asmproj`:** the baseline the SDK writes (`obj/.../AsmBindings/<Namespace>.g.cs`)
  is one of the sources the IDE's C# engine compiles, from the library's first build on. A
  design-time build never builds a reference, so before that build there is no API file and
  no binding: build the solution once (in VS Code, then reload the window once, [above](#per-ide)).
- **`[AsmLibrary]` in the code:** the IDE runs the bindings generator, handed to it as an
  analyzer with the library's API file, as the build does.
- **A package:** its baseline is part of the package (`contentFiles/`), so the IDE knows it
  as soon as the package is restored, with no build.

## Assembly inside C#

> [!NOTE]
> Not released yet: the package comes with the next release.

For [assembly between lines of C#](inline-assembly.md) no IDE needs an extension. The package
`AsmFoundation.Sdk.InlineAssembly` brings what the C# engine of the IDE runs:

| | Visual Studio | VS Code | Rider |
|---|---|---|---|
| Mistakes marked at the word, with a code | yes | yes | yes |
| Light bulbs: a mistyped word, a translation written down | yes | yes | yes |
| Names and instructions completed | yes | yes | since 2025.2 |
| Colors inside a text | yes | yes | no |

[In the editor](inline-assembly.md#in-the-editor) says more, also about Rider's own inspections, which
cannot see what a text does with C#'s variables.

## Running and debugging

Each machine runs the outputs of its own platform, plus the x64 ones under emulation on
Windows on Arm and on Apple silicon (Rosetta 2).

- **The build of your machine's RID** runs directly: `bin/Debug/libc/win-x64/app.exe`,
  `bin/Debug/libc/osx-arm64/app`.
- **Linux builds on Windows** run in WSL (the repository's path under `/mnt/<drive>/`, or
  `wsl -e` from the repository folder) or in a container.
- **A .NET program that P/Invokes an asm library** runs on every platform the asm project
  lists: its output carries each one's library under `runtimes/<rid>/native/`.

Debug builds carry debug information (`DebugSymbols=true` in Debug):

- **Linux and macOS:** DWARF, so `gdb` and `lldb` show source lines.
- **Windows:** CodeView from NASM, which lld-link writes into a PDB beside the output, for
  Visual Studio's native debugger and WinDbg. Functions from `.s` files have names but no
  line information there, because llvm-mc writes DWARF only.

## How this is tested

`tests/AsmSdk.Tests` asks MSBuild what an IDE asks it:

- the declared item types;
- that every file of a project folder is exactly one item, with nothing from `bin/` or `obj/`;
- the up-to-date inputs and outputs.

It also replays Rider's design-time build (its targets and properties) and requires that no
tool runs and no object is written. A control build with the same targets but without the two
properties must run the tools, so the test would catch a regression.

For the C# bindings it replays both IDEs' design-time builds of a C# project: Rider's, whose
C# engine reads the project's items (its `CoreCompile` is skipped once the last build's
outputs are up to date), and Visual Studio's, which sets `BuildingInsideVisualStudio` and so
always hands its engine the compiler's command line. Both must hold the written baseline after
the library's first build and none before it, the generator and API file when the code names
`[AsmLibrary]`, and a package's baseline after its restore alone.
