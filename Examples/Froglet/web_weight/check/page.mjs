// page.mjs <built folder> [<page or module>] [<steps.json>]: runs a page written by `frog build --target web` without a
// browser, and prints what it did. The page is read into the small DOM of Tests/Froglet.Js.Tests/Web/dom/mini-dom.mjs; time is
// the runner's own, so a program that sleeps takes none, and two runs print the same.
//
// Output: what the program prints, as it is; "! " before what goes to console.error and "~ " before console.warn; "send: " for a
// message to the host; "[stopped]" when the page's module ended with an error; then what the steps print.
//
// The steps are those of Tests/Froglet.Js.Tests/Web/dom/dom-run.mjs (event, advance, dump, back), and
// those of the checks.json of ../counter and ../filter, of which only what is read is printed, not compared here
//   {"click": "#id"}  {"input": "#id", "text": "typed"}     an event; a field's value, then an input event
//   {"text": "#id"}  {"count": "li"}  {"style": "#id", "property": "opacity"}  {"visible": "#id"}     what an element holds
// and
//   {"each": "button", "with": "click", "init": {…}}        an event to every element that matches, one after the other
//   {"call": "name", "with": [...]}        a function of the module, by its name (a build with --keep-all)
// A step {"message": …} is said to be left out: a page of this frog has no way in for a message of its host.
import { existsSync, readFileSync, readdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";
import { CSSStyleDeclaration, Event, install, parseHTML } from "../../../../Tests/Froglet.Js.Tests/Web/dom/mini-dom.mjs";
import { reader } from "./dump.mjs";

const [folder, given, stepsPath] = process.argv.slice(2), out = [];
const page = given?.endsWith(".html") ? given : given ? null : ["index.html", ...readdirSync(folder).filter((f) => f.endsWith(".html"))].find((f) => existsSync(path.join(folder, f)));
const text = (v) => typeof v === "string" ? v : v?.nodeName ? `<${v.nodeName.toLowerCase()}>` : v instanceof Error ? v.message : String(v);
const say = (mark) => (...a) => { out.push(...a.map(text).join(" ").split("\n").map((line) => mark + line)); };
const finish = () => { process.stdout.write(out.join("\n") + "\n"); };

// With PAGE_COVERAGE=<file>, what the page ran of its machine is written there (coverage.mjs reads it).
const watched = process.env.PAGE_COVERAGE && new (await import("node:inspector")).Session();
if (watched) { watched.connect(); watched.post("Profiler.enable"); watched.post("Profiler.startPreciseCoverage", { callCount: true, detailed: true }); }
const seen = () => watched?.post("Profiler.takePreciseCoverage", (_, { result }) => {
    writeFileSync(process.env.PAGE_COVERAGE, JSON.stringify(result.filter((r) => /\/froglet-vm\.js$/.test(r.url)).flatMap((r) => r.functions)));
});

// ---- Time: timers fire in the order they are due, when nothing else is left to do.
let now = 0, last = 0;
const timers = new Map();
const later = (every) => (f, ms) => { timers.set(++last, { due: now + Math.max(every ? 1 : 0, ms | 0), f, every: every ? Math.max(1, ms | 0) : 0 }); return last; };
const real = { setImmediate: globalThis.setImmediate };
Object.assign(globalThis, { setTimeout: later(false), setInterval: later(true), clearTimeout: (id) => { timers.delete(id); }, clearInterval: (id) => { timers.delete(id); } });
performance.now = () => now;
Date.now = () => 1.7e12 + now;
// What a browser does with an error a timer or a handler ends with: it reports it, and the page goes on.
const reported = (f) => { try { f(); } catch { out.push("[a task stopped]"); } };
const settle = async () => { for (let i = 0; i < 3; i++) await new Promise((done) => real.setImmediate(done)); };
async function advance(ms) {
    const end = now + ms;
    for (;;) {
        await settle();
        let first = null;
        for (const [id, t] of timers) if (t.due <= end && (first === null || t.due < timers.get(first).due)) first = id;
        if (first === null) break;
        const t = timers.get(first);
        now = Math.max(now, t.due);
        if (t.every) t.due += t.every; else timers.delete(first);
        reported(t.f);
    }
    now = Math.max(now, end);
    await settle();
}
const pending = () => [...timers.values()].filter((t) => !t.every);

// ---- The page
CSSStyleDeclaration.prototype.getPropertyPriority ??= () => "";
const doc = parseHTML(page ? readFileSync(path.join(folder, page), "utf8") : "<!doctype html><html><head></head><body></body></html>");
const address = path.join(folder, "address.txt");
const win = install(doc, existsSync(address) ? readFileSync(address, "utf8").trim() : "");
win.matchMedia = globalThis.matchMedia = () => ({ matches: false, addEventListener() {} });
globalThis.froglet = { send: (channel, payload) => { out.push(`send: ${channel} ${payload}`); } };
globalThis.console = { ...console, log: say(""), info: say(""), error: say("! "), warn: say("~ ") };
process.on("uncaughtException", () => { out.push("[a task stopped]"); });

// ---- What only a browser has: a drawing context that says what it is asked, frames, observers that answer once, addresses
// with something behind them. Enough to see what the page's machine hands over, and in what form.
const shown = (v) => ArrayBuffer.isView(v) ? `${v.constructor.name}[${[...v].map((x) => Math.round(x * 1000) / 1000)}]` : Array.isArray(v) ? `[${v.map(shown)}]` : v?.made ? v.made : v?.nodeName ? text(v) : typeof v === "object" && v ? JSON.stringify(v) : typeof v === "bigint" ? `${v}n` : String(v);
const contexts = new Map();
const drawing = (element, kind, options) => {
    if (contexts.has(element)) return contexts.get(element);
    out.push(`context ${kind} ${shown(options)}`);
    let made = 0;
    const answers = { drawingBufferWidth: 300, drawingBufferHeight: 150, canvas: element };
    const context = new Proxy({}, {
        get: (_, name) => name in answers ? answers[name] : typeof name === "symbol" ? undefined : (...a) => {
            out.push(`gl.${name}(${a.map(shown).join(", ")})`);
            return /^create|Location$|^fenceSync/.test(name) ? { made: `<${name} ${++made}>` } : /Parameter$|^is/.test(name) ? true : /InfoLog$/.test(name) ? "" : name === "getAttribLocation" ? 0 : name === "getError" ? 0 : undefined;
        },
        set: (_, name, value) => { out.push(`context.${name} = ${shown(value)}`); return true; },
    });
    contexts.set(element, context);
    return context;
};
doc.createElement("div").constructor.prototype.getContext = function (kind, options) { return drawing(this, kind, options); };
const once = (answer) => class { constructor(f) { this.f = f; } observe(e) { queueMicrotask(() => this.f([{ ...answer, target: e }])); } };
Object.assign(globalThis, {
    requestAnimationFrame: (f) => setTimeout(() => f(now), 16), cancelAnimationFrame: (id) => clearTimeout(id),
    IntersectionObserver: once({ isIntersecting: true }), ResizeObserver: once({ contentBoxSize: [{ inlineSize: 30.5, blockSize: 20 }] }), MutationObserver: once({}),
    fetch: async (address) => {
        const parts = [Uint8Array.of(1, 2, 3), Uint8Array.of(250, 251)];
        return { ok: address !== "/none", body: { getReader: () => ({ read: async () => (parts.length ? { done: false, value: parts.shift() } : { done: true }), cancel: async () => {} }) } };
    },
    createImageBitmap: async (blob) => { if (blob.type !== "image/png") throw new Error("no picture"); return { width: blob.size, height: 1, made: `<picture of ${blob.size} bytes>` }; },
});

const html = page ? readFileSync(path.join(folder, page), "utf8") : "";
const script = page ? /<script type="module" src="([^"]+)"/.exec(html)?.[1] : given ?? readdirSync(folder).find((f) => f.endsWith(".js") && !f.startsWith("froglet-"));
const sheets = [...html.matchAll(/<link\b[^>]*\bhref="([^"]+\.css)"/g)].map((m) => readFileSync(path.join(folder, m[1]), "utf8")).join("\n") + [...html.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/g)].map((m) => m[1]).join("\n");
const dump = reader(doc, sheets, readFileSync(path.join(folder, script), "utf8"));
let module = null;
try { module = await import(pathToFileURL(path.resolve(folder, script)).href); } catch (error) { out.push(error?.code || out.some((l) => l.startsWith("! froglet: ")) ? "[stopped]" : `[broken] ${error?.stack ?? error}`); }
for (let turn = 0; turn < 10000 && (await settle(), pending().length); turn++) await advance(Math.max(0, Math.min(...pending().map((t) => t.due)) - now));

const find = (where) => {
    if (where === "window" || where === "document") return where === "window" ? win : doc;
    const [, all, nth] = /^(.*?)(?::nth-child\((\d+)\))?$/.exec(where); // the one thing asked of a selector that the small DOM lacks
    return nth ? doc.querySelectorAll(all).find((e) => [...e.parentNode.children].indexOf(e) === nth - 1) ?? null : doc.querySelector(all);
};
const take = async (step) => {
    const where = step.event ? step.target : step.click ?? step.input ?? step.text ?? step.style ?? step.visible, target = where ? find(where) : null;
    if (where && !target) { out.push(`${where}: none`); return; }
    if (step.event) reported(() => target.dispatchEvent(new Event(step.event, { bubbles: true, ...(step.init ?? {}) })));
    else if (step.each) for (let k = 0; k < 1000; k++) { // the same event to every element that is there when its turn comes
        const element = doc.querySelectorAll(step.each)[k];
        if (!element) break;
        reported(() => element.dispatchEvent(new Event(step.with ?? "click", { bubbles: true, ...(step.init ?? {}) })));
        await advance(0);
    }
    else if (step.click) reported(() => target.dispatchEvent(new Event("click", { bubbles: true })));
    else if (step.input) { target.value = step.text; reported(() => target.dispatchEvent(new Event("input", { bubbles: true }))); }
    else if (step.text) out.push(`${where}: ${target.textContent}`);
    else if (step.count) out.push(`${step.count}: ${doc.querySelectorAll(step.count).length}`);
    else if (step.style) out.push(`${where}: ${step.property} ${target.style.getPropertyValue(step.property)}`);
    else if (step.visible) out.push(`${where}: ${target.hidden || target.style.getPropertyValue("display") === "none" ? "hidden" : "shown"}`);
    else if (step.message) out.push("(a message of the host: left out)");
    else if (step.advance !== undefined) await advance(step.advance);
    else if (step.back) globalThis.history.back();
    else if (step.dump) out.push("dump:", ...dump());
    else if (step.call) { try { out.push(`${step.call}: ${text(module.call(step.call, ...(step.with ?? [])))}`); } catch (error) { out.push(`${step.call}: ${error?.code ?? error}`); } }
    await advance(0); // what the step changed is shown by a timer of 0 ms
};
try { for (const step of stepsPath ? JSON.parse(readFileSync(stepsPath, "utf8")) : []) await take(step); } catch (error) { out.push(`[broken] ${error?.stack ?? error}`); }
seen();
finish();
process.exit(0);
