// clear.js - the film at the top of the page about Clear: left of a line as it was filmed, right of it with the effect,
// which is worked out here for every picture. The module (samples/Clear/Page/clear.wasm.s) does all of it. This file
// hands it the pictures, moves the line and has the two sliders that ffmpeg would show.
import { begin, calm, giveUp, watch } from "../live.js";

/** The widest picture that is worked on. A larger film of the reader's is made smaller first. */
const WIDEST = 1280;

/**
 * An effect for pictures of one size, in a memory of its own.
 * @param {WebAssembly.Module} module clear.wasm.
 * @param {number} width The width, a multiple of four.
 * @param {number} height The height.
 * @returns {{before: ImageData, after: ImageData, set: (contrast: number, color: number) => void, update: () => void}}
 * `before` is where a picture goes. `update` works `after` out of it. Both are the effect's own memory.
 */
function effect(module, width, height) {
  const memory = new WebAssembly.Memory({ initial: 1 }), { exports } = new WebAssembly.Instance(module, { env: { memory } });
  const at = 65536, given = at + (exports.clear_size(width, height) + 15 & ~15), bytes = 4 * width * height, made = given + bytes;
  memory.grow(Math.ceil((made + bytes) / 65536) - 1);
  exports.clear_construct(at, width, height);
  const sliders = new Float64Array(memory.buffer, at, 2);
  /**
   * One of the two pictures, as a canvas takes it.
   * @param {number} from Where it begins in the memory.
   * @returns {ImageData} A view, and no copy.
   */
  const view = (from) => new ImageData(new Uint8ClampedArray(memory.buffer, from, bytes), width, height);
  return {
    before: view(given), after: view(made),
    set(contrast, color) { sliders.set([contrast, color]); },
    update() { exports.clear_update(at, given, made); },
  };
}

/**
 * Starts the film in one figure.
 * @param {HTMLElement} figure The figure.
 */
async function clear(figure) {
  const canvas = figure.querySelector("canvas"), numbers = figure.querySelector(".ex-numbers"), pen = canvas.getContext("2d");
  const [contrast, color] = figure.querySelectorAll(".ex-sliders input"), file = figure.querySelector('input[type="file"]');
  const module = await WebAssembly.compileStreaming(fetch(new URL("clear.wasm", import.meta.url)));
  const copy = document.createElement("canvas"), reader = copy.getContext("2d", { willReadFrequently: true });
  let source, one, line = 0.5, moved = calm, seen = false;

  /** Shows both pictures with the line between them. */
  const show = () => {
    const { width, height } = canvas, at = Math.round(line * width), size = Math.round(Math.max(17, 13 * width / canvas.clientWidth));
    pen.putImageData(one.before, 0, 0);
    if (at < width) pen.putImageData(one.after, 0, 0, at, 0, width - at, height);
    pen.font = `700 ${size}px Archivo, system-ui, sans-serif`;
    pen.textBaseline = "middle";
    for (const [text, right] of [["as filmed", false], ["cleared", true]]) {
      const wide = pen.measureText(text).width + size, room = right ? width - at : at, x = right ? at + 16 : at - 16 - wide;
      if (room < wide + 24) continue;
      pen.fillStyle = "rgba(4, 23, 22, 0.68)";
      pen.fillRect(x, height - 2.7 * size, wide, 1.9 * size);
      pen.fillStyle = "#ffffff";
      pen.fillText(text, x + size / 2, height - 1.7 * size);
    }
    pen.fillStyle = "#ffffff";
    pen.fillRect(at - 1.5, 0, 3, height);
    pen.beginPath();
    pen.arc(at, height / 2, size * 0.8, 0, 7);
    pen.fill();
    pen.strokeStyle = "#062f2e";                        // two arrow heads: this can be moved
    pen.lineWidth = size / 7;
    pen.beginPath();
    for (const way of [-1, 1]) {
      pen.moveTo(at + size * 0.2 * way, height / 2 - size * 0.27);
      pen.lineTo(at + size * 0.5 * way, height / 2);
      pen.lineTo(at + size * 0.2 * way, height / 2 + size * 0.27);
    }
    pen.stroke();
  };

  /** Takes the picture that the film is at, and works the clear one out. */
  const work = () => {
    if (source instanceof HTMLVideoElement && source.readyState < 2) return;
    reader.drawImage(source, 0, 0, copy.width, copy.height);
    one.before.data.set(reader.getImageData(0, 0, copy.width, copy.height).data);
    again();
  };
  let ms = 0, silent = 0;
  /** Works on the same picture again, after a slider was moved. */
  const again = () => {
    one.set(Number(contrast.value), Number(color.value));
    const begun = performance.now();
    one.update();
    ms = ms ? 0.9 * ms + 0.1 * (performance.now() - begun) : performance.now() - begun;
    if (begun > silent) numbers.textContent = `${canvas.width} × ${canvas.height}, ${ms.toFixed(1)} ms a picture on one core`;
    show();
  };

  /**
   * Takes another film or photo.
   * @param {HTMLVideoElement | ImageBitmap} next It has to know its size already.
   */
  const use = (next) => {
    const [w, h] = [next.videoWidth ?? next.width, next.videoHeight ?? next.height], scale = Math.min(1, WIDEST / Math.max(w, h));
    source?.pause?.();
    source?.remove?.();
    if (source?.src?.startsWith("blob:")) URL.revokeObjectURL(source.src);
    source = next;
    canvas.width = copy.width = Math.max(8, Math.round(w * scale / 4) * 4);
    canvas.height = copy.height = Math.max(8, Math.round(h * scale));
    canvas.style.aspectRatio = `${canvas.width} / ${canvas.height}`;
    one = effect(module, canvas.width, canvas.height);
    ms = 0;
    if (seen && source.play && !calm) source.play().catch(() => { });
    work();
  };
  /**
   * Opens a film.
   * @param {string} address Its address.
   * @returns {Promise<HTMLVideoElement>} The film, once its first picture is there.
   * @throws {Error} When the browser cannot play it.
   */
  const film = (address) => new Promise((resolve, reject) => {
    const video = document.createElement("video");
    Object.assign(video, { muted: true, loop: true, playsInline: true, className: "ex-source", src: address });
    // Behind the canvas and as large as it: a browser may stop a film that nobody can see, or show it in few pixels.
    figure.querySelector(".ex-stage").append(video);
    video.onloadeddata = () => resolve(video);
    video.onerror = () => { video.remove(); reject(new Error("The browser cannot play this film.")); };
  });

  use(await film(new URL("../turbo/dive.mp4", import.meta.url).href));
  begin(figure);
  file.addEventListener("change", async () => {
    const [chosen] = file.files;
    if (!chosen) return;
    silent = 0;
    try {
      use(chosen.type.startsWith("image/") ? await createImageBitmap(chosen) : await film(URL.createObjectURL(chosen)));
    } catch (error) {
      // The film from before goes on. Its next picture would write its own numbers here a moment later.
      numbers.textContent = error.message;
      silent = performance.now() + 8000;
    }
  });
  for (const slider of [contrast, color]) slider.addEventListener("input", again);

  /**
   * Puts the line where the pointer is. From then on it does not move by itself.
   * @param {PointerEvent} event Where that is.
   */
  const point = (event) => {
    const box = canvas.getBoundingClientRect();
    line = Math.max(0, Math.min(1, (event.clientX - box.left) / box.width));
    moved = true;
    show();
  };
  canvas.addEventListener("pointermove", point);
  canvas.addEventListener("pointerdown", point);

  const begun = performance.now();
  let last = -1;
  /**
   * One turn: a new picture of the film when there is one, and the line on its way until the reader takes it.
   * @param {number} now The time in milliseconds, on the page's clock.
   */
  const frame = (now) => {
    if (!seen) return;
    const fresh = source instanceof HTMLVideoElement && source.currentTime !== last;
    if (!moved) line = 0.5 + 0.36 * Math.cos((now - begun) / 1000 * Math.PI / 5 + Math.PI / 2);
    if (fresh) {
      last = source.currentTime;
      work();
    } else if (!moved) show();
    requestAnimationFrame(frame);
  };
  watch(figure, (now) => {
    seen = now;
    if (!seen) return source.pause?.();
    if (!calm) source.play?.().catch(() => { });
    requestAnimationFrame(frame);
  });
}

for (const figure of document.querySelectorAll(".ex-clear")) clear(figure).catch((error) => giveUp(figure, error));
