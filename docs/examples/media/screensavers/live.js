// live.js - plays a screensaver where its page shows a film of it. The saver is the page of samples/Screensavers, in a frame.
//
// A click, and not by itself: a screensaver keeps most of the processor and the graphics chip busy. F11 fills the screen with
// it, before the click as well as after.
import { answerWith } from "../gears/live.js";

const page = new URL("index.html", import.meta.url), headers = new URL("headers.js", import.meta.url);

/**
 * Lets a figure play.
 * @param {HTMLElement} figure A figure of class ex-saver. `data-show` names the saver, as in the page's address.
 */
function prepare(figure) {
  const stage = figure.querySelector(".ex-stage"), start = figure.querySelector(".ex-start"), full = figure.querySelector(".ex-full"), alone = figure.querySelector("figcaption a"), film = stage.querySelector("video");
  const address = new URL(`#${figure.dataset.show}`, page);
  /** The frame with the saver, once somebody has started it. */
  let frame = null;
  /** Tells the saver whether this page has filled the screen with it. The saver's own button shows it, and gives the screen back. */
  const tell = () => frame?.contentWindow?.postMessage({ full: document.fullscreenElement === stage }, location.origin);

  /**
   * Puts the saver in the film's place.
   * @returns {Promise<void>} Done when the frame is there. The saver itself needs a moment more.
   */
  async function play() {
    if (frame) return;
    frame = document.createElement("iframe");
    frame.title = `The screensaver: ${document.title}`;
    frame.allow = "fullscreen; screen-wake-lock";
    start.disabled = true;
    // Without the worker it plays all the same, but with one thread, and then with far less in the picture.
    await answerWith(headers).catch(console.warn);
    frame.onload = tell;                                // the screen may have been filled before there was anybody to hear it
    frame.src = address;
    film.pause();
    stage.replaceChildren(frame);
    figure.classList.add("ex-plays");
    frame.focus();                                      // from here on, the keys are the saver's
  }

  /** Fills the screen with it, or gives the screen back. */
  async function fill() {
    if (document.fullscreenElement) return document.exitFullscreen();
    const filled = stage.requestFullscreen?.({ navigationUI: "hide" });   // first, because a browser allows this only right after a click or a key
    await play();
    await filled;
  }

  start.onclick = play;
  full.onclick = () => fill().catch(console.warn);
  full.hidden = !document.fullscreenEnabled;
  addEventListener("keydown", (event) => {
    if (event.key !== "F11") return;
    event.preventDefault();
    fill().catch(console.warn);
  });
  document.addEventListener("fullscreenchange", tell);
  addEventListener("message", ({ source, data }) => { if (frame && source === frame.contentWindow && data?.leave && document.fullscreenElement) document.exitFullscreen(); });
  // The link works without a click on the button, so it has to see to the headers itself.
  alone.href = address;
  alone.onclick = async (event) => {
    event.preventDefault();
    const tab = window.open();                          // now, because a browser blocks a window that comes later
    await answerWith(headers).catch(console.warn);
    (tab ?? window).location = address;                 // no window at all: then in this one
  };
}

for (const figure of document.querySelectorAll(".ex-saver")) prepare(figure);
