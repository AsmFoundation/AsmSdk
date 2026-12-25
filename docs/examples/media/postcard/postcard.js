// postcard.js - the card at the top of the page about Postcard, in a frame that a service worker answers for (server.js),
// and under it what the server was asked. The reader can ask for something else.
import { begin, giveUp } from "../live.js";

/** Lines of the log that are kept. */
const LINES = 6;

/**
 * Starts the server and asks it for the card.
 * @param {HTMLElement} figure The figure.
 */
async function postcard(figure) {
  const frame = figure.querySelector("iframe"), log = figure.querySelector("ol"), form = figure.querySelector("form"), input = form.querySelector("input");
  const site = new URL("site/", import.meta.url);
  if (!navigator.serviceWorker) throw new Error("no service workers in this window");

  new BroadcastChannel("postcard").onmessage = ({ data: { method, path, status, words, length, ms } }) => {
    const line = document.createElement("li"), time = ms < 0.05 ? "under 0.1 ms" : `${ms.toFixed(1)} ms`;
    for (const [text, name] of [[`${method} ${path}`, "ex-ask"], [`${status} ${words}`, status === 200 ? "ex-good" : "ex-bad"], [`${length.toLocaleString("en")} bytes`, ""], [time, ""]]) {
      const part = document.createElement("span");
      part.textContent = text;
      part.className = name;
      line.append(part);
    }
    log.append(line);
    while (log.children.length > LINES) log.firstElementChild.remove();
  };

  const registration = await navigator.serviceWorker.register(new URL("server.js", import.meta.url), { scope: site.pathname });
  const worker = registration.active ?? registration.waiting ?? registration.installing;
  if (worker.state !== "activated") await new Promise((resolve) => worker.addEventListener("statechange", () => worker.state === "activated" && resolve()));

  /**
   * Lets the frame ask for a path.
   * @param {string} path With or without the slash in front.
   */
  const ask = (path) => { frame.src = new URL(path.replace(/^\/*/, ""), site); };
  form.addEventListener("submit", (event) => {
    event.preventDefault();
    ask(input.value);
  });
  ask("");
  frame.addEventListener("load", () => begin(figure), { once: true });
}

for (const figure of document.querySelectorAll(".ex-postcard")) postcard(figure).catch((error) => giveUp(figure, error));
