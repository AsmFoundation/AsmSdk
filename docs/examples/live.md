# Live: change it while it runs

Assembly draws this picture, in your browser. Change the lines under it, and the running picture takes
the new code. Nothing restarts: what moves goes on moving.

<figure class="ex-shot ex-live ex-scene">
<div class="ex-stage">
<video src="media/live.mp4" poster="media/live.jpg" width="960" height="540" autoplay muted loop playsinline controls aria-label="Five glowing balls drift in a terminal. After a save they turn into rings that travel outward, a typo is reported while the rings go on, and after another save the balls have one glowing skin"></video>
<canvas width="960" height="540" role="img" aria-label="Five glowing balls drift across a dark field. One of them follows the pointer" hidden></canvas>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers" role="status"></span>
<span class="wasm-demo-controls"><button type="button" data-look="soft">soft balls</button><button type="button" data-look="rings">rings</button><button type="button" data-look="skin">one skin</button></span>
</div>
<textarea class="ex-editor" rows="11" spellcheck="false" autocapitalize="off" autocomplete="off" aria-label="The assembly that decides what the picture looks like" hidden></textarea>
<figcaption>WebAssembly's own assembly language, for four pixels at a time. Local 0 is how near the balls are, local 1 is the time, and 2 to 5 are free. What is left at the end is the light.</figcaption>
</figure>
<script type="module" src="media/live/scene.js"></script>

On your computer it is a file that you save. About a second later the running program uses the new code.
In the repository's `samples` folder ([how to get it](index.md#running-them)):

```sh
dotnet run --project Live/Host
```

It needs an x64 processor and a terminal with 24-bit color, such as Windows Terminal. A small font
gives a finer picture. Ctrl+C ends it.

## Try it

Open `Live/Scene/scene.asm` in an editor beside the terminal. The line between its two rulers
decides what the picture looks like:

```nasm
    ; ---- what it looks like: xmm0 in and out; xmm1 to xmm5 are free ----
    mulps   xmm0, xmm0                      ; soft balls that melt together
    ; --------------------------------------------------------------------
```

Put this in its place and save. Rings appear, and travel outward:

```nasm
    rsqrtps xmm0, xmm0     ; one over the root of the sum: a distance
    mulps   xmm0, [rings]  ; a ring wherever it is a whole number,
    movss   xmm1, [rbx]    ; and all of them travel with the clock
    shufps  xmm1, xmm1, 0
    subps   xmm0, xmm1
    cvtps2dq xmm1, xmm0
    cvtdq2ps xmm1, xmm1
    subps   xmm0, xmm1
    mulps   xmm0, xmm0
    mulps   xmm0, [sharp]
    addps   xmm0, [thin]
    movaps  xmm1, [thin]
    divps   xmm1, xmm0
    movaps  xmm0, xmm1
    mulps   xmm0, [sharp]
```

Or this, for one glowing skin around all five:

```nasm
    subps   xmm0, [shell]  ; one glowing skin around them all
    mulps   xmm0, xmm0
    addps   xmm0, [thin]
    movaps  xmm1, [thin]
    divps   xmm1, xmm0
    movaps  xmm0, xmm1
    mulps   xmm0, [sharp]
```

A line that does not assemble costs nothing. Its place and the assembler's message appear under the
picture, which goes on with the last version that worked.

## How the code is swapped

The scene is an ordinary shared library with one function,
[`scene_frame`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Live/Scene/scene.asm).
Everything else is in
[`Scene.cs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Live/Host/Scene.cs), about
150 lines of C#:

1. It watches the folder. After a save it runs `dotnet build` for this machine's platform alone.
2. It copies the new library to a name of its own. Windows locks a library that is loaded, and
   every system answers a second load of the same path with the code it already has.
3. The drawing loop asks for a new version between two frames. At that moment nobody is inside the
   old code, so the old library can go.

```csharp
nint old = library;
library = NativeLibrary.Load(next.Library);
Frame = (delegate* unmanaged<uint*, int, int, float*, void>)NativeLibrary.GetExport(library, "scene_frame");
if (old != 0) NativeLibrary.Free(old);
```

The clock and the balls belong to the C# program and not to the library. That is why a new version
goes on where the old one was.

From the save to the new picture it takes 0.6 to 0.9 seconds on an Intel Core i9-13900K. Nearly all
of that is `dotnet build`.

## In this page

The function that you change at the top is one of two in [`scene.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Live/Page/scene.wasm.s). The
page keeps the module that AsmSdk built. It assembles your lines with
[a small assembler of its own](https://github.com/AsmFoundation/AsmSdk/blob/main/docs/examples/media/live/assembler.js), and puts them in the place of that
function. The balls, the clock and the pixels are in a memory that belongs to the page, so a new version finds
them as the last one left them.

## In a program of your own

This works for anything you tune by looking or listening: an image filter, a synthesizer, the inner
loop of a game. Take `Scene.cs`, give it your project's folder and your function's name, and keep the
state on the C# side.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs)
on x64 Windows and Linux. The test starts the program on a copy of the sample and saves the source
three times: with the rings above, with a typo, and with the glowing skin. The picture has to change,
the typo has to be reported with its line while the drawing goes on, and the scene's clock may not
start again.

For the three looks at the top of this page, AsmSdk builds the same lines, and the page's assembler has to make the
same module, byte for byte. Wrong lines have to be named while the picture goes on ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
