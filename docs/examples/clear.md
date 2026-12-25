# Clear: add an effect to ffmpeg

Under water everything turns blue and gray. This effect takes the tint out of a video, and gives each
part of the picture its contrast back. It is one file of 3 KB. ffmpeg loads it like the effects that it
came with. Here it runs in your browser, on every picture of the film, or of one of yours.

<figure class="ex-shot ex-live ex-clear">
<div class="ex-stage">
<img src="media/clear.jpg" width="1200" height="675" alt="Divers at work under water. Left of the line as the camera filmed them, blue and hazy. Right of it with the effect, in clear colors">
<canvas width="1024" height="576" role="img" aria-label="Divers at work under water. Left of the line as the camera filmed them, blue and hazy. Right of it with the effect, in clear colors. The line follows the pointer" hidden></canvas>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><label class="wasm-demo-choice">A film or photo of yours <input type="file" accept="video/*,image/*"></label></span>
<span class="ex-sliders"><label>contrast <input type="range" min="0" max="1" step="0.01" value="0.3"></label><label>color <input type="range" min="0" max="1" step="0.01" value="0.5"></label></span>
</div>
<figcaption>Left as filmed, right with the effect. What you choose stays on your computer. Film: NASA, NEEMO 17, public domain.</figcaption>
</figure>
<script type="module" src="media/clear/clear.js"></script>

For ffmpeg it is a library. In the repository's `samples` folder ([how to get it](index.md#running-them)),
build it:

```sh
cd Clear
dotnet build -c Release
```

Tell ffmpeg where it is, and play the film that comes with the sample. On Linux:

```sh
export FREI0R_PATH=$PWD/bin/Release/libc/linux-x64
ffplay -vf frei0r=clear dive.mp4
```

On Windows, in PowerShell:

```powershell
$env:FREI0R_PATH = "$PWD\bin\Release\libc\win-x64"
ffplay -vf frei0r=clear dive.mp4
```

This needs an ffmpeg that was built with frei0r, the kind of plugin this is. The one in Debian and Ubuntu
is, and so is the "full" build for Windows from gyan.dev (`winget install Gyan.FFmpeg`).

## With your own video

Write a new file:

```sh
ffmpeg -i dive.mp4 -vf frei0r=clear clear.mp4
```

See both pictures side by side:

```sh
ffplay -vf "split[a][b];[b]frei0r=clear[c];[a][c]hstack" dive.mp4
```

Move its two sliders, from 0 to 1. The first is the contrast, 0.3 if you say nothing, and the second is how
much of the tint goes, usually 0.5:

```sh
ffplay -vf "frei0r=clear:0.6|0.9" dive.mp4
```

MLT, the engine of the video editors Kdenlive and Shotcut, loads the same file:

```sh
melt dive.mp4 -filter frei0r.clear
```

## What a program asks first

An effect is a library with nine functions. Before a program shows the effect, it asks for a name, a kind
and the sliders. Two lines say how the answers look in memory:

```nasm
STRUCT plugin_info, const char* name, const char* author, int32_t kind, int32_t pixels, int32_t frei0r, int32_t major, int32_t minor, int32_t sliders, const char* about
STRUCT slider_info, const char* name, int32_t kind, const char* about
```

After that `slider_info.kind` is a place that the source can name, and nobody counts bytes:

```nasm
    mov     [ARG1 + slider_info.name], rax
    mov     [ARG1 + slider_info.about], r10
    mov     dword [ARG1 + slider_info.kind], 1          ; a number from 0 to 1
```

## One source for two systems

Windows and Linux hand arguments over in different registers. The macros know them. One place is left in
the file where the difference shows:

```nasm
FUNCTION f0r_update, 4, rbx, rbp, rsi, rdi, r12, r13, r14, r15, xmm6, xmm7
    mov     rbx, ARG1
%ifdef WINDOWS
    mov     rsi, ARG3                       ; Windows counts "time" among the arguments, though it
    mov     rdi, ARG4                       ; travels in a floating-point register
%else
    mov     rdi, ARG3                       ; the others do not: "in" is already in rsi
%endif
```

## How it clears the picture

1. **Color.** The water tints everything the same way. Half of the frame's average tint is taken out.
2. **Contrast.** The haze pushes dark and bright together. The picture is cut into 64 tiles, and each gets the
   curve that spreads its own pixels out again. Every pixel follows a blend of the four curves around it,
   so no edge of a tile shows.

The second step is known as contrast limited adaptive histogram equalization. OpenCV has it too, and the
two agree in every byte.

[`clear.asm`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Clear/clear.asm) has all of it, in
390 lines without the comments. A picture of 1920 by 1080 takes 6.7 ms on one core of an Intel Core
i9-13900K, called directly and not through ffmpeg. Pictures can be up to 4K, 3840 by 2160.

## In this page

[`clear.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Clear/Page/clear.wasm.s) has the same steps in WebAssembly, and makes the same
bytes. For every picture of the film, the page copies the pixels into the module's memory, calls one function
and shows what comes out.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Clear.cs)
on x64 Windows and Linux. A program in C# plays ffmpeg's part. It loads the effect, works out itself what 160
pictures have to be, and compares every byte. The test that runs ffmpeg itself is skipped on the build
machines, which do not have it.

By hand, on 2026-12-25:

- **OpenCV** worked out what all 676 pictures of the original film should be, in 1920 by 1080, while ffmpeg
  7.0 ran the effect on Windows. No byte differed. Where a side is no multiple of 8, the result differs a
  little from OpenCV's.
- **ffmpeg 6.1 on Ubuntu** wrote the same bytes as ffmpeg 7.0 on Windows.
- **MLT 7.22** listed the effect with both sliders and played it. Kdenlive and Shotcut themselves were not
  tried.

The version in this page is held against the same C# rules, on every build machine: another 160 pictures, byte
for byte ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
