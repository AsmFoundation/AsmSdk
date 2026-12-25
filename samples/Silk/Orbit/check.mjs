// check.mjs - holds orbit.wasm against the two formulas in double precision. No two versions follow the same points for
// long, because the least difference sends a point elsewhere. The picture is what has to be the same: how often each
// pixel is hit. It also checks that no landing gets lost, and that landings outside the picture are not counted.
//
//   dotnet build -c Release
//   node check.mjs [orbit.wasm]
import { readFile } from "node:fs/promises";

const file = process.argv[2] ?? new URL("bin/Release/freestanding/browser-wasm/orbit.wasm", import.meta.url);
const { instance: { exports: { memory, orbit_run } } } = await WebAssembly.instantiate(await readFile(file), {});
const WIDTH = 160, HEIGHT = 90, STEPS = 200_000;
const formAt = memory.grow(2) * 65536, pointsAt = formAt + 32, countsAt = formAt + 128;
const form = new Float32Array(memory.buffer, formAt, 7), points = new Float32Array(memory.buffer, pointsAt, 16), counts = new Uint32Array(memory.buffer, countsAt, WIDTH * HEIGHT + 1);

/**
 * How alike two pictures are.
 * @param {ArrayLike<number>} a One, as counts.
 * @param {ArrayLike<number>} b The other.
 * @returns {number} 1 when one is the other, brighter or darker as a whole, and about 0 when they have nothing in common.
 */
function alike(a, b) {
  const n = WIDTH * HEIGHT, mean = [a, b].map((p) => Array.prototype.reduce.call(p, (sum, v) => sum + v, 0) / n);
  let both = 0, first = 0, second = 0;
  for (let i = 0; i < n; i++) {
    const [p, q] = [a[i] - mean[0], b[i] - mean[1]];
    both += p * q; first += p * p; second += q * q;
  }
  return both / Math.sqrt(first * second);
}

for (const [a, b, c, d] of [[-2.04, 1.57, 1.07, 0.39], [1.98, 1.95, 1.55, -0.41], [1.7, 1.7, 0.6, 1.2], [-1.8, -2, -0.5, -0.9]]) {
  const scale = 0.17 * HEIGHT, reference = new Float64Array(WIDTH * HEIGHT);
  let corner = 0;                                       // points in a picture whose origin is its first pixel
  form.set([a, b, c, d, scale, WIDTH / 2, HEIGHT / 2]);
  for (let walk = 0; walk < 8; walk++) {
    let [x, y] = [Math.random() - 0.5, Math.random() - 0.5];
    for (let i = -100; i < STEPS; i++) {
      [x, y] = [Math.sin(a * y) + c * Math.cos(a * x), Math.sin(b * x) + d * Math.cos(b * y)];
      if (i < 0) continue;
      reference[Math.trunc(y * scale + HEIGHT / 2) * WIDTH + Math.trunc(x * scale + WIDTH / 2)]++;
      if (Math.trunc(x * scale) >= 0 && Math.trunc(y * scale) >= 0) corner++;
    }
  }
  points.set(Array.from(points, () => Math.random() - 0.5));
  orbit_run(countsAt, formAt, pointsAt, 100n, WIDTH, HEIGHT);         // onto the shape
  counts.fill(0);
  orbit_run(countsAt, formAt, pointsAt, BigInt(STEPS), WIDTH, HEIGHT);
  const landed = counts.reduce((sum, n) => sum + n, 0), same = alike(counts.subarray(0, WIDTH * HEIGHT), reference);
  if (landed !== STEPS * 8) throw new Error(`${landed} of ${STEPS * 8} points landed`);
  if (same < 0.99) throw new Error(`the picture of ${[a, b, c, d]} is another one: ${same}`);

  // The same shape in a picture that shows a corner of it: what lies outside may not come back in at another edge.
  form.set([0, 0], 5);
  counts.fill(0);
  orbit_run(countsAt, formAt, pointsAt, BigInt(STEPS), WIDTH, HEIGHT);
  const inside = counts.reduce((sum, n) => sum + n, 0);
  if (counts[WIDTH * HEIGHT] || Math.abs(inside - corner) > 0.01 * STEPS * 8) throw new Error(`a corner of the shape has ${corner} points, and ${inside} were counted`);
}
console.log("4 shapes, each one the formulas'");
