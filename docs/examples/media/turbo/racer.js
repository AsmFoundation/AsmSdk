// racer.js - one lane of the race on the page about Turbo: ffmpeg.wasm in a thread of its own, as it was published or
// with Turbo in it. race.js starts two of these.
import createFFmpegCore from "https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.13.0/dist/esm/ffmpeg-core.js";
import { turbo } from "./turbo.js";

/** FFmpeg, once it is loaded. */
let core;

/**
 * Two messages come in. The first has the film and says whether Turbo is wanted; the answer is "ready". The second has
 * FFmpeg's options, and the lane converts the film. It answers after every picture with how many seconds of the film
 * are done, and in the end with the time and the file. Whatever goes wrong comes back as "error".
 */
onmessage = async ({ data }) => {
  try {
    if (data.film) {
      core = await (data.fast ? turbo(createFFmpegCore) : createFFmpegCore)();
      if (data.fast && !core.turbo) throw new Error("Turbo does not know this version of ffmpeg.wasm.");
      core.FS.writeFile("film", new Uint8Array(data.film));
      return postMessage({ ready: true });
    }
    // FFmpeg's own progress stands still at first, because the encoder looks 40 pictures ahead. With "debug" the encoder
    // itself says when a picture is ready.
    const last = [], begin = performance.now();
    let pictures = 0, rate = 0;
    core.setLogger(({ message }) => {
      rate ||= Number(/ ([\d.]+) fps/.exec(message)?.[1] ?? 0);
      if (/^\[libx264.*frame= *\d+ QP=/.test(message)) return postMessage({ done: ++pictures / (rate || 30) });
      if (message.trim() && !message.startsWith("Exiting")) last.push(message.trim());
      if (last.length > 2) last.shift();
    });
    const status = await core.exec("-loglevel", "debug", "-i", "film", ...data.options, "out.mp4");
    const took = performance.now() - begin;
    if (status) throw new Error(`FFmpeg stopped. Its last words: ${last.join(" ")}`);
    const file = core.FS.readFile("out.mp4");
    postMessage({ took, file }, [file.buffer]);
  } catch (e) {
    postMessage({ error: String(e.message ?? e) });
  }
};
