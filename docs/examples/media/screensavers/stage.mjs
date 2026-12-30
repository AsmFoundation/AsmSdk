/**
 * Plays one screensaver: loads its module, starts the helper threads and calls the saver for every picture that the
 * screen shows. It is a worker and not part of the page, because the module sleeps until its threads are done, and a
 * browser does not let a page's own thread sleep.
 *
 * From the page: { canvas, show, size, threads, seed } once, and then { size }, { seen }, { hand } or { ask } whenever
 *                there is something to say.
 * To the page:   { playing } with the first picture, { told } twice a second, { answer } to an { ask }, and { failed }
 *                when it cannot go on.
 */
import { Kit } from "./kit.mjs";

/** What the page wants at the moment: the picture's size in pixels, whether anybody sees it, and where the mouse is. */
const wanted = { size: [2, 2], seen: true, hand: null };
/** Questions of the page that wait for their answer. They are answered between two pictures. */
const asked = [];
/** What the page may ask of every saver, beside the saver's own functions. */
const tools = {
  /**
   * What a picture costs, the graphics chip's work included. Normally the two work at the same time, and a picture that is
   * drawn sixty times a second does not tell how much room is left.
   * @param {object} saver The saver that plays.
   * @param {Kit} kit What it draws with.
   * @param {number} [pictures] How many pictures to draw, one directly after the other.
   * @returns {{whole: number, own: number, module: number}} Milliseconds for each picture: all of it, the part of this
   *   thread and its helpers, and the module's part in that.
   */
  cost(saver, kit, pictures = 60) {
    const pixel = new Uint8Array(4), read = () => kit.gl.readPixels(0, 0, 1, 1, kit.gl.RGBA, kit.gl.UNSIGNED_BYTE, pixel);   // waits until everything is drawn
    const { crew } = saver, exports = Object.fromEntries(Object.entries(crew.exports).map(([name, work]) => [name, typeof work !== "function" ? work : (...values) => {
      const start = performance.now(), answer = work(...values);
      module += performance.now() - start;
      return answer;
    }]));
    let own = 0, module = 0;
    saver.crew = { ...crew, exports };
    read();
    const began = performance.now();
    for (let i = 0; i < pictures; i++) {
      const start = performance.now();
      saver.frame((saver.now ?? 0) + 1 / 60, 1 / 60);
      own += performance.now() - start;
      read();
    }
    const whole = performance.now() - began;
    saver.crew = crew;
    return { whole: whole / pictures, own: own / pictures, module: module / pictures };
  },
};

/**
 * Loads a module and starts its threads.
 * @param {string} name The module's name. `{name}.wasm` is in this folder.
 * @param {number} most The most memory it may use, in pages of 64 KiB: what its project tells the linker.
 * @param {number} threads How many threads shall work, this one included.
 * @returns {Promise<{exports: object, memory: WebAssembly.Memory, threads: number}>} The module, ready to work.
 * @throws {Error} When the browser refuses the module or a thread does not start.
 */
async function hire(name, most, threads) {
  const response = await fetch(new URL(`${name}.wasm`, import.meta.url));
  if (!response.ok) throw new Error(`${name}.wasm: ${response.status}`);
  const module = await WebAssembly.compile(await response.arrayBuffer());
  const memory = new WebAssembly.Memory({ initial: 2, maximum: most, shared: true });
  await Promise.all(Array.from({ length: threads - 1 }, () => new Promise((resolve, reject) => {
    const helper = new Worker(new URL("helper.mjs", import.meta.url), { type: "module" });
    helper.onmessage = () => resolve();
    helper.onerror = ({ message }) => reject(new Error(`helper.mjs: ${message}`));
    helper.postMessage({ module, memory });
  })));
  const { exports } = await WebAssembly.instantiate(module, { env: { memory } });
  exports.crew_size(threads - 1);
  return { exports, memory, threads };
}

/**
 * Plays a saver for as long as the page is open.
 * @param {object} order The page's first message.
 * @param {OffscreenCanvas} order.canvas Where to draw.
 * @param {string} order.show Which saver: the name of its script.
 * @param {number} [order.threads] How many threads; without a number, most of what the computer has.
 * @param {number} [order.seed] The same seed plays the same show, which is good for tests and pictures.
 * @returns {Promise<never>} It does not resolve.
 * @throws {Error} When the module, a thread or the graphics chip is missing.
 */
async function play({ canvas, show, threads, seed }) {
  const { Saver } = await import(`./${show}.mjs`);
  // Without the server's two headers a page may not share its memory, and has to do with one thread. A saver uses all
  // cores for a part of each picture. Some are left for the rest of the computer.
  const many = Math.min(16, Math.max(1, Math.round((navigator.hardwareConcurrency || 2) * 0.6)));
  const crew = await hire(Saver.module, Saver.memory, crossOriginIsolated ? threads || many : 1);
  const kit = new Kit(canvas, Saver.look);
  const saver = new Saver(kit, crew, seed ?? Math.random() * 2 ** 32 >>> 0);
  await kit.ready();

  let last = 0, now = 0, pictures = 0, since = 0, busy = 0, slow = 0, first = true;
  for (;;) {
    const time = await new Promise(requestAnimationFrame);
    if (!wanted.seen) {                                 // nobody looks: every core would work for nothing
      await new Promise((resolve) => setTimeout(resolve, 200));
      last = 0;
      continue;
    }
    if (kit.fit(...wanted.size)) await saver.fit(kit.w, kit.h);
    const dt = last ? Math.min(0.05, (time - last) / 1000) : 1 / 60;
    if (last && time - last < 200) {
      since += time - last;
      pictures++;
    }
    last = time;
    now += dt;
    while (asked.length) {
      const { ask, with: values = [], number } = asked.shift();
      postMessage({ answer: await (ask in tools ? tools[ask](saver, kit, ...values) : saver[ask](...values)), number });
    }
    const began = performance.now();
    saver.hand = wanted.hand;
    await saver.frame(now, dt);
    busy += performance.now() - began;
    if (first) postMessage({ playing: true });
    first = false;
    if (since > 500) {
      const rate = pictures * 1000 / since;
      postMessage({ told: { ...saver.told(), rate, busy: busy / pictures, threads: crew.threads, picture: [kit.w, kit.h] } });
      // Three seconds with too few pictures: the computer has more to do than when the saver tried it out. The picture gets
      // smaller, and when it is small already, the saver takes less upon itself.
      slow = rate < 28 ? slow + since : 0;
      if (slow > 3000) {
        slow = 0;
        if (!kit.lower()) saver.ease();
      }
      pictures = since = busy = 0;
    }
  }
}

onmessage = ({ data }) => {
  if (data.ask) asked.push(data);
  for (const name of ["size", "seen", "hand"]) if (name in data) wanted[name] = data[name];
  if (data.canvas) play(data).catch((error) => { console.error(error); postMessage({ failed: String(error.message ?? error) }); });
};
