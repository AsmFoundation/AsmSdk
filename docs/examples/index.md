---
title: Examples
_disableAffix: true
---
# Examples

Three screensavers and fourteen small programs. Each one shows something that assembly can do now. The line
on top is what you type, and the picture under it is what you get. Open one to try it: the screensavers and
ten of the programs run right there, in your browser.

<h2 id="screensavers">Screensavers</h2>
<div class="ex-cards">
<a class="ex-card" href="pixels.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Screensavers/Web</span><span class="ex-pic"><video src="media/pixels.mp4" poster="media/pixels.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>Every pixel is real</strong><span>A world of 33 million grains. Each one falls, flows, burns or melts by itself.</span></span></a>
<a class="ex-card" href="horde.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Screensavers/Web</span><span class="ex-pic"><video src="media/horde.mp4" poster="media/horde.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>The Horde</strong><span>A million of the undead climb over each other until the pile is as high as the wall.</span></span></a>
<a class="ex-card" href="war.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Screensavers/Web</span><span class="ex-pic"><video src="media/war.mp4" poster="media/war.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>The Folding War</strong><span>A painting in which a million soldiers fight, with heroes, dragons and gold leaf.</span></span></a>
</div>
<h2 id="run">Where assembly can run</h2>
<div class="ex-cards">
<a class="ex-card" href="clear.md"><span class="ex-cmd"><b>&gt;</b> ffplay -vf frei0r=clear dive.mp4</span><span class="ex-pic"><img src="media/clear.jpg" alt=""></span><span class="ex-say"><strong>Add an effect to ffmpeg</strong><span>One file of 3 KB takes the haze out of a video. ffmpeg and video editors load it.</span></span></a>
<a class="ex-card" href="turbo.md"><span class="ex-cmd"><b>&gt;</b> node race.mjs ../Clear/dive.mp4</span><span class="ex-pic"><video src="media/turbo.mp4" poster="media/turbo.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>Make FFmpeg faster in a web page</strong><span>84 functions go into ffmpeg.wasm while it runs. The same file comes out in less than half the time.</span></span></a>
<a class="ex-card" href="flame.md"><span class="ex-cmd"><b>&gt;</b> dotnet run flame.cs</span><span class="ex-pic"><img src="media/flame.png" alt=""></span><span class="ex-say"><strong>See what a web request does</strong><span>A profiler inside .NET writes down every call, and draws one request.</span></span></a>
<a class="ex-card" href="colors.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Colors/App</span><span class="ex-pic"><img src="media/colors.png" alt="" class="ex-top"></span><span class="ex-say"><strong>Add a function to SQLite</strong><span>A new SQL function finds the nearest color, song or text. It comes from a library of 3 KB.</span></span></a>
<a class="ex-card" href="postcard.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Postcard</span><span class="ex-pic"><img src="media/postcard.png" alt=""></span><span class="ex-say"><strong>Ship a website as one file</strong><span>The server and its pages are one program of 5 KB. Its container holds nothing else.</span></span></a>
<a class="ex-card" href="sprint.md"><span class="ex-cmd"><b>&gt;</b> dotnet publish Sprint/Bars</span><span class="ex-pic"><video src="media/sprint.mp4" poster="media/sprint.png" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>Start a cloud function at once</strong><span>A function for AWS Lambda that is ready in 0.4 milliseconds, alone or inside a C# one.</span></span></a>
<a class="ex-card" href="gears.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Gears/Web</span><span class="ex-pic"><video src="media/gears.mp4" poster="media/gears.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>Use the whole computer from a web page</strong><span>SIMD, every core and the graphics chip move the same stars. A guide shows how to use each.</span></span></a>
</div>
<h2 id="make">How assembly is made</h2>
<div class="ex-cards">
<a class="ex-card" href="tracer.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Tracer/App</span><span class="ex-pic"><img src="media/tracer.png" alt=""></span><span class="ex-say"><strong>See where every number goes</strong><span>A wrong shuffle loses four numbers. The picture shows where, and names the line.</span></span></a>
<a class="ex-card" href="live.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Live/Host</span><span class="ex-pic"><video src="media/live.mp4" poster="media/live.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>Change it while it runs</strong><span>Save the source, and the running picture takes the new code.</span></span></a>
<a class="ex-card" href="guard.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Guard/Check</span><span class="ex-pic"><img src="media/guard.png" alt="" class="ex-top"></span><span class="ex-say"><strong>Catch a lost register in a test</strong><span>These functions return the right number and still break your program. The test says why.</span></span></a>
<a class="ex-card" href="cycles.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project Cycles/App</span><span class="ex-pic"><img src="media/cycles.png" alt="" class="ex-top"></span><span class="ex-say"><strong>Let C# write the assembly</strong><span>A line of text per instruction becomes the loops that time it on your processor.</span></span></a>
<a class="ex-card" href="fibers.md"><span class="ex-cmd"><b>&gt;</b> dotnet run --project consumers/Rain</span><span class="ex-pic"><video src="media/rain.mp4" poster="media/rain.jpg" autoplay muted loop playsinline aria-hidden="true"></video></span><span class="ex-say"><strong>Get new words from a package</strong><span>A package adds SPAWN and SLEEP to assembly. A hundred and sixty raindrops use them.</span></span></a>
<a class="ex-card" href="silk.md"><span class="ex-cmd"><b>&gt;</b> dotnet run silk.cs</span><span class="ex-pic"><img src="media/silk.jpg" alt=""></span><span class="ex-say"><strong>Give a C# script an engine</strong><span>One C# file, one line that names an assembly project, a billion points.</span></span></a>
<a class="ex-card" href="carry.md"><span class="ex-cmd"><b>&gt;</b> dotnet run carry.cs</span><span class="ex-pic"><img src="media/carry.png" alt="" class="ex-top"></span><span class="ex-say"><strong>Put assembly between lines of C#</strong><span>C# has no word for the carry flag. A loop of six instructions adds numbers of 100,000 digits in less than half the time.</span></span></a>
</div>

## Running them

All you need is the [.NET 10 SDK](https://dotnet.microsoft.com/download) and a copy of the repository's
[`samples`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples) folder. The assembler and the
linker come from nuget.org with the first build.

```sh
git clone --depth 1 https://github.com/AsmFoundation/AsmSdk
cd AsmSdk/samples
```

The commands on this page and on each example's page start from there. Rain needs its package first
(`dotnet pack Fibers`). `flame.cs`, `silk.cs` and `carry.cs` are in the folders `Flame`, `Silk` and `Carry`,
Turbo's race is in `Turbo`, and [ffmpeg has to be told](clear.md) where its effect is. Colors and Guard have
x64 and ARM64 sources, Carry has one text for both, and Gears, Turbo and the screensavers are WebAssembly. The
other nine are x64 assembly. What runs at the top
of an example's page is its WebAssembly version, and most samples keep that in a folder called `Page`.

To use one in a repository of your own, copy its folder next to a `global.json` that names the SDK:

```json
{ "msbuild-sdks": { "AsmFoundation.Sdk": "0.5.0" } }
```

## In depth

Longer walks through complete projects: the project file, the assembly that matters, and how it is
tested.

<ul class="ex-depth">
<li><a href="crc32c.md">Crc32C</a><span>one library for ten platforms, called from C#, with a WebAssembly build</span></li>
<li><a href="nuget-for-dotnet.md">Shipping to .NET through NuGet</a><span>the same library as two packages, and a program that never mentions assembly</span></li>
<li><a href="testing-and-benchmarks.md">Testing and measuring from C#</a><span>xunit against a C# reference, a broken constant caught, BenchmarkDotNet</span></li>
<li><a href="callers.md">Crc32C from C++, Python, Rust, Go and Zig</a><span>one small program in each language, over the header that the SDK writes</span></li>
<li><a href="wordcount.md">WordCount</a><span><code>wc</code> on the C library</span></li>
<li><a href="hexdump.md">HexDump</a><span><code>xxd</code> without a C library, and as a WASI command</span></li>
</ul>

The smallest samples are the `Hello.*` projects, with a few lines each:
[Getting started](../guide/getting-started.md) builds the same kinds, and
[Samples](../ecosystem/samples.md) lists every project in the folder.

**A whole server in assembly:** [GrpcAsm](https://github.com/AsmFoundation/GrpcAsm), built with AsmSdk,
hosts ordinary grpc-dotnet service classes on an engine written in x86-64 assembly.
[In a measurement of 12 paired rounds](https://github.com/AsmFoundation/GrpcAsm/blob/main/benchmarks/endtoend/2026-11-20-aspnet/README.md)
on four virtual processors, it served a 1 KiB order at 4.0 times the calls per second of ASP.NET Core
gRPC. That page has the figures for one processor too, and what GrpcAsm does not do yet.

## How they are checked

Every example runs in AsmSdk's end-to-end tests on every push. Five machines run them, with Windows,
Linux and macOS, on x64 and ARM64. Each page says at its end what is checked, and where. The tests are
[`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
for the seventeen above,
[`ExampleTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleTests.cs)
for Crc32C, WordCount and HexDump, and
[`CallerTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/CallerTests.cs)
for the other languages.

A clone needs no test run before it builds the samples. The tests do more: they build the SDK of the
checkout first, and then every sample with it.

```sh
dotnet run toolchain/fetch.cs -- --rid linux-x64                 # or win-x64, win-arm64, linux-arm64, osx-arm64
dotnet test --project tests/AsmSdk.Tests/AsmSdk.Tests.csproj     # packs the SDK, builds every sample, checks them
```
