// race.mjs - converts one video twice at the same time: with ffmpeg.wasm as it was published, and with the same
// ffmpeg.wasm and Turbo in it. Then it compares the two files.
//
//   node race.mjs film.mp4                              to H.264, as FFmpeg does it when nothing else is said
//   node race.mjs film.mp4 -vf scale=640:-2 -t 3        with FFmpeg's options for the output
//   node race.mjs film.mp4 --core 0.12.10               in another version of ffmpeg.wasm
//
// The first run downloads ffmpeg.wasm, 34 MB, into obj/builds. The new video is out.mp4, in the current folder.
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { basename } from "node:path";
import { Worker, isMainThread, parentPort, workerData } from "node:worker_threads";
import { get, load } from "./tools/builds.mjs";
import { install, open } from "./turbo.js";

/** Turbo's module, as "dotnet build -c Release" leaves it. */
const TURBO = new URL("bin/Release/freestanding/browser-wasm/turbo.wasm", import.meta.url);

/**
 * One of the two: converts the video in a thread of its own, and tells how many pictures are ready. In the end it
 * sends the time and the file, or what FFmpeg said last when it failed.
 * @param {object} job What the thread was given.
 * @param {string} job.build The build, a key of "builds".
 * @param {string} job.film The video's path.
 * @param {string[]} job.options FFmpeg's options for the output.
 * @param {boolean} job.fast Whether Turbo is wanted.
 * @param {Int32Array} job.start Shared memory: 0 until both may begin.
 * @throws {Error} places.js does not know the build, so there is nothing to compare.
 */
async function run({ build, film, options, fast, start }) {
  const { core, memory, table } = await open(await load(build)), log = [];
  if (fast && !await install(memory, table, readFileSync(TURBO))) throw new Error(`places.js does not know ${build}`);
  let pictures = 0;
  core.setLogger(({ message }) => {
    // FFmpeg's own progress stands still at first, because the encoder looks 40 pictures ahead. With "debug" the
    // encoder itself says when a picture is ready.
    if (/^\[libx264.*frame= *\d+ QP=/.test(message)) parentPort.postMessage({ pictures: ++pictures });
    else log.push(message);
  });
  core.FS.writeFile(basename(film), readFileSync(film));
  parentPort.postMessage({ ready: true });
  Atomics.wait(start, 0, 0);                                            // for the other one, so that both begin together
  const begin = performance.now();
  const status = await core.exec("-loglevel", "debug", "-i", basename(film), ...options, "out.mp4");
  const took = performance.now() - begin;
  parentPort.postMessage(status ? { error: log.slice(-6).join("\n") } : { took, file: core.FS.readFile("out.mp4") });
}

/**
 * Starts both, shows how far they are, says how it ended, and writes out.mp4.
 * @param {string} build The build, a key of "builds".
 * @param {string} film The video's path.
 * @param {string[]} options FFmpeg's options for the output.
 * @returns {Promise<boolean>} Whether both wrote the same file.
 * @throws {Error} FFmpeg refused the video or the options, or the build could not be downloaded.
 */
async function race(build, film, options) {
  await get(build);                                                     // once, before two threads ask for it
  const start = new Int32Array(new SharedArrayBuffer(4)), far = [0, 0], results = [];
  let ready = 0;
  const show = () => process.stdout.isTTY && process.stdout.write(`\r  pictures ready: ${far[0]} as published, ${far[1]} with Turbo `);
  await Promise.all([false, true].map((fast, i) => new Promise((resolve, reject) => {
    const thread = new Worker(new URL(import.meta.url), { workerData: { build, film, options, fast, start } });
    thread.on("error", reject).on("message", (said) => {
      if (said.ready && ++ready === 2) { start[0] = 1; Atomics.notify(start, 0); }
      if (said.pictures) { far[i] = said.pictures; show(); }
      if (said.error) reject(new Error(said.error));
      if (said.file) { results[i] = said; thread.terminate().then(resolve); }
    });
  })));
  const [old, fast] = results, seconds = ({ took }) => `${(took / 1000).toFixed(1)} s`;
  const same = Buffer.compare(old.file, fast.file) === 0;
  writeFileSync("out.mp4", fast.file);
  console.log(`${process.stdout.isTTY ? "\r" : ""}  as published   ${seconds(old)}                                  `);
  console.log(`  with Turbo     ${seconds(fast)}, ${(old.took / fast.took).toFixed(1)} times as fast`);
  console.log(same ? `  Both wrote the same file, byte for byte: out.mp4, ${fast.file.length.toLocaleString("en")} bytes`
    : "  The two files are not the same. That is a mistake in Turbo: please open an issue.");
  return same;
}

if (!isMainThread) await run(workerData);
else {
  const [film, ...options] = process.argv.slice(2), at = options.indexOf("--core");
  const version = at < 0 ? "0.13.0" : options.splice(at, 2)[1];
  if (!film || !existsSync(film)) { console.error("usage: node race.mjs <video> [--core 0.12.10] [FFmpeg's options]"); process.exit(2); }
  if (!existsSync(TURBO)) { console.error("turbo.wasm is missing. Build it first: dotnet build -c Release"); process.exit(2); }
  console.log(`${basename(film)} in ffmpeg.wasm ${version}, twice at the same time:`);
  try {
    process.exitCode = await race(`ffmpeg.wasm ${version}`, film, options) ? 0 : 1;
  } catch (e) {
    console.error(e.message);
    process.exit(1);
  }
}
