// headers.js - the headers that threads need, on a server that cannot send them.
//
// A page gets shared memory only when two headers came with it, and GitHub Pages has no setting for them. A service
// worker stands between a page and the server. This one passes everything on, and adds the headers on the way back:
//   - Cross-Origin-Opener-Policy and Cross-Origin-Embedder-Policy, for a page of its own, in every browser;
//   - Document-Isolation-Policy, which does the same for a frame inside an ordinary page, in Chrome and Edge since 137.
// It works for the pages in its own folder and for no others, so the rest of the site stays as it is.

addEventListener("install", () => skipWaiting());
addEventListener("fetch", (event) => {
  event.respondWith((async () => {
    const answer = await fetch(event.request);
    if (answer.type === "opaque" || answer.status === 304) return answer;
    const headers = new Headers(answer.headers);
    headers.set("Cross-Origin-Opener-Policy", "same-origin");
    headers.set("Cross-Origin-Embedder-Policy", "require-corp");
    headers.set("Document-Isolation-Policy", "isolate-and-require-corp");
    return new Response(answer.body, { status: answer.status, statusText: answer.statusText, headers });
  })());
});
