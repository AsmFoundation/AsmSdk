// builds.mjs - the published builds of FFmpeg for WebAssembly that Turbo knows, and how the tools get them: from npm's
// packages on the jsDelivr CDN, once, into obj/builds. They are not in this repository, and they keep their own
// licenses: ffmpeg.wasm's builds contain x264 and are under the GPL, libav.js's are under the LGPL.
import { createHash } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

/** Where the downloaded builds go: a folder that "dotnet build" uses too, and that git does not see. */
const STORE = fileURLToPath(new URL("../obj/builds/", import.meta.url));

/**
 * A build in the npm package of ffmpeg.wasm.
 * @param {string} version The package's version.
 * @param {string} js The SHA-256 of its JavaScript.
 * @param {string} wasm The SHA-256 of its module.
 * @returns {{folder: string, files: Record<string, string>}} An entry of "builds".
 */
const ffmpegWasm = (version, js, wasm) => ({ folder: `@ffmpeg/core@${version}/dist/esm/`, files: { "ffmpeg-core.js": js, "ffmpeg-core.wasm": wasm } });

/**
 * A build in one of the npm packages of libav.js, which has one for each selection of formats.
 * @param {string} selection The selection, as libav.js calls it.
 * @param {string} js The SHA-256 of its JavaScript.
 * @param {string} wasm The SHA-256 of its module.
 * @returns {{folder: string, files: Record<string, string>}} An entry of "builds".
 */
const libavJs = (selection, js, wasm) => ({
  folder: `@libav.js/variant-${selection}@6.11.9/dist/`,
  files: { [`libav-6.11.9.0.2-${selection}.wasm.mjs`]: js, [`libav-6.11.9.0.2-${selection}.wasm.wasm`]: wasm },
});

/** The builds. For each: its folder on the CDN, and its two files with their SHA-256. */
export const builds = {
  "ffmpeg.wasm 0.13.0": ffmpegWasm("0.13.0", "3768cf6956aed622263e073851e8fbda70fc18edf6b4daa66d04ae55ed262b5f", "835a6df221f059011db44c2d3a77bdfc3028518e505e9deb05c380ccc6fd5996"),
  "ffmpeg.wasm 0.12.10": ffmpegWasm("0.12.10", "67a48f11645f85439f3fde4f2119042c16b374b910206b7a7a24f342e28dcae3", "9f57947a5bd530d8f00c5b3f2cb2a3492faa7e5d823315342d6a8656d0a6b7b7"),
  "libav.js 6.11.9, vp8-opus-avf": libavJs("vp8-opus-avf", "09753bbd0a86b629475f5c91d175292e169aa71def80514ef17f83d6fd0ec9de", "b01d234b7a823ccabf473e6ce90e02ec0ea71d95014a1c6e4d64b901e4d84084"),
  "libav.js 6.11.9, vp9-opus-avf": libavJs("vp9-opus-avf", "f2125f9664b03dfcbf46a8ce1daa757ae3a1037b09696e8b573a41d2065fe507", "ef77ecd5ecb5b2f947f1b884bbf7bcc8b15ff63b6ab36a6e27be7dd1fedb7085"),
};

/**
 * Gets a build, if it is not there yet.
 * @param {string} name A key of "builds".
 * @returns {Promise<{js: string, wasm: string}>} Where its two files are.
 * @throws {Error} There is no such build, the download failed, or a file is not the one that is meant. Nothing of it is
 * kept then.
 */
export async function get(name) {
  if (!builds[name]) throw new Error(`tools/builds.mjs has no "${name}". It has: ${Object.keys(builds).join("; ")}`);
  const { folder, files } = builds[name], here = join(STORE, name.replace(/[^\w.-]+/g, "-"));
  mkdirSync(here, { recursive: true });
  // The files are ES modules, and Node believes it only when a package.json next to them says so.
  writeFileSync(join(here, "package.json"), '{ "type": "module" }\n');
  const paths = await Promise.all(Object.entries(files).map(async ([file, hash]) => {
    const path = join(here, file), right = (bytes) => createHash("sha256").update(bytes).digest("hex") === hash;
    try {
      if (right(readFileSync(path))) return path;
    } catch { }                                                         // not there yet
    const address = `https://cdn.jsdelivr.net/npm/${folder}${file}`, answer = await fetch(address);
    const bytes = Buffer.from(await answer.arrayBuffer());
    if (!answer.ok || !right(bytes)) throw new Error(`${address} is not the file that was expected (${answer.status}, ${bytes.length} bytes)`);
    writeFileSync(path, bytes);
    return path;
  }));
  return { js: paths[0], wasm: paths[1] };
}

/**
 * Loads a build in Node.
 * @param {string} name A key of "builds".
 * @returns {Promise<(options?: object) => Promise<object>>} The function that starts it, as its JavaScript exports it.
 * @throws {Error} As "get" does.
 */
export async function load(name) {
  const { js, wasm } = await get(name);
  // ffmpeg.wasm 0.12 is made for a browser's worker and asks for its own address there.
  globalThis.self ??= globalThis;
  globalThis.location ??= { href: pathToFileURL(js).href };
  const { default: create } = await import(pathToFileURL(js).href);
  return (options) => create({ wasmBinary: readFileSync(wasm), ...options });
}
