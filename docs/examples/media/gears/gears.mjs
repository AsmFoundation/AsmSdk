/**
 * Draws the stars, one picture after the other, in the gear that the page asks for. It loads the module, starts the
 * helper threads and opens the graphics chip.
 *
 * It is a worker and not part of the page for two reasons. pull_all sleeps until its helpers are done, and a browser
 * does not let a page's own thread sleep. And in first gear a picture takes most of a second, in which the page still
 * has to answer a click.
 *
 * From the page: { canvas } once, and then any of { gear, count, preference, seen } whenever it changes.
 * To the page:   { gears } once everything is there, and again when the graphics chip changes; { failed } when it
 *                cannot be; and { gear, count, ms, off } with every picture.
 */
import { openGpu } from "./gpu.mjs";

/** The module's memory in pages of 64 KiB: 20 MiB, exactly what Gravity.asmproj tells the linker. */
const PAGES = 320;
/** Bytes from one of the module's ten arrays to the next. */
const ARRAY = 0x20000;
/** Pictures after which the stars start over. By then the two galaxies have become one. */
const ENCORE = 2400;

/** What the page wants at the moment. */
const wanted = { gear: 0, count: 16384, preference: "high-performance", seen: true };
let context;
onmessage = ({ data }) => {
  if (data.canvas) context = data.canvas.getContext("2d");
  else Object.assign(wanted, data);
};

/**
 * Loads the module. There are two, because a browser that does not know one instruction refuses the whole module. The
 * first has relaxed SIMD in it, and the second does the same without.
 * @returns {Promise<{module: WebAssembly.Module, relaxed: boolean}>} the compiled module, and which one it is.
 * @throws {TypeError | WebAssembly.CompileError} when the second one cannot be loaded either.
 */
async function load() {
  try {
    const file = fetch("gravity.relaxed.wasm");
    const module = await WebAssembly.compileStreaming(file);
    return { module, relaxed: true };
  } catch {
    const file = fetch("gravity.wasm");
    const module = await WebAssembly.compileStreaming(file);
    return { module, relaxed: false };
  }
}

/**
 * Starts one helper thread.
 * @param {WebAssembly.Module} module the compiled module, the same for all of them.
 * @param {WebAssembly.Memory} memory the memory that they share.
 * @returns {Promise<void>} once the helper is about to sleep and wait for work.
 * @throws {Error} when helper.mjs does not load.
 */
function startHelper(module, memory) {
  return new Promise((resolve, reject) => {
    const worker = new Worker("helper.mjs", { type: "module" });
    worker.onmessage = () => resolve();
    worker.onerror = ({ message }) => reject(new Error(`helper.mjs: ${message}`));
    worker.postMessage({ module, memory });
  });
}

/**
 * Two flat galaxies on their way to each other. Even stars belong to one and odd stars to the other. Stars 0 and 1 are
 * the heavy middles that the others circle around.
 * @param {Float32Array[]} arrays the module's ten arrays.
 * @param {number} count how many stars there are to be.
 * @returns {void}
 */
function scatter(arrays, count) {
  const [x, y, z, mass, , , , speedX, speedY, speedZ] = arrays;
  const middle = 0.85, others = 0.15;                             // how the mass of a galaxy is divided
  for (let i = 0; i < count; i++) {
    const side = i % 2 ? 1 : -1, tilt = i % 2 ? 1.05 : -0.35;
    const share = Math.random() ** 2;                             // squared: more of them near the middle
    const radius = i < 2 ? 0 : 0.08 + 1.05 * share, angle = 2 * Math.PI * Math.random();
    // The speed that keeps a star on its circle: against the middle, and against the stars inside the circle.
    const speed = i < 2 ? 0 : Math.sqrt(middle * radius ** 2 / (radius ** 2 + 0.0025) ** 1.5 + others * Math.sqrt(share) / radius);
    const sin = Math.sin(angle), cos = Math.cos(angle);
    x[i] = side * 1.9 + radius * cos;
    y[i] = side * 0.55 + radius * sin * Math.cos(tilt);
    z[i] = radius * sin * Math.sin(tilt) + (Math.random() - 0.5) * 0.06 * radius;
    speedX[i] = -side * 0.46 - speed * sin;
    speedY[i] = speed * cos * Math.cos(tilt);
    speedZ[i] = speed * cos * Math.sin(tilt);
    mass[i] = i < 2 ? middle : others / (count / 2);
  }
}

/**
 * All pulls on one core, in pieces of 256 stars. After 50 ms it lets a message in, so that a click does not have to
 * wait for a picture that takes seconds.
 * @param {(first: number, last: number, count: number) => void} pull pull_one or pull_four.
 * @param {number} count how many stars there are.
 * @returns {Promise<number>} the milliseconds that the pieces took.
 */
async function alone(pull, count) {
  let ms = 0;
  for (let first = 0; first < count;) {
    const started = performance.now();
    do {
      pull(first, first + 256, count);
      first += 256;
    } while (first < count && performance.now() - started < 50);
    ms += performance.now() - started;
    await new Promise((resolve) => setTimeout(resolve));
  }
  return ms;
}

/**
 * How far two results are from each other.
 * @param {Float32Array[]} pulls the three directions of one result.
 * @param {Float32Array[]} expected the same of the other.
 * @param {number} count how many stars there are.
 * @returns {number} the largest difference of any star, as a part of a typical pull.
 */
function difference(pulls, expected, count) {
  let worst = 0, squares = 0;
  for (let i = 0; i < count; i++) {
    worst = Math.max(worst, Math.hypot(...pulls.map((array, axis) => array[i] - expected[axis][i])));
    squares += expected.reduce((sum, array) => sum + array[i] ** 2, 0);
  }
  return worst / Math.sqrt(squares / count);
}

/**
 * Loads everything, tells the page which gears there are, and draws for as long as the page is open.
 * @returns {Promise<never>} it does not resolve.
 * @throws {Error} when the module or a helper cannot be loaded, or the graphics chip goes away while it is in use.
 */
async function run() {
  const { module, relaxed } = await load();
  const size = { initial: PAGES, maximum: PAGES, shared: true };
  const memory = new WebAssembly.Memory(size);
  const imports = { env: { memory } };
  const { exports } = await WebAssembly.instantiate(module, imports);
  const stars = exports.stars_address();
  const arrays = Array.from({ length: 10 }, (_, k) => new Float32Array(memory.buffer, stars + k * ARRAY, ARRAY / 4));
  const pulls = arrays.slice(4, 7);
  const picture = new Uint8Array(memory.buffer, exports.picture_address(), 1280 * 720 * 4);
  const canvas = new ImageData(1280, 720);

  // Without the server's two headers a page may not hand its memory to another thread, and has to do with one.
  const asked = Number(new URLSearchParams(location.search).get("threads")) || navigator.hardwareConcurrency;
  const threads = crossOriginIsolated ? asked : 1;
  await Promise.all(Array.from({ length: threads - 1 }, () => startHelper(module, memory)));

  /**
   * Opens the graphics chip, or does without. A chip that cannot be opened is no reason to have no picture: the other
   * gears do not need it. The browser's reason goes to the console.
   * @param {"high-performance" | "low-power"} preference which chip to ask for.
   * @returns {Promise<Awaited<ReturnType<typeof openGpu>>>} the chip, or null.
   */
  async function open(preference) {
    try {
      return await openGpu(memory, stars, preference);
    } catch (error) {
      console.error(error);
      return null;
    }
  }
  let preference = wanted.preference, gpu = await open(preference);

  /** How each gear computes all pulls. The ones that wait in between return their own time. */
  const gears = [
    (count) => alone(exports.pull_one, count),
    (count) => alone(exports.pull_four, count),
    (count) => exports.pull_all(count, threads - 1),
    (count) => gpu.pull(count),
  ];
  /** Tells the page what runs in each gear, or why a gear is missing. */
  const introduce = () => postMessage({
    gears: [
      { note: "one core" },
      { note: relaxed ? "one core, relaxed SIMD" : "one core, four stars at a time" },
      crossOriginIsolated
        ? { note: `${threads} threads with SIMD`, missing: threads < 2 && "This computer has one core" }
        : { missing: "The server did not send the two headers" },
      gpu ? { note: gpu.name } : { missing: "This browser offers no graphics chip" },
    ],
  });
  introduce();

  for (let step = ENCORE, count = 0, gear = -1; ; step++) {
    const changed = gear !== wanted.gear || count !== wanted.count || preference !== wanted.preference;
    if (step === ENCORE || count !== wanted.count) {
      count = wanted.count;
      step = 0;
      scatter(arrays, count);
    }
    if (preference !== wanted.preference) {
      preference = wanted.preference;
      const other = await open(preference);
      if (other) {
        gpu.close();
        gpu = other;
      }
      introduce();
    }
    gear = wanted.gear;

    const turn = step * 0.0012, lean = 0.45, zoom = 175;
    exports.draw(count, 0.45 * Math.sqrt(16384 / count),
      zoom * Math.cos(turn), 0, zoom * Math.sin(turn),
      zoom * Math.sin(turn) * Math.sin(lean), zoom * Math.cos(lean), -zoom * Math.cos(turn) * Math.sin(lean));
    canvas.data.set(picture);                                     // a canvas takes no shared memory, but a copy of it
    context.putImageData(canvas, 0, 0);

    // Two gears that disagree would be two simulations. So after every change, second gear computes the pulls as well.
    let expected;
    if (changed) {
      await gears[1](count);
      expected = pulls.map((array) => array.slice(0, count));
    }
    const started = performance.now();
    const ms = await gears[gear](count) ?? performance.now() - started;
    const off = expected && difference(pulls, expected, count);
    exports.move(count);
    postMessage({ gear, count, ms, off });
    await new Promise(requestAnimationFrame);
    // Nobody looks: in a frame that is scrolled away, every core would work for nothing.
    while (!wanted.seen) await new Promise((resolve) => setTimeout(resolve, 200));
  }
}

run().catch((error) => postMessage({ failed: String(error) }));
