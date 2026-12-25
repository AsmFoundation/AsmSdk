# Turbo: make FFmpeg faster in the browser

ffmpeg.wasm is FFmpeg for web pages. It converts a video in the browser, and no server sees it. On a PC,
FFmpeg owes its speed to assembly. In a browser it has none. Turbo adds 84 functions, written by hand, in
one file of 50 KB. ffmpeg.wasm stays as it was published. At FFmpeg's usual settings it then writes the
same video in less than half the time.

<figure class="ex-shot ex-race">
<code>ffmpeg -i dive.mp4 -t 3 -vf scale=640:-2 out.mp4</code>
<div class="ex-lanes">
<div class="ex-lane"><video src="media/turbo/dive.mp4" muted playsinline preload="auto" aria-hidden="true"></video><strong>As published</strong><output>0.0 s</output><progress max="1" value="0" aria-label="How far the published version is"></progress></div>
<div class="ex-lane"><video src="media/turbo/dive.mp4" muted playsinline preload="auto" aria-hidden="true"></video><strong>With Turbo</strong><output>0.0 s</output><progress max="1" value="0" aria-label="How far the version with Turbo is"></progress></div>
</div>
<div class="ex-race-bar"><button type="button" disabled>Start the race</button><label>Or a film of yours <input type="file" accept="video/*" disabled></label><span class="ex-race-say" role="status"></span></div>
<figcaption>Both run in your browser at the same time, and each film plays as fast as its encoder works. The button loads ffmpeg.wasm, 11 MB, from the jsDelivr CDN. The film stays on your computer. Film: NASA, NEEMO 17, public domain.</figcaption>
</figure>
<script type="module" src="media/turbo/race.js"></script>

The same race in a terminal, in the repository's `samples` folder ([how to get it](index.md#running-them)).
It needs [Node.js](https://nodejs.org) too, version 20 or later:

```sh
cd Turbo
dotnet build -c Release
node race.mjs ../Clear/dive.mp4
```

```text
dive.mp4 in ffmpeg.wasm 0.13.0, twice at the same time:
  as published   29.2 s
  with Turbo     12.1 s, 2.4 times as fast
  Both wrote the same file, byte for byte: out.mp4, 796,857 bytes
```

## In your own page

Put four files next to each other: `turbo.js`, `places.js`, `core.js`, and the `turbo.wasm` that the build
made. With the package `@ffmpeg/ffmpeg`, one address changes:

```js
const cdn = "https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.13.0/dist/esm";
await ffmpeg.load({
  coreURL: new URL("turbo/core.js", document.baseURI).href,
  wasmURL: `${cdn}/ffmpeg-core.wasm`,
});
```

A page that starts FFmpeg's core itself wraps one function:

```js
import createFFmpegCore from "https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.13.0/dist/esm/ffmpeg-core.js";
import { turbo } from "./turbo.js";

const core = await turbo(createFFmpegCore)();
```

`core.turbo` says how many functions were replaced. For a version that Turbo does not know it is 0, and
FFmpeg works as before.

## What it brings

A film of 640 by 360 pixels as H.264, which is what FFmpeg makes of an `.mp4`:

| FFmpeg's setting | ffmpeg.wasm 0.13.0 | ffmpeg.wasm 0.12.10 |
|---|---:|---:|
| the usual one, `medium` | 2.5 times as fast | 3.1 times as fast |
| `-preset veryfast` | 2.0 times | 2.4 times |
| `-preset ultrafast` | 1.6 times | 1.7 times |

Medians of three races each, on an Intel Core i9-13900K with Node.js 22. The race at the top of this page
came out at 2.1 to 2.3 in Chrome and in Firefox there.

Making a picture larger or smaller is faster for every format. Reading a video, its sound, and writing
other formats take as long as before, or nearly so.

## How it gets in

FFmpeg calls its fast functions through a table, so that it can choose the best ones for each processor.
In a browser only those compiled from C are there to choose. But JavaScript can write into the table, even
while the program runs:

```js
for (const [name, spots] of Object.entries(known)) {
  for (const [place] of spots) table.set(place, instance.exports[name]);
}
```

The new functions get addresses in FFmpeg's memory, so they have to work there. One line in the project
asks the linker for a module without a memory of its own:

```xml
<LinkerArg Include="--import-memory" />
```

## One of the 84

The encoder compares blocks of pixels all the time. A PC has an instruction for that, and WebAssembly has
none. So this takes the larger and the smaller of each two pixels and subtracts, for sixteen at once:

```asm
.macro DISTANCE sums, a, b
    local.get \a
    local.get \b
    i8x16.max_u
    local.get \a
    local.get \b
    i8x16.min_u
    i8x16.sub
    i16x8.extadd_pairwise_i8x16_u
    local.get \sums
    i16x8.add
    local.set \sums
.endm
```

The macros around it make a function for each size of block, from 4 by 4 to 16 by 16:

```asm
SAD 16, 16, 16
SAD 16, 8, 8
SAD 8, 16, 8
```

All of it is in
[five sources](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Turbo), 2,150 lines without the
comments. They are written from the arithmetic. Nothing is copied from FFmpeg or x264.

## Another version, another project

A published file has no names in it. So a tool asks: it calls every function in the table with the same
pixels as Turbo's own, and keeps the ones that give the same answers. That takes 40 seconds:

```sh
node tools/find.mjs path/to/some-ffmpeg.wasm
```

This is what there is on GitHub in December 2026, and what the tool said:

| Project | | With Turbo |
|---|---|---|
| [ffmpeg.wasm](https://github.com/ffmpegwasm/ffmpeg.wasm) | 18,100 stars. The whole command line. | 84 functions in 0.13.0 and in 0.12.10. Not in its build for several threads, which gets its memory from outside. |
| [libav.js](https://github.com/Yahweasel/libav.js) | 535 stars. FFmpeg's libraries as JavaScript functions, in small builds for certain formats. | 7 functions in `vp8-opus-avf`, 9 in `vp9-opus-avf`. Making a picture smaller is at least 3 times as fast. |
| [libmedia](https://github.com/zhaohappy/libmedia) | 408 stars. A player and tools in TypeScript, with a module for each format. | Not tried. Its modules get memory and table from outside. |
| [FFmpegBlazor](https://github.com/sps014/FFmpegBlazor) | 148 stars. ffmpeg.wasm for C# in a Blazor page. | Not tried. |
| [ffmpeg-wasm](https://github.com/openclaw/ffmpeg-wasm) | 61 stars. For Node.js, without the GPL parts. | Not tried. There is no published build. |

FFmpeg 9.1 has 187 assembly files for PCs and 69 for ARM64. For WebAssembly it has none.

The builds keep their own licenses. The one of ffmpeg.wasm contains x264 and is under the GPL, which matters
to you if you give it to others.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Turbo.cs),
in Node.js:

- **Each function** against the one it replaces, in all four builds: 900 calls with noise, with black and
  white, and with a soft ramp. The results have to be equal, and so has every byte around them.
- **A second of film** in both versions of ffmpeg.wasm. The file has to be the same with Turbo and without.
- **Two cores that start at the same time** have to get the functions each.
- **The race on this page** has to run the sample's present files.

By hand, on 2026-12-25:

- **The places.** ffmpeg.wasm was built from its sources once more, in both versions, with the names of its
  functions kept. Each of the 84 had been found in its right place.
- **The browsers.** The race ran in Chrome 159 and in Firefox 162, and `core.js` with version 0.13.0 of the
  package `@ffmpeg/ffmpeg` in Chrome. Safari was not tried.
