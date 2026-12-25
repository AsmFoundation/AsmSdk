// check.mjs - asks the server in postcard.wasm as a visitor would, and compares its answers with the files in ../www:
// what GET and HEAD get, a wrong address, a word that the server refuses, requests that arrive in pieces or together, and
// when the connection has to end.
//
//   dotnet build -c Release
//   node check.mjs [postcard.wasm]
import { readFile } from "node:fs/promises";
import { gunzipSync } from "node:zlib";

const file = process.argv[2] ?? new URL("bin/Release/freestanding/browser-wasm/postcard.wasm", import.meta.url);
const { memory, request_address, reply_address, answer } = new WebAssembly.Instance(new WebAssembly.Module(await readFile(file))).exports;

/**
 * Sends bytes to the server.
 * @param {string} text What arrived on the connection so far.
 * @returns {{read: number, bytes: Buffer, last: boolean}} How much of it was answered, 0 when the rest has not come; the
 * answer; and whether the connection ends with it.
 */
function send(text) {
  const bytes = Buffer.from(text, "latin1"), room = new Uint8Array(memory.buffer, request_address(), 4096);
  room.fill(0x0a);                                      // an earlier request must not help
  room.set(bytes);
  const read = answer(bytes.length), [at, length, last] = new Uint32Array(memory.buffer, reply_address(), 3);
  return { read, bytes: Buffer.from(memory.buffer.slice(at, at + length)), last: last === 1 };
}

/**
 * Stops with a sentence when something is not as it has to be.
 * @param {boolean} good Whether it is.
 * @param {string} what What was expected.
 */
function check(good, what) {
  if (!good) throw new Error(what);
}

const pages = { "/": "index.html", "/style.css": "style.css", "/dusk.svg": "dusk.svg", "/stamp.svg": "stamp.svg" };
for (const [path, name] of [...Object.entries(pages), ["/nothing", "404.html"], ["/index.html", "404.html"], ["/style.cs", "404.html"], ["/style.css2", "404.html"]]) {
  const want = await readFile(new URL(`../www/${name}`, import.meta.url)), request = `GET ${path} HTTP/1.1\r\nHost: a\r\n\r\n`;
  const { read, bytes, last } = send(request), split = bytes.indexOf("\r\n\r\n") + 4, head = bytes.subarray(0, split).toString("latin1");
  check(read === request.length && !last, `${path}: the whole request is read, and the connection stays`);
  check(head.startsWith(name === "404.html" ? "HTTP/1.1 404 Not Found\r\n" : "HTTP/1.1 200 OK\r\n"), `${path}: ${head}`);
  check(gunzipSync(bytes.subarray(split)).equals(want), `${path}: the answer is ${name}`);
  check(head.includes(`\r\nContent-Length: ${bytes.length - split}\r\n`), `${path}: the length is right`);
  check(send(request.replace("GET", "HEAD")).bytes.equals(bytes.subarray(0, split)), `HEAD ${path}: the head alone`);
  check(send(request.replace(" HTTP", "?a=b HTTP")).bytes.equals(bytes), `${path}?a=b: the same page`);
}

const plain = "GET / HTTP/1.1\r\nHost: a\r\n\r\n";
for (let i = 1; i < plain.length; i++) check(send(plain.slice(0, i)).read === 0, `${i} bytes are no request yet`);
check(send(plain + plain).read === plain.length, "of two requests, the first is answered first");
check(send("GET / HTTP/1.0\r\n\r\n").last, "HTTP/1.0 ends the connection");
for (const line of ["Connection: close", "CONNECTION: Close", "Content-Length: 3", "transfer-encoding: chunked"]) check(send(`GET / HTTP/1.1\r\n${line}\r\n\r\n`).last, `${line} ends it`);
check(!send("GET / HTTP/1.1\r\nConnection: keep-alive\r\n\r\n").last, "keep-alive does not");
for (const word of ["POST", "HEADS", "get", "DELETE"]) {
  const { bytes, last } = send(`${word} / HTTP/1.1\r\n\r\n`);
  check(last && bytes.toString("latin1").startsWith("HTTP/1.1 405 Method Not Allowed\r\nAllow: GET, HEAD\r\n"), `${word} is refused`);
}
console.log("every answer is right");
