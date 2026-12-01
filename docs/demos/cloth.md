# Cloth you can tear

A sheet of 128 by 80 points in the wind, held together by 20,352 springs that tear when stretched
to three times their length. Each WebAssembly instruction solves four springs.

<div class="wasm-demo" data-module="cloth.wasm" data-unit="constraints" data-wheel>
  <canvas width="960" height="540" aria-label="A cloth hanging in the wind, which you can pull and cut"></canvas>
  <div class="wasm-demo-bar">
    <span class="wasm-demo-numbers">Starting the module...</span>
    <span class="wasm-demo-controls">
      <label class="wasm-demo-choice">Wind
        <select data-command>
          <option value="10">None</option>
          <option value="11" selected>Breeze</option>
          <option value="12">Storm</option>
        </select>
      </label>
      <label class="wasm-demo-choice">Gravity
        <select data-command>
          <option value="30">Moon</option>
          <option value="31" selected>Earth</option>
          <option value="32">Heavy</option>
        </select>
      </label>
      <button type="button" data-command="20">Hang a new one</button>
      <button type="button" data-command="21">Drop on a ball</button>
      <button type="button" data-command="3">Pause</button>
    </span>
    <div class="wasm-demo-gestures">
      <span class="wasm-demo-gestures-title">Mouse</span>
      <span class="wasm-demo-gesture" data-mouse="right" data-drag data-hint="Hold right click to tear the cloth"><b>Right-drag</b> tear the cloth</span>
      <span class="wasm-demo-gesture" data-mouse="left" data-drag data-hint="Hold left click to pinch the cloth"><b>Left-drag</b> pinch and pull the cloth</span>
      <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll to come nearer or go farther"><b>Scroll</b> nearer or farther</span>
    </div>
  </div>
  <p class="wasm-demo-help">A cut stays cut, and a hard pull tears the cloth by itself. Dropped on the ball, the cloth drapes over it and settles on the floor around it.</p>
</div>
<script type="module" src="demo.js"></script>

## The kernel

Each frame is eight substeps. A Verlet step moves every point by its velocity (where it is minus
where it was), plus gravity and a wind that varies along the rows and across the columns, so the
sheet billows instead of tilting. Three passes over the springs follow. Each pass pulls every pair
of neighbours toward its rest distance, shared by the two points' inverse masses. A pinned point
has an inverse mass of 0 and stays put.

The springs are solved in four sets whose members share no point: horizontal springs from even
columns, from odd columns, vertical springs from even rows, from odd rows. So a whole set can be
solved at once, four springs per instruction. A horizontal spring's two points sit side by side in
memory, so `i8x16.shuffle` splits them into lanes and weaves them back after. A torn spring keeps
its lane with a factor of 0, so no lane branches. On the ball, every point that falls inside it is
pushed out to the surface, and every point below the floor is set on it, four points at a time
through lane masks.

The module draws the cloth itself: perspective, a z-buffer and Gouraud shading from each point's
normal, with the front teal and the back amber. Each cell whose four springs still hold is two
triangles.

This is the start of `SOLVE4`, the macro that solves four springs (its arguments name the locals
that hold the two points' coordinates, their inverse masses, and whether the spring holds):

```asm
    local.get \bx
    local.get \ax
    f32x4.sub
    local.set \dx
    local.get \by
    local.get \ay
    f32x4.sub
    local.set \dy
    local.get \bz
    local.get \az
    f32x4.sub
    local.set \dz
    local.get \dx
    local.get \dx
    f32x4.mul
    local.get \dy
    local.get \dy
    f32x4.mul
    f32x4.add
    local.get \dz
    local.get \dz
    f32x4.mul
    f32x4.add
    f32x4.sqrt
    local.set \len
    local.get \al
    local.get \len
    SPLAT 0x1.83060cp-5          // 3 rest: the tearing length
    f32x4.le
    v128.and
    local.set \al
    local.get \al
    local.get \len
    SPLAT 0x1.020408p-6          // rest: 2 / 127
    f32x4.sub
    local.get \len
    SPLAT 0x1.12e0bep-30         // 1e-9: no 0 / 0 where two points meet
    f32x4.add
    f32x4.div
    f32x4.mul
    local.set \k
```

The whole kernel, with the rasterizer, the mouse, the wheel and the controls, is
[`cloth.wasm.s`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/WasmDemos/Cloth/cloth.wasm.s).
Measured under Node on one core of an i9-13900K and counted in cycles, a frame takes about 15 to 18
million: 6 to 7 ms at 2.5 GHz. The physics (eight substeps, 24 passes over the 20,352 springs and
the collisions) is about 4 million of them, and the rasterizer most of the rest. The figures under
the demo are your browser's.

## Build one yourself

```sh
dotnet new asmwasm -n Kernel      # a WebAssembly library in LLVM's WebAssembly assembly
dotnet build Kernel               # Kernel/bin/Debug/freestanding/browser-wasm/Kernel.wasm
node Kernel/run.mjs               # calls it from Node; a page loads it the same way
```

The [WebAssembly guide](../guide/webassembly.md) covers the language, the `FUNCTION` macros and the
traps. One trap this kernel met: `v128.bitselect(a, b, mask)` keeps `a` where the mask is set and
`b` elsewhere. x86's `blendvps` takes its second operand where the mask is set, so the operands
are the other way round.
