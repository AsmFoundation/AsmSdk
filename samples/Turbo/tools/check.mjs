// check.mjs - compares every function of turbo.wasm with the one of FFmpeg that it replaces.
//
//   node tools/check.mjs                 every build that places.js knows
//   node tools/check.mjs 0.13.0          the builds with that in their name
//   node tools/check.mjs 0.13.0 --time   also says how long each function takes, the old one and the new one
//
// Both get the same arguments and the same pixels. Their results have to be equal, and so has every byte that they
// wrote, around the block as well as in it.
import { readFileSync } from "node:fs";
import { places } from "../places.js";
import { open } from "../turbo.js";
import { builds, load } from "./builds.mjs";
import { Probe } from "./probe.mjs";

/** How many calls each function gets, a third of them with each kind of pixels. */
const CALLS = 900;

const words = process.argv.slice(2), time = words.includes("--time"), part = words.find((w) => !w.startsWith("--")) ?? "";
const module = new WebAssembly.Module(readFileSync(new URL("../bin/Release/freestanding/browser-wasm/turbo.wasm", import.meta.url)));

/**
 * The shortest time that a call takes, of nine tries with 2,000 calls each.
 * @param {Function} f The function.
 * @param {number[]} given Its arguments.
 * @returns {number} Nanoseconds.
 */
function shortest(f, given) {
  let best = Infinity;
  for (let i = 0; i < 9; i++) {
    const start = performance.now();
    for (let j = 0; j < 2000; j++) f(...given);
    best = Math.min(best, performance.now() - start);
  }
  return best / 2000 * 1e6;
}

let wrong = 0, checked = 0;
for (const name of Object.keys(builds).filter((n) => n.includes(part))) {
  const { memory, table } = await open(await load(name)), known = places[table.length] ?? {};
  const own = new WebAssembly.Instance(module, { env: { memory } }).exports, probe = new Probe(memory);
  let same = 0;
  for (const [f, spots] of Object.entries(known)) {
    const theirs = table.get(spots[0][0]);
    let mistake = "";
    for (let call = 0; call < CALLS && !mistake; call++) {
      if (call % (CALLS / 3) === 0) probe.fill(call / (CALLS / 3));
      mistake = probe.difference(f, theirs, own[f]);
    }
    if (mistake) { wrong++; console.log(`  ${mistake}`); } else same++;
    if (time) {
      probe.fill(0);
      const given = probe.arguments(f), [old, now] = [theirs, own[f]].map((g) => shortest(g, given));
      console.log(`  ${f.padEnd(18)}${old.toFixed(0).padStart(6)} ns ${now.toFixed(0).padStart(6)} ns ${(old / now).toFixed(1).padStart(5)} times as fast`);
    }
  }
  checked += Object.keys(known).length;
  console.log(`${name}: ${same} of ${Object.keys(known).length} functions gave the same answer in all of ${CALLS} calls`);
}
// Nothing checked is no success either: the build is missing in places.js then, or its name was not right.
process.exit(wrong || !checked ? 1 : 0);
