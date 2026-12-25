// turbo.js - makes FFmpeg faster in a web page: puts the functions of turbo.wasm in the places of FFmpeg's own.
//
//   import createFFmpegCore from "https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.13.0/dist/esm/ffmpeg-core.js";
//   import { turbo } from "./turbo.js";
//
//   const core = await turbo(createFFmpegCore)();
//
// FFmpeg calls its fast functions through a table, so that it can choose the best ones for each processor. In a page
// it has no choice, because only those compiled from C are there. But JavaScript can write into the table, even while
// the program runs. No file of FFmpeg changes, and nothing has to be built again.
import { places } from "./places.js";

/**
 * Puts Turbo's functions into a build of FFmpeg that is ready.
 * @param {WebAssembly.Memory} memory Its memory. Turbo has none of its own and works in this one.
 * @param {WebAssembly.Table} table Its table of functions.
 * @param {string | URL | BufferSource} module Where turbo.wasm is, or its bytes.
 * @returns {Promise<number>} How many functions were replaced. 0 for a build that places.js does not know: it stays as
 * it is, and works as before.
 * @throws {Error} turbo.wasm is not at that address, or it is another file.
 */
export async function install(memory, table, module) {
  const known = places[table.length];
  if (!known) return 0;
  // The name of a function in a table is its number in the file that it comes from. One wrong number means another
  // build with a table of the same size. The functions would be somewhere else there, so nothing is touched.
  for (const spots of Object.values(known)) for (const [place, number] of spots) if (table.get(place)?.name !== String(number)) return 0;
  let bytes = module;
  if (!(module instanceof ArrayBuffer || ArrayBuffer.isView(module))) {
    // Not with instantiateStreaming: it refuses a file that the server does not call "application/wasm".
    const answer = await fetch(module);
    if (!answer.ok) throw new Error(`turbo.wasm did not load from ${module}: ${answer.status}`);
    bytes = await answer.arrayBuffer();
  }
  const { instance } = await WebAssembly.instantiate(bytes, { env: { memory } });
  for (const [name, spots] of Object.entries(known)) {
    for (const [place] of spots) table.set(place, instance.exports[name]);
  }
  return Object.keys(known).length;
}

/** The start before the next one. Two at the same time would catch each other's module, so each waits for the last. */
let before = Promise.resolve();

/**
 * Starts a build, and catches its memory and its table on the way. Its JavaScript shows them to nobody, but both are
 * exports of its WebAssembly module, and that has to come through one of two functions of the browser. Several may be
 * asked for at once; they start one after the other.
 * @param {(options?: object) => Promise<object>} create What the build's JavaScript exports.
 * @param {object} [options] What to give it.
 * @returns {Promise<{core: object, memory?: WebAssembly.Memory, table?: WebAssembly.Table}>} What "create" gave. A build
 * that keeps its table inside, as some of libav.js do, comes without one.
 */
export function open(create, options) {
  const mine = before.then(() => start(create, options));
  before = mine.catch(() => { });                                       // one that fails must not stop the next
  return mine;
}

/**
 * Does what "open" says, for one build. Nothing else that this file started may be starting meanwhile.
 * @param {(options?: object) => Promise<object>} create What the build's JavaScript exports.
 * @param {object} [options] What to give it.
 * @returns {Promise<{core: object, memory?: WebAssembly.Memory, table?: WebAssembly.Table}>} As "open" returns it.
 */
async function start(create, options) {
  const { instantiate, instantiateStreaming } = WebAssembly, seen = [];
  const watched = (original) => async (...given) => {
    const result = await original.apply(WebAssembly, given);
    seen.push(Object.values((result.instance ?? result).exports));
    return result;
  };
  WebAssembly.instantiate = watched(instantiate);
  if (instantiateStreaming) WebAssembly.instantiateStreaming = watched(instantiateStreaming);
  try {
    const core = await create(options), its = (exports, type) => exports.find((e) => e instanceof type);
    // Other parts of a page may start modules of their own at the same time. FFmpeg's table is by far the largest.
    const size = (exports) => its(exports, WebAssembly.Table)?.length ?? 0;
    const [ffmpeg = []] = seen.sort((a, b) => size(b) - size(a));
    return { core, memory: its(ffmpeg, WebAssembly.Memory), table: its(ffmpeg, WebAssembly.Table) };
  } finally {
    WebAssembly.instantiate = instantiate;
    if (instantiateStreaming) WebAssembly.instantiateStreaming = instantiateStreaming;
  }
}

/**
 * Wraps the function that starts a build, so that Turbo is in everything it starts.
 * @param {(options?: object) => Promise<object>} create What the build's JavaScript exports: createFFmpegCore of
 * ffmpeg.wasm, or LibAVFactory of libav.js.
 * @param {string | URL | BufferSource} [module] Where turbo.wasm is, or its bytes. Next to this file, if nothing is said.
 * @returns {(options?: object) => Promise<object>} The same function, with one difference: the "turbo" of what it
 * gives says how many functions were replaced. With 0 it is FFmpeg as it was published.
 */
export function turbo(create, module = new URL("turbo.wasm", import.meta.url)) {
  return async (options) => {
    const { core, memory, table } = await open(create, options);
    core.turbo = memory && table ? await install(memory, table, module) : 0;
    return core;
  };
}
