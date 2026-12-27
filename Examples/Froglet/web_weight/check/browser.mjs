// browser.mjs <browser> <built folder>...: opens a built counter (pages/clock/app.fletx, or a page with the same ids) in a real browser
// without a window, does what a person does, and says what the page shows. No package: the browser is driven over its own
// protocol, on a profile of its own that is thrown away; the pages are served from this computer and nothing else is reached.
//
// For each folder: the count is 0 and "reset" is disabled; five clicks, 5 and "reset" is not; the clock moves; "reset" brings 0
// back and disables itself; the console says what it must and no error. Exit 1 when one of these is not so.
import { spawn } from "node:child_process";
import { createReadStream, existsSync, mkdtempSync, readdirSync, rmSync, statSync } from "node:fs";
import { createServer } from "node:http";
import os from "node:os";
import path from "node:path";

const [browser, ...folders] = process.argv.slice(2);
if (!folders.length) { console.error("usage: node browser.mjs <browser> <built folder>..."); process.exit(2); }
const TYPES = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css" }, sleep = (ms) => new Promise((done) => setTimeout(done, ms));
let folder = "", bytes = 0;
const asked = [];
const server = createServer((request, response) => {
    const name = path.basename(new URL(request.url, "http://x").pathname), file = path.join(folder, name);
    if (!existsSync(file) || !statSync(file).isFile()) { response.writeHead(name === "favicon.ico" ? 204 : 404).end(); if (name !== "favicon.ico") asked.push(`${name}: not there`); return; }
    asked.push(name); bytes += statSync(file).size;
    response.writeHead(200, { "content-type": TYPES[path.extname(file)] ?? "application/octet-stream", "cache-control": "no-store" }); createReadStream(file).pipe(response);
});
await new Promise((done) => server.listen(0, "127.0.0.1", done));
const at = `http://127.0.0.1:${server.address().port}`, profile = mkdtempSync(path.join(os.tmpdir(), "froglet-browser-"));
const child = spawn(browser, ["--headless=new", "--remote-debugging-port=0", `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-background-networking", "--disable-sync", "about:blank"], { stdio: ["ignore", "ignore", "pipe"] });
let bad = 0;
try {
    const address = await new Promise((done, fail) => { let text = ""; child.stderr.setEncoding("utf8").on("data", (t) => { text += t; const m = /DevTools listening on (ws:\S+)/.exec(text); if (m) done(m[1]); }); child.on("exit", () => fail(new Error("the browser ended: " + text.slice(0, 300)))); setTimeout(() => fail(new Error("the browser did not answer")), 20000); });
    const socket = new WebSocket(address), waiting = new Map(), heard = []; let last = 0;
    await new Promise((done, fail) => { socket.onopen = done; socket.onerror = fail; });
    socket.onmessage = ({ data }) => { const m = JSON.parse(data); if (m.id) { const w = waiting.get(m.id); waiting.delete(m.id); if (m.error) w.fail(new Error(m.error.message)); else w.done(m.result); } else heard.push(m); };
    const send = (method, params = {}, sessionId) => new Promise((done, fail) => { waiting.set(++last, { done, fail }); socket.send(JSON.stringify({ id: last, method, params, sessionId })); });
    for (const given of folders) {
        folder = path.resolve(given); asked.length = heard.length = 0; bytes = 0;
        const page = readdirSync(folder).find((f) => f.endsWith(".html")), { targetId } = await send("Target.createTarget", { url: "about:blank" }), { sessionId } = await send("Target.attachToTarget", { targetId, flatten: true });
        const tell = (method, params) => send(method, params, sessionId), look = async (js) => (await tell("Runtime.evaluate", { expression: js, returnByValue: true, awaitPromise: true })).result.value;
        for (const d of ["Runtime", "Page", "Log"]) await tell(`${d}.enable`);
        const text = (id) => look(`document.querySelector("${id}").textContent`), off = () => look('document.querySelector("#reset").disabled');
        // A true press and release of the mouse at the middle of the element, as a hand does it.
        const click = async (id) => { const { x, y } = await look(`(()=>{const r=document.querySelector("${id}").getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2}})()`); for (const type of ["mousePressed", "mouseReleased"]) await tell("Input.dispatchMouseEvent", { type, x, y, button: "left", clickCount: 1 }); await sleep(30); };
        const seen = [], must = (what, is, wanted) => { const ok = is === wanted; if (!ok) bad++; seen.push(`${ok ? "ok  " : "FAIL"} ${what}: ${JSON.stringify(is)}${ok ? "" : `, not ${JSON.stringify(wanted)}`}`); };
        await tell("Page.navigate", { url: `${at}/${page}` });
        for (let k = 0; k < 100 && !(await look('!!document.querySelector("#count")')); k++) await sleep(50);
        const began = performance.now();
        must("at the start", await text("#count"), "Count: 0"); must("reset is disabled", await off(), true); must("the clock", await text("#clock"), "0 s");
        await click("#increment"); must("one click", await text("#count"), "Count: 1"); must("reset is not disabled", await off(), false);
        for (let k = 0; k < 4; k++) await click("#increment"); must("five clicks", await text("#count"), "Count: 5");
        await sleep(Math.max(0, 2500 - (performance.now() - began))); must("the clock after 2.5 seconds", await text("#clock"), "2 s");
        await click("#reset"); must("reset", await text("#count"), "Count: 0"); must("reset is disabled again", await off(), true);
        await click("#reset"); must("a click on what is disabled", await text("#count"), "Count: 0"); await click("#increment"); must("one more", await text("#count"), "Count: 1");
        must("the page's marks", await look("document.documentElement.outerHTML.slice(0,80).match(/data-[a-z-]+=\"[a-z]+\"/g).join(' ')"), 'data-platform="web" data-form-factor="desktop"');
        must("call(\"App\")", await look(`import("${at}/${/<script type="module" src="([^"]+)"/.exec(await look("document.documentElement.outerHTML"))[1]}").then(m=>[m.call("App").tagName,typeof m.call("nowhere")].join())`), "MAIN,undefined");
        const said = heard.filter((m) => m.sessionId === sessionId), lines = said.filter((m) => m.method === "Runtime.consoleAPICalled").map((m) => m.params.args.map((a) => a.value).join(" "));
        must("the console", lines.join(" | "), "ready counter | milestone 5 | reset | ready counter");
        must("errors", said.filter((m) => m.method === "Runtime.exceptionThrown" || (m.method === "Log.entryAdded" && m.params.entry.level === "error")).length, 0);
        console.log(`${given}: ${asked.join(" ")}, ${bytes} bytes as written\n  ${seen.join("\n  ")}`);
        await send("Target.closeTarget", { targetId });
    }
    console.log((await send("Browser.getVersion")).product);
    socket.close();
} finally { child.kill(); server.close(); await sleep(300); rmSync(profile, { recursive: true, force: true }); }
console.log(bad ? `${bad} wrong` : "the pages do what they must");
process.exit(bad ? 1 : 0);
