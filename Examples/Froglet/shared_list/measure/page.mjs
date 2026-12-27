// Measures the page of the shared list in a browser, whatever it is written in. The server runs already, with a few items.
//
//   node measure/page.mjs <address>          node measure/page.mjs http://localhost:8830/
//
// It counts on this in the page: each item is an element [data-part=item] with its checkbox inside.
// Five passes. The page opens with an empty cache each time; then two people have it, and the first one checks and
// unchecks an item twenty times, at moments that do not follow the page's own rhythm.
import { gzipSync } from "node:zlib";
import os from "node:os";
import { openBrowser } from "./browser.mjs";

const address = process.argv[2];
if (!address) { console.error("usage: node page.mjs <address>"); process.exit(2); }
const passes = Number(process.env.PASSES ?? 5), clicks = Number(process.env.CLICKS ?? 20);
const wait = (ms) => new Promise((done) => setTimeout(done, ms));

// When the first item is in the page and the frame that shows it has been drawn.
const watchFirst = `new MutationObserver((_, o) => { if (document.querySelector("[data-part=item]")) { o.disconnect(); requestAnimationFrame(() => setTimeout(() => { globalThis.shownAt = performance.now(); })); } }).observe(document, { childList: true, subtree: true });`;
const until = async (page, expression) => { for (let i = 0; i < 1000; i++) { const v = await page.run(expression); if (v != null && v !== false) return v; await wait(10); } throw new Error("never: " + expression); };
const box = `document.querySelector("[data-part=item] input[type=checkbox]")`;

const found = {};
const note = (name, value) => (found[name] ??= []).push(value);
const browser = await openBrowser();
try {
    let files = null;
    for (let pass = 0; pass < passes; pass++) {
        note("load of the Mac", os.loadavg()[0]);
        const first = await browser.page(watchFirst);
        await first.go(address);
        note("the list is shown, ms", await until(first, "globalThis.shownAt"));
        await wait(300);
        files ??= [...first.requests.values()].filter((r) => !r.url.endsWith("/favicon.ico") && !["XHR", "Fetch", "EventSource"].includes(r.type));
        const second = await browser.page(watchFirst);
        await second.go(address);
        await until(second, "globalThis.shownAt");
        const times = [];
        for (let i = 0; i < clicks; i++) {
            await wait(300 + Math.random() * 400);
            // Both pages are on one machine: they read the same clock.
            const seen = second.run(`new Promise((done) => { const was = ${box}.checked; const look = () => { if (${box}.checked !== was) done(performance.timeOrigin + performance.now()); else requestAnimationFrame(look); }; look(); })`);
            await wait(50);
            const clicked = await first.run(`(() => { const at = performance.timeOrigin + performance.now(); ${box}.click(); return at; })()`);
            times.push((await seen) - clicked);
        }
        times.sort((a, b) => a - b);
        note("a click, until the other person sees it: median, ms", times[Math.floor(times.length / 2)]);
        note("a click, until the other person sees it: 95th percentile, ms", times[Math.floor(times.length * 0.95)]);
        await first.close();
        await second.close();
    }
    let raw = 0, packed = 0, sent = 0;
    for (const file of files) {
        const bytes = Buffer.from(await (await fetch(file.url, { headers: { "Accept-Encoding": "identity" } })).arrayBuffer()), small = gzipSync(bytes, { level: 9 }).length;
        console.log(`${file.url}: ${bytes.length} bytes, ${small} with gzip -9, ${file.sent} sent with its headers`);
        raw += bytes.length; packed += small; sent += file.sent;
    }
    console.log(`all of the page: ${raw} bytes, ${packed} with gzip -9 (each file alone), ${sent} sent`);
} finally { await browser.close(); }
for (const name in found) {
    const sorted = found[name].sort((a, b) => a - b), shown = (n) => n.toFixed(n >= 100 ? 0 : 1);
    console.log(`${name}: ${shown(sorted[Math.floor(sorted.length / 2)])} (${shown(sorted[0])} to ${shown(sorted.at(-1))})`);
}
