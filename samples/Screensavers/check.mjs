/**
 * Checks the modules of the three screensavers in Node, without a browser and without a graphics chip:
 *
 *   dotnet build Web -c Release
 *   node check.mjs [speed]
 *
 * Each world runs twice, with one thread and with four, and both have to be the same down to the last bit. Then it looks at the
 * rules of that world: no grain is lost or made, nobody walks through the wall, the soldiers are sorted from back to front.
 *
 * It prints a line for each check, and ends with exit code 1 when one of them fails. AsmSdk's own tests run it. With `speed` it
 * also measures the largest worlds, which takes some seconds more.
 */
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import { availableParallelism, cpus } from "node:os";
import { Worker, isMainThread, workerData } from "node:worker_threads";

/** The most memory that each module may have, in pages of 64 KiB, as its project says. */
const MOST = { pixels: 2048, horde: 1536, war: 1024 };

if (!isMainThread) {
  // A helper: an instance of its own over the shared memory. help() never returns.
  new WebAssembly.Instance(workerData.module, { env: { memory: workerData.memory } }).exports.help();
}

let failures = 0;
/**
 * Prints the outcome of one check, and remembers a failure for the exit code.
 * @param {boolean} passed Whether it holds.
 * @param {string} what The check, with the numbers that it looked at.
 */
function check(passed, what) {
  console.log(`${passed ? "ok    " : "FAILED"} ${what}`);
  if (!passed) failures++;
}

/**
 * Loads a module and starts its helper threads.
 * @param {string} name `pixels`, `horde` or `war`.
 * @param {number} threads How many threads work, this one included.
 * @returns {Promise<{exports: object, memory: WebAssembly.Memory, end: () => Promise<void>}>} The module, and how to end its threads.
 * @throws {Error} When the module has not been built, or a thread does not start.
 */
async function hire(name, threads) {
  const folder = name[0].toUpperCase() + name.slice(1);
  const module = await WebAssembly.compile(await readFile(new URL(`${folder}/bin/Release/freestanding/browser-wasm/${name}.wasm`, import.meta.url)));
  const memory = new WebAssembly.Memory({ initial: 2, maximum: MOST[name], shared: true }), helpers = [];
  for (let i = 1; i < threads; i++) helpers.push(await new Promise((resolve, reject) => {
    const helper = new Worker(fileURLToPath(import.meta.url), { workerData: { module, memory } });
    helper.once("online", () => resolve(helper));
    helper.once("error", reject);
  }));
  const { exports } = await WebAssembly.instantiate(module, { env: { memory } });
  exports.crew_size(threads - 1);
  return { exports, memory, end: async () => { for (const helper of helpers) await helper.terminate(); } };
}

/**
 * Wakes the helpers although there is no job, and looks whether one of them takes that for work.
 *
 * It happens by itself, too: `run` writes down a new job and wakes the sleepers then, and when its thread has to wait for a core in
 * between, the job is done before the call comes. A helper that takes every call for a new job counts itself out twice, and `run`
 * waits for ever. On a busy machine that was one world in a hundred; here it is no matter of luck.
 * @param {string} name The module's name. @param {object} crew From {@link hire}, with helpers that have worked. @param {number} helpers How many.
 * @returns {Promise<void>} When the outcome is printed.
 */
async function call(name, { exports, memory }, helpers) {
  // Where the crew's numbers are: crew_size writes one of them, 192 bytes behind the first.
  const numbers = new Int32Array(memory.buffer);
  exports.crew_size(0x5CA1AB1E);
  const job = numbers.indexOf(0x5CA1AB1E) - 48;
  exports.crew_size(helpers);
  // Nobody can be woken a second time who has not gone back to sleep. So with one call more than there are helpers, one of them has
  // been through all that it does with a call.
  let woken = 0;
  for (let i = 0; i < 5000 && woken <= helpers; i++) {
    woken += Atomics.notify(numbers, job);
    await new Promise((resolve) => setTimeout(resolve, 1));
  }
  const left = Atomics.load(numbers, job + 32);
  check(woken > helpers && left === 0, `${name}: helpers that are woken for nothing go back to sleep, ${left} are at work`);
}

/**
 * A repeatable chance. Math.random cannot be given a start, and a failure that never comes back helps nobody.
 * @param {number} seed Which row of numbers.
 * @returns {() => number} Gives the next one, from 0 up to 1.
 */
function dice(seed) {
  return () => {
    seed = Math.imul(seed ^ (seed >>> 15), 0x2C1B3C6D) + 0x9E3779B9 | 0;
    return ((seed ^ (seed >>> 13)) >>> 0) / 4294967296;
  };
}

/**
 * Many numbers as one.
 * @param {(Uint8Array|Uint32Array)[]} arrays The numbers.
 * @returns {number} Another one whenever a single bit of them is another one, in all likelihood.
 */
function hash(...arrays) {
  let sum = 0;
  for (const array of arrays) for (let i = 0; i < array.length; i++) sum = Math.imul(sum ^ array[i], 0x01000193) + 1 | 0;
  return sum >>> 0;
}

/** @param {Float32Array} array Numbers. @returns {Uint32Array} The bits of the same numbers, in place. */
const bits = (array) => new Uint32Array(array.buffer, array.byteOffset, array.length);

// ================================================================================================== Every pixel is real

/** The kinds of grains that this check needs, by their numbers in the module. */
const GRAIN = { air: 3, snow: 4, oil: 5, water: 6, ash: 9, sand: 10, dirt: 11, rubble: 12, gold: 13, rock: 21 };

/**
 * A world of grains: air above a rough floor of rock.
 * @param {object} crew From {@link hire}. @param {number} w Its width. @param {number} h Its height. @param {number[]} kinds What is in the air, mixed.
 * @returns {{cells: Uint8Array, w: number, h: number, stride: number}} The world.
 * @throws {Error} When there is not enough memory.
 */
function grains({ exports, memory }, w, h, kinds) {
  const at = exports.begin(w, h);
  if (!at) throw new Error("no memory for the grains");
  const info = new Int32Array(memory.buffer, at, 32), stride = info[2], cells = new Uint8Array(memory.buffer, info[3], stride * h), roll = dice(7);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const kind = y > h - 20 - 60 * Math.abs(Math.sin(x / 90)) ? GRAIN.rock : roll() < .5 ? kinds[Math.floor(roll() * kinds.length)] : GRAIN.air;
    cells[y * stride + x] = kind << 3 | roll() * 8;
  }
  exports.rouse();                                      // everything was changed, so nothing may sleep
  return { cells, w, h, stride };
}

/**
 * Counts what there is.
 * @param {{cells: Uint8Array, w: number, h: number, stride: number}} world From {@link grains}.
 * @returns {number[]} For each kind how many grains.
 */
function census({ cells, w, h, stride }) {
  const sums = new Array(32).fill(0);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) sums[cells[y * stride + x] >> 3]++;
  return sums;
}

/** Sand, water, oil, gold and four more fall into each other for 300 pictures. */
async function pixels() {
  const kinds = [GRAIN.sand, GRAIN.water, GRAIN.oil, GRAIN.gold, GRAIN.dirt, GRAIN.rubble, GRAIN.snow, GRAIN.ash], sums = [];
  for (const [threads, awake] of [[1, false], [4, false], [4, true]]) {
    const crew = await hire("pixels", threads), world = grains(crew, 640, 384, kinds), before = census(world);
    for (let i = 0; i < 300; i++) { if (awake) crew.exports.rouse(); crew.exports.step(8); }
    const after = census(world);
    if (threads === 1) check(before.every((many, kind) => many === after[kind]), `pixels: ${before.reduce((sum, many) => sum + many, 0).toLocaleString("en-US")} grains, and none is lost or made in 300 pictures`);
    sums.push(hash(world.cells));
    if (awake) await call("pixels", crew, threads - 1);
    await crew.end();
  }
  check(sums[0] === sums[1], `pixels: one thread and four make the same world, ${sums[0]}`);
  check(sums[0] === sums[2], "pixels: where nothing moves, the module does not look, and that changes nothing");
}

// ================================================================================================== The Horde

/** Where the wall's outer face is, and how high the wall is, in meters. */
const WALL = 104, HIGH = 20;

/**
 * A plain full of bodies before a wall.
 * @param {object} crew From {@link hire}. @param {number} count How many bodies.
 * @returns {object} The world: views of its numbers and of all bodies.
 * @throws {Error} When there is not enough memory.
 */
function horde({ exports, memory }, count) {
  const at = exports.begin(count);
  if (!at) throw new Error("no memory for the horde");
  const { buffer } = memory, info = new Int32Array(buffer, at, 128), real = new Float32Array(buffer, at, 128), body = (k) => new Float32Array(buffer, info[1] + k * 0x400000, count), roll = dice(7);
  const world = { info, real, x: body(0), z: body(1), y: body(2), stride: body(6), what: new Uint32Array(buffer, info[1] + 0x1C00000, count), danger: new Uint8Array(buffer, info[5], 1 << 20) };
  for (let i = 0; i < count; i++) { world.x[i] = roll() * 1024; world.z[i] = 106 + roll() * 130; world.stride[i] = roll() * 40; world.what[i] = roll() * 65536; }
  const ground = new Float32Array(buffer, info[4], 1 << 20), drift = new Float32Array(buffer, info[7], 1024);
  for (let z = 96; z < WALL; z++) ground.fill(HIGH, z * 1024, z * 1024 + 1024);
  for (let x = 0; x < 1024; x++) { const d = x % 256 - 128; drift[x] = -Math.sign(d) * 3.2 * Math.min(1, Math.abs(d) / 30); }
  // Where the camera is and what it sees; the step's length, the pace, the wall and how high one has to climb; how far bodies are listed.
  real.set([512, 60, 400, 0, 0, 0, -1, 0, 0, 1, 0, 0, 1, 0, 0, 0, .9, .5, 26 ** 2, 95 ** 2, 1 / 60, 1.6, WALL, HIGH - 2.6, 2], 16);
  real[42] = HIGH;
  real[43] = 500 ** 2;
  return world;
}

/** A hundred thousand run against the wall, and a shell falls among them. */
async function bodies() {
  const count = 131072, sums = [];
  for (const threads of [1, 4]) {
    const crew = await hire("horde", threads), world = horde(crew, count);
    let thrown = 0;
    for (let i = 0; i < 420; i++) {
      if (i === 300) { world.danger.fill(3, 150 * 1024, 190 * 1024); world.real.set([500, 170, 60, 18], 96); }       // number 3 is an explosion
      crew.exports.step();
      if (i === 300) { world.danger.fill(0); for (const what of world.what) thrown += (what >> 16 & 15) === 1; }
    }
    sums.push(hash(bits(world.x), bits(world.z), bits(world.y), world.what));
    if (threads === 1) {
      let gone = 0, inside = 0, piled = 0;
      for (let i = 0; i < count; i++) {
        const { x: { [i]: x }, z: { [i]: z }, y: { [i]: y } } = world;
        gone += !(x >= 0 && x < 1024 && z >= 1 && z < 1024 && y >= -.01);
        inside += z > 96 && z < WALL && y < HIGH - 2.7;
        piled += z >= WALL && y > 1.5;
      }
      check(gone === 0, `horde: ${count.toLocaleString("en-US")} bodies, and nobody leaves the world`);
      check(inside === 0, "horde: nobody is inside the wall");
      check(piled > 1000, `horde: they climb over each other, ${piled.toLocaleString("en-US")} of them stand on others`);
      check(thrown > 100, `horde: an explosion throws ${thrown.toLocaleString("en-US")} of them into the air`);
    } else await call("horde", crew, threads - 1);
    await crew.end();
  }
  check(sums[0] === sums[1], `horde: one thread and four make the same night, ${sums[0]}`);
}

// ================================================================================================== The Folding War

/**
 * Two armies that march into each other, each regiment a block of 16 by 16.
 * @param {object} crew From {@link hire}. @param {number} count How many soldiers, a multiple of 8192.
 * @returns {object} The world: views of its numbers and of all soldiers.
 * @throws {Error} When there is not enough memory.
 */
function war({ exports, memory }, count) {
  const at = exports.begin(count);
  if (!at) throw new Error("no memory for the armies");
  const { buffer } = memory, info = new Int32Array(buffer, at, 32), real = new Float32Array(buffer, at, 32), man = (k) => new Float32Array(buffer, info[1] + k * 0x400000, count), n = count / 256, roll = dice(7);
  const world = { info, real, n, buffer, x: man(0), y: man(1), what: new Uint32Array(buffer, info[1] + 0x1000000, count), units: new Float32Array(buffer, info[5], n * 16), orders: new Int32Array(buffer, info[5], n * 16), danger: new Uint8Array(buffer, info[4], 1 << 21), cuts: new Float32Array(buffer, info[12], 1024), sides: new Int32Array(buffer, info[12], 1024) };
  const forms = new Float32Array(buffer, info[6], 512);
  for (let i = 0; i < 256; i++) { forms[i] = i % 16 - 7.5; forms[256 + i] = 7.5 - (i >> 4); }
  const down = Math.ceil(Math.sqrt(n / 2 * 2.2));
  for (let r = 0; r < n; r++) {
    const side = r < n / 2 ? 0 : 1, k = r % (n / 2), x = 8192 + (side ? 1 : -1) * (62 + 170 * Math.floor(k / down)), y = 200 + k % down * 7800 / down;
    world.units.set([x, y, side ? -1 : 1, 0, 7.6, 9.6, 24], r * 16);
    world.orders.set([side, 0, side * 16, 1 + side * 8, 0], r * 16 + 7);
    for (let i = r * 256; i < r * 256 + 256; i++) { world.x[i] = x + (roll() - .5) * 120; world.y[i] = y + (roll() - .5) * 100; world.what[i] = roll() * 4096; }
  }
  real.set([0, 0, 65535 / 16384, 65535 / 8192, 1 / 60], 16);
  return world;
}

/** Two armies fight, and a hero cuts into one of them. */
async function soldiers() {
  const count = 65536, sums = [];
  for (const threads of [1, 4]) {
    const crew = await hire("war", threads), world = war(crew, count);
    let thrown = 0, fighting = 0;
    for (let i = 0; i < 420; i++) {
      if (i === 200) {                                  // the first side cuts into a regiment of the second, over a hundred cells
        const [x, y] = world.units.subarray(world.n / 2 * 16);
        world.cuts.set([x, y, 150], 5 * 4); world.sides[5 * 4 + 3] = 0;
        for (let b = -5; b < 5; b++) for (let a = -5; a < 5; a++) world.danger[((y >> 3) + b) * 2048 + (x >> 3) + a] = 5;
      }
      crew.exports.step();
      if (i === 200) { world.danger.fill(0); for (const what of world.what) thrown += (what & 0xF000) === 0x3000; }
    }
    for (let r = 0; r < world.n; r++) fighting += world.orders[r * 16 + 15];
    const many = world.info[11], list = new Uint16Array(world.buffer, world.info[9], many * 4);
    sums.push(hash(bits(world.x), bits(world.y), world.what, new Uint32Array(world.buffer, world.info[9], many * 2)));
    if (threads === 1) {
      let gone = 0, wrong = 0;
      for (let i = 0; i < count; i++) gone += !(world.x[i] >= 8 && world.x[i] <= 16376 && world.y[i] >= 8 && world.y[i] <= 8184);
      for (let i = 1; i < many; i++) wrong += list[i * 4 + 1] >> 6 < list[i * 4 - 3] >> 6;
      check(gone === 0 && many === count, `war: ${count.toLocaleString("en-US")} soldiers, and all of them are on the paper and in the list`);
      check(wrong === 0, "war: the list goes from back to front");
      check(fighting > 1000, `war: ${fighting.toLocaleString("en-US")} of them fight`);
      check(thrown > 20, `war: a hero's cut throws ${thrown} of them`);
    } else await call("war", crew, threads - 1);
    await crew.end();
  }
  check(sums[0] === sums[1], `war: one thread and four make the same battle, ${sums[0]}`);
}

// ================================================================================================== how fast

/**
 * Measures the middle one of many steps.
 * @param {() => void} step One step. @param {number} [many] How many of them.
 * @returns {number} Milliseconds.
 */
function time(step, many = 40) {
  for (let i = 0; i < 12; i++) step();                  // until the browser's best compiler has finished
  const times = Array.from({ length: many }, () => { const began = performance.now(); step(); return performance.now() - began; });
  return times.sort((a, b) => a - b)[many >> 1];
}

/** Prints how long one picture takes in the largest worlds, for one thread and for as many as the screensavers take. */
async function speed() {
  const most = Math.min(16, Math.max(1, Math.round(availableParallelism() * .6)));
  console.log(`\n${cpus()[0].model.trim()}, milliseconds for one picture:`);
  for (const threads of [1, 4, 8, most].filter((many, i, all) => many <= most && all.indexOf(many) === i)) {
    const row = [];
    for (const [name, what] of [["pixels", "8.3 million grains, all awake"], ["horde", "1,048,576 bodies"], ["war", "1,048,576 soldiers, all listed and sorted"]]) {
      const crew = await hire(name, threads);
      if (name === "pixels") { grains(crew, 3840, 2176, [GRAIN.sand, GRAIN.water, GRAIN.gold, GRAIN.oil]); row.push(`${time(() => { crew.exports.rouse(); crew.exports.step(8); }).toFixed(1)} for ${what}`); }
      if (name === "horde") { horde(crew, 1 << 20); row.push(`${time(crew.exports.step).toFixed(1)} for ${what}`); }
      if (name === "war") { war(crew, 1 << 20); row.push(`${time(crew.exports.step).toFixed(1)} for ${what}`); }
      await crew.end();
    }
    console.log(`  ${String(threads).padStart(2)} threads: ${row.join("; ")}`);
  }
}

if (isMainThread) {
  await pixels();
  await bodies();
  await soldiers();
  if (process.argv.includes("speed")) await speed();
  process.exit(failures ? 1 : 0);
}
