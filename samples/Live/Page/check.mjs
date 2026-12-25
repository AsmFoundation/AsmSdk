// check.mjs - holds the small assembler of the page about Live against AsmSdk. For the same lines, both have to make the
// same module, byte for byte.
//
//   node check.mjs write <a folder> <scene.wasm.s>
//       writes that source once for each of the page's three looks, with the look's lines in the place of scene_look's
//   node check.mjs compare <the scene.wasm that was built first> <a look's name> <the scene.wasm with its lines>
//
// Between the two, somebody has to build what the first one wrote: AsmSdk's own test does.
import { mkdir, readFile, writeFile } from "node:fs/promises";
import { join } from "node:path";

const page = new URL("../../../docs/examples/media/live/", import.meta.url);
const { assemble, patch } = await import(new URL("assembler.js", page));
/** The page's looks, taken out of its script: that one draws, and cannot run here. */
const looks = new Function(`return ${/const LOOKS = (\{[\s\S]*?\n\});/.exec(await readFile(new URL("scene.js", page), "utf8"))[1]};`)();

/**
 * Writes a number as llvm-mc takes it: in hex, exactly what 32 bits hold. A decimal that is no such number is refused.
 * @param {string} text A decimal, as a reader would type it.
 * @returns {string} The same number, such as 0x1.ccccccp-1.
 */
function exact(text) {
  const bits = new Uint32Array(new Float32Array([Number(text)]).buffer)[0], power = (bits >>> 23 & 255) - 127;
  return `${bits >>> 31 ? "-" : ""}0x1.${((bits & 0x7fffff) << 1).toString(16).padStart(6, "0")}p${power}`;
}

const [what, ...rest] = process.argv.slice(2);
if (what === "write") {
  const [folder, file] = rest, source = await readFile(file, "utf8"), body = /(\.local v128, v128, v128, v128\r?\n)[\s\S]*?(ENDFUNCTION scene_look)/;
  if (!body.test(source)) throw new Error("scene_look is not where it was");
  for (const [name, lines] of Object.entries(looks)) {
    const text = lines.replace(/(f32\.const )(\S+)/g, (_, instruction, number) => instruction + exact(number));
    await mkdir(join(folder, name), { recursive: true });
    await writeFile(join(folder, name, "scene.wasm.s"), source.replace(body, (_, first, last) => `${first}${text}\n${last}`));
  }
  console.log(Object.keys(looks).join(" "));
} else if (what === "compare") {
  const [first, name, built] = rest, [before, want] = await Promise.all([first, built].map((file) => readFile(file)));
  const made = Buffer.from(patch(before, "scene_look", assemble(looks[name])));
  if (!made.equals(want)) throw new Error(`${name}: the page makes ${made.length} bytes and AsmSdk ${want.length}, different from byte ${made.findIndex((byte, i) => byte !== want[i])} on`);
  console.log(`${name}: ${made.length} bytes, the same`);
} else {
  console.error("usage: check.mjs write <folder> <scene.wasm.s> | compare <built> <look> <with its lines>");
  process.exitCode = 2;
}
