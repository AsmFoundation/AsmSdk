// guard.js - the eleven functions of the page about Guard, to look into one by one: its code, the line that is to blame,
// and what the guard says about it on Windows and on Linux.
//
// Nothing of it runs here. The mistakes are about registers and calling conventions, and WebAssembly has neither. The
// verdicts are what "dotnet run --project Guard/Check" printed on the two systems, and the code is the sample's file.
import { begin, giveUp } from "../live.js";

/** The line that is to blame, by the mistake in the function's name. */
const BLAME = {
  loses_rbx: "mov     rbx", loses_xmm6: "movd    xmm6", loses_rsi: "lea     rsi", borrows_the_stack: "mov     [rsp + 8]", runs_backwards: "std",
  rounds_down: "ldmxcsr", forgets_vzeroupper: "vcmptrueps", forgets_emms: "movd    mm0", reads_past_the_end: "movdqu", trusts_the_upper_half: "cmp     r11, ARG3",
};

/**
 * Reads what the check printed: a line for each function, and under it a line for each rule that it broke.
 * @param {string} text The output.
 * @returns {Map<string, string>} For each function what it did wrong, or nothing.
 */
function verdicts(text) {
  const found = new Map();
  let last;
  for (const line of text.split("\n")) {
    const [, name] = /^(?:ok|CAUGHT)\s+(\w+)/.exec(line) ?? [];
    if (name) found.set(last = name, "");
    else if (last && line.startsWith(" ")) found.set(last, line.trim());
  }
  return found;
}

/**
 * Reads the source: each function with the comment above it.
 * @param {string} text suspects.asm.
 * @returns {Map<string, {about: string, code: string[]}>} By the function's name.
 */
function functions(text) {
  const found = new Map();
  for (const [, comment, name, body] of text.replaceAll("\r", "").matchAll(/((?:^;.*\n)+)FUNCTION (\w+), .*\n([\s\S]*?)^ENDFUNCTION/gm)) {
    found.set(name, { about: comment.replace(/^; ?/gm, "").replaceAll("\n", " ").trim(), code: body.trimEnd().split("\n") });
  }
  return found;
}

/**
 * Fills one figure.
 * @param {HTMLElement} figure The figure.
 */
async function guard(figure) {
  /**
   * Reads one of the files next to this one.
   * @param {string} name Its name.
   * @returns {Promise<string>} The text.
   */
  const read = async (name) => (await fetch(new URL(name, import.meta.url))).text();
  const [source, windows, linux] = await Promise.all(["suspects.asm", "win-x64.txt", "linux-x64.txt"].map(read));
  const code = functions(source), systems = { windows: verdicts(windows), linux: verdicts(linux) };
  const list = figure.querySelector("ul"), about = figure.querySelector(".ex-about"), listing = figure.querySelector("pre"), says = figure.querySelector(".ex-says");
  const numbers = figure.querySelector(".ex-numbers"), choices = [...figure.querySelectorAll("button[data-system]")];
  let system = "windows", chosen = "count_loses_rbx";

  /** Shows the chosen function, and the verdicts of the chosen system. */
  const show = () => {
    const now = systems[system], wrong = now.get(chosen), { about: text, code: lines } = code.get(chosen);
    for (const button of choices) button.ariaPressed = String(button.dataset.system === system);
    for (const button of list.querySelectorAll("button")) {
      const mistake = now.get(button.dataset.name);
      button.ariaPressed = String(button.dataset.name === chosen);
      button.querySelector("b").textContent = mistake ? "CAUGHT" : "ok";
      button.className = mistake ? "ex-caught" : "";
    }
    about.textContent = text;
    listing.replaceChildren(...lines.map((line) => {
      const row = document.createElement("span");
      row.textContent = `${line}\n`;
      if (wrong && line.trimStart().startsWith(BLAME[chosen.slice(6)])) row.className = "ex-blame";
      return row;
    }));
    says.textContent = wrong || "Keeps every rule here.";
    says.classList.toggle("ex-broken", Boolean(wrong));
    numbers.textContent = `${now.size} right answers, ${[...now.values()].filter(Boolean).length} mistakes`;
  };

  for (const name of code.keys()) {
    const item = document.createElement("li"), button = document.createElement("button"), verdict = document.createElement("b");
    button.type = "button";
    button.dataset.name = name;
    button.append(verdict, name);
    button.onclick = () => { chosen = name; show(); };
    item.append(button);
    list.append(item);
  }
  for (const button of choices) button.onclick = () => { system = button.dataset.system; show(); };
  show();
  begin(figure);
}

for (const figure of document.querySelectorAll(".ex-guard")) guard(figure).catch((error) => giveUp(figure, error));
