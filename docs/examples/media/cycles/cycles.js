// cycles.js - the table at the top of the page about Cycles: timer.js measures on the reader's own processor, and this
// file writes a line for each instruction as soon as it is known.
import { begin, giveUp, watch } from "../live.js";

/** Cycles that the scale has room for. What takes longer ends in an arrow. */
const LONGEST = 15;

/**
 * Starts the table in one figure.
 * @param {HTMLElement} figure The figure.
 * @throws {DOMException} In a browser that starts no worker here.
 */
async function cycles(figure) {
  const table = figure.querySelector("tbody"), numbers = figure.querySelector(".ex-numbers"), again = figure.querySelector("button");
  const worker = new Worker(new URL("timer.js", import.meta.url), { type: "module" }), rows = new Map();
  let started = false;

  /** Measures everything. The old numbers stay until the new ones arrive. */
  const measure = () => {
    started = true;
    again.disabled = true;
    numbers.textContent = "Measuring …";
    worker.postMessage({});
  };

  worker.onmessage = ({ data: { names, name, kind, cycles, done, error } }) => {
    if (error) return giveUp(figure, error);
    if (names && !rows.size) {
      for (const one of names) {
        const row = table.insertRow();
        row.innerHTML = '<th scope="row"><code></code></th><td>–</td><td>–</td><td class="ex-scale" aria-hidden="true"><div><i></i></div></td>';
        row.querySelector("code").textContent = one;
        rows.set(one, row);
      }
      begin(figure);
    }
    if (name) {
      const [, chained, alone, scale] = rows.get(name).cells, line = scale.querySelector("i"), part = Math.min(cycles, LONGEST) / LONGEST;
      (kind === "chained" ? chained : alone).textContent = cycles.toFixed(2);
      if (kind === "alone") line.style.left = `${100 * part}%`;
      else {
        line.style.right = `${100 - 100 * part}%`;
        line.classList.toggle("ex-far", cycles > LONGEST);
      }
      if (alone.textContent !== "–") line.classList.add("ex-known");
    }
    if (done) {
      numbers.textContent = `${rows.size} instructions in ${(done / 1000).toFixed(1)} s`;
      again.disabled = false;
    }
  };
  worker.onerror = (event) => giveUp(figure, event.message);
  again.onclick = measure;
  watch(figure, (seen) => { if (seen && !started) measure(); });
}

for (const figure of document.querySelectorAll(".ex-cycles")) cycles(figure).catch((error) => giveUp(figure, error));
