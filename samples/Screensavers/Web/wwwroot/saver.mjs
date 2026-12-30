/**
 * The page's side of the screensavers: which one plays, full screen with F11, and the few words on the picture, which
 * leave together with the mouse pointer when nobody moves it. The saver itself runs in a worker (stage.mjs).
 *
 * In the address, `#horde` names the saver, and `?threads=4&seed=7` are for tests.
 */

/** The savers: their titles, and how each tells its numbers. */
const SHOWS = {
  pixels: { title: "Every pixel is real", tell: ({ cells, awake }) => `${count(cells)} grains${awake ? `, and ${count(awake)} of them could move right now` : ""}` },
  horde: { title: "The Horde", tell: ({ bodies }) => `${count(bodies)} undead` },
  war: { title: "The Folding War", tell: ({ soldiers, fighting }) => `${count(soldiers)} soldiers${fighting ? `, and ${count(fighting)} of them are fighting right now` : ""}` },
};
/**
 * Finds a part of the page.
 * @param {string} what A CSS selector.
 * @returns {?Element} The first element that it fits.
 */
const find = (what) => document.querySelector(what);
const words = find("#words"), choice = find("#shows"), numbers = find("#numbers"), full = find("#full");
/** The worker that plays, and the questions that it has not answered yet. */
let stage, questions = new Map(), number = 0;

/**
 * Writes a number as people read it.
 * @param {number} value The number.
 * @returns {string} With a comma after every third digit.
 */
function count(value) { return Math.round(value).toLocaleString("en-US"); }

/**
 * Starts a saver in the place of the one before.
 * @param {string} name One of SHOWS. Anything else plays the first.
 */
function play(name) {
  if (!(name in SHOWS)) name = Object.keys(SHOWS)[0];
  stage?.terminate();                                   // its threads end with it
  const canvas = document.createElement("canvas"), from = new URLSearchParams(location.search);
  canvas.setAttribute("role", "img");
  canvas.setAttribute("aria-label", SHOWS[name].title);
  find("canvas").replaceWith(canvas);
  document.title = SHOWS[name].title;
  numbers.textContent = "";
  for (const button of choice.children) button.setAttribute("aria-pressed", String(button.dataset.show === name));
  document.body.className = "loading";
  setTimeout(() => { if (document.body.className === "loading") numbers.textContent = "The graphics chip is getting ready"; }, 1500);
  stage = new Worker(new URL("stage.mjs", import.meta.url), { type: "module" });
  stage.onmessage = ({ data }) => {
    if (data.playing) {
      document.body.className = "";
      stay();
    }
    if (data.told) {
      window.told = data.told;
      numbers.textContent = SHOWS[name].tell(data.told);
    }
    if (data.answer !== undefined || data.number) questions.get(data.number)?.(data.answer);
    if (data.failed) fail(data.failed);
  };
  stage.onerror = ({ message }) => fail(message);
  const surface = canvas.transferControlToOffscreen();
  stage.postMessage({ canvas: surface, show: name, size: size(canvas), seen: !document.hidden, threads: Number(from.get("threads")) || undefined, seed: from.has("seed") ? Number(from.get("seed")) : undefined }, [surface]);
  sizes.disconnect();
  sizes.observe(canvas);
}

/**
 * The canvas's size in the screen's own pixels, so that one pixel of the picture is one pixel of the screen. Beyond 4K
 * the picture is drawn at a half, because no memory is large enough for the rest.
 * @param {HTMLCanvasElement} canvas The canvas.
 * @param {ResizeObserverEntry} [entry] What an observer knows better than the page.
 * @returns {number[]} Width and height.
 */
function size(canvas, entry) {
  const exact = entry?.devicePixelContentBoxSize?.[0], dense = devicePixelRatio || 1;
  let w = exact?.inlineSize ?? Math.round(canvas.clientWidth * dense), h = exact?.blockSize ?? Math.round(canvas.clientHeight * dense);
  while (w * h > 9e6) [w, h] = [w >> 1, h >> 1];
  return [Math.max(64, w), Math.max(64, h)];
}

/**
 * Says why nothing plays.
 * @param {string} why The reason, as the browser gives it.
 */
function fail(why) {
  document.body.className = "failed";
  numbers.textContent = `It cannot play here: ${why}`;
  window.failed = why;
}

/**
 * Asks the saver for something. Tests and the photographer use it; the page does not.
 * @param {string} what The name of one of the saver's functions.
 * @param {...unknown} values What to give it.
 * @returns {Promise<unknown>} What it answers, between two pictures.
 */
window.ask = (what, ...values) => new Promise((resolve) => {
  questions.set(++number, resolve);
  stage.postMessage({ ask: what, with: values, number });
});

const sizes = new ResizeObserver(([entry]) => stage.postMessage({ size: size(entry.target, entry) }));
document.addEventListener("visibilitychange", () => stage.postMessage({ seen: !document.hidden }));
// In another page's frame, a saver that is scrolled away rests as well.
new IntersectionObserver(([entry]) => stage?.postMessage({ seen: entry.isIntersecting && !document.hidden })).observe(document.body);

/** Whether the page around this one has filled the screen with it. AsmSdk's site plays the savers in a frame. */
let outside = false;
addEventListener("message", ({ source, data }) => {
  if (parent === window || source !== parent || typeof data?.full !== "boolean") return;
  outside = data.full;
  label();
});

/** Fills the screen, or gives it back. A browser that has no full screen, as on an iPhone, stays as it is. */
async function toggle() {
  if (document.fullscreenElement) await document.exitFullscreen();
  else if (outside) parent.postMessage({ leave: true }, location.origin);                 // whoever has filled the screen has to give it back
  else await document.documentElement.requestFullscreen?.({ navigationUI: "hide" });
}

/** Writes on the button what it does now. */
function label() {
  const on = outside || Boolean(document.fullscreenElement);
  full.querySelector("span").textContent = on ? "Leave" : "Full screen";
  full.querySelector("kbd").textContent = on ? "Esc" : "F11";
}

/** Keeps the screen on while a saver fills it. The browser takes that back by itself when the tab is hidden. */
let awake;
document.addEventListener("fullscreenchange", async () => {
  label();
  try {
    if (document.fullscreenElement) awake = await navigator.wakeLock?.request("screen");
    else await awake?.release();
  } catch { }                                           // on a battery that is nearly empty, for one: then the screen may go dark
});
addEventListener("keydown", (event) => {
  const key = event.key.toLowerCase();
  if (key === "f11" || key === "f") {
    event.preventDefault();                             // F11 would fill the screen with the whole window: this is the same without its frame
    toggle().catch(console.warn);
  }
  if ("123".includes(key)) choice.children[Number(key) - 1].click();
});
full.addEventListener("click", () => toggle().catch(console.warn));
choice.addEventListener("click", ({ target }) => {
  const name = target.closest("button")?.dataset.show;
  if (name) location.hash = name;
});
addEventListener("hashchange", () => play(location.hash.slice(1)));

/** The timer that takes the words away. */
let leaving;
/** Shows the words and the pointer. They leave after three seconds without a hand on the mouse or the keyboard, but only while a saver plays. */
const stay = () => {
  words.classList.remove("gone");
  document.documentElement.style.cursor = "";
  clearTimeout(leaving);
  leaving = setTimeout(() => {
    if (document.body.className) return;                // nothing plays yet, or never will: the words say why
    words.classList.add("gone");
    document.documentElement.style.cursor = "none";
  }, 3000);
};
for (const kind of ["pointermove", "pointerdown", "keydown", "focusin"]) addEventListener(kind, stay);
addEventListener("pointermove", ({ clientX, clientY }) => stage?.postMessage({ hand: [clientX / innerWidth, clientY / innerHeight] }));
document.addEventListener("pointerleave", () => stage?.postMessage({ hand: null }));
stay();
play(location.hash.slice(1));
