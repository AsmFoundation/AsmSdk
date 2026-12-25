// module.mjs - reads from a WebAssembly file what JavaScript does not tell about a module: the types and the sizes of
// its functions. find.mjs needs the types: a function can only take the place of another one of exactly its type, and
// calling the few hundred of the right type is much faster, and much safer, than calling all of them.

/** The letters for the types of WebAssembly, as they are written below. */
const LETTERS = { 0x7f: "i", 0x7e: "l", 0x7d: "f", 0x7c: "d", 0x7b: "v", 0x70: "p", 0x6f: "e" };

/**
 * Describes the functions of a module.
 * @param {Uint8Array} bytes The whole .wasm file.
 * @returns {{types: string[], sizes: number[]}} By the number of the function, imported ones first: its type, such as
 * "iiii>i" for four i32 and an i32 as the result, and the size of its code in bytes, 0 for an imported one.
 * @throws {Error} It is not a WebAssembly file.
 */
export function describe(bytes) {
  let at = 8;
  if (Buffer.from(bytes.subarray(0, 4)).toString("latin1") !== "\0asm") throw new Error("not a WebAssembly file");
  // Numbers are written in groups of seven bits, the lowest first. The top bit of a byte says that more follow.
  const number = () => { let n = 0, shift = 0, b; do { b = bytes[at++]; n += (b & 127) * 2 ** shift; shift += 7; } while (b & 128); return n; };
  const list = (read) => Array.from({ length: number() }, read);
  const type = () => { const code = bytes[at++]; return LETTERS[code] ?? "?"; };
  const limits = () => { const flags = number(); number(); if (flags & 1) number(); };
  let signatures = [], imported = [], own = [], sizes = [];
  while (at < bytes.length) {
    const section = bytes[at++], end = number() + at;
    if (section === 1) {                                                // the types, each once
      signatures = list(() => { at++; const from = list(type); return `${from.join("")}>${list(type).join("")}`; });
    } else if (section === 2) {                                         // the imports; only functions have a number here
      list(() => {
        for (const _ of [0, 1]) { const size = number(); at += size; }  // the module's name and its own
        const kind = bytes[at++];
        if (kind === 0) imported.push(number());
        else if (kind === 1) { at++; limits(); }
        else if (kind === 2) limits();
        else at += kind === 3 ? 2 : 0;
        if (kind === 4) { at++; number(); }
      });
    } else if (section === 3) own = list(number);                       // which type each function has
    else if (section === 10) sizes = list(() => { const size = number(); at += size; return size; });
    at = end;
  }
  return { types: [...imported, ...own].map((t) => signatures[t]), sizes: [...imported.map(() => 0), ...sizes] };
}
