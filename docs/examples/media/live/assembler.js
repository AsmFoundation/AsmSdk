// assembler.js - assembles the few lines that a reader writes on the page about Live, and puts them into the module that
// AsmSdk built, in the place of its function scene_look. On a computer, AsmSdk does this with the whole file.
//
// The language is LLVM's for WebAssembly, as in samples/Live/Page/scene.wasm.s: an instruction takes its operands from
// a stack and leaves its result there. Known here are the locals, the numbers, and what works on four pixels at once.

/** The kinds of values, by the letter that stands for each below. */
const KINDS = { v: "four numbers", f: "one number", i: "a whole number" };

/** Each instruction: its bytes, what it takes from the stack (the last on top) and what it leaves. */
const INSTRUCTIONS = new Map();

/**
 * Adds instructions of one shape, whose numbers follow each other.
 * @param {string} names Their names, separated by spaces. A "-" leaves a number out.
 * @param {number} first The number of the first one, after the byte 0xFD that all vector instructions begin with.
 * @param {string} takes Kinds, one letter each.
 * @param {string} leaves The kind of the result.
 */
function add(names, first, takes, leaves) {
  names.split(" ").forEach((name, i) => {
    const number = first + i;
    if (name !== "-") INSTRUCTIONS.set(name, { bytes: [0xfd, ...unsigned(number)], takes, leaves });
  });
}
add("i32x4.splat - f32x4.splat", 17, "i", "v");
INSTRUCTIONS.get("f32x4.splat").takes = "f";
add("f32x4.eq f32x4.ne f32x4.lt f32x4.gt f32x4.le f32x4.ge", 65, "vv", "v");
add("v128.not", 77, "v", "v");
add("v128.and v128.andnot v128.or v128.xor", 78, "vv", "v");
add("v128.bitselect", 82, "vvv", "v");
add("f32x4.ceil f32x4.floor f32x4.trunc f32x4.nearest", 103, "v", "v");
add("i32x4.shl i32x4.shr_s i32x4.shr_u", 171, "vi", "v");
add("i32x4.add - - i32x4.sub - - - i32x4.mul", 174, "vv", "v");
add("f32x4.abs f32x4.neg - f32x4.sqrt", 224, "v", "v");
add("f32x4.add f32x4.sub f32x4.mul f32x4.div f32x4.min f32x4.max f32x4.pmin f32x4.pmax", 228, "vv", "v");
add("i32x4.trunc_sat_f32x4_s i32x4.trunc_sat_f32x4_u f32x4.convert_i32x4_s f32x4.convert_i32x4_u", 248, "v", "v");
["f32.sqrt", "f32.add", "f32.sub", "f32.mul", "f32.div"].forEach((name, i) => INSTRUCTIONS.set(name, { bytes: [0x91 + i], takes: i ? "ff" : "f", leaves: "f" }));

/** A line that cannot be assembled. The message begins with its number. */
export class LineError extends Error { }

/**
 * Writes a number the way WebAssembly stores it: seven bits a byte, the lowest first.
 * @param {number} number Zero or more.
 * @returns {number[]} Its bytes.
 */
function unsigned(number) {
  const bytes = [];
  do {
    bytes.push(number & 127 | (number > 127 ? 128 : 0));
    number >>>= 7;
  } while (number);
  return bytes;
}

/**
 * Writes a 32-bit float.
 * @param {number} number Its value, which is rounded to what 32 bits hold.
 * @returns {number[]} Four bytes.
 */
const float = (number) => [...new Uint8Array(new Float32Array([number]).buffer)];

/**
 * Reads a number as the assembler does: decimal, or hex with a power of two, such as 0x1.8p+0.
 * @param {string} text What stands behind the instruction.
 * @returns {number} Its value. Not a number, when it is none.
 */
function read(text = "") {
  const hex = /^(-?)0x([0-9a-f]+)(?:\.([0-9a-f]*))?(?:p([+-]?\d+))?$/i.exec(text);
  if (!hex) return /^-?(\d+\.?\d*|\.\d+)(e[+-]?\d+)?$/i.test(text) ? Number(text) : NaN;
  const [, sign, whole, rest = "", power = "0"] = hex;
  return (sign ? -1 : 1) * parseInt(whole + rest, 16) * 2 ** (Number(power) - 4 * rest.length);
}

/**
 * Turns the reader's lines into the body of a function that takes two vectors and leaves one.
 * @param {string} text One instruction a line; what follows // is for people.
 * @returns {number[]} The body: four more locals for vectors, the instructions, the end.
 * @throws {LineError} When a line is no instruction known here, or does not find on the stack what it takes.
 */
export function assemble(text) {
  const bytes = [1, 4, 0x7b], stack = [];
  text.split("\n").forEach((line, i) => {
    const [name, ...operands] = line.replace(/\/\/.*/, "").replaceAll(",", " ").trim().split(/\s+/);
    if (!name) return;
    /**
     * Stops, with this line's number in front.
     * @param {string} message What is wrong with it.
     * @throws {LineError} Always.
     */
    const stop = (message) => { throw new LineError(`line ${i + 1}: ${message}`); };
    /**
     * Takes values from the stack.
     * @param {string} kinds One letter for each, the top of the stack last.
     * @throws {LineError} When there are too few, or one of another kind.
     */
    const take = (kinds) => {
      for (const kind of [...kinds].reverse()) {
        if (!stack.length) stop(`${name} takes ${kinds.length === 1 ? "a value" : `${kinds.length} values`}, and the stack has too few`);
        const top = stack.pop();
        if (top !== kind) stop(`${name} takes ${KINDS[kind]}, and on the stack is ${KINDS[top]}`);
      }
    };
    /**
     * Reads the one operand.
     * @param {string} what What it has to be, for the message.
     * @returns {number} Its value.
     * @throws {LineError} When it is missing or no number.
     */
    const number = (what) => {
      const value = read(operands[0]);
      if (operands.length !== 1 || Number.isNaN(value)) stop(`${name} needs ${what}`);
      return value;
    };
    const local = { "local.get": 0x20, "local.set": 0x21, "local.tee": 0x22 }[name];
    if (local) {
      const which = number("the number of a local, 0 to 5");
      if (!Number.isInteger(which) || which < 0 || which > 5) stop("the locals are 0 to 5");
      if (local !== 0x20) take("v");
      if (local !== 0x21) stack.push("v");
      bytes.push(local, which);
    } else if (name === "f32.const") {
      bytes.push(0x43, ...float(number("a number, such as 0.5")));
      stack.push("f");
    } else if (name === "i32.const") {
      const value = number("a whole number from 0 to 63");
      if (!Number.isInteger(value) || value < 0 || value > 63) stop("only 0 to 63 here");
      bytes.push(0x41, value);
      stack.push("i");
    } else if (name === "v128.const") {
      const values = operands.map(read);
      if (values.length !== 4 || values.some(Number.isNaN)) stop("v128.const needs four numbers");
      bytes.push(0xfd, 12, ...values.flatMap(float));
      stack.push("v");
    } else {
      const known = INSTRUCTIONS.get(name) ?? stop(`${name} is no instruction that this page knows`);
      if (operands.length) stop(`${name} has no operands. It takes them from the stack`);
      take(known.takes);
      bytes.push(...known.bytes);
      stack.push(known.leaves);
    }
  });
  if (stack.join("") !== "v") throw new LineError(`at the end: one value has to be left, and there ${stack.length === 1 ? "is another kind" : stack.length ? `are ${stack.length}` : "is none"}`);
  return [...bytes, 0x0b];
}

/**
 * Puts a new body in the place of one exported function's.
 * @param {Uint8Array} module A module as it was built.
 * @param {string} name The function's name among the exports.
 * @param {number[]} body What assemble() made.
 * @returns {Uint8Array} The new module.
 * @throws {Error} When the module has no such function.
 */
export function patch(module, name, body) {
  let at = 8;
  /** Reads the next number. */
  const next = () => {
    let value = 0;
    for (let shift = 0; ; shift += 7) {
      const byte = module[at++];
      value |= (byte & 127) << shift;
      if (byte < 128) return value;
    }
  };
  let imported = 0, wanted = -1;
  const parts = [module.subarray(0, 8)];
  while (at < module.length) {
    const start = at, id = module[at++], size = next(), end = at + size;
    if (id === 2) {                                     // imports: functions among them are numbered first
      for (let left = next(); left > 0; left--) {
        for (let text = 0; text < 2; text++) { const length = next(); at += length; }     // two names
        const kind = module[at++];
        if (kind === 0) { next(); imported++; } else if (kind === 2) { if (next() & 1) next(); next(); } else throw new Error("an import that this page does not know");
      }
    } else if (id === 7) {                              // exports: a name, a kind and a number each
      for (let left = next(); left > 0; left--) {
        const length = next(), text = new TextDecoder().decode(module.subarray(at, at += length)), kind = module[at++], number = next();
        if (kind === 0 && text === name) wanted = number - imported;
      }
    }
    if (id !== 10) parts.push(module.subarray(start, end));
    else {                                              // the code: how many functions, then each one's size and body
      if (wanted < 0) throw new Error(`the module exports no function ${name}`);
      const count = next(), code = [...unsigned(count)];
      for (let i = 0; i < count; i++) {
        const length = next(), old = module.subarray(at, at += length), use = i === wanted ? body : old;
        code.push(...unsigned(use.length), ...use);
      }
      parts.push(Uint8Array.from([10, ...unsigned(code.length), ...code]));
    }
    at = end;
  }
  const whole = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0));
  parts.reduce((offset, part) => { whole.set(part, offset); return offset + part.length; }, 0);
  return whole;
}
