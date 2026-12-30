/**
 * Checks the two modules of this example in Node, without a browser: every way of computing the pulls against the same
 * formula in double precision, threads against one thread bit for bit, a step in time, and the picture.
 *
 *   dotnet build Web -c Release
 *   node check.mjs [folder with gravity.wasm] [folder with gravity.relaxed.wasm]
 *
 * It prints a line per check and ends with exit code 1 when one of them fails. AsmSdk's own tests run it. Node has no
 * graphics chip to offer, so the shader is checked in the page itself, against second gear.
 */
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import { Worker, isMainThread, workerData } from "node:worker_threads";

/** Bytes from one of the module's ten arrays to the next. */
const ARRAY = 0x20000;
/** The memory both projects ask for, in pages of 64 KiB: 20 MiB, which is also all it may grow to. */
const PAGES = 320;
/** Helper threads. More than this, and a busy build machine shares its cores among them. */
const HELPERS = 3;

if (!isMainThread) {
  // A helper: an instance of its own over the shared memory. help() never returns.
  new WebAssembly.Instance(workerData.module, { env: { memory: workerData.memory } }).exports.help();
}

let failures = 0;
/**
 * Prints the outcome of one check and remembers a failure for the exit code.
 * @param {boolean} passed whether it holds.
 * @param {string} what the check, with the number it looked at.
 * @returns {void}
 */
function check(passed, what) {
  console.log(`${passed ? "ok    " : "FAILED"} ${what}`);
  if (!passed) failures++;
}

/**
 * Fills the arrays with stars that are the same in every run: places in a cube 4 wide, masses near 1 / count.
 * @param {Float32Array[]} arrays the module's ten arrays.
 * @param {number} count how many stars.
 * @returns {void}
 */
function scatter(arrays, count) {
  let state = 1;
  /**
   * Lehmer's generator in 32 bits. Math.random cannot be given a start, and a failure that never comes back helps nobody.
   * @returns {number} the next number, from 0 to 1.
   */
  function random() {
    state = Math.imul(state, 48271) >>> 0;
    return state / 4294967296;
  }
  for (let i = 0; i < count; i++) {
    for (let axis = 0; axis < 3; axis++) arrays[axis][i] = random() * 4 - 2;
    arrays[3][i] = (0.5 + random()) / count;
  }
  for (const array of arrays.slice(4)) array.fill(0);
}

/**
 * The pulls in double precision, straight from the formula.
 * @param {Float32Array[]} arrays the module's ten arrays.
 * @param {number} count how many stars.
 * @returns {{pull: Float64Array[], typical: number}} the three directions, and the size of a typical pull. Errors
 *   are divided by that: a star in the middle feels almost nothing, so its own pull would mislead.
 */
function reference(arrays, count) {
  const [x, y, z, mass] = arrays;
  const pull = [0, 1, 2].map(() => new Float64Array(count));
  let squares = 0;
  for (let i = 0; i < count; i++) {
    for (let j = 0; j < count; j++) {
      const dx = x[j] - x[i], dy = y[j] - y[i], dz = z[j] - z[i];
      const distance = Math.sqrt(dx * dx + dy * dy + dz * dz + 0.0025);
      const force = mass[j] / distance ** 3;
      pull[0][i] += dx * force; pull[1][i] += dy * force; pull[2][i] += dz * force;
    }
    squares += pull[0][i] ** 2 + pull[1][i] ** 2 + pull[2][i] ** 2;
  }
  return { pull, typical: Math.sqrt(squares / count) };
}

/**
 * Checks one of the two modules.
 * @param {string} name "gravity" or "gravity.relaxed".
 * @param {string} folder where its .wasm file is.
 * @returns {Promise<void>} once its helpers are stopped again.
 * @throws {WebAssembly.LinkError} when the module's memory limits are not PAGES.
 */
async function checkModule(name, folder) {
  const module = await WebAssembly.compile(await readFile(`${folder}/${name}.wasm`));
  const memory = new WebAssembly.Memory({ initial: PAGES, maximum: PAGES, shared: true });
  const { exports } = await WebAssembly.instantiate(module, { env: { memory } });
  const arrays = Array.from({ length: 10 }, (_, k) => new Float32Array(memory.buffer, exports.stars_address() + k * ARRAY, ARRAY / 4));
  const pulls = arrays.slice(4, 7);
  const helpers = await Promise.all(Array.from({ length: HELPERS }, () => new Promise((resolve, reject) => {
    const worker = new Worker(fileURLToPath(import.meta.url), { workerData: { module, memory } });
    worker.once("online", () => resolve(worker));
    worker.once("error", reject);
  })));

  const count = 2048;
  scatter(arrays, count);
  const { pull, typical } = reference(arrays, count);
  for (const [gear, run] of Object.entries({
    pull_one: () => exports.pull_one(0, count, count),
    pull_four: () => exports.pull_four(0, count, count),
    pull_all: () => exports.pull_all(count, HELPERS),
  })) {
    for (const array of pulls) array.fill(NaN);             // so that nothing passes on the last one's results
    run();
    let worst = 0;
    for (let i = 0; i < count; i++) {
      worst = Math.max(worst, Math.hypot(...pulls.map((array, axis) => array[i] - pull[axis][i])) / typical);
    }
    check(worst < 1e-5, `${name}: ${gear}, off by ${worst.toExponential(1)} of a typical pull at most`);
  }

  // The threads run the same instructions on the same numbers, so not one bit may differ, whoever took which star.
  let different = 0;
  for (let round = 0; round < 500; round++) {
    const stars = 16 * (1 + round % 128);
    exports.pull_four(0, stars, stars);
    const alone = pulls.map((array) => Uint32Array.from(new Uint32Array(array.buffer, array.byteOffset, stars)));
    for (const array of pulls) array.fill(NaN);
    exports.pull_all(stars, HELPERS);
    pulls.forEach((array, axis) => {
      const bits = new Uint32Array(array.buffer, array.byteOffset, stars);
      for (let i = 0; i < stars; i++) if (bits[i] !== alone[axis][i]) different++;
    });
  }
  check(different === 0, `${name}: 500 jobs by ${HELPERS + 1} threads, ${different} numbers other than one thread's`);

  // The helpers are woken although there is no job. That happens by itself, too, when pull_all's thread loses its core between the new
  // number and the call: then the job is done before the call comes. A helper that takes it for a new job counts itself out twice, and
  // pull_all waits for ever. The numbers that the threads agree on are behind the ten arrays (gravity.wasm.s, job). Nobody can be woken a
  // second time who has not gone back to sleep, so with one call more than there are helpers, one of them has been through all of it.
  const numbers = new Int32Array(memory.buffer), job = (exports.stars_address() + 10 * ARRAY) / 4;
  let woken = 0;
  for (let i = 0; i < 5000 && woken <= HELPERS; i++) {
    woken += Atomics.notify(numbers, job);
    await new Promise((resolve) => setTimeout(resolve, 1));
  }
  const jobs = Atomics.load(numbers, job), left = Atomics.load(numbers, job + 32);
  check(woken > HELPERS && jobs === 501 && left === 0, `${name}: helpers that are woken for nothing go back to sleep, ${left} are at work after ${jobs} jobs`);
  await Promise.all(helpers.map((worker) => worker.terminate()));

  // Two steps in time. The pull changes the speed first, and the new speed changes the place, each in 32 bits.
  for (const array of pulls) array.fill(0);                 // no NaN left behind the stars: it equals nothing
  exports.pull_four(0, count, count);
  arrays.slice(7).forEach((speed, axis) => speed.forEach((_, i) => { speed[i] = Math.sin(i + axis); }));
  const expected = arrays.map((array) => Float32Array.from(array)), step = Math.fround(0.01);
  for (let steps = 0; steps < 2; steps++) {
    exports.move(count);
    for (let axis = 0; axis < 3; axis++) {
      const [place, pull, speed] = [expected[axis], expected[4 + axis], expected[7 + axis]];
      for (let i = 0; i < count; i++) {
        speed[i] = speed[i] + Math.fround(pull[i] * step);
        place[i] = place[i] + Math.fround(speed[i] * step);
      }
    }
  }
  check(arrays.every((array, k) => array.every((value, i) => value === expected[k][i])), `${name}: move, two steps, every number`);

  // One star in the middle of the picture, still, and as bright as it gets.
  arrays.forEach((array) => array.fill(0));
  exports.draw(16, 1000, 100, 0, 0, 0, 100, 0);
  const picture = new Uint8Array(memory.buffer, exports.picture_address(), 1280 * 720 * 4);
  const middle = picture.slice((360 * 1280 + 640) * 4, (360 * 1280 + 640) * 4 + 4), corner = picture.slice(0, 4);
  check(middle.every((value) => value > 250) && corner[3] === 255 && corner[1] < 20, `${name}: a star is drawn, ${middle} in the middle and ${corner} in the corner`);

  // Four stars out of sight on every side: nothing may be written outside the picture, where the stars themselves are.
  [[-6.4, 0], [6.4, 0], [0, -3.6], [0, 3.6]].forEach(([x, y], i) => { arrays[0][i] = x * 1.001; arrays[1][i] = y * 1.001; });
  const before = arrays.map((array) => Float32Array.from(array));
  exports.draw(16, 1000, 100, 0, 0, 0, 100, 0);
  check(arrays.every((array, k) => array.every((value, i) => value === before[k][i])), `${name}: stars outside the picture change nothing`);
}

if (isMainThread) {
  const here = fileURLToPath(new URL(".", import.meta.url));
  await checkModule("gravity", process.argv[2] ?? `${here}Gravity/bin/Release/freestanding/browser-wasm`);
  await checkModule("gravity.relaxed", process.argv[3] ?? `${here}Relaxed/bin/Release/freestanding/browser-wasm`);
  console.log(failures === 0 ? "all passed" : `${failures} failed`);
  process.exitCode = failures > 0 ? 1 : 0;
}
