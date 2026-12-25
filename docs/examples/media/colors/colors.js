// colors.js - the search at the top of the page about Colors. It does what samples/Colors/App/Program.cs does: fills a
// table with 916 names, and asks for the four nearest to a color. The database is SQLite, and vec_distance is ours.
import { begin, calm, giveUp, watch } from "../live.js";
import { addDistance, Database } from "./sqlite.js";

/**
 * A color as a point in OKLab, where two colors that look equally different are equally far apart. In plain red, green
 * and blue they are not, and the names found would look wrong.
 * @param {string} hex The color, as #rrggbb.
 * @returns {Float32Array} Three numbers: the form that vec_distance reads.
 */
function toLab(hex) {
  const [r, g, b] = [1, 3, 5].map((at) => {
    const v = parseInt(hex.slice(at, at + 2), 16) / 255;
    return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
  });
  const l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
  const m = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
  const s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
  return Float32Array.of(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
}

/**
 * The color of a place in the field: every hue from left to right, from light to dark downwards.
 * @param {number} x 0 to 1.
 * @param {number} y 0 to 1.
 * @returns {string} #rrggbb.
 */
function at(x, y) {
  const light = 0.94 - 0.86 * y, reach = 0.86 * Math.min(light, 1 - light);
  const parts = [0, 8, 4].map((from) => {                    // red, green and blue lie a third of the circle apart
    const k = (from + 12 * x) % 12;
    return Math.round(255 * (light - reach * Math.max(-1, Math.min(k - 3, 9 - k, 1))));
  });
  return `#${parts.map((part) => part.toString(16).padStart(2, "0")).join("")}`;
}

/**
 * Whether black reads better on a color than white: by the contrast that the eye sees, not by the numbers in the color.
 * @param {string} hex The color, as #rrggbb.
 * @returns {boolean} True from a sixth of white's light on, and for most pure hues.
 */
const isLight = (hex) => toLab(hex)[0] > 0.6;

/**
 * Starts the search in one figure.
 * @param {HTMLElement} figure The figure.
 */
async function colors(figure) {
  const card = figure.querySelector(".ex-paint"), field = figure.querySelector("canvas"), numbers = figure.querySelector(".ex-numbers");
  const [name, code] = [figure.querySelector(".ex-paint strong"), figure.querySelector(".ex-paint code")], near = [...figure.querySelectorAll(".ex-paint li")];
  const input = figure.querySelector("input"), ring = figure.querySelector(".ex-ring");
  const [database, list] = await Promise.all([Database.open(new URL("sqlite3.wasm", import.meta.url)), fetch(new URL("colors.txt", import.meta.url)).then((file) => file.text())]);
  await addDistance(database, new URL("vec.wasm", import.meta.url));

  database.prepare("CREATE TABLE colors (name TEXT, hex TEXT, lab BLOB)")();
  const insert = database.prepare("INSERT INTO colors VALUES (?1, ?2, ?3)");
  for (const line of list.split("\n")) {
    const [called, hex] = line.trim().split("\t");
    if (hex && !line.startsWith("#")) insert(called, hex, toLab(hex));
  }
  const search = database.prepare("SELECT name, hex FROM colors ORDER BY vec_distance(lab, ?1) LIMIT 4");
  const [[rows]] = database.prepare("SELECT count(*) FROM colors")();

  /**
   * Asks SQLite for a color's names and shows them.
   * @param {string} hex The color.
   */
  const show = (hex) => {
    const wanted = toLab(hex), begun = performance.now();
    const [first, ...others] = search(wanted);
    const ms = performance.now() - begun;
    card.style.setProperty("--ex-color", hex);
    card.style.setProperty("--ex-ink", isLight(hex) ? "#0b1615" : "#ffffff");
    name.textContent = first[0];
    code.textContent = hex;
    others.forEach(([called, color], i) => {
      near[i].textContent = called;
      near[i].style.setProperty("--ex-color", color);
    });
    input.value = hex;
    numbers.textContent = `${rows} rows in ${ms ? ms.toFixed(1) : "under 1"} ms`;      // some clocks have steps of 1 ms
  };

  // The field once, a pixel at a time. It never changes.
  const pen = field.getContext("2d"), picture = pen.createImageData(field.width, field.height);
  for (let i = 0; i < field.width * field.height; i++) {
    const hex = at((i % field.width + 0.5) / field.width, Math.floor(i / field.width) / field.height);
    picture.data.set([1, 3, 5].map((from) => parseInt(hex.slice(from, from + 2), 16)), 4 * i);
    picture.data[4 * i + 3] = 255;
  }
  pen.putImageData(picture, 0, 0);

  /**
   * Puts the ring at a place of the field, and names its color.
   * @param {number} x 0 to 1, from left to right.
   * @param {number} y 0 to 1, downwards.
   */
  const go = (x, y) => {
    ring.style.left = `${100 * x}%`;
    ring.style.top = `${100 * y}%`;
    show(at(x, y));
  };
  let wander = !calm;
  /**
   * The reader's own choice. From then on the ring does not move by itself.
   * @param {PointerEvent} event Where the pointer is. A place outside the field counts as the nearest one inside it,
   * because the field keeps the pointer while a button is held.
   */
  const point = (event) => {
    const box = field.getBoundingClientRect();
    wander = false;
    go(Math.max(0, Math.min(1, (event.clientX - box.left) / box.width)), Math.max(0, Math.min(1, (event.clientY - box.top) / box.height)));
  };
  field.addEventListener("pointerdown", (event) => { field.setPointerCapture(event.pointerId); point(event); });
  field.addEventListener("pointermove", point);
  input.addEventListener("input", () => { wander = false; show(input.value); });

  go(0.08, 0.45);
  begin(figure);
  // Until the reader takes over, it goes for a walk by itself, about a step a second: slow enough to read each name.
  let step = 0, timer;
  watch(figure, (seen) => {
    clearInterval(timer);
    if (seen && wander) timer = setInterval(() => { if (!wander) clearInterval(timer); else { step++; go((0.08 + step * 0.061) % 1, 0.45 + 0.28 * Math.sin(step * 0.9)); } }, 900);
  });
}

for (const figure of document.querySelectorAll(".ex-colors")) colors(figure).catch((error) => giveUp(figure, error));
