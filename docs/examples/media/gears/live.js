// live.js - lets the example run where the guide shows its picture. The guide is the README of samples/Gears, which has a
// picture there, because GitHub shows it too. On the site, a click puts the example's own page in its place.
//
// A click, and not by itself: third gear keeps every core busy.

/**
 * Puts a service worker in front of a folder and waits until it answers for it.
 * @param {URL} script The worker. Its folder is what it answers for.
 * @returns {Promise<void>} Done when the next page from that folder will go through it.
 * @throws {Error} When the browser has no service workers, as in some private windows.
 */
export async function answerWith(script) {
  const registration = await navigator.serviceWorker.register(script);
  const worker = registration.active ?? registration.waiting ?? registration.installing;
  if (worker.state !== "activated") await new Promise((resolve) => worker.addEventListener("statechange", () => worker.state === "activated" && resolve()));
}

const picture = document.querySelector('article img[src$="/media/gears.jpg"]');
if (picture) {
  const place = picture.closest("p"), figure = document.createElement("figure");
  figure.className = "ex-shot ex-live ex-gears";
  figure.innerHTML = `
    <div class="ex-stage"><button type="button" class="ex-start">Run it in this page</button></div>
    <figcaption>Third gear uses every core of your computer. If it stays empty here, as in Firefox, open the example
      <a target="_blank">on a page of its own</a>.</figcaption>`;
  const stage = figure.querySelector(".ex-stage"), start = figure.querySelector("button"), alone = figure.querySelector("a");
  const page = new URL("index.html", import.meta.url), headers = new URL("headers.js", import.meta.url);
  place.replaceWith(figure);
  stage.prepend(picture);
  alone.href = page;

  // The link works without the click on the button too, so it has to see to the headers itself.
  alone.onclick = async (event) => {
    event.preventDefault();
    const tab = window.open();                           // now, because a browser blocks a window that comes later
    await answerWith(headers).catch(console.warn);
    (tab ?? window).location = page;                     // no window at all: then in this one
  };
  start.onclick = async () => {
    start.disabled = true;
    // Without the worker everything runs but the threads, and the page itself says so.
    await answerWith(headers).catch(console.warn);
    const frame = document.createElement("iframe");
    frame.title = "The example: two galaxies of stars, and four gears to move them with";
    frame.src = page;
    stage.replaceChildren(frame);
  };
}
