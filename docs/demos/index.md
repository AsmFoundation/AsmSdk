# Wasm Demos

<div class="wasm-demo-tabs">
  <div class="wasm-demo-tablist" role="tablist" aria-label="Wasm Demos">
    <button type="button" role="tab" id="wasm-tab-swarm" data-name="swarm" aria-controls="wasm-panel-swarm" aria-selected="true">Particle swarm</button>
    <button type="button" role="tab" id="wasm-tab-life" data-name="life" aria-controls="wasm-panel-life" aria-selected="false">Life</button>
    <button type="button" role="tab" id="wasm-tab-ray" data-name="ray" aria-controls="wasm-panel-ray" aria-selected="false">Ray marching</button>
    <button type="button" role="tab" id="wasm-tab-galaxy" data-name="galaxy" aria-controls="wasm-panel-galaxy" aria-selected="false">Galaxy</button>
    <button type="button" role="tab" id="wasm-tab-cloth" data-name="cloth" aria-controls="wasm-panel-cloth" aria-selected="false">Cloth</button>
    <button type="button" role="tab" id="wasm-tab-fluid" data-name="fluid" aria-controls="wasm-panel-fluid" aria-selected="false">Fluid</button>
  </div>
  <div role="tabpanel" id="wasm-panel-swarm" aria-labelledby="wasm-tab-swarm">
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
    <p class="wasm-demo-more"><a href="swarm.md">How the particle swarm works, and how to build one</a></p>
  </div>
  <div role="tabpanel" id="wasm-panel-life" aria-labelledby="wasm-tab-life" hidden>
    <div class="wasm-demo" data-module="life.wasm" data-unit="cells" data-wheel>
      <canvas width="960" height="540" class="wasm-demo-pixels" aria-label="Conway's Life on an 8192 by 8192 board, running"></canvas>
      <div class="wasm-demo-bar">
        <span class="wasm-demo-numbers">Starting the module...</span>
        <span class="wasm-demo-controls">
          <button type="button" data-command="1">New board</button>
          <button type="button" data-command="2">Clear</button>
          <button type="button" data-command="3">Pause</button>
        </span>
        <div class="wasm-demo-gestures">
          <span class="wasm-demo-gestures-title">Mouse</span>
          <span class="wasm-demo-gesture" data-mouse="left" data-drag data-hint="Hold left click and drag to move around"><b>Left-drag</b> move around</span>
          <span class="wasm-demo-gesture" data-mouse="right" data-drag data-hint="Hold right click and drag to draw cells"><b>Right-drag</b> draw cells</span>
          <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll to zoom in and out"><b>Scroll</b> zoom in and out</span>
        </div>
      </div>
      <p class="wasm-demo-help">The zoom runs from 8 pixels per cell out to 8 cells per pixel; zoomed out, each pixel is shaded by its share of live cells. Draw on a cleared board to watch your own patterns grow.</p>
    </div>
    <p class="wasm-demo-more"><a href="life.md">How Life on 67 million cells works</a></p>
  </div>
  <div role="tabpanel" id="wasm-panel-ray" aria-labelledby="wasm-tab-ray" hidden>
    <div class="wasm-demo" data-module="ray.wasm" data-unit="rays" data-wheel data-idle="The picture is complete.">
      <canvas width="960" height="540" aria-label="Three spheres on a checkered floor, ray-marched"></canvas>
      <div class="wasm-demo-bar">
        <span class="wasm-demo-numbers">Starting the module...</span>
        <span class="wasm-demo-controls">
          <button type="button" data-command="1">First view</button>
        </span>
        <div class="wasm-demo-gestures">
          <span class="wasm-demo-gestures-title">Mouse</span>
          <span class="wasm-demo-gesture" data-mouse="left" data-drag data-hint="Hold left click and drag to turn the camera"><b>Left-drag</b> turn the camera</span>
          <span class="wasm-demo-gesture" data-mouse="wheel" data-hint="Scroll to come nearer or go farther"><b>Scroll</b> nearer or farther</span>
        </div>
      </div>
      <p class="wasm-demo-help">Each change starts the picture over, from blocks of 8 by 8 pixels, then 4, 2 and 1.</p>
    </div>
    <p class="wasm-demo-more"><a href="ray.md">How the ray-marched scene works</a></p>
  </div>
  <div role="tabpanel" id="wasm-panel-galaxy" aria-labelledby="wasm-tab-galaxy" hidden>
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
    <p class="wasm-demo-more"><a href="galaxy.md">How the galaxy collision works</a></p>
  </div>
  <div role="tabpanel" id="wasm-panel-cloth" aria-labelledby="wasm-tab-cloth" hidden>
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
    <p class="wasm-demo-more"><a href="cloth.md">How the cloth works</a></p>
  </div>
  <div role="tabpanel" id="wasm-panel-fluid" aria-labelledby="wasm-tab-fluid" hidden>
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
    <p class="wasm-demo-more"><a href="fluid.md">How the fluid works</a></p>
  </div>
</div>
<script type="module" src="demo.js"></script>

Six programs written by hand in WebAssembly's assembly language and built with AsmSdk, running
in this page. They use one core and no GPU, and you install nothing.

AsmSdk built these modules from
[`samples/WasmDemos`](https://github.com/AsmFoundation/AsmSdk/tree/main/samples/WasmDemos) (see
[WebAssembly](../guide/webassembly.md)).

| Demo | What it does | Module |
|---|---|---|
| [Life, 67 million cells](life.md) | Conway's Life on an 8192 by 8192 board, 128 cells per instruction | `life.wasm`, 3.8 KB |
| [Ray-marched scene](ray.md) | spheres and soft shadows, four rays per instruction, refining as you watch | `ray.wasm`, 5.3 KB |
| [Particle swarm](swarm.md) | half a million particles following your pointer (120,000 to 500,000), pulled as hard as the wheel says, four per instruction | `swarm.wasm`, 3.7 KB |
| [Galaxy collision](galaxy.md) | two spiral galaxies, every star pulling on every other, one body against four per instruction | `galaxy.wasm`, 5.6 KB |
| [Cloth you can tear](cloth.md) | 128 by 80 points held by 20,352 springs, four springs per instruction, drawn by a rasterizer in the module | `cloth.wasm`, 8.3 KB |
| [Fluid you stir](fluid.md) | Stam's stable fluids on 480 by 270 cells with dye you pour and a fan you place, four cells per instruction | `fluid.wasm`, 10.1 KB |

## Only WebAssembly

Each demo is a single `.wasm.s` file. The module steps its simulation, draws every pixel of its
frame, chooses its colours and decides what the pointer does. Sine and cosine are written there as
polynomials, because WebAssembly has no instruction for them. The page's script,
[`demo.js`](https://github.com/AsmFoundation/AsmSdk/blob/main/docs/demos/demo.js), does only what
a browser allows nothing else to do. It starts the module, passes it the pointer, the wheel, the
buttons and the theme, and copies its frame to the canvas. Round the frame it adds the page's own
parts: a drawing of the mouse controls over the frame until you first use the demo, the Full screen
buttons, and the tabs above. In full screen the module draws at your screen's own resolution (as
many device pixels as the frame covers, up to 3840 by 2160), not the page's frame scaled up. A demo
starts the first time it is shown, and stops stepping while its tab is hidden.

All six modules share one interface, so the same script starts any of them:

| Export | What it does |
|---|---|
| `demo_init(width, height)` | sets the demo up and returns the address of its RGBA frame in the module's memory |
| `demo_resize(width, height)` | the same demo at another size, its simulation kept: full screen at your screen's own resolution, or back to the page's; returns the frame's new address (the memory grows when a size needs more) |
| `demo_state()` | the address of the module's state, which the checks read |
| `demo_theme(dark)` | chooses the light or dark colours (this site follows your system, or its theme switch) |
| `demo_pointer(x, y, buttons)`, `demo_wheel(x, y, delta)` | the pointer and the wheel, in frame pixels |
| `demo_command(command)` | the buttons and choices under the demo: a button's number, or a choice's value (the swarm's particle count and the galaxy's stars are the count itself); the mouse and the wheel come in through `demo_pointer` and `demo_wheel` |
| `demo_frame()` | one step and one drawn frame; returns the work done, for the figures |

The figures under each demo come from your browser. The script times `demo_frame` alone, on the
page's single thread, which is one core; in full screen they also give the size the frame was drawn
at. More pixels cost more: on one core at 2.5 GHz, every demo still draws a 1920 by 1080 frame in
under 16.7 ms, 60 frames a second (the cloth in about 14 ms). At 3840 by 2160 the swarm takes about
20 ms, the fluid 19, the galaxy and Life 26 to 27 and the cloth 48, and the ray-marched picture
completes in about 2.4 seconds.

## How they are checked

[`check.mjs`](https://github.com/AsmFoundation/AsmSdk/blob/main/samples/WasmDemos/check.mjs) runs
each module under Node and compares it with a reference written in JavaScript:

- **Life:** three generations of the whole board match Conway's rule cell by cell, including the
  edges that wrap around. A glider crosses the corner of the board, and drawing, panning and zoom
  are checked too.
- **Particle swarm:** one step of all 120,000 particles is compared, in single precision and in
  the module's order of operations. The two agree bit for bit, and again at 240,000 and 500,000
  particles, where the check also confirms that the swarm stays, the newcomers start on the ring
  and each frame adds the density the count calls for, and at the pulls the wheel sets, pulled and
  pushed.
- **Ray-marched scene:** the finished picture is compared, pixel by pixel, with a reference
  renderer that repeats every operation in single precision. They agree bit for bit, after a
  camera turn, a zoom, and in both themes as well.
- **Galaxy collision:** one step of all 2,056 bodies matches a single-precision reference bit for
  bit, and so does the first frame's drawing, pixel by pixel. The checks also cover the two disks
  each encounter sets up, the star counts, the view's drag and zoom, and the black holes.
- **Cloth you can tear:** a frame of the hanging sheet and a frame on the ball match the reference
  bit for bit, every coordinate and every spring. Pulling, cutting, tearing by itself, the wind,
  gravity and the drawing are checked too.
- **Fluid you stir:** frames match the reference bit for bit in every field, the dye and the
  drawing: a burst, strokes with either button, each viscosity, no curl and wild curl, each set of
  colours, and the fan blowing, on the light theme and the dark. The fan's knob, its moves and its
  power, the brush, pause, clear and the fluid stirring itself are checked too.
- **Full screen:** each module is also checked after `demo_resize(1920, 1080)`, against the same
  references at that size: the ray-marched picture, Life's view of its board, the swarm's physics
  (still the page's) and its density, the galaxy's frame, the cloth's projection and drawing, and
  the fluid's interpolated drawing with its fan, every pixel. The swarm and the fluid are checked
  at 2560 by 1440 as well, where the scale is not a whole number, and every module comes back to
  the page's frame unchanged.

AsmSdk's tests run the checks on every build. They also check that the modules this site serves
are the same, byte for byte, as a fresh build of the samples.
