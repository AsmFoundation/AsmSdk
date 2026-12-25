// sprint.js - the function on the page about Sprint. It is called as AWS calls it: with an event in JSON, and only then is
// it started. Here that happens for every letter that the reader types.
import { begin, giveUp } from "../live.js";

/** The most cold starts that a time is measured over: a browser's clock has steps of a tenth of a millisecond, or of a whole one. */
const STARTS = 40;
/** The milliseconds after which fewer are enough. Safari can take several for one start, and typing may not have to wait for it. */
const PATIENCE = 12;

/**
 * Starts the function from nothing, asks it once and forgets it.
 * @param {ArrayBuffer} file bars.wasm.
 * @param {Uint8Array} event The event, up to 64 KB.
 * @returns {string} The reply, in JSON.
 */
function call(file, event) {
  const { memory, event_address, reply_address, chart } = new WebAssembly.Instance(new WebAssembly.Module(file)).exports;
  new Uint8Array(memory.buffer, event_address(), event.length).set(event);
  const length = chart(event.length);
  return new TextDecoder().decode(new Uint8Array(memory.buffer, reply_address(), length));
}

/**
 * Starts one figure.
 * @param {HTMLElement} figure The figure.
 */
async function sprint(figure) {
  const input = figure.querySelector("input"), numbers = figure.querySelector(".ex-numbers"), place = figure.querySelector(".ex-chart");
  const file = await (await fetch(new URL("bars.wasm", import.meta.url))).arrayBuffer(), picture = new Image();
  picture.alt = "A bar chart of the names and values in the link";
  place.append(picture);

  /** Asks for the chart of what stands in the link now. */
  const show = () => {
    // A link that is typed by hand has letters that a browser would code before it sends them.
    const query = new URL(`https://example.com/?${input.value.replaceAll("#", "%23")}`).search.slice(1).replace(/%(?![0-9a-f]{2})/gi, "%25");
    const event = new TextEncoder().encode(JSON.stringify({ version: "2.0", rawPath: "/", rawQueryString: query }));
    // The first start after a pause wakes the browser up as well. It gives the answer, and the ones after it the time.
    const { body } = JSON.parse(call(file, event)), begun = performance.now();
    let starts = 0, all;
    do {
      call(file, event);
      all = performance.now() - begun;
    } while (++starts < STARTS && all < PATIENCE);
    const ms = all / starts;
    picture.src = `data:image/svg+xml,${encodeURIComponent(body)}`;
    numbers.textContent = `started and answered in ${ms < 0.01 ? "under 0.01" : ms.toFixed(2)} ms`;
  };
  input.addEventListener("input", show);
  show();
  begin(figure);
}

for (const figure of document.querySelectorAll(".ex-sprint")) sprint(figure).catch((error) => giveUp(figure, error));
