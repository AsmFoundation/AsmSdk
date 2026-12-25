// rain.js - the rain on the page about Fibers. Each drop is a WebAssembly function in the middle of its own loop;
// fibers.js lets them take turns. This file only shows what they wrote, and starts more where the pointer goes.
import { begin, calm, giveUp, watch } from "../live.js";
import { Fibers, supported } from "./fibers.js";

const WIDTH = 120, HEIGHT = 34;
/** The terminal's colors for how bright a letter is, from faded away to just written: rain.asm's palette. */
const SHADES = [null, "#005f00", "#005f5f", "#00875f", "#00af5f", "#00d75f", "#00ff87", "#5fff87", "#afffaf", "#ffffff"];

/**
 * Draws every digit in every shade once, so that a picture is only copying.
 * @param {number} wide A letter's width in pixels.
 * @param {number} high And its height.
 * @param {string} family The page's own font for code.
 * @returns {HTMLCanvasElement} One row for each shade, and a column for each digit from 0 to F.
 */
function letters(wide, high, family) {
  const sheet = document.createElement("canvas");
  sheet.width = 16 * wide;
  sheet.height = SHADES.length * high;
  const pen = sheet.getContext("2d");
  pen.font = `600 ${Math.round(high * 0.82)}px ${family}`;
  pen.textAlign = "center";
  pen.textBaseline = "middle";
  SHADES.forEach((shade, row) => {
    if (!shade) return;
    pen.fillStyle = shade;
    for (let digit = 0; digit < 16; digit++) pen.fillText(digit.toString(16).toUpperCase(), (digit + 0.5) * wide, (row + 0.54) * high, wide);
  });
  return sheet;
}

/**
 * Starts the rain in one figure.
 * @param {HTMLElement} figure The figure.
 */
async function rain(figure) {
  if (!supported) throw new Error("no WebAssembly.Suspending");
  const canvas = figure.querySelector("canvas"), numbers = figure.querySelector(".ex-numbers"), pen = canvas.getContext("2d");
  const fibers = new Fibers();
  const { instance: { exports } } = await WebAssembly.instantiateStreaming(fetch(new URL("rain.wasm", import.meta.url)), { fibers: fibers.imports });
  fibers.table = exports.__indirect_function_table;
  const written = new Uint8Array(exports.memory.buffer, exports.rain_letters(), WIDTH * HEIGHT);
  const light = new Uint8Array(exports.memory.buffer, exports.rain_light(), WIDTH * HEIGHT);
  exports.rain_begin();

  await document.fonts.ready;
  const wide = canvas.width / WIDTH, high = canvas.height / HEIGHT;
  const sheet = letters(wide, high, getComputedStyle(numbers).fontFamily);
  /** Copies what stands in memory to the screen. */
  const draw = () => {
    pen.fillStyle = "#04100f";
    pen.fillRect(0, 0, canvas.width, canvas.height);
    for (let place = 0; place < WIDTH * HEIGHT; place++) {
      if (!light[place]) continue;
      const code = written[place], digit = code < 65 ? code - 48 : code - 55;
      pen.drawImage(sheet, digit * wide, light[place] * high, wide, high, place % WIDTH * wide, Math.floor(place / WIDTH) * high, wide, high);
    }
    numbers.textContent = `${fibers.count} routines, each asleep in its loop`;
  };

  // A reader who asked for less motion gets the 300th tick, and the rain only while the pointer moves.
  for (let i = 0; i < 300; i++) await fibers.tick();
  draw();
  begin(figure);
  let seen = false, running = false, moves = calm ? 0 : Infinity;
  /** Lets it rain until nobody looks, or until the moves are used up. Called again while it runs, it does nothing. */
  const run = async () => {
    if (running) return;
    running = true;
    while (seen && moves > 0) {
      await fibers.tick();
      draw();
      moves--;
      await new Promise(requestAnimationFrame);
    }
    running = false;
  };
  /**
   * For a fiber that died: the picture comes back, with a sentence.
   * @param {unknown} error What went wrong; the browser's console keeps it.
   */
  const failed = (error) => giveUp(figure, error);
  watch(figure, (now) => { seen = now; run().catch(failed); });

  let last = -1;
  /**
   * Starts a drop where the pointer is, one for each letter's place that it crosses.
   * @param {PointerEvent} event Where the pointer is. A second event in the same letter's place does nothing.
   */
  const guest = (event) => {
    const box = canvas.getBoundingClientRect();
    const place = Math.floor((event.clientY - box.top) / box.height * HEIGHT) * WIDTH + Math.floor((event.clientX - box.left) / box.width * WIDTH);
    if (place === last || place < 0 || place >= WIDTH * HEIGHT) return;
    last = place;
    exports.rain_guest(place);
    if (calm) moves = 40;
    run().catch(failed);
  };
  canvas.addEventListener("pointermove", guest);
  canvas.addEventListener("pointerdown", guest);
}

for (const figure of document.querySelectorAll(".ex-rain")) rain(figure).catch((error) => giveUp(figure, error));
