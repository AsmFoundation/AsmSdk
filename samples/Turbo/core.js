// core.js - ffmpeg.wasm's core with Turbo in it, for pages that use the package @ffmpeg/ffmpeg:
//
//   await ffmpeg.load({
//     coreURL: new URL("turbo/core.js", document.baseURI).href,
//     wasmURL: "https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.13.0/dist/esm/ffmpeg-core.wasm",
//   });
//
// Give both addresses. Without wasmURL the package looks for a core.wasm next to this file, and there is none. And
// give this file's plain address, not one from toBlobURL: from inside a blob it would not find turbo.js.
//
// Put turbo.js, places.js and turbo.wasm next to it.
import createFFmpegCore from "https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.13.0/dist/esm/ffmpeg-core.js";
import { turbo } from "./turbo.js";

/** What the package calls to start FFmpeg. */
export default turbo(createFFmpegCore);
