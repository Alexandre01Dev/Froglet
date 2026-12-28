// Drives the page in headless Chrome: serves a folder, opens a page of it, runs a script in the page, takes a picture.
//
//   CHROME=<another Chromium> node tests/browser.mjs <folder> <page> [--script <file.js>] [--png <out.png>] [--width 1200] [--height 800] [--mobile] [--wait <expression>] [--limit 60] [--slow <times>]
//
// The script is the body of an async function run in the page; what it returns is printed as JSON. A file that has a .br
// beside it is sent with Brotli. Prints the bytes received of each file, the page's errors, then the answer.
import { createServer } from "node:http";
import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
const options = { width: "1200", height: "800", limit: "60" }, rest = [];
for (let i = 2; i < process.argv.length; i++) { const a = process.argv[i]; if (a === "--mobile" || a === "--quiet") options[a.slice(2)] = true; else if (a.startsWith("--")) options[a.slice(2)] = process.argv[++i]; else rest.push(a); }
const [folder, page] = rest;
const types = { ".html": "text/html; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".mjs": "text/javascript; charset=utf-8", ".json": "application/json", ".css": "text/css", ".svg": "image/svg+xml", ".wasm": "application/wasm", ".bin": "application/octet-stream" };
const server = createServer((q, r) => {
  const file = path.join(folder, decodeURIComponent(new URL(q.url, "http://x").pathname));
  if (!path.resolve(file).startsWith(path.resolve(folder)) || !existsSync(file)) { r.writeHead(404); r.end(); return; }
  const br = existsSync(file + ".br");
  r.writeHead(200, { "content-type": types[path.extname(file)] ?? "application/octet-stream", "cache-control": "no-store", ...(br ? { "content-encoding": "br" } : {}) });
  r.end(readFileSync(br ? file + ".br" : file));
});
await new Promise((ok) => server.listen(0, "127.0.0.1", ok));
const base = `http://127.0.0.1:${server.address().port}/`;
const profile = mkdtempSync(path.join(tmpdir(), "chrome-"));
const chrome = spawn(process.env.CHROME ?? "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", ["--headless=new", "--remote-debugging-port=0", "--user-data-dir=" + profile, "--no-first-run", "--disable-extensions", "--hide-scrollbars", "about:blank"], { stdio: ["ignore", "ignore", "pipe"] });
let code = 0;
const end = () => { chrome.kill(); server.close(); setTimeout(() => { try { rmSync(profile, { recursive: true, force: true }); } catch {} process.exit(code); }, 400); };
const stop = setTimeout(() => { console.log("stopped after " + options.limit + " s"); code = 2; end(); }, options.limit * 1000);
try {
  const address = await new Promise((ok, no) => { let b = ""; chrome.stderr.on("data", (d) => { b += d; const m = /listening on (ws:\S+)/.exec(b); if (m) ok(m[1]); }); chrome.on("exit", () => no(new Error("Chrome ended"))); });
  const socket = new WebSocket(address);
  await new Promise((ok) => (socket.onopen = ok));
  let id = 0;
  const waiting = new Map(), urls = new Map(), received = [], errors = [];
  socket.onmessage = ({ data }) => {
    const m = JSON.parse(data);
    if (m.id) { const [ok, no] = waiting.get(m.id); waiting.delete(m.id); m.error ? no(new Error(m.error.message)) : ok(m.result); }
    else if (m.method === "Network.responseReceived") urls.set(m.params.requestId, m.params.response.url);
    else if (m.method === "Network.loadingFinished") received.push([urls.get(m.params.requestId)?.replace(base, ""), m.params.encodedDataLength]);
    else if (m.method === "Runtime.exceptionThrown") errors.push(m.params.exceptionDetails.exception?.description ?? m.params.exceptionDetails.text);
    else if (m.method === "Runtime.consoleAPICalled" && m.params.type === "error") errors.push(m.params.args.map((a) => a.value ?? a.description).join(" "));
    else if (m.method === "Target.attachedToTarget") { const s = m.params.sessionId; for (const c of ["Network.enable", "Runtime.enable"]) socket.send(JSON.stringify({ id: ++id, method: c, sessionId: s })), waiting.set(id, [() => {}, () => {}]); if (options.slow) { socket.send(JSON.stringify({ id: ++id, method: "Emulation.setCPUThrottlingRate", params: { rate: Number(options.slow) }, sessionId: s })); waiting.set(id, [() => {}, () => {}]); } socket.send(JSON.stringify({ id: ++id, method: "Runtime.runIfWaitingForDebugger", sessionId: s })); waiting.set(id, [() => {}, () => {}]); }
  };
  const send = (method, params = {}, sessionId) => new Promise((ok, no) => { waiting.set(++id, [ok, no]); socket.send(JSON.stringify({ id, method, params, sessionId })); });
  const { targetId } = await send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await send("Target.attachToTarget", { targetId, flatten: true });
  const c = (m, p) => send(m, p, sessionId);
  await c("Target.setAutoAttach", { autoAttach: true, waitForDebuggerOnStart: true, flatten: true });
  for (const m of ["Runtime.enable", "Page.enable", "Network.enable"]) await c(m);
  await c("Emulation.setDeviceMetricsOverride", { width: Number(options.width), height: Number(options.height), deviceScaleFactor: options.mobile ? 2 : 1, mobile: !!options.mobile });
  if (options.slow) await c("Emulation.setCPUThrottlingRate", { rate: Number(options.slow) });
  await c("Page.navigate", { url: base + page });
  const run = async (body) => { const r = await c("Runtime.evaluate", { expression: `(async()=>{${body}\n})()`, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text); return r.result.value; };
  await new Promise((ok) => setTimeout(ok, 300));
  if (options.wait) await run(`while(!(${options.wait}))await new Promise(r=>setTimeout(r,50))`);
  const answer = options.script ? await run(readFileSync(options.script, "utf8")) : undefined;
  if (options.png) { const { data } = await c("Page.captureScreenshot", { format: "png" }); writeFileSync(options.png, Buffer.from(data, "base64")); }
  if (!options.quiet) { for (const [u, n] of received) if (u && !u.startsWith("data:")) console.log(String(n).padStart(9), "bytes ", u); }
  for (const e of errors) { console.log("ERROR", String(e).slice(0, 600)); code = 1; }
  if (answer !== undefined) console.log(typeof answer === "string" ? answer : JSON.stringify(answer, null, 1));
} catch (e) { console.log("FAILED", e.message); code = 1; }
clearTimeout(stop);
end();
