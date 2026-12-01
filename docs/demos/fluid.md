# Fluid you stir

Jos Stam's stable fluids on a grid of 480 by 270 cells, drawn at 960 by 540, or at your screen's
own size in full screen. You stir it, pour dye
into it, choose how thick it is, and put a fan in it that you move, turn and power. Each
WebAssembly instruction of the stencil passes updates four cells.

<div class="wasm-demo" data-module="fluid.wasm" data-unit="cell updates" data-wheel>
  <canvas width="960" height="540" aria-label="A fluid carrying coloured dye, which you stir with the pointer"></canvas>
  <div class="wasm-demo-bar">
    <span class="wasm-demo-numbers">Starting the module...</span>
    <span class="wasm-demo-controls">
      <label class="wasm-demo-choice">Viscosity
        <select data-command>
          <option value="30" selected>Water</option>
          <option value="31">Syrup</option>
          <option value="32">Honey</option>
        </select>
      </label>
      <label class="wasm-demo-choice">Curl
        <select data-command>
          <option value="10">None</option>
          <option value="11" selected>Swirly</option>
          <option value="12">Wild</option>
        </select>
      </label>
      <label class="wasm-demo-choice">Colours
        <select data-command>
          <option value="20" selected>Rainbow</option>
          <option value="21">Two inks</option>
          <option value="22">Fire and ice</option>
        </select>
      </label>
      <button type="button" data-command="40">Fan</button>
      <button type="button" data-command="41" aria-label="Fan weaker">Fan &minus;</button>
      <button type="button" data-command="42" aria-label="Fan stronger">Fan +</button>
      <button type="button" data-command="1">Clear</button>
      <button type="button" data-command="3">Pause</button>
    </span>
    <div class="wasm-demo-gestures">
      <span class="wasm-demo-gestures-title">Mouse</span>
      <span class="wasm-demo-gesture" data-mouse="left" data-drag data-hint="Hold left click and drag to push the fluid and pour dye"><b>Left-drag</b> push the fluid, pour dye</span>
      <span class="wasm-demo-gesture" data-mouse="right" data-drag data-hint="Hold right click and drag to pour the other colour"><b>Right-drag</b> pour the other colour</span>
      <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll to change the brush size"><b>Scroll</b> brush size</span>
      <span class="wasm-demo-gesture" data-mouse="left" data-drag data-hint="Press Fan to put a fan in, then drag it to move it or its knob to turn it"><b>Left-drag the fan</b> move it, or turn it by its knob</span>
      <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll on the fan to change its power"><b>Scroll on the fan</b> its power</span>
    </div>
  </div>
  <p class="wasm-demo-help">Left alone for two seconds, the fluid stirs itself with bursts of dye. Honey smooths the flow into slow spirals, and wild curl feeds the small eddies.</p>
</div>
<script type="module" src="demo.js"></script>

## The kernel

Every frame follows Stam's method:

- **The stroke:** the pointer's stroke pulls the velocity under the brush toward its own and pours
  dye. The brush starts 7 cells across, and the wheel sizes it from 4 to 48.
- **The fan,** when you put it out: every frame its jet pulls the fluid in front of it toward the
  way it faces, at 0.75 cells a frame for each of its 9 steps of power, and the projection draws
  fluid in round it. The module draws the fan too: four curved blades turning with its power (each
  pixel's offset turned by an angle that grows with its distance, then two pairs of wedges), a
  hub, a housing, and the knob that turns it.
- **Viscosity,** when chosen: the velocity diffuses implicitly, by Jacobi sweeps that stay stable
  however thick the fluid is.
- **Vorticity confinement:** the curl of each cell, and a push round each swirl's centre. It feeds
  back the eddies that a coarse grid smears out.
- **The projection** makes the flow incompressible: the divergence, then 30 Jacobi sweeps of the
  pressure, whose gradient is taken from the velocity.
- **Advection:** every cell is traced back along its velocity, and the velocity and the dye are
  sampled where the trace lands. This semi-Lagrangian step is stable at any speed.

The stencil passes (the curl, the divergence, the sweeps and the gradient) update four cells per
`f32x4` instruction. Advection traces four cells at once too, then gathers each cell's samples:
u and v together with two 64-bit loads per row of the sample, and the dye's red, green and blue as
one `f32x4`. The module draws the frame at twice the grid, with even pixels on cells and odd ones
halfway between two. In full screen it draws at your screen's own size instead: each pixel is the
grid at its own point, its two rows blended first and then its two columns, from a table of every
column's cell made once a size. On either theme, dye whose strongest channel passes 255 is scaled
back to it, so heavy dye keeps its hue instead of turning white.

This is one pressure sweep for four cells:

```asm
            local.get 2
            local.get 1
            i32.add
            local.get 2
            local.get 0
            i32.add
            local.tee 5
            v128.load 1932      // left
            local.get 5
            v128.load 1940      // right
            f32x4.add
            local.get 5
            v128.load 0         // above
            local.get 5
            v128.load 3872      // below
            f32x4.add
            f32x4.add
            local.get 2
            v128.load 3161600   // div
            f32x4.sub
            SPLAT 0.25
            f32x4.mul
            v128.store 0
```

The whole kernel, with the strokes, the fan, the drawing, the mouse, the wheel and the controls,
is [`fluid.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/WasmDemos/Fluid/fluid.wasm.s).
Measured under Node on one core of an i9-13900K and counted in cycles, a frame takes about 16
million, fan or not: 6.4 ms at 2.5 GHz. Advection is about a third of them, the 30 pressure sweeps
a quarter (about 130,000 cycles a sweep, nearly one cell update a cycle), and the drawing about a
quarter, most of it finding each cell's strongest channel and scaling it. The figures under the
demo are your browser's.

## Build one yourself

```sh
dotnet new asmwasm -n Kernel      # a WebAssembly library in LLVM's WebAssembly assembly
dotnet build Kernel               # Kernel/bin/Debug/freestanding/browser-wasm/Kernel.wasm
node Kernel/run.mjs               # calls it from Node; a page loads it the same way
```

The [WebAssembly guide](../guide/webassembly.md) covers the language, the `FUNCTION` macros and the
traps. One trap this kernel met: a load's offset cannot be negative, so the row above a cell, 1,936
bytes back, cannot be an offset from the cell's own address. The loops keep one pointer per cell,
the label plus the cell's offset, and reach every field at a constant offset from it (u at
+2,048, v at +528,640). The fields start 2,048 bytes after their label, so even the row above is a
positive offset.
