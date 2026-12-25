// check.mjs - holds the effect against plain JavaScript, byte for byte: 160 pictures in eight sizes, four kinds and five
// settings of the two sliders. expected() is what tests/projects/ClearCheck has in C# for the x64 version, so the two
// versions make the same pictures.
//
//   dotnet build -c Release
//   node check.mjs [clear.wasm]
import { readFile } from "node:fs/promises";

const file = process.argv[2] ?? new URL("bin/Release/freestanding/browser-wasm/clear.wasm", import.meta.url);
const module = new WebAssembly.Module(await readFile(file));
/** Rounds to 32 bits after every step, as the instructions do. JavaScript would keep 64. */
const f = Math.fround;

/**
 * Rounds to the nearest whole number, and from the middle to the even one, as the processor does.
 * @param {number} n Any number.
 * @returns {number} The whole number.
 */
function round(n) {
  const r = Math.round(n);
  return Math.abs(n % 1) === 0.5 && r % 2 ? r - 1 : r;
}

/**
 * Keeps a number between two others.
 * @param {number} n The number.
 * @param {number} low The least that comes out.
 * @param {number} high The most.
 * @returns {number} The number, or the border it is beyond.
 */
const clamp = (n, low, high) => Math.max(low, Math.min(high, n));

/**
 * Makes a picture to try.
 * @param {number} kind 0: noise. 1: a murky gradient. 2: one color. 3: dark blocks on a bright ground, with alpha in use.
 * @param {number} width Its width.
 * @param {number} height Its height.
 * @returns {Uint8Array} Red, green, blue and alpha of every pixel.
 */
function picture(kind, width, height) {
  const made = new Uint8Array(4 * width * height), any = (n) => Math.floor(Math.random() * n);
  if (!kind) return made.map(() => any(256));
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const light = kind === 1 ? 60 + Math.trunc(80 * x / width) + Math.trunc(40 * y / height) + any(12)
        : kind === 2 ? 77 : (Math.trunc(x / 7) + Math.trunc(y / 5)) % 3 === 0 ? 20 + any(30) : 200 + any(56);
      made.set([Math.max(0, light - 40), Math.min(255, light + 30), Math.min(255, light + 45), kind === 3 ? (x + y) & 255 : 255], 4 * (y * width + x));
    }
  }
  return made;
}

/**
 * The effect in plain JavaScript.
 * @param {Uint8Array} given Red, green, blue and alpha of every pixel.
 * @param {number} width The picture's width.
 * @param {number} height Its height.
 * @param {number} contrast The first slider, 0 to 1.
 * @param {number} color The second one.
 * @returns {Uint8Array} What the module has to make of it.
 */
function expected(given, width, height, contrast, color) {
  // 1. Color: every channel moves toward the brightness of the average pixel.
  const pixels = width * height, shares = [9798 / 32768, 19235 / 32768, 3735 / 32768].map(f), made = given.slice(), grey = new Uint8Array(pixels);
  const average = [0, 1, 2].map((c) => {
    let sum = 0;
    for (let i = 0; i < pixels; i++) sum += given[4 * i + c];
    return f(f(sum) / f(pixels));
  });
  const light = f(f(f(average[2] * shares[2]) + f(average[1] * shares[1])) + f(average[0] * shares[0]));
  const move = average.map((a) => round(f(f(light - a) * f(color))));
  for (let i = 0; i < pixels; i++) {
    for (let c = 0; c < 3; c++) made[4 * i + c] = clamp(given[4 * i + c] + move[c], 0, 255);
    grey[i] = (made[4 * i] * 9798 + made[4 * i + 1] * 19235 + made[4 * i + 2] * 3735 + 16384) >> 15;
  }

  // 2. Contrast: a curve for each of 8 x 8 tiles, from the brightness of its own pixels.
  const wide = width >> 3, high = height >> 3, size = wide * high, limit = Math.max(1, Math.trunc(contrast * 10 * size / 256)), curves = [];
  for (let tile = 0; tile < 64; tile++) {
    const counts = new Array(256).fill(0);
    for (let y = 0; y < high; y++) for (let x = 0; x < wide; x++) counts[grey[((tile >> 3) * high + y) * width + tile % 8 * wide + x]]++;
    const above = counts.reduce((sum, n) => sum + Math.max(0, n - limit), 0);
    for (let i = 0; i < 256; i++) counts[i] = Math.min(counts[i], limit) + (above >> 8);
    for (let left = above % 256, i = 0, step = Math.trunc(256 / left); left > 0; i += step, left--) counts[i]++;
    const scale = f(255 / f(size));
    let soFar = 0;
    curves.push(counts.map((n) => round(f(f(soFar += n) * scale))));
  }

  /**
   * Finds the two tiles whose centers a position lies between.
   * @param {number} at A row or column.
   * @param {number} tile A tile's height or width.
   * @returns {number[]} Both tiles, 0 to 7, and how far the position is on the way to the second.
   */
  const between = (at, tile) => {
    const place = f(f(f(at) * f(1 / tile)) - 0.5), first = Math.floor(place);
    return [clamp(first, 0, 7), Math.min(first + 1, 7), f(place - first)];
  };
  for (let y = 0; y < height; y++) {
    const [up, down, below] = between(y, high);
    for (let x = 0; x < width; x++) {
      const [left, right, beside] = between(x, wide), old = grey[y * width + x], one = f(1 - beside);
      const upper = f(f(curves[8 * up + left][old] * one) + f(curves[8 * up + right][old] * beside));
      const lower = f(f(curves[8 * down + left][old] * one) + f(curves[8 * down + right][old] * beside));
      const step = round(f(f(upper * f(1 - below)) + f(lower * below))) - old;
      for (let c = 0; c < 3; c++) made[4 * (y * width + x) + c] = clamp(made[4 * (y * width + x) + c] + step, 0, 255);
    }
  }
  return made;
}

let count = 0;
for (const [width, height] of [[64, 64], [128, 72], [320, 184], [100, 60], [322, 182], [8, 8], [12, 9], [1024, 576]]) {
  const memory = new WebAssembly.Memory({ initial: 1 }), { exports } = new WebAssembly.Instance(module, { env: { memory } });
  const at = 65536, bytes = 4 * width * height, given = at + (exports.clear_size(width, height) + 15 & ~15), made = given + bytes;
  memory.grow(Math.ceil((made + bytes) / 65536));
  new Uint8Array(memory.buffer).fill(0xcd, at);                 // an effect must not count on empty memory
  exports.clear_construct(at, width, height);
  const sliders = new Float64Array(memory.buffer, at, 2);
  if (sliders[0] !== 0.3 || sliders[1] !== 0.5) throw new Error(`the sliders start at ${sliders}`);
  for (let kind = 0; kind < 4; kind++) {
    const before = picture(kind, width, height);
    for (const [contrast, color] of [[0.3, 0.5], [1, 1], [0, 0], [0.05, 1], [0.9, 0.2]]) {
      sliders.set([contrast, color]);
      new Uint8Array(memory.buffer, given, bytes).set(before);
      exports.clear_update(at, given, made);
      const got = new Uint8Array(memory.buffer, made, bytes), want = expected(before, width, height, contrast, color), wrong = got.findIndex((byte, i) => byte !== want[i]);
      if (wrong >= 0) throw new Error(`${width} x ${height}, picture ${kind}, contrast ${contrast}, color ${color}: byte ${wrong} is ${got[wrong]}, not ${want[wrong]}`);
      if (new Uint8Array(memory.buffer, given, bytes).some((byte, i) => byte !== before[i])) throw new Error("the effect wrote into the picture it was given");
      count++;
    }
  }
}
console.log(`${count} pictures, all of them right`);
