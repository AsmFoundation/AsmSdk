# Fibers: get new words from a package

In assembly, "wait a moment, then go on" usually means writing down where you were. With this package
it is one word. Every drop here is a routine of its own: `SPAWN` starts it, and `SLEEP` lets it wait in
the middle of its loop while the others run.

<figure class="ex-shot ex-live ex-rain">
<div class="ex-stage">
<video src="media/rain.mp4" poster="media/rain.jpg" width="960" height="540" autoplay muted loop playsinline controls aria-label="Green digits fall down a terminal in many columns at different speeds and fade away"></video>
<canvas width="1200" height="680" role="img" aria-label="Green digits fall in many columns at different speeds and fade away. Where the pointer goes, new ones start" hidden></canvas>
</div>
<div class="wasm-demo-bar" hidden>
<span class="wasm-demo-numbers ex-numbers"></span>
<span class="wasm-demo-controls"><span>Move the pointer across: each place it crosses is one more <code>SPAWN</code>.</span></span>
</div>
<figcaption>The same rain in WebAssembly, in your browser. The digits are machine code.</figcaption>
</figure>
<script type="module" src="media/fibers/rain.js"></script>

It rains in a terminal too. In the repository's `samples` folder
([how to get it](index.md#running-them)):

```sh
dotnet pack Fibers
dotnet run --project consumers/Rain
```

This is a drop's whole life, written the way one thinks of it: pick a column, fall, wait, start again.

```nasm
.fall:
    mov     ecx, WIDTH
    call    random
    mov     r12d, eax                       ; its column
    mov     ecx, 3
    call    random
    lea     r14d, [rax + 1]                 ; its pace: ticks a row
    xor     r13d, r13d                      ; its row
.row:
    call    write_letter
    SLEEP   r14d
    inc     r13d
    cmp     r13d, HEIGHT
    jb      .row
    mov     ecx, 40
    call    pause
    jmp     .fall
```

Nothing in it knows that 159 others are running. Such a routine is called a *fiber*. Fibers take
turns, only one runs at a time, and the operating system is not involved.

## A package for other assembly projects

[`Fibers`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/Fibers) is a static library and an
include file. `dotnet pack` puts both into a NuGet package, with a library for each platform:

```text
include/fibers.inc
native/win-x64/freestanding/fibers.lib
native/linux-x64/freestanding/libfibers.a
native/linux-musl-x64/freestanding/libfibers.a
native/osx-x64/freestanding/libfibers.a
```

A project that wants the words names the package. That one line puts `fibers.inc` on its include path
and the right library on its link line:

```xml
<PackageReference Include="Samples.Fibers" Version="1.0.0" />
```

After that, `%include "fibers.inc"` is all the source needs. The words themselves are macros:

```nasm
%macro SLEEP 1
    mov     eax, %1
    call    fibers_yield
%endmacro
```

This is how a team shares more than functions: a calling pattern, a logging line, a whole small
language, with a version number and an update.

## How a routine waits

Each fiber has a stack of its own. To wait, it leaves its registers there, notes where its stack is,
and takes the scheduler's stack instead:

```nasm
HIDDEN_FUNCTION fibers_yield
    push    rbx
    push    rbp
    push    rdi
    push    rsi
    push    r12
    push    r13
    push    r14
    push    r15
    mov     ecx, [current]
    lea     rdx, [saved]
    mov     [rdx + rcx * 8], rsp
    mov     rsp, [scheduler]
    ret  ; into fibers_run, at .back, with eax untouched
ENDFUNCTION
```

Everything the routine needs to go on is on its stack. So it may sleep several calls deep, as a drop
does in `pause`, and goes on exactly there.

`HIDDEN_FUNCTION` means that other projects can link the function, but no library that contains it
exports it.

## In this page

WebAssembly cannot move its stack, so the package has no half for it. The browser can: a function in JavaScript
may answer with a promise, and until that is kept, the browser sets the whole call stack aside. So the two words
exist there as well, and a drop in [`rain.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Fibers/Page/rain.wasm.s) reads like the one above:

```asm
        loop
            local.get 3
            local.get 1
            CALL write_letter
            local.get 2
            SLEEP
```

Behind them is [`fibers.js`](https://github.com/AsmFoundation/AsmSdk/blob/main/docs/examples/media/fibers/fibers.js), which lets the routines take turns in the
same order as the package does. It needs Chrome or Edge 137, Firefox 153 or Safari 27. An older browser shows the
film.

## What to know before using it

- 4,096 fibers can be alive at once. `SPAWN` answers -1 when there is no room.
- A stack is 4 KB. Call the C library from the function you give to `fibers_run`, which runs on the
  program's own stack between two ticks.
- `SLEEP` keeps `rbx`, `rbp`, `rsi`, `rdi` and `r12` to `r15`. Everything else is lost, as after a call.
- The package is x64 only: Windows, Linux and macOS.

## How it is checked

By [`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs):

- **The package:** the exact list of its files.
- **Rain:** `rain 300` prints what the 300th tick looks like and ends. That picture has to be the same on
  Windows, Linux and macOS, to the last character.
- **Under load:** another program fills all 4,096 places, starts 1,365 more fibers in the stacks of
  finished ones, and lets each sleep two calls deep with a value of its own in every register. Not one
  may come back changed.
- **In this page:** after 300 ticks in a browser, the rain has to be the picture that `rain 300` prints, again to the
  last character ([`ExampleGalleryTests.Pages`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.Pages.cs)).
