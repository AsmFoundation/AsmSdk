// silk.js - the picture at the top of the page about Silk, drawn while the reader watches. painter.js does the work;
// this file has the choices: four looks, a slider for each of the four numbers, and dragging across the picture.
import { begin, giveUp, watch } from "../live.js";

/** silk.cs's four looks: the numbers of the shape, and its colors from dark to light. */
const LOOKS = {
  silk: { shape: [-2.04, 1.57, 1.07, 0.39], inks: ["04100f", "0a4a45", "1fae94", "9ff5c9", "ffffff"] },
  veil: { shape: [1.98, 1.95, 1.55, -0.41], inks: ["05060f", "2a2f7a", "8a5bd6", "f7b3c8", "fffbe9"] },
  ember: { shape: [1.7, 1.7, 0.6, 1.2], inks: ["0b0504", "5a1a0e", "d2571c", "ffc065", "fffdf0"] },
  reef: { shape: [-1.8, -2, -0.5, -0.9], inks: ["020b16", "08415c", "18a0a0", "b6f0c0", "ffffff"] },
};
/** How far a drag across the whole picture moves a number. */
const REACH = 1.6;
/** With some numbers all points fall onto a few places, and the picture seems to be gone. Below this many pixels, the page says so. */
const FEW = 500;

/**
 * Starts the picture in one figure.
 * @param {HTMLElement} figure The figure.
 * @throws {TypeError} In a browser that cannot let a worker draw.
 */
async function silk(figure) {
  const canvas = figure.querySelector("canvas"), numbers = figure.querySelector(".ex-numbers"), command = figure.querySelector("code");
  const sliders = [...figure.querySelectorAll("input")], buttons = [...figure.querySelectorAll("button[data-look]")];
  let look = LOOKS.silk, shape = [...look.shape], settle;
  const worker = new Worker(new URL("painter.js", import.meta.url), { type: "module" });

  /**
   * Hands the shape to the painter, and shows its numbers.
   * @param {boolean} moving Whether it is being pulled: then the picture flows, and becomes sharp half a second later.
   * @param {boolean} [chosen] Whether it is one of the four looks, straight from its button.
   */
  const show = (moving, chosen = false) => {
    clearTimeout(settle);
    if (moving) settle = setTimeout(() => show(false), 400);
    worker.postMessage({ shape, moving, chosen, inks: look.inks.map((ink) => [0, 2, 4].map((at) => parseInt(ink.slice(at, at + 2), 16))) });
    sliders.forEach((slider, i) => { slider.value = shape[i]; });
    buttons.forEach((button) => { button.ariaPressed = String(LOOKS[button.dataset.look] === look && look.shape.every((n, i) => n === shape[i])); });
    command.textContent = `dotnet run silk.cs -- ${shape.map((n) => Number(n.toFixed(2))).join(",")}`;
  };

  worker.onmessage = ({ data }) => {
    if (data.error) return giveUp(figure, data.error);
    if (canvas.hidden) begin(figure);                     // with the first picture, and not with an empty frame
    const points = `${Math.round(data.points / 1e6).toLocaleString("en")} million points`;
    numbers.textContent = data.lit < FEW ? `${points} on ${data.lit} pixels: pull on` : `${points}, one core`;
  };
  worker.onerror = (event) => giveUp(figure, event.message);
  const surface = canvas.transferControlToOffscreen();
  worker.postMessage({ canvas: surface }, [surface]);
  show(false, true);
  watch(figure, (seen) => worker.postMessage({ seen }));

  for (const button of buttons) {
    button.onclick = () => {
      look = LOOKS[button.dataset.look];
      shape = [...look.shape];
      show(false, true);
    };
  }
  sliders.forEach((slider, i) => {
    slider.oninput = () => {
      shape[i] = Number(slider.value);
      show(true);
    };
  });

  /** Where a drag began, and the shape at that moment. */
  let grip;
  canvas.addEventListener("pointerdown", (event) => {
    canvas.setPointerCapture(event.pointerId);
    grip = { x: event.clientX, y: event.clientY, shape: [...shape] };
  });
  canvas.addEventListener("pointermove", (event) => {
    if (!grip) return;
    const box = canvas.getBoundingClientRect(), keep = (n) => Math.max(-3, Math.min(3, n));
    shape = [keep(grip.shape[0] + REACH * (event.clientX - grip.x) / box.width), keep(grip.shape[1] + REACH * (event.clientY - grip.y) / box.height), shape[2], shape[3]];
    show(true);
  });
  for (const end of ["pointerup", "pointercancel"]) canvas.addEventListener(end, () => { grip = undefined; });
}

for (const figure of document.querySelectorAll(".ex-silk")) silk(figure).catch((error) => giveUp(figure, error));
