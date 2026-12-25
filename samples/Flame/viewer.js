// viewer.js - draws the calls of one piece of work as a flame chart: time runs to the right, and every
// call sits under the one that made it. Click a call to look closer, click it again to go back.
//
//   flame(element, { length, names: [...], calls: [name, depth, start, length, ...] })   times in nanoseconds

/** Whose code a method is, by the start of its name: the first group that fits. The order is the legend's. */
const GROUPS = [
  { name: "your code", test: /^(?!System\b|Microsoft\b|Interop\b|Internal\b|<)/, color: "#3eea8c", ink: "#04211a" },
  { name: "ASP.NET Core", test: /^Microsoft\./, color: "#1fa58e", ink: "#04211a" },
  { name: "JSON", test: /^System\.Text\.Json/, color: "#c97f1e", ink: "#1d1000" },
  { name: "the rest of .NET", test: /./, color: "#56686f", ink: "#ffffff" },
];

/**
 * Puts a flame chart into an element, and draws it again whenever the element's width changes.
 * @param {HTMLElement} host The element to fill; what it holds is replaced.
 * @param {{length: number, names: string[], calls: number[], all?: number, shortest?: number}} data What
 *   flame.cs wrote. `all` is the true number of calls when those below `shortest` nanoseconds were left out.
 * @param {{row?: number, letter?: number, rows?: number}} [look] The height of a row and of its letters in
 *   pixels, and how many rows to show at most; the deeper ones are then cut off.
 * @returns {{zoom: (from: number, to: number) => void}} Moves the view to a part of the time, in nanoseconds.
 */
function flame(host, data, look = {}) {
  const { names, calls } = data, count = calls.length / 4, all = data.all ?? count;
  const row = look.row ?? 18, letter = look.letter ?? 11, group = names.map((n) => GROUPS.findIndex((g) => g.test.test(n)));
  let deepest = 0;
  for (let i = 0; i < count; i++) deepest = Math.max(deepest, calls[4 * i + 1]);
  deepest = Math.min(deepest, (look.rows ?? 1000) - 1);
  host.innerHTML = `<div style="display:flex;flex-wrap:wrap;gap:4px 18px;padding:12px 14px 9px;line-height:1.4">${GROUPS.map((g) =>
    `<span><i style="display:inline-block;width:11px;height:11px;border-radius:3px;margin-right:7px;background:${g.color}"></i>${g.name}</span>`).join("")}<span class="flame-scale" style="margin-left:auto"></span></div>
    <canvas style="display:block;width:100%;cursor:pointer;touch-action:pan-y" tabindex="0" role="img" aria-label="Flame chart of ${all.toLocaleString("en")} calls"></canvas>
    <div class="flame-say" aria-live="polite" style="padding:9px 14px 12px;min-height:5.6em;line-height:1.45;overflow-wrap:anywhere"></div>`;
  const canvas = host.querySelector("canvas"), scale = host.querySelector(".flame-scale"), say = host.querySelector(".flame-say");
  let from = 0, to = data.length, over = -1;
  const time = (ns) => ns < 1000 ? `${Math.round(ns)} ns` : ns < 1e6 ? `${(ns / 1000).toFixed(ns < 1e5 ? 1 : 0)} µs` : `${(ns / 1e6).toFixed(ns < 1e7 ? 1 : 0)} ms`;

  // The canvas is as wide as its element and as deep as the calls go. A call narrower than a third of a
  // pixel would cost a rectangle nobody sees, so neighbours on one row are drawn as one.
  function draw() {
    const width = canvas.clientWidth, height = (deepest + 1) * row, sharp = devicePixelRatio || 1;
    canvas.style.height = height + "px";
    canvas.width = width * sharp;
    canvas.height = height * sharp;
    const pen = canvas.getContext("2d"), wide = width / (to - from), filled = new Float64Array(deepest + 1).fill(-1);
    pen.scale(sharp, sharp);
    pen.font = `${letter}px "Martian Mono", Consolas, monospace`;
    pen.textBaseline = "middle";
    const each = pen.measureText("m").width;
    let pointed = null;
    for (let i = 0; i < count; i++) {
      const name = calls[4 * i], depth = calls[4 * i + 1], start = calls[4 * i + 2], length = calls[4 * i + 3];
      if (depth > deepest) continue;
      const left = Math.max(0, (start - from) * wide), right = Math.min(width, (start + length - from) * wide);
      if (right < 0 || left > width || right - filled[depth] < 0.34) continue;
      filled[depth] = right;
      const { color, ink } = GROUPS[group[name]], shown = Math.max(right - left - (right - left > 3 ? 1 : 0), 0.5);
      pen.fillStyle = color;
      pen.fillRect(left, depth * row, shown, row - 1);
      if (over === i) pointed = [left, depth * row, shown, row - 1];
      const room = Math.floor((shown - 8) / each);
      if (room > 3) {
        let text = names[name];
        if (text.length > room) text = text.replace(/^.*?([^.+]+\.[^.]+)$/, "$1");
        if (text.length > room) text = text.replace(/^.*\./, "");
        if (text.length > room) text = text.slice(0, room - 1) + "…";
        pen.fillStyle = ink;
        pen.fillText(text, left + 4, depth * row + row / 2);
      }
    }
    if (pointed) {                      // a frame around the call under the pointer, over its neighbours
      pen.strokeStyle = "#ffffff";
      pen.lineWidth = 2;
      pen.strokeRect(...pointed);
    }
    scale.textContent = `${time(to - from)} from left to right`;
  }

  // The call under the pointer: on that row, the last one that began before it. A thin one may be missed by
  // two pixels.
  function find(event) {
    const box = canvas.getBoundingClientRect(), depth = Math.floor((event.clientY - box.top) / row), at = from + (event.clientX - box.left) / box.width * (to - from);
    let best = -1;
    const near = 2 * (to - from) / box.width;
    for (let i = 0; i < count; i++) {
      if (calls[4 * i + 1] !== depth) continue;
      if (calls[4 * i + 2] > at + near) break;
      if (at <= calls[4 * i + 2] + calls[4 * i + 3] + near) best = i;
    }
    return best;
  }

  function tell(i) {
    if (i < 0) {
      const drawn = calls.filter((d, i) => i % 4 === 1 && d <= deepest).length, cut = drawn < count ? ` and lie in the outer ${deepest + 1} rows` : "";
      const left = all > drawn ? ` Shown are the ${drawn.toLocaleString("en")} that took ${time(data.shortest)} or longer${cut}.` : "";
      say.textContent = `${all.toLocaleString("en")} calls in ${time(data.length)}.${left} Point at a call to read it, click it to look closer.`;
      return;
    }
    const start = calls[4 * i + 2], length = calls[4 * i + 3], depth = calls[4 * i + 1];
    let made = 0, inside = 0;
    for (let j = i + 1; j < count && calls[4 * j + 1] > depth; j++) {
      if (calls[4 * j + 1] === depth + 1) { made++; inside += calls[4 * j + 3]; }
    }
    const rest = all > count ? "" : made === 0 ? " It called nothing." : ` Of that, ${time(length - inside)} in itself and the rest in ${made === 1 ? "one call" : `${made} calls`} it made.`;
    say.textContent = `${names[calls[4 * i]]} took ${time(length)}, starting ${time(start)} in.${rest}`;
  }

  function zoom(a, b) { from = a; to = Math.max(b, a + 100); draw(); }
  const look_at = (i) => { if (i !== over) { over = i; draw(); tell(i); } };
  canvas.addEventListener("pointermove", (e) => look_at(find(e)));
  canvas.addEventListener("pointerleave", () => look_at(-1));
  canvas.addEventListener("click", (e) => {
    const i = find(e);
    if (i < 0 || calls[4 * i + 3] >= (to - from) * 0.95) return zoom(0, data.length);
    const margin = calls[4 * i + 3] * 0.02;
    zoom(calls[4 * i + 2] - margin, calls[4 * i + 2] + calls[4 * i + 3] + margin);
    tell(i);
  });
  canvas.addEventListener("keydown", (e) => { if (e.key === "Escape") zoom(0, data.length); });
  new ResizeObserver(draw).observe(host);
  document.fonts?.load(`${letter}px "Martian Mono"`).then(draw, () => { });
  draw();
  tell(-1);
  return { zoom };
}
