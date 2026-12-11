// Runs a std.dom logic built for the web on mini-dom.mjs, with a clock of its own, and prints what it did:
//   node dom-run.mjs <page.html> <logic.js> <steps.json>
// steps.json is a list of steps:
//   {"event": "click", "target": "#id", "init": {...}}   an event dispatched at the first element the selector finds
//                                                         (bubbling; "target": "window" or "document" for those)
//   {"message": ["channel", "payload"]}                   the host's message to the page
//   {"advance": 100}                                      the clock moved by that many milliseconds
//   {"dump": true}                                        the page's tree printed (mini-dom's serialize)
//   {"back": true}                                        the browser's Back: history.back(), popstate on window
//   {"until": "text"}                                     waits (5 s at most) for an output line holding that text, from
//                                                         this step on: the end of what a message started (a hot reload)
// The page's address is http://localhost/, or that page's file name with its query and fragment when address.txt sits
// beside page.html (`index.html?mode=a#view=noeuds`: the page opened with them).
// Output: one line per console call ("log: …", "error: …"), per send ("send: channel payload"), and the dumps.
// LilyFrame's differential test runs the same page, logic and steps on its native host and compares the outputs.
import { existsSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { pathToFileURL } from "node:url";
import { parseHTML, serialize, install, Event } from "./mini-dom.mjs";

const [pagePath, logicPath, stepsPath] = process.argv.slice(2);
const out = [];
const text = v => typeof v === "string" ? v : v && v.nodeName ? "<" + v.nodeName.toLowerCase() + ">" : String(v);
globalThis.console = { log: (...a) => out.push("log: " + a.map(text).join(" ")), error: (...a) => out.push("error: " + a.map(text).join(" ")), warn: (...a) => out.push("warn: " + a.map(text).join(" ")), info: () => {} };

let now = 0, next = 1;
const timers = new Map();
globalThis.setTimeout = (f, d) => { const h = next++; timers.set(h, { due: now + Math.max(0, d | 0), f, every: 0 }); return h; };
globalThis.setInterval = (f, d) => { const h = next++; const every = Math.max(1, d | 0); timers.set(h, { due: now + every, f, every }); return h; };
globalThis.clearTimeout = globalThis.clearInterval = h => timers.delete(h);
function advance(ms) {
    const end = now + ms;
    for (;;) {
        let first = null;
        for (const [h, t] of timers) if (t.due <= end && (first === null || t.due < timers.get(first).due)) first = h;
        if (first === null) break;
        const t = timers.get(first);
        now = t.due;
        if (t.every) t.due += t.every; else timers.delete(first);
        t.f();
    }
    now = end;
}

const doc = parseHTML(readFileSync(pagePath, "utf8"));
const addressPath = join(dirname(pagePath), "address.txt");
const win = install(doc, existsSync(addressPath) ? readFileSync(addressPath, "utf8").trim() : "");
globalThis.froglet = { send: (c, p) => out.push(`send: ${c} ${p}`) };
const logic = await import(pathToFileURL(logicPath).href);
try { logic.start?.(); } catch (e) { out.push("error: " + (e && e.message || e)); }
for (const step of JSON.parse(readFileSync(stepsPath, "utf8"))) {
    if (step.event) {
        const target = step.target === "window" ? win : step.target === "document" ? doc : doc.querySelector(step.target);
        if (!target) { out.push(`missing: ${step.target}`); continue; }
        target.dispatchEvent(new Event(step.event, { bubbles: true, ...(step.init ?? {}) }));
    } else if (step.message) {
        logic.__froglet?.message(step.message[0], step.message[1]);
    } else if (step.advance !== undefined) {
        advance(step.advance);
    } else if (step.until !== undefined) {
        const from = out.length, end = Date.now() + 5000;
        while (!out.slice(from).some(line => line.includes(step.until)) && Date.now() < end)
            await new Promise(resolve => setImmediate(resolve));
    } else if (step.back) {
        globalThis.history.back();
    } else if (step.dump) {
        out.push("dump:", ...serialize(doc.documentElement));
    }
}
process.stdout.write(out.join("\n") + "\n");
