# Gears: SIMD, threads and the GPU in a web page

One web page moves the same stars in four gears. First gear computes one pull at a time. Second gear
uses SIMD, third gear every core of the processor, and fourth gear the graphics chip. The page shows
what each of them takes. This guide shows how to build each of them into a module of your own.

[![Two galaxies of stars run into each other. Under them are four gears, each with the milliseconds that it needs for a picture](https://asmfoundation.github.io/AsmSdk/examples/media/gears.jpg)](https://asmfoundation.github.io/AsmSdk/examples/gears.html)<br>
Click the picture to run it on AsmSdk's site.

To have it on your own computer, start it in the repository's `samples` folder
([how to get it](https://asmfoundation.github.io/AsmSdk/examples/index.html#running-them)):

```sh
dotnet run --project Gears/Web
```

Then open `http://localhost:5210`.

The arithmetic is hand-written WebAssembly, one file that AsmSdk builds into a module of 2.7 KB. SIMD
is all in that file. Threads and the graphics chip also need some JavaScript in the page. The SDK does
not write it for you. Here it is three short files that you can copy. The language itself, and how a
project for the browser begins, are in the
[WebAssembly guide](https://asmfoundation.github.io/AsmSdk/guide/webassembly.html).

| File | What it does |
|---|---|
| [`Gravity/gravity.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Gravity/gravity.wasm.s) | computes the pulls one at a time, with SIMD and with many threads; moves and draws the stars |
| [`Gravity/Gravity.asmproj`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Gravity/Gravity.asmproj) | builds it, with a memory that threads can share |
| [`Relaxed/Relaxed.asmproj`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Relaxed/Relaxed.asmproj) | builds it once more, with relaxed SIMD |
| [`Web/wwwroot/gears.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Web/wwwroot/gears.mjs) | loads the module, starts the threads and draws |
| [`Web/wwwroot/helper.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Web/wwwroot/helper.mjs) | is one thread |
| [`Web/wwwroot/gpu.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Web/wwwroot/gpu.mjs) | is the way to the graphics chip and back |
| [`Web/Program.cs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/Web/Program.cs) | is the server, with the two headers that threads need |

## Which one do you need?

Milliseconds for one picture. With 16,384 stars, a picture is 268 million pulls.

| Stars | One at a time | SIMD | 8 threads | 32 threads | GeForce RTX 4060 Ti | UHD Graphics 770 |
|---:|---:|---:|---:|---:|---:|---:|
| 4,096 | 51 | 6.9 | 1.6 | 0.9 | 4.5 | 5.5 |
| 8,192 | 206 | 28 | 5.5 | 3.0 | 4.7 | 12 |
| 16,384 | 833 | 127 | 19 | 11 | 5.4 | 31 |
| 32,768 | 3,368 | 473 | 86 | 44 | 11 | 111 |

The first two columns are one core. SIMD is relaxed SIMD here, and so it is in the threads. Measured on
25 December 2026 in Chrome 159 on Windows 11, on an Intel Core i9-13900K with 32 threads. The UHD 770 is
the graphics chip inside that processor. Other programs used about half of the processor and of the
GeForce at the time. Press 1 to 4 on the page to see your own computer's numbers.

- **Start with SIMD.** It is about 7 times as fast here, every current browser has it, and it asks nothing
  of your server. Four numbers at a time alone would be about 4 times. Relaxed SIMD adds to that, and
  Chrome 159 is slow with single floats: Node 22 needs a third less time for the first column.
- **Add threads** when SIMD still takes more than a millisecond, and the work can be cut into pieces.
  Waking eight threads takes about 0.1 ms, so very short work gains nothing. Your server has to send
  two headers.
- **Add the graphics chip** when there is a lot of arithmetic for every number that you send. The way
  there and back takes 3 to 4 ms, even with no work at all. Here it pays, because each star takes part in
  thousands of pulls. To square a million numbers and add one to each took 0.2 ms with SIMD, and 6 to
  8 ms on these two chips.
- **Keep the lower gears.** Some browsers have no WebGPU, and some servers cannot send the headers. This
  page looks at what is there and closes the gears that are missing.

Whatever you choose, call the module in pieces, as `gears.mjs` does with 256 stars at a time. Chrome
compiles a function quickly first and well a moment later, and the better code begins with the next
call. A single long call never gets it, and took about 1.5 times as long here. Between two pieces the
page can also answer a click.

## SIMD

The SDK turns SIMD on for every WebAssembly source, so there is nothing to set. A `v128` holds four
floats, and one instruction works on all four. In this module the inner loop is a macro, because first
and second gear do the same arithmetic. `\type` is `f32` for one star at a time, and `f32x4` for four:

```asm
        local.get 3
        \load 0x60000           // the mass of one star, or of four
        local.get 13            // the length of the way, squared,
        local.get 13
        \type\().sqrt           // times the length itself
        \type\().mul
        \type\().div
        local.set 14
```

Three things make the four possible:

- **Arrays by kind.** All x lie together, then all y, then all z. So one load gets the x of four stars.
- **Four sums.** Each lane adds up its own quarter of the stars, and the four sums become one at the end.
- **A count that is a multiple of four.** With any other count, the rest needs a loop of its own.

## Relaxed SIMD

`f32x4.relaxed_madd` multiplies and adds in one instruction. Here it saves about a fifth of the time.
"Relaxed" means that a processor may round once or twice, whichever it does faster. So the last digits
can differ from one computer to another. That is fine for a picture. It is wrong for a checksum, or for a
game in which two computers have to compute the same world.

1. Let the assembler take the instruction. In the project:
   `<AsmLlvmMcFlags>-mattr=+atomics,+relaxed-simd</AsmLlvmMcFlags>`. (`+atomics` is for the threads.)
2. Build the source twice, once with it and once without. A browser that does not know one instruction
   refuses the whole module. `Relaxed.asmproj` compiles the same file and defines `RELAXED`, which chooses
   the instruction with `.ifdef RELAXED`.
3. Try the first module in the page, and fall back to the second:

```js
  try {
    const file = fetch("gravity.relaxed.wasm");
    const module = await WebAssembly.compileStreaming(file);
    return { module, relaxed: true };
  } catch {
    const file = fetch("gravity.wasm");
    const module = await WebAssembly.compileStreaming(file);
    return { module, relaxed: false };
  }
```

## Threads

A thread in a browser is a worker, a JavaScript file that runs beside the page. Every worker makes an
instance of the module for itself, and all instances work in one memory. That takes four steps.

### 1. A module whose memory can be shared

In the project, the assembler has to know the instructions that threads use, and the linker has to make
the memory one that comes from outside and may be shared:

```xml
    <AsmLlvmMcFlags>-mattr=+atomics</AsmLlvmMcFlags>
  </PropertyGroup>
  <ItemGroup>
    <LinkerArg Include="--shared-memory" />
    <LinkerArg Include="--import-memory" />
    <LinkerArg Include="--initial-memory=20971520" />
    <LinkerArg Include="--extra-features=atomics,bulk-memory" />
  </ItemGroup>
```

### 2. A memory that the page makes

It has exactly the size that the project says. Memory comes in pages of 64 KiB, so 20 MiB are 320 pages:

```js
  const size = { initial: PAGES, maximum: PAGES, shared: true };
  const memory = new WebAssembly.Memory(size);
  const imports = { env: { memory } };
  const { exports } = await WebAssembly.instantiate(module, imports);
```

### 3. Helpers that sleep until there is work

Starting a worker takes milliseconds. So the page starts all of them once, and each one calls a function
that never returns. This is the whole of `helper.mjs`:

```js
onmessage = async ({ data: { module, memory } }) => {
  const imports = { env: { memory } };
  const { exports } = await WebAssembly.instantiate(module, imports);
  postMessage("ready");
  exports.help();
};
```

Every job has a number, and `help` sleeps until it changes:

```asm
        loop
            ADDRESS job
            local.get 0             // the number of the last job
            i64.const -1            // for as long as it takes
            memory.atomic.wait32 0  // sleeps unless the number has changed
            drop
            ADDRESS job
            i32.atomic.load 0
            local.tee 1
            local.get 0
            i32.eq
            br_if 0                 // the same number still: that call was late, so sleep on
        end_loop
```

`pull_all` writes down the new job, changes the number and wakes everybody with `memory.atomic.notify`.

**Look again after every waking.** A helper that is still awake sees the new number by itself. If `pull_all`'s
thread loses its core just before the `notify`, such a helper has done the job and sleeps again when the call
comes. If it took that call for a new job, it would count itself out twice, and `pull_all` would wait for ever.
While every thread has a core you may never see it. On a busy computer it is a matter of time.

Then all of them, the caller too, take sixteen stars at a time until none are left:

```asm
        ADDRESS job
        i32.const 16
        i32.atomic.rmw.add 64   // in one step, so no star is taken twice
        local.tee 0
        local.get 1
        i32.lt_u
```

The small pieces matter. Equal parts for everybody would be simpler. But then each picture waits for the
slowest core, and other programs are using some of the cores too.

### 4. Two headers from the server

A browser shares memory only in a page that has shut out all other sites. The page asks for that with two
headers, on itself and on every script that becomes a worker. In ASP.NET Core:

```csharp
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    headers["Cross-Origin-Embedder-Policy"] = "require-corp";
```

`crossOriginIsolated` is `true` in the page when both have arrived. They have a price, so give them only
to the pages that need threads:

- Files from other sites, such as pictures, fonts and scripts, load only if those sites allow it with a
  header of their own. Chrome and Firefox also take `credentialless` instead of `require-corp`: then such
  files load without permission, and without your cookies. Safari does not know that value.
- A window of another site, for a login or a payment, can no longer talk to the page that opened it.
- GitHub Pages sends neither header and has no setting for it. On AsmSdk's site,
  [a service worker of a few lines](https://github.com/AsmFoundation/AsmSdk/blob/main/docs/examples/media/gears/headers.js)
  adds them in the browser. It adds a third one too, `Document-Isolation-Policy`. With that, Chrome and
  Edge give threads to a frame inside an ordinary page. They ran in Safari 27.2 there too. Firefox wants
  a page of its own.

### What a thread may not do

- **The page itself may not sleep.** `pull_all` waits for its helpers, so call it in a worker. `gears.mjs`
  is one, and it has the canvas too.
- **Some functions of the browser take no shared memory.** `ImageData` and `TextDecoder` want a copy.
  WebGPU's `writeBuffer` takes the memory as it is.
- **Every instance believes that the stack is its own.** wasm-ld puts one stack into the memory, and all
  instances begin at the same end of it. This module keeps nothing there. If yours uses `__stack_pointer`,
  export a small function that sets it, and give each thread a place of its own before anything else.

## The graphics chip

WebAssembly has no instruction that reaches it. A page can reach it, through WebGPU, and what runs on the
chip is written in WebGPU's own language, WGSL. So fourth gear does not run the module. It replaces one
function of it, and reads and writes the module's arrays as they are:

```wgsl
  @compute @workgroup_size(64)
  fn main(@builtin(global_invocation_id) id: vec3u) {
    let here = place(id.x);
    var sum = vec3f(0);
    for (var other = 0u; other < count; other++) {
      let way = place(other) - here;
      let near = inverseSqrt(dot(way, way) + 0.0025);
      sum += way * (stars[other + 3 * room] * near * near * near);
    }
```

The chip runs this for thousands of stars at once. `pull` in `gpu.mjs` is the way there and back:

```js
      device.queue.writeBuffer(source, 0, memory.buffer, stars, input);
```

```js
      // The chip works now, and this thread is free until it is done.
      await answer.mapAsync(GPUMapMode.READ);
      const pulls = new Uint8Array(answer.getMappedRange());
      new Uint8Array(memory.buffer, stars + input, output).set(pulls);
```

- **The answer comes later.** So the page waits for it, and then calls the module's next function.
- **Everything is copied, both ways.** If your next step can run on the chip as well, leave the numbers
  there. Here the module moves and draws the stars, so they come back for every picture. Of the 5.4 ms with
  16,384 stars, the chip computes for about 3.
- **It has 32-bit floats.** WGSL has no 64-bit ones.
- **It can go away,** after a driver's update for example. `mapAsync` then rejects. Load the page again, or
  open the chip again.

## The integrated graphics chip

It is the same code. Phones and most laptops have only this kind of chip, and there fourth gear uses it
without being asked. On a computer with two chips, a page can say what it would like:

```js
  const wish = { powerPreference: preference };
  const adapter = await navigator.gpu?.requestAdapter(wish);
```

`"low-power"` asks for the one that saves power, which is the integrated one. It is a wish. Chrome on
Windows does not grant it yet, says so in its console, and uses the chip that Windows has chosen for it.
So look at `adapter.info`, as this page does, to see which one you got.

To try the integrated chip on such a computer, start Chrome with `--force_low_power_gpu`. The last column
of the table comes from that. On this computer eight threads were faster in every row. The chip shares the
computer's memory with the processor, but WebGPU copies all the same: the way there and back took as long
as it does to the GeForce. But while the chip computes, the processor is free for something else.

A chip that rests goes to sleep. After half a second without work, this one often took 0.2 to 0.4 seconds
for its next job. In a page that draws all the time, that happens once.

## What works where

The first version that has it:

| | Chrome and Edge | Firefox | Safari |
|---|---|---|---|
| SIMD | 91 | 89 | 16.4 |
| Relaxed SIMD | 114 | 145 | 27.3 (December 2026) |
| Threads, with the two headers | 74 | 79 | 15.2 |
| WebGPU | 113 on Windows and Macs; 121 on Android; 144 on Linux, with some chips | 141 on Windows; 145 on Macs with Apple's chips; not yet on Linux and Android | 26 |

From [webassembly.org](https://webassembly.org/features/), [MDN](https://developer.mozilla.org/en-US/docs/Web/API/WebGPU_API#browser_compatibility)
and the [WebGPU group's list](https://github.com/gpuweb/gpuweb/wiki/Implementation-Status) in December 2026.
We tried this example in Chrome 159 and in Firefox 162 on Windows, and in Safari 27.2 on a Mac. Firefox ran
without a window, and the Mac was a virtual one. Neither offers a graphics chip then, so fourth gear is
untried in both.

Threads and WebGPU also need an address that the browser trusts: `localhost`, or HTTPS.

- **Node** has the first three. Its threads are `node:worker_threads`, and it needs no headers:
  [`check.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/Gears/check.mjs) runs this module
  with four of them.
- **A .NET WebAssembly app** (Blazor) links assembly
  [into its own module](https://asmfoundation.github.io/AsmSdk/guide/webassembly.html#in-a-net-webassembly-app),
  and SIMD works there. Threads do not: .NET's build with threads is an experiment, and off. For threads or the
  graphics chip, load a module of its own beside the app, with JavaScript as here.
- **WASI** has no standard for either yet. Threads and WebGPU are
  [proposals](https://github.com/WebAssembly/WASI/blob/main/docs/Proposals.md).

## When something goes wrong

| You see | What it means |
|---|---|
| `instruction requires: atomics` | The assembler needs `-mattr=+atomics`, and `+relaxed-simd` in the same way. |
| `'atomics' feature must be used in order to use shared memory` | The linker needs `--extra-features=atomics,bulk-memory`, because llvm-mc writes no list of features. |
| `initial memory too small, 19808516 bytes needed` | Your arrays have grown. Raise `--initial-memory`, and the number of pages in the page. |
| `LinkError: … memory import has a larger maximum size 640 than the module's declared maximum 320` | The page and the project do not agree about the memory. |
| `LinkError: … mismatch in shared state of memory` | The page made a memory without `shared: true`. |
| `DataCloneError: … SharedArrayBuffer transfer requires self.crossOriginIsolated` | One of the two headers is missing, or the address is neither `localhost` nor HTTPS. |
| `RuntimeError: Atomics.wait cannot be called in this context` | The page's own thread tried to sleep. Make the call in a worker. |
| `ERR_BLOCKED_BY_RESPONSE.NotSameOriginAfterDefaultedToSameOriginByCoep` | A file of another site, which does not allow it. |
| Nothing at all, and `pull_all` never returns | The helpers wait at another memory. Is `--import-memory` in the project? Or there are fewer helpers than the number that you gave. |
| A change in the assembly does nothing | The browser still has the old module. Send `Cache-Control: no-cache`, as this server does. |

The messages are Chrome's, the assembler's and the linker's.

## How it is checked

- After `dotnet build Gears/Web -c Release`, `node Gears/check.mjs` holds both modules against the same
  formula in double precision, and four threads against one, bit for bit, in 500 jobs of many sizes. It
  also checks a step in time and the picture.
- Each time you change gear, the page computes the pulls in second gear too, and compares.
- AsmSdk's own tests
  ([`ExampleGalleryTests`](https://github.com/AsmFoundation/AsmSdk/blob/main/tests/AsmSdk.Tests/ExampleGalleryTests.cs))
  run both. They open the page in Chrome or Edge without a window, with a graphics chip that the browser
  imitates in software. They also check what the server sends, and that every piece of code in this guide
  is in the example's files.
