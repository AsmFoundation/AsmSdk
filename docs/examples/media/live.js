// live.js - what the live figures of the example pages share.
//
// A live figure is a <figure class="ex-live"> whose .ex-stage holds a picture and what runs in its place. Until that
// has started, and for a reader whose browser cannot run it, the picture stands there and nothing is missing.

/** What begin() made appear in each figure, for giveUp() to take away again. */
const shown = new WeakMap();
/** The figures that say already that they are a recording. */
const given = new WeakSet();

/**
 * Puts the live version in the place of the picture, and shows the controls that belong to it.
 * @param {HTMLElement} figure The figure. Its .ex-stage holds the picture first; everything marked `hidden` appears.
 */
export function begin(figure) {
  const parts = [...figure.querySelectorAll("[hidden]")];
  shown.set(figure, parts);
  figure.classList.add("ex-on");
  for (const part of parts) part.hidden = false;
}

/**
 * Goes back to the picture, and says in the figure why it is one. Most often that is at the very beginning: a browser
 * without the instructions that a module uses refuses all of it. A second call for the same figure adds nothing.
 * @param {HTMLElement} figure The figure; its caption gets the sentence.
 * @param {unknown} reason What went wrong. It goes to the console, for whoever wants to know more.
 */
export function giveUp(figure, reason) {
  console.warn(reason);
  if (given.has(figure)) return;
  given.add(figure);
  figure.classList.remove("ex-on");
  for (const part of shown.get(figure) ?? []) part.hidden = true;
  figure.querySelector("figcaption")?.append(" This browser cannot run it here, so this is a recording.");
}

/**
 * Tells whenever the figure comes into view and whenever it leaves, by scrolling or with the whole tab. What nobody
 * sees must not keep a processor busy.
 * @param {HTMLElement} figure The figure.
 * @param {(seen: boolean) => void} tell Called with each change, and once at the beginning.
 */
export function watch(figure, tell) {
  let inside = false, last;
  /** Tells when the answer has changed: the two events below also come when it has not. */
  const look = () => {
    const seen = inside && !document.hidden;
    if (seen !== last) tell(last = seen);
  };
  document.addEventListener("visibilitychange", look);
  new IntersectionObserver(([entry]) => {
    inside = entry.isIntersecting;
    look();
  }).observe(figure);
}

/**
 * Calls a function for every picture that the screen shows while the figure is in view.
 * @param {HTMLElement} figure The figure.
 * @param {(seconds: number, now: number) => void} draw Gets the seconds since the last call, at most a tenth, so that
 * nothing jumps after a pause; and the time in seconds since the page was opened.
 */
export function animate(figure, draw) {
  let running = false, last = 0;
  /**
   * One picture, and the order for the next one. Ends by itself once the figure is out of view.
   * @param {number} now The browser's time for this picture, in milliseconds.
   */
  const frame = (now) => {
    if (!running) return;
    draw(Math.min((now - last) / 1000, 0.1), now / 1000);
    last = now;
    requestAnimationFrame(frame);
  };
  watch(figure, (seen) => {
    if (seen && !running) requestAnimationFrame((now) => { last = now; frame(now); });
    running = seen;
  });
}

/** Whether the reader has asked the system for less motion. Nothing moves by itself then. */
export const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;
