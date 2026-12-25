// server.js - a service worker whose answers come from assembly: the web server of samples/Postcard, with its pages in it.
//
// A browser asks a service worker first, before it asks the network. This one writes each request the way it would
// travel, as HTTP, and hands the bytes to postcard.wasm. What comes back is HTTP too: a head, and a compressed file.
// It answers for the folder "site" next to it, where there is no file. The network never hears of these requests.

const FOLDER = new URL("site/", location).pathname;
const server = WebAssembly.instantiateStreaming(fetch(new URL("postcard.wasm", location))).then(({ instance }) => instance.exports);
/** Tells the page about every request, for the log under the card. */
const log = new BroadcastChannel("postcard");

addEventListener("install", () => skipWaiting());
addEventListener("activate", (event) => event.waitUntil(clients.claim()));
addEventListener("fetch", (event) => {
  const { origin, pathname } = new URL(event.request.url);
  // The page for a wrong address names its style sheet as "/style.css", from the top of the server.
  if (origin === location.origin) event.respondWith(serve(event.request.method, pathname.startsWith(FOLDER) ? pathname.slice(FOLDER.length - 1) : pathname));
});

/**
 * Asks the server for one file.
 * @param {string} method GET, or another word that the server may not like.
 * @param {string} path The path, with the slash.
 * @returns {Promise<Response>} Its answer, as the browser takes it.
 */
async function serve(method, path) {
  const { memory, request_address, reply_address, answer } = await server;
  const request = new TextEncoder().encode(`${method} ${path} HTTP/1.1\r\nHost: ${location.host}\r\n\r\n`);
  if (request.length > 4096) return new Response("This address is too long for the server.", { status: 414 });
  new Uint8Array(memory.buffer, request_address(), request.length).set(request);
  const begun = performance.now();
  answer(request.length);
  const ms = performance.now() - begun;
  const [at, length] = new Uint32Array(memory.buffer, reply_address(), 2), bytes = new Uint8Array(memory.buffer, at, length).slice();

  // The head ends with an empty line. Its first line has the status, and every other one a header.
  const text = new TextDecoder("latin1").decode(bytes), end = text.indexOf("\r\n\r\n"), [first, ...lines] = text.slice(0, end).split("\r\n");
  const [, status, words] = /^HTTP\/1\.1 (\d+) (.*)$/.exec(first);
  const headers = new Headers(lines.map((line) => line.split(": ")));
  log.postMessage({ method, path, status: Number(status), words, length, ms });

  // The browser unpacks what comes from the network, and not what a service worker makes.
  let body = new Blob([bytes.subarray(end + 4)]).stream().pipeThrough(new DecompressionStream("gzip"));
  for (const name of ["Content-Encoding", "Content-Length"]) headers.delete(name);
  // "Back to the card" leads to the top of the server, which is this folder here.
  if (headers.get("Content-Type")?.startsWith("text/html")) body = (await new Response(body).text()).replaceAll('href="/"', `href="${FOLDER}"`);
  return new Response(body, { status: Number(status), statusText: words, headers });
}
