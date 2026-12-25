# Silk: give a C# script an engine

Assembly draws this picture, point by point, while you look at it. In the browser it runs as WebAssembly.
On your computer the same engine runs inside one C# file, and there it draws a billion points in about a
second.

<figure class="ex-shot ex-live ex-silk">
<div class="ex-stage">
<img src="media/silk.jpg" width="1200" height="675" alt="A shape like folded silk in mint and teal on a dark ground, made of very many fine points">
<canvas width="1200" height="675" role="img" aria-label="A shape like folded silk, made of very many fine points. It changes when you drag across it" hidden></canvas>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><button type="button" data-look="silk">silk</button><button type="button" data-look="veil">veil</button><button type="button" data-look="ember">ember</button><button type="button" data-look="reef">reef</button></span>
<span class="ex-sliders"><label>a <input type="range" min="-3" max="3" step="0.01"></label><label>b <input type="range" min="-3" max="3" step="0.01"></label><label>c <input type="range" min="-3" max="3" step="0.01"></label><label>d <input type="range" min="-3" max="3" step="0.01"></label></span>
</div>
<figcaption>Drag across the picture to pull the shape. Four numbers make it. On your computer, <code>dotnet run silk.cs</code> draws the same one.</figcaption>
</figure>
<script type="module" src="media/silk/silk.js"></script>

In the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
cd Silk
dotnet run silk.cs
```

The first line of the file names an assembly project, and `dotnet run` builds both. The picture is
`silk.png`, 1920 by 1080. On an Intel Core i9-13900K its billion points take about a second with eight
threads, and under three seconds with one. It needs an x64 processor with AVX2, from 2013 or later.

## Other pictures

A word after two dashes picks another shape: `dotnet run silk.cs -- veil`.

<div class="ex-three">
<figure class="ex-shot"><img src="media/veil.jpg" width="1200" height="675" alt="A violet and pink veil"><figcaption>veil</figcaption></figure>
<figure class="ex-shot"><img src="media/ember.jpg" width="1200" height="675" alt="A glowing orange shape"><figcaption>ember</figcaption></figure>
<figure class="ex-shot"><img src="media/reef.jpg" width="1200" height="675" alt="A blue and green shape"><figcaption>reef</figcaption></figure>
</div>

Four numbers from -3 to 3 make a shape of your own. Some shrink to a few dots: change one of the four a
little then. Two more numbers set the millions of points and the width, here four billion points in 4K:

```sh
dotnet run silk.cs -- 1.5,-1.8,1.6,0.9 4000 3840
```

## One line connects them

```csharp
#:project Orbit/Orbit.asmproj
```

There is no project file for the C# side, no import to write and no path to a library. The function's
declaration is in the assembly source:

```nasm
PROTO void orbit_run(uint32_t* density, const float* shape, float* points, uint64_t steps, int32_t width, int32_t height)
```

From that line the SDK writes the C# method, and the script calls it:

```csharp
Orbit.Orbit.OrbitRun(d, form, p, (ulong)Math.Max(points / Walks / 8, 1), width, height);
```

So a script can have one part that runs at full speed, and stay a script.

## Who does what

C# does what C# is good at: it reads the arguments, finds the shape's edges, starts up to eight
threads, turns counts into colors and writes the PNG. Assembly does the part that runs a billion times.

A point follows two formulas and lands somewhere new, again and again:

```text
x' = sin(a y) + c cos(a x)            y' = sin(b x) + d cos(b y)
```

The engine counts how often each pixel is hit, and those counts are the picture. It moves eight points
with every instruction. The sine is a short polynomial, good to seven digits:

```nasm
    vmovaps ymm12, [s9]
    vfmadd213ps ymm12, ymm15, [s7]
    vfmadd213ps ymm12, ymm15, [s5]
    vfmadd213ps ymm12, ymm15, [s3]
    vfmadd213ps ymm12, ymm15, [s1]
    vmulps  %1, %1, ymm12
```

There is one trap. In 32-bit numbers a point soon comes to a place where it has been before. From there
it would repeat itself for ever and draw a single thin line. The engine therefore adds a random nudge,
far smaller than a pixel, to every step.

[`orbit.asm`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Silk/Orbit/orbit.asm) has all of
it, in 165 lines.

## In this page

The engine at the top is [`orbit.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Silk/Orbit/orbit.wasm.s): the same function, with four points
in a register instead of eight. The project builds it for the browser beside the other platforms, because
`browser-wasm` stands in its list. [`painter.js`](https://github.com/AsmFoundation/AsmSdk/blob/main/docs/examples/media/silk/painter.js) does around it what
`silk.cs` does, and shows every step.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
on x64 Windows and Linux. The script runs as above and has to write a PNG of the size asked for. The
engine is also compared with the same steps in plain C#, one point at a time, on 17 pictures: every
counter and the last bit of every point have to be equal.

The engine in this page draws all four shapes, and each picture has to be the one that the two formulas make in double
precision ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
