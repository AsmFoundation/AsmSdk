// painter.js - the worker behind the picture on the page about Silk. It does what silk.cs does: finds the shape's
// edges, lets the engine (orbit.wasm, from samples/Silk/Orbit/orbit.wasm.s) throw points at it, and turns the counts
// into light. The difference is that it shows every step, and starts over when the shape changes.
//
// From the page: { canvas } once; { shape, inks, moving, chosen } for another shape; { seen } when the figure comes and goes.
// To the page:   { points, lit } after every picture: how many were thrown, and on how many pixels they fell; { error }
//                when it cannot run.

/** The picture is finished after this many points, as silk.png is. Nothing runs from then on. */
const ENOUGH = 1e9;
/** Milliseconds of each picture that go to the engine. The rest of a sixtieth is for painting. */
const BUSY = 10;

let pen, wanted, seen = false, wake = () => { };
onmessage = ({ data }) => {
  if (data.canvas) pen = data.canvas.getContext("2d");
  if (data.shape) wanted = data;
  if (data.seen !== undefined) seen = data.seen;
  wake();
};

/**
 * Finds the edges of a shape with a short walk, so that it fills the picture.
 * @param {number[]} shape a, b, c and d.
 * @param {number} width The picture's width.
 * @param {number} height And its height.
 * @returns {{view: number[], tall: boolean}} `view`: pixels per unit, and the pixel of the origin, across and down.
 */
function fit([a, b, c, d], width, height) {
  let x = 0.1, y = 0.1, left = 9, right = -9, top = 9, bottom = -9;
  for (let i = 0; i < 30000; i++) {
    const next = Math.sin(a * y) + c * Math.cos(a * x);
    y = Math.sin(b * x) + d * Math.cos(b * y);
    x = next;
    if (i < 100) continue;                    // it starts beside the shape and falls onto it
    if (x < left) left = x; if (x > right) right = x;
    if (y < top) top = y; if (y > bottom) bottom = y;
  }
  // Some shapes shrink to a point. They are not blown up without end.
  const scale = 0.92 * Math.min(width / Math.max(right - left, 0.2), height / Math.max(bottom - top, 0.2));
  return { view: [scale, (width - scale * (left + right)) / 2, (height - scale * (top + bottom)) / 2], tall: bottom - top > right - left };
}

/**
 * Makes the table that turns a count into a color. A logarithm, or a few bright lines would drown the rest.
 * @param {number} mean How many points a pixel has on average.
 * @param {number[][]} inks Colors from dark to light, each as red, green and blue.
 * @returns {Uint32Array} A pixel for each count, up to the brightest that is still told apart.
 */
function lights(mean, inks) {
  const table = new Uint32Array(Math.ceil(70 * mean) + 2);
  for (let count = 0; count < table.length; count++) {
    const light = Math.min(Math.log(1 + 2.2 * count / mean) / Math.log(1 + 2.2 * 70), 1) ** 1.15 * (inks.length - 1);
    const ink = Math.min(Math.floor(light), inks.length - 2), part = light - ink;
    const [r, g, b] = inks[ink].map((from, i) => from + (inks[ink + 1][i] - from) * part);
    table[count] = 0xff000000 | b << 16 | g << 8 | r;
  }
  return table;
}

/** Loads the engine and paints for as long as there is something to add. */
async function paint() {
  const { instance: { exports } } = await WebAssembly.instantiateStreaming(fetch(new URL("orbit.wasm", import.meta.url)));
  const { memory, orbit_run } = exports;
  while (!pen) await new Promise((resolve) => { wake = resolve; });
  const { width, height } = pen.canvas, pixels = width * height;
  // Behind the module's own memory: the shape (7 floats), the walks (16 floats) and the counters.
  const shapeAt = memory.grow(Math.ceil((128 + pixels * 4) / 65536)) * 65536, pointsAt = shapeAt + 32, countsAt = shapeAt + 128;
  const input = new Float32Array(memory.buffer, shapeAt, 7), points = new Float32Array(memory.buffer, pointsAt, 16);
  const counts = new Uint32Array(memory.buffer, countsAt, pixels);
  const picture = new ImageData(width, height), out = new Uint32Array(picture.data.buffer);
  points.set(Array.from(points, () => Math.random() - 0.5));

  let shown, total = 0, held = 0, steps = 50000, view, lying = false;
  /** The same shape on its side: the two formulas change places. */
  const lay = ([a, b, c, d]) => (lying ? [b, a, d, c] : [a, b, c, d]);
  for (; ;) {
    while (!seen || !wanted || (shown === wanted && total >= ENOUGH)) await new Promise((resolve) => { wake = resolve; });
    if (shown !== wanted) {
      const before = shown;
      // A tall shape lies down, as in silk.png, when it is chosen. While somebody pulls at it, it stays as it is.
      if (!before || wanted.chosen) {
        lying = false;
        lying = fit(wanted.shape, width, height).tall;
      }
      const form = lay(wanted.shape), target = fit(form, width, height).view;
      shown = wanted;
      total = 0;
      if (shown.moving && before) {
        // Half of the old picture stays, so that the shape flows. Its frame follows a little behind, and does not jump.
        for (let i = 0; i < pixels; i++) counts[i] >>= 1;
        held /= 2;
        view = view.map((v, i) => v + (target[i] - v) * 0.35);
      } else {
        counts.fill(0);
        held = 0;
        view = target;
      }
      input.set([...form, ...view]);
      orbit_run(countsAt, shapeAt, pointsAt, 64n, width, height);     // onto the new shape
    }
    const begun = performance.now();
    orbit_run(countsAt, shapeAt, pointsAt, BigInt(steps), width, height);
    const ms = performance.now() - begun;
    total += steps * 8;
    held += steps * 8;
    steps = Math.max(1000, Math.min(2e6, Math.round(steps * Math.min(2, BUSY / Math.max(ms, 0.1)))));

    const table = lights(held / pixels, shown.inks), last = table.length - 1;
    let lit = 0;
    for (let i = 0; i < pixels; i++) {
      const count = counts[i];
      out[i] = table[count < last ? count : last];
      if (count) lit++;
    }
    pen.putImageData(picture, 0, 0);
    postMessage({ points: total, lit });
    await new Promise(requestAnimationFrame);
  }
}
paint().catch((error) => postMessage({ error: String(error) }));
