# Changelog

All notable changes to AsmFoundation.Sdk and the AsmFoundation.Toolchain
packages. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

The toolchain packages carry their own version (`toolchain/versions.json`).
Each SDK release names the one it was tested with.

## [Unreleased]

### Added

- **Assembly inside C#: the package `AsmFoundation.Sdk.InlineAssembly`.** `asm = "add low, n; adc high, 0"`
  stands between two lines of C# and uses C#'s variables by their names, without a call and without a library:
  the build makes machine code of the text, and that stands in the middle of the machine code that .NET makes of the
  C# around it.
  - **One text for every machine.** It is x64 assembly in NASM's syntax, written as on Linux. On Windows and on ARM64 a
    translation runs, made by the build, with exactly the same result; where there is none, the build says why.
    `asm.x64`, `asm.win_x64`, `asm.unix_x64` and `asm.arm64` are texts for one CPU or system, and the closest one wins.
    `if (asm.skipped)` is C# for the others.
  - **A text can be a value**, `asm["sqrtsd xmm0, x"] ?? Math.Sqrt(x)`, and can take any C# expression in a hole,
    `$"add {sum}, {point.X}"`.
  - **Checked while it is written**: a wrong instruction or name, sizes that do not match, a register that nothing has
    set, a stack that is not put back (codes `ASM0201` to `ASM0299`), with light bulbs, completion and colors. One of the
    light bulbs writes the translation for ARM64 down as C#.
  - **In every way that .NET runs a program**: `dotnet run` with one C# file, Debug, Release, ReadyToRun, trimmed, single
    file and Native AOT, on .NET 8 to 11. On .NET 8 and 9, and in two kinds of published programs, a text is
    called instead, with the same result. A null pointer in a text is a `NullReferenceException`, a debugger stops at
    a text as at any line, and tools for test coverage count it as one.
  - A program needs nothing where it runs. To build it takes the .NET SDK 10 or later and C# 12.
  - The [guide](https://asmfoundation.github.io/AsmSdk/guide/inline-assembly.html), the
    [reference](https://asmfoundation.github.io/AsmSdk/guide/inline-assembly-reference.html), and the example Carry
    (`samples/Carry`): six instructions add numbers of a hundred thousand digits in less than half the time.
- **Samples: thirteen small programs, each showing one thing that assembly can do with the SDK.** They
  open the documentation's Examples section, whose page is new: a card per program with the command,
  what it shows and one sentence. All of them build with 0.5.0.
  - `samples/Clear`: a video effect of 3 KB for ffmpeg and MLT, a frei0r plugin that takes the haze
    out of a film, with a short film to try it on.
  - `samples/Turbo`: 84 functions in WebAssembly that take the places of FFmpeg's own in a published
    ffmpeg.wasm (0.13.0 and 0.12.10), which then writes the same H.264 file in less than half the
    time; a tool that finds the places in other builds, libav.js's among them; and a race of the two.
  - `samples/Flame`: a .NET profiler that notes every call and every return; `flame.cs`, which runs a
    program under it and draws one request; and a web application to watch.
  - `samples/Colors`: a SQLite extension (`vec.asm`, `vec.s`; every native RID) that adds
    `vec_distance` to SQL, and a C# program that names colors with it.
  - `samples/Postcard`: a web server for Linux x64 with its pages inside, a static file of about 5 KB
    for a `FROM scratch` container.
  - `samples/Sprint`: a function for AWS Lambda in assembly, one in C# with the same assembly library
    linked in by Native AOT, and a comparison of seven versions.
  - `samples/Gears`: a web page that moves the same stars one at a time, with SIMD, with every core and
    on the graphics chip. Its README is the guide to using each of them from a WebAssembly module, and
    the site shows the same text.
  - `samples/Tracer`: a library that steps through a function and keeps the registers after each
    instruction, and a C# program that draws each number's way and names the line that lost one.
  - `samples/Live`: a picture in the terminal whose assembly is built again and swapped when its
    source is saved.
  - `samples/Guard`: a function that calls another and reports which rules of the calling convention
    it broke, for xunit tests (every native RID), and eleven functions with planted mistakes.
  - `samples/Cycles`: the time each instruction takes, measured by loops that a C# file writes during
    the build.
  - `samples/Fibers`: a package with `SPAWN`, `YIELD` and `SLEEP` for x64 assembly, and
    `samples/consumers/Rain`, which uses it.
  - `samples/Silk`: `silk.cs`, one C# file that names an assembly project with `#:project`.
  - `ExampleGalleryTests` checks what their pages say, on all five build machines.
- **`samples/ElectricSheep` draws fractal flames.** A C# program invents them and throws most of its ideas
  away; an assembly function moves eight points at a time from mirror to mirror, two billion jumps for one
  picture. Its `check` compares the assembly with a plain C# loop and with .NET's SIMD types, cell for
  cell. It builds with 0.5.0.
- **`samples/StarryNight` repaints a picture in words.** Every word is the name of the color it stands on and runs along
  the brushstroke that was there. SQLite finds the names with `vec_distance`, the extension of `samples/Colors`, which the
  program uses as it is; its `race` holds the extension against a C# lambda and against C# function pointers. It builds
  with 0.5.0.
- **`samples/RubberDucks` throws a million bath toys into all oceans at once.** They drift through the real currents, ice
  and winds from 1992 on, which C# fetches from two reanalyses, and after ten years they have found the five garbage
  patches of the world; the nets of real ships, buoys and a schooner in the ice say how good that sea is. An assembly
  function moves eight toys at a time, and a `check` compares it with two versions in C#, bit for bit. It builds with
  0.5.0.
- **Three screensavers open the Examples.** `samples/Screensavers` is one page with F11 for the full screen and
  three WebAssembly modules, each of which keeps a whole world moving on all cores: *Every pixel is real*
  (up to 33 million grains that fall, flow and burn), *The Horde* (a million bodies that climb over each other and over
  a wall) and *The Folding War* (a million painted soldiers, sorted from back to front for every picture). WebGL 2
  draws them, and there is no picture, model or film among the files. When a saver starts, it tries out the processor and
  the graphics chip and takes what they can carry: a small chip gets fewer bodies and a smaller picture, which the browser
  enlarges. They play in their pages on the site, too. The modules share two include files: `crew.inc`, threads that a
  module can take over as they are, and `words.inc`, macros that give names to WebAssembly's numbered locals.
- **The examples run in their pages.** Where a page of the gallery had a picture, there is now something to
  try. Eight samples got a WebAssembly version for that, most of them in a folder `Page`: Clear works on the
  reader's own film, Colors is a guest in SQLite's own module, Postcard answers real requests in a service
  worker, Sprint starts again for every letter, Live takes new lines while it runs, Cycles measures the
  reader's processor, the drops of Rain are functions that sleep in the middle of a loop, and Silk draws
  while somebody pulls at it. Gears runs with its threads inside the page. A browser that cannot run one
  of them shows the picture as before.

### Changed

- **The samples build from a fresh clone.** `samples/nuget.config` takes the SDK and its toolchain
  from nuget.org. Until now it named the folder the end-to-end tests fill, so a clone had to run
  them first. The tests put the packages of the checkout into their own NuGet cache before they
  build the samples, and check there that the packages are theirs.

### Fixed

- **The guide's example of a code generator started builds without end.** "Extending the build" ran
  `dotnet run tools/gen_tables.cs` in a target. Beside a project file, that command runs the project
  and not the C# file, so each build started another one, four at a time for a project with four
  platforms. The guide now says `dotnet run --file`, and shows how one run serves every platform.
  If you copied the old example, add `--file`.
- **The threads of Gears and of the three screensavers could wait for ever.** A helper thread took every waking for a
  new job. When the thread that writes down a job lost its core just before it woke the sleepers, a helper had done the
  job by then, was woken for it again, and counted itself out twice. That hardly ever happened while each thread had a
  core. With four threads on one and a half cores, each of eight trials stood still within 5,000 pictures, which is a
  minute and a half of a screensaver. GitHub's build machines met it twice in a day. `help` in
  `gravity.wasm.s` and `crew.inc` now looks again after each waking, and the guide of Gears says why. If you copied one
  of them, take it anew.
- `llms.txt` said that AsmSdk builds Linux files only. It names all targets now, and the links in the
  site's cards are links in the Markdown copies too (`docs/llms.cs`).

## [0.5.0] — 2026-12-04

.NET projects take asm code the way they take any package. C#, F# and Visual Basic apps and
libraries reference asm libraries by project or by package, through wrapper packages three
levels deep, and an app at the top publishes in each of .NET's forms. F# projects get the
generated bindings in F#, with the C# names; a wrapper that embeds an asm package carries its
libraries; a solution's x64 or ARM64 platform builds every RID. Each `dotnet` command is tested
with asm projects (a new guide page lists them and where the .NET CLI draws its lines): MSBuild's
static graph with `-isolate` builds across .NET and asm projects, `dotnet run` hands `-e`
variables and a launch profile's arguments to programs it starts through wasmtime, WSL or
Docker, and NASM's and llvm-mc's warnings carry codes that `NoWarn` and the command line's
`-nowarn:` and `-warnaserror:` name. The tests mirror the .NET SDK's own kinds, and known bugs
are tests too. The .NET 10 SDKs, every band, and .NET 11 are supported. Toolchain 0.2.1 comes
with it: the tools of 0.2.0 under a new package version, which carries the package icon, so the
first restore downloads them once more.

Migration from 0.4.0. Most projects build unchanged; these change:

| 0.4.0 | 0.5.0 |
|---|---|
| `TreatWarningsAsErrors` leaves llvm-mc's warnings warnings | they are errors too, each with its code (`mc-fill-size-truncated`, …, `llvm-mc`): list the code in `WarningsNotAsErrors` or `NoWarn`, or fix the source |
| NASM's warnings have no MSBuild code (the name is in brackets after the text), and llvm-mc's get a code MSBuild makes up anew in every build | the name is the code: `warning label-orphan: …`, `warning mc-fill-size-truncated: …`. A script that reads the build's output finds the code there |
| a target of your own calls `GetAsmRuntimeIdentifiers` | call `GetAsmConsumerInfo`: its `RuntimeIdentifiers` metadata is the same list (no alias) |
| an `AssemblyName` set in `Directory.Build.targets` renames the API file, the C header and the import library, but not the binary | it renames no output, as in .NET: set `AssemblyName` in the project or in `Directory.Build.props` |
| `dotnet build -r <rid>` with `GeneratePackageOnBuild=true` packs | a RID's build writes no package, as `dotnet build -f` writes none in .NET: build without `-r`, or run `dotnet pack` |
| `--include-symbols` with `SymbolPackageFormat=snupkg` writes an empty `.snupkg` | no `.snupkg` (an asm package has no portable PDBs), and the pack says why: push the `.nupkg` alone, or use the legacy `.symbols.nupkg` |
| a .NET library that takes an asm package with `PrivateAssets="all"` packs no library of it; a C# project below .NET 7 that names the package's bindings gets only `CS0103`; and on a .NET 10 SDK, an F# or Visual Basic app with `BinariesCopyPath` on the package fails with `DllNotFoundException` | pack the asm package again with 0.5.0: its own targets then put its libraries into that library's package, give such a project `ASM0151`, and write `deps.json`'s `localPath` where the .NET 10 SDKs leave it out |
| code that probes an asm library with `NativeLibrary.TryLoad` where none of its builds fits gets `false` | a library that is not optional throws the generated loader's no-fit `DllNotFoundException` to `TryLoad`'s caller too: set `OptionalOnUnlistedRuntimes=true` in the library's project, and `TryLoad` returns `false` again |

### Added

- **F# bindings.** An F# project (.NET 7 or later) that references an asm library, by project or
  by package, gets the library's baseline in F#, with the C# baseline's names
  (`Hello.Add.HelloAdd(40, 2)`).
  - The SDK writes `obj/.../AsmBindings/<Namespace>.g.fs` as a `CompileBefore` item, and an asm
    package carries the F# baseline beside the C# one, in
    `contentFiles/fs/net7.0/AsmBindings/<library>.fs.pp`, which the package's targets move
    before the project's own files (NuGet would append it after them).
  - Every `AsmBindings` option the C# baseline has shapes it: modules, or instance classes over
    externs in a private module, with `abstract`/`default` members for `Virtual` and `[<Sealed>]`.
    A package picks its layout with symbols its targets add to the F# project's
    `DefineConstants`, since F# has no `#define`.
  - The types follow F#: `nativeptr<T>`, a `nativeint` for `void*` and function pointers, the
    runtime's marshalling for `bool` and `const char*` (blittable with conversions in a `fast`
    function), and an array field as one field per element.
  - **`ASM0150`** (warning) for the two settings F# cannot follow: `ProtectedInternal` (the F#
    bindings are public) and `SpanOverloads` set to `true` (F# gets none).
  - Tested by `tests/projects/NetBindingsFs` and `NetStructsFs`, which call every kind of
    function and fill every kind of struct, by a compile of each shape, and by package chains
    whose F# levels now call the generated bindings. No generator and no loader for F#: both
    stay C#.
- **Known bugs are tests (OpenBugs), after NumSharp's convention** (the owner's rule of
  2026-11-27: a bug found while adding coverage is filed, not fixed, and coverage goes on).
  - A test that reproduces one asserts the right behavior, fails, and carries `[OpenBugs]`
    (`tests/Shared/OpenBugsAttribute.cs`, linked into all three test projects: the xunit v3
    trait `Category=OpenBugs`).
  - It lives in an `OpenBugs.<Area>.cs` file of its kind folder (`OpenBugs.cs` for a bug of no
    single area), in a class named like any other test. `GivenThatWeHaveOpenBugs` keeps the tag
    and the file names in agreement, and the ASM code registry does not count a code that only
    an OpenBugs test asserts.
  - CI runs every test step with `--filter-not-trait "Category=OpenBugs"`; a local run includes
    them. `--filter-trait "Category=OpenBugs"` runs only the known bugs.
  - Filed and fixed before this release, so their tests are regression tests now (the fixes
    are under Fixed):
    - llvm-mc's warnings got a code that MSBuild made up anew in every build ("G" and eight hex
      digits), so `NoWarn` could not name one
      (`Build/GivenThatWeWantToSilenceAnLlvmMcWarning.cs`);
    - the RID outer build's `PublishItemsOutputGroup` was empty, while `dotnet publish` of the
      same build publishes every RID
      (`Publish/GivenThatWeWantThePublishItemsOfEveryRuntimeIdentifier.cs`);
    - a wrapper that took the asm *package* with `PrivateAssets="all"` packed neither the
      libraries nor a dependency, without a word, and its users failed with
      `DllNotFoundException` (`Integration/GivenThatWeWantToEmbedAnAsmPackageInAWrapper.cs`);
    - a `netstandard2.0` C# wrapper got none of the package's bindings and failed with C#'s
      own `CS0103` or `CS0400`, no ASM code saying why
      (`Integration/GivenThatWeWantTheBindingsInANetStandardWrapper.cs`).
  - Filed and open (`Integration/OpenBugs.Integration.cs`):
    - an F# or VB wrapper with a private asm `ProjectReference` breaks an app of the same
      solution: the files arrive without deps.json entries, and only C# gets the loader;
    - a wrapper's `BinariesCopyPath` on its asm `PackageReference` does not reach the users of
      the wrapper's package (whether it should is the owner's call);
    - an F# `netstandard2.0` wrapper that names the bindings fails with F#'s own `FS0039`, no ASM
      code (the C# fix of OB-6 is a Roslyn analyzer, which F#'s compiler does not run);
    - a wrapper for several target frameworks that embeds the asm *project* (`PrivateAssets="all"`
      on its `ProjectReference`) stops its pack with NU5118 under `TreatWarningsAsErrors`: each
      framework packs every library again (the package's embedding packs them once).
- **A test of Visual Studio's own MSBuild** (MSBuild.exe on .NET Framework, what its Build
  command runs). Where `vswhere` finds one, it builds an asm library and a `net10.0` C# app,
  and the app runs. With Visual Studio 2022 (MSBuild 17.14), only the .NET 10 SDK can build:
  SDK 11.0.100 requires MSBuild 18.7 (`minimumMSBuildVersion`), which is Visual Studio 2026.
- **.NET package chains, tested the way users build them** (the owner's request of
  2026-11-27: an asm project on its own, built and packed; a C# or F# library that takes it by
  version, packed in turn; a second package over that, and a third). Four new scenarios:
  - `ChainCSharp` and `ChainFSharp`: an asm library built and packed on its own, a C# (or F#)
    library that wraps the package by version and is packed, a second library over it, packed
    too, and an app that takes only the third package. The app runs, `dotnet nuget why` shows
    the asm package three levels down, and the app runs again after a publish for this machine
    (F#: also as a self-contained single file).
  - `ChainMixed`: one asm package with a C# wrapper (its generated bindings) and an F# wrapper
    (a `DllImport`), a C# package over both, and C#, F# and Visual Basic apps. Each prints 84
    (42 through each wrapper).
  - `ChainInRepo`: the same graph by `ProjectReference` in one solution. It builds and runs, and
    `dotnet pack` of the solution writes each reference as a package dependency, which a
    consumer outside the solution restores by version.
  - The end-to-end tests gained a writer of such chains for the coming matrix
    (`TestFramework/ChainAsset`): C#, F# and VB projects, references by package or project, and
    a feed and a package version of each test's own, so tests that pack the same ids in
    parallel never share a NuGet cache entry.
  - Under central package management the F# SDK adds no FSharp.Core reference
    (`DisableImplicitFSharpCoreReference`): an F# project then compiles against the compiler's
    own FSharp.Core and fails at run time. The scenarios' F# projects name FSharp.Core, pinned
    in `Directory.Packages.props`, as an F# repository under central package management must.
- **The .NET integration matrix** (`tests/AsmSdk.Tests/Integration`, built from package
  chains):
  - C#, F# and VB apps and libraries that take an asm package by version: every RID's library,
    the deps.json entries, and the generated bindings in C# only;
  - wrappers packed with a dependency on the asm package, or with the asm project embedded
    (`PrivateAssets="all"`). Two wrappers that embed one library give the app one copy;
  - three-level chains, 10 pairwise rows over the languages of the three levels, the three hops
    (package or project) and the wrapper's shape, with a test that recomputes the pairs;
  - `BinariesCopyPath` along a chain: an app's property two packages down, and a wrapper's
    choice in one solution. An F# NativeAOT app cannot load a laid-out library, the documented
    limit, pinned;
  - the app three packages up, in C# and F#, published in each of the six forms (RID,
    self-contained, single file, NativeAOT, trimmed, ReadyToRun) and run;
  - net8.0, net10.0 and net11.0 apps, a wrapper for `net8.0;net10.0`, and a netstandard2.0
    wrapper;
  - xunit v3 tests on Microsoft.Testing.Platform and on VSTest, an ASP.NET Core minimal API that
    answers a real request with the asm result, and a worker service, each two packages above
    the asm library.
  - NuGet's features over a chain: central package management (and transitive pinning, which
    lifts the asm package two levels down), lock files (the asm package in the framework's
    section and in each RID's; a locked restore stops when its hash changes), version ranges
    and floating versions (a range gives the app the lowest asm package; a floating version is
    packed as the version it resolved), package source mapping against a decoy package, and
    `dotnet package list --include-transitive` and `dotnet nuget why`.
  - asm producers in chains: a static library package linked by an asm library that .NET
    takes two levels up; an asm program package that a C# library package starts; a
    `freestanding;libc` package whose `libc` build .NET gets, by package as by project.
  - FSharp.Core's printf is not NativeAOT-safe (IL2104 and IL3053, then a
    `NotSupportedException` at run time), so the chains' F# apps print with `Console.WriteLine`.
  - The guide page **.NET languages and package chains** says what each language gets, what each
    kind of hop carries, the publish forms, frameworks, app kinds and NuGet features, and the
    four open limits (OB-3 to OB-6) with their workarounds. CI installs the .NET 8 runtime too,
    for the net8.0 rows.
- **Wasm Demos: all six in tabs on the overview, a drawing of the controls over each frame, full
  screen, a fan in the fluid, and a wheel for the swarm** (the owner's requests of 2026-12-01, made
  twice; the second time also chose the swarm's start, its wheel and how the fan starts):
  - **Tabs:** the overview opens on the demos themselves, a tab each with all its controls, the
    particle swarm first ("particle swarm is default"); the address keeps the tab (`#fluid`).
    Each panel is its page's demo block exactly, and the new
    `Wasm_demos_overview_tabs_are_the_pages_demos` test fails when a page and its tab differ.
  - **A drawing of the controls in the middle of the frame** until the reader first uses the demo
    (a press, click, choice or wheel turn on the frame or its controls; the Full screen buttons
    excepted, so a demo opened full screen still shows it): per gesture a large mouse whose
    button, wheel or arrows flash, a trail when the gesture drags, and its sentence (the cloth's
    are the owner's own, "Hold right click to tear the cloth" and "Hold left click to pinch the
    cloth"). It is sized in container query units, a tenth of the frame's width a mouse, so full
    screen shows it as large in proportion. `demo.js` builds it from the gesture row
    (`data-mouse`, `data-drag`, `data-hint`), so the row and the drawing say the same; each row
    opens with the word Mouse and names the button ("Left-drag", "Right click"), and the pages
    name the mouse and the wheel wherever they name controls.
  - **Full screen:** a button on the frame's top right corner and one in the strip fill the screen
    with the frame and its strip; Esc or either button leaves ("Exit full screen (Esc)"). Where
    the browser has no Fullscreen API or refuses it (an iPhone, a frame without
    `allowfullscreen`), the demo fills the window instead, and Esc leaves that too.
  - **Full screen at the screen's own resolution** (the owner: "Full screen should increase the
    render size to full screen and not just upscale"): every module has `demo_resize(width,
    height)`, the same demo at another size with its simulation kept, and `demo_state()`. In full
    screen `demo.js` asks for as many device pixels as the frame covers (down to a multiple of 32,
    up to 3840 by 2160) and sizes the frame to them, one frame pixel on one screen pixel. The
    frames (and the swarm's density, the galaxy's light, the cloth's z-buffer) left the modules'
    BSS: they live past every static byte, in memory a module grows only when a size needs more.
    Life shows more of its board; the ray marcher, the galaxy and the cloth the same view in more
    pixels; the swarm the same swarm in finer points (its physics stays in the page's frame); the
    fluid its grid interpolated at every pixel, the fan drawn at the screen's size. The page's 960
    by 540 draws the same pixels as before, bit for bit. `check.mjs` checks every module at 1920
    by 1080 too (and at 2560 by 1440 where a scale is not whole): 172 checks.
  - **A demo starts the first time it is shown** and steps only while it is shown, so six on one
    page cost what the visible one costs.
  - **The fluid's fan:** the Fan button puts out a fan the module draws (a housing, four curved
    blades turning with its power, a hub, a knob on a stem) whose jet pulls the fluid in front of
    it; drag it to move it, drag its knob to turn it, scroll on it (or Fan − and Fan +) to set its
    power from 1 to 9. Dragging the fan pours and pushes nothing. No fan until Fan is pressed (the
    owner's choice). The brush starts at 7 cells, half what it was. `check.mjs` holds the fan's
    jet and drawing to the reference bit for bit and checks its turns, moves and power (14 more
    checks).
  - **The swarm's wheel** (the owner's pick, "Scroll pulls harder or softer"): the swarm was the
    one demo whose wheel did nothing. Scrolling over it now sets the pull, 1.15 times harder a
    notch up and softer a notch down, from 15 to 240 (60 at the start); the main button pushes at
    1.5 times the pull. `check.mjs` steps it pulled and pushed against the reference (6 more
    checks).

- **Wasm Demos: three more, the owner's picks of 2026-11-27** (after "Wasm demo is not good
  enough" and a search of other WebAssembly projects for ideas): a galaxy collision, a cloth you
  can tear and a fluid you stir. Each is a hand-written `browser-wasm` module in
  `samples/WasmDemos` with a page of its own, on one core like the others (the owner's "One core
  everywhere").
  - **Galaxy collision** (`galaxy.wasm`, 5.6 KB): two spiral galaxies, every pair of their 2,056
    bodies pulling on each other, one body against four per `f32x4` instruction, drawn as fading
    light. Stars (1,024, 2,048 or 4,096), the encounter (a merger, a flyby, head-on), a drag to
    turn the view, the wheel to zoom, a right-click to drop a black hole. Paused, a frame adds
    0.28 of each colour (1 - 0.72), so the still picture keeps its colours (at the full colour, a
    still star's light settled at 3.6 times it, near white). Under Node on an i9-13900K, about
    1.3 billion pairs a second and 5 ms a frame at 2,048 stars.
  - **Cloth you can tear** (`cloth.wasm`, 8.3 KB): 128 by 80 points held by 20,352 springs that
    tear past three times their length, solved in four sets that share no point, four springs
    per instruction, in 8 Verlet substeps a frame. The wind, gravity (the moon's, the earth's,
    heavy) and a ball to drop it on; a drag pulls it, a right-drag cuts it; the module rasterizes
    it itself (perspective, a z-buffer, Gouraud shading). About 5 ms a frame, most of it drawing.
  - **Fluid you stir** (`fluid.wasm`, 10.1 KB): Jos Stam's stable fluids on 480 by 270 cells,
    drawn at 960 by 540. Strokes push the fluid and pour dye, viscosity is implicit diffusion
    (water, syrup, honey), vorticity confinement feeds the eddies, 30 Jacobi sweeps of the
    pressure go four cells per instruction, and advection carries the velocity and the dye (red,
    green and blue in one `f32x4`). Colours (rainbow, two inks, fire and ice), the brush's size
    on the wheel, bursts of dye when it is left alone. Heavy dye is scaled back to a strongest
    channel of 255 on either theme, so it keeps its hue (added unscaled on the dark, it clipped to
    white blobs). About 5.3 ms a frame.
  - **Checked:** `check.mjs` holds each against a single-precision reference bit for bit: the
    galaxy's step and first frame (17 checks), the cloth's frames hanging and on the ball (20),
    and the fluid's every field, dye and pixel through strokes, bursts, each viscosity, curl and
    set of colours (25). 113 checks in all. ExampleTests runs them and compares the three new
    modules with the docs' copies byte for byte; each page has its own link card.

- **Samples: Crc32C from C++, Python, Rust, Go and Zig** (`samples/callers`, the Examples
  page "Crc32C from C++, Python, Rust, Go and Zig"). Each is one small program that calls the
  Crc32C library and prints the same four checks (0xe3069283, a continued checksum, 1 MiB against
  the portable path and equal to 0xd047105b, the CPU's path).
  - C++ includes `crc32c.h`, the header the SDK writes from the `PROTO` lines. Go reads it through
    cgo, and Zig through translate-c in `build.zig` (Zig 0.17, which removed `@cImport`).
  - Rust declares the functions in an `extern "C"` block. Its `build.rs` links
    `crc32c.dll.lib` by that verbatim name on Windows.
  - The Python package `crc32c_asm` uses `ctypes`. Its wheel carries the library and is tagged
    `py3-none-<platform>`.
  - The new `CallerTests` builds and runs each caller against the machine's own build. CI's Linux
    x64 runner requires all five (`ASMSDK_TEST_CALLERS=required`; the workflow installs Zig
    0.17.1, checked against its SHA-256). Other machines run the callers whose tools they have.
  - Checked by hand on Windows 11 x64: C++ with MSVC 2022, Rust, and the Python wheel
    (`py3-none-win_amd64`).

- **`Crc32C.Bench --cores`: the C# loop and the library on one core and on several at once**
  (`samples/Crc32C.Bench/Cores.cs`, the Examples page "Testing and measuring from C#").
  - **How it times:** N threads, each pinned to a logical CPU of its own (`--cpus`, on Windows
    and Linux), checksum their own copies of the input in paired rounds, and each checks its
    checksum before and after its window. On Windows the mode turns power throttling off for its
    process.
  - **Measured on 2026-11-26** (`samples/Crc32C.Bench/results/2026-11-26-i9-13900K-cores`):
    both sides grow 4.00x from one core to four, so the library's lead holds (3.49x at 1 MiB),
    and the C# loop's at 64 B holds too (1.6x).
  - **Its BenchmarkDotNet cross-check:** BenchmarkDotNet's in-process run timed the 64 B and
    256 B calls into the library on unoptimized Tier-0 glue code (24.2 ns at 64 B; 9.92 ns with
    tiered compilation off). The Examples page now says so.

- **Documentation: link previews.** A link to the documentation now shows a card on X, Slack,
  Discord, LinkedIn, WhatsApp and the rest: each Wasm Demo page its own frame (Life zoomed in,
  the ray-marched scene, the swarm pushed outward), every other page AsmSdk's card, with the
  AsmFoundation's line under the title and a teal accent for Discord. `docs/og.cs` writes the
  Open Graph and Twitter tags into DocFX's output after each build (the template writes none);
  `docs/cards/card.html` is the demo cards' source.
- **A package icon.** AsmFoundation.Sdk, AsmFoundation.Templates and the AsmFoundation.Toolchain
  packages carry the AsmFoundation A (`src/icon.png`, 256 px) as their `PackageIcon`, so
  nuget.org, Visual Studio's and Rider's package managers and a nuget.org link's preview show it
  instead of NuGet's default box. The toolchain packages carry it from 0.2.1 (Changed, below),
  since a release that keeps a toolchain version skips its packages as duplicates.
- **Environment variables reach a program `dotnet run` starts through wasmtime, WSL or Docker.**
  None of the three passes its own environment on, so `-e` and launch profile variables never
  reached the program. An asm program now declares the `RuntimeEnvironmentVariableSupport`
  capability, through which `dotnet run` hands the build its `-e` variables (SDK 10.0.300 and
  later; through WSL they go through the launcher below, because only the .NET 11 SDK's CLI
  applies the `WSLENV` a build asks for), and the SDK names them to the runtime, never their
  values: `wasmtime run --env NAME`,
  `docker run -e NAME`, and `NAME/u` entries added to `WSLENV` (after the user's own). A launch
  profile's variables, read from `Properties/launchSettings.json` (comments and trailing commas
  allowed, as the CLI allows them), reach wasmtime and Docker with any SDK, and WSL through the
  launcher below. `PATH` is never passed. (The .NET 10.0.4xx SDKs' `dotnet run` drops the profile
  it runs when that profile holds a comment or a trailing comma, a .NET project's too: measured
  with 10.0.404; the Programs guide and troubleshooting say so.)
- **A launch profile's `commandLineArgs` reach a program `dotnet run` starts through wasmtime,
  WSL or Docker** (the owner's choice, "Build the launcher"). The CLI applies a profile's
  arguments only to a run command without arguments of its own, and those three always have
  some, so the arguments never arrived. When the project has launch settings (and through WSL
  when `-e` names variables), `dotnet run` now starts a launcher in
  `obj/<Configuration>/<tfm>/[<rid>/]asm-run/`, with only the project's own `RunArguments`, and
  the launcher starts the runtime with what the CLI hands it: on Windows a
  small x64 program (`stubs/run-launcher-x64.asm`) the SDK assembles and links with the bundled
  toolchain on first use, which also lists in `WSLENV` the `-e` and profile variables that are
  set when it starts (a name another profile sets stays out: WSL would pass it as an empty
  variable); on Linux and macOS a shell script that `exec`s the runtime with every argument
  quoted. The CLI's rules hold as for any project: arguments after `--` replace a profile's, and
  a project's `RunArguments` keep a profile's out. Stopping the run stops the program: the Windows
  launcher keeps itself alive through Ctrl+C with a handler of its own (the inherited "ignore
  Ctrl+C" flag would have made the program ignore it too), turns Ctrl+C processing back on for
  the new process group `dotnet watch` starts it in, and runs the program in a kill-on-close job,
  so a killed launcher (`dotnet watch` after its Ctrl+C times out, an IDE) leaves nothing
  running. `ASM0094` (warning): the launcher could not be written, and the program runs without
  them. With `AsmToolchain=System`, Windows gets no launcher.
- **NASM's warnings carry their names as MSBuild codes** (the owner's choice, "Codes = NASM
  names"): `orphan.asm(9): warning label-orphan: …`. The command line's `-nowarn:label-orphan`,
  `-warnaserror:label-orphan` and `-warnnotaserror:label-orphan` now act on them, as the
  `NoWarn`, `WarningsAsErrors` and `WarningsNotAsErrors` properties always did, and IDE error
  lists show the code. A warning raised inside a macro names, in the same message, where the
  macro is defined. NASM writes its messages to `<object>.messages` (`-Z`), which the new
  `AsmLogNasmMessages` task logs; `fatal:` messages are errors now (they were plain output).
  `ASM0008` (warning): the messages file could not be read.
- **MSBuild's static graph with `-isolate`** (the owner's choice, "Support -isolate"):
  `dotnet build`, `clean`, a rebuild and `dotnet publish` with `-graph -isolate`, where a project
  may call only the project instances the graph predicted from `ProjectReference` items, with the
  targets `ProjectReferenceTargets` declared. 0.4.0 stopped with `MSB4252` at a C# app's first
  call into an asm library and at a program's first call into its static library. In graph builds
  only (`IsGraphBuild`), so every other build is unchanged, and not in the design-time graph
  `dotnet watch` loads to find the files it watches (`DesignTimeBuild`), on which the .NET 10
  SDK's `dotnet watch` stopped ("An item with the same key has already been added": two nodes of
  one project and framework, a RID outer build and its RID builds): the asm targets that projects call on
  their references are declared (with the main reference target first in a C# app's Publish list,
  so a library is built before it is asked for its API file; and a Publish list for asm projects,
  which C# gets from Microsoft.Managed.After.targets); each RID outer build references its own RID
  builds, with its dispatch's global properties, so the graph builds them first and predicts
  their references; a RID build's `.asmproj` references get its RID, and a graph-only twin
  without it for the framework negotiation that removes it; asm references drop the RID builds'
  folders and the publish switch, as a .NET app's already do, so every view of a reference is one
  instance (the graph's transitive edges otherwise built a reference's RID builds a second time,
  into folders such as `publish/linux-x64/win-x64/`); and `GetTargetFrameworks` is declared for
  Rebuild, which .NET's common targets omit (a C# app and library alone failed a rebuild with
  `-isolate`). The graph-only references are removed before any target runs. The same on every
  SDK band: the .NET 10.0.1xx SDKs' MSBuild (18.0) declares the common targets' graph lists in
  a file only C# projects import, so asm projects declare them too, and every list starts with
  the reference's own build before the asm targets ask it for anything (with SDK 10.0.101 a C#
  app's `-graph` build otherwise asked an asm library for its API file before building it:
  `CS0103`). The asm references the .NET SDK adds while the build runs (a static library's own
  static library, which reaches a program as a transitive reference) get the same global
  properties as the project's own, so the graph's instance is the one called (`-o` failed with
  `MSB4252` for them). Restore first
  (NuGet fails `-isolate`); a build with `-r` fails it at .NET's own negotiation for C#
  references, asm references pass.
- **`docs/guide/dotnet-cli.md`:** every `dotnet` command with asm projects, the switches the
  suite runs against them, and where the .NET CLI draws the line.
- **Tests of the dotnet CLI.** Scenarios `CliBuild` (build, clean, publish and restore switches:
  `--artifacts-path`, `-o`, `--no-incremental`, `--no-dependencies`, the arch, os and
  use-current-runtime switches, a publish profile, a project's own RID, `-graph`, lock files),
  `CliPack` (pack's version, version-suffix, symbol, source and no-build forms; `dotnet package
  add`, `list`, `remove` and `dotnet nuget why`; a tool's local manifest, `dotnet tool run`, its
  `dotnet` command and `dotnet tool exec`), `CliSolution` (a classic `.sln` made, filled,
  listed, built, trimmed and migrated; `dotnet reference add` between asm projects, `list` and
  `remove`; `dotnet format`; a file-based app's `#:project`; the templates' `list`, `details` and
  dry run) and `CliRun` (`dotnet run`'s arguments, launch profiles, `-e`, a run from the
  project's folder, `--no-build`, an artifacts path, `-f`). `WatchTests` runs `dotnet watch` and
  edits an include file; ProgramTests and WebAssemblyTests check the environment and a launch
  profile's arguments through wasmtime, WSL and Docker; WarningSwitchTests the command line's
  warning switches by NASM name; `CliGraph` the static graph with `-isolate` (build, rebuild,
  clean, `-o`, a program's and an app's publish). The scenario format gained a step's `cwd`,
  `missing` files, and the `{os}`, `{arch}` and `{otherarch}` placeholders.
- **Test harness: `ASMSDK_TEST_MSBUILD_LOGGING_ARGS`.** When it is set, every command the tests
  run gets it as `MSBUILD_LOGGING_ARGS`, which the harness otherwise clears with the other
  `MSBUILD*` variables. That variable belongs to MSBuild 18 (the .NET 11 SDK), which accepts only
  `-bl` and `-check` in it. `-bl:<folder>/{}.binlog` writes a binary log of every build in a run,
  each under its own name. The test coverage report of 2026-11-26 read the targets, tasks and
  diagnostics from those logs. Unset, nothing changes.
- **Tests mirroring the .NET SDK's own test kinds** (the owner's request of 2026-11-26). The
  dotnet/sdk repository's test projects were mapped to AsmSdk's scope: asm sources and `.asmproj`
  projects. The owner chose six kinds:
  - **`tests/AsmSdk.Tasks.Tests`**, mirroring Microsoft.NET.Build.Tasks.Tests:
    - the SDK's MSBuild tasks run in-process with a mock build engine, including the error paths
      of files that cannot be read or written, which a full build never reaches;
    - an ASM code registry (mirroring GivenThatWeHaveErrorCodes): every code is well formed,
      documented, has one meaning wherever it is raised, and is asserted by a test or listed
      with the reason;
    - the SDK's public surface (targets, properties, item types, tasks, codes) kept as a reviewed
      baseline, `Surface.Shipped.txt`, in the spirit of dotnet/sdk's API compatibility tests.
  - **`tests/AsmSdk.Bindings.Tests`:** the bindings generator runs in Roslyn's
    CSharpGeneratorDriver. It checks every diagnostic from ASM0140 to ASM0147, and the generated
    C# against approved files (`ASMSDK_TEST_ACCEPT=1` rewrites them, for review).
  - **End-to-end kinds as folders of `tests/AsmSdk.Tests`:** `Build/`, `Clean/`, `Rebuild/`,
    `Evaluation/`, `Publish/` and `Pack/`. The evaluation tests read the SDK's defaults with
    `-getProperty` and `-getItem`, as dotnet/sdk's GetValuesCommand does. Publish covers a
    library per RID and for every RID, the files marked for publish, symbols, incremental
    publish, `PublishItemsOutputGroup` and a trimmed .NET app. Pack covers the NuGet metadata,
    `IsPackable`, the default configuration, `--no-build`, `GeneratePackageOnBuild` and a
    solution. Each class carries the name of the dotnet/sdk class it mirrors
    (`GivenThatWeWantTo...`, `It_...`).
  - **A test framework for these tests**, modelled on dotnet/sdk's Microsoft.NET.TestFramework:
    - each test builds its own copy of its project under `artifacts/tests/`, with every folder
      the project points into, or a project written from code (`TestAsmProject`);
    - command classes (Build, Rebuild, Clean, Restore, Publish, Pack, GetValues) and assertions;
    - the copies run in parallel, while the 29 older classes, which build `tests/projects` in
      place, run one at a time afterwards.

  Before this round, 13 ASM codes were never raised by the suite. Of those, the tests now
  assert 12. The new tests found three bugs (Fixed, below): a late `AssemblyName`, a trimmed
  app's `deps.json`, and `GeneratePackageOnBuild`. CI runs the two in-process projects before
  the end-to-end suite.

  A second round (2026-11-27) took on the gaps the owner picked from the integration
  assessment. It tested container publish (the image runs, with Docker), F# and Visual Basic
  consumers, .NET Framework consumers, solutions with x64 and ARM64 platforms and per-project
  configuration and platform mappings, AnyCPU apps where no build fits, and Alpine (musl)
  containers. It also tested the last 7 codes no test named (ASM0004, 0006, 0046, 0048, 0060,
  0094, 0148): every code is now asserted. VS Code with the C# Dev Kit was tried by hand on a
  clean Windows 11 machine: the Dev Kit lists an `.asmproj` as "(not supported)" (it loads C#
  projects only), builds the solution and runs the app, and shows a referenced
  library's C# bindings after one window reload following the library's first build
  ([IDEs](https://asmfoundation.github.io/AsmSdk/guide/ides.html#per-ide)).
- **.NET Framework apps, AnyCPU too.** A .NET Framework 4.6.2 or later C# app references an asm
  library like any other. Built for one RID (a `RuntimeIdentifier`, or a program's
  `PlatformTarget`: x64 serves `win-x64` and ARM64 `win-arm64`, on every build machine), it gets
  that build of the library next to it, with no loader. .NET itself names a .NET Framework
  program's RID only on Windows and only for x64 and x86 (measured), so AsmSdk follows the
  `PlatformTarget` for its libraries alone, and an ARM64 program, or one built on Linux or
  macOS, no longer takes the AnyCPU way although its process is one CPU's. x86 and ARM name RIDs
  AsmSdk builds nothing for, and stop with `ASM0040`, as .NET's own `win-x86` does on Windows.
  AnyCPU, an app gets every build in `runtimes/<rid>/native/` and a generated loader. Before its
  code runs, the loader loads the `win-x64` or `win-arm64` build that fits the process, so every
  `[DllImport]` of that name binds to it. It needs C# 9 (a module initializer). Below that the
  build stops with the new `ASM0058`, which names `<LangVersion>latest</LangVersion>` and
  `<RuntimeIdentifier>win-x64</RuntimeIdentifier>` as the ways out. A .NET Framework library
  gets no RID from its `PlatformTarget` (as from .NET) and takes the AnyCPU way too; `ASM0058`
  calls it a library built for that CPU rather than AnyCPU. `AsmGenerateModuleInitializerAttribute=false`
  leaves out the attribute .NET Framework lacks, for a project that defines it itself. Before,
  an AnyCPU app built without a warning and failed at its first call with
  `DllNotFoundException`. The owner chose this ("Support AnyCPU too": every build delivered, the
  fitting one used, an exception when none fits) over refusing AnyCPU.
- **`ASM0057`** for `dotnet pack --no-build` before a build of the same configuration: it names
  the RID and its missing files, and the fix, as `ASM0092` does for `dotnet run --no-build`.
- **A test of `dotnet build-server shutdown`** (`Build/GivenThatWeWantToShutDownTheBuildServers`),
  the one `dotnet` command the CLI guide listed without one. An asm build with node reuse
  leaves MSBuild processes running that hold the SDK's task assembly: its nodes, and with the
  .NET 11 SDK the MSBuild server, which `dotnet build` uses by default (measured: SDK 10.0.101
  leaves `dotnet` nodes, 11.0.100 a server and nodes run by its `MSBuild` apphost).
  `dotnet build-server shutdown --msbuild` stops each, and the next build stays incremental. The
  test runs on every machine: a private `MSBUILDNODEHANDSHAKESALT` confines the shutdown to its
  own processes (measured: under another salt they kept running), and it never runs the plain
  command, which also stops the machine's C# compiler server.

### Fixed

- **On the .NET 10 SDKs, an asm package's `BinariesCopyPath` layout loads in F# and Visual
  Basic apps too.** The package's targets move its native files (`native/{rid}` and the like)
  by setting `DestinationSubPath` on NuGet's items, and the .NET 11 SDK writes that place into
  each `deps.json` entry as `localPath`, which the host loads from. The .NET 10 SDKs never write
  `localPath` (measured on 2026-12-04: the same project and packages rebuilt with SDKs 10.0.101
  and 10.0.404 got none, and 11.0.100 wrote `native/<rid>/…`), so the files moved but the host
  looked for them where NuGet would have put them: an F# or Visual Basic app, which has no
  generated loader, failed with `DllNotFoundException`, portable and RID-specific alike (a C#
  app loaded through its loader, which hid it). CI's x64 machines, which build with 10.0.404,
  found it in the chain tests (run 46701351085). Now the package's own targets write the
  `localPath` after `GenerateBuildDependencyFile` and `GeneratePublishDependencyFile`, on a .NET
  SDK below 11 and only for the files they moved, through a small inline task
  (`RoslynCodeTaskFactory`): the package's consumers have no task assembly of AsmFoundation.Sdk's.
  The fix is in the asm package, so a package packed by 0.4.0 keeps the old behaviour: pack it
  again with 0.5.0.
- **A wrapper that takes an asm package with `PrivateAssets="all"` carries its libraries**
  (OpenBugs OB-3). A .NET library with `<PackageReference Include="Calc" Version="1.0.0"
  PrivateAssets="all" />` packed only its own assembly: no native file and no dependency (a
  private reference flows to nobody), without a word, and every user of its package failed
  with `DllNotFoundException`. Now its package carries every RID's library under
  `runtimes/<rid>/native/`, at the path each has in the asm package, as a private
  `ProjectReference` to the asm project always did, and its users run. The asm package's own
  targets do it (`_AsmPackageEmbed_<id>`, in `TargetsForTfmSpecificContentInPackage`), since a
  library that only takes packages never imports AsmFoundation.Sdk's: so a package packed by
  this SDK carries the fix, and one packed by 0.4.0 does not. A library for several target
  frameworks packs the files once (the first framework whose reference is private; the same
  file twice is NuGet's NU5118, an error under `TreatWarningsAsErrors`). The library's package
  carries no targets of ours: its users have NuGet's layout, and `BinariesCopyPath` on their
  reference to it does not move the files. The private `ProjectReference`'s embedding still
  packs per framework (NU5118 for a wrapper of several; filed as OB-8).
- **A C# project below .NET 7 that names the bindings gets `ASM0151`, not a bare compiler
  error** (OpenBugs OB-6). The C# bindings need .NET 7 (their string wrappers use
  `Utf8StringMarshaller`), so a `netstandard2.0`, .NET Framework or `net6.0` project gets none,
  by package (`contentFiles/cs/net7.0`, which NuGet gives no older framework) or by project; its
  first use of them failed with `CS0103` or `CS0400`, which say neither why nor what to do. Now
  `ASM0151` stands at the name too: "Chainadd is in the C# bindings of the asm library chainadd
  (the package Chain.Asm), and this project targets netstandard2.0 … Target .NET 7 or later
  (net8.0), or declare the functions yourself with [DllImport("chainadd")]". A new analyzer in
  the bindings assembly (`UnavailableBindingsAnalyzer`) reports it, only at names that bind to
  nothing, so a project that declares the import itself (even in a namespace and class named as
  the bindings would be) builds as before; the SDK's targets (`_AsmBindingsUnavailable`) and the
  asm packages' (`_AsmPackageBindingsUnavailable_<id>`) add it to a project below .NET 7 only
  where a word search of its C# files finds the bindings' namespace, with the API files marked
  `AsmBindingsUnavailable` and `AsmBindingsOrigin`; the generator skips marked files.
  `AsmWriteBindings`' `Libraries` items carry each library's `Namespace`. F# below .NET 7 still
  gets F#'s own `FS0039`: the analyzer is C#'s (filed as OB-7).
- **`PublishItemsOutputGroup` of a project with several RIDs was empty** when asked without a
  `RuntimeIdentifier`, while `dotnet publish` of the same project publishes every RID into
  `publish/<rid>/`. IDE publish profiles, installer projects and packaging tools read that group
  to learn what a publish copies, so they published nothing. The RID outer build now asks each
  RID's build for its group and lists every item under its RID's folder (`linux-x64/libadd.so`,
  with the `OutputPath` that `dotnet publish` copies it to). A test compares the group with what
  the publish then writes.
- **llvm-mc's warnings have stable codes** (GNU-syntax `.s` sources: ARM64, WebAssembly).
  MSBuild read llvm-mc's output itself and gave each warning a code it made up anew in every
  build ("G" and eight hex digits; measured with SDKs 10.0.101 and 11.0.100), so neither
  `NoWarn`, `-nowarn:` nor `-warnaserror:` could name one. The new task `AsmLogLlvmMcMessages`
  logs llvm-mc's messages instead: each warning llvm-mc is known to give has a name of the SDK's
  (`mc-fill-size-truncated`, `mc-fill-pattern-truncated`, `mc-fill-negative-count`,
  `mc-fill-negative-size`, `mc-macro-positional`, `mc-user` for a `.warning` directive), every
  other warning and every llvm-mc error the code `llvm-mc`, at its file, line and column; one
  from a macro's expansion is placed where the source invokes the macro, and one without a
  place of its own (llvm-mc's own `error:` lines, a WebAssembly writer crash's `LLVM ERROR`)
  at the source, by its full path, as llvm-mc's located messages name it: not at the
  generated wrapper in `obj/` that `ImplicitUsings`, WebAssembly and `STRUCT` lines have
  llvm-mc assemble (the release's first builds named that wrapper; found by the asmsdk
  plugin's evaluation controls, pinned by
  `WebAssemblyTests.A_wasm_writer_crash_is_reported_at_the_source_not_its_wrapper`). `NoWarn`,
  `WarningsAsErrors` and `WarningsNotAsErrors` take these codes as they take NASM's names, and
  a change to them assembles the `.s` sources again.

- **A solution with x64 or ARM64 platforms failed to build an asm library for several RIDs.**
  Microsoft.NET.Sdk copies the solution platform (`Platform`, Visual Studio's dropdown) into
  `PlatformTarget`, and .NET's own check then stopped every RID of the other architecture with
  `NETSDK1032` ("The RuntimeIdentifier platform 'linux-arm64' and the PlatformTarget 'x64' must
  be compatible"), so the apps that referenced the library were never built. Each RID's build
  now names its own architecture, so every RID builds under any solution platform, into
  `bin/<Platform>/` as a `.csproj`'s outputs go (the owner's choice, "Every RID, any platform").
  A solution's per-project mappings work with it: a `.slnx` that builds the asm project as
  Release under its own `Staging` configuration, with the C# app kept at Any CPU under x64,
  builds each project with its mapped pair, the app's reference included. Found by measuring
  the integration's gaps; tested by `Build/GivenThatWeWantToBuildASolutionWithPlatforms`.

- **An `AssemblyName` set in `Directory.Build.targets` split an asm project's outputs.** The
  binary kept the earlier name, while the API file, the C header and the import library took the
  later one. On Windows that gave `lib.dll` beside `fromtargets.dll.lib` and `fromtargets.h`,
  and the import library and the bindings named a library that did not exist. A late
  `AssemblyName` now renames no output, as in .NET, where `TargetName` is fixed before
  `Directory.Build.targets` is read. Found by the new
  `GivenThatWeWantToSetPropertiesInDirectoryBuildProps`.

- **The `deps.json` of a trimmed app (`PublishTrimmed`) did not list its asm libraries.** When
  publish writes its own `deps.json` (trimming, a runtime store, a package left out of publish),
  the SDK edited `PublishDepsFilePath`, the publish folder's copy. The .NET SDK writes the file
  in `obj/` and copies it there afterwards, so a first publish found nothing to edit and a later
  one edited a copy that was then replaced (measured with SDKs 10.0.101 and 11.0.100). The app
  still ran when the library sat in the app folder, or when the generated loader found it. With
  `BinariesCopyPath="native"` and no generated loader (`AsmGenerateNativeLibraryLoader=false`,
  or a VB or F# app), it failed with `DllNotFoundException`. The SDK now edits the file the .NET
  SDK generates (`IntermediateDepsFilePath`), which publish then copies, or a single-file
  publish bundles. Found by the new `Publish/GivenThatWeWantToPublishATrimmedApp`; the coverage
  run of 2026-11-26 had listed the target as never run.

- **`GeneratePackageOnBuild=true` failed the build of a library for two RIDs or more.** NuGet
  packs after every build that is not an inner build, and each RID's build packed the whole
  package at the same time as the others: "The process cannot access the file
  '<id>.<version>.nupkg'" (measured with four RIDs: three errors beside the one package that was
  written). A RID's build is now an inner build for NuGet (`IsInnerBuild`), as a framework's
  build of a multi-targeted .NET project is. Only the build without a RID packs, once, after
  building every RID. As with `dotnet build -f` in .NET, `dotnet build -r <rid>` writes no
  package. Found by the new `Pack/GivenThatWeWantToPackAnAsmLibrary`.

- **With the .NET 10.0.1xx SDKs, a project referencing an object files project failed to link**
  (`duplicate symbol`): those SDKs' NuGet writes an asm project's assets file so that its own
  project references come back as transitive ones, and the .NET SDK added each as a second
  `ProjectReference` (measured with SDK 10.0.101; SDK 10.0.404 and 11.0.100 do not), whose
  objects reached the linker again. A reference added that way is dropped now when it names a
  project the project references itself.
- **`dotnet build -graph` failed for a project referencing a `freestanding;libc` asm project**
  (`MSB4057: The target "GetNativeManifest" does not exist`): asm projects declared no
  `InnerBuildProperty`, so the static graph sent a framework build's targets to the
  multi-targeted outer build. They declare `TargetFramework`, as C# projects do.
- **`dotnet clean` left a library's `<name>.h` and `<name>.api.json`** in
  `bin/<Configuration>/<tfm>/` (also with `-o`, an artifacts path and `TargetFrameworks`): the
  RID outer build, which writes them, never recorded its files for clean. It runs
  `IncrementalClean` now, which also deletes such a file when a later build writes none.
- **The use-current-runtime switch (`--ucr`)** built the project's default RIDs: a publish or
  pack warned `ASM0013`, and `-o` got a RID folder. It now builds this machine's RID, as
  `-r <rid>` does (Microsoft.NET.Sdk sets `RuntimeIdentifier` from it only after AsmSdk had
  chosen the RIDs).
- **A publish profile's `RuntimeIdentifier` was ignored** (`dotnet publish -p:PublishProfile=X`,
  `Properties/PublishProfiles/X.pubxml`): Microsoft.NET.Sdk imports the profile after AsmSdk
  chose the RIDs. AsmSdk imports .NET's own profile file first now, when the profile exists.
- **A project's own `RuntimeIdentifier` did not reach the asm projects it references.** A RID in
  the project (or from a publish profile, or the use-current-runtime switch) is an ordinary
  property, which no reference inherits: the referenced projects were built for their default
  RIDs, and a program failed to link a static library of its RID ("undefined symbol"). Every RID
  build now passes its RID to its asm references explicitly.
- **`dotnet watch` ignored `.inc` edits:** it watches Compile items, and include files are None
  items. They are `Watch` items now, with `CustomAdditionalCompileInputs`.
- **A .NET tool packed with `-p:PackageId=<id>` on the command line failed:** the global property
  outranked each RID package's `<id>.<rid>`, so all of them wrote `<id>.<version>.nupkg` at once
  ("being used by another process"). The top-level pack now passes each RID package its id; a
  pack of one RID (`-r`) with such a `PackageId` stops with `ASM0056`, which says what to do.
- **`--include-symbols` with `SymbolPackageFormat=snupkg` wrote an empty `.snupkg`,** which
  nuget.org refuses: that format holds portable PDBs, and an asm package has none. An asm
  package makes no `.snupkg` now, and the pack says why; the legacy `.symbols.nupkg` is unchanged.
- **The Linux and macOS C library lists lacked common calls:** `getcwd`, `chdir`, `fchdir`,
  `readlink`, `remove`, `mkstemp`, `gethostname`, `fseek`, `ftell`, `rewind`, `feof`, `ferror`,
  `clearerr`, `ungetc`, `strtok`, `strpbrk`, `strsep`, `memmem`, `toupper`, `tolower`, `abs`,
  `labs`, `llabs` and `atof`, and on Linux `realpath`, `opendir`, `readdir`, `closedir` and
  `rewinddir` too (osx-x64 has two versions of those three, as of `stat`). A program calling one
  failed to link for Linux or macOS with "undefined symbol" unless it added an `AsmLibcSymbol`.
- **Corrections in the docs:**
  - the extending guide said a referencing `.csproj` calls
    `GetTargetPathWithTargetPlatformMoniker`; that target never runs, and the asm project's
    `Build` returns no item;
  - the guides said llvm-mc's warnings have no code; MSBuild gives each one that changes from
    build to build;
  - the CLI guide now names `-p:UseCurrentRuntimeIdentifier=true` beside `-r <rid>` for
    `dotnet run`, which has no `--ucr`;
  - the IDE guide says which Visual Studio goes with which SDK and why (`minimumMSBuildVersion`);
  - seven pages still told users to add `<AsmFlags>-Xvc</AsmFlags>` for NASM's messages to
    become MSBuild diagnostics (the project reference, the CI, IDE, project, troubleshooting and
    NASM guides, the toolchain's tools page), which the SDK has passed itself since 0.3.0;
    they say what the build does now (`-Xvc` and `-Z`, each warning with its code), and the
    NASM guide silences a warning with `NoWarn`, not `AsmFlags`;
  - the project reference's warning properties name llvm-mc's codes, `TreatWarningsAsErrors`
    covers llvm-mc, and its intro says the defaults are 0.5.0's (it said 0.3.0's);
  - the platforms guide names 0.5.0's RID sources (`--ucr`, a publish profile, a referencing
    project's own RID) and solution platforms; "seven RIDs" became eight or ten where they
    were stale (troubleshooting's `ASM0011`, the CI guide, the interop guide's NuGet example).

### Changed

- **Toolchain 0.2.1** (the owner's choice of 2026-12-01, for the package icon). The five
  `AsmFoundation.Toolchain` packages hold the same NASM 3.02 and LLVM 23.1.5 tools as 0.2.0,
  from the same pins in `toolchain/versions.json`, under a new version whose packages carry the
  icon. It is 0.5.0's default `AsmToolchainVersion`, so the first restore with 0.5.0 downloads the
  build machine's package once more (41 MB for win-x64).
- **`TreatWarningsAsErrors` makes llvm-mc's warnings errors**, as it makes NASM's (`-w+error`);
  before, they stayed warnings under it. `WarningsNotAsErrors` keeps one a warning, and `NoWarn`
  turns it off, as for NASM. The source of a warning made an error loses its object, which
  llvm-mc wrote anyway, so the next build reports the error again instead of finding the object
  up to date. A project that builds `.s` sources under `TreatWarningsAsErrors` and has llvm-mc
  warnings now fails, naming each code: list it in `WarningsNotAsErrors` or `NoWarn`, or fix
  the source.
- **An app where none of a library's builds fits now says so.** The generated loader of a .NET
  5+ C# app throws a `DllNotFoundException` at the first call: *"The asm library add has no build
  that fits this process (linux-musl-x64 or linux-x64; .NET reports linux-musl-x64). The app
  carries builds for: win-x64, osx-arm64. Add linux-musl-x64 to the RuntimeIdentifiers of add's
  project…"*. It also names a build that is there but cannot be loaded, with the reason. Before,
  .NET's own message said only that the library could not be loaded. A library whose project
  sets `OptionalOnUnlistedRuntimes=true` is left to the app as before, because code that copes
  without it catches .NET's exception or calls `NativeLibrary.TryLoad`. The owner's rule
  (2026-11-27): "we can have all payloads delivered and if theres a fit we are good and if no
  then we throw an exception", with an AnyCPU app in an Alpine container as the example. That
  example works: the freestanding `linux-x64` build serves musl (tested in
  `mcr.microsoft.com/dotnet/runtime:10.0-alpine`).
  `NativeLibrary.TryLoad` raises the same resolving event as a `[DllImport]` call, and the
  loader cannot tell the two apart, so for a library that is not optional the exception reaches
  `TryLoad`'s caller instead of a `false` (CI's ARM64 machines found it: the interop tour's
  probe of an x64-only library ended in a `TypeInitializationException`). The owner's choice
  of 2026-12-04 keeps the exception, with `OptionalOnUnlistedRuntimes` as the way out for an
  app that copes without the library, and the message now ends with that advice: *"If the app
  copes without add (NativeLibrary.TryLoad, which this exception also reaches), set
  OptionalOnUnlistedRuntimes=true in its project."* (the .NET Framework loader's message too).
- **The repository's README** takes the AsmFoundation family's form, the layout of NumSharp's
  and OptunaSharp's: the docs home page's byte A as its mark, the tagline with a second line,
  badges, the .NET SDK as the compatibility target, "How a build works" drawn in the mark's
  blocks, the features, the languages, the platforms, the Claude Mythos security review, the
  Wasm Demos' cards, and a quick start from the templates followed by the three files they
  stand for. Its drawings are in `docs/images/readme/`, each with a twin for GitHub's dark theme.
  The packages' own READMEs are unchanged.
- **Wasm Demos: bigger numbers that still run at 60 frames a second on a 2.5 GHz core** (the
  owner's requests of 2026-12-01, "put radical numbers that work on 2.5GHz cpus" and "add 1m and 2m
  to particle swarm", the swarm's taken back the same day: "remove 1m and 2m to particle swarm, too
  much"). Each figure is cycles a frame, measured under Node on one i9-13900K core
  pinned by affinity with its clock sampled (about 2.89 GHz: the shell's processes run
  throttled), and the time that makes at 2.5 GHz:
  - **Particle swarm:** 500,000 particles at first (the owner's pick), choices 120,000, 240,000
    and 500,000; a million and two million were tried, at 7.5 and 14.4 ms a frame at 2.5 GHz, and
    taken out ("too much": the swarm's core filled with white). The density now fades before the
    step, and each group of four particles adds its shares right after it moves, its four pixels
    from one `i32x4`, so no position is read twice; the colours go four pixels a loop. The same
    pixels as before, bit for bit, and 2.2 times as fast at 120,000: 3.7 million cycles a frame
    there and 10 million at 500,000 (1.5 and 4.1 ms at 2.5 GHz).
  - **Life:** 8192 by 8192 cells, 67 million (it was 4096 by 4096): about 23 million cycles a
    frame, 9 ms at 2.5 GHz. `check.mjs` steps the whole board three generations against the
    cell-by-cell reference.
  - **Galaxy collision:** 3,072 stars at first (9.5 million pairs a frame, about 24 million cycles,
    9.5 ms at 2.5 GHz); 4,096 stays a choice (15.4 ms there). Taking two bodies a pass was tried
    and dropped: a pair's square root and division share the core's one divider, so it ran no
    faster, and slower at 2,048.
  - The cloth (about 15 to 18 million cycles, 6 to 7 ms) and the fluid (about 16 million, 6.4 ms)
    already fit; the ray-marched scene refines as fast as the core allows.
- **Wasm Demos: the mouse's gestures in a row under each demo** (the owner's pick of 2026-11-27,
  "Gesture row in the strip", after "the controls are not showing properly, mouse interactions
  like scroll to zoom, click left or right"). The gestures worked, checked with real mouse
  events in Chrome, but only a line of text named them. Now each demo's strip ends in a row of
  its gestures, each beside a small mouse with the button or the wheel it takes lit: Life's
  scroll to zoom, drag to move and right-drag to draw; the ray-marched scene's drag to turn and
  scroll for nearer or farther; the swarm's move and hold to push. The help lines under the
  demos are shorter.
- **Wasm Demos: each demo's controls in a strip joined to its frame, and a particle count for
  the swarm** (the owner's picks of 2026-11-26). The frame's border continues round a strip under
  it, with the controls on the left and the live figures on the right. In a narrow window the
  figures drop to a line of their own. The swarm adds a Particles choice of 120,000, 240,000 or
  500,000:
  - **The module:** its arrays have room for 500,000 particles (four arrays of 2,000,000 bytes)
    and its loops step the chosen count. The count is a `demo_command` of its own, the number
    itself (a multiple of 4 from 4 to 500,000), so all three modules keep one interface;
    `demo.js` sends a `<select data-command>`'s value when it changes, and once at start.
  - **Changing the count:** a larger one keeps the swarm and scatters only the newcomers on the
    ring; a smaller one drops particles at once.
  - **The look:** each particle adds 18 × √(120,000 / count) to the density: 18 at 120,000 as
    before, 12.7 at 240,000, 8.8 at 500,000. This was the owner's pick between keeping the
    brightness (2,160,000 / count: the same shape, a finer grain) and 18 at any count (at
    500,000 the core saturated into solid ink).
  - **Measured** under Node on an i9-13900K: 2.7 ms a frame at 120,000, 3.9 ms at 240,000 and
    6.3 ms at 500,000, of which colouring the frame is 1.5 ms at any count.
  - **Checked:** `check.mjs` steps 240,000 and 500,000 particles against the reference, bit for
    bit. It also checks the kept swarm and the newcomers on the ring, the density each frame
    adds, the way back to 120,000, and six commands that are no count. `swarm.wasm` is 3.7 KB
    (it was 2.5).
- **The supported .NET SDKs are stated: .NET 10, every band, and .NET 11** (the owner's decision
  of 2026-11-26). The "What you need" section of Getting started now says so and names the CLI
  features that depend on the band. It used to say only that CI used .NET 10, which was no
  longer true: the Arm64 runners build with 11.0.100. The README's Development section now reads
  "10 or 11, both supported" instead of "10 or later".

### Removed

- **The target `GetAsmRuntimeIdentifiers`**, which returned an asm project's declared RIDs to
  the consumer targets: `GetAsmConsumerInfo` has carried the same list (its
  `RuntimeIdentifiers` metadata) since 1f26e85, and nothing called the old target. A project of
  your own that called it asks `GetAsmConsumerInfo` instead (no alias: the owner's rule of no
  backward compatibility).

## [0.4.0] — 2026-11-26

WebAssembly is AsmSdk's third assembly target: `browser-wasm` and `wasi-wasm` build from LLVM's
WebAssembly assembly on every build machine, and a .NET WebAssembly app links the library into
its runtime. An asm library's `PROTO` and `STRUCT` lines give every C# project that references
it, as a project or as its package, C# bindings with nothing declared by hand, and C a header.
Programs run with `dotnet run`, publish with the libraries they link, and pack as .NET tools.
The new `AsmFoundation.Templates` package's `dotnet new` templates create libraries, programs, a
C# app with its asm library and tests, and their WebAssembly twins; a project that lists no
`RuntimeIdentifiers` builds for the build machine; `ImplicitUsings` writes every source's
platform lines. `linux-musl-arm64` is the eighth native RID. Toolchain 0.2.0, unchanged, comes
with it.

Migration from 0.3.0, without a compatibility layer. Each old name stops the build with an error
that shows the new line:

| 0.3.0 | 0.4.0 |
|---|---|
| `<AsmSource Include="…" />`, `<AsmSource Remove="…" />` | `<Compile Include="…" />`, `<Compile Remove="…" />` (`ASM0110`) |
| `<AsmInclude Include="../common/**/*.inc" />` | `<None Include="../common/**/*.inc" />`; any other file a source reads is a `CustomAdditionalCompileInputs` item (`ASM0111`) |
| `EnableDefaultAsmItems` | `EnableDefaultCompileItems` (`ASM0112`) |
| `<AsmLinkLibrary Include="…" />` | `<NativeLibrary Include="…" />` (`ASM0109`). A package packed with 0.3.0 adds `AsmLinkLibrary` items too: pack it again |
| a project that lists no `RuntimeIdentifiers` stops with `ASM0010` | it builds for the build machine's RID; `ASM0013` warns when a pack or a portable publish would ship that RID alone |
| `default rel`, `%include "asmsdk.inc"` and Linux's `.note.GNU-stack` written in every source | `ImplicitUsings` (on) writes them. Sources that write them still build. A source that relied on NASM's implicit `default abs` writes `default abs`; `<ImplicitUsings>disable</ImplicitUsings>` gives raw NASM |
| `<AsmFlags>-w-label-orphan</AsmFlags>` | `<NoWarn>label-orphan</NoWarn>` (`AsmFlags` still passes anything to NASM) |
| a file named `x.wasm.s`, `x.browser.s` or `x.wasi.s` is an ARM64 source | a WebAssembly source: rename an ARM64 file named so |
| a shared library's `ProjectReference` to a static library becomes a dependency of its package | private (`PrivateAssets="all"`): the code is linked in. `PrivateAssets="none"` keeps the dependency |
| `FUNCTION` after `[section .foo]` stays in `.foo` | it goes back to the last `section` line's section: `asmsdk.inc`'s macros start with NASM's `__SECT__` |

### Added

- **WebAssembly, the third supported target** (the owner's choice of 2026-11-23, from a measured
  ranking of six candidates). Two new RIDs, under .NET's names: `browser-wasm` and `wasi-wasm`.
  The code is LLVM's WebAssembly assembly in `.s` files qualified for it, and the bundled
  `llvm-mc` and `wasm-ld` build it on every build machine.
  - **Sources:** `name.wasm.s` (both RIDs), `name.browser.s`, `name.wasi.s`, or the RID itself.
    No unqualified file builds WebAssembly. `unix` stays Linux and macOS.
  - **Outputs:** a `Library` is a module (`name.wasm`, exporting its `FUNCTION`s or its
    `ExportsFile`'s names, and its memory) plus an archive (`name.a`; `AsmProduceStaticLibrary`
    is `true` by default there). A `StaticLibrary` is the archive. A `wasi-wasm` program is a
    WASI command entered at `_start`. Names carry no `lib` prefix.
  - **A library's archive holds what its module holds:** its objects, and the static libraries
    and object files it links (llvm-ar's MRI `ADDLIB`). A native shared library contains them
    the same way, which is why its static library references are private by default, and a .NET
    app or a package consumer needs only the one archive. Measured: the merged archive links
    alone, and next to the original static library in either order, without a duplicate symbol.
  - **`asmsdk-wasm.inc`**, the WebAssembly platform layer, which ImplicitUsings and
    `asmsdk-gnu.inc` bring:
    - `FUNCTION name, (params) -> (results)`, `LOCAL_FUNCTION`, `HIDDEN_FUNCTION`, `ENDFUNCTION`;
    - `IMPORT_FUNCTION module, name, sig`, `EXTERN_FUNCTION`;
    - `CALL`, `TAILCALL` (a call and a return), `ADDRESS`;
    - `RODATA`, `DATA`, `BSS`, `ENDDATA`.
  - **Defines** `WASM`, `BROWSER` or `WASI` (and the usual ones) reach a wasm source as labels.
    llvm-mc's wasm object writer stops on any constant symbol, `--defsym` included (measured:
    "WASM: absolute addressing not supported!").
  - **Features:** llvm-mc accepts SIMD128 and tail calls (`-mattr=+simd128,+tail-call`). It
    writes no `target_features` section, so a module needs them only if its code uses them.
  - **.NET WebAssembly apps link asm projects.** A `browser-wasm` app (Blazor WebAssembly,
    `wasmbrowser`, `wasmconsole`) or a `wasi-wasm` app that references an asm library, static
    library or object files project gets their archive or objects as `NativeFileReference`
    items. Its build links them into its runtime (Emscripten, or the WASI SDK). The P/Invoke
    module is the asm project's `AssemblyName`, so `[LibraryImport("calc")]` works as
    elsewhere. For .NET 10's WASI build, the consumer targets also name the module, which that
    build otherwise leaves out of its P/Invoke table (`DllNotFoundException`, measured with
    10.0.15). A package of a wasm library does the same through its props, under
    `native/<rid>/<tfm>/` (nothing under `runtimes/`).
  - **`dotnet run` starts a `wasi-wasm` program in wasmtime** (from `PATH`) after the machine's
    own builds. `AsmRunIn=Wasi` asks for that alone.
  - **New diagnostics:**
    - `ASM0016`: a `libc` module or WASI program; the bundled wasm-ld links no C library.
    - `ASM0017`: a program for `browser-wasm`.
    - `ASM0018`: a define with a value, which a label cannot carry.
    - `ASM0019`: llvm-mc's wasm writer crashed. It names the source and the usual three causes:
      a `.set` constant, a data label without a size, a function outside its own section.
    - `ASM0026`: a source cannot be read for its wrapper.
    - `ASM0021` and `ASM0023` gained their WebAssembly forms.
    - `ASM0030` refuses a pattern in a module's exports file.
    - `ASM0005` stops a System toolchain without `AsmLinkerCommand` (`wasm-ld`).
    - `ASM0054`: a .NET WebAssembly app links asm projects, or an asm package, and .NET has no
      native WebAssembly build for the app's .NET version. The message names the fix. Without
      that build .NET compiles the app as plain IL, ignores `NativeFileReference`, and says
      nothing. Measured on GitHub's windows-2025 image: SDK 11.0.100 with Visual Studio's
      `wasm-tools`, which serves `net11.0`, built a `net10.0` app with no `AppBundle`. The fix:
      the workload, on the SDK of the app's own .NET. On a later SDK it depends on how the app is
      made (the owner's choice of 2026-11-25, "Correct the claim"; measured with SDK 11.0.100 and
      `wasm-tools-net10`): an app made with `Microsoft.NET.Sdk.WebAssembly` (`wasmbrowser`,
      Blazor WebAssembly) built and ran with that workload, asm code included, so the message
      names it; one made with `Microsoft.NET.Sdk` and `RuntimeIdentifier` `browser-wasm`
      (`wasmconsole`, `asmwasmapp`) did not build with it, .NET's own targets stopping every
      `net10.0` one, with asm code or without, so the message names the app's own SDK
      (`global.json`) and says why. A WASI app needs its own SDK too: SDK 11.0.100's WASI build
      serves only `net11.0`.
    - `ASM0055` (a warning, the owner's choice of 2026-11-25, "Build warning"): a *build* of a
      browser app that links asm code, with `RunAOTCompilation=true`, interprets the C#, since
      .NET compiles ahead of time only when it publishes (measured: the build's
      `dotnet.native.wasm` was byte-identical to one without the property). Once per build, from
      the consumer targets or a package's props; never in a publish, nor with
      `RunAOTCompilationAfterBuild`. `NoWarn` silences it, as it does any MSBuild warning.
  - **Release builds of browser apps run without .NET's debugger** (the owner's choice of
    2026-11-25, "SDK default in Release", with Debug set as well). .NET writes `debugLevel: -1`
    into every build's boot configuration, and in Chromium and Firefox its runtime then starts
    the debugger, which keeps the interpreter unoptimized. AsmSdk sets `WasmDebugLevel` for the
    build of a browser app that links asm code, from the consumer targets and from a package's
    props: `0` in Release, `-1` in Debug. A value the app sets wins; other configurations and
    every publish keep .NET's. Measured with `Crc32C.Browser` in Chrome: 128 to 158 MB/s for the
    C# with the default, 11.6 to 12.2 MB/s with `-p:WasmDebugLevel=-1` (unpinned runs). A
    build's runtime still links .NET's debugger (about 120 KB), never started at level 0: .NET
    decides what it links before these targets are read.
  - **Measured end to end** in `WebAssemblyTests`, with .NET 10.0.15, Node 22 and wasmtime 39:
    - the modules run in Node;
    - the WASI program runs in wasmtime and through `dotnet run`, and exits with its
      `proc_exit` code;
    - a .NET browser-wasm app links a library, a static library and object files, from
      projects and from a package, and runs in Node; so does the same app made with .NET's
      WebAssembly SDK (`WasmWebSdkApp`, `WasmWebSdkPackageApp`), and each Release build says
      `debugLevel: 0`;
    - a .NET wasi-wasm app links them and runs in wasmtime.

    Traps found on the way, each documented in the WebAssembly guide:
    - .NET's browser build runs wasm-opt without tail calls, so it refuses `return_call`;
    - a bare `.text` does nothing in llvm-mc's wasm parser;
    - `.bss` and `.rodata` are unknown directives;
    - `.int32` takes one value;
    - wasmtime refuses misaligned WASI pointers;
    - llvm-mc's type checker refuses an untyped `select`, and `.set` cannot be redefined.
  - **C# bindings for WebAssembly** (the owner's choices of 2026-11-24: records kept in the
    module, one API for every RID):
    - **Records.** `PROTO` and the function macros of `asmsdk-wasm.inc` write their records into
      the object's `asmapi` custom section, and the SDK reads them like `.asmapi`.
    - **An exact check.** A function's record carries its whole wasm type, so **ASM0132** compares
      the PROTO line, lowered to wasm (pointers and the integers of 32 bits or fewer are `i32`,
      `int64_t` is `i64`, `float` `f32`, `double` `f64`), with that type.
    - **One API.** The wasm RIDs join **ASM0133**'s comparison with the native RIDs.
    - **Self-describing modules.** wasm-ld keeps the section in the module (even with
      `--strip-all`), so JavaScript reads the API with `WebAssembly.Module.customSections`.
    - **Bindings for .NET WebAssembly apps.** Such an app gets generated bindings from its RID's
      API file.
    - **The placement guard.** A `PROTO` or `FUNCTION` inside a function body stops the build: a
      record written there took the rest of the body with it (measured: the module linked
      without the function's `end`). llvm-mc's wasm parser has no `.pushsection`, so
      `ENDFUNCTION` defines a `.L` label and `FUNCTION` redefines a macro that tests it.
    - **Not yet: `STRUCT`.** It stays an error in wasm sources, because its offsets would be
      constants, which the wasm writer refuses even with `.L` names.
  - **Templates `asmwasm` and `asmwasmapp`:**
    - `asmwasm` is a WebAssembly library, with a `run.mjs` that calls it from Node.
    - `asmwasmapp` is a solution: a .NET browser-wasm app and the library it calls. `dotnet run`
      works through `WasmAppHost`, which needs the app's `runtimeconfig.template.json` naming
      Node; without it, the run stops with "no perHostConfigs found" (measured).
  - **Samples:**
    - `samples/HexDump` gains a WASI build, `main.wasi.s`: 2.5 KB, byte-identical to `xxd`. It
      opens files with `path_open` under the preopened folder, and gives main.asm's words for
      its errors (a directory is found with `fd_filestat_get`).
    - `samples/Crc32C` gains `crc32c.wasm.s`, slicing-by-8 with tables computed on the first
      call. WebAssembly has no CRC instruction, so the hardware exports trap.
    - `samples/Crc32C.Browser`, a .NET browser-wasm app, checks the library against
      `BitOperations.Crc32C` and the same slicing-by-8 in C#, then times all three. Its page
      (`index.html`, a `[JSExport]` method) checksums a file the visitor drops, all three ways.
      Measured at 1 MiB on one pinned performance core, in Node 22 and Chrome 156
      (`results/2026-11-24-i9-13900K`): the asm runs at 1.24 GB/s, 4.3 to 4.4 times
      `BitOperations.Crc32C` with AOT-compiled C# and 6.7 to 17 times with the interpreter.
      Against the same slicing-by-8 in C#, AOT is a tie (0.98 to 1.06 times), and the
      interpreter 5.2 to 8.0 times slower.
    - **Measured trap:** a .NET browser app's *build* bundle says `debugLevel: -1`. In Chromium
      and Firefox .NET then starts its debugger, which keeps the interpreter unoptimized; the
      jiterpreter compiles nothing. The C# ran at 5 to 7 MB/s, against 134 MB/s with
      `debugLevel: 0`. `Crc32C.Browser` sets `WasmDebugLevel` to 0 in Release, and the SDK now
      does the same for every browser app that links asm code (above). Also measured: AOT
      happens at `dotnet publish` only, which a build now says (ASM0055).
    - **The Wasm Demos** (the owner's choices of 2026-11-25): three `browser-wasm` modules
      written by hand, running in the documentation site under its new **Wasm Demos** section
      (`docs/demos`), "only wasm": each module simulates, draws every pixel of its frame, picks
      its colours (light or dark, as the site's theme) and handles the pointer; the page's
      `demo.js` only starts it and copies the frame to a canvas. Beside each demo: live figures
      on one core, the kernel's source, and how to build one. `samples/WasmDemos`:
      - `Life`: Conway's Life on a 4096 x 4096 torus, bit-sliced (128 cells per `v128`, full
        adders on bit-planes), with pan, zoom (8 pixels per cell to 8 cells per pixel) and
        drawing; 3.3 KB. Under Node on an i9-13900K, a generation of all 16,777,216 cells takes
        about 1.3 ms (13 billion cells a second, one core).
      - `Ray`: three spheres and a floor with soft shadows, marched four rays per `f32x4` with
        lane masks, in passes of 8, 4, 2 and 1 pixels; 4.9 KB. The full picture (688,560 rays)
        takes about 130 ms under Node.
      - `Swarm`: 120,000 particles pulled to the pointer, four per `f32x4`, with a fading density
        image; 2.5 KB; about 2.8 ms a frame under Node.
      - `check.mjs` holds each against a reference: Life's generations cell for cell against
        Conway's rule, the swarm's step bit for bit against single precision, the ray picture bit
        for bit against a renderer that repeats every f32 operation. ExampleTests runs it, and
        checks that the modules the site serves are the build's, byte for byte.
      - Found on the way, now in `asmsdk-wasm.inc`, the guide and the troubleshooting page:
        llvm-mc reads a float operand as a double and refuses any it cannot prove exact (a
        decimal passes only when it is a double whose significant digits fit in 63 bits:
        "Cannot parse real" otherwise; an integer is "invalid operand for instruction"), so
        constants are hex floats; an f32 operand more precise than an f32 is rounded without a
        word; and a `local.tee` whose value nothing takes is a "type mismatch" at the end of
        its loop. Measured on 9,000 random literals against llvm-mc 23.1.5, every acceptance
        and every stored bit as the rule says (the asmsdk plugin's linter carries it as
        ASMWASM015/016).
  - **Fixed on the way:** an asm library that reaches a .NET WebAssembly app through a .NET
    library (`Crc32C.Browser` through `Crc32C.Net`) is linked into the app like a direct
    reference. The native layout steps now skip a WebAssembly app, which deploys no native file:
    they had stopped it with ASM0040, finding no native build for `browser-wasm`.
  - **CI:** the Windows x64 runner installs the .NET 10 SDK into a folder of its own, with both
    WebAssembly workloads and the WASI SDK, and requires every .NET WebAssembly app test, as
    Linux x64 does. Measured on the way: its image's SDK 11.0.100 with `wasm-tools-net10` did
    not build AsmSdk's `net10.0` browser apps, all made with `Microsoft.NET.Sdk` (.NET's
    ManagedToNativeGenerator: "Could not find assembly 'System.Private.CoreLib'"; on a clean
    install, .NET's own `wasmconsole` app, with no asm code, stopped with
    "WasmAssembliesToBundle item is empty"). An app made with `Microsoft.NET.Sdk.WebAssembly`
    builds with it, so ASM0054 names that workload for that shape only.
    `ASMSDK_TEST_WASM_APPS` also takes a RID list, for a machine that links one runtime's apps
    only.
- **Programs get the asm shared libraries they link.** A program that links an asm shared
  library (a `ProjectReference`, or a package) gets it in each RID's output folder, with the
  run path that finds it there:
  - Linux: `DT_RUNPATH` `$ORIGIN`;
  - macOS: `LC_RPATH` `@loader_path`;
  - Windows: the program's own folder, which the loader searches first.

  On Windows the program links the import library, and the DLL behind it is copied: referenced
  projects and packages now name that file (`AsmRuntimeFile` metadata).
  - `BinariesCopyPath` places the libraries, as it does for a .NET app: the reference's value,
    then the property, then `Auto`, which for a program means its own folder. The run path
    follows the folder (`$ORIGIN/lib/linux-x64`).
  - On Windows a folder other than the program's own is `ASM0047`, since Windows has no run
    path.
  - A program that links no shared library is linked as before.
  - `ASM0048` (a warning) names an import library whose DLL a 0.3.0 package does not name.

  Tests no longer set `LD_LIBRARY_PATH` to run such a program.
- **`dotnet run` runs asm programs.** It builds the program and starts the build this
  machine can run, with the arguments after `--` unchanged. The order:
  1. this machine's own RID, or another build it runs natively (on Linux, one whose loader is
     installed);
  2. one it emulates: `win-x64` on Windows on Arm, `osx-x64` under Rosetta 2;
  3. on Windows, a Linux build through WSL;
  4. a Linux build in a Docker container (`debian:stable-slim`, `alpine:3`, another CPU under
     QEMU).

  `dotnet run -r <rid>` runs that RID. Settings: `AsmRunIn` (`Auto`, `Host`, `Wsl`,
  `Docker`), `AsmRunWslDistribution`, `AsmRunDockerImage`, and `RunArguments` and
  `RunCommand` as in .NET. Errors: `ASM0090` (not a program), `ASM0091` (nothing here can
  run any build, with what was tried), `ASM0092` (not built), `ASM0093` (unknown `AsmRunIn`).
  Measured on Windows x64: `win-x64` natively, `linux-x64` through WSL, `linux-musl-x64`,
  `linux-arm64` and `linux-musl-arm64` in Docker, with quotes and spaces in the arguments
  intact.
- **`dotnet publish` publishes asm programs and libraries:**
  - `-r <rid>` publishes that RID into .NET's folder (or `-o`);
  - without `-r`, every RID the project lists, each into `publish/<rid>/` (`-o <folder>`
    gives `<folder>/<rid>/`), or only the RIDs a referencing project asks for.

  A publish holds the output, its PDB, a program's libraries where `BinariesCopyPath` put
  them, and the files marked `CopyToPublishDirectory` or `CopyToOutputDirectory`. It holds
  nothing the managed pipeline would add: not `obj/<name>.dll` (the MSB3030 of 0.3.0), and
  not a package's `runtimes/` files copied flat. Release by default, as for .NET 8 projects
  (`PublishRelease`).
- **A program as a dependency, the helper-process case:**
  - A .NET project that references an asm program, or its package, gets it with the libraries
    it links. A portable build gets every RID's program in `runtimes/<rid>/native/`, listed in
    `deps.json`; a RID-specific build gets its RID's next to the app. `BinariesCopyPath`
    places it, and its libraries keep their place relative to it, because its run path
    depends on that. The app finds it through `NATIVE_DLL_SEARCH_DIRECTORIES` (the
    [guide](https://asmfoundation.github.io/AsmSdk/guide/programs.html) has the code).
  - An asm program that references an asm program copies it, with its libraries, where its
    `BinariesCopyPath` says, on Windows too.
  - `dotnet pack` of a program puts each RID's program and libraries in
    `runtimes/<rid>/native/`, with props that deliver it to an asm consumer
    (`AsmReferencedProgram` items).
  - `PrivateAssets="all"` on a .NET library's reference to a program puts the program inside
    the library's package.
  - A program's own references default to `PrivateAssets="all"`, since it carries what it
    needs. A consumer no longer gets the program's libraries a second time as references of
    its own, and the program's package depends on nothing.
  - A packed program keeps its libraries next to it: NuGet copies `runtimes/` files flat into
    an app built for one RID. Libraries in a subfolder stop the pack with `ASM0051`.
  - Two files with the same bytes on one path (a library that the app references and that a
    program's bundle also holds) are one file, not an `ASM0044`.

  Measured: a .NET app (portable, RID-specific, and `tools/{rid}`) and an asm program started
  or carried the program, from a project reference, its package, and a .NET library's package.
- **`PackAsTool` packs a program as a .NET tool,** in the package kinds the .NET 10 SDK writes
  for a platform-specific tool:
  - the top-level `DotnetTool` package (`tools/any/any/`) names the command and the package of
    each RID;
  - one `DotnetToolRidPackage` per RID (`tools/any/<rid>/`) holds the program, its libraries
    and data files, with `Runner="executable"`.

  `dotnet tool install -g <id>` installs the machine's package, and the command starts the
  program, with no .NET runtime. `ToolCommandName` names the command. `dotnet pack -r <rid>`
  packs one RID's package. Errors: `ASM0052` (settings file), `ASM0053` (not a program, or
  several target frameworks). Measured: installed and run on Windows x64, and in the .NET SDK
  containers for glibc and Alpine, where the command is a symbolic link into the tool store
  and `$ORIGIN` still finds the library.

- **`linux-musl-arm64`, the eighth runtime identifier:** musl distributions such as Alpine on
  ARM64 (AWS Graviton, Ampere, Linux VMs on Apple silicon). It works like `linux-musl-x64`:
  - ARM64 code is assembled for llvm-mc's `aarch64-linux-musl`, with the `MUSL` define;
  - a qualified `.s` file builds every RID its qualifier names, x64 ones too (as GNU-syntax
    x86-64). So a `.s` qualified `linux-musl` now applies to both musl RIDs, and musl ARM64
    code beside a `name.linux-musl.asm` takes the RID qualifier, `name.linux-musl-arm64.s`.
    Otherwise both files claim `linux-musl-x64`, and ASM0020 names the fix;
  - a `libc` build links against musl's `libc.musl-aarch64.so.1`, and its programs start
    with `/lib/ld-musl-aarch64.so.1`. The SDK's ARM64 `crt1` and `atexit` serve musl as they
    serve glibc: musl's `__libc_start_main` takes the same first three arguments and ignores
    the rest.

  A .NET app built for `linux-musl-arm64` now gets that build itself. Until now NuGet's
  fallback gave it the `linux-arm64` build, which serves code without the C library but
  names glibc's `libc.so.6` otherwise. Measured on Alpine ARM64 (under QEMU): a `libc`
  program, and a .NET app that loads the RID's library.
- **`tests/qa/delivery-matrix.cs`, the delivery QA matrix that proved 0.3.0,** as a .NET
  file-based app: `dotnet run tests/qa/delivery-matrix.cs`. It covers every way a .NET
  project gets an asm library:
  - a direct reference, or one through a class library, with or without `PrivateAssets="all"`;
  - the asm package itself;
  - a .NET package with the binaries inside, or one that depends on the asm package.

  Each is built and published for every RID, in every layout. Every case is then checked by
  file, by object format (llvm-readobj), by `deps.json`, and by running the program wherever
  the machine can: natively, in Linux containers, and for ARM64 under QEMU. On a Windows x64
  machine with Docker that is 94 cases with `linux-musl-arm64` (84 before it), all passing,
  with a negative control (NativeAOT without the generated loader must fail).
- **Scenario tests (`tests/scenarios`): whole small repositories, built and run as a user
  would.** Each folder is a `.slnx` with `.csproj` and `.asmproj` projects, plus a
  `scenario.json` that lists the commands to run on it. The commands can be `dotnet build`,
  `run`, `test`, `publish`, `pack` and `tool install`, or the programs they produce. For each
  command the file says the exit status, the output and the files it must leave. `ScenarioTests`
  runs every scenario as one test, in a fresh copy under `artifacts/scenarios`. The test's name
  lists every command, and its log shows each with its output. Adding a scenario needs no C#,
  and `--filter-trait "Scenario=<Name>"` runs one alone. The first eight:
  - a C# app with an asm library;
  - xunit unit tests of asm code (`dotnet test`);
  - an asm program that links an asm library;
  - NumSharp arrays computed on by asm kernels;
  - `KvAsm.Client` talking to the KvAsm server image, with an asm checksum;
  - an OptunaSharp study that tunes an asm function;
  - a C# app that starts an asm program it references;
  - an asm program packed as a .NET tool and installed.

  Our other projects' packages come from nuget.org at the versions pinned in
  `tests/scenarios/Directory.Packages.props`, so the scenarios also restore under central
  package management. See
  [Scenario tests](https://asmfoundation.github.io/AsmSdk/ecosystem/scenarios.html).
- **`dotnet new` templates: the `AsmFoundation.Templates` package,** released with the SDK under
  the same version:
  - `asmlib`: a shared library, x64 code in NASM and ARM64 code in GNU syntax;
  - `asmexe`: a program on the platform's C library, which `dotnet run` builds and runs;
  - `asmstatic`: a static library with a public `include/` folder;
  - `asmnet`: a `.slnx` with a C# console app, the asm library it calls through
    `[LibraryImport]`, and xunit v3 tests of that library.

  The projects name the SDK version on their first line
  (`<Project Sdk="AsmFoundation.Sdk/<version>">`), so they need no `global.json`, as
  `dotnet new mstest --sdk` writes `MSTest.Sdk/4.2.3`. The version is the templates package's,
  the newest at install; `--sdk-version` picks another. MSBuild takes an exact SDK version only:
  `*`, `0.*`, `latest` and no version all fail (measured). `asmnet --test-runner mtp-v2|vstest`
  mirrors xunit's own `xunit3` template: `mtp-v2`, the default, sets Microsoft.Testing.Platform
  in `global.json`. A name with a hyphen keeps it in files, paths and the library name
  (`my-app.Native`), and becomes `my_app` in the C# namespace. The two plug-and-play scenarios
  build, run, test (both runners), `sln add`, publish and pack what the templates create.
- **A project that lists no `RuntimeIdentifiers` builds for the build machine's RID** (the
  owner's choice). It used to stop with `ASM0010`: so did `dotnet run` of a C# app that
  referenced it, and a solution build went green while the app got no native library at all.
  The order is now `-r`, a referencing project's RIDs, the project's own list, then the
  machine's RID: `win-x64`, `linux-musl-arm64` and so on. `ASM0010` remains for a machine that
  is none of the eight.
  - **`ASM0013` (a warning) says when that one RID leaves the machine:** a `dotnet pack` of the
    project, or a portable `dotnet publish` or `dotnet pack` of a .NET project that references
    it. The message names the line to add. A publish with `-r` does not warn, and
    `<NoWarn>ASM0013</NoWarn>` silences it.
- **`ImplicitUsings`, on by default:** every source gets the SDK's platform layer without
  writing it. NASM gets `include/asmsdk-implicit.inc` as its pre-include (`-P`): `asmsdk.inc`,
  `default rel`, on Linux the empty `.note.GNU-stack` section, and `section .text` (see Fixed).
  Each `.s` source is assembled
  through a two-line file in `obj/` (`.include "asmsdk-gnu-implicit.inc"`, then the source),
  because llvm-mc has no pre-include; messages still name the source and its lines. Sources that
  write these lines themselves build as before, because both headers have guards.
  `<ImplicitUsings>disable</ImplicitUsings>` gives raw NASM back. A source that relied on NASM's
  implicit `default abs` (which NASM 3 warns about) now gets `default rel`: write `default abs`
  in it, which wins, as the test project for `ASM0080` now does.
- **.NET's warning switches reach NASM by warning name.** `NoWarn` gives `-w-<name>`,
  `WarningsAsErrors` gives `-w+error=<name>`, and `WarningsNotAsErrors` gives `-w-error=<name>`.
  They are passed after `-w+error`, so they win. Only entries shaped like NASM's names (lower
  case, hyphens) are passed on, so one list can also hold `NU5128` or `CS1591`. Before, this
  took `<AsmFlags>-w-label-orphan</AsmFlags>`.
- **Reproducible Release builds.** NASM and llvm-mc get each source by its path relative to the
  project folder, and the SDK's own startup and C library sources by file name, in their folder.
  NASM also runs with `--reproducible`. The same projects built in two checkout folders, each
  with its own NuGet cache, give byte-identical outputs for all eight RIDs: freestanding and
  libc shared libraries, static libraries, and libc programs. Before, ELF file symbols and COFF
  `.file` records held the checkout's path, and a Linux libc program held the NuGet cache's.
  Debug information still records the folder, because NASM 3.02 has no prefix map.
- **`dotnet sln add` takes an `.asmproj`.** The SDK sets `DefaultProjectTypeGuid` to the
  generic project type, and the CLI writes it as the entry's `Type`. Before, the CLI printed
  "unknown project type", added nothing, and still exited 0. `dotnet add reference` still
  refuses an `.asmproj` ("incompatible targeted frameworks"): the CLI parses the
  `TargetFramework` text and does not know NuGet's aliases
  ([dotnet/sdk#57317](https://github.com/dotnet/sdk/issues/57317), reproduced there with plain
  C# projects). The plug-and-play scenario checks for this, so it fails the day the CLI accepts
  one.
- **An assembler option set outside the project file assembles again.** The options go to
  `obj/.../asm/assemble-options.txt`, rewritten only when they change, and the assemble step
  depends on that file, as C#'s compile depends on `CoreCompileInputs.cache`. Before, a
  `DefineConstants`, `NoWarn` or `AsmFlags` set in `Directory.Build.props` or with `-p:`
  linked the objects assembled without it.
- **`STRUCT` lines, the third phase of the generated C# bindings.** A
  `STRUCT rect, point min, point max, uint32_t flags` line (NASM and GNU syntax alike) declares a
  struct laid out as C lays it out on the RID.
  - **The asm code** reads it through `rect.max` (an offset) and `rect_size` (the size, padding
    included): NASM gets `%assign` numbers, which work in `%if`, and llvm-mc gets `.set` symbols.
  - **C#** gets a sequential struct at the root of the library's namespace. A `PROTO` takes a
    pointer to it (`const rect* r`), never a struct by value.
  - **Fields:** the PROTO types, a `STRUCT` declared before (by value), function pointers, and
    arrays of the scalars (`uint32_t h[8]`, a C# `fixed` buffer).
  - **The SDK lays structs out** (the owner's choice), not the macros. It reads each source's
    `STRUCT` lines, and those of the files it includes, before assembling, and gives the source
    its constants (`_AsmReadStructs`, a pre-include or the GNU wrapper). The reason, measured:
    llvm-mc hands a GNU macro `uint8_t* data` as the one token `uint8_t*data`, and GNU macros
    cannot cut text.
  - **The `STRUCT` macro** records the line for the API file (`"structs"` with every offset).
    It stops the build at a `STRUCT` the SDK did not read, one written by another macro.
  - **Checks:** `ASM0130` (a refused field: an array of pointers or structs, a struct holding
    itself, one used before it is declared, a struct by value in `PROTO`), `ASM0136` (one struct
    declared twice, differently), `ASM0133` (two RIDs that lay a struct out differently), and
    from the generator `ASM0145` (a public copy of a function taking an internal struct).
  - **The tests check it on every machine they run on:** the asm code reads back each field C#
    wrote, and its size constants equal C#'s `sizeof`.
  - **Not yet in WebAssembly sources** (an error, as `PROTO` is).
- **The C header from `PROTO` and `STRUCT` lines** (the owner's choice of 2026-11-26, after
  seeing the real files: "Build it for 0.4.0", on by default, with an opt-out). A library or
  program with such lines gets `<AssemblyName>.h` beside each API file
  (`bin/<Configuration>/<tfm>/` and each RID's folder: `AsmWriteCHeader`), and `dotnet pack`
  puts it under `include/`. It holds the functions' declarations (rendered from the API file,
  not the `PROTO` text, which keeps `fast`) and each `STRUCT` as a C struct, with checks of its
  size and offsets against the SDK's layout: `_Static_assert` in C11, `static_assert` in C++11,
  a negative array size in older C and C++. `AsmGenerateCHeader=false` turns it off; a project's
  own `include/<AssemblyName>.h` wins, and `dotnet pack` says so (**ASM0149**). Tested where a C
  compiler is on PATH (Linux, macOS): a C program, compiled as C11 and C99 against
  `apistruct.h`, reads every kind of struct field back right through the real library; the header
  also compiles as C++11.
- **Generated C# bindings** (phases 2 and 4 of the design; the owner's spec of 2026-11-25,
  catalog `asmsdk/plans/csharp-bindings.md`). A C# project (.NET 7 or later) that references an
  asm library with `PROTO` or `STRUCT` lines, as a project or as its package, calls it with
  nothing written by hand.
  - **The baseline:** a namespace named after the library (its `AssemblyName`, each dotted part
    in PascalCase: `Demo.Native.Add.AddInts`), one internal static class per `.asm` file,
    folders as namespaces, the `STRUCT`s at the namespace's root; a file that has a function of
    its own name gives its class the suffix `Asm` (`answer()` in `answer.asm` is
    `AnswerAsm.Answer()`: C# forbids a member named like its class); functions with no file class (`Folders`, `Flat`) go into `<Namespace>.Api`.
    Every function is there, whatever else the project binds.
  - **Written by the SDK, no generator:** for a project reference at build time
    (`AsmWriteBindings`, `obj/<Configuration>/<tfm>/AsmBindings/<Namespace>.g.cs`, rewritten only
    when it changes); for a package at pack time (below). No attribute type enters the
    compilation until the project's code names `AsmLibrary`.
  - **Shaped by the project file:** the properties `AsmBindingsNesting` (`Files`, `Folders`,
    `Flat`), `AsmBindingsSpanOverloads`, `AsmBindingsVisibility` (`Internal`, `Public`,
    `ProtectedInternal`), `AsmBindingsClassKind` (`Static`, `Instance`: classes to create, each
    method around a private extern), `AsmBindingsVirtual`, `AsmBindingsSealed` and
    `AsmDefaultBindings` (`false` keeps the structs only) for every library, and an
    `<AsmBindings Include="lib" Namespace="..." ... />` item with the same metadata for one.
  - **`[AsmLibrary]` in code turns the generator on** (a word search of the `Compile` items, no
    compiler: `_AsmBindingsSwitch`). It writes the baseline, reshaped by the `Default*` options of
    an assembly attribute (`DefaultNamespace`, `DefaultNesting`, `DefaultSpanOverloads`,
    `DefaultVisibility`, `DefaultClassKind`, `DefaultVirtual`, `DefaultSealed`,
    `DefaultBindings`), and the copies the app's classes ask for (`Nesting`, `SpanOverloads`,
    `Visibility`, `Virtual`, `Files`, `Folder`, `AliasBinding`); a non-static partial class gets
    instance members. The code wins: a class's attribute, the library's assembly attribute, the
    global one, the `AsmBindings` item, the properties. `ClassName` and the default class in
    `RootNamespace` of the first phase-2 builds are gone (no compatibility kept). The attribute's
    source compiles down to C# 7.3; below C# 11 the generator writes nothing.
  - **The bindings** are blittable `[DllImport]` externs (`ExactSpelling`,
    `[SuppressGCTransition]` for `PROTO fast`) with generated conversions: a `bool` as one byte, a
    `const char*` parameter as a UTF-8 `string` through `Utf8StringMarshaller`'s stack buffer, a
    function pointer as `delegate* unmanaged<...>`, and a span overload for each pointer and
    length pair (`len`, `length`, `size`, `count`, `<pointer>_len`, `<pointer>_count`). Not
    `[LibraryImport]`: source generators never see each other's output, so .NET's LibraryImport
    generator left generated `[LibraryImport]` methods without a body (measured: CS8795). The SDK
    sets `AllowUnsafeBlocks` whenever there are bindings (the .NET SDK defaults it to `false`,
    measured); `AsmGenerateBindings=false` turns them off.
  - **Packages carry their bindings, with no dependency on AsmFoundation.Sdk:**
    `contentFiles/cs/net7.0/AsmBindings/<AssemblyName>.cs.pp` (`AsmWritePackageBindings`: every
    layout under `#if`, chosen by `#define` lines whose NuGet tokens the package's targets fill
    from the consumer's settings, checked with the SDK's rules and words), the API file and the
    generator in `build/bindings/`, and targets that switch to the generator. One generator runs
    for a project of several packages and asm references: the newest copy
    (`_AsmPickBindingsGenerator`, by version; two would write every type twice, CS0101,
    measured). The shared targets `_AsmBindingsSwitch`, `_AsmCheckBindingsItems` and
    `_AsmPickBindingsGenerator` are the same in the SDK and every package, and keep their names
    and meanings forever (MSBuild keeps the last definition imported).
  - **Libraries only:** a referenced asm program gets none, `PROTO` lines or not (it is started,
    never loaded). A .NET WebAssembly app gets them from its RID's API file.
  - **Errors:** **ASM0140** (an attribute or an `AsmBindings` item names no library the project
    has bindings for), **ASM0141** (no such file or folder), **ASM0142** (bound twice among the
    app's classes), **ASM0143** (a class that cannot hold bindings, or a name generated twice),
    **ASM0144** (an unreadable API file), **ASM0145** (a public copy of a function taking a
    struct the internal baseline holds), **ASM0146** (a shaping value or combination C# cannot
    follow), **ASM0147** (warning: C# older than 11), **ASM0148** (warning at pack time: a layout
    of the package's baseline in which two names meet; it keeps ASM0143 as an `#error`).
  - **The templates:** `asmnet`'s app and tests, and `asmwasmapp`'s app, call their libraries
    through the baseline (each names the namespace in an `AsmBindings` item, so that `-n my-app`
    gives the `my_app.Native` its code says); `asmlib`'s and both wasm templates' sources have
    their `PROTO` lines.
  - **Measured on a real library:** `samples/Crc32C` declares its five exports with `PROTO` lines
    in all three sources. `Crc32C.Bench` times the generated binding of `crc32c_append` against the
    hand-written `[LibraryImport]`: medians of 7.38 ns and 7.36 ns per empty call (three runs,
    native Windows, pinned to one performance core of an i9-13900K;
    `samples/Crc32C.Bench/results/2026-11-26-i9-13900K`); `Crc32C.Net` keeps its two hand-written
    imports (with and without the GC transition), and its bindings are off.
  - **In an IDE:** a design-time build hands the compiler the written baseline (from the asm
    library's first build on), the generator and the API file (with the attribute), or a
    package's baseline (from the restore on), as `IdeIntegrationTests` check.
  - Also fixed: `GetAsmApiFile` returns absolute paths (a referencing project read relative ones
    against its own folder); the generator read the array argument `Files` as a scalar and
    failed (CS8785).
- **`PROTO` lines and the API file, the first phase of generated C# bindings.** A
  `PROTO int32_t add_ints(int32_t a, int32_t b)` line beside a `FUNCTION` (NASM and GNU syntax
  alike; `PROTO fast ...` for a short function that never blocks) declares its C signature.
  `PROTO` and every function macro write a text record into a metadata section of the object
  (`.asmapi`: an info section on Windows and a `__DWARF` debug section on macOS, which the
  linkers drop; a non-allocated section in a Linux `.so`, never loaded). After assembling each
  RID, `AsmReadApi` reads the records, parses the prototypes (the fixed-width C types, `bool`,
  `char`, `float`, `double`, pointers and function pointers; not `int` or `long`, which differ
  between platforms) and checks them: **ASM0130** (does not parse, or a type it cannot bind),
  **ASM0131** (no exported `FUNCTION` of that name; a static library may describe a
  `HIDDEN_FUNCTION`), **ASM0132** (the integer and pointer parameters differ from `FUNCTION`'s
  count), **ASM0134** (two `PROTO` lines for one function), **ASM0135** (unreadable records),
  each at the `PROTO` line. The RID's `<AssemblyName>.api.json` goes into `obj/` and beside its
  binary; the RID outer build's `AsmMergeApi` checks that every RID declares the same functions
  the same way (**ASM0133**, naming each RID's prototype and source) and writes the library's
  file in `bin/<Configuration>/<tfm>/`. No `PROTO` line, no file. The WebAssembly RIDs take
  part like the others: their objects carry the records in an `asmapi` custom
  section (see the WebAssembly entry). The design (the owner's choices
  of 2026-11-23, approved as a spec): catalog `asmsdk/plans/csharp-bindings.md`.
- **A NativeAOT publish links a referenced static library by itself.** A `PublishAot` project
  that references a `StaticLibrary` asm project needs nothing more: `dotnet publish -r <rid>`
  builds the library for that RID, adds the `DirectPInvoke` item (its `AssemblyName`, the name
  `[LibraryImport]` uses) and the `NativeLibrary` item (its `.lib` or `.a`, from its
  `GetAsmLinkInputs`), and the code is linked into the executable. 0.3.0's consumer targets
  dropped static libraries, and the interop guide showed both items written by hand, per OS.
  Only for `PublishAot` with a RID: a JIT app still cannot load a static library. Tested
  (tests/projects/NetAotStatic) on each CI machine: the published executable runs and nothing
  is published beside it. The manual QA's F7, the owner's choice (2026-11-23).
- **`OptionalOnUnlistedRuntimes`, an asm library that an app can do without.** With
  `<OptionalOnUnlistedRuntimes>true</OptionalOnUnlistedRuntimes>` in an asm project, a .NET
  build for a RID that none of its RIDs serves goes on without it, with the warning
  **ASM0049**, instead of stopping with ASM0040: nothing is built, copied, listed in
  `deps.json` or linked, and the app's code must cope with `DllNotFoundException`. The default
  stays the error, whose message now names the property. A portable build is unaffected. The
  manual QA's F2, the owner's choice (2026-11-23).

### Changed

- **A shared library's references to static libraries are private by default.** The SDK sets
  `PrivateAssets="all"` on a shared library's `ProjectReference` to a `StaticLibrary` project
  that sets no `PrivateAssets` (its own evaluation says what it is), before NuGet reads the
  references for restore (`_AsmMakeStaticLibraryReferencesPrivate`), as a program's references
  already were. The static library's code is linked in, so the shared library's package no
  longer depends on it (its consumers failed with `NU1101` when the static library had no
  package) and its referencing projects no longer get it as a transitive reference.
  `PrivateAssets="none"` keeps the dependency. Not in a shared library with
  `AsmProduceStaticLibrary`, whose archive's users need the static libraries it links. A restore
  that does not run MSBuild's restore targets does not see it; write `PrivateAssets="all"` for
  such a tool. The delivery QA's open item, the owner's choice (2026-11-23).
- **`asmsdk.inc`'s function macros start with NASM's `__SECT__`,** the section the source last
  named with a `section` line (`[section .text]` while it named none), so a source that
  includes `asmsdk.inc` and names no section links on Windows with `ImplicitUsings` off too (see
  Fixed: NASM's COFF output writes a label before the first section directive as undefined).
  One change of meaning: after the bracket form `[section .foo]`, which does not redefine
  `__SECT__`, a function goes back to the last `section` line's section. Code sections written
  with `section .foo` are unaffected. The owner's choice (2026-11-23).
- **A GNU-syntax source's generated wrapper holds the source's text behind a line marker**
  (`# 1 "<full path>"`), no longer an `.include` of it. llvm-mc's `-g` writes its MAIN file into
  every DWARF line row, with the line numbers of whatever buffer the instruction came from. It
  also gives an included file's last statement the including file's line (measured with
  llvm-dwarfdump on wasm32, AArch64 and x86-64). So Debug builds of ImplicitUsings sources
  pointed debuggers at `obj/.../implicit/x.s`. Now every row names the source and its own
  line. Errors are still reported at the source's full path, line and column. Release objects
  carry no trace of the marker (measured). The wrapper target is `_AsmWriteSourceWrappers`
  (the `AsmWriteSourceWrappers` task), which also writes WebAssembly's define labels.
- **A file named `x.wasm.s`, `x.browser.s` or `x.wasi.s` is a WebAssembly source** (the new
  qualifiers). Before, it was an unqualified ARM64 file named `x.wasm`.
- **`NativeLibrary` replaces `AsmLinkLibrary`** (no compatibility, the owner's rule).
  `NativeLibrary` is NativeAOT's item for extra link inputs, as `LinkerArg` already was for
  linker arguments. Packages now write `NativeLibrary` items in their props.
  - **`ASM0109`, an error, catches both cases.** An `AsmLinkLibrary` item in a project gets the
    replacement line. One added by a package packed with 0.3.0 gets the package's name, to be
    packed again. `ASM0108` then stops the build, as for the other renamed settings.
- **The sources are `Compile` items and the include files `None` items,** .NET's own item types,
  in place of `AsmSource` and `AsmInclude` (the owner's rule: "We discard unnecessary *Asm* in
  favor of preexisting in the ecosystem"). `<Compile Remove="old/**" />` and
  `<Compile Include="../shared/x.asm" />` work as in a `.csproj`, and `.NET`'s
  `EnableDefaultCompileItems` replaces `EnableDefaultAsmItems`. Every `None` item ending in
  `.inc` is a dependency of every source, and any other file a source reads is a
  `CustomAdditionalCompileInputs` item, .NET's item for more inputs of the compile. IDEs show the
  files with their usual Build Action, and no `AvailableItemName` is declared. Measured before
  the switch: Rider's engine (ReSharper InspectCode 2026.3) never analyzes a `.asm` or `.s`
  `Compile` item as C#, though it does a `.cs` one in the same project, and Visual Studio's C#
  language service needs the `CSharp` and `Managed` capabilities, which an `.asmproj` lacks
  (a test checks they stay absent).
  - **`ASM0110` to `ASM0112`, errors, catch the old names** (`AsmSource`, `AsmInclude`,
    `EnableDefaultAsmItems`) and show the new line; `ASM0108` then stops the build.
  - **`ASM0025`:** a `Compile` item that is not `.asm` or `.s`. NASM would otherwise read a
    `.c` file as NASM.
- **NASM's messages name a source by its path relative to the project** (`add.asm(3): error :
  …`), the path it now gets. IDEs open it from the project folder.
- **The test suite's tool-run pattern sees NASM again.** It matched `nasm -f`, but `-Xvc` comes
  first. Since then, the incremental-build and design-time tests had checked only the linker and
  the archiver.
- **The Crc32C sample builds all eight native RIDs** (`linux-musl-arm64` joined; its ARM64
  source already served every OS) besides the two WebAssembly ones, so its package carries
  `runtimes/linux-musl-arm64/native/libcrc32c.so`. The documentation now describes 0.4.0
  throughout: the getting-started guide builds the library with `PROTO` lines and calls it
  through the generated binding, and the templates' project comments describe the bindings in
  place of a hand-written `[LibraryImport]`.

### Fixed

- **`dotnet publish -o <folder>` and `dotnet build -o <folder>` of an asm project without `-r`
  write each RID to `<folder>/<rid>/` with every .NET SDK.** The .NET SDK 10.0.404 CLI passes the
  folder without a trailing separator (11.0.100 adds one), as a global property the common
  targets cannot normalize, and the RID outer build appended the RID straight to it:
  `outlinux-x64/` next to `out/` (measured: ProgramTests' publish test failed under 10.0.404,
  which the CI's WebAssembly runner now uses). The folders are made directories first, and the
  "OutDir set by hand" check compares them as such.
- **Objects keep their source's subfolder.** `src/x.s` assembles to `obj/.../asm/obj/src/x.o`,
  as the targets always meant, so `a/x.asm` and `b/x.asm` no longer write one object over the
  other. `RecursiveDir` is MSBuild's own metadata, which the items a task returns lack:
  `AsmSelectSources`' output had it empty, and every object went to `obj/x.o` (measured with a
  source in `src/`). The folder now travels as `AsmRecursiveDir`.
- **A NASM source that names no section links on Windows.** `ImplicitUsings` now ends with
  `section .text` on every OS, not only after the Linux note. NASM's COFF output writes a label
  defined before the first section directive as an undefined symbol, although its code goes to
  `.text` (measured with the official NASM 2.16.03, 3.01 and 3.02; ELF and Mach-O are not
  affected). So the `asmstatic` template's `mul_ints`, any `HIDDEN_FUNCTION`, program `main` or
  `FUNCTION` of a project with an `ExportsFile` in a source without a section directive, and a
  `LOCAL_FUNCTION` that another section points to, assembled (and archived) silently and then
  failed to link on `win-x64` (`undefined symbol: main`). A `FUNCTION` in any other DLL escaped
  only because its export directive switches back with `__SECT__`.
  The PlugAndPlay scenario found it when its program first linked the template's library; the
  Sectionless test projects now link section-less sources for all eight RIDs. The Windows
  object of a data-only source now carries an empty `.text` section, which changes nothing.
- **A `DefineConstants` given on the command line keeps the SDK's own symbols.**
  `-p:DefineConstants=X` (or a CI script's global property) is read-only, so MSBuild silently
  ignored the SDK's append of `DEBUG`/`RELEASE`, `FREESTANDING`/`LIBC` and the platform's
  symbols, and the assemblers got `X` alone. NASM's `asmsdk.inc` recognizes the platform by
  itself, but `asmsdk-gnu.inc` took the ELF branch on Windows and macOS: CI on Windows on Arm
  failed with `expected absolute expression` at `.type`. The symbols are now added to whatever
  `DefineConstants` holds. (C# loses `DEBUG` and `TRACE` the same way; for assembly it broke the
  platform layer.)
- **`Update` and `Remove` of default items work in an `.asmproj`.** The default `AsmSource`,
  `AsmInclude` and `None` globs were declared after the project body, so
  `<None Update="data.txt" CopyToOutputDirectory="PreserveNewest" />` matched nothing and was
  silently ignored. They are now declared in `Sdk.props`, before the body, where .NET declares
  its own. `EnableDefaultAsmItems` and `EnableDefaultNoneItems` set in the body still turn them
  off: MSBuild evaluates every property before any item.
- **`CopyToOutputDirectory` and `CopyToPublishDirectory` work in an `.asmproj`.** The SDK's
  `CopyFilesToOutputDirectory` copied nothing but printed the output's path. Marked files now
  reach every RID's output folder and publish folder, at their `TargetPath`.

## [0.3.0] — 2026-11-21

One `.asmproj` now builds for **seven runtime identifiers** from any build machine: `win-x64`,
`win-arm64`, `linux-x64`, `linux-arm64`, `linux-musl-x64`, `osx-x64` and `osx-arm64`. x64
code is NASM (`.asm`), ARM64 code GNU syntax (`.s`) for the bundled `llvm-mc`. A C# project
that references an `.asmproj` gets the binary of the platform it is built or run for, chosen
by .NET's own runtime identifier rules. Toolchain 0.2.0 comes with it: `llvm-mc`, and build
machines for Windows on Arm and Linux ARM64. CI runs on all five build machines, each running
its own platform's outputs.

Migration from 0.2.0, without a compatibility layer:

| 0.2.0 | 0.3.0 |
|---|---|
| no RID: Linux x64 implied | `<RuntimeIdentifiers>linux-x64</RuntimeIdentifiers>`, or more. **Required:** a project that lists none is built for what its referencing projects ask for, or for `-r`, or stops with `ASM0010`, which names all three ways |
| outputs in `bin/<Configuration>/<tfm>/` | outputs in `bin/<Configuration>/<tfm>/<rid>/`, as for `dotnet build -r` |
| `AsmTargetRid`, `AsmFormat` (fixed at `linux-x64`, `elf64`) | removed: `RuntimeIdentifier` decides the format and the linker |
| packages with `native/linux-x64/<tfm>/` and `runtimes/linux-x64/native/` | `native/<rid>/<tfm>/` and `runtimes/<rid>/native/` for every RID the project builds |
| `global f:function`, `call f wrt ..plt`, `section .note.GNU-stack` in every source | the same in Linux-only files. A source for several OSes uses `asmsdk.inc` (`FUNCTION f`, `call f PLT`) and wraps the note in `%ifdef LINUX`: macho64 stops on all three |
| `call helper wrt ..plt` (or a `hidden` helper) for a call within one `.so` | a plain `call helper` links: Linux shared libraries are linked `-Bsymbolic`. The PLT is for other libraries |

### Added

- **Runtime identifiers, as in .NET.** `RuntimeIdentifiers` lists the platforms; each is an
  inner build with the global `RuntimeIdentifier`, and a build without one (the RID outer
  build) builds each, the way a multi-targeted project builds each framework. Each inner
  build prints `<Project> -> <output>`. Errors `ASM0010` (no RID), `ASM0011` (a RID outside
  the seven), `ASM0012` (a RID the project does not list). In a solution build, a project
  that lists no RID builds nothing by itself, with a message.
- **Sources per RID, by file name.** The extension is the language: `.asm` (NASM) builds the
  x64 RIDs, `.s` (GNU syntax, llvm-mc) the ARM64 ones. A qualifier before the extension
  narrows a file: a RID (`x.win-x64.asm`), an OS family (`win`, `linux`, `linux-musl`,
  `osx`), `unix`, or a CPU (`x64`, `arm64`). For each RID, the most specific file of a name
  wins. Errors `ASM0020` (a tie), `ASM0021` (a NASM file for ARM64 only), `ASM0023` (a RID
  no source builds), `ASM0024` (a source listed twice). `AsmLlvmMcFlags` and
  `AsmLlvmMcCommand` for llvm-mc.
- **The platform layer, on every include path:**
  - `asmsdk.inc` (NASM): `FUNCTION`, `LOCAL_FUNCTION` and `HIDDEN_FUNCTION` (exported,
    file-local, global but exported from no image), `RETURN`, `ENDFUNCTION`, with exports per
    object format and the callee-saved registers each OS expects; `ARG1`..`ARG6` (and their
    32-, 16- and 8-bit forms), `SHADOW_SPACE`, `PLT`.
  - `asmsdk-gnu.inc` (llvm-mc): `FUNCTION`, `LOCAL_FUNCTION`, `HIDDEN_FUNCTION`, `ENDFUNCTION`,
    `CALL`, `TAILCALL`, `ADDRESS`, `RODATA`.
  - Defines `WINDOWS`, `LINUX`, `MACOS`, `MUSL`, `X64`, `ARM64`; `ASMSDK_EXPORTS_FILE` with
    an `ExportsFile`, and `ASMSDK_EXECUTABLE` in a program.
- **`TargetFramework=libc` on every RID,** with no sysroot or platform SDK: the SDK writes the
  stand-ins from symbol lists in `stubs/` (`AsmWriteCLibraryStub`).
  - Linux: a stub `libc.so.6` (glibc) or `libc.musl-x86_64.so.1` (musl, with musl's loader),
    and `libasmsdk_nonshared.a` with `atexit`, which glibc keeps out of `libc.so.6`. `crt1`
    for x64 and ARM64.
  - macOS: `libSystem.tbd`; dyld calls `main` (`LC_MAIN`). `AsmMacOSMinimumVersion`
    (default 11.0).
  - Windows: `ucrtbase.lib` (the Universal C Runtime) with `mainCRTStartup`, and
    `asmsdk_winstdio.lib`: `printf`, `fprintf`, `sprintf`, `snprintf`, their `v` forms,
    `sscanf` and `atexit`, which the UCRT headers define inline and `ucrtbase.dll` does not
    export.
  - kernel32 is linked into every Windows output, the stable way to the OS (Windows system
    call numbers change between releases).
  - `AsmLibcSymbol` adds names on every OS. A macOS freestanding program is `ASM0015`: Apple
    supports no static executables.
- **One `ExportsFile` for every OS:** a version script on Linux, `-export:` names on Windows
  (and `FUNCTION` then writes no directive), `-exported_symbol` on macOS. `ASM0030` for what
  only ELF can express.
- **.NET consumers get the right binary.** Every `.asmproj` carries an implicit
  `PackageReference` to `AsmFoundation.Sdk`, whose `buildTransitive` targets reach the .NET
  projects that reference it:
  - a portable build gets every RID's library under `runtimes/<rid>/native/`, listed in
    `deps.json` (`ASM0042`), so the .NET host loads the right one;
  - a RID-specific build gets the RID that serves it best by the .NET SDK's RID graph, copied
    flat (`ASM0040`, `ASM0041`);
  - `<ProjectReference … RuntimeIdentifiers="a;b" />` narrows the RIDs built;
  - static libraries, programs and objects are skipped, and the app's publish properties
    (`SelfContained`, `PublishAot`, …) are not passed on;
  - `DisableAsmConsumerTargets` turns it off.
- **Packages for every RID:** `runtimes/<rid>/native/` and `native/<rid>/<tfm>/` (static
  libraries, and the import libraries of Windows DLLs). The generated props give an asm
  consumer its RID's build by the RID graph, or `ASM0060`. The implicit SDK dependency is
  removed from the `.nuspec` (`ASM0050`).
- **Image checks** (`AsmCheckImage`), after each Windows and macOS link, for load-time fixups
  the loader cannot apply but the linker accepts: `ASM0080` for a 32-bit absolute address in a
  64-bit Windows image (lld-link links a DLL based at 0x180000000 with one, silently; MSVC's
  linker refuses it), `ASM0081` for a fixup in a read-only Mach-O segment (a text relocation,
  from the rebase or bind opcodes or the chained fixups), `ASM0082` for an unreadable image.
  A failed check deletes the image, so the next build checks again.
- **Toolchain 0.2.0:** `llvm-mc`; packages for `win-arm64` (native LLVM, NASM's x64 build
  under emulation) and `linux-arm64` (NASM built from source). Intel Macs and musl hosts have
  no package (LLVM publishes no binaries for them): `ASM0006` names `AsmToolchain=System`.
  `ASM0004` for a `.s` source with a toolchain without `llvm-mc`, `ASM0005` for a Windows or
  macOS RID, or the Linux RID of the other architecture, with the System toolchain's GNU `ld`.
- **`BinariesCopyPath`: where a .NET project keeps the asm libraries,** for build and publish:
  on a `ProjectReference` to an `.asmproj`, on a `PackageReference` to an asm package, or as
  the project's property. `Runtimes` (`runtimes/<rid>/native/`), `AppFolder`, `RidFolders`
  (`<rid>/`), `Auto` (the default: NuGet's layout, `runtimes/` portable and the app folder for
  one RID), or any folder inside the output with an optional `{rid}` (`native/{rid}`). The
  reference wins, then the property, then the choice of a .NET library the asm library comes
  through (so the attribute on a wrapper library's reference shapes the app's output too),
  then `Auto`. Errors `ASM0043` (a value that leaves the output or is malformed) and
  `ASM0044` (two files on one path: a folder without `{rid}` in a build of several RIDs of one
  OS); warning `ASM0046` (two libraries in between disagree).
- **The app finds them wherever they go,** with no code of its own: its `deps.json` lists every
  asm library with `localPath`, as `runtimeTargets` in a portable app and as plain `native`
  assets in an app for one RID. Measured with .NET 10 on Windows and Linux: the host loads from
  any folder so named, framework-dependent and self-contained; a self-contained app ignores
  `runtimeTargets`, and without `localPath` the host looks only beside the app.
- **A generated fallback loader** for what reads no `deps.json`: a C# project for .NET 5 or
  later that puts an asm library anywhere but the app folder gets
  `obj/.../AsmNativeLibraryLoader.g.cs`, an `AssemblyLoadContext.ResolvingUnmanagedDll`
  handler that runs only after .NET's own probing and any resolver of yours failed. It is how
  a NativeAOT program finds `native/x.dll`, and how an app finds a library that reaches it
  through a class library whose asm reference does not flow (`PrivateAssets="all"`).
  `AsmGenerateNativeLibraryLoader=false` turns it off.
- **`PrivateAssets="all"` packs the asm binaries into a .NET library's package:** every RID's
  library under `runtimes/<rid>/native/`, with no dependency on the asm package; without it,
  the reference stays a package dependency, as NuGet makes any `ProjectReference`. Within the
  solution, an app that references such a library by project gets neither the asm reference
  nor AsmSdk's targets, and copies the files where the library's `BinariesCopyPath` put them:
  a .NET project hands its asm references' files on already laid out (they are marked
  `Private="false"` and delivered through its own copy and publish lists, with
  `ExcludeFromSingleFile` for single-file publishes), because what
  `GetCopyToOutputDirectoryItems` hands on is fixed before any later target could move it.
- **Packages with asm libraries carry .NET consumer targets** (`buildTransitive/<tfm>/<id>.targets`,
  plain MSBuild, named for the package only), which give their .NET consumers
  `BinariesCopyPath` without depending on AsmFoundation.Sdk (an asm package still does not:
  NU1605 for consumers on an older SDK). They move NuGet's own items; the .NET SDK then writes
  the new `localPath` into `deps.json` itself.
- **Realistic samples,** each a complete program:
  - `samples/Crc32C`: CRC-32C as a freestanding shared library for all seven RIDs: x64 in
    NASM through `asmsdk.inc`, ARM64 in GNU syntax. `ExportsFile` keeps five names (versioned
    `CRC32C_1.0` on Linux). The first call picks one of three paths: a table, the hardware
    CRC instruction (SSE4.2 `crc32`, ARM64 `crc32cx`), or a 3-way kernel merged with
    PCLMULQDQ or PMULL. The assemblers compute the table and the merge constants
    (x^(8n−33) mod P). ARM64 detection per OS: the ID registers on Linux,
    `IsProcessorFeaturePresent` on Windows, always the 3-way path on Apple silicon.
  - `samples/Crc32C.Net`: its C# API (`[LibraryImport]`, `SuppressGCTransition` for inputs
    up to 4 KiB, `DisableRuntimeMarshalling`), packed as `Samples.Crc32C.Net`, which
    depends on the asm package `Samples.Crc32C`.
  - `samples/Crc32C.Tests` (xunit v3, 21 tests: every path against a bit-at-a-time C#
    reference) and `samples/Crc32C.Bench` (BenchmarkDotNet, against
    `BitOperations.Crc32C`), both on every platform.
  - `samples/consumers/Crc32C.App`: a .NET program that uses the library through the two
    packages, by version.
  - `samples/WordCount`: `wc` on glibc, with libc calls through the PLT, `stderr` through the
    GOT, `warn`/`warnx` added with `AsmLibcSymbol`, and SSE2 counting.
  - `samples/HexDump`: `xxd` without libc, in system calls alone; its output is
    byte-identical to `xxd`'s, from a static executable of about 4 KB.
- **Tests:** `CrossPlatformTests` (formats, exports, qualifiers, the C library of each OS,
  programs' exports, the .NET consumer per RID, packages, the RID errors, the image checks,
  each machine's own build run natively, the x64 build under emulation on ARM64 machines,
  `-o`), `DotnetAppTests` (a .NET program that reaches the asm project through a class
  library: RID-specific build and publish, `-o`, single file with the library beside it and
  inside it, the publish switches on the command line), `DiagnosticsTests` (NASM's errors at
  their line, `ASM0005` for the System toolchain), `InteropTests` (the interop tour,
  `tests/projects/Interop`: every way C# calls an asm library, 51 checks on x64 and 48 on
  ARM64, run natively on each of the five CI machines, and again with `BinariesCopyPath`
  `native/{rid}` and `RidFolders`), `NativeLayoutTests` (every `BinariesCopyPath` value and
  where it comes from, builds for one RID, self-contained, single-file and NativeAOT
  publishes that run, `ASM0043` and `ASM0044`, the generated loader, a private reference
  through a class library in build, single-file publish and pack, and the .NET consumers of
  both package kinds), and `ExampleTests` for every fact the documentation states about the
  samples. AsmSdk.Tests has 165 tests.
- **Documentation:** a Platforms and runtime identifiers guide; every guide, the reference and
  the toolchain pages for the seven RIDs; an Examples section that walks through the samples;
  and, for AI tools, `llms.txt`, `llms-full.txt` and a Markdown copy of every page
  (`page.html.md`), written after each site build by `docs/llms.cs`.

### Changed

- **Linux shared libraries link `-Bsymbolic`:** a library's references to its own global
  symbols bind to the library, as on Windows and macOS. `<LinkerArg Include="-Bno-symbolic" />`
  restores ELF's interposition.
- **Programs export nothing** without an `ExportsFile`: `FUNCTION main` made `main` an export,
  and a Windows `.exe` then got a stray import library. A Windows program links `-noimplib`
  unless its `ExportsFile` exports something.
- **NASM reports in Visual C++'s format** (`-Xvc`): `x.asm(12): error : …`. MSBuild recognizes
  it, so an error or warning is an MSBuild one with its file and line, which IDEs list and
  open. NASM's default `x.asm:12: error:` (no column) was plain output: the IDE showed only
  `ASM0007` and `MSB3073`. A NASM warning now counts as an MSBuild warning, so a build with
  `-warnaserror` fails on one.
- **`dotnet build -o <folder>`** of an asm project with several RIDs puts each RID in
  `<folder>/<rid>/` (`<folder>/<tfm>/<rid>/` when it targets both frameworks), and so does an
  explicit `OutDir`. A global output folder is never extended by the RID, and the RIDs
  overwrote each other's files.
- **The default sources** are `**/*.asm` and `**/*.s`.
- **`AsmToolchainVersion`** defaults to 0.2.0.
- The Crc32C sample's paths are named for every CPU: `crc32c_append_hardware` and
  `crc32c_append_hardware_3way`, and `Crc32CPath.Hardware` and `HardwareThreeWay` in C#.
- `samples/consumer` moved to `samples/consumers/Hello.Consumer`, next to `Crc32C.App`.
- `samples/global.json` selects Microsoft.Testing.Platform for `dotnet test`, which the
  samples' xunit v3 project needs.

### Fixed

- **A glibc program that called `atexit` linked but did not start:** glibc keeps `atexit` in
  `libc_nonshared.a`, not `libc.so.6`. The SDK now links its own.
- **A `ProjectReference` to an `OutputType=Objects` project** failed to link (`cannot open
  <referencing project>/obj/…/x.o`): the object paths were relative to the wrong folder.
- **A failed assembler run** could leave an empty object that later builds took as up to date.
  The object is now deleted, and the build reports `ASM0007` with the source's name.

Found by a manual QA of C# with asm projects (2026-11-20: a solution of three asm projects and
three .NET projects, every interop technique, every build and publish mode, run on Windows,
Ubuntu, Alpine, Linux ARM64 and a clean Windows 11 with only the .NET SDK):

- **A single-file publish lost the asm library.** `dotnet publish -r win-x64
  -p:PublishSingleFile=true` put it neither in the bundle nor beside it (`NETSDK1236`), and
  the program failed with `DllNotFoundException`. On Linux and macOS,
  `IncludeNativeLibrariesForSelfExtract` left `lib<name>.so` and `.dylib` outside the bundle.
  The .NET SDK decides by `AssetType`, which `GetCopyToPublishDirectoryItems` drops: the
  consumer targets now mark the asm libraries `AssetType=native`, as NuGet marks a package's.
  The library goes beside the bundle, or inside it with `IncludeNativeLibrariesForSelfExtract`.
- **A RID-specific build or publish through a class library** (app → C# library → `.asmproj`)
  carried every RID's `runtimes/<rid>/native/` copy. The class library is RID-agnostic, so it
  is built portable and hands them on: 11 dead files in the QA solution, and Windows and macOS
  libraries in Linux container images. They are now left out, as NuGet leaves out other RIDs'
  assets.
- **`dotnet build -r <rid> -o <folder>` through a class library failed to link:** the global
  output folder reached the asm projects, every RID of the portable build wrote into it, and a
  link read another machine's static library ("machine type x64 conflicts with arm64"). The
  consumer targets no longer pass the app's output folder (`OutputPath`, `OutDir`) to asm
  projects, which build in their own `bin/`; the app's folder gets the copies.
- **`dotnet publish -p:PublishAot=true` or `-p:PublishTrimmed=true`** stopped NuGet's restore in
  every asm project (`NETSDK1207`, `NETSDK1124`): a command-line property reaches every project
  of the restore graph, where no consumer target can remove it. `Sdk.props` now declares the
  .NET publish switches `TreatAsLocalProperty` and sets them to `false`.
- **`AsmToolchain=System` for the Linux RID of the other architecture** failed in GNU `ld` with
  "file in wrong format" (an x64 machine's `ld` links x64 ELF only). It stops with `ASM0005`,
  which names `ld.lld` or a cross `ld`.

### Removed

- `AsmTargetRid` and `AsmFormat`: the RID decides the platform and the object format.
- `stubs/libc.asm`: the C library stand-ins are written from the symbol lists.

## [0.2.0] — 2026-11-18

An `.asmproj` now uses the .NET property of the same purpose wherever one exists, and 0.1.0's
own names are gone, without a compatibility layer. A project
that still sets one fails with an error that names the replacement (`ASM0100` to `ASM0108`),
all of them in one build. Migration:

| 0.1.0 | 0.2.0 |
|---|---|
| `<AsmLibraryName>hello</AsmLibraryName>` | `<AssemblyName>hello</AssemblyName>` (still `libhello.so`, `libhello.a`, `hello`) |
| `<AsmRuntime>Freestanding</AsmRuntime>` (the default) | `<TargetFramework>freestanding</TargetFramework>` (still the default) |
| `<AsmRuntime>Libc</AsmRuntime>` | `<TargetFramework>libc</TargetFramework>` |
| `<AsmDefineConstants>A;B=1</AsmDefineConstants>`, `<AsmDefine Include="C" />` | `<DefineConstants>A;B=1;C</DefineConstants>` |
| `<AsmDebugInfo>true</AsmDebugInfo>` | `<DebugSymbols>true</DebugSymbols>` (`<DebugType>none</DebugType>` turns it off) |
| `<AsmEntryPoint>my_entry</AsmEntryPoint>` | `<StartupObject>my_entry</StartupObject>` |
| `<AsmLinkFlags>-z defs --version-script=x.map</AsmLinkFlags>` | `<LinkerArg Include="-z defs" />` and `<ExportsFile>x.map</ExportsFile>` |
| `<AsmOutputKind>StaticLibrary</AsmOutputKind>` | `<OutputType>StaticLibrary</OutputType>` |
| outputs in `bin/<Configuration>/` | outputs in `bin/<Configuration>/<TargetFramework>/`, as in .NET |

`PackageId` defaults to `AssemblyName`, as in .NET, and 0.1.0's `AsmLibraryName` did not
touch it. Two projects that share an `AssemblyName` (a static and a shared build of one
library) therefore restore with `Ambiguous project name`: give each its own `PackageId`.

### Added

- **IDE integration, like a `.csproj`:** Rider, Visual Studio and VS Code show an `.asmproj`'s
  files, and opening a solution no longer assembles or links anything.
  - **The asm item types are declared** (`AvailableItemName`): IDEs show only the item types
    they know plus those, so in 0.1.0 Rider showed every `.asmproj` empty. `AsmSource` and
    `AsmInclude` are also offered as build actions.
  - **Every other file of the project folder is a `None` item,** as in a `.csproj` (a linker
    script, a C header, a README). `EnableDefaultNoneItems=false`, .NET's own switch, turns it
    off. The managed SDK's `None` glob could not be reused: with no language source extension,
    it removes every file it included.
  - **Design-time builds run no tool.** IDEs build a project's design-time view on every
    load, calling `Compile` and `CoreCompile` with `DesignTimeBuild` and
    `SkipCompilerExecution`. 0.1.0 assembled and linked there: slow loads, races with the
    real build, and errors such as lld's "cannot open libgrpcasm.a" shown as project
    warnings when a referenced project was not built yet. `CoreCompile` now honors both
    properties, as Csc does.
  - **The fast up-to-date checks** of Visual Studio and Rider get `UpToDateCheckInput` (the
    sources, includes and `ExportsFile`) and `UpToDateCheckBuilt` (the output), so editing a
    `.asm` file makes the IDE call MSBuild.
- **The tooling is .NET only.** The end-to-end test is the xunit v3 project
  `tests/AsmSdk.Tests` (`dotnet test`, 48 tests), and the toolchain is staged by
  `toolchain/fetch.cs`, a .NET 10 file-based app (`dotnet run toolchain/fetch.cs -- --rid
  win-x64`). Neither the repository nor CI needs Python.
  - The tests cover what `tests/run.py` checked, one test per expectation, plus IDE
    integration. Through MSBuild they check the declared item types, that every file is
    one item, the up-to-date inputs and outputs, and a replay of Rider's design-time build
    against a control build that does run the tools.
  - `fetch.cs` decodes `.tar.xz` with SharpCompress (.NET has no xz decoder). On the 901 MB
    Windows LLVM archive it took 83.5 s against 78.0 s for Python's lzma, and staged
    byte-identical tools. `VERSIONS.txt` now ends its lines with LF on every build machine.
- **Target frameworks:** `freestanding` and `libc`, and `<TargetFrameworks>freestanding;libc</TargetFrameworks>`
  to build both, exactly like a multi-targeted `.csproj`. Behind the names, freestanding is
  netstandard1.0 and libc is netstandard2.0, so NuGet's own rules say who may use what:
  - a libc project may reference freestanding projects and packages;
  - a freestanding project that references a libc-only project fails at restore with
    `NU1201`, and a libc-only package with `NU1202`;
  - a project or package that targets both gives each consumer the nearest build. A .NET
    project gets the libc build.
- **Implicit preprocessor symbols, as in C#:** `DEBUG` or `RELEASE` (the configuration),
  and `FREESTANDING` or `LIBC` (the target framework), appended after the project body, so
  setting `DefineConstants` never drops them. `DisableImplicitConfigurationDefines` and
  `DisableImplicitFrameworkDefines` turn them off.
- **NativeAOT's names for extra link input:** `LinkerArg` items, and `ExportsFile` for the
  version script (with `--export-dynamic` for an executable, as NativeAOT does). Editing the
  version script relinks.
- **Package layout per target framework:** `build/<framework>/`, `buildTransitive/<framework>/`,
  an empty `lib/<framework>/_._` marker, `native/linux-x64/<tfm>/`, and, when a project
  multi-targets, `runtimes/linux-x64/nativeassets/<framework>/` for its shared libraries.
- **`tests/projects`:** test projects for the compatibility errors, the removed settings,
  `StartupObject`, `ExportsFile`, `LinkerArg`, `DefineConstants`, `DebugSymbols`, a
  multi-targeted project referencing a single-targeted one, and a libc package consumed by
  version. `tests/AsmSdk.Tests` builds them all, and runs the executables.
- **The `Hello.Library` sample** targets both frameworks and reports which build it is
  (`hello_uses_libc`), so `Hello.Net` proves it was given the libc build.
- **The documentation site,** <https://asmfoundation.github.io/AsmSdk/>: guides, the
  complete `.asmproj` reference, the toolchain and the ecosystem. It is built with DocFX
  from `docs/`, with DocFX pinned in `.config/dotnet-tools.json`, and deployed to GitHub
  Pages by `.github/workflows/docs.yml`.

### Changed

- **`docs/asmproj.md` is now the complete reference:** evaluation order, every item and its
  metadata, link lines, the libc stub, and generated files.
- **Two corrections in it:**
  - NASM's messages become MSBuild errors with file and line only with `-Xvc`. `lld`'s
    messages always do.
  - A function missing from the libc stub fails executables, not shared libraries.
- **The package's project URL** points at the documentation site, from the next release.

- **Outputs go to `bin/<Configuration>/<TargetFramework>/`** and `obj/<Configuration>/<TargetFramework>/`,
  as in .NET: `bin/Release/libc/hello-libc` instead of `bin/Release/hello-libc`.
- **Debug information follows `DebugSymbols` and `DebugType`:** DWARF in Debug, none in
  Release, as before; `DebugSymbols=true` adds it to Release, and `DebugType=none` removes it.
- **Every page of the documentation site, the samples and the package readme** use the
  0.2.0 names.

### Removed

- **`tests/run.py` and `toolchain/fetch.py`,** replaced by `tests/AsmSdk.Tests` and
  `toolchain/fetch.cs` (see Added).
- **`AsmLibraryName`, `AsmRuntime`, `AsmDefineConstants`, `AsmDefine` items, `AsmDebugInfo`,
  `AsmEntryPoint`, `AsmLinkFlags` and `AsmOutputKind`.** See the table above.
- **The hidden `netstandard2.0` target framework** of every 0.1.0 project. A project that sets
  it now fails with `ASM0003`.

### Fixed

- **The build targets' comment on `reloc-abs-qword`** said that a shared object always
  resolves a `dq` of a label at load time. That holds only in a writable section: `.data`,
  or `.data.rel.ro` declared `write`. In `.rodata`, or in any section without the write
  flag, the link of a shared library or a Libc executable fails. The comment now says so,
  and explains why the warning can stay off: the linker rejects every case that cannot
  work. Only the comment changed; the build does the same.
- **The guide's jump-table rule** now covers Libc executables, which are PIEs, as well as
  shared libraries. It also says that a Freestanding executable, linked `-static`, accepts
  a `dq` of a label in any section.
- **Multi-targeting never worked in 0.1.0.** The SDK set `TargetFramework` before the
  project body, which turned any `TargetFrameworks` into a single-target build, and
  Microsoft.NET.Sdk gives the outer build of a project with an unknown extension the
  single-target common targets ("Non-CrossTargeting GetTargetFrameworks target should not
  be used in cross targeting (outer) build"). The default is now applied after the body,
  and the outer build gets `Microsoft.Common.CrossTargeting.targets`.
- **A referenced `.asmproj` could be built with the referencing project's
  `TargetFramework`.** `_AsmResolveProjectReferences` now removes the same global
  properties that `ResolveProjectReferences` removes.
- **A 0.1.0 package counted as compatible with every framework,** because it had no
  `lib/` folder. The `lib/<framework>/_._` markers narrow it to the frameworks it was
  built for.

## [0.1.0] — 2026-11-17

The first release.

### Added

- **`.asmproj` projects** (`<Project Sdk="AsmFoundation.Sdk">`). NASM sources
  become a Linux x86-64 shared library, static library or executable, or just
  objects, chosen with the csproj-style `OutputType`.
- **Two runtimes:**
  - `Freestanding` (the default): raw system calls, nothing linked;
  - `Libc`: glibc linked dynamically through a generated `libc.so.6` stub, so
    no sysroot is needed. A `Libc` executable starts in `main` through the
    SDK's `crt1`.
- **References:**
  - `ProjectReference` between `.asmproj` projects adds the include folders and
    links the library;
  - `ProjectReference` from a `.csproj` copies the shared library next to the
    program;
  - `PackageReference` to an asm package adds the package's include folders and
    library.
- **`dotnet pack`** writes native packages:
  - `include/`;
  - `native/linux-x64/*.a`;
  - `runtimes/linux-x64/native/*.so`;
  - optional `src/`;
  - generated `build/` and `buildTransitive/` props.
- **Exact incremental builds:** a rebuild without changes starts no tool; an
  include file change reassembles the sources that can include it.
- **`AsmFoundation.Toolchain` 0.1.0** for `win-x64`, `linux-x64` and
  `osx-arm64`:
  - NASM 3.02: the official binary on Windows, built from source on Linux
    (statically) and on macOS (arm64);
  - LLVM 23.1.5's `lld`, `llvm-ar` and `llvm-readobj`.

  Every download is pinned by SHA-256 and verified before use.
- **Samples and an end-to-end test** (`tests/run.py`) that CI runs on Windows,
  Linux and macOS.
  - It checks every output's ELF properties: type, SONAME, `DT_NEEDED`,
    interpreter, exports and archive members.
  - It runs the executables and a C# program that P/Invokes two asm shared
    libraries.
  - It verifies the incremental builds.

[Unreleased]: https://github.com/AsmFoundation/AsmSdk/compare/v0.5.0...HEAD
[0.5.0]: https://github.com/AsmFoundation/AsmSdk/releases/tag/v0.5.0
[0.4.0]: https://github.com/AsmFoundation/AsmSdk/releases/tag/v0.4.0
[0.3.0]: https://github.com/AsmFoundation/AsmSdk/releases/tag/v0.3.0
[0.2.0]: https://github.com/AsmFoundation/AsmSdk/releases/tag/v0.2.0
[0.1.0]: https://github.com/AsmFoundation/AsmSdk/releases/tag/v0.1.0
