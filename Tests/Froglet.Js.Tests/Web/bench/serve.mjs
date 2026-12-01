// The bench's static server: no caching (each load fetches its files), and cross-origin isolation (COOP/COEP) so that
// performance.measureUserAgentSpecificMemory() is available to the harness.
import http from "node:http"; import fs from "node:fs"; import path from "node:path";
const root = path.resolve(process.argv[2]); const port = +process.argv[3] || 8766;
const types = {".html":"text/html; charset=utf-8",".js":"text/javascript; charset=utf-8",".json":"application/json"};
http.createServer((q, r) => {
  let p = path.join(root, decodeURIComponent(new URL(q.url, "http://x").pathname));
  if (!p.startsWith(root)) { r.writeHead(403); return r.end(); }
  if (q.method === "POST") { let b = ""; q.on("data", c => b += c); q.on("end", () => { fs.writeFileSync(path.join(root, "..", "results.json"), b); r.writeHead(204); r.end(); }); return; }
  fs.readFile(p, (e, d) => {
    if (e) { r.writeHead(404); return r.end("404"); }
    r.writeHead(200, { "content-type": types[path.extname(p)] || "application/octet-stream", "cache-control": "no-store",
      "cross-origin-opener-policy": "same-origin", "cross-origin-embedder-policy": "require-corp", "cross-origin-resource-policy": "same-origin" });
    r.end(d);
  });
}).listen(port, "127.0.0.1", () => console.log("serving " + root + " on " + port));
