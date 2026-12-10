// The page runtime (froglet-page.js) under Node with a small DOM of its own: events, effects, timers, channels and the
// checks it shares with LilyFrame's native host (lilyframe-host/src/froglet.rs). Run by PageRuntimeTests:
//   node page-shim-test.mjs <froglet-page.js> <counter logic.js>
// Prints one "ok <name>" line per case and exits 1 at the first failure.
import { pathToFileURL } from "node:url";

const [pagePath, counterPath] = process.argv.slice(2);
const pageUrl = pathToFileURL(pagePath).href;
const counterUrl = pathToFileURL(counterPath).href;

class El {
    constructor(tag, attributes = {}, children = []) {
        this.tag = tag;
        this.a = { ...attributes };
        this.children = [];
        this.parentNode = this.parentElement = null;
        this.text = "";
        for (const child of children) this.append(child);
    }
    append(child) {
        child.parentNode = child.parentElement = this;
        this.children.push(child);
        return child;
    }
    getAttribute(name) { return Object.hasOwn(this.a, name) ? this.a[name] : null; }
    setAttribute(name, value) { this.a[name] = String(value); }
    removeAttribute(name) { delete this.a[name]; }
    getAttributeNames() { return Object.keys(this.a); }
    get id() { return this.a.id ?? ""; }
    get textContent() { return this.text + this.children.map(child => child.textContent).join(""); }
    set textContent(text) { this.children = []; this.text = text; }
    contains(node) { for (; node; node = node.parentNode) if (node === this) return true; return false; }
    *walk() { yield this; for (const child of this.children) yield* child.walk(); }
}

const logs = [];
const consoleOf = level => (...args) => logs.push(level + ": " + args.join(" "));
globalThis.console = { log: consoleOf("log"), warn: consoleOf("warn"), error: consoleOf("error"), info: consoleOf("info") };
globalThis.matchMedia = query => ({ matches: false, media: query });

// A clock the test moves: setTimeout and performance.now on it.
let now = 0, nextHandle = 1;
const pending = new Map();
globalThis.performance = { now: () => now };
globalThis.setTimeout = (callback, delay) => { const h = nextHandle++; pending.set(h, [now + Math.max(0, delay || 0), callback]); return h; };
globalThis.clearTimeout = h => pending.delete(h);
function advance(ms) {
    const end = now + ms;
    for (;;) {
        let first = null;
        for (const [h, [due]] of pending) if (due <= end && (first === null || due < pending.get(first)[0])) first = h;
        if (first === null) break;
        const [due, callback] = pending.get(first);
        pending.delete(first);
        now = due;
        callback();
    }
    now = end;
}

let page = 0;
let document;
/** A fresh document with this body and a script naming `logic`; the runtime imported anew for it. */
async function open(body, logic, scriptAttributes = {}) {
    logs.length = 0;
    pending.clear();
    now = 0;
    const listeners = {};
    const script = new El("script", { type: "module", "data-froglet": logic, ...scriptAttributes });
    script.src = pageUrl;
    const root = new El("html", {}, [new El("body", {}, [...body, script])]);
    document = globalThis.document = {
        documentElement: root,
        querySelector: selector => selector === "script[data-froglet]" ? script : null,
        querySelectorAll: () => [...root.walk()],
        getElementById: id => { for (const e of root.walk()) if (e.a.id === id) return e; return null; },
        addEventListener: (type, listener) => (listeners[type] ??= []).push(listener)
    };
    document.fire = (type, target, init = {}) => { for (const l of listeners[type] ?? []) l({ type, target, button: 0, detail: 1, ...init }); };
    document.listens = type => Boolean(listeners[type]);
    await import(pageUrl + "?page=" + ++page);
    return root;
}

const byId = id => document.getElementById(id);
function check(name, condition, detail) {
    if (!condition) {
        console.log = (...a) => process.stdout.write(a.join(" ") + "\n");
        process.stdout.write(`FAIL ${name}${detail === undefined ? "" : ": " + JSON.stringify(detail)}\nlogs:\n${logs.join("\n")}\n`);
        process.exit(1);
    }
    process.stdout.write("ok " + name + "\n");
}
const click = (press, release = press) => { document.fire("pointerdown", press); document.fire("pointerup", release); };
/** A logic module whose start returns `effects`, and whose handle returns `after`. */
const logicOf = (effects, after = "") =>
    "data:text/javascript," + encodeURIComponent(`export const start=()=>${JSON.stringify(effects)};export const handle=(k,a,i)=>${JSON.stringify(after)}.replaceAll("$K",k).replaceAll("$A",a).replaceAll("$I",i);export const timer=i=>"log\\ttimer "+i+"\\n";export const message=(c,p)=>"log\\tmessage "+c+" "+p+"\\n";`);

// ───────────── the counter, as LilyFrame runs it ─────────────
const counterBody = () => [
    new El("div", { id: "count" }, []),
    new El("div", { class: "row" }, [
        new El("button", { id: "increment", "data-on-click": "increment" }, [new El("span", { id: "label" })]),
        new El("button", { id: "reset", "data-on-click": "reset" })
    ]),
    new El("span", { id: "status" }), new El("span", { id: "clock" })
];
let root = await open(counterBody(), counterUrl);
check("platform attribute", root.getAttribute("data-platform") === "web", root.getAttribute("data-platform"));
check("form factor attribute", root.getAttribute("data-form-factor") === "desktop", root.getAttribute("data-form-factor"));
check("start text", byId("count").textContent === "Count: 0", byId("count").textContent);
check("start attribute", byId("reset").getAttribute("disabled") === "");
check("start status", byId("status").textContent === "Froglet logic running");
check("start log and send", logs.includes("log: froglet: the counter page started") && logs.includes("log: froglet: message ready counter"), logs);
click(byId("increment"));
check("click", byId("count").textContent === "Count: 1" && byId("reset").getAttribute("disabled") === null, byId("count").textContent);
click(byId("label"), byId("increment"));
check("press on a child, release on its button", byId("count").textContent === "Count: 2");
click(byId("increment"), byId("reset"));
check("press and release on two buttons: their row has no handler", byId("count").textContent === "Count: 2");
document.fire("pointerdown", byId("increment"));
document.fire("pointerup", byId("increment"), { button: 2 });
check("another button than 0 is no click", byId("count").textContent === "Count: 2");
document.fire("click", byId("increment"), { detail: 1 });
check("a pointer's own click event is not counted twice", byId("count").textContent === "Count: 2");
document.fire("click", byId("increment"), { detail: 0 });
check("a click without a pointer (the keyboard) is a click", byId("count").textContent === "Count: 3");
click(byId("increment")); click(byId("increment"));
check("milestone send", logs.includes("log: froglet: message milestone 5"), logs);
advance(999);
check("timer not yet", byId("clock").textContent === "");
advance(1);
check("repeating timer", byId("clock").textContent === "1 s");
advance(2000);
check("repeating timer again", byId("clock").textContent === "3 s", byId("clock").textContent);
globalThis.froglet.message("reset", "from the host");
check("message", byId("count").textContent === "Count: 0" && logs.includes("log: froglet: message reset from the host"), logs);
click(byId("reset"));
check("reset handler", logs.includes("log: froglet: reset from reset"), logs);

// ───────────── the device's form, from media queries ─────────────
for (const [name, coarse, screen, expected] of [
    ["a phone", true, { width: 390, height: 844 }, "mobile"], ["a phone held sideways", true, { width: 844, height: 390 }, "mobile"],
    ["a tablet", true, { width: 820, height: 1180 }, "tablet"], ["a small tablet", true, { width: 600, height: 960 }, "tablet"],
    ["a mouse and a screen", false, { width: 1920, height: 1080 }, "desktop"], ["a mouse and a small screen", false, { width: 390, height: 844 }, "desktop"]]) {
    globalThis.matchMedia = query => ({ matches: query === "(hover: none) and (pointer: coarse)" && coarse, media: query });
    globalThis.screen = screen;
    const r = await open(counterBody(), counterUrl);
    check("form factor: " + name, r.getAttribute("data-form-factor") === expected && r.getAttribute("data-platform") === "web", r.getAttribute("data-form-factor"));
}
globalThis.matchMedia = query => ({ matches: false, media: query });

// ───────────── the checks the native host makes ─────────────
const element = () => [new El("a", { id: "x" }), new El("div", { id: "y" })];
async function refused(name, effects) {
    await open(element(), logicOf(effects + "text\ty\tapplied\n"));
    check("refused: " + name, byId("y").textContent === "" && logs.some(l => l.startsWith("error: froglet: the logic's effects were refused")), logs);
}
async function accepted(name, effects, test) {
    await open(element(), logicOf(effects + "text\ty\tapplied\n"));
    check("accepted: " + name, byId("y").textContent === "applied" && (!test || test()), logs);
}
await refused("an on* attribute", "attr\tx\tonclick\talert(1)\n");
await refused("an ON* attribute", "attr\tx\tOnMouseOver\tx\n");
await refused("removing an on* attribute", "rmattr\tx\tonclick\n");
await refused("srcdoc", "attr\tx\tSRCDOC\t<script>x</script>\n");
await refused("a javascript: href", "attr\tx\thref\tjavascript:alert(1)\n");
await refused("a javascript: href behind spaces, controls, tabs and capitals", "attr\tx\thref\t \\u0001 JaVa\\tScRi\\npT:alert(1)\n".replace("\\u0001", "\u0001"));
await refused("an xlink:href", "attr\tx\txlink:href\tjavascript:alert(1)\n");
await refused("a vbscript: formaction", "attr\tx\tformaction\tvbscript:x\n");
await refused("a data:text/html src", "attr\tx\tsrc\tdata:text/html,<script>x</script>\n");
await refused("a data:image/svg src", "attr\tx\tsrc\tdata:image/svg+xml,<svg onload=x>\n");
await refused("a data: address with U+FEFF before image/", "attr\tx\tsrc\tdata:﻿image/png;base64,AA\n");
await accepted("a data:image/png src", "attr\tx\tsrc\tdata:image/png;base64,AA\n", () => byId("x").getAttribute("src").startsWith("data:image/png"));
await accepted("a data: address with spaces before image/", "attr\tx\tsrc\tdata: image/png;base64,AA\n");
await accepted("an https href", "attr\tx\thref\thttps://example.org/\n", () => byId("x").getAttribute("href") === "https://example.org/");
await accepted("javascript: in a non-URL attribute", "attr\tx\ttitle\tjavascript:x\n");
await accepted("a scheme beyond the first 64 characters", "attr\tx\thref\t" + " ".repeat(0) + "a".repeat(64) + "javascript:x\n");
await refused("an attribute name starting with a digit", "attr\tx\t1a\tv\n");
await refused("an attribute name with a space", "attr\tx\ta b\tv\n");
await refused("an attribute name of 257 characters", "attr\tx\t" + "a".repeat(257) + "\tv\n");
await accepted("an attribute name of 256 characters", "attr\tx\t" + "a".repeat(256) + "\tv\n");
await refused("an unknown effect", "html\tx\t<b>x</b>\n");
await refused("an effect named constructor", "constructor\tx\n");
await refused("an effect named __proto__", "__proto__\tx\n");
await refused("an effect named toString", "toString\tx\n");
await refused("an effect named hasOwnProperty, with two fields", "hasOwnProperty\tx\ty\n");
check("the effects registry has no prototype", Object.getPrototypeOf(globalThis.froglet.effects) === null);
await refused("an unknown escape", "text\tx\ta\\qb\n");
await refused("a field ending in a lone backslash", "text\tx\tab\\\n");
await refused("too few fields", "text\tx\n");
await refused("too many fields", "log\ta\tb\n");
await refused("a repeat flag other than 0 or 1", "timer\t1\t10\t2\n");
await refused("a timer id that is no integer", "timer\tone\t10\t0\n");
await refused("an integer with a space", "timer\t 1\t10\t0\n");
await refused("an integer beyond 64 bits", "cancel\t9223372036854775808\n");
await accepted("an integer with a plus sign (as Rust's parse)", "cancel\t+5\n");
await accepted("the largest integer", "cancel\t-9223372036854775808\n");
await refused("1,025 timers", Array.from({ length: 1025 }, (_, i) => `timer\t${i}\t10\t0\n`).join(""));
await accepted("1,024 timers, one cancelled and set again", Array.from({ length: 1024 }, (_, i) => `timer\t${i}\t10\t0\n`).join("") + "cancel\t3\ntimer\t3\t10\t0\n");
await refused("10,001 effects", "log\tx\n".repeat(10000));
await accepted("10,000 effects", "log\tx\n".repeat(9999));
await refused("more than 1 MiB", "log\t" + "é".repeat(524288) + "\n");
await accepted("CRLF lines and empty lines", "log\ta\r\n\r\n\nlog\tb\r\n", () => logs.includes("log: a") && logs.includes("log: b"));
await accepted("escapes", "text\tx\ta\\tb\\nc\\\\d\n", () => byId("x").textContent === "a\tb\nc\\d");
await accepted("a missing element is a warning, the rest applied", "text\tnobody\tx\n", () => logs.includes("warn: froglet: no element with the id 'nobody'"));
await accepted("rmattr", "attr\tx\ttitle\tt\nrmattr\tx\ttitle\n", () => byId("x").getAttribute("title") === null);

// ───────────── timers: the 4 ms floor, clamps, cancels, replacement ─────────────
await open(element(), logicOf("timer\t7\t0\t1\ntimer\t8\t-5\t0\ntimer\t9\t99999999999\t0\n"));
advance(0);
check("a negative delay is 0", logs.filter(l => l === "log: timer 8").length === 1, logs);
advance(12);
check("a repeat of 0 ms runs every 4 ms", logs.filter(l => l === "log: timer 7").length === 4, logs.filter(l => l === "log: timer 7").length);
check("a delay is clamped to 2147483647 ms", [...pending.values()].some(([due]) => due === 2147483647));
await open(element(), logicOf("timer\t1\t10\t0\ntimer\t1\t20\t0\ntimer\t2\t10\t0\ncancel\t2\n"));
advance(15);
check("the same id replaces a timer; cancel removes one", !logs.includes("log: timer 1") && !logs.includes("log: timer 2"), logs);
advance(10);
check("the replacing timer runs", logs.filter(l => l === "log: timer 1").length === 1, logs);

// ───────────── handlers set by the logic, other event types, the target's id ─────────────
await open([new El("div", { id: "box" }, [new El("input", { id: "field" })])],
    logicOf("attr\tbox\tdata-on-keydown\tkey\n", "log\t$K $A $I\n"));
check("a handler attribute the logic sets is listened to", document.listens("keydown"));
document.fire("keydown", byId("field"));
check("the nearest element naming a handler gets the event, with its id", logs.includes("log: keydown key box"), logs);
await open([new El("div", { "data-on-input": "typed" }, [new El("input", { id: "field2" })])], logicOf("", "log\t$K $A [$I]\n"));
document.fire("input", byId("field2"));
check("an element without an id is the empty target", logs.includes("log: input typed []"), logs);

// ───────────── logic errors, channels, hooks ─────────────
await open(element(), "data:text/javascript," + encodeURIComponent(`export const start=()=>{const e=new Error("FLET2003: Integer arithmetic overflow.");e.code="FLET2003";throw e}`));
check("a logic error is on the console, the page goes on", logs.includes("error: froglet: FLET2003: Integer arithmetic overflow."), logs);
await open(element(), "data:text/javascript," + encodeURIComponent(`throw new Error("boom")`));
check("a failing top-level code", logs.some(l => l.startsWith("error: froglet: the logic's top-level code failed")), logs);
await open(element(), logicOf("send\tch\tpay\\nload\n"), { "data-channel": "none" });
check("data-channel none drops sends", !logs.some(l => l.includes("message ch")), logs);
globalThis.froglet = undefined;
const sent = [];
await open(element(), logicOf(""));
globalThis.froglet.channel = (c, p) => sent.push([c, p]);
globalThis.froglet.effects.hello = { n: 2, apply: fields => sent.push(["hello", fields[0]]) };
globalThis.froglet.message("go", "now");
check("a message reaches the logic", logs.includes("log: message go now"), logs);
await open(element(), "data:text/javascript," + encodeURIComponent(`export const start=()=>"";export const message=(c,p)=>"send\\t"+c+"\\t"+p+"\\nhello\\tworld\\n";`));
globalThis.froglet.channel = (c, p) => sent.push([c, p]);
globalThis.froglet.effects.hello = { n: 2, apply: fields => sent.push(["hello", fields[0]]) };
globalThis.froglet.message("echo", "back");
check("a page's channel and registered effect", JSON.stringify(sent) === JSON.stringify([["echo", "back"], ["hello", "world"]]), sent);
// ───────────── routes: one channel to the host by post, another to a server by fetch ─────────────
{
    const posts = [], fetches = [], windowListeners = [];
    globalThis.window = globalThis;
    globalThis.location = { origin: "http://127.0.0.1:4000", href: "http://127.0.0.1:4000/t/" };
    globalThis.parent = { postMessage: (message, origin) => posts.push([message, origin]) };
    globalThis.opener = null;
    globalThis.addEventListener = (type, listener) => type === "message" && windowListeners.push(listener);
    globalThis.fetch = (url, init) => {
        fetches.push([url, init.method, init.headers["content-type"], init.body]);
        return Promise.resolve({ text: () => Promise.resolve(JSON.stringify([["api", "pong"], ["api", "second"]])) });
    };
    globalThis.froglet = undefined;
    await open(element(), "data:text/javascript," + encodeURIComponent(
        `export const start=()=>"";export const message=(c,p)=>c=="go"?"send\\tpond\\tready\\nsend\\tAPI\\tping\\nsend\\tother\\tx\\n":"log\\tmessage "+c+" "+p+"\\n";`),
        { "data-origin": "vscode-webview://shell", "data-route-pond": "post", "data-route-api": "fetch:api/message" });
    check("routes: one window listener for the post route", windowListeners.length === 1, windowListeners.length);
    globalThis.froglet.message("go", "");
    check("routes: the routed channel goes by post to the given origin",
        JSON.stringify(posts) === JSON.stringify([[{ froglet: "send", channel: "pond", payload: "ready" }, "vscode-webview://shell"]]), posts);
    check("routes: a channel's route is found by its name in lower case",
        JSON.stringify(fetches) === JSON.stringify([["api/message", "POST", "application/json", JSON.stringify({ channel: "API", payload: "ping" })]]), fetches);
    check("routes: an unrouted channel keeps data-channel's transport (the console)", logs.includes("log: froglet: message other x"), logs);
    await new Promise(resolve => setImmediate(resolve));
    check("routes: what the fetch route answers reaches the logic, each message in order",
        logs.includes("log: message api pong") && logs.indexOf("log: message api pong") < logs.indexOf("log: message api second"), logs);
    for (const listener of windowListeners) listener({ origin: "https://evil.example", data: { froglet: "message", channel: "pond", payload: "spoof" } });
    check("routes: a post from another origin is not taken", !logs.some(l => l.includes("spoof")), logs);
    for (const listener of windowListeners) listener({ origin: "vscode-webview://shell", data: { froglet: "message", channel: "pond", payload: "hello" } });
    check("routes: a post from the host's origin reaches the logic", logs.includes("log: message pond hello"), logs);
    globalThis.froglet = undefined;
    await open(element(), "data:text/javascript," + encodeURIComponent(`export const start=()=>"send\\tpond\\tx\\nsend\\tapi\\ty\\n";`),
        { "data-route-pond": "none", "data-route-api": "none" });
    check("routes: two channels routed to one transport (none)", !logs.some(l => l.includes("message pond") || l.includes("message api")), logs);
}
// ───────────── frame:<id>: a host page's channel to the page of its iframe, and back (LilyFrame's FrogLight's too) ─────────────
{
    const posts = [], windowListeners = [];
    const view = { postMessage: (message, origin) => posts.push([message, origin]) };
    globalThis.addEventListener = (type, listener) => type === "message" && windowListeners.push(listener);
    globalThis.location = { origin: "http://127.0.0.1:4000", href: "http://127.0.0.1:4000/" };
    globalThis.froglet = undefined;
    const frame = new El("iframe", { id: "vue" });
    frame.contentWindow = view;
    await open([frame], "data:text/javascript," + encodeURIComponent(
        `export const start=()=>"send\\ttadpole\\tshow\\nsend\\tlost\\tx\\n";export const message=(c,p)=>"log\\tmessage "+c+" "+p+"\\n";`),
        { "data-route-tadpole": "frame:vue", "data-route-lost": "frame:gone" });
    check("frame: the routed channel goes to the iframe's window, of this page's origin",
        JSON.stringify(posts) === JSON.stringify([[{ froglet: "message", channel: "tadpole", payload: "show" }, "http://127.0.0.1:4000"]]), posts);
    check("frame: an id that names no iframe posts nothing", posts.length === 1 && !logs.some(l => l.includes("lost")), logs);
    const hear = (source, origin, payload) => {
        for (const listener of windowListeners) listener({ source, origin, data: { froglet: "send", channel: "pond", payload } });
    };
    hear({}, "http://127.0.0.1:4000", "spoof");
    hear(view, "https://evil.example", "spoof");
    check("frame: a post from another window or origin is not taken", !logs.some(l => l.includes("spoof")), logs);
    hear(view, "http://127.0.0.1:4000", "ready");
    check("frame: the iframe's post reaches the logic", logs.includes("log: message pond ready"), logs);
    globalThis.froglet = undefined;
}
// ───────────── fetch token: the address's #token= in the header the script names, to the page's origin only ─────────────
{
    const sent = [];
    globalThis.fetch = (url, init) => {
        sent.push([url, init.headers]);
        return Promise.resolve({ text: () => Promise.resolve("[]") });
    };
    const ask = async (attributes, hash) => {
        sent.length = 0;
        globalThis.location = { origin: "http://127.0.0.1:4000", href: "http://127.0.0.1:4000/embed" + hash, hash };
        globalThis.froglet = undefined;
        await open(element(), "data:text/javascript," + encodeURIComponent(`export const start=()=>"send\\tapi\\tping\\n";`), attributes);
        return sent[0] ?? ["", {}];
    };
    let [url, headers] = await ask({ "data-channel": "fetch:api/message", "data-fetch-token": "X-Pond-Token" }, "#token=3q2-7wAAAAAAAAAAAAAAAA");
    check("fetch token: the fragment's token goes in the named header",
        url === "api/message" && headers["X-Pond-Token"] === "3q2-7wAAAAAAAAAAAAAAAA" && headers["content-type"] === "application/json", headers);
    [url, headers] = await ask({ "data-channel": "fetch:api/message", "data-fetch-token": "X-Pond-Token" }, "#view=map&token=a%2Bb");
    check("fetch token: read among the fragment's parameters, decoded", headers["X-Pond-Token"] === "a+b", headers);
    [url, headers] = await ask({ "data-channel": "fetch:api/message" }, "#token=secret");
    check("fetch token: no header unless the script names one", Object.keys(headers).join() === "content-type", headers);
    [url, headers] = await ask({ "data-channel": "fetch:api/message", "data-fetch-token": "X-Pond-Token" }, "");
    check("fetch token: no token in the address, no header", Object.keys(headers).join() === "content-type", headers);
    [url, headers] = await ask({ "data-channel": "fetch:https://other.example/api", "data-fetch-token": "X-Pond-Token" }, "#token=secret");
    check("fetch token: never sent to another origin", url === "https://other.example/api" && Object.keys(headers).join() === "content-type", headers);
    [url, headers] = await ask({ "data-channel": "fetch:api/message", "data-fetch-token": "X-Pond-Token: x\r\nEvil" }, "#token=secret");
    check("fetch token: a header name that is not one is ignored", Object.keys(headers).join() === "content-type", headers);
}
process.stdout.write("all passed\n");
process.exit(0);
