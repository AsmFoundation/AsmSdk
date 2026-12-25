// find.mjs - finds the functions that Turbo can replace in a WebAssembly build of FFmpeg.
//
//   node tools/find.mjs some-ffmpeg.wasm      says where they are, as an entry for places.js
//   node tools/find.mjs                       does it for every build that builds.mjs knows, and writes places.js
//
// A published build has no names in it. So this asks: it calls every function in the build's table that has the right
// type, with the same pixels as Turbo's own, and keeps those that give the same answers. The others are something else
// and get arguments that they do not expect. That is why FFmpeg is not running here: the module stands alone, and
// whatever calls out of it is stopped. A function that never comes back is stopped too, and the search goes on.
import { readFileSync, writeFileSync } from "node:fs";
import { basename } from "node:path";
import { fileURLToPath } from "node:url";
import { setFlagsFromString } from "node:v8";
import { Worker, isMainThread, workerData } from "node:worker_threads";
import { builds, get } from "./builds.mjs";
import { describe } from "./module.mjs";
import { Probe, kind as kindOf } from "./probe.mjs";

/** How many calls a function has to answer correctly, with each kind of pixels. */
const ROUNDS = 40;

/** How many threads ask at the same time. Each has a copy of the build in its memory, about 50 MB. */
const THREADS = 4;

/** The largest function to ask, in bytes of code. The largest of those that Turbo replaces has 4,090 so far. */
const LARGEST = 8000;

/** Turbo's module, as "dotnet build -c Release" leaves it. */
const TURBO = new URL("../bin/Release/freestanding/browser-wasm/turbo.wasm", import.meta.url);

/**
 * Starts a build without the JavaScript that belongs to it.
 * @param {WebAssembly.Module} module A build of FFmpeg.
 * @returns {Promise<{memory?: WebAssembly.Memory, table?: WebAssembly.Table}>} Its memory and its table, as far as it
 * shows them. A build for several threads gets its memory from outside; it comes back with neither.
 */
async function alone(module) {
  const imports = {};
  for (const { module: from, name, kind } of WebAssembly.Module.imports(module)) {
    if (kind !== "function") return {};
    (imports[from] ??= {})[name] = () => { throw new Error("it called out"); };
  }
  const all = Object.values((await WebAssembly.instantiate(module, imports)).exports);
  return { memory: all.find((e) => e instanceof WebAssembly.Memory), table: all.find((e) => e instanceof WebAssembly.Table) };
}

/**
 * Tries one thread's share of the candidates, and marks the ones that answer correctly.
 * @param {object} share What the thread was given.
 * @param {WebAssembly.Module} share.module The build.
 * @param {WebAssembly.Module} share.turbo Turbo.
 * @param {[string, number][]} share.candidates One of Turbo's names and a place in the table, for each question.
 * @param {number} share.from The first question that is this thread's.
 * @param {number} share.to The one after its last.
 * @param {number} share.kind The kind of pixels, as Probe.fill takes it.
 * @param {Int32Array} share.now Shared memory: the question that the thread is at.
 * @param {Uint8Array} share.right Shared memory: 1 for each question that was answered correctly.
 */
async function answer({ module, turbo, candidates, from, to, kind, now, right }) {
  let table, own, probe, clean, broken = Infinity, last;
  for (let i = from; i < to; i++) {
    const [name, place] = candidates[i];
    // A function that was stopped by an error has not given back its part of the stack. After some of them it would
    // be used up, so it is time for a new copy of the build.
    if (broken > 50) {
      const copy = await alone(module), words = new Int32Array(copy.memory.buffer);
      let used = words.length;
      while (used && !words[used - 1]) used--;
      clean = words.slice(0, used);
      ({ exports: own } = await WebAssembly.instantiate(turbo, { env: { memory: copy.memory } }));
      ({ table } = copy);
      probe = new Probe(copy.memory);
      probe.fill(kind);
      broken = 0;
    } else if (place !== last) {
      // The one before may have written anywhere, also over tables that this one needs.
      probe.look();
      probe.ints.set(clean);
    }
    last = place;
    Atomics.store(now, 0, i);
    let same = true;
    try {
      for (let round = 0; round < ROUNDS && same; round++) same = probe.difference(name, own[name], table.get(place)) === "";
    } catch {                                                           // it called out, or it read outside the memory
      same = false;
      broken++;
    }
    if (same) right[i] = 1;
  }
}

/**
 * Asks all candidates with one kind of pixels.
 * @param {object} job What "answer" needs: both modules, the candidates, and the kind.
 * @returns {Promise<{left: [string, number][], stopped: number}>} The candidates that answered correctly, and how
 * many had to be stopped.
 */
async function ask(job) {
  // Shared with the threads, so that nothing is lost when one is stopped.
  const right = new Uint8Array(new SharedArrayBuffer(job.candidates.length));
  let stopped = 0;
  await Promise.all(Array.from({ length: THREADS }, async (_, share) => {
    const now = new Int32Array(new SharedArrayBuffer(4)), cut = (n) => Math.round(job.candidates.length * n / THREADS);
    for (let from = cut(share), to = cut(share + 1), done = from === to; !done;) {
      now[0] = -1;
      const thread = new Worker(new URL(import.meta.url), { workerData: { ...job, from, to, now, right } });
      let last = -1;
      const watch = setInterval(() => {
        const at = Atomics.load(now, 0);
        if (at >= 0 && at === last) thread.terminate();                 // more than half a second with one function
        last = at;
      }, 500);
      const code = await new Promise((resolve, reject) => { thread.on("exit", resolve).on("error", reject); });
      clearInterval(watch);
      if (code) {
        // It would not come back from the same arguments under another name either.
        const [name, place] = job.candidates[from = now[0]];
        while (from < to && job.candidates[from][1] === place && kindOf(job.candidates[from][0]) === kindOf(name)) from++;
        stopped++;
      }
      done = !code || from === to;
    }
  }));
  return { left: job.candidates.filter((_, i) => right[i]), stopped };
}

/**
 * Finds the places of Turbo's functions in one build.
 * @param {string} file Its .wasm file.
 * @returns {Promise<{size: number, found: Record<string, [number, number][]>, missing: string[], asked: number, stopped: number}>}
 * The size of its table. For each function that is there: its places, each with the number that the function has in the
 * file. The names of those that are not there. How many functions were asked, and how many had to be stopped.
 * @throws {Error} The build does not show its memory and its table, so nothing can be put into it.
 */
export async function find(file) {
  const bytes = readFileSync(file), module = await WebAssembly.compile(bytes), { memory, table } = await alone(module);
  if (!memory || !table) throw new Error(`${basename(file)} keeps its ${memory ? "table" : "memory"} to itself`);
  const turboBytes = readFileSync(TURBO), turbo = await WebAssembly.compile(turboBytes);
  const own = Object.entries((await WebAssembly.instantiate(turbo, { env: { memory } })).exports);
  // In JavaScript the name of a function out of a module is its number there.
  const theirs = describe(bytes), ours = describe(turboBytes), places = {}, candidates = [];
  for (let place = 0; place < table.length; place++) {
    const number = table.get(place)?.name;
    if (number) (places[number] ??= []).push(place);
  }
  for (const [number, [place]] of Object.entries(places)) {
    if (theirs.sizes[number] > LARGEST) continue;
    for (const [name, mine] of own) if (theirs.types[number] === ours.types[mine.name]) candidates.push([name, place]);
  }
  const asked = new Set(candidates.map(([, place]) => place)).size;
  let left = candidates, stopped = 0;
  // Small numbers first: whatever a strange function reads as a length is a short one then, and it comes back. Only
  // one that gets these right sees noise, then black and white, then a ramp.
  for (const kind of [3, 0, 1, 2]) {
    const result = await ask({ module, turbo, candidates: left, kind });
    left = result.left;
    stopped += result.stopped;
  }
  const found = {};
  for (const [name, place] of left) {
    const number = table.get(place).name;
    (found[name] ??= []).push(...places[number].map((spot) => [spot, Number(number)]));
  }
  return { size: table.length, found, missing: own.map(([name]) => name).filter((name) => !found[name]), asked, stopped };
}

/**
 * One build's entry in places.js.
 * @param {string} title What to call it.
 * @param {{size: number, found: object}} result What "find" returned.
 * @returns {string} Lines of JavaScript.
 */
const entry = (title, { size, found }) =>
  `  // ${title}\n  ${size}: {\n${Object.entries(found).map(([name, places]) => `    ${name}: ${JSON.stringify(places)},\n`).join("")}  },\n`;

/**
 * What was found, in one line, and in a second one what was not.
 * @param {string} title What to call the build.
 * @param {object} result What "find" returned.
 * @param {number} start When the search began, as performance.now() gave it.
 * @returns {string} The text.
 */
const report = (title, { size, found, missing, asked, stopped }, start) =>
  `${title}: ${Object.keys(found).length} functions in ${Object.values(found).flat().length} places. ${asked} functions asked, ${stopped} had to be stopped, ${((performance.now() - start) / 1000).toFixed(1)} s.${missing.length ? `\n  not there: ${missing.join(" ")}` : ""}`;

// V8's optimizing compiler leaves out of some loops what makes it possible to stop them. Its quick one never does.
setFlagsFromString("--liftoff-only");
if (!isMainThread) await answer(workerData);
else if (process.argv[2]) {
  const start = performance.now(), title = basename(process.argv[2]), result = await find(process.argv[2]);
  console.log(report(title, result, start));
  console.log(entry(title, result));
} else {
  let text = "";
  for (const name of Object.keys(builds)) {
    const start = performance.now(), result = await find((await get(name)).wasm);
    console.log(report(name, result, start));
    text += entry(name, result);
  }
  writeFileSync(fileURLToPath(new URL("../places.js", import.meta.url)), `// places.js - where the functions that Turbo replaces are in the table of each build of FFmpeg. Written by
// tools/find.mjs.
// A build is known by the size of its table. For each function: its places there, and the number that the function in
// that place has in the build's file, so that turbo.js can see whether it is the build that is meant.
export const places = {
${text}};
`);
}
