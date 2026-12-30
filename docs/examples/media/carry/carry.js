// carry.js - the loop of the page about Carry, one instruction at a time: what each one does, and how the carry gets from
// one part of a number to the next.
//
// Nothing of the assembly runs here: a page has no such processor. The two lists are the text in samples/Carry/carry.cs and
// what the package makes of it for ARM64, and a test compares them with both. The parts have 16 bits here and not 64, so that
// they fit on the page.
import { begin, calm, giveUp, watch } from "../live.js";

/** How many parts the numbers have. */
const PARTS = 5;

/**
 * What an instruction works on.
 * @typedef {object} State
 * @property {number[]} to The number that is changed, its lowest part first.
 * @property {number[]} from The number that is added.
 * @property {number[]} into For each part whether something was carried into it.
 * @property {number} part The part that both pointers are at.
 * @property {number} next Where the first of them is already.
 * @property {number} count How many parts are left.
 * @property {number} flag The carry flag.
 * @property {number} carry The C# variable of that name.
 * @property {Object<string, number>} registers The registers that the text uses itself.
 */

/** A part as it is written: four digits. @param {number} n The part. @returns {string} The text. */
const hex = (n) => n.toString(16).padStart(4, "0");

/**
 * Adds the part from the other number and the carry, which is what the whole loop is for.
 * @param {State} s The state.
 * @param {number} a The part of the one number.
 * @param {number} b The part of the other one.
 * @returns {[number, string]} What stays in this part, and a sentence about it.
 */
function add(s, a, b) {
  const sum = a + b + s.flag, text = `${hex(a)} + ${hex(b)}${s.flag ? " + 1" : ""} = ${sum.toString(16).padStart(4, "0")}`;
  s.flag = sum >> 16;
  if (s.part + 1 < PARTS) s.into[s.part + 1] = s.flag;
  return [sum & 0xffff, s.flag ? `${text}. One digit too many: it goes into the carry flag.` : `${text}. Nothing to carry.`];
}

/**
 * The end of a turn: one part less, and back to the beginning while there are more.
 * @param {State} s The state.
 * @returns {number | undefined} The line to go on with.
 */
const again = (s) => (s.count > 0 ? (s.part = s.next, 1) : undefined);

/** Says that an instruction does not touch the flag. */
const KEEPS = "The carry flag stays as it is.";

/** For each CPU the lines, and what each does. It returns a sentence, or a sentence and the line that comes next. */
const PROGRAMS = {
  x64: [
    ["        clc", (s) => (s.flag = 0, "The carry flag is 0 at the beginning.")],
    [".next:  mov     rax, [from]", (s) => (s.registers.rax = s.from[s.part], `rax gets ${hex(s.from[s.part])}. ${KEEPS}`)],
    ["        adc     [to], rax", (s) => { const [sum, text] = add(s, s.to[s.part], s.registers.rax); s.to[s.part] = sum; return text; }],
    ["        lea     from, [from + 8]", (s) => (s.next = s.part + 1, `from goes to the next part. ${KEEPS}`)],
    ["        lea     to, [to + 8]", () => `to goes there, too. ${KEEPS}`],
    ["        dec     count", (s) => (s.count--, `${s.count} left. dec sets every flag but the carry flag.`)],
    ["        jnz     .next", (s) => [s.count > 0 ? "There are more, and the carry comes along." : "That was the last one.", again(s)]],
    ["        adc     carry, 0", (s) => (s.carry += s.flag, `C#'s variable carry is ${s.carry} now, and C# goes on.`)],
  ],
  arm64: [
    ["    cmn     wzr, wzr", (s) => (s.flag = 0, "0 + 0 has no carry, so the carry flag is 0.")],
    ["next:"],
    ["    ldr     x8, [from]", (s) => (s.registers.x8 = s.from[s.part], `x8 gets ${hex(s.from[s.part])}. ${KEEPS}`)],
    ["    ldr     x16, [to]", (s) => (s.registers.x16 = s.to[s.part], `x16 gets ${hex(s.to[s.part])}: ARM64 cannot add to memory.`)],
    ["    adcs    x16, x16, x8", (s) => { const [sum, text] = add(s, s.registers.x16, s.registers.x8); s.registers.x16 = sum; return text; }],
    ["    str     x16, [to]", (s) => (s.to[s.part] = s.registers.x16, `The sum goes back to memory. ${KEEPS}`)],
    ["    add     from, from, #8", (s) => (s.next = s.part + 1, `from goes to the next part. add without an s sets no flags.`)],
    ["    add     to, to, #8", () => `to goes there, too. ${KEEPS}`],
    ["    sub     count, count, #1", (s) => (s.count--, `${s.count} left. ${KEEPS}`)],
    ["    cbnz    count, next", (s) => [s.count > 0 ? "There are more, and the carry comes along." : "That was the last one.", again(s)]],
    ["    cinc    carry, carry, hs", (s) => (s.carry += s.flag, `C#'s variable carry is ${s.carry} now, and C# goes on.`)],
  ],
};

/**
 * Fills one figure.
 * @param {HTMLElement} figure The figure.
 */
function carry(figure) {
  const listing = figure.querySelector("pre"), table = figure.querySelector("table"), registers = figure.querySelector("dl"), says = figure.querySelector(".ex-says");
  const numbers = figure.querySelector(".ex-numbers"), choices = [...figure.querySelectorAll("button[data-cpu]")];
  const step = figure.querySelector('button[data-do="step"]'), play = figure.querySelector('button[data-do="play"]');
  let cpu = "x64", line = 0, done = false, playing = !calm, seen = false, timer = 0;
  /** @type {State} */
  let state;

  /**
   * Makes a row of the table with one cell for each part, the highest on the left as numbers are written.
   * @param {string} name What the row is.
   * @param {(part: number) => [string, string]} cell Gives a cell's text and its class.
   * @returns {HTMLTableRowElement} The row.
   */
  const row = (name, cell) => {
    const tr = document.createElement("tr"), th = document.createElement("th");
    th.textContent = name;
    th.scope = "row";
    tr.append(th, ...Array.from({ length: PARTS }, (_, i) => {
      const td = document.createElement("td"), [text, kind] = cell(PARTS - 1 - i);
      td.textContent = text;
      if (kind) td.className = kind;
      return td;
    }));
    return tr;
  };

  /** Shows the state, and the line that comes next. */
  const show = () => {
    const lines = PROGRAMS[cpu], here = (i) => (done ? "" : i === state.part ? "ex-here" : "");
    for (const button of choices) button.ariaPressed = String(button.dataset.cpu === cpu);
    listing.replaceChildren(...lines.map(([text], i) => {
      const span = document.createElement("span");
      span.textContent = `${text}\n`;
      if (i === line && !done) span.className = "ex-now";
      return span;
    }));
    table.replaceChildren(
      row("carry", (i) => [state.into[i] ? "1" : "", state.into[i] ? "ex-one" : ""]),
      row("to", (i) => [hex(state.to[i]), state.to[i] !== state.before[i] ? `${here(i)} ex-summed` : here(i)]),
      row("from", (i) => [hex(state.from[i]), here(i)]));
    registers.replaceChildren(...[...Object.entries(state.registers).map(([name, n]) => [name, hex(n)]), ["count", state.count], ["carry flag", state.flag]].map(([name, value]) => {
      const pair = document.createElement("div"), dt = document.createElement("dt"), dd = document.createElement("dd");
      dt.textContent = name;
      dd.textContent = value;
      if (name === "carry flag" && value) dd.className = "ex-one";
      pair.append(dt, dd);                              // on a phone the line breaks between two pairs, and not inside of one
      return pair;
    }));
    play.textContent = playing ? "Stop" : "Play";
    numbers.textContent = done ? `${hex(state.carry)} ${[...state.to].reverse().map(hex).join(" ")}` : `part ${state.part + 1} of ${PARTS}`;
  };

  /** Begins again with two new numbers. Many of their parts are large, so that there is something to carry. */
  const reset = () => {
    /** One part, by chance. @returns {number} 16 bits. */
    const part = () => (Math.random() < 0.6 ? 0xffff - Math.floor(Math.random() * 0x3000) : Math.floor(Math.random() * 0x10000));
    const to = Array.from({ length: PARTS }, part);
    state = { to, before: [...to], from: Array.from({ length: PARTS }, part), into: Array(PARTS).fill(0), part: 0, next: 0, count: PARTS, flag: 0, carry: 0, registers: cpu === "x64" ? { rax: 0 } : { x8: 0, x16: 0 } };
    line = 0;
    done = false;
    says.textContent = "Two numbers of five parts. The lowest is on the right, and the loop begins there.";
    show();
  };

  /** Runs one instruction, or begins again when the text has ended. */
  const one = () => {
    if (done) { reset(); return; }
    const lines = PROGRAMS[cpu];
    while (!lines[line][1]) line++;                     // a label alone does nothing
    const told = lines[line][1](state), [text, to] = Array.isArray(told) ? told : [told];
    says.textContent = text;
    line = to ?? line + 1;
    while (line < lines.length && !lines[line][1]) line++;
    done = line === lines.length;
    show();
  };

  /** Goes on by itself while somebody looks: longer where the numbers meet, and longest at the end. */
  const wait = () => {
    clearTimeout(timer);
    if (!playing || !seen) return;
    timer = setTimeout(() => { one(); wait(); }, done ? 3000 : /adc/.test(PROGRAMS[cpu][Math.max(line - 1, 0)][0]) ? 1500 : 650);
  };

  for (const button of choices) button.onclick = () => { cpu = button.dataset.cpu; reset(); wait(); };
  step.onclick = () => { playing = false; clearTimeout(timer); one(); };
  play.onclick = () => { playing = !playing; show(); wait(); };
  reset();
  begin(figure);
  watch(figure, (now) => { seen = now; wait(); });
}

for (const figure of document.querySelectorAll(".ex-carry")) {
  try {
    carry(figure);
  } catch (error) {
    giveUp(figure, error);
  }
}
