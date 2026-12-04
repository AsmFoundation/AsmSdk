# Particle swarm

Half a million particles pulled towards your pointer, four per WebAssembly instruction, or
120,000 or 240,000 if you choose, and the wheel sets how hard they are pulled. Each one adds to a
fading density image, which the module colours into the frame.

<div class="wasm-demo" data-module="swarm.wasm" data-unit="particles" data-wheel>
  <canvas width="960" height="540" aria-label="A particle swarm following the pointer"></canvas>
  <div class="wasm-demo-bar">
    <span class="wasm-demo-numbers">Starting the module...</span>
    <span class="wasm-demo-controls">
      <label class="wasm-demo-choice">Particles
        <select data-command>
          <option value="120000">120,000</option>
          <option value="240000">240,000</option>
          <option value="500000" selected>500,000</option>
        </select>
      </label>
      <button type="button" data-command="1">Scatter</button>
      <button type="button" data-command="3">Pause</button>
    </span>
    <div class="wasm-demo-gestures">
      <span class="wasm-demo-gestures-title">Mouse</span>
      <span class="wasm-demo-gesture" data-mouse="move" data-hint="Move the mouse and the swarm follows"><b>Move</b> the swarm follows</span>
      <span class="wasm-demo-gesture" data-mouse="left" data-hint="Hold left click to push the swarm away"><b>Hold left click</b> push it away</span>
      <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll to pull the swarm harder or softer"><b>Scroll</b> pull harder or softer</span>
    </div>
  </div>
  <p class="wasm-demo-help">Without a pointer, the swarm follows a slow figure of eight. A larger count keeps the swarm and scatters the newcomers around it; a smaller one drops particles at once.</p>
</div>
<script type="module" src="demo.js"></script>

## The kernel

The particles are four arrays (x, y and the two velocities), so one `v128.load` brings the same
field of four particles and every step of the physics is one `f32x4` instruction for four of
them:

    d = attractor - p;   f = k / (|d|² + 900);   v = (v + d f) × 0.993;   p = p + v

A particle that leaves the frame turns back through lane masks, not branches. The density fades by
0.78 a frame, four pixels per `f32x4.mul`, before the step; each group of four particles then adds
its shares to its four pixels right after it moves, the pixels' offsets worked out in one `i32x4`,
so no position is read twice. Each pixel's density, capped at 255, picks its colour from a
256-entry table that runs from the background through the theme's inks, four pixels a loop. The figure of eight
needs sine and cosine, which the module computes itself, by range reduction and a polynomial.

The arrays have room for 500,000 particles, and the Particles choice sets how many the loops step.
Each particle adds 18 × √(120,000 / count) to its pixel: 18 at 120,000, 12.7 at 240,000 and 8.8 at
500,000. A larger swarm draws denser, and its core still does not turn into solid ink.

The pull `k` is the wheel's: 60 at the start, 1.15 times harder for each notch up and as much
softer for each notch down, from 15 to 240. The main button pushes at −1.5 `k`.

This is the start of the step for four particles:

```asm
            local.get 3
            local.get 0
            v128.load 0
            local.tee 13
            f32x4.sub
            local.set 17            // dx
            local.get 4
            local.get 0
            v128.load 2000000
            local.tee 14
            f32x4.sub
            local.set 18            // dy
            local.get 5
            local.get 17
            local.get 17
            f32x4.mul
            local.get 18
            local.get 18
            f32x4.mul
            f32x4.add
            local.get 7
            f32x4.add
            f32x4.div
            local.set 19            // f = k / (dx^2 + dy^2 + 900)
```

The whole kernel, with the drawing, the mouse, the wheel and the controls, is
[`swarm.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/WasmDemos/Swarm/swarm.wasm.s).
Measured under Node on one core of an i9-13900K and counted in cycles, a particle costs about 17
(its step and its share of the density), and colouring the frame about 1.5 million whatever the
count. A frame takes about 3.7 million cycles at 120,000 particles and 10 million at 500,000: at
2.5 GHz, 1.5 and 4.1 ms, well inside 60 frames a second. The figures under the demo are your
browser's.

## Build one yourself

```sh
dotnet new asmwasm -n Kernel      # a WebAssembly library in LLVM's WebAssembly assembly
dotnet build Kernel               # Kernel/bin/Debug/freestanding/browser-wasm/Kernel.wasm
node Kernel/run.mjs               # calls it from Node; a page loads it the same way
```

The [WebAssembly guide](../guide/webassembly.md) covers the language, the `FUNCTION` macros and the
traps.
