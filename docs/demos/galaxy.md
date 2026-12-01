# Galaxy collision

Two spiral galaxies meet, and every body pulls on every other: 3,072 stars and the two cores make
9.5 million pairs of gravity a frame. Each WebAssembly instruction takes one body against four.

<div class="wasm-demo" data-module="galaxy.wasm" data-unit="pairs" data-wheel>
  <canvas width="960" height="540" aria-label="Two spiral galaxies colliding, every star pulling on every other"></canvas>
  <div class="wasm-demo-bar">
    <span class="wasm-demo-numbers">Starting the module...</span>
    <span class="wasm-demo-controls">
      <label class="wasm-demo-choice">Stars
        <select data-command>
          <option value="1024">1,024</option>
          <option value="2048">2,048</option>
          <option value="3072" selected>3,072</option>
          <option value="4096">4,096</option>
        </select>
      </label>
      <label class="wasm-demo-choice">Encounter
        <select data-command>
          <option value="5" selected>Merger</option>
          <option value="6">Flyby</option>
          <option value="7">Head-on</option>
        </select>
      </label>
      <button type="button" data-command="1">Again</button>
      <button type="button" data-command="3">Pause</button>
    </span>
    <div class="wasm-demo-gestures">
      <span class="wasm-demo-gestures-title">Mouse</span>
      <span class="wasm-demo-gesture" data-mouse="left" data-drag data-hint="Hold left click and drag to turn the view"><b>Left-drag</b> turn the view</span>
      <span class="wasm-demo-gesture" data-mouse="right" data-hint="Right click to drop a black hole"><b>Right click</b> drop a black hole</span>
      <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll to zoom in and out"><b>Scroll</b> zoom in and out</span>
    </div>
  </div>
  <p class="wasm-demo-help">The view turns slowly until you drag it. A black hole lands where you click, on the plane through the middle facing you; there can be six, and a seventh moves the oldest.</p>
</div>
<script type="module" src="demo.js"></script>

## The kernel

Each galaxy is a heavy core with a disk of stars on circular orbits, the second disk tilted
against the first. Gravity is summed over all pairs, softened so that close passes stay finite:

    a_i = Σ_j m_j (p_j − p_i) / (|p_j − p_i|² + 0.0025)^(3/2)

The loop splats one body's x, y and z into `f32x4`s and takes four other bodies per iteration.
Three differences, one `f32x4.sqrt` and one `f32x4.div` give four pairs' factors at once. Four
lanes of sums are added at the end. A body's pull on itself is zero, because its differences are,
so no pair is skipped. Then every body moves by symplectic Euler (`v += a dt`, then `p += v dt`),
which keeps the orbits' energy over thousands of frames.

The stars are drawn as light. Each adds its galaxy's colour to three planes of `f32` (red, green,
blue) that fade by 0.72 a frame, so a moving star leaves a short trail. A table maps each plane's
light to the pixel's channel, saturating softly, over the theme's background. One test skips a
group of four dark pixels.

These are the four pairs of one iteration:

```asm
            local.get 1
            v128.load 0
            local.get 3
            f32x4.sub
            local.tee 9
            local.get 9
            f32x4.mul
            local.get 1
            v128.load 16416
            local.get 4
            f32x4.sub
            local.tee 10
            local.get 10
            f32x4.mul
            f32x4.add
            local.get 1
            v128.load 32832
            local.get 5
            f32x4.sub
            local.tee 11
            local.get 11
            f32x4.mul
            f32x4.add
            local.get 14
            f32x4.add
            local.set 12        // r^2 + eps^2: ((dx^2 + dy^2) + dz^2) + eps^2
            local.get 1
            v128.load 98496     // m_j / (r2 sqrt r2)
            local.get 12
            local.get 12
            f32x4.sqrt
            f32x4.mul
            f32x4.div
            local.set 13
```

The whole kernel, with the setup of the encounters, the drawing, the mouse, the wheel and the
controls, is
[`galaxy.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/WasmDemos/Galaxy/galaxy.wasm.s).
Measured under Node on one core of an i9-13900K and counted in cycles, a frame takes about 12
million at 2,048 stars, 24 million at 3,072 and 38 million at 4,096: at 2.5 GHz, 4.9, 9.5 and 15.4
ms. 3,072 stars is the most that keeps 60 frames a second there. A pair costs a little over 2
cycles: each four pairs take one square root and one division, and both wait for the core's one
divider, so taking two bodies at once does not help (it was tried: the same speed, and slower at
2,048). The figures under the demo are your browser's.

## Build one yourself

```sh
dotnet new asmwasm -n Kernel      # a WebAssembly library in LLVM's WebAssembly assembly
dotnet build Kernel               # Kernel/bin/Debug/freestanding/browser-wasm/Kernel.wasm
node Kernel/run.mjs               # calls it from Node; a page loads it the same way
```

The [WebAssembly guide](../guide/webassembly.md) covers the language, the `FUNCTION` macros and the
traps. One trap this kernel met: `local.tee` stores a value and also leaves it on the stack. When
nothing takes it, llvm-mc reports the leftover only at the end of the function (`type mismatch,
expected [] but got [i32]`), far from the line. `local.set` leaves nothing.
