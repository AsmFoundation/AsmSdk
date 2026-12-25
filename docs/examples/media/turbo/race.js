// race.js - the race on the page about Turbo: one film, converted twice at the same time, in the reader's own browser.
//
// For <figure class="ex-race"> with two .ex-lane, each with a video, an <output> for the time and a <progress>; a
// button to start; a file input for a film of the reader's; and a .ex-race-say for what there is to say. While a lane
// converts, its video plays at the speed of its encoder. Then it plays the new file.

/** What FFmpeg is asked to do. The page shows the same words. */
const OPTIONS = ["-t", "3", "-vf", "scale=640:-2"];

/** How many seconds of the film that is, at most. */
const SECONDS = 3;

for (const figure of document.querySelectorAll(".ex-race")) {
  const lanes = [...figure.querySelectorAll(".ex-lane")].map((lane) => ({
    lane, video: lane.querySelector("video"), time: lane.querySelector("output"), bar: lane.querySelector("progress"),
  }));
  const start = figure.querySelector("button"), input = figure.querySelector("input"), say = figure.querySelector(".ex-race-say");
  /** Milliseconds as the lanes show them. */
  const seconds = (ms) => `${(ms / 1000).toFixed(1)} s`;
  /** The film's address: the page's own, or a blob of the reader's. And the two workers, while they run. */
  let film = lanes[0].video.src, workers = [];

  /** Ends both lanes, and gives their memory back. */
  const stop = () => {
    for (const worker of workers) worker.terminate();
    workers = [];
    start.disabled = input.disabled = false;
  };

  /**
   * Shows a video in a lane, from its beginning and standing still.
   * @param {{video: HTMLVideoElement}} lane The lane.
   * @param {string} address The video's address. One that was made for an earlier file is given back.
   */
  const show = ({ video }, address) => {
    if (video.src.startsWith("blob:") && video.src !== film) URL.revokeObjectURL(video.src);
    video.loop = false;
    video.playbackRate = 1;
    if (video.src !== address) video.src = address;
    video.pause();
    video.currentTime = 0;
  };

  /**
   * Puts a lane back to the start, with the film in it.
   * @param {object} one The lane.
   */
  const reset = (one) => {
    show(one, film);
    one.lane.classList.remove("ex-done");
    one.bar.value = 0;
    one.time.textContent = seconds(0);
  };

  /**
   * Loads FFmpeg into a lane's worker, and hands it the film.
   * @param {Worker} worker The worker.
   * @param {ArrayBuffer} bytes The film. The worker gets a copy.
   * @param {boolean} fast Whether Turbo is wanted.
   * @returns {Promise<void>} Done when it could begin. Fails with a sentence for the reader.
   */
  const ready = (worker, bytes, fast) => new Promise((resolve, reject) => {
    worker.onmessage = ({ data }) => (data.ready ? resolve() : reject(new Error(data.error)));
    worker.onerror = () => reject(new Error("ffmpeg.wasm did not load from cdn.jsdelivr.net."));
    worker.postMessage({ film: bytes, fast });
  });

  /**
   * Lets a lane run. Its clock and its video keep going until the file is there, and then the lane plays the file.
   * @param {Worker} worker The lane's worker, which is ready.
   * @param {object} one The lane.
   * @returns {Promise<{took: number, file: Uint8Array}>} The time in milliseconds, and the file. Fails with what
   * FFmpeg said last.
   */
  const run = (worker, one) => new Promise((resolve, reject) => {
    const begin = performance.now(), long = Math.min(SECONDS, one.video.duration || SECONDS);
    let done = false;
    const tick = () => { if (!done) { one.time.textContent = seconds(performance.now() - begin); requestAnimationFrame(tick); } };
    worker.onmessage = ({ data }) => {
      if (data.done !== undefined) {
        const { video } = one, here = Math.min(long, data.done);
        one.bar.value = here / long;
        // The video goes on at the speed of the encoder so far, and catches up a little where it is behind. No
        // browser plays at less than a sixteenth of the normal speed.
        const speed = here / ((performance.now() - begin) / 1000);
        video.playbackRate = Math.min(4, Math.max(0.07, speed + (here - video.currentTime) / 2));
        if (video.paused) video.play().catch(() => { });
        return;
      }
      done = true;
      if (data.error) return reject(new Error(data.error));
      one.time.textContent = seconds(data.took);
      one.lane.classList.add("ex-done");
      one.bar.value = 1;
      show(one, URL.createObjectURL(new Blob([data.file], { type: "video/mp4" })));
      one.video.loop = true;
      one.video.play().catch(() => { });
      resolve(data);
    };
    worker.postMessage({ options: OPTIONS });
    tick();
  });

  start.addEventListener("click", async () => {
    start.disabled = input.disabled = true;
    say.textContent = "Loading ffmpeg.wasm, 11 MB …";
    lanes.forEach(reset);
    try {
      const bytes = await (await fetch(film)).arrayBuffer();
      workers = lanes.map(() => new Worker(new URL("racer.js", import.meta.url), { type: "module" }));
      await Promise.all(workers.map((worker, i) => ready(worker, bytes, i === 1)));
      say.textContent = "Both are running.";
      const [old, fast] = await Promise.all(workers.map((worker, i) => run(worker, lanes[i])));
      const same = old.file.length === fast.file.length && old.file.every((byte, i) => byte === fast.file[i]);
      say.textContent = `${(old.took / fast.took).toFixed(1)} times as fast. ${same ? `Both files are the same, byte for byte: ${fast.file.length.toLocaleString("en")} bytes.` : "But the two files differ. That is a mistake in Turbo."}`;
      start.textContent = "Once more";
    } catch (e) {
      say.textContent = e.message;
    }
    stop();
  });

  input.addEventListener("change", () => {
    if (!input.files.length) return;
    if (film.startsWith("blob:")) URL.revokeObjectURL(film);
    film = URL.createObjectURL(input.files[0]);
    lanes.forEach(reset);
    say.textContent = `${input.files[0].name}: its first ${SECONDS} seconds.`;
  });
  start.disabled = input.disabled = false;
}
