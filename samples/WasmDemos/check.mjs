// check.mjs - checks the Wasm Demos' kernels under Node, against what each must do, and prints
// one line per check ("ok ..." or "FAIL ..."); exits 1 if any check failed. ExampleTests runs it
// on the modules the build just wrote. Usage:
//   node check.mjs <life.wasm> [<swarm.wasm>] [<ray.wasm>] [<galaxy.wasm>] [<cloth.wasm>] [<fluid.wasm>]
// (a module given as "-" is skipped). The modules export only the demo interface (demo.map), so
// the checks reach the kernels' state through the memory, at the addresses the layout of each
// .wasm.s gives: the BSS keeps its declaration order (wasm-ld places one object's .bss in order),
// which the first Life check confirms before the others rely on it.
import { readFileSync } from 'node:fs';

let failures = 0;
/**
 * Records one check.
 * @param {boolean} ok whether it held.
 * @param {string} what what was checked.
 */
function check(ok, what) {
  console.log(`${ok ? 'ok' : 'FAIL'} ${what}`);
  if (!ok) failures++;
}

/**
 * Instantiates a demo module from a file (it imports nothing).
 * @param {string} path the .wasm file.
 * @returns {Promise<WebAssembly.Exports>} its exports.
 */
async function load(path) {
  const { instance } = await WebAssembly.instantiate(readFileSync(path), {});
  return instance.exports;
}

/** The Life board's side, in cells (life.wasm.s: 8192 rows of 1,024 bytes, one bit a cell). */
const LIFE_N = 8192;

/**
 * Steps the 8192 x 8192 torus one generation with Conway's rule, cell by cell: the reference the
 * bit-sliced kernel is compared with.
 * @param {Uint8Array} a the board, one byte per cell (0 or 1), row-major.
 * @returns {Uint8Array} the next generation.
 */
function lifeReference(a) {
  const N = LIFE_N, b = new Uint8Array(N * N);
  for (let y = 0; y < N; y++) {
    const ym = ((y + N - 1) & (N - 1)) * N, y0 = y * N, yp = ((y + 1) & (N - 1)) * N;
    for (let x = 0; x < N; x++) {
      const xm = (x + N - 1) & (N - 1), xp = (x + 1) & (N - 1);
      const n = a[ym + xm] + a[ym + x] + a[ym + xp] + a[y0 + xm] + a[y0 + xp] + a[yp + xm] + a[yp + x] + a[yp + xp];
      b[y0 + x] = (n === 3 || (n === 2 && a[y0 + x] === 1)) ? 1 : 0;
    }
  }
  return b;
}

/**
 * The Life kernel: its layout, its rule on known patterns and on a random board (against the
 * reference, wrap-around included), and its drawing.
 * @param {string} path life.wasm.
 */
async function checkLife(path) {
  const m = await load(path);
  const frame = m.demo_init(960, 540);
  check(frame > 0, `life: demo_init(960, 540) returns the frame (${frame})`);
  check(m.demo_init(3841, 2160) === 0 && m.demo_init(3840, 2161) === 0, 'life: a frame larger than 3840 x 2160 is refused');
  m.demo_init(960, 540);
  // The layout of life.wasm.s's BSS: board_a (8 MiB), board_b (8 MiB), palette (272 bytes),
  // state; all 16-aligned, so the state's address (demo_state) gives the others. The frame lives
  // past them, in memory the module grew for it.
  const N = LIFE_N, ROW = N / 8, BOARD = N * ROW;
  const state = m.demo_state(), boardA = state - 272 - 2 * BOARD;
  /**
   * The module's memory as bytes. A new view each time: the kernel never grows its memory, but
   * a view must not outlive a grow.
   * @returns {Uint8Array} the bytes.
   */
  const mem = () => new Uint8Array(m.memory.buffer);
  /**
   * The module's memory for little-endian word reads.
   * @returns {DataView} the view.
   */
  const view = () => new DataView(m.memory.buffer);
  check(view().getUint32(state, true) === boardA && frame >= state + 64 && view().getUint32(state + 52, true) === frame,
    'life: the layout is board_a, board_b, palette, state, and the frame past them');
  /**
   * The current board's address (state+0), which demo_frame swaps between the two boards.
   * @returns {number} the address.
   */
  const current = () => view().getUint32(state, true);
  /**
   * Unpacks a board: bit x & 7 of byte y * 1024 + x / 8 is cell (x, y) (cell i = y * 8192 + x is
   * bit i & 7 of byte i >> 3, since a row is 8192 / 8 bytes).
   * @param {number} board the board's address.
   * @returns {Uint8Array} one byte per cell, row-major.
   */
  const cellsOf = (board) => {
    const bits = mem().subarray(board, board + BOARD), cells = new Uint8Array(N * N);
    for (let i = 0; i < cells.length; i++) cells[i] = (bits[i >> 3] >> (i & 7)) & 1;
    return cells;
  };
  /**
   * Brings one cell to life, directly in the board's memory.
   * @param {number} board the board's address.
   * @param {number} x the cell's column (0..8191).
   * @param {number} y its row (0..8191).
   */
  const setCell = (board, x, y) => { mem()[board + y * ROW + (x >> 3)] |= 1 << (x & 7); };

  // A random board (demo_init's soup): three generations against the reference, every cell.
  let ref = cellsOf(current());
  const density = ref.reduce((s, c) => s + c, 0) / ref.length;
  check(density > 0.35 && density < 0.40, `life: the soup holds 3/8 of the cells (${density.toFixed(4)})`);
  for (let g = 1; g <= 3; g++) {
    const work = m.demo_frame();
    ref = lifeReference(ref);
    const got = cellsOf(current());
    let diff = 0;
    for (let i = 0; i < got.length; i++) if (got[i] !== ref[i]) diff++;
    check(diff === 0 && work === N * N, `life: generation ${g} of the soup equals the reference (${diff} cells differ, work ${work})`);
  }

  // A glider across the corner where the board wraps: after 4 generations it is the same shape,
  // one cell right and one down, now straddling the edges.
  m.demo_command(2);
  check(cellsOf(current()).every((c) => c === 0), 'life: demo_command(2) clears the board');
  const glider = [[1, 0], [2, 1], [0, 2], [1, 2], [2, 2]];
  for (const [x, y] of glider) setCell(current(), (N - 2 + x) & (N - 1), (N - 2 + y) & (N - 1));
  for (let g = 0; g < 4; g++) m.demo_frame();
  const after = cellsOf(current());
  const expected = new Set(glider.map(([x, y]) => (((N - 1 + y) & (N - 1)) * N) + ((N - 1 + x) & (N - 1))));
  let ok = after.reduce((s, c) => s + c, 0) === 5;
  for (const i of expected) ok = ok && after[i] === 1;
  check(ok, 'life: a glider moves one cell right and down every 4 generations, across the wrap');

  // A blinker: period 2, and the pause command stops it.
  m.demo_command(2);
  for (const x of [100, 101, 102]) setCell(current(), x, 200);
  m.demo_frame();
  let c = cellsOf(current());
  check(c[199 * N + 101] && c[200 * N + 101] && c[201 * N + 101] && !c[200 * N + 100], 'life: a blinker turns vertical');
  m.demo_command(3);
  check(m.demo_frame() === 0, 'life: paused, demo_frame steps nothing');
  m.demo_command(3);
  m.demo_frame();
  c = cellsOf(current());
  check(c[200 * N + 100] && c[200 * N + 101] && c[200 * N + 102] && !c[199 * N + 101], 'life: and back, horizontal');

  // Drawing: the view's centre is cell (4096, 4096) at frame pixel (480, 270), one pixel per cell.
  m.demo_command(2);
  setCell(current(), N / 2, N / 2);
  m.demo_command(3);
  m.demo_frame();
  /**
   * A frame pixel as a little-endian RGBA word (0xAABBGGRR).
   * @param {number} x the pixel's column.
   * @param {number} y its row.
   * @returns {number} the word.
   */
  const px = (x, y) => view().getUint32(frame + (y * 960 + x) * 4, true);
  check(px(480, 270) === 0xFF2E2F06 && px(481, 270) === 0xFFFFFFFF, 'life: a live cell is ink (#062f2e) on white, at the centre pixel');
  m.demo_theme(1);
  m.demo_frame();
  check(px(480, 270) === 0xFF8CEA3E && px(481, 270) === 0xFF1C1915, 'life: dark theme, mint on #15191c');
  m.demo_theme(0);
  m.demo_pointer(10, 10, 2);
  m.demo_frame();
  check(px(10, 10) === 0xFF2E2F06 && px(11, 11) === 0xFF2E2F06 && px(12, 12) === 0xFFFFFFFF, 'life: the secondary button draws a 3 x 3 block under the pointer');
  m.demo_pointer(100, 100, 1);
  m.demo_pointer(110, 100, 1);
  m.demo_frame();
  check(px(490, 270) === 0xFF2E2F06, 'life: a drag with the main button pans the view (10 pixels right)');
  m.demo_wheel(490, 270, -1);
  m.demo_frame();
  check(px(490, 270) === 0xFF2E2F06 && px(491, 270) === 0xFF2E2F06 && px(492, 270) === 0xFFFFFFFF, 'life: the wheel zooms in at the pointer (2 pixels per cell)');
  for (let i = 0; i < 5; i++) m.demo_wheel(490, 270, 1);
  m.demo_frame();
  check(view().getUint32(state + 12, true) === -3 >>> 0, 'life: zooming out stops at 8 cells per pixel');

  // Full screen at the screen's own pixels (round 6): demo_resize keeps the board, the zoom and the
  // view's centre, so a larger frame shows more of the board, a cell still one pixel at zoom 0.
  if (!view().getInt32(state + 36, true)) m.demo_command(3);   // paused: the cells stay as set
  m.demo_command(2);
  view().setInt32(state + 12, 0, true);
  view().setFloat32(state + 16, N / 2, true);
  view().setFloat32(state + 20, N / 2, true);
  setCell(current(), N / 2, N / 2);
  setCell(current(), N / 2 + 900, N / 2 + 500);   // off the page's 960 x 540 view, on 1920 x 1080's
  const boardBefore = mem().slice(current(), current() + BOARD);
  const big = m.demo_resize(1920, 1080);
  m.demo_frame();
  /**
   * A pixel of the 1920 x 1080 frame.
   * @param {number} x the column.
   * @param {number} y the row.
   * @returns {number} the RGBA word.
   */
  const bigPx = (x, y) => view().getUint32(big + (y * 1920 + x) * 4, true);
  const ink = 0xFF2E2F06, paper = 0xFFFFFFFF;
  check(big > 0 && view().getInt32(state + 4, true) === 1920 && view().getInt32(state + 8, true) === 1080
    && bigPx(960, 540) === ink && bigPx(961, 540) === paper,
    "life: demo_resize(1920, 1080) keeps the view: its centre cell is at the larger frame's centre pixel");
  check(bigPx(960 + 900, 540 + 500) === ink && mem().slice(current(), current() + BOARD).every((b, i) => b === boardBefore[i]),
    "life: a cell 900 x 500 from the centre, off the page's frame, shows on the larger one; the board is untouched");
  m.demo_pointer(1500, 800, 2);
  m.demo_pointer(1500, 800, 0);
  m.demo_frame();
  check(bigPx(1500, 800) === ink && bigPx(1501, 801) === ink, 'life: on the larger frame the secondary button draws under the pointer');
  check(m.demo_resize(3841, 2160) === 0 && m.demo_resize(0, 100) === 0 && view().getInt32(state + 4, true) === 1920,
    'life: demo_resize refuses 3841 x 2160 and an empty frame, and keeps its size');
  const back = m.demo_resize(960, 540);
  m.demo_frame();
  check(back === frame && px(480, 270) === ink && px(481, 270) === paper,
    'life: back at 960 x 540 the frame is where it was, the centre cell at its centre pixel');
}

/**
 * One step of the swarm's physics in single precision, operation by operation as swarm.wasm.s
 * does it (JavaScript computes in double and Math.fround rounds each result to f32, which gives
 * exactly the f32 result for +, -, *, / and the comparisons), on arrays of the module's layout.
 * @param {Float32Array} x the x positions (updated in place); y, vx, vy likewise.
 * @param {Float32Array} y the y positions.
 * @param {Float32Array} vx the x velocities.
 * @param {Float32Array} vy the y velocities.
 * @param {number} ax the attractor's x (an f32 value).
 * @param {number} ay its y.
 * @param {number} k the strength (60 pulls, -90 pushes).
 * @param {number} w the frame's width.
 * @param {number} h its height.
 */
function swarmReference(x, y, vx, vy, ax, ay, k, w, h) {
  const f = Math.fround, damp = f(0.993);
  for (let i = 0; i < x.length; i++) {
    const dx = f(ax - x[i]), dy = f(ay - y[i]);
    const s = f(k / f(f(f(dx * dx) + f(dy * dy)) + 900));
    let nvx = f(f(vx[i] + f(dx * s)) * damp), nvy = f(f(vy[i] + f(dy * s)) * damp);
    const nx = f(x[i] + nvx), ny = f(y[i] + nvy);
    if (nx < 0 || nx >= w) nvx = -nvx;
    if (ny < 0 || ny >= h) nvy = -nvy;
    x[i] = Math.min(Math.max(nx, 0), w - 1);
    y[i] = Math.min(Math.max(ny, 0), h - 1);
    vx[i] = nvx;
    vy[i] = nvy;
  }
}

/**
 * The density one particle adds at a count, as swarm.wasm.s's set_count works it out in f32:
 * 18 * sqrt(120,000 / count), the division, the square root and the product each rounded to f32
 * (correctly rounded in double, then once to f32, which is the f32 result for / and sqrt).
 * @param {number} count the particle count.
 * @returns {number} the f32 value the module stores.
 */
function swarmShare(count) {
  const f = Math.fround;
  return f(f(Math.sqrt(f(120000 / count))) * 18);
}

/**
 * The swarm kernel: the scattered start, one step against the f32-exact reference (pointer
 * attractor), the figure of eight (its sine and cosine, to the polynomial's precision), the
 * push, the density and the colours, then the particle counts the page offers (240,000 and
 * 500,000, and back), each stepped against the reference, the commands it must ignore, and the
 * wheel's pull (1.15 a notch, 15 to 240), pulled and pushed steps against the reference.
 * @param {string} path swarm.wasm.
 */
async function checkSwarm(path) {
  const m = await load(path);
  const W = 960, H = 540, N = 120000, STRIDE = 2000000;
  const frame = m.demo_init(W, H);
  check(frame > 0 && m.demo_init(962, 540) === 0, 'swarm: demo_init takes 960 x 540, refuses a width that is not a multiple of 4');
  m.demo_init(W, H);
  // The layout of swarm.wasm.s's BSS: pos_x, pos_y, vel_x, vel_y (2,000,000 bytes each: room for
  // 500,000 particles), colours (1 KiB), state (+36 the count, +56 the density a particle adds,
  // +72 the density's address); the state's address (demo_state) gives the others. The frame and
  // the density (one f32 a pixel) live past them, in memory the module grew for them.
  const state = m.demo_state(), colours = state - 1024, posX = colours - 4 * STRIDE;
  const density = new DataView(m.memory.buffer).getUint32(state + 72, true);
  check(new DataView(m.memory.buffer).getUint32(state + 68, true) === frame && density === frame + W * H * 4,
    'swarm: the layout is the particles, colours, state; the frame and the density past them');
  /**
   * The four particle arrays, as views into the module's memory.
   * @param {number} [n] how many particles to view (the default count unless given).
   * @returns {Float32Array[]} x, y, vx, vy.
   */
  const arrays = (n = N) => [0, 1, 2, 3].map((i) => new Float32Array(m.memory.buffer, posX + i * STRIDE, n));
  const R = Math.fround(Math.fround(540) * Math.fround(0.42));
  /**
   * Whether particles first..end-1 are where scatter_range puts them: on the ring around the
   * centre, moving round it at 1.4 pixels a frame.
   * @param {number} first the first particle.
   * @param {number} end one past the last.
   * @returns {boolean} true when all of them are.
   */
  const onRing = (first, end) => {
    const [x, y, vx, vy] = arrays(end);
    for (let i = first; i < end; i++) {
      const r = Math.hypot(x[i] - W / 2, y[i] - H / 2);
      if (r > R + 0.01 || r < R * 0.07 - 0.01 || Math.abs(Math.hypot(vx[i], vy[i]) - 1.4) >= 1e-4) return false;
    }
    return true;
  };
  let [x, y, vx, vy] = arrays();
  check(onRing(0, N), 'swarm: scattered on the ring around the centre, each moving round it at 1.4 pixels a frame');

  // One step towards the pointer, against the reference, bit for bit.
  const rx = Float32Array.from(x), ry = Float32Array.from(y), rvx = Float32Array.from(vx), rvy = Float32Array.from(vy);
  m.demo_pointer(300, 200, 0);
  check(m.demo_frame() === N, 'swarm: demo_frame moves 120,000 particles');
  swarmReference(rx, ry, rvx, rvy, 300, 200, 60, W, H);
  [x, y, vx, vy] = arrays();
  let diff = 0;
  for (let i = 0; i < N; i++) if (x[i] !== rx[i] || y[i] !== ry[i] || vx[i] !== rvx[i] || vy[i] !== rvy[i]) diff++;
  check(diff === 0, `swarm: one step towards the pointer equals the f32 reference, bit for bit (${diff} particles differ)`);

  // The push (main button): k = -90.
  m.demo_pointer(300, 200, 1);
  m.demo_frame();
  swarmReference(rx, ry, rvx, rvy, 300, 200, -90, W, H);
  [x, y, vx, vy] = arrays();
  diff = 0;
  for (let i = 0; i < N; i++) if (x[i] !== rx[i] || vx[i] !== rvx[i]) diff++;
  check(diff === 0, `swarm: with the main button down the swarm is pushed away, as the reference says (${diff} differ)`);

  // The figure of eight (no pointer): frame 3 aims at (480 + cos(0.033) * 288, 270 + sin(0.066) * 151.2).
  m.demo_pointer(-1, -1, 0);
  m.demo_frame();
  const ax = Math.fround(480 + Math.fround(Math.cos(Math.fround(0.033)) * 288));
  const ay = Math.fround(270 + Math.fround(Math.sin(Math.fround(0.066)) * Math.fround(151.2)));
  swarmReference(rx, ry, rvx, rvy, ax, ay, 60, W, H);
  [x, y, vx, vy] = arrays();
  let worst = 0;
  for (let i = 0; i < N; i++) worst = Math.max(worst, Math.abs(vx[i] - rvx[i]), Math.abs(vy[i] - rvy[i]));
  check(worst < 1e-3, `swarm: without a pointer it follows the figure of eight: sin_poly agrees with Math.sin (velocities within ${worst.toExponential(1)})`);

  // The density and the colours: the frame shows what the density says.
  const dens = new Float32Array(m.memory.buffer, density, W * H), pal = new Uint32Array(m.memory.buffer, colours, 256);
  const px = new Uint32Array(m.memory.buffer, frame, W * H);
  let colourOk = true, busy = 0;
  for (let i = 0; i < W * H; i += 7) {
    colourOk = colourOk && px[i] === pal[Math.min(255, Math.trunc(dens[i]))];
    if (dens[i] > 0) busy++;
  }
  check(colourOk && busy > 1000, `swarm: each pixel's colour is the density's (${busy} sampled pixels touched)`);
  check(pal[0] === 0xFFFFFFFF && pal[255] === 0xFF2E2F06, 'swarm: the light colours run from white to ink (#062f2e)');
  m.demo_theme(1);
  check(pal[0] === 0xFF1C1915 && pal[255] === 0xFFF4F5F2 && pal[85] === 0xFF6D7006, 'swarm: the dark ones from #15191c through teal and mint to #f2f5f4');
  m.demo_command(3);
  check(m.demo_frame() === 0, 'swarm: paused, demo_frame moves nothing');
  m.demo_command(3);

  // The page's particle counts: each one a command of its own (the count itself).
  const view = () => new DataView(m.memory.buffer);
  check(view().getInt32(state + 36, true) === N && view().getFloat32(state + 56, true) === 18,
    'swarm: demo_init starts at 120,000 particles, each adding 18 to the density (the page then sends its choice)');
  m.demo_pointer(300, 200, 0);
  for (const count of [240000, 500000]) {
    const before = view().getInt32(state + 36, true);
    const kept = arrays(before).map((a) => Float32Array.from(a));
    m.demo_command(count);
    const now = arrays(before);
    const untouched = kept.every((a, k) => a.every((v, i) => Object.is(v, now[k][i])));
    check(view().getInt32(state + 36, true) === count && view().getFloat32(state + 56, true) === swarmShare(count) && untouched && onRing(before, count),
      `swarm: ${count.toLocaleString('en-US')} particles: the swarm stays, the newcomers are scattered on the ring, each adds ${swarmShare(count).toFixed(3)}`);
    // One step of all of them against the reference, and the density they add: with the fade by
    // 0.78 applied first, the image's total grows by count * share (each particle lands on one
    // pixel, clamped into the frame).
    const dens = new Float32Array(m.memory.buffer, density, W * H);
    let total = 0;
    for (const d of dens) total += d;
    const [rx, ry, rvx, rvy] = arrays(count).map((a) => Float32Array.from(a));
    check(m.demo_frame() === count, `swarm: demo_frame moves ${count.toLocaleString('en-US')} particles`);
    swarmReference(rx, ry, rvx, rvy, 300, 200, 60, W, H);
    [x, y, vx, vy] = arrays(count);
    diff = 0;
    for (let i = 0; i < count; i++) if (x[i] !== rx[i] || y[i] !== ry[i] || vx[i] !== rvx[i] || vy[i] !== rvy[i]) diff++;
    check(diff === 0, `swarm: one step of ${count.toLocaleString('en-US')} particles equals the f32 reference, bit for bit (${diff} differ)`);
    let after = 0;
    for (const d of new Float32Array(m.memory.buffer, density, W * H)) after += d;
    const expected = total * Math.fround(0.78) + count * swarmShare(count);
    check(Math.abs(after - expected) <= expected * 1e-4,
      `swarm: at ${count.toLocaleString('en-US')} each frame adds count * share to the density (${after.toFixed(0)} against ${expected.toFixed(0)})`);
  }
  // Back to 120,000: the particles past it stay where they were, undrawn and unmoved.
  const rest = arrays(500000).map((a) => Float32Array.from(a.subarray(N)));
  m.demo_command(N);
  check(m.demo_frame() === N && view().getFloat32(state + 56, true) === 18, 'swarm: back at 120,000, demo_frame moves 120,000, each adding 18 again');
  const tail = arrays(500000).map((a) => a.subarray(N));
  check(rest.every((a, k) => a.every((v, i) => Object.is(v, tail[k][i]))), 'swarm: the particles a smaller count drops are not moved');
  // Growing again scatters the newcomers anew, wherever the dropped ones had got to.
  m.demo_command(240000);
  check(onRing(N, 240000), 'swarm: growing again scatters the particles it adds on the ring afresh');
  m.demo_command(N);
  // Commands that are no count: past the arrays' room, not a multiple of 4, too small, negative.
  for (const command of [500004, 240001, 2, 0, -4, 1000000, 2000000]) m.demo_command(command);
  check(view().getInt32(state + 36, true) === N, 'swarm: commands that are no count (500,004, 240,001, 2, 0, -4, and the dropped 1,000,000 and 2,000,000) leave it at 120,000');

  // The wheel (the owner's pick of 2026-12-01, "Scroll pulls harder or softer"): the pull k at
  // state + 60, 60 from demo_init; a notch up (delta < 0) multiplies it by f32(1.15), a notch down
  // by f32(1 / 1.15), kept within 15 to 240; the push is k * -1.5. Each step is the reference's.
  const pull = () => view().getFloat32(state + 60, true);
  const up = hexFloat('0x1.266666p0'), down = hexFloat('0x1.bd37a6p-1');
  check(pull() === 60, 'swarm: the pull starts at 60');
  m.demo_wheel(300, 200, -100);
  const harder = Math.fround(60 * up);
  check(pull() === harder, `swarm: a notch up pulls 1.15 times harder (${harder})`);
  /**
   * Steps the module once with the pointer at (300, 200) and the given buttons, and the reference
   * with the given pull, from the same particles.
   * @param {number} buttons the pointer's buttons (1: the main one, pushing).
   * @param {number} k the pull the reference steps with.
   * @returns {number} how many particles differ, by any field.
   */
  const stepWith = (buttons, k) => {
    const [sx, sy, svx, svy] = arrays().map((a) => Float32Array.from(a));
    m.demo_pointer(300, 200, buttons);
    m.demo_frame();
    swarmReference(sx, sy, svx, svy, 300, 200, k, W, H);
    const [mx, my, mvx, mvy] = arrays();
    let differ = 0;
    for (let i = 0; i < N; i++) if (mx[i] !== sx[i] || my[i] !== sy[i] || mvx[i] !== svx[i] || mvy[i] !== svy[i]) differ++;
    return differ;
  };
  diff = stepWith(0, harder);
  check(diff === 0, `swarm: pulled at the wheel's pull, one step equals the reference, bit for bit (${diff} differ)`);
  diff = stepWith(1, Math.fround(harder * -1.5));
  check(diff === 0, `swarm: pushed at -1.5 times the wheel's pull, one step equals the reference (${diff} differ)`);
  for (let i = 0; i < 40; i++) m.demo_wheel(0, 0, -1);
  const top = pull();
  for (let i = 0; i < 60; i++) m.demo_wheel(0, 0, 1);
  check(top === 240 && pull() === 15, `swarm: the wheel keeps the pull within 15 to 240 (${top}, ${pull()})`);
  m.demo_init(W, H);
  m.demo_wheel(0, 0, 3);
  check(pull() === Math.fround(60 * down), 'swarm: demo_init sets the pull back to 60, and a notch down makes it 60 * f32(1 / 1.15)');

  // Full screen at the screen's own pixels (round 6): demo_resize keeps the swarm and its physics in
  // the page's frame; a particle lands on pixel (trunc(y sy), trunc(x sx)) of the drawn frame and
  // adds its share times sx sy, so the picture is as bright in total, in finer points.
  const pullNow = pull();
  const big = m.demo_resize(1920, 1080);
  const bigDensity = view().getUint32(state + 72, true);
  const [ox, oy, ovx, ovy] = arrays().map((a) => Float32Array.from(a));
  check(big > 0 && view().getInt32(state + 76, true) === 1920 && view().getInt32(state + 80, true) === 1080
    && view().getFloat32(state + 84, true) === 2 && view().getFloat32(state + 88, true) === 2 && view().getFloat32(state + 92, true) === 4
    && new Float32Array(m.memory.buffer, bigDensity, 1920 * 1080).every((d) => d === 0),
    "swarm: demo_resize(1920, 1080) draws at twice the page's size (sx = sy = 2, a share drawn 4 times), the density empty");
  m.demo_pointer(1000, 600, 0);
  check(view().getFloat32(state + 8, true) === 500 && view().getFloat32(state + 12, true) === 300,
    "swarm: the pointer comes in the drawn frame's pixels, halved to the page's: (1000, 600) is (500, 300)");
  m.demo_frame();
  swarmReference(ox, oy, ovx, ovy, 500, 300, pullNow, W, H);
  [x, y, vx, vy] = arrays();
  diff = 0;
  for (let i = 0; i < N; i++) if (x[i] !== ox[i] || y[i] !== oy[i] || vx[i] !== ovx[i] || vy[i] !== ovy[i]) diff++;
  check(diff === 0, `swarm: drawn at 1920 x 1080, the step is still the page's physics, bit for bit (${diff} differ)`);
  // The drawn density: every particle, in order, adds f32(18 * 4) at (trunc(y * 2), trunc(x * 2)).
  const expectBig = new Float32Array(1920 * 1080), drawnShare = Math.fround(18 * 4);
  for (let i = 0; i < N; i++) {
    const p = Math.trunc(Math.fround(y[i] * 2)) * 1920 + Math.trunc(Math.fround(x[i] * 2));
    expectBig[p] = Math.fround(expectBig[p] + drawnShare);
  }
  const gotBig = new Float32Array(m.memory.buffer, bigDensity, 1920 * 1080);
  let densityDiff = 0;
  for (let i = 0; i < expectBig.length; i++) if (gotBig[i] !== expectBig[i]) densityDiff++;
  check(densityDiff === 0, `swarm: the drawn density is the reference's, each particle 72 at its doubled pixel (${densityDiff} of 2,073,600 pixels differ)`);
  const bigPixels = new Uint32Array(m.memory.buffer, big, 1920 * 1080), table = new Uint32Array(m.memory.buffer, colours, 256);
  let colourDiff = 0;
  for (let i = 0; i < 1920 * 1080; i += 3) if (bigPixels[i] !== table[Math.min(255, Math.trunc(gotBig[i]))]) colourDiff++;
  check(colourDiff === 0, `swarm: each drawn pixel takes the colour its density picks (${colourDiff} of the sampled differ)`);
  // A scale that is not whole (2560 / 960): every particle still lands inside the drawn frame, so
  // the density holds all of their shares.
  const odd = m.demo_resize(2560, 1440);
  m.demo_frame();
  const sxOdd = Math.fround(2560 / 960), syOdd = Math.fround(1440 / 540);
  [x, y] = arrays();
  let inside = true;
  for (let i = 0; i < N; i++) inside = inside && Math.fround(x[i] * sxOdd) < 2560 && Math.fround(y[i] * syOdd) < 1440;
  let sum = 0;
  for (const d of new Float32Array(m.memory.buffer, view().getUint32(state + 72, true), 2560 * 1440)) sum += d;
  const oddShare = Math.fround(18 * Math.fround(sxOdd * syOdd));
  check(odd > 0 && inside && Math.abs(sum - N * oddShare) <= N * oddShare * 1e-5,
    `swarm: at 2560 x 1440 (sx = sy = ${sxOdd}) every particle lands inside, the density holding all ${N.toLocaleString('en-US')} shares (${sum.toFixed(0)})`);
  check(m.demo_resize(1922, 1080) === 0 && m.demo_resize(3844, 2160) === 0 && view().getInt32(state + 76, true) === 2560,
    'swarm: demo_resize refuses a width that is not a multiple of 4 and one past 3840, and keeps its size');
  const back = m.demo_resize(W, H);
  check(back === frame && view().getUint32(state + 72, true) === density && view().getFloat32(state + 92, true) === 1,
    "swarm: back at 960 x 540 the frame and the density are where they were, a share drawn once");
}

/**
 * Rounds half to even, as WebAssembly's f32.nearest does (Math.round rounds half up).
 * @param {number} x an f32 value.
 * @returns {number} the nearest integer, ties to even.
 */
function nearestEven(x) {
  const r = Math.round(x);
  return Math.abs(x % 1) === 0.5 ? 2 * Math.round(x / 2) : r;
}

/**
 * ray.wasm.s's sin_poly, operation by operation in f32: x minus the nearest multiple of 2 pi,
 * folded into [-pi/2, pi/2], then the degree-7 polynomial by Horner's rule.
 * @param {number} x an f32 value.
 * @returns {number} sin x as the kernel computes it.
 */
function sinPoly(x) {
  const f = Math.fround;
  const INV2PI = f(1 / (2 * Math.PI)), TWOPI = f(2 * Math.PI), HALFPI = f(Math.PI / 2), PI = f(Math.PI);
  x = f(x - f(nearestEven(f(x * INV2PI)) * TWOPI));
  if (x > HALFPI) x = f(PI - x);
  if (x < -HALFPI) x = f(-PI - x);
  const x2 = f(x * x);
  let a = f(x2 * f(-1 / 5040));
  a = f(f(1 / 120) + a);
  a = f(x2 * a);
  a = f(f(-1 / 6) + a);
  a = f(x2 * a);
  a = f(1 + a);
  return f(x * a);
}

/**
 * The ray kernel's picture, pixel by pixel in f32, in the kernel's order of operations: its
 * camera, its march, its normal, light, soft shadow and colours. The reference the module's last
 * pass (one ray per pixel) is compared with.
 * @param {number} W the frame's width.
 * @param {number} H its height.
 * @param {number} ang the camera's angle.
 * @param {number} dist its distance.
 * @param {boolean} dark the dark colours.
 * @returns {function(number, number): number} the RGBA word of pixel (x, y).
 */
function rayReference(W, H, ang, dist, dark) {
  const f = Math.fround, sqrt = (v) => f(Math.sqrt(v));
  const camx = f(sinPoly(ang) * dist), camy = f(2.4), camz = f(-sinPoly(f(ang + f(Math.PI / 2))) * dist);
  let fx = -camx, fy = f(1 - camy), fz = -camz;
  const len = sqrt(f(f(f(fx * fx) + f(fy * fy)) + f(fz * fz)));
  fx = f(fx / len); fy = f(fy / len); fz = f(fz / len);
  const len2 = sqrt(f(f(fz * fz) + f(fx * fx)));
  const rx = f(fz / len2), rz = f(-fx / len2);
  const ux = f(-rz * fy), uy = f(f(rz * fx) - f(rx * fz)), uz = f(rx * fy);
  const S = [[0, 1, 0, 1], [f(-2.3), f(0.7), f(1.1), f(0.7)], [f(2.1), f(0.6), f(0.9), f(0.6)]];
  const L = [f(-0.5 / Math.sqrt(1.0125)), f(0.8 / Math.sqrt(1.0125)), f(-0.35 / Math.sqrt(1.0125))];
  const sphereColours = [[6, 112, 109], [62, 234, 140], [217, 154, 60]];
  const floorA = dark ? [40, 46, 50] : [226, 231, 233], floorB = dark ? [27, 32, 35] : [243, 245, 246];
  const sky0 = dark ? [21, 25, 28] : [255, 255, 255], sky1 = dark ? [44, 58, 64] : [236, 241, 242];
  const light = dark ? f(0.9) : 1;
  /**
   * |p - c| - r for sphere k, as SPHERE_DIST computes it.
   * @param {number} k the sphere (0..2).
   * @param {number} px the point's x (f32).
   * @param {number} py its y.
   * @param {number} pz its z.
   * @returns {number} the distance.
   */
  const sphere = (k, px, py, pz) => {
    const dx = f(px - S[k][0]), dy = f(py - S[k][1]), dz = f(pz - S[k][2]);
    return f(sqrt(f(f(f(dx * dx) + f(dy * dy)) + f(dz * dz))) - S[k][3]);
  };
  const scale = f(f(1.2) / H);
  return (x, y) => {
    const v = f(f(y - f(H * 0.5)) * scale), u = f(f(x - f(W * 0.5)) * scale);
    let dx = f(f(fx + f(v * ux)) + f(u * rx)), dy = f(fy + f(v * uy)), dz = f(f(fz + f(v * uz)) + f(u * rz));
    const dl = sqrt(f(f(f(dx * dx) + f(dy * dy)) + f(dz * dz)));
    dx = f(dx / dl); dy = f(dy / dl); dz = f(dz / dl);
    let t = 0, mat = -1;
    for (let i = 0; i < 96; i++) {
      const px = f(camx + f(dx * t)), py = f(camy + f(dy * t)), pz = f(camz + f(dz * t));
      let d = py, m = 3;
      for (let k = 0; k < 3; k++) { const e = sphere(k, px, py, pz); if (e < d) { d = e; m = k; } }
      const hit = d < f(t * f(0.001));
      if (hit) mat = m;
      if (hit || t > 40) break;
      t = f(t + d);
    }
    let px = f(camx + f(dx * t)), py = f(camy + f(dy * t)), pz = f(camz + f(dz * t));
    const isPlane = mat === 3, c = mat === 0 ? S[0] : mat === 1 ? S[1] : S[2];
    const nx = isPlane ? 0 : f(f(px - c[0]) / c[3]), ny = isPlane ? 1 : f(f(py - c[1]) / c[3]), nz = isPlane ? 0 : f(f(pz - c[2]) / c[3]);
    const dif = Math.max(0, f(f(f(nx * L[0]) + f(ny * L[1])) + f(nz * L[2])));
    px = f(px + f(nx * f(0.01))); py = f(py + f(ny * f(0.01))); pz = f(pz + f(nz * f(0.01)));
    let sh = 1, st = f(0.02), active = mat >= 0 && (dif > 0 || isPlane);
    for (let i = 0; i < 40 && active; i++) {
      const qx = f(px + f(L[0] * st)), qy = f(py + f(L[1] * st)), qz = f(pz + f(L[2] * st));
      let h = qy;
      for (let k = 0; k < 3; k++) h = Math.min(h, mat === k ? 1000 : sphere(k, qx, qy, qz));
      if (h < f(0.001)) { sh = 0; active = false; break; }
      sh = Math.min(sh, f(f(10 * h) / st));
      st = f(st + h);
      active = st < 12;
    }
    const l = f((isPlane ? f(f(0.55) + f(f(0.45) * sh)) : f(f(0.3) + f(f(f(0.7) * dif) * sh))) * light);
    const checker = ((Math.trunc(Math.floor(px)) + Math.trunc(Math.floor(pz))) & 1) === 1;
    const k = Math.min(Math.max(f(dy * 2), 0), 1);
    let word = 0xFF000000;
    for (let ch = 0; ch < 3; ch++) {
      const base = isPlane ? (checker ? floorA[ch] : floorB[ch]) : sphereColours[mat === 0 ? 0 : mat === 1 ? 1 : 2][ch];
      const out = mat >= 0 ? f(base * l) : f(sky0[ch] + f(f(sky1[ch] - sky0[ch]) * k));
      word |= Math.trunc(out) << (8 * ch);
    }
    return word >>> 0;
  };
}

/**
 * The ray kernel: its passes and their work, the finished picture against the reference (every
 * fourth row, every pixel of it), its coarse first pass, the orbit, the zoom and the themes.
 * @param {string} path ray.wasm.
 */
async function checkRay(path) {
  const m = await load(path);
  const W = 960, H = 540;
  const frame = m.demo_init(W, H);
  check(frame > 0 && m.demo_init(944, 540) === 0, 'ray: demo_init takes 960 x 540, refuses a width that is not a multiple of 32');
  m.demo_init(W, H);
  /**
   * A frame pixel as a little-endian RGBA word.
   * @param {number} x the column.
   * @param {number} y the row.
   * @returns {number} the word.
   */
  const px = (x, y) => new DataView(m.memory.buffer).getUint32(frame + (y * W + x) * 4, true);
  // The first frame's share (about 16,000 rays) finishes the coarse pass (120 x 68 blocks of 8 x 8)
  // and begins the next (240 blocks a row at 4 x 4): below the rows it reached, the coarse
  // blocks are still there, each one colour.
  const first = m.demo_frame();
  const refinedRows = Math.ceil((first - 8160) / 240) * 4;
  let uniform = true;
  for (let by = Math.ceil(refinedRows / 8); by < 67; by++) for (let bx = 0; bx < 120; bx++) {
    const c = px(bx * 8, by * 8);
    for (let k = 1; k < 8; k++) uniform = uniform && px(bx * 8 + k, by * 8 + k) === c;
  }
  check(first >= 8160 && first < 8160 + 32400 && uniform,
    `ray: the first frame draws the coarse pass (8 x 8 blocks of one colour) and starts the next (${first} rays, ${refinedRows} rows refined)`);
  let total = first, frames = 1, work;
  while ((work = m.demo_frame()) !== 0 && frames < 1000) { total += work; frames++; }
  check(total === 8160 + 32400 + 129600 + 518400, `ray: the four passes trace ${total.toLocaleString('en-US')} rays in ${frames} frames, then demo_frame returns 0`);

  const ref = rayReference(W, H, Math.fround(0.6), 6.5, false);
  let diff = 0, compared = 0;
  for (let y = 0; y < H; y += 4) for (let x = 0; x < W; x++) {
    compared++;
    if (ref(x, y) !== px(x, y)) diff++;
  }
  check(diff === 0, `ray: the picture equals the f32 reference renderer, bit for bit (${diff} of ${compared} pixels differ)`);
  check(px(480, 270) !== px(480, 10) && px(480, 10) !== px(480, 530), 'ray: sphere, sky and floor are three different colours at the centre column');
  // The light comes from the upper left: the middle sphere's upper left is its brightest teal.
  const lit = px(440, 230), shaded = px(520, 310);
  check((lit & 255) < 20 && ((lit >> 8) & 255) > 90 && ((shaded >> 8) & 255) < ((lit >> 8) & 255),
    `ray: the middle sphere is teal, lit at its upper left (0x${lit.toString(16)}) and darker at its lower right (0x${shaded.toString(16)})`);

  m.demo_pointer(400, 300, 1);
  m.demo_pointer(440, 300, 1);
  check(m.demo_frame() > 0, 'ray: a drag turns the camera and starts the passes over');
  while (m.demo_frame() !== 0);
  const turned = rayReference(W, H, Math.fround(Math.fround(0.6) + Math.fround(40 * Math.fround(0.01))), 6.5, false);
  diff = 0;
  for (let y = 0; y < H; y += 16) for (let x = 0; x < W; x += 3) if (turned(x, y) !== px(x, y)) diff++;
  check(diff === 0, `ray: after a 40-pixel drag, the picture is the reference's at angle 1.0 (${diff} differ)`);
  m.demo_wheel(480, 270, -1);
  while (m.demo_frame() !== 0);
  const nearer = rayReference(W, H, Math.fround(Math.fround(0.6) + Math.fround(40 * Math.fround(0.01))), Math.fround(6.5 * Math.fround(1 / 1.12)), false);
  diff = 0;
  for (let y = 0; y < H; y += 16) for (let x = 0; x < W; x += 3) if (nearer(x, y) !== px(x, y)) diff++;
  check(diff === 0, `ray: the wheel brings the camera 1.12 times nearer (${diff} differ)`);
  m.demo_command(1);
  m.demo_theme(1);
  while (m.demo_frame() !== 0);
  const darkRef = rayReference(W, H, Math.fround(0.6), 6.5, true);
  diff = 0;
  for (let y = 0; y < H; y += 16) for (let x = 0; x < W; x += 3) if (darkRef(x, y) !== px(x, y)) diff++;
  check(diff === 0, `ray: command 1 brings the first view back, and the dark colours equal the reference's (${diff} differ)`);

  // Full screen at the screen's own pixels (round 6): demo_resize draws the same scene at 1920 x
  // 1080, the camera and the theme kept, every pass over; the frame lives in grown memory.
  const pages = m.memory.buffer.byteLength;
  const big = m.demo_resize(1920, 1080);
  /**
   * A pixel of the 1920 x 1080 frame.
   * @param {number} x the column.
   * @param {number} y the row.
   * @returns {number} the RGBA word.
   */
  const bigPx = (x, y) => new DataView(m.memory.buffer).getUint32(big + (y * 1920 + x) * 4, true);
  total = 0;
  while ((work = m.demo_frame()) !== 0) total += work;
  check(big > 0 && m.memory.buffer.byteLength > pages && total === 32400 + 129600 + 518400 + 2073600,
    `ray: demo_resize(1920, 1080) grows the memory (${pages / 1048576} -> ${m.memory.buffer.byteLength / 1048576} MiB) and the passes trace ${total.toLocaleString('en-US')} rays`);
  const fullRef = rayReference(1920, 1080, Math.fround(0.6), 6.5, true);
  diff = 0;
  compared = 0;
  for (let y = 0; y < 1080; y += 8) for (let x = 0; x < 1920; x += 2) {
    compared++;
    if (fullRef(x, y) !== bigPx(x, y)) diff++;
  }
  check(diff === 0, `ray: at 1920 x 1080 the picture equals the reference's at that size, bit for bit (${diff} of ${compared} differ)`);
  // A 40-pixel drag on the larger frame turns the camera half as far: 0.01 radian per pixel of
  // the page's 960, times 960 / 1920.
  m.demo_pointer(400, 300, 0);
  m.demo_pointer(400, 300, 1);
  m.demo_pointer(440, 300, 1);
  m.demo_pointer(440, 300, 0);
  while (m.demo_frame() !== 0);
  const halfTurn = rayReference(1920, 1080, Math.fround(Math.fround(0.6) + Math.fround(Math.fround(40 * Math.fround(0.01)) * Math.fround(960 / 1920))), 6.5, true);
  diff = 0;
  for (let y = 0; y < 1080; y += 24) for (let x = 0; x < 1920; x += 5) if (halfTurn(x, y) !== bigPx(x, y)) diff++;
  check(diff === 0, `ray: on the 1920-pixel frame a 40-pixel drag turns 0.2 radian, as 20 pixels on the page's (${diff} differ)`);
  const sizeNow = m.memory.buffer.byteLength;
  check(m.demo_resize(1936, 1080) === 0 && m.demo_resize(3872, 2178) === 0 && m.demo_resize(1920, 0) === 0
    && new DataView(m.memory.buffer).getInt32(m.demo_state(), true) === 1920 && m.memory.buffer.byteLength === sizeNow,
    'ray: demo_resize refuses 1936 (not a multiple of 32), 3872 x 2178 (past 3840 x 2160) and an empty frame, and keeps its size');
  // Back to the page's size: the same frame address, the memory as grown, the picture the page's.
  const back = m.demo_resize(W, H);
  m.demo_command(1);
  while (m.demo_frame() !== 0);
  diff = 0;
  for (let y = 0; y < H; y += 16) for (let x = 0; x < W; x += 3) if (darkRef(x, y) !== px(x, y)) diff++;
  check(back === frame && diff === 0, `ray: back at 960 x 540, the frame is where it was and the picture the page's again (${diff} differ)`);
}

/**
 * One step of the galaxy in single precision, as galaxy.wasm.s's accelerations and integrate compute
 * it: for each body, the pull of every body j in lane j mod 4 (dx = p_j - p_i, r2 = ((dx^2 + dy^2)
 * + dz^2) + 0.0025, s = m_j / (r2 sqrt r2), sum += d s), the lanes added (0 + 1) + (2 + 3); then
 * v += a dt and p += v dt with dt = 0.01. Updates the arrays in place.
 * @param {number} n the bodies (a multiple of 4).
 * @param {Float32Array[]} b px, py, pz, vx, vy, vz, mass.
 */
function galaxyReference(n, b) {
  const f = Math.fround, eps = f(0.0025), dt = f(0.01);
  const [px, py, pz, vx, vy, vz, m] = b;
  const acc = [new Float32Array(n), new Float32Array(n), new Float32Array(n)];
  for (let i = 0; i < n; i++) {
    const sx = [0, 0, 0, 0], sy = [0, 0, 0, 0], sz = [0, 0, 0, 0];
    for (let j = 0; j < n; j++) {
      const k = j & 3;
      const dx = f(px[j] - px[i]), dy = f(py[j] - py[i]), dz = f(pz[j] - pz[i]);
      const r2 = f(f(f(f(dx * dx) + f(dy * dy)) + f(dz * dz)) + eps);
      const s = f(m[j] / f(r2 * f(Math.sqrt(r2))));
      sx[k] = f(sx[k] + f(dx * s)); sy[k] = f(sy[k] + f(dy * s)); sz[k] = f(sz[k] + f(dz * s));
    }
    acc[0][i] = f(f(sx[0] + sx[1]) + f(sx[2] + sx[3]));
    acc[1][i] = f(f(sy[0] + sy[1]) + f(sy[2] + sy[3]));
    acc[2][i] = f(f(sz[0] + sz[1]) + f(sz[2] + sz[3]));
  }
  for (let i = 0; i < n; i++) {
    vx[i] = f(vx[i] + f(acc[0][i] * dt)); px[i] = f(px[i] + f(vx[i] * dt));
    vy[i] = f(vy[i] + f(acc[1][i] * dt)); py[i] = f(py[i] + f(vy[i] * dt));
    vz[i] = f(vz[i] + f(acc[2][i] * dt)); pz[i] = f(pz[i] + f(vz[i] * dt));
  }
}

/**
 * The galaxy's first drawn frame after its light was cleared, as galaxy.wasm.s's render draws it: each
 * body with mass projected (yaw about y, pitch about x, orthographic, in f32, the turns from sin_poly),
 * its kind's colour added to 1 or 3 x 3 pixels in body order, each plane's level capped at 255 picking
 * a byte from the tables.
 * @param {object} g W, H, n, the arrays (px, py, pz, m, kind), yaw, pitch, zoom (as drawn: the page's
 *   times s), colours (12 f32), tones (768 bytes), and scale2, what a body's light is drawn times
 *   (s^2; 1 when absent).
 * @returns {Uint32Array} the RGBA pixels.
 */
function galaxyRender(g) {
  const f = Math.fround, HALFPI = f(Math.PI / 2);
  /**
   * cos x as the module computes it, sin_poly(x + pi/2).
   * @param {number} x an f32 angle.
   * @returns {number} its cosine, to the polynomial's precision.
   */
  const cosPoly = (x) => sinPoly(f(x + HALFPI));
  const cy = cosPoly(g.yaw), sy = sinPoly(g.yaw), cp = cosPoly(g.pitch), sp = sinPoly(g.pitch);
  const light = [new Float32Array(g.W * g.H), new Float32Array(g.W * g.H), new Float32Array(g.W * g.H)];
  for (let i = 0; i < g.n; i++) {
    if (!(g.m[i] > 0)) continue;
    const x1 = f(f(cy * g.px[i]) + f(sy * g.pz[i])), z1 = f(f(cy * g.pz[i]) - f(sy * g.px[i]));
    const X = Math.trunc(f(f(f(g.W) * 0.5) + f(g.zoom * x1)));
    const Y = Math.trunc(f(f(f(g.H) * 0.5) - f(g.zoom * f(f(cp * g.py[i]) - f(sp * z1)))));
    const r = g.kind[i] >= 2 ? 1 : 0;
    for (let dy = -r; dy <= r; dy++) {
      for (let dx = -r; dx <= r; dx++) {
        if (X + dx < 0 || X + dx >= g.W || Y + dy < 0 || Y + dy >= g.H) continue;
        const p = (Y + dy) * g.W + X + dx;
        for (let c = 0; c < 3; c++) light[c][p] = f(light[c][p] + f(g.colours[g.kind[i] * 3 + c] * (g.scale2 ?? 1)));
      }
    }
  }
  const out = new Uint32Array(g.W * g.H);
  /**
   * A plane's level as a table index: capped at 255, truncated (f32.min, then trunc_sat).
   * @param {number} v the light.
   * @returns {number} 0..255.
   */
  const level = (v) => Math.trunc(Math.min(v, 255));
  for (let p = 0; p < out.length; p++) {
    out[p] = (g.tones[level(light[0][p])] | g.tones[256 + level(light[1][p])] << 8 | g.tones[512 + level(light[2][p])] << 16 | 0xFF000000) >>> 0;
  }
  return out;
}

/**
 * The galaxy kernel: the two disks it lays out, one step of every body against the f32 reference,
 * the first frame against a reference render, the tone tables of both themes, and the pointer, the
 * wheel, the black holes, the star counts and the encounters.
 * @param {string} path galaxy.wasm.
 */
async function checkGalaxy(path) {
  const m = await load(path);
  const f = Math.fround, W = 960, H = 540;
  const frame = m.demo_init(W, H);
  check(frame > 0 && m.demo_init(962, 540) === 0, 'galaxy: demo_init takes 960 x 540, refuses a width that is not a multiple of 4');
  m.demo_init(W, H);
  // The layout of galaxy.wasm.s's BSS: bodies (11 arrays of 16,416 bytes), tones (768), colours (96:
  // the running set, then the paused one), state (128); the state's address (demo_state) gives the
  // others. The frame and the three light planes live past them, in memory the module grew.
  const state = m.demo_state(), colours = state - 96, tones = colours - 768, bodies = tones - 180576;
  /**
   * A view of the module's memory (made anew: the views of a buffer stay valid only while it does).
   * @returns {DataView} the view.
   */
  const view = () => new DataView(m.memory.buffer);
  /**
   * The body arrays the check reads, as views into the module's memory.
   * @param {number} n how many bodies.
   * @returns {Float32Array[]} px, py, pz, vx, vy, vz, mass.
   */
  const arrays = (n) => [0, 1, 2, 3, 4, 5, 6].map((k) => new Float32Array(m.memory.buffer, bodies + k * 16416, n));
  /**
   * The bodies' kinds (0 galaxy A, 1 galaxy B, 2 a core, 3 a black hole).
   * @param {number} n how many bodies.
   * @returns {Int32Array} the kinds.
   */
  const kinds = (n) => new Int32Array(m.memory.buffer, bodies + 10 * 16416, n);
  const n = view().getInt32(state + 12, true);
  check(view().getInt32(state + 8, true) === 2048 && n === 2056, 'galaxy: demo_init starts with 2,048 stars, 2,056 bodies (the page then sends its choice, 3,072)');
  // The disks: A's 1,228 stars from 0.08 to 1.1 of its core (and a little thickness), B's 820 from
  // 0.06 to 0.8; equal star masses; the black-hole slots empty.
  let [px, py, pz, vx, vy, vz, mass] = arrays(n);
  const kind = kinds(n);
  let disks = mass[0] === 1 && Math.abs(mass[1] - 0.6) < 1e-6 && kind[0] === 2 && kind[1] === 2;
  for (let s = 2; s < 8; s++) disks = disks && mass[s] === 0 && kind[s] === 3;
  for (let i = 8; i < n; i++) {
    const a = kind[i] === 0, core = a ? 0 : 1, na = 1228;
    const r = Math.hypot(px[i] - px[core], py[i] - py[core], pz[i] - pz[core]);
    const [lo, hi] = a ? [0.08, 1.1] : [0.06, 0.8];
    disks = disks && kind[i] === (i < 8 + na ? 0 : 1) && r > lo * 0.99 && r < hi * 1.07 &&
      mass[i] === (a ? f(f(0.15) / na) : f(f(0.08) / (2048 - na)));
  }
  check(disks, 'galaxy: two disks, 1,228 stars from 0.08 to 1.1 around core A, 820 from 0.06 to 0.8 around core B, black-hole slots empty');

  // One step of all 2,056 bodies, against the reference, bit for bit; and the first drawn frame.
  const ref = arrays(n).map((a) => Float32Array.from(a));
  check(m.demo_frame() === n * n, 'galaxy: demo_frame computes 2,056 x 2,056 pairs');
  galaxyReference(n, ref);
  [px, py, pz, vx, vy, vz, mass] = arrays(n);
  let diff = 0;
  for (let i = 0; i < n; i++) if (px[i] !== ref[0][i] || py[i] !== ref[1][i] || pz[i] !== ref[2][i] || vx[i] !== ref[3][i] || vy[i] !== ref[4][i] || vz[i] !== ref[5][i]) diff++;
  check(diff === 0, `galaxy: one step of every body equals the f32 reference, bit for bit (${diff} of 2,056 differ)`);
  const yaw = view().getFloat32(state + 32, true);
  check(yaw === f(f(0.35) + f(0.002)), 'galaxy: the view turns 0.002 a frame on its own');
  const g = { W, H, n, px, py, pz, m: mass, kind: kinds(n), yaw, pitch: view().getFloat32(state + 36, true), zoom: view().getFloat32(state + 40, true),
    colours: new Float32Array(m.memory.buffer, colours, 12), tones: new Uint8Array(m.memory.buffer, tones, 768) };
  const want = galaxyRender(g), got = new Uint32Array(m.memory.buffer, frame, W * H);
  let pixels = 0, lit = 0;
  for (let p = 0; p < want.length; p++) { if (want[p] !== got[p]) pixels++; if (got[p] !== got[0]) lit++; }
  check(pixels === 0 && lit > 1000, `galaxy: the first frame equals a reference render, pixel for pixel (${pixels} differ, ${lit} lit)`);
  // The tables: 255 i / (i + 40), rounded to nearest, on white or over #15191c.
  const t = new Uint8Array(m.memory.buffer, tones, 768);
  let light = true;
  for (let i = 0; i < 256; i++) {
    const c = nearestEven(f(f(i * 255) / f(i + 40)));
    light = light && t[i] === 255 - c && t[256 + i] === 255 - c && t[512 + i] === 255 - c;
  }
  m.demo_theme(1);
  let dark = true;
  for (let i = 0; i < 256; i++) {
    const c = nearestEven(f(f(i * 255) / f(i + 40)));
    dark = dark && t[i] === 21 + c && t[256 + i] === 25 + c && t[512 + i] === 28 + c;
  }
  check(light && dark && got[0] !== 0, 'galaxy: the tone tables, 255 i / (i + 40) taken from white, or added to #15191c');

  // A drag turns the view (0.01 a pixel) and stops its own turn; the wheel zooms 1.12 times.
  m.demo_pointer(100, 100, 1);
  m.demo_pointer(130, 90, 1);
  m.demo_pointer(130, 90, 0);
  const yaw2 = view().getFloat32(state + 32, true), pitch2 = view().getFloat32(state + 36, true);
  check(yaw2 === f(yaw + f(f(130 - 100) * f(0.01))) && pitch2 === f(f(0.75) + f(f(90 - 100) * f(0.01))) && view().getInt32(state + 44, true) === 0,
    'galaxy: a drag turns the view 0.01 a pixel and stops it turning on its own');
  const zoom = view().getFloat32(state + 40, true);
  m.demo_wheel(480, 270, -100);
  check(view().getFloat32(state + 40, true) === f(zoom * f(1.12)), 'galaxy: the wheel towards you zooms in 1.12 times');
  m.demo_wheel(480, 270, 100);
  // The secondary button drops a black hole of mass 0.5 where it is pressed (in the view's plane).
  m.demo_pointer(600, 200, 2);
  m.demo_pointer(600, 200, 0);
  [px, py, pz, , , , mass] = arrays(n);
  const cy2 = sinPoly(f(view().getFloat32(state + 32, true) + f(Math.PI / 2))), sy2 = sinPoly(view().getFloat32(state + 32, true));
  const cp2 = sinPoly(f(view().getFloat32(state + 36, true) + f(Math.PI / 2))), sp2 = sinPoly(view().getFloat32(state + 36, true));
  const z = view().getFloat32(state + 40, true);
  const hx = 480 + z * (cy2 * px[2] + sy2 * pz[2]), hy = 270 - z * (cp2 * py[2] - sp2 * (cy2 * pz[2] - sy2 * px[2]));
  check(mass[2] === 0.5 && Math.abs(hx - 600) < 0.01 && Math.abs(hy - 200) < 0.01, `galaxy: the secondary button drops a black hole of mass 0.5 under the pointer (at ${hx.toFixed(2)}, ${hy.toFixed(2)})`);
  // Pause, counts, encounters, and commands that are none of them. Paused, a frame adds 0.28 of
  // each colour (1 - 0.72), so a still star's light settles at its own colour: the picture keeps
  // its colours instead of turning white (at the full colour it settled at 3.6 times it).
  /**
   * The frame's near-white pixels: every channel above 200 (the dark theme is on).
   * @returns {number} how many.
   */
  const nearWhite = () => {
    const px = new Uint8Array(m.memory.buffer, frame, W * H * 4);
    let w = 0;
    for (let p = 0; p < px.length; p += 4) if (px[p] > 200 && px[p + 1] > 200 && px[p + 2] > 200) w++;
    return w;
  };
  for (let k = 0; k < 120; k++) m.demo_frame();
  const runningWhite = nearWhite();
  m.demo_command(3);
  check(m.demo_frame() === 0, 'galaxy: paused, demo_frame computes nothing');
  for (let k = 0; k < 100; k++) m.demo_frame();
  const pausedWhite = nearWhite(), set = new Float32Array(m.memory.buffer, colours, 24);
  let scaled = true;
  for (let k = 0; k < 12; k++) scaled = scaled && set[12 + k] === f(set[k] * hexFloat('0x1.1eb852p-2'));
  check(scaled && pausedWhite <= runningWhite,
    `galaxy: paused, a frame adds 0.28 of each colour, so the still picture keeps its colours (${pausedWhite} near-white pixels after 100 paused frames, ${runningWhite} running)`);
  m.demo_command(3);
  m.demo_command(1024);
  check(view().getInt32(state + 12, true) === 1032 && m.demo_frame() === 1032 * 1032 && arrays(1032)[6][2] === 0, 'galaxy: 1,024 stars start over with 1,032 bodies, the black holes gone');
  m.demo_command(4096);
  check(view().getInt32(state + 12, true) === 4104, 'galaxy: 4,096 stars, 4,104 bodies');
  for (const c of [60, 4100, 1026, 2, 0, -4]) m.demo_command(c);
  check(view().getInt32(state + 8, true) === 4096, 'galaxy: commands that are no count (60, 4,100, 1,026, 2, 0, -4) leave it at 4,096');
  m.demo_command(7);
  [px, py, pz] = arrays(8);
  check(view().getInt32(state + 28, true) === 7 && pz[0] === 0 && pz[1] === 0 && px[0] < 0 && px[1] > 0, 'galaxy: the head-on encounter puts both cores on one line');
  m.demo_command(6);
  check(view().getInt32(state + 28, true) === 6 && arrays(8)[2][1] > 1.5, 'galaxy: the flyby sets B 2.6 aside');

  // Full screen at the screen's own pixels (round 6): demo_resize keeps the bodies, the view and the
  // page's zoom; the frame is drawn with the zoom times s and each body's light times s^2, so the
  // same galaxy fills the larger frame, as bright in total, in finer points.
  const pageZoom = view().getFloat32(state + 40, true);
  const big = m.demo_resize(1920, 1080);
  check(big > 0 && view().getFloat32(state + 84, true) === 2 && view().getFloat32(state + 88, true) === 4 && view().getFloat32(state + 40, true) === pageZoom,
    "galaxy: demo_resize(1920, 1080) sets s = 2 and s^2 = 4, the page's zoom kept");
  m.demo_frame();
  const nb = view().getInt32(state + 12, true);
  [px, py, pz, , , , mass] = arrays(nb);
  const gb = { W: 1920, H: 1080, n: nb, px, py, pz, m: mass, kind: kinds(nb), yaw: view().getFloat32(state + 32, true), pitch: view().getFloat32(state + 36, true),
    zoom: f(pageZoom * 2), scale2: 4, colours: new Float32Array(m.memory.buffer, colours, 12), tones: new Uint8Array(m.memory.buffer, tones, 768) };
  const wantBig = galaxyRender(gb), gotBig = new Uint32Array(m.memory.buffer, big, 1920 * 1080);
  let bigDiff = 0, bigLit = 0;
  for (let p = 0; p < wantBig.length; p++) { if (wantBig[p] !== gotBig[p]) bigDiff++; if (gotBig[p] !== gotBig[0]) bigLit++; }
  check(bigDiff === 0 && bigLit > 1000, `galaxy: at 1920 x 1080 the first frame equals the reference at the zoom times 2 and the light times 4, pixel for pixel (${bigDiff} differ, ${bigLit} lit)`);
  // A 40-pixel drag on the larger frame turns the view as 20 pixels of the page's: 0.2.
  const yawBefore = view().getFloat32(state + 32, true);
  m.demo_pointer(500, 500, 0);
  m.demo_pointer(500, 500, 1);
  m.demo_pointer(540, 500, 1);
  m.demo_pointer(540, 500, 0);
  check(view().getFloat32(state + 32, true) === f(yawBefore + f(f(40 * f(0.01)) / 2)), 'galaxy: on the larger frame a 40-pixel drag turns the view 0.2, as 20 pixels of the page');
  check(m.demo_resize(1922, 1080) === 0 && m.demo_resize(3844, 2160) === 0 && view().getInt32(state, true) === 1920,
    'galaxy: demo_resize refuses a width that is not a multiple of 4 and one past 3840, and keeps its size');
  const back = m.demo_resize(W, H);
  check(back === frame && view().getFloat32(state + 84, true) === 1 && view().getFloat32(state + 88, true) === 1,
    'galaxy: back at 960 x 540 the frame is where it was, s and s^2 1 again');
}

/**
 * A hex float as llvm-mc reads it, since JavaScript has no such literal: 0x1.ff5b7p-1 is the f32 the
 * kernel writes for 0.99^(1/8). The checks name the module's constants in its own form.
 * @param {string} text the literal: an optional minus, 0x, hex digits, an optional point and more, p, an exponent.
 * @returns {number} its value, exact (an f32 or a double holds it).
 * @throws {Error} the text is not a hex float.
 */
function hexFloat(text) {
  const parts = /^(-?)0x([0-9a-f]+)\.?([0-9a-f]*)p([+-]?\d+)$/i.exec(text);
  if (!parts) throw new Error(`not a hex float: ${text}`);
  const [, sign, whole, fraction, exponent] = parts;
  const value = parseInt(whole + fraction, 16) / 16 ** fraction.length * 2 ** Number(exponent);
  return sign ? -value : value;
}

/**
 * One frame of the cloth's physics in single precision, as cloth.wasm.s's demo_frame computes it after
 * the wind (whose rows and columns the module wrote, read back as given): 24 passes; before passes
 * 0, 3, ... 21 a Verlet substep, then the four constraint sets (horizontal from even columns, from odd
 * columns, vertical from even rows, from odd rows), and after passes 2, 5, ... 23 the ball and the
 * floor. Every constraint, the dummy ones included (the last column's, through the padding point),
 * goes through the same arithmetic, so even a zero's sign comes out as the module's.
 * @param {object} c x, y, z, ox, oy, oz, w, hz, vt: Float32Arrays of 10,560 points, 132 a row.
 * @param {Float32Array} rows the wind on each row (80), times a substep's dt^2.
 * @param {Float32Array} cols its factor on each column (128).
 * @param {number} g the gravity times a substep's dt^2 (f32).
 * @param {number} radius the ball's collision radius (0: no ball).
 */
function clothFrame(c, rows, cols, g, radius) {
  const f = Math.fround, DAMP = f(hexFloat('0x1.ff5b7p-1')), REST = f(hexFloat('0x1.020408p-6')), TEAR = f(hexFloat('0x1.83060cp-5')), TINY = f(hexFloat('0x1.12e0bep-30'));
  /**
   * One distance constraint between points a and b, alive at index al of the array al names.
   * @param {number} a the left (or upper) point.
   * @param {number} b the other.
   * @param {Float32Array} alive hz or vt.
   * @param {number} k the constraint's index there.
   */
  const solve = (a, b, alive, k) => {
    const dx = f(c.x[b] - c.x[a]), dy = f(c.y[b] - c.y[a]), dz = f(c.z[b] - c.z[a]);
    const len = f(Math.sqrt(f(f(f(dx * dx) + f(dy * dy)) + f(dz * dz))));
    if (!(len <= TEAR)) alive[k] = 0;
    const kk = f(alive[k] * f(f(len - REST) / f(len + TINY)));
    const inv = f(1 / Math.max(f(c.w[a] + c.w[b]), 1));
    const ca = f(f(kk * c.w[a]) * inv), cb = f(f(kk * c.w[b]) * inv);
    c.x[a] = f(c.x[a] + f(dx * ca)); c.y[a] = f(c.y[a] + f(dy * ca)); c.z[a] = f(c.z[a] + f(dz * ca));
    c.x[b] = f(c.x[b] - f(dx * cb)); c.y[b] = f(c.y[b] - f(dy * cb)); c.z[b] = f(c.z[b] - f(dz * cb));
  };
  for (let pass = 0; pass < 24; pass++) {
    if (pass % 3 === 0) {
      for (let r = 0; r < 80; r++) {
        for (let j = 0; j < 128; j++) {
          const i = r * 132 + j, x = c.x[i], y = c.y[i], z = c.z[i];
          c.x[i] = f(x + f(f(f(x - c.ox[i]) * DAMP) * c.w[i]));
          c.y[i] = f(y + f(f(f(f(y - c.oy[i]) * DAMP) + g) * c.w[i]));
          c.z[i] = f(z + f(f(f(f(z - c.oz[i]) * DAMP) + f(rows[r] * cols[j])) * c.w[i]));
          c.ox[i] = x; c.oy[i] = y; c.oz[i] = z;
        }
      }
    }
    for (const start of [0, 1]) for (let r = 0; r < 80; r++) for (let j = start; j < 128; j += 2) solve(r * 132 + j, r * 132 + j + 1, c.hz, r * 132 + j);
    for (const first of [0, 1]) for (let r = first; r < 79; r += 2) for (let j = 0; j < 128; j++) solve(r * 132 + j, (r + 1) * 132 + j, c.vt, r * 132 + j);
    if (pass % 3 === 2) {
      const R = f(radius), R2 = f(R * R), FLOOR = f(-0.65);
      for (let r = 0; r < 80; r++) {
        for (let j = 0; j < 128; j++) {
          const i = r * 132 + j, dx = c.x[i], dy = f(c.y[i] + f(0.15)), dz = c.z[i];
          const d2 = f(f(f(f(dx * dx) + f(dy * dy)) + f(dz * dz)) + f(hexFloat('0x1.197998p-40')));
          if (d2 < R2) {
            const s = f(R / f(Math.sqrt(d2)));
            c.x[i] = f(dx * s); c.y[i] = f(f(dy * s) + f(-0.15)); c.z[i] = f(dz * s);
          }
          if (c.y[i] < FLOOR) { c.y[i] = FLOOR; c.oy[i] = FLOOR; c.ox[i] = c.x[i]; c.oz[i] = c.z[i]; }
        }
      }
    }
  }
}

/**
 * The cloth kernel: the sheet it lays out, the wind, one frame of physics against the f32 reference
 * hanging and on the ball (bit for bit, every coordinate and every constraint), pulling, cutting,
 * tearing, the drawing, and the commands.
 * @param {string} path cloth.wasm.
 */
async function checkCloth(path) {
  const m = await load(path);
  const f = Math.fround, W = 960, H = 540;
  const frame = m.demo_init(W, H);
  check(frame > 0 && m.demo_init(962, 540) === 0, 'cloth: demo_init takes 960 x 540, refuses a width that is not a multiple of 4');
  m.demo_init(W, H);
  // The layout of cloth.wasm.s's BSS: cloth (13 arrays of 42,240 bytes), rows (320), cols (512),
  // state (192); the state's address (demo_state) gives the others. The frame and the z-buffer
  // live past them, in memory the module grew for them (their addresses at state + 132 and 136).
  const state = m.demo_state(), cols = state - 512, rows = cols - 320, cloth = rows - 549120;
  const zbuf = new DataView(m.memory.buffer).getUint32(state + 136, true);
  check(new DataView(m.memory.buffer).getUint32(state + 132, true) === frame && zbuf === frame + W * H * 4,
    'cloth: the layout is the cloth, rows, cols, state; the frame and the z-buffer past them');
  /**
   * The cloth's arrays the checks read, as views into the module's memory.
   * @returns {object} x, y, z, ox, oy, oz, w, hz, vt, sx, sy.
   */
  const arrays = () => Object.fromEntries(['x', 'y', 'z', 'ox', 'oy', 'oz', 'w', 'hz', 'vt', 'sx', 'sy'].map((k, n) => [k, new Float32Array(m.memory.buffer, cloth + n * 42240, 10560)]));
  /**
   * A view of the module's memory (made anew: the views of a buffer stay valid only while it does).
   * @returns {DataView} the view.
   */
  const view = () => new DataView(m.memory.buffer);
  /**
   * Copies of the physics arrays, for the reference to step.
   * @returns {object} x, y, z, ox, oy, oz, w, hz, vt as Float32Arrays.
   */
  const snapshot = () => { const a = arrays(); return Object.fromEntries(['x', 'y', 'z', 'ox', 'oy', 'oz', 'w', 'hz', 'vt'].map((k) => [k, Float32Array.from(a[k])])); };
  /**
   * How many of the physics arrays' values differ from the reference's, bit for bit.
   * @param {object} ref the reference's arrays.
   * @returns {number} the differences.
   */
  const differences = (ref) => {
    const a = arrays();
    let d = 0;
    for (const k of ['x', 'y', 'z', 'ox', 'oy', 'oz', 'w', 'hz', 'vt']) for (let i = 0; i < 10560; i++) if (!Object.is(a[k][i], ref[k][i])) d++;
    return d;
  };
  let c = arrays();
  const s = f(2 / 127);
  let sheet = true;
  for (let r = 0; r < 80; r++) {
    for (let j = 0; j < 132; j++) {
      const i = r * 132 + j, real = j < 128;
      sheet = sheet && (real
        ? c.x[i] === f(f(j * s) + -1) && c.y[i] === f(f(0.65) - f(r * s)) && c.z[i] === 0 && c.w[i] === (r === 0 ? 0 : 1)
          && c.hz[i] === (j < 127 ? 1 : 0) && c.vt[i] === (r < 79 ? 1 : 0)
        : c.x[i] === 0 && c.w[i] === 0 && c.hz[i] === 0 && c.vt[i] === 0);
    }
  }
  check(sheet, 'cloth: a sheet of 128 x 80 points 2/127 apart, pinned along the top, every constraint holding, the padding inert');

  // One frame in a breeze, against the reference.
  let ref = snapshot();
  check(m.demo_frame() === 488448, 'cloth: demo_frame solves 24 passes of 20,352 constraints');
  const rw = new Float32Array(m.memory.buffer, rows, 80), cw = new Float32Array(m.memory.buffer, cols, 128);
  const t = f(f(1) * f(1 / 60)), gust = f(f(0.8) + f(f(0.2) * sinPoly(f(t * f(0.37)))));
  let wind = true;
  for (let r = 0; r < 80; r++) wind = wind && rw[r] === f(f(f(hexFloat('0x1.234568p-16')) * f(f(0.6) + f(f(0.4) * sinPoly(f(f(t * f(1.7)) + f(r * f(0.23))))))) * gust);
  for (let j = 0; j < 128; j++) wind = wind && cw[j] === f(f(0.7) + f(f(0.3) * sinPoly(f(f(t * f(1.3)) + f(j * f(0.17))))));
  check(wind, 'cloth: the breeze, row waves times column waves, as the formula gives');
  clothFrame(ref, rw, cw, f(hexFloat('-0x1.64ce9ep-15')), 0);
  let diff = differences(ref);
  check(diff === 0, `cloth: one frame of the hanging sheet equals the f32 reference, bit for bit (${diff} values differ)`);
  // The drawing: the background in the corners, the cloth's teal across its middle, depth written there.
  let px = new Uint32Array(m.memory.buffer, frame, W * H), zb = new Float32Array(m.memory.buffer, zbuf, W * H);
  const mid = 300 * W + 480, rgb = px[mid] & 0xFFFFFF;
  check(px[0] === 0xFFFFFFFF && px[W * H - 1] === 0xFFFFFFFF && (rgb & 0xFF) < (rgb >> 8 & 0xFF) && zb[mid] < 10,
    `cloth: drawn on white, the front teal (0x${rgb.toString(16)}) where the sheet is, its depth in the z-buffer`);

  // A few seconds of storm, then pull the middle bottom point down and away: it follows the pointer.
  m.demo_command(12);
  for (let k = 0; k < 120; k++) m.demo_frame();
  c = arrays();
  const g = 79 * 132 + 64, gx = c.sx[g], gy = c.sy[g];
  m.demo_pointer(gx, gy, 1);
  check(view().getInt32(state + 28, true) === g && arrays().w[g] === 0, 'cloth: the main button grabs the nearest point (and holds it still while it is pulled)');
  // Up and to the right: down, the floor (y = -0.65, under the hem) would stop it, as it should.
  for (let k = 0; k < 30; k++) { m.demo_pointer(gx + k * 2, gy - k, 1); m.demo_frame(); }
  c = arrays();
  check(Math.abs(c.sx[g] - (gx + 58)) < 1 && Math.abs(c.sy[g] - (gy - 29)) < 1, `cloth: the grabbed point follows the pointer (at ${c.sx[g].toFixed(1)}, ${c.sy[g].toFixed(1)})`);
  m.demo_pointer(gx + 58, gy - 29, 0);
  check(view().getInt32(state + 28, true) === -1 && arrays().w[g] === 1, 'cloth: letting go gives the point its mass back');
  // A cut across the middle with the secondary button tears what it passes.
  /**
   * The constraints that hold, both ways.
   * @returns {number} their count.
   */
  const holding = () => { const a = arrays(); let n = 0; for (let i = 0; i < 10560; i++) { if (a.hz[i] > 0) n++; if (a.vt[i] > 0) n++; } return n; };
  const before = holding();
  c = arrays();
  const cx = c.sx[40 * 132 + 64], cy = c.sy[40 * 132 + 64];
  for (let k = -10; k <= 10; k++) { m.demo_pointer(cx + k * 6, cy, 2); m.demo_frame(); }
  m.demo_pointer(cx, cy, 0);
  const after = holding();
  check(after < before - 40, `cloth: a cut with the secondary button tears the constraints it crosses (${before - after} torn)`);
  // A hard pull tears the cloth by itself: a point dragged far away from the sheet.
  m.demo_command(1);
  m.demo_frame();
  c = arrays();
  m.demo_pointer(c.sx[79 * 132 + 10], c.sy[79 * 132 + 10], 1);
  for (let k = 0; k < 20; k++) { m.demo_pointer(c.sx[79 * 132 + 10], 530, 1); m.demo_frame(); }
  m.demo_pointer(0, 0, 0);
  check(holding() < 20272, `cloth: pulled more than three times its length, the cloth tears by itself (${20272 - holding()} torn)`);

  // On the ball: flat above it, nothing pinned; a frame against the reference once it touches (in
  // still air: the storm above would blow the sheet off the ball before it lands).
  m.demo_command(10);
  m.demo_command(21);
  c = arrays();
  let flat = true;
  for (let r = 0; r < 80; r++) for (let j = 0; j < 128; j++) { const i = r * 132 + j; flat = flat && c.y[i] === f(0.55) && c.w[i] === 1; }
  check(flat && view().getFloat32(state + 120, true) === f(0.53), 'cloth: dropped on a ball, a flat sheet above it, nothing pinned (collision radius 0.53)');
  for (let k = 0; k < 40; k++) m.demo_frame();
  ref = snapshot();
  m.demo_frame();
  clothFrame(ref, new Float32Array(m.memory.buffer, rows, 80), new Float32Array(m.memory.buffer, cols, 128), f(hexFloat('-0x1.64ce9ep-15')), f(0.53));
  diff = differences(ref);
  c = arrays();
  let resting = 0;
  for (let r = 0; r < 80; r++) for (let j = 0; j < 128; j++) { const i = r * 132 + j; if (Math.hypot(c.x[i], c.y[i] + 0.15, c.z[i]) < 0.531) resting++; }
  check(diff === 0 && resting > 1000, `cloth: a frame on the ball equals the f32 reference, bit for bit (${diff} differ; ${resting} points on the ball)`);
  // The drawing shows the ball (its grey) below the cloth.
  px = new Uint32Array(m.memory.buffer, frame, W * H);
  let grey = 0;
  for (let y = 300; y < 440; y++) for (let x = 400; x < 560; x++) { const p = px[y * W + x]; const r = p & 0xFF, gg = p >> 8 & 0xFF, b = p >> 16 & 0xFF; if (Math.abs(r - gg) < 12 && Math.abs(gg - b) < 12 && r < 200) grey++; }
  check(grey > 500, `cloth: the ball is drawn, grey, where the cloth does not cover it (${grey} pixels)`);
  // Gravity, wind and pause; commands that are none.
  m.demo_command(30);
  check(view().getFloat32(state + 60, true) === f(hexFloat('-0x1.d208a6p-18')), "cloth: the moon's gravity");
  m.demo_command(32);
  check(view().getFloat32(state + 60, true) === f(hexFloat('-0x1.6c16c2p-14')), 'cloth: heavy gravity');
  m.demo_command(11);
  check(view().getInt32(state + 20, true) === 1, 'cloth: a breeze');
  m.demo_command(3);
  check(m.demo_frame() === 0, 'cloth: paused, demo_frame solves nothing');
  m.demo_command(3);
  for (const cmd of [2, 13, 22, 33, 0, -1]) m.demo_command(cmd);
  check(view().getInt32(state + 20, true) === 1 && view().getInt32(state + 24, true) === 1 && view().getFloat32(state + 60, true) === f(hexFloat('-0x1.6c16c2p-14')),
    'cloth: commands that are none of these (2, 13, 22, 33, 0, -1) change nothing');
  m.demo_command(20);
  check(view().getInt32(state + 24, true) === 0 && view().getFloat32(state + 120, true) === 0 && arrays().w[5] === 0, 'cloth: hanging again, pinned along the top, no ball');

  // Full screen at the screen's own pixels (round 6): demo_resize keeps the cloth and the camera's
  // distance; the focal length becomes 0.9 of the new width, so every point projects to twice its
  // place on a frame twice as large, and the hand's reach (grab 30, cut 8 pixels) doubles with it.
  m.demo_command(3);   // paused: the cloth stays where it is between the two projections
  m.demo_frame();
  const page = arrays(), pageSx = Float32Array.from(page.sx), pageSy = Float32Array.from(page.sy);
  const big = m.demo_resize(1920, 1080);
  const bigZ = view().getUint32(state + 136, true);
  const doubled = arrays();
  let worst = 0;
  for (let i = 0; i < 10560; i++) if (doubled.w[i] >= 0 && i % 132 < 128) worst = Math.max(worst, Math.abs(doubled.sx[i] - 2 * pageSx[i]), Math.abs(doubled.sy[i] - 2 * pageSy[i]));
  check(big > 0 && view().getFloat32(state + 56, true) === f(1920 * f(hexFloat('0x1.ccccccp-1'))) && worst < 1e-3,
    `cloth: demo_resize(1920, 1080) sets the focal length to 0.9 of 1920, and every point projects to twice its place (within ${worst.toExponential(1)} pixels)`);
  m.demo_frame();
  px = new Uint32Array(m.memory.buffer, big, 1920 * 1080);
  zb = new Float32Array(m.memory.buffer, bigZ, 1920 * 1080);
  const bigMid = 600 * 1920 + 960, bigRgb = px[bigMid] & 0xFFFFFF;
  check(px[0] === 0xFFFFFFFF && px[1920 * 1080 - 1] === 0xFFFFFFFF && (bigRgb & 0xFF) < (bigRgb >> 8 & 0xFF) && zb[bigMid] < 10,
    `cloth: drawn on the larger frame, the front teal (0x${bigRgb.toString(16)}) at twice the page's middle, its depth in the z-buffer`);
  // The grab's reach doubles: 45 pixels left of the left edge's middle point is out of the page's
  // 30 but within the larger frame's 60.
  c = arrays();
  const edge = 40 * 132, ex = c.sx[edge], ey = c.sy[edge];
  let nearest = Infinity;
  for (let i = 0; i < 10560; i++) if (i % 132 < 128) nearest = Math.min(nearest, Math.hypot(c.sx[i] - (ex - 45), c.sy[i] - ey));
  m.demo_pointer(ex - 45, ey, 1);
  const grabbed = view().getInt32(state + 28, true);
  m.demo_pointer(ex - 45, ey, 0);
  check(nearest > 30 && nearest < 60 && grabbed >= 0, `cloth: on the larger frame the grab reaches 60 pixels: a point ${nearest.toFixed(1)} away is caught`);
  // The cut tears on the larger frame too.
  const beforeBig = holding();
  c = arrays();
  const bx = c.sx[40 * 132 + 64], by = c.sy[40 * 132 + 64];
  m.demo_command(3);
  for (let k = -10; k <= 10; k++) { m.demo_pointer(bx + k * 12, by, 2); m.demo_frame(); }
  m.demo_pointer(bx, by, 0);
  check(holding() < beforeBig - 40, `cloth: a cut on the larger frame tears what it crosses (${beforeBig - holding()} torn)`);
  check(m.demo_resize(1922, 1080) === 0 && m.demo_resize(3844, 2160) === 0 && view().getInt32(state + 0, true) === 1920,
    'cloth: demo_resize refuses a width that is not a multiple of 4 and one past 3840, and keeps its size');
  const back = m.demo_resize(W, H);
  check(back === frame && view().getUint32(state + 136, true) === zbuf && view().getFloat32(state + 56, true) === f(W * f(hexFloat('0x1.ccccccp-1'))),
    'cloth: back at 960 x 540 the frame and the z-buffer are where they were, the focal length 0.9 of 960 again');
}

/** A fluid field's row, in f32: 480 cells, a wall at each end, two of padding (fluid.wasm.s). */
const FLUID_ROW = 484;
/** A fluid field's f32 count: 272 rows (270 of cells, a wall above and below). Cell (i, j) is j * 484 + i. */
const FLUID_CELLS = 484 * 272;
/** The eight fields, in fluid.wasm.s's order after its 2,048-byte guard, 526,592 bytes apart. */
const FLUID_FIELDS = ['u', 'v', 'u2', 'v2', 'p', 'p2', 'div', 'curl'];

/**
 * fluid.wasm.s's rng_next, xorshift32, on the reference's state.
 * @param {object} st the state; st.rng (unsigned 32-bit) advances.
 * @returns {number} the next number, unsigned.
 */
function fluidRngNext(st) {
  let x = st.rng;
  x = (x ^ (x << 13)) >>> 0;
  x = (x ^ (x >>> 17)) >>> 0;
  x = (x ^ (x << 5)) >>> 0;
  st.rng = x;
  return x;
}

/**
 * fluid.wasm.s's rand01: the next number's top 24 bits, times 2^-24 (exact in f32).
 * @param {object} st the state; st.rng advances.
 * @returns {number} an f32 in [0, 1).
 */
function fluidRand01(st) {
  return Math.fround((fluidRngNext(st) >>> 8) * 2 ** -24);
}

/**
 * fluid.wasm.s's splat in f32: over the cells (1..480, 1..270) within r of (gx, gy), w = (1 -
 * (dx^2 + dy^2) / r^2)^2 where that is above 0; u += w (fx - u), v likewise, the dye += colour w.
 * @param {object} F the reference fluid (u, v, dye: Float32Arrays), changed in place.
 * @param {number} gx the centre's x on the grid (f32).
 * @param {number} gy its y.
 * @param {number} fx the velocity the cells are pulled toward, x (f32).
 * @param {number} fy and y.
 * @param {number} r the radius (f32).
 * @param {number[]} col the dye, four f32 (r, g, b, 0).
 */
function fluidSplat(F, gx, gy, fx, fy, r, col) {
  const f = Math.fround;
  const ilo = Math.max(Math.floor(f(gx - r)), 1), ihi = Math.min(Math.ceil(f(gx + r)), 480);
  const jlo = Math.max(Math.floor(f(gy - r)), 1), jhi = Math.min(Math.ceil(f(gy + r)), 270);
  if (ilo > ihi || jlo > jhi) return;
  const r2 = f(r * r);
  for (let j = jlo; j <= jhi; j++) {
    const dy = f(j - gy), dy2 = f(dy * dy);
    for (let i = ilo; i <= ihi; i++) {
      const dx = f(i - gx);
      let w = f(1 - f(f(f(dx * dx) + dy2) / r2));
      if (!(w > 0)) continue;
      w = f(w * w);
      const k = j * FLUID_ROW + i;
      F.u[k] = f(F.u[k] + f(w * f(fx - F.u[k])));
      F.v[k] = f(F.v[k] + f(w * f(fy - F.v[k])));
      for (let c = 0; c < 4; c++) F.dye[4 * k + c] = f(F.dye[4 * k + c] + f(col[c] * w));
    }
  }
}

/**
 * fluid.wasm.s's palette: the two buttons' dye for the frame st.frames (already counted), from the
 * colours chosen: rainbow (a hue turning with t = frames x 0.02, the secondary the opposite one), two
 * inks, or fire and ice (their middle channels flickering).
 * @param {object} st the state; st.A and st.B (four f32 each) are set.
 */
function fluidPalette(st) {
  const f = Math.fround, t = f(st.frames * f(0.02));
  const P23 = hexFloat('0x1.0c1524p1'), P43 = hexFloat('0x1.0c1524p2'), PI = hexFloat('0x1.921fb6p1');
  /**
   * One rainbow colour: 191.25 (1 + sin(t + k 2pi / 3)) for k = 0, 1, 2.
   * @param {number} u the hue's angle (f32).
   * @returns {number[]} r, g, b, 0.
   */
  const hue = (u) => [f(191.25 + f(191.25 * sinPoly(u))), f(191.25 + f(191.25 * sinPoly(f(u + P23)))), f(191.25 + f(191.25 * sinPoly(f(u + P43)))), 0];
  if (st.colours === 0) {
    st.A = hue(t);
    st.B = hue(f(t + PI));
  } else if (st.colours === 1) {
    st.A = [60, 285, 255, 0];
    st.B = [345, 240, 90, 0];
  } else if (st.colours === 2) {
    st.A = [382.5, f(135 + f(105 * sinPoly(f(t * hexFloat('0x1.4cccccp0'))))), 30, 0];
    st.B = [45, f(210 + f(90 * sinPoly(f(t * hexFloat('0x1.19999ap0'))))), 382.5, 0];
  }
}

/**
 * fluid.wasm.s's stroke: from where the last frame left the pointer to where it is (x / 2 + 0.75 on
 * the grid), n = ceil(length / r) splats (1 to 8) along it, each pulling toward the stroke's velocity,
 * with the secondary button's dye when that one is down.
 * @param {object} F the reference fluid and its state F.st.
 */
function fluidStroke(F) {
  const f = Math.fround, st = F.st, r = st.brush;
  const x0 = f(f(st.px * 0.5) + 0.75), y0 = f(f(st.py * 0.5) + 0.75);
  const fx = f(f(f(st.x * 0.5) + 0.75) - x0), fy = f(f(f(st.y * 0.5) + 0.75) - y0);
  const n = Math.min(Math.max(Math.ceil(f(f(Math.sqrt(f(f(fx * fx) + f(fy * fy)))) / r)), 1), 8);
  const col = st.buttons & 2 ? st.B : st.A;
  for (let k = 1; k <= n; k++) {
    const t = f(k / n);
    fluidSplat(F, f(x0 + f(fx * t)), f(y0 + f(fy * t)), fx, fy, r, col);
  }
}

/**
 * fluid.wasm.s's stir: a burst from a random place, in a random direction at 12 cells a frame, a
 * brush of 16, three times a frame's dye of a random one of the two colours; the random numbers in
 * the module's order (direction, x, y, colour).
 * @param {object} F the reference fluid and its state F.st (whose rng advances).
 */
function fluidStir(F) {
  const f = Math.fround, st = F.st;
  const dir = f(fluidRand01(st) * hexFloat('0x1.921fb6p2'));
  const x = f(f(fluidRand01(st) * 320) + 80), y = f(f(fluidRand01(st) * 170) + 50);
  const fx = f(12 * sinPoly(f(dir + hexFloat('0x1.921fb6p0')))), fy = f(12 * sinPoly(dir));
  const col = (fluidRngNext(st) & 16 ? st.B : st.A).map((c) => f(c * 3));
  fluidSplat(F, x, y, fx, fy, 16, col);
}

/**
 * fluid.wasm.s's diffuse: the field copied to start (x0), then st.sweeps Jacobi sweeps of the
 * implicit diffusion, back and forth through spare, x = (x0 + a ((left + right) + (above + below)))
 * c, over the cells (the walls untouched).
 * @param {Float32Array} field the velocity field, diffused in place.
 * @param {Float32Array} start the field that keeps x0.
 * @param {Float32Array} spare the field the sweeps pass through.
 * @param {object} st the state: a, c = 1 / (1 + 4a) and sweeps.
 */
function fluidDiffuse(field, start, spare, st) {
  const f = Math.fround;
  start.set(field);
  /**
   * One sweep, from src's neighbours into dst.
   * @param {Float32Array} src the field read.
   * @param {Float32Array} dst the field written.
   */
  const sweep = (src, dst) => {
    for (let j = 1; j <= 270; j++) {
      for (let i = 1; i <= 480; i++) {
        const k = j * FLUID_ROW + i;
        dst[k] = f(f(start[k] + f(st.a * f(f(src[k - 1] + src[k + 1]) + f(src[k - FLUID_ROW] + src[k + FLUID_ROW])))) * st.c);
      }
    }
  };
  for (let n = 0; n < st.sweeps / 2; n++) {
    sweep(field, spare);
    sweep(spare, field);
  }
}

/**
 * fluid.wasm.s's edges: a field's walls from the cells beside them (columns 0 and 481 on every row of
 * cells, then rows 0 and 271 whole, columns 0..481).
 * @param {Float32Array} a the field, changed in place.
 */
function fluidEdges(a) {
  for (let j = 1; j <= 270; j++) {
    a[j * FLUID_ROW] = a[j * FLUID_ROW + 1];
    a[j * FLUID_ROW + 481] = a[j * FLUID_ROW + 480];
  }
  a.copyWithin(0, FLUID_ROW, FLUID_ROW + 482);
  a.copyWithin(271 * FLUID_ROW, 270 * FLUID_ROW, 270 * FLUID_ROW + 482);
}

/**
 * One frame of fluid.wasm.s's demo_frame on the reference, operation by operation in f32: unless
 * paused, the frame counted, the palette, the stroke (not while the fan is dragged; or, left alone,
 * a burst every 30 frames after 120), the fan's jet and its blades' turn, the viscosity, the curl
 * and its push, the divergence, the pressure (kept at 0.8, then 30 sweeps with the walls copied),
 * its gradient, and the carrying (traced back, sampled down then across, kept at 0.999 and 0.995);
 * then the stroke's next start.
 * @param {object} F the reference fluid (FLUID_FIELDS, dye, dye2) and its state F.st, changed in place.
 * @returns {number} the cell updates demo_frame returns.
 */
function fluidFrame(F) {
  const f = Math.fround, st = F.st, R = FLUID_ROW;
  let work = 0;
  if (!st.paused) {
    st.frames++;
    fluidPalette(st);
    if (st.buttons & 3) {
      if (st.mode === 0) fluidStroke(F);
      st.idle = 0;
    } else {
      st.idle++;
      if (st.idle >= 120 && (st.idle - 120) % 30 === 0) fluidStir(F);
    }
    if (st.fanOn) {
      // fan_blow: 9 cells in front, radius 6, toward the way it faces at 0.75 a power step; no dye.
      const speed = f(st.power * 0.75);
      fluidSplat(F, f(st.fanX + f(st.dirX * 9)), f(st.fanY + f(st.dirY * 9)), f(st.dirX * speed), f(st.dirY * speed), 6, [0, 0, 0, 0]);
      st.phase = f(st.phase + f(st.power * hexFloat('0x1.47ae14p-5')));
    }
    if (st.sweeps) {
      fluidDiffuse(F.u, F.u2, F.div, st);
      fluidDiffuse(F.v, F.v2, F.curl, st);
    }
    const { u, v, p, p2, div, curl } = F;
    for (let j = 1; j <= 270; j++) {
      for (let i = 1; i <= 480; i++) {
        const k = j * R + i;
        curl[k] = f(f(f(v[k + 1] - v[k - 1]) - f(u[k + R] - u[k - R])) * 0.5);
      }
    }
    if (st.e !== 0) {
      const eps = hexFloat('0x1.4f8b58p-17');
      for (let j = 1; j <= 270; j++) {
        for (let i = 1; i <= 480; i++) {
          const k = j * R + i;
          const nx = f(f(Math.abs(curl[k + 1]) - Math.abs(curl[k - 1])) * 0.5);
          const ny = f(f(Math.abs(curl[k + R]) - Math.abs(curl[k - R])) * 0.5);
          const len = f(f(Math.sqrt(f(f(nx * nx) + f(ny * ny)))) + eps);
          u[k] = f(u[k] + f(f(f(ny / len) * curl[k]) * st.e));
          v[k] = f(v[k] - f(f(f(nx / len) * curl[k]) * st.e));
        }
      }
    }
    for (let j = 1; j <= 270; j++) {
      for (let i = 1; i <= 480; i++) {
        const k = j * R + i;
        div[k] = f(f(f(u[k + 1] - u[k - 1]) + f(v[k + R] - v[k - R])) * 0.5);
      }
    }
    for (let k = 0; k < FLUID_CELLS; k++) p[k] = f(p[k] * f(0.8));
    for (let n = 0; n < 30; n++) {
      const src = n % 2 ? p2 : p, dst = n % 2 ? p : p2;
      for (let j = 1; j <= 270; j++) {
        for (let i = 1; i <= 480; i++) {
          const k = j * R + i;
          dst[k] = f(f(f(f(src[k - 1] + src[k + 1]) + f(src[k - R] + src[k + R])) - div[k]) * 0.25);
        }
      }
      fluidEdges(dst);
    }
    for (let j = 1; j <= 270; j++) {
      for (let i = 1; i <= 480; i++) {
        const k = j * R + i;
        u[k] = f(u[k] - f(f(p[k + 1] - p[k - 1]) * 0.5));
        v[k] = f(v[k] - f(f(p[k + R] - p[k - R]) * 0.5));
      }
    }
    const k999 = hexFloat('0x1.ff7ceep-1'), k995 = hexFloat('0x1.fd70a4p-1'), d = F.dye, d2 = F.dye2;
    for (let j = 1; j <= 270; j++) {
      for (let i = 1; i <= 480; i++) {
        const k = j * R + i;
        const x = Math.min(Math.max(f(i - u[k]), 1), 480), i0 = Math.trunc(x), fx = f(x - i0);
        const y = Math.min(Math.max(f(j - v[k]), 1), 270), j0 = Math.trunc(y), fy = f(y - j0);
        const s = j0 * R + i0;
        /**
         * One field's sample, blended down by fy, then across by fx.
         * @param {Float32Array} a the field.
         * @param {number} at the sample's top-left index (times the values a cell holds).
         * @param {number} step the values a cell holds (1, or 4 for the dye).
         * @returns {number} the blended value.
         */
        const sample = (a, at, step) => {
          const left = f(a[at] + f(fy * f(a[at + R * step] - a[at])));
          const right = f(a[at + step] + f(fy * f(a[at + (R + 1) * step] - a[at + step])));
          return f(left + f(fx * f(right - left)));
        };
        F.u2[k] = f(sample(u, s, 1) * k999);
        F.v2[k] = f(sample(v, s, 1) * k999);
        for (let c = 0; c < 4; c++) d2[4 * k + c] = f(sample(d, 4 * s + c, 4) * k995);
      }
    }
    u.set(F.u2);
    v.set(F.v2);
    d.set(d2);
    work = (34 + (st.e !== 0 ? 1 : 0) + 2 * st.sweeps) * 129600;
  }
  st.px = st.x;
  st.py = st.y;
  return work;
}

/**
 * fluid.wasm.s's shade in f32: every cell of the reference's dye mapped for the theme, (v - K m)
 * min(1, 255 / m) + B with m its strongest channel (K = 1 and B white on paper, K = 0 and B #15191c
 * on the dark), column 481 and row 271 repeating the edge cells. Both drawings start from it.
 * @param {object} F the reference fluid (dye) and its state (K, Bg, L: the module's, read back).
 * @returns {Float32Array} the mapped colours, four f32 a cell, on the 484 x 272 grid.
 */
function fluidMapped(F) {
  const f = Math.fround, st = F.st, R = FLUID_ROW, map = new Float32Array(FLUID_CELLS * 4), d = F.dye;
  for (let j = 1; j <= 270; j++) {
    for (let i = 1; i <= 480; i++) {
      const k = 4 * (j * R + i);
      const m = Math.max(d[k], d[k + 1], d[k + 2], d[k + 3]), s = Math.min(1, f(st.L[0] / m));
      for (let c = 0; c < 4; c++) map[k + c] = f(f(f(d[k + c] - f(st.K[c] * m)) * s) + st.Bg[c]);
    }
    map.copyWithin(4 * (j * R + 481), 4 * (j * R + 480), 4 * (j * R + 481));
  }
  map.copyWithin(4 * (271 * R + 1), 4 * (270 * R + 1), 4 * (270 * R + 482));
  return map;
}

/**
 * fluid.wasm.s's drawing of the reference's dye at the page's 960 x 540: the cells mapped
 * (fluidMapped); then frame row 2k is grid row k + 1 and row 2k + 1 halfway to the next, pixel 2c
 * cell c + 1 and pixel 2c + 1 halfway to the next, each channel truncated and clamped to 0..255.
 * @param {object} F the reference fluid (dye) and its state (K, Bg, L: the module's, read back).
 * @returns {Uint32Array} the 960 x 540 RGBA words.
 */
function fluidPixels(F) {
  const f = Math.fround, st = F.st, R = FLUID_ROW, map = fluidMapped(F);
  const px = new Uint32Array(960 * 540), half = new Float32Array(R * 4);
  /**
   * One channel's byte: truncated toward 0, clamped to 0..255 (the two saturating narrowings).
   * @param {number} x the f32 channel.
   * @returns {number} the byte.
   */
  const byte = (x) => Math.min(255, Math.max(0, Math.trunc(x)));
  /**
   * One frame row from a row of colours.
   * @param {Float32Array} a the colours.
   * @param {number} at the index of the row's cell 1 (its r).
   * @param {number} y the frame row.
   */
  const row = (a, at, y) => {
    for (let c = 0; c < 480; c++) {
      const q = at + 4 * c;
      let even = 0, odd = 0;
      for (let ch = 0; ch < 4; ch++) {
        even |= byte(a[q + ch]) << (8 * ch);
        odd |= byte(f(f(a[q + ch] + a[q + 4 + ch]) * 0.5)) << (8 * ch);
      }
      px[y * 960 + 2 * c] = even >>> 0;
      px[y * 960 + 2 * c + 1] = odd >>> 0;
    }
  };
  for (let k = 0; k < 270; k++) {
    const at = 4 * ((k + 1) * R + 1);
    row(map, at, 2 * k);
    for (let q = 0; q < 4 * 481; q++) half[4 + q] = f(f(map[at + q] + map[at + 4 * R + q]) * 0.5);
    row(half, 4, 2 * k + 1);
  }
  if (st.fanOn) fluidDrawFan(px, st);
  return px;
}

/**
 * fluid.wasm.s's draw_fan in f32: round the fan's centre in frame pixels ((x - 0.75) 2, (y - 0.75)
 * 2), within 33 pixels and the frame, each pixel's offset rel from it paints, first match winning,
 * the knob (|rel - 26 d| <= 6, the knob's colour), the housing (13 <= |rel| <= 16), the stem (16 <=
 * rel . d <= 20, |rel x d| <= 1.5), the hub (|rel| <= 3.5), or inside the housing a curved blade:
 * rel turned by theta = 3 / 512 r^2 to first order (rel' = rel + theta perp(rel)), then |rel' x b| <
 * 7 / 32 |rel' . b| + 1, a pair of opposite blades for each of the two axes b, at the phase and a
 * quarter turn on. At a drawn size other than the page's, the centre and the box are times s and
 * each pixel's offset is divided by s, so the tests stay in the page's pixels (all exact at s = 1).
 * @param {Uint32Array} px the reference's pixels, painted in place.
 * @param {object} st the state: the fan's place, direction, phase and colours.
 * @param {number} [W] the drawn width (960, the page's, when absent).
 * @param {number} [H] the drawn height (540).
 * @param {number} [s] the drawn width over 960, as the module computes it (1).
 */
function fluidDrawFan(px, st, W = 960, H = 540, s = 1) {
  const f = Math.fround;
  const cx = f(f(f(st.fanX - 0.75) * 2) * s), cy = f(f(f(st.fanY - 0.75) * 2) * s), dx = st.dirX, dy = st.dirY;
  const reach = f(s * 33);
  const b0x = sinPoly(f(st.phase + hexFloat('0x1.921fb6p0'))), b0y = sinPoly(st.phase);
  // The second axis is the first turned a quarter: (-sin p, cos p), an exact negation.
  const axes = [[b0x, b0y], [-b0y, b0x]];
  const x0 = Math.trunc(Math.max(f(cx - reach), 0)), x1 = Math.trunc(Math.min(f(cx + reach), W - 1));
  const y0 = Math.trunc(Math.max(f(cy - reach), 0)), y1 = Math.trunc(Math.min(f(cy + reach), H - 1));
  for (let y = y0; y <= y1; y++) {
    for (let x = x0; x <= x1; x++) {
      const rx = f(f(f(x + 0.5) - cx) / s), ry = f(f(f(y + 0.5) - cy) / s);
      const kx = f(rx - f(dx * 26)), ky = f(ry - f(dy * 26)), r2 = f(f(rx * rx) + f(ry * ry));
      const t = f(f(rx * dx) + f(ry * dy)), u = Math.abs(f(f(rx * dy) - f(ry * dx)));
      let colour = 0;
      if (f(f(kx * kx) + f(ky * ky)) <= 36) colour = st.knobColour;
      else if (r2 >= 169 && r2 <= 256) colour = st.fanColour;
      else if (t >= 16 && t <= 20 && u <= 1.5) colour = st.fanColour;
      else if (r2 <= 12.25) colour = st.fanColour;
      else if (r2 < 169) {
        const th = f(r2 * hexFloat('0x1.8p-8')), sx = f(rx - f(th * ry)), sy = f(ry + f(th * rx));
        for (const [bx, by] of axes) {
          const bt = f(f(sx * bx) + f(sy * by)), bu = Math.abs(f(f(sx * by) - f(sy * bx)));
          if (bu < f(f(Math.abs(bt) * hexFloat('0x1.cp-3')) + 1)) { colour = st.fanColour; break; }
        }
      }
      if (colour) px[y * W + x] = colour;
    }
  }
}

/**
 * fluid.wasm.s's draw_any in f32, then the fan at that size: the drawing at any size but the
 * page's. Frame row y is grid row point gy = y kH from row 1 (kH = f32(270 / H)): its two mapped
 * rows j + 1 and j + 2 (j = trunc gy) blended at fy = gy - j, a + (b - a) fy; then pixel x is
 * column point g = x kW from cell 1 (kW = f32(480 / W)): its two blended cells at f = g - trunc g,
 * a + (b - a) f; each channel truncated and clamped to 0..255.
 * @param {object} F the reference fluid (dye) and its state.
 * @param {number} W the drawn width (a multiple of 4).
 * @param {number} H the drawn height.
 * @returns {Uint32Array} the W x H RGBA words.
 */
function fluidPixelsAny(F, W, H) {
  const f = Math.fround, R = FLUID_ROW, map = fluidMapped(F);
  const kH = f(270 / H), kW = f(480 / W), px = new Uint32Array(W * H), blend = new Float32Array(R * 4);
  const cell = new Int32Array(W), frac = new Float32Array(W);
  for (let x = 0; x < W; x++) {
    const g = f(x * kW);
    cell[x] = Math.trunc(g);
    frac[x] = f(g - cell[x]);
  }
  /**
   * One channel's byte: truncated toward 0, clamped to 0..255 (the two saturating narrowings).
   * @param {number} v the f32 channel.
   * @returns {number} the byte.
   */
  const byte = (v) => Math.min(255, Math.max(0, Math.trunc(v)));
  for (let y = 0; y < H; y++) {
    const gy = f(y * kH), j = Math.trunc(gy), fy = f(gy - j), at = 4 * ((j + 1) * R + 1);
    for (let q = 0; q < 4 * 481; q++) {
      const a = map[at + q];
      blend[4 + q] = f(a + f(f(map[at + 4 * R + q] - a) * fy));
    }
    for (let x = 0; x < W; x++) {
      const c = 4 + 4 * cell[x];
      let word = 0;
      for (let ch = 0; ch < 4; ch++) {
        const a = blend[c + ch];
        word |= byte(f(a + f(f(blend[c + 4 + ch] - a) * frac[x]))) << (8 * ch);
      }
      px[y * W + x] = word >>> 0;
    }
  }
  if (F.st.fanOn) fluidDrawFan(px, F.st, W, H, f(W / 960));
  return px;
}

/**
 * The fluid kernel: the frame it takes, its setup, frames against the f32 reference bit for bit
 * (every field, the dye, the carried dye: a burst, strokes with either button, each viscosity, no
 * curl and wild curl, each set of colours) and their drawing pixel for pixel on paper and on the
 * dark; the brush, pause, clear, the stir's timing, and the commands.
 * @param {string} path fluid.wasm.
 */
async function checkFluid(path) {
  const m = await load(path);
  const f = Math.fround, W = 960, H = 540;
  check(m.demo_init(962, 540) === 0 && m.demo_init(960, 541) === 0 && m.demo_init(480, 270) === 0 && m.demo_init(1280, 720) === 0,
    'fluid: demo_init refuses every frame but 960 x 540 (962 x 540, 960 x 541, 480 x 270, 1280 x 720)');
  const frame = m.demo_init(W, H);
  check(frame > 0, 'fluid: demo_init takes 960 x 540');
  // The layout of fluid.wasm.s's BSS: fields (4,214,784), dye (4,212,736), mapped (2,106,368),
  // blend (7,744), columns (30,720), state (256); the state's address (demo_state) gives the
  // others. The frame lives past them, in memory the module grew for it (its address at +196).
  const state = m.demo_state(), columns = state - 30720, blend = columns - 7744, mapped = blend - 2106368, dye = mapped - 4212736, fields = dye - 4214784;
  check(new DataView(m.memory.buffer).getUint32(state + 196, true) === frame && frame >= state + 256,
    'fluid: the layout is the fields, dye, mapped, blend, columns, state; the frame past them');
  /**
   * A view of the module's memory (made anew: the views of a buffer stay valid only while it does).
   * @returns {DataView} the view.
   */
  const view = () => new DataView(m.memory.buffer);
  /**
   * The module's state, as the reference keeps it.
   * @returns {object} every field of fluid.wasm.s's state block, by name.
   */
  const readState = () => {
    const d = view();
    /**
     * Four f32 of the state.
     * @param {number} at their offset.
     * @returns {number[]} the four.
     */
    const v4 = (at) => [0, 4, 8, 12].map((q) => d.getFloat32(state + at + q, true));
    return {
      frames: d.getInt32(state, true), paused: d.getInt32(state + 4, true), e: d.getFloat32(state + 8, true), brush: d.getFloat32(state + 12, true),
      x: d.getFloat32(state + 16, true), y: d.getFloat32(state + 20, true), buttons: d.getInt32(state + 24, true),
      px: d.getFloat32(state + 28, true), py: d.getFloat32(state + 32, true), idle: d.getInt32(state + 36, true), rng: d.getUint32(state + 40, true),
      a: d.getFloat32(state + 44, true), sweeps: d.getInt32(state + 48, true), c: d.getFloat32(state + 52, true), colours: d.getInt32(state + 56, true),
      K: v4(64), Bg: v4(80), L: v4(96), A: v4(112), B: v4(128),
      fanOn: d.getInt32(state + 144, true), fanX: d.getFloat32(state + 148, true), fanY: d.getFloat32(state + 152, true),
      dirX: d.getFloat32(state + 156, true), dirY: d.getFloat32(state + 160, true), power: d.getInt32(state + 164, true),
      phase: d.getFloat32(state + 168, true), mode: d.getInt32(state + 172, true), grabX: d.getFloat32(state + 176, true),
      grabY: d.getFloat32(state + 180, true), fanColour: d.getUint32(state + 184, true), knobColour: d.getUint32(state + 188, true),
    };
  };
  /**
   * Copies of the module's fields, dye and state, for the reference to step.
   * @returns {object} FLUID_FIELDS, dye and dye2 as Float32Arrays; st, the state.
   */
  const snapshot = () => {
    const buf = m.memory.buffer, F = { st: readState() };
    FLUID_FIELDS.forEach((k, n) => { F[k] = new Float32Array(buf.slice(fields + 2048 + n * 526592, fields + 2048 + (n + 1) * 526592)); });
    F.dye = new Float32Array(buf.slice(dye, dye + 2106368));
    F.dye2 = new Float32Array(buf.slice(dye + 2106368, dye + 4212736));
    return F;
  };
  /**
   * How many values of the module's eight fields, dye and carried dye differ from the reference's,
   * bit for bit (walls and padding included).
   * @param {object} F the reference.
   * @returns {number} the differences.
   */
  const differences = (F) => {
    const words = new Uint32Array(m.memory.buffer, fields + 2048, 8 * FLUID_CELLS);
    let d = 0;
    FLUID_FIELDS.forEach((k, n) => { const a = new Uint32Array(F[k].buffer); for (let i = 0; i < FLUID_CELLS; i++) if (a[i] !== words[n * FLUID_CELLS + i]) d++; });
    const dw = new Uint32Array(m.memory.buffer, dye, 8 * FLUID_CELLS), a = new Uint32Array(F.dye.buffer), b = new Uint32Array(F.dye2.buffer);
    for (let i = 0; i < 4 * FLUID_CELLS; i++) {
      if (a[i] !== dw[i]) d++;
      if (b[i] !== dw[4 * FLUID_CELLS + i]) d++;
    }
    return d;
  };
  /**
   * How many of the module's pixels differ from the reference's drawing of F.
   * @param {object} F the reference.
   * @returns {number} the differences.
   */
  const pixelDifferences = (F) => {
    const ref = fluidPixels(F), px = new Uint32Array(m.memory.buffer, frame, W * H);
    let d = 0;
    for (let i = 0; i < W * H; i++) if (ref[i] !== px[i]) d++;
    return d;
  };
  /**
   * One frame of the module and of the reference from the same state.
   * @returns {object} work (the module's), refWork, diff (values that differ), F (the reference after).
   */
  const step = () => {
    const F = snapshot(), work = m.demo_frame(), refWork = fluidFrame(F);
    return { work, refWork, diff: differences(F), F };
  };

  let st = readState();
  check(st.e === 0.25 && st.brush === 7 && st.idle === 119 && st.rng === 0x2545F491 && st.sweeps === 0 && st.c === 1 && st.colours === 0 && st.paused === 0 && st.fanOn === 0,
    'fluid: set up swirly (0.25), water, the rainbow, a brush of 7 cells, no fan, one frame short of stirring itself');
  check(new Uint32Array(m.memory.buffer, frame, W * H).every((p) => p === 0xFFFFFFFF), 'fluid: the empty fluid drawn on white');

  // The first frame: the first burst, everything after it, and the drawing on paper.
  let r = step();
  check(r.work === 4536000 && r.refWork === r.work, `fluid: demo_frame updates 129,600 cells 35 times (${r.work})`);
  check(r.diff === 0, `fluid: a frame with a burst equals the f32 reference, bit for bit: the eight fields, the dye, the carried dye (${r.diff} values differ)`);
  st = readState();
  check(st.rng === r.F.st.rng && st.idle === 120 && st.frames === 1 && st.A.every((x, k) => x === r.F.st.A[k]) && st.B.every((x, k) => x === r.F.st.B[k]),
    'fluid: the burst drew the reference\'s random numbers, the rainbow its two colours');
  let dyed = 0;
  for (let i = 0; i < 4 * FLUID_CELLS; i++) if (r.F.dye[i] > 1) dyed++;
  let pd = pixelDifferences(r.F);
  check(dyed > 1000 && pd === 0, `fluid: the burst's dye drawn on paper equals the reference, pixel for pixel (${dyed} dye values above 1, ${pd} pixels differ)`);
  m.demo_theme(1);
  r = step();
  pd = pixelDifferences(r.F);
  st = readState();
  check(r.diff === 0 && pd === 0 && st.K.every((x) => x === 0) && st.L.every((x) => x === 255) && st.Bg.join() === '21,25,28,255',
    `fluid: and on the dark, heavy dye scaled back to keep its hue there too (${r.diff} values, ${pd} pixels differ)`);
  m.demo_theme(0);

  // Strokes: the main button down at (300, 200), then along, the last move long enough for several
  // splats; then the secondary button's.
  for (let k = 0; k < 30; k++) m.demo_frame();
  m.demo_pointer(250, 150, 0);
  m.demo_frame();
  m.demo_pointer(300, 200, 1);
  st = readState();
  check(st.px === 300 && st.py === 200 && st.buttons === 1, 'fluid: a button going down starts the stroke where the pointer is, not where the last frame left it');
  let diff = 0;
  for (const [x, y, b] of [[340, 214, 1], [420, 250, 1], [600, 330, 1], [600, 330, 0], [640, 120, 2], [700, 160, 2]]) {
    m.demo_pointer(x, y, b);
    r = step();
    diff += r.diff;
  }
  pd = pixelDifferences(r.F);
  st = readState();
  check(diff === 0 && pd === 0 && st.idle === 0, `fluid: strokes with the main button (one splat a frame, then several along a long move) and the secondary equal the reference (${diff} values, ${pd} pixels differ)`);
  m.demo_pointer(700, 160, 0);

  // The brush: the wheel towards you makes it 1.15 times larger, away 1.15 times smaller, within 4..48.
  m.demo_wheel(480, 270, -1);
  const larger = readState().brush;
  m.demo_wheel(480, 270, 1);
  const back = readState().brush;
  for (let k = 0; k < 40; k++) m.demo_wheel(480, 270, -1);
  const most = readState().brush;
  for (let k = 0; k < 60; k++) m.demo_wheel(480, 270, 1);
  const least = readState().brush;
  check(larger === f(7 * f(1.15)) && back === f(larger * hexFloat('0x1.bd37a6p-1')) && most === 48 && least === 4,
    `fluid: the wheel sizes the brush (7 to ${larger}, back to ${back}), from 4 to 48 cells`);
  m.demo_wheel(480, 270, -1);

  // The viscosity: syrup and honey, each a frame against the reference; then water again.
  m.demo_command(31);
  st = readState();
  check(st.a === 0.5 && st.sweeps === 4 && st.c === f(1 / 3), 'fluid: syrup, a = 0.5 in 4 sweeps');
  r = step();
  check(r.diff === 0 && r.work === 129600 * 43 && r.refWork === r.work, `fluid: a frame of syrup equals the reference, 8 more passes (${r.diff} values differ)`);
  m.demo_command(32);
  st = readState();
  check(st.a === 3 && st.sweeps === 16 && st.c === f(1 / 13), 'fluid: honey, a = 3 in 16 sweeps');
  r = step();
  check(r.diff === 0 && r.work === 129600 * 67, `fluid: a frame of honey equals the reference, 32 more passes (${r.diff} values differ)`);
  m.demo_command(30);
  st = readState();
  check(st.a === 0 && st.sweeps === 0 && st.c === 1, 'fluid: water again, no sweeps');

  // The curl: none (no push, one pass fewer), then wild.
  m.demo_command(10);
  r = step();
  check(readState().e === 0 && r.diff === 0 && r.work === 129600 * 34, `fluid: no curl, no push, equals the reference (${r.diff} values differ)`);
  m.demo_command(12);
  r = step();
  check(readState().e === f(0.6) && r.diff === 0 && r.work === 4536000, `fluid: wild curl (0.6) equals the reference (${r.diff} values differ)`);
  m.demo_command(11);

  // The colours, each with a burst so the dye shows them.
  for (const [cmd, name] of [[21, 'two inks'], [22, 'fire and ice']]) {
    m.demo_command(cmd);
    while (readState().idle < 119) m.demo_frame();
    while ((readState().idle - 119) % 30 !== 0) m.demo_frame();
    r = step();
    pd = pixelDifferences(r.F);
    check(r.diff === 0 && pd === 0 && readState().colours === cmd - 20, `fluid: ${name}, a burst of it, equals the reference (${r.diff} values, ${pd} pixels differ)`);
  }
  st = readState();
  check(st.A.join() === [382.5, r.F.st.A[1], 30, 0].join() && st.B[0] === 45 && st.B[2] === 382.5, 'fluid: fire and ice, their middle channels flickering');
  m.demo_command(20);

  // Pause: nothing moves, nothing counts; resume.
  m.demo_command(3);
  r = step();
  check(r.work === 0 && r.diff === 0 && readState().frames === r.F.st.frames, 'fluid: paused, demo_frame updates nothing and the fluid stays as it was');
  m.demo_command(3);

  // Commands that are none change nothing.
  const before = new Uint8Array(m.memory.buffer.slice(state, state + 192));
  for (const cmd of [0, 2, 4, 9, 13, 19, 23, 29, 33, 39, 43, -1]) m.demo_command(cmd);
  const after = new Uint8Array(m.memory.buffer.slice(state, state + 192));
  check(before.every((x, k) => x === after[k]), 'fluid: commands that are none of these (0, 2, 4, 9, 13, 19, 23, 29, 33, 39, 43, -1) change nothing');

  // The fan: out where it starts, a frame of it blowing against the reference (fields and pixels,
  // on paper and on the dark), turned by its knob, moved by its housing (inside the grid's margin),
  // its power by the wheel over it and by the commands, the wheel elsewhere still the brush's, and
  // its drags pouring and pushing nothing.
  m.demo_command(40);
  st = readState();
  check(st.fanOn === 1 && st.fanX === 120 && st.fanY === 135 && st.dirX === 1 && st.dirY === 0 && st.power === 4 && st.mode === 0,
    'fluid: the Fan command puts a fan out at (120, 135) on the grid, facing right, at power 4');
  r = step();
  pd = pixelDifferences(r.F);
  let fanPixels = 0;
  for (const p of new Uint32Array(m.memory.buffer, frame, W * H)) if (p === st.fanColour || p === st.knobColour) fanPixels++;
  check(r.diff === 0 && pd === 0 && fanPixels > 300, `fluid: a frame with the fan blowing equals the reference, its drawing too (${r.diff} values, ${pd} pixels differ, ${fanPixels} fan pixels)`);
  m.demo_theme(1);
  r = step();
  pd = pixelDifferences(r.F);
  check(r.diff === 0 && pd === 0, `fluid: and on the dark, its knob mint (${r.diff} values, ${pd} pixels differ)`);
  m.demo_theme(0);
  // The knob, 13 cells in front: pixel ((133 - 0.75) 2, (135 - 0.75) 2). Pressing it, then moving
  // up, faces the fan toward the pointer; the frames of that drag stroke nothing.
  m.demo_pointer(264.5, 268.5, 1);
  check(readState().mode === 2, 'fluid: the main button on the knob starts turning the fan');
  m.demo_pointer(240, 220, 1);
  st = readState();
  const tx = f(f(f(240 * 0.5) + 0.75) - 120), ty = f(f(f(220 * 0.5) + 0.75) - 135), tl = f(Math.sqrt(f(f(tx * tx) + f(ty * ty))));
  check(st.dirX === f(tx / tl) && st.dirY === f(ty / tl) && st.fanX === 120 && st.fanY === 135,
    `fluid: turning faces the fan toward the pointer (${st.dirX.toFixed(4)}, ${st.dirY.toFixed(4)}), where it stands`);
  r = step();
  check(r.diff === 0, `fluid: a frame of that drag, which strokes nothing, equals the reference (${r.diff} values differ)`);
  m.demo_pointer(240, 220, 0);
  check(readState().mode === 0, 'fluid: letting go ends the turn');
  // The housing: pressed on the centre, moved, kept 8 cells inside the grid.
  m.demo_pointer(238.5, 268.5, 1);
  check(readState().mode === 1, 'fluid: the main button on the housing starts moving the fan');
  m.demo_pointer(900, 520, 1);
  st = readState();
  check(st.fanX === f(f(900 * 0.5) + 0.75) && st.fanY === f(f(520 * 0.5) + 0.75), `fluid: moving puts the fan under the pointer (${st.fanX}, ${st.fanY})`);
  m.demo_pointer(1000, 600, 1);
  st = readState();
  check(st.fanX === 472 && st.fanY === 262, 'fluid: and keeps it 8 cells inside the grid (472, 262)');
  r = step();
  check(r.diff === 0, `fluid: a frame of moving it, which strokes nothing, equals the reference (${r.diff} values differ)`);
  m.demo_pointer(1000, 600, 0);
  // Power: the wheel over the fan (one step a turn, 1 to 9) and the commands; the brush elsewhere.
  const fanPx = [f(f(472 - 0.75) * 2), f(f(262 - 0.75) * 2)], brushBefore = readState().brush;
  m.demo_wheel(fanPx[0], fanPx[1], -1);
  const up = readState().power;
  m.demo_wheel(fanPx[0], fanPx[1], 1);
  m.demo_wheel(fanPx[0], fanPx[1], 1);
  const down = readState().power;
  for (let k = 0; k < 12; k++) m.demo_command(41);
  const weakest = readState().power;
  for (let k = 0; k < 12; k++) m.demo_command(42);
  const strongest = readState().power;
  m.demo_wheel(100, 100, -1);
  check(up === 5 && down === 3 && weakest === 1 && strongest === 9 && readState().brush === f(brushBefore * f(1.15)) && readState().power === 9,
    `fluid: the wheel over the fan sets its power (4 to ${up}, then ${down}), Weaker and Stronger keep it within 1 to 9, the wheel elsewhere sizes the brush`);
  r = step();
  pd = pixelDifferences(r.F);
  check(r.diff === 0 && pd === 0, `fluid: the fan at power 9 in the corner equals the reference (${r.diff} values, ${pd} pixels differ)`);
  m.demo_command(40);
  st = readState();
  r = step();
  pd = pixelDifferences(r.F);
  check(st.fanOn === 0 && r.diff === 0 && pd === 0, 'fluid: the Fan command again takes it away');

  // Clear: all still; left alone, it stirs itself after 120 frames, and again every 30.
  m.demo_command(1);
  /**
   * Whether any of the module's dye is not 0.
   * @returns {boolean} some dye.
   */
  const anyDye = () => new Uint32Array(m.memory.buffer, dye, 4 * FLUID_CELLS).some((x) => x !== 0);
  const cleared = !new Uint32Array(m.memory.buffer, fields, 4214784 / 4).some((x) => x !== 0) && !anyDye() && readState().idle === 0;
  let quiet = true;
  for (let k = 1; k < 120; k++) { m.demo_frame(); quiet = quiet && !anyDye(); }
  m.demo_frame();
  check(cleared && quiet && anyDye(), 'fluid: clear empties every field and the dye; left alone, nothing moves for 119 frames, then it stirs itself');

  // Full screen at the screen's own pixels (round 6): demo_resize draws the same fluid at any size,
  // every pixel the grid at its own point (rows, then columns, interpolated), and the fan at that
  // size; the pointer comes in the drawn frame's pixels.
  m.demo_command(40);
  for (let k = 0; k < 3; k++) m.demo_frame();
  /**
   * How many pixels of the module's W x H frame differ from the reference drawing at that size.
   * @param {number} at the frame's address.
   * @param {number} w its width.
   * @param {number} h its height.
   * @returns {number} the differing pixels.
   */
  const differAt = (at, w, h) => {
    const want = fluidPixelsAny(snapshot(), w, h), got = new Uint32Array(m.memory.buffer, at, w * h);
    let n = 0;
    for (let i = 0; i < want.length; i++) if (want[i] !== got[i]) n++;
    return n;
  };
  const big = m.demo_resize(1920, 1080);
  /**
   * The drawn size and s as the module keeps them (state + 200, + 204, + 208).
   * @returns {number[]} the width, the height and s.
   */
  const sizes = () => { const d = new DataView(m.memory.buffer); return [d.getInt32(state + 200, true), d.getInt32(state + 204, true), d.getFloat32(state + 208, true)]; };
  check(big > 0 && sizes().join() === '1920,1080,2', 'fluid: demo_resize(1920, 1080) draws at twice the page, s = 2');
  m.demo_pointer(1000, 600, 0);
  check(readState().x === 500 && readState().y === 300, "fluid: the pointer comes in the drawn frame's pixels, halved to the page's");
  m.demo_frame();
  let bigDiffer = differAt(big, 1920, 1080);
  check(bigDiffer === 0 && readState().fanOn === 1,
    `fluid: at 1920 x 1080 every pixel is the grid at its own point and the fan is drawn at that size, as the reference (${bigDiffer} of 2,073,600 differ)`);
  const odd = m.demo_resize(2560, 1440);
  m.demo_frame();
  bigDiffer = differAt(odd, 2560, 1440);
  check(odd > 0 && bigDiffer === 0, `fluid: at 2560 x 1440 (s = ${sizes()[2]}) too, pixel for pixel (${bigDiffer} differ)`);
  check(m.demo_resize(962, 540) === 0 && m.demo_resize(3844, 2160) === 0 && m.demo_resize(1920, 2161) === 0 && sizes()[0] === 2560,
    'fluid: demo_resize refuses a width that is not a multiple of 4, one past 3840 and a height past 2160, and keeps its size');
  const pageAgain = m.demo_resize(W, H);
  m.demo_frame();
  const pd2 = pixelDifferences(snapshot());
  check(pageAgain === frame && sizes().join() === '960,540,1' && pd2 === 0,
    `fluid: back at 960 x 540 the frame is where it was, drawn at twice the grid again (${pd2} pixels differ)`);
}

const [life, swarm, ray, galaxy, cloth, fluid] = process.argv.slice(2);
if (life && life !== '-') await checkLife(life);
if (swarm && swarm !== '-') await checkSwarm(swarm);
if (ray && ray !== '-') await checkRay(ray);
if (galaxy && galaxy !== '-') await checkGalaxy(galaxy);
if (cloth && cloth !== '-') await checkCloth(cloth);
if (fluid && fluid !== '-') await checkFluid(fluid);
console.log(failures ? `${failures} failed` : 'all passed');
process.exit(failures ? 1 : 0);
