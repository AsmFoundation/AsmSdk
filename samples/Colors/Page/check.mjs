// check.mjs - plays SQLite's part for vec.wasm, and holds the distances against double precision. The page about Colors
// runs the module in SQLite itself.
//
//   dotnet build -c Release
//   node check.mjs [vec.wasm]
import { readFile } from "node:fs/promises";

const file = process.argv[2] ?? new URL("bin/Release/freestanding/browser-wasm/vec.wasm", import.meta.url);
const memory = new WebAssembly.Memory({ initial: 4 }), view = new DataView(memory.buffer);
/** What the module told SQLite last: a kind and a value. And what it holds of the memory it asked for. */
let said, held = new Set(), next = 65536, created;

/**
 * Reads a text of the module's.
 * @param {number} at Where it begins; it ends at a zero byte.
 * @returns {string} The text.
 */
const text = (at) => { const bytes = new Uint8Array(memory.buffer); return new TextDecoder().decode(bytes.subarray(at, bytes.indexOf(0, at))); };
/** A value as SQLite would hand it over: its place in this list. */
const values = [];
const sqlite3 = {
  sqlite3_malloc: (bytes) => { const at = next; next += bytes + 15 & ~15; held.add(at); new Uint8Array(memory.buffer, at, bytes).fill(0xcd); return at; },
  sqlite3_free: (at) => { if (!held.delete(at)) throw new Error("the module gave back what it did not have"); },
  sqlite3_create_function: (...args) => { created = [args[0], text(args[1]), ...args.slice(2)]; return 0; },
  sqlite3_value_blob: (value) => values[value].at,
  sqlite3_value_bytes: (value) => values[value].bytes,
  sqlite3_result_double: (context, number) => { said = ["number", number]; },
  sqlite3_result_null: () => { said = ["null"]; },
  sqlite3_result_error: (context, at, length) => { said = ["error", text(at), length]; },
};
const { exports } = new WebAssembly.Instance(new WebAssembly.Module(await readFile(file)), { env: { memory }, sqlite3 });

if (exports.sqlite3_vec_init(1234, 56) !== 0) throw new Error("the module refused to start");
if (JSON.stringify(created) !== JSON.stringify([1234, "vec_distance", 2, 0x200801, 0, 56, 0, 0])) throw new Error(`SQLite was asked for ${created}`);

/**
 * Asks for the distance of two vectors.
 * @param {number[] | null} a One, or null.
 * @param {number[] | null} b The other.
 * @returns {Array} What the module told SQLite.
 */
function distance(a, b) {
  values.length = 0;
  [a, b].forEach((vector, i) => {
    const at = 1024 + 8192 * i + 4;                         // a blob may begin anywhere, so not on 16 bytes
    if (vector) new Float32Array(memory.buffer, at, vector.length).set(vector);
    values.push({ at: vector?.length ? at : 0, bytes: 4 * (vector?.length ?? 0) });
  });
  view.setUint32(0, 0, true);
  view.setUint32(4, 1, true);
  said = undefined;
  exports.distance(99, 2, 0);
  if (held.size) throw new Error("the module kept memory of SQLite's");
  return said;
}

let count = 0;
for (let length = 1; length <= 400; length += length < 70 ? 1 : 33) {
  const [a, b] = [0, 1].map(() => Array.from({ length }, () => Math.fround(Math.random() - 0.5)));
  const [kind, number] = distance(a, b), exact = Math.hypot(...a.map((v, i) => v - b[i]));
  if (kind !== "number" || Math.abs(number - exact) > 2e-6 * exact) throw new Error(`${length} floats: ${kind} ${number}, not ${exact}`);
  count++;
}
if (distance([1, 2], [1, 2])[1] !== 0) throw new Error("a vector is some way from itself");
for (const [a, b] of [[null, [1]], [[1], null], [null, null], [[], []]]) if (distance(a, b)[0] !== "null") throw new Error(`NULL gave ${said}`);
if (distance([1, 2, 3], [1, 2]).join() !== "error,vec_distance: the two vectors differ in length,-1") throw new Error(`two lengths gave ${said}`);
console.log(`${count} lengths, every distance right`);
