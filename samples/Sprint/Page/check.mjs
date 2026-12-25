// check.mjs - holds the function against the C# one: random links, and each picture has to be the same, character for
// character. svg() is ../Function/Chart.cs in JavaScript.
//
//   dotnet build -c Release
//   node check.mjs [bars.wasm]
import { readFile } from "node:fs/promises";

const file = process.argv[2] ?? new URL("bin/Release/freestanding/browser-wasm/bars.wasm", import.meta.url);
const module = new WebAssembly.Module(await readFile(file)), LINKS = 2000;

/**
 * Draws bar charts as SVG.
 * @param {string} query The link's part after the "?".
 * @returns {string} The picture.
 */
function svg(query) {
  const bars = [];
  for (const part of query.split("&")) {
    const equals = part.indexOf("=");
    if (equals < 0 || bars.length === 16) continue;
    const value = /^[0-9.]*/.exec(part.slice(equals + 1))[0], [whole, rest = ""] = value.split(".");
    bars.push([decodeURIComponent(part.slice(0, equals).replaceAll("+", " ")), value, Number((whole || "0") + rest.slice(0, 3).padEnd(3, "0"))]);
  }
  const most = Math.max(1, ...bars.map(([, , n]) => n));
  let y = 9, text = `<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 720 ${bars.length * 34 + 10}' font-family='sans-serif' font-size='15' fill='#5b6668'>`;
  for (const [name, value, n] of bars) {
    const width = Math.floor(n * 358 / most) + 1;
    text += `<text x='250' text-anchor='end' y='${y + 17}'>${name.replaceAll("&", "&amp;").replaceAll("<", "&lt;")}</text>`
      + `<rect x='262' height='24' rx='3' fill='#${y === 9 ? "3eea8c" : "06706d"}' y='${y}' width='${width}'/><text x='${width + 270}' y='${y + 17}'>${value}</text>`;
    y += 34;
  }
  return `${text}</svg>`;
}

/**
 * Starts the function, asks it once and forgets it.
 * @param {string} event The event, in JSON.
 * @returns {object} The reply.
 */
function ask(event) {
  const { memory, event_address, reply_address, chart } = new WebAssembly.Instance(module).exports, bytes = new TextEncoder().encode(event);
  new Uint8Array(memory.buffer, event_address(), bytes.length).set(bytes);
  return JSON.parse(new TextDecoder().decode(new Uint8Array(memory.buffer, reply_address(), chart(bytes.length))));
}

const letters = [..."abc XYZ<>&\"'\\/%+=?#;äéß漢🙂.,-_09"], any = (n) => Math.floor(Math.random() * n);
for (let i = 0; i < LINKS; i++) {
  const query = Array.from({ length: any(20) }, () => {
    const name = encodeURIComponent(Array.from({ length: any(12) }, () => letters[any(letters.length)]).join("")).replaceAll("%20", any(2) ? "+" : "%20");
    return any(9) ? `${name}=${any(3) ? any(5000) : `${any(500)}.${String(any(100000)).slice(0, 1 + any(5))}`}` : name;
  }).join("&");
  // As one JSON writer or another would send it: "&" may be coded, and a space may stand behind a colon.
  let event = JSON.stringify({ version: "2.0", rawPath: "/a=1&b", rawQueryString: query, other: "a=1&b=2" }, null, any(2) ? 1 : 0);
  if (any(2)) event = event.replaceAll("&", "\\u0026");
  const { statusCode, headers, body } = ask(event);
  if (statusCode !== 200 || headers["content-type"] !== "image/svg+xml" || body !== svg(query)) throw new Error(`${JSON.stringify(query)}\n${body}\nis not\n${svg(query)}`);
}
if (ask("{}").body !== svg("")) throw new Error("an event without a link has to give an empty chart");
console.log(`${LINKS} links, every picture is the C# one`);
