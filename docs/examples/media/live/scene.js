// scene.js - the picture at the top of the page about Live, and the editor under it. Every change of the lines makes a
// new module, and the picture goes on with it: the balls and the clock are here and in the memory, not in the module.
import { animate, begin, calm, giveUp } from "../live.js";
import { assemble, LineError, patch } from "./assembler.js";

/** What the buttons put into the editor. The first is what the module was built with. */
const LOOKS = {
  soft: `local.get 0
local.get 0
f32x4.mul              // soft balls that melt together`,
  rings: `f32.const 2            // rings: two in each unit of distance
f32x4.splat
local.get 0
f32x4.sqrt
f32x4.div              // one over the root of the sum: a distance
local.get 1
f32x4.sub              // and all of them travel with the clock
local.tee 2
local.get 2
f32x4.nearest
f32x4.sub              // how far it is to the next ring
local.tee 2
local.get 2
f32x4.mul
local.set 2
f32.const 0.0315
f32x4.splat
local.get 2
f32.const 9
f32x4.splat
f32x4.mul
f32.const 0.0035
f32x4.splat
f32x4.add
f32x4.div`,
  skin: `local.get 0
f32.const 0.9          // one glowing skin around them all
f32x4.splat
f32x4.sub
local.tee 2
local.get 2
f32x4.mul
local.set 2
f32.const 0.0315
f32x4.splat
local.get 2
f32.const 0.0035
f32x4.splat
f32x4.add
f32x4.div`,
};
const WIDTH = 960, HEIGHT = 540;
/** Where the page keeps the state and the pixels, behind what the module has for itself: nothing. */
const STATE = 65536, PIXELS = 131072;

/**
 * Starts the picture and its editor.
 * @param {HTMLElement} figure The figure.
 */
async function scene(figure) {
  const canvas = figure.querySelector("canvas"), editor = figure.querySelector("textarea"), numbers = figure.querySelector(".ex-numbers");
  const buttons = [...figure.querySelectorAll("button[data-look]")], pen = canvas.getContext("2d");
  const built = new Uint8Array(await (await fetch(new URL("scene.wasm", import.meta.url))).arrayBuffer());
  const memory = new WebAssembly.Memory({ initial: Math.ceil((PIXELS + WIDTH * HEIGHT * 4) / 65536) });
  const picture = new ImageData(new Uint8ClampedArray(memory.buffer, PIXELS, WIDTH * HEIGHT * 4), WIDTH, HEIGHT);
  const state = new Float32Array(memory.buffer, STATE, 12), speed = [0.11, 0.07, -0.09, 0.10, 0.08, -0.12, -0.12, -0.06, 0.05, 0.09];
  state.set([0, HEIGHT / WIDTH, 0.30, 0.20, 0.70, 0.35, 0.45, 0.40, 0.60, 0.15, 0.20, 0.42]);
  let draw, version = 0, pointer;

  /** Makes a module of the lines in the editor. When they do not work, the picture goes on with the last ones that did. */
  const swap = () => {
    const begun = performance.now();
    try {
      const module = new WebAssembly.Module(patch(built, "scene_look", assemble(editor.value)));
      draw = new WebAssembly.Instance(module, { env: { memory } }).exports.scene_frame;
      numbers.textContent = `version ${++version}, ready ${(performance.now() - begun).toFixed(1)} ms after the change`;
      numbers.classList.remove("ex-wrong");
    } catch (error) {
      if (!(error instanceof LineError || error instanceof WebAssembly.CompileError)) throw error;
      numbers.textContent = error.message;
      numbers.classList.add("ex-wrong");
    }
    for (const button of buttons) button.ariaPressed = String(LOOKS[button.dataset.look] === editor.value);
  };

  /** Lets the module draw one picture into the memory, and shows it. */
  const paint = () => {
    draw(PIXELS, WIDTH, HEIGHT, STATE);
    pen.putImageData(picture, 0, 0);
  };

  editor.value = LOOKS.soft;
  swap();
  paint();
  begin(figure);
  editor.addEventListener("input", swap);
  for (const button of buttons) {
    button.onclick = () => {
      editor.value = LOOKS[button.dataset.look];
      swap();
    };
  }
  canvas.addEventListener("pointermove", (event) => {
    const box = canvas.getBoundingClientRect();
    pointer = [(event.clientX - box.left) / box.width, (event.clientY - box.top) / box.width];
  });
  canvas.addEventListener("pointerleave", () => { pointer = undefined; });

  animate(figure, (seconds) => {
    if (!calm) {
      state[0] += seconds;
      for (let i = 0; i < speed.length; i++) {          // the balls turn back at the picture's edges
        const edge = i % 2 ? state[1] : 1;
        state[2 + i] += speed[i] * seconds;
        if (state[2 + i] < 0.05 || state[2 + i] > edge - 0.05) speed[i] = Math.abs(speed[i]) * Math.sign(edge / 2 - state[2 + i]);
      }
    }
    if (pointer) for (const axis of [0, 1]) state[2 + axis] += (pointer[axis] - state[2 + axis]) * Math.min(1, 9 * seconds);
    paint();
  });
}

for (const figure of document.querySelectorAll(".ex-scene")) scene(figure).catch((error) => giveUp(figure, error));
