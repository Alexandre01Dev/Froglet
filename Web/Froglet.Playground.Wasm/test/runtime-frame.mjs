#!/usr/bin/env node
// The runtime frame of froglet-embed/2 (runtime-frame.js) under Node, as a browser would run it inside its sandboxed
// frame: a stand-in window (its parent, its message events), the registry's answers served from a folder registry
// that frog publish filled, and the real runtime in a real worker. Checks that the frame loads nothing before init,
// obeys only its parent and the origin of the first init, fetches only the registry's runnable API and archives
// (anonymously), refuses a tampered archive, and that runs are cancelled, stopped and timed out as the protocol says.
//
//   node Web/Froglet.Playground.Wasm/test/runtime-frame.mjs [Release|Debug]
//   FROGLET_WWWROOT=<folder> node …       (a folder laid out like the published site)

import { execFileSync, spawnSync } from "node:child_process";
import { cpSync, existsSync, mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { resolveObjectURL } from "node:buffer";
import { Worker as NodeWorker } from "node:worker_threads";

const projectDir = join(dirname(fileURLToPath(import.meta.url)), "..");
const repository = join(projectDir, "..", "..");
const config = process.argv[2] ?? "Release";
const tampered = process.argv[3] === "--tampered";
const hostile = process.argv[3] === "--hostile";   // the registry's answer names an archive outside /v1/packages/
const wwwroot = process.env.FROGLET_WWWROOT ?? join(projectDir, "bin", config, "net10.0", "publish", "wwwroot");
const frog = join(repository, "Tools", "FrogCli", "bin", "Debug", "net10.0", process.platform === "win32" ? "frog.exe" : "frog");
for (const needed of [join(wwwroot, "runtime-frame.js"), join(wwwroot, "_framework", "dotnet.js"), frog]) {
    if (!existsSync(needed)) {
        console.error(`missing: ${needed} (publish the playground, build Tools/FrogCli)`);
        process.exit(2);
    }
}

let failures = 0;
function check(name, condition, detail = "") {
    console.log(`${condition ? "ok  " : "FAIL"} ${name}${condition ? "" : ` — ${detail}`}`);
    if (!condition) failures++;
}
const show = value => JSON.stringify(value)?.slice(0, 300);

// ── The registry: archives exactly as frog publish makes them, answers as frogpkg gives them ─────────────────

const work = process.env.FROGLET_RUNTIME_WORK ?? mkdtempSync(join(tmpdir(), "froglet-frame-"));
const registryFolder = join(work, "registry");
if (!process.env.FROGLET_RUNTIME_WORK) {
    const environment = { ...process.env, FROG_HOME: join(work, "home"), FROG_REGISTRY: registryFolder, NO_COLOR: "1" };
    cpSync(join(repository, "Examples", "FrogPackages", "libraries"), join(work, "libraries"), { recursive: true });
    execFileSync(frog, ["publish", "--plain", "--no-sign"], { cwd: join(work, "libraries", "text"), env: environment, stdio: "pipe" });
    execFileSync(frog, ["install", "--plain"], { cwd: join(work, "libraries", "json"), env: environment, stdio: "pipe" });
    execFileSync(frog, ["publish", "--plain", "--no-sign"], { cwd: join(work, "libraries", "json"), env: environment, stdio: "pipe" });
}
const integrity = (name, version) =>
    JSON.parse(readFileSync(join(registryFolder, "packages", name, "index.json"), "utf8")).versions.find(item => item.version === version).integrity;

const REGISTRY = "https://registry.test";
const fetched = [];
globalThis.fetch = async (input, init = {}) => {
    const url = new URL(String(input));
    fetched.push({ url: url.href, credentials: init.credentials });
    if (url.origin !== REGISTRY) return new Response("not here", { status: 599 });
    if (url.pathname === "/api/v2/packages/json/1.0.0/runnable") {
        return Response.json({
            runnable: true,
            packages: [["json", "1.0.0"], ["text", "0.1.0"]].map(([name, version]) =>
                ({ name, version, integrity: integrity(name, version), url: hostile && name === "text" ? "/account?text.zip" : `/v1/packages/${name}/${version}.zip` })),
        });
    }
    const archive = /^\/v1\/packages\/([a-z]+)\/([0-9.]+)\.zip$/.exec(url.pathname);
    if (archive) {
        const bytes = readFileSync(join(registryFolder, "packages", archive[1], `${archive[2]}.zip`));
        if (tampered && archive[1] === "text") bytes[bytes.length - 40] ^= 0x55;
        return new Response(bytes);
    }
    return new Response("{}", { status: 404 });
};

// ── The window the frame lives in ───────────────────────────────────────────

const sent = [];
const parentWindow = { postMessage: (message, target) => sent.push({ message, target }) };
const strangerWindow = {};
const listeners = [];
globalThis.window = { parent: parentWindow, addEventListener: (type, listener) => { if (type === "message") listeners.push(listener); } };
globalThis.location = new URL(`${REGISTRY}/run/b/0123456789abcdef/runtime.html`);
let workers = 0;

/** A browser Worker over worker_threads: the module behind the playground's blob shim, with self as a browser has it. */
class BrowserWorker {
    constructor(url) {
        workers++;
        let module = String(url);
        if (module.startsWith("blob:")) {
            const blob = resolveObjectURL(module);
            module = null;
            this.ready = blob.text().then(text => /import "(.*)";/.exec(text)[1]);
        } else {
            this.ready = Promise.resolve(module);
        }
        this.queue = [];
        this.ready.then(target => {
            this.worker = new NodeWorker(`
                const { parentPort } = require("node:worker_threads");
                globalThis.self = globalThis;
                globalThis.postMessage = message => parentPort.postMessage(message);
                parentPort.on("message", data => globalThis.onmessage?.({ data }));
                import(${JSON.stringify(target)});`, { eval: true });
            this.worker.on("message", data => this.onmessage?.({ data }));
            this.worker.on("error", error => this.onerror?.({ message: String(error) }));
            for (const message of this.queue) this.worker.postMessage(message);
            this.queue = null;
        });
    }
    postMessage(message) { this.queue ? this.queue.push(message) : this.worker.postMessage(message); }
    terminate() { this.ready.then(() => this.worker.terminate()); }
}
globalThis.Worker = BrowserWorker;

function deliver(data, { source = parentWindow, origin = REGISTRY } = {}) {
    for (const listener of listeners) listener({ data, source, origin });
}
const PROTOCOL = "froglet-embed/1";
const say = (type, fields = {}) => ({ ...fields, protocol: PROTOCOL, type });
const messages = () => sent.map(item => item.message);
async function until(predicate, ms = 60_000) {
    const deadline = Date.now() + ms;
    while (Date.now() < deadline) {
        const found = messages().find(message => predicate(message));
        if (found) return found;
        await new Promise(resolve => setTimeout(resolve, 20));
    }
    return null;
}
const exitOf = runId => until(message => message.type === "event" && message.runId === runId && message.kind === "exit");
const eventsOf = runId => messages().filter(message => message.type === "event" && message.runId === runId);

await import(pathToFileURL(join(wwwroot, "runtime-frame.js")).href);

// ── Before init ─────────────────────────────────────────────────────────────

if (hostile) {
    deliver(say("init", { package: { name: "json", version: "1.0.0" } }));
    const status = await until(message => message.type === "status" && message.state !== "loading");
    check("an archive the registry places outside /v1/packages/ is not fetched", status?.state === "failed" &&
        /Unexpected archive location/.test(status.message) && !fetched.some(item => item.url.includes("/account")), show({ status, fetched }));
    process.exit(failures === 0 ? 0 : 1);
}

if (tampered) {
    deliver(say("init", { package: { name: "json", version: "1.0.0" } }));
    const status = await until(message => message.type === "status" && message.state !== "loading");
    check("a tampered archive refuses the closure", status?.state === "failed" && /integrity of text 0\.1\.0 does not match/.test(status.message), show(status));
    deliver(say("run", { runId: "t1", files: { "main.flet": "import json.{quote};\nprint(quote(\"x\"));" } }));
    const exit = await exitOf("t1");
    check("and nothing runs", exit?.code === 70 && exit.reason === "failed", show(eventsOf("t1")));
    process.exit(failures === 0 ? 0 : 1);
}

check("ready is the only message before init", sent.length === 1 && sent[0].message.type === "ready" && sent[0].target === "*", show(sent));
check("a page view of the frame fetches nothing and starts no worker", fetched.length === 0 && workers === 0, show({ fetched, workers }));

deliver(say("init", { package: { name: "json", version: "1.0.0" } }), { source: strangerWindow, origin: "https://evil.test" });
deliver({ type: "init", package: { name: "json", version: "1.0.0" } });
deliver(say("init", { package: { name: "../json", version: "1.0.0" } }));
await new Promise(resolve => setTimeout(resolve, 100));
check("an init from another window, without the protocol or with a bad name is dropped", sent.length === 1 && fetched.length === 0 && workers === 0,
    show({ sent, fetched, workers }));

// ── init ────────────────────────────────────────────────────────────────────

const t0 = performance.now();
deliver(say("init", { package: { name: "json", version: "1.0.0" } }));
const loaded = await until(message => message.type === "status" && message.state !== "loading");
const loadMs = performance.now() - t0;
check("init loads the closure", loaded?.state === "loaded" && loaded.packages.join(",") === "json 1.0.0,text 0.1.0", show(loaded));
check("only the registry's runnable API and archives are fetched, anonymously",
    fetched.length === 3 && fetched.every(item => item.credentials === "omit") &&
    fetched[0].url === `${REGISTRY}/api/v2/packages/json/1.0.0/runnable` &&
    fetched.slice(1).every(item => /^https:\/\/registry\.test\/v1\/packages\/(json|text)\/[0-9.]+\.zip$/.test(item.url)), show(fetched));
check("after init, messages go to the host's origin only", sent.slice(1).every(item => item.target === REGISTRY), show(sent.map(item => item.target)));

// ── runs ────────────────────────────────────────────────────────────────────

const example = `import json.{field, decoratedField};
import json.format.{object};
print(object(field("city", "Lyon"), decoratedField("sky", "sunny")));`;
deliver(say("run", { runId: "x1", files: { "main.flet": example } }), { origin: "https://evil.test" });
deliver(say("run", { runId: "x2", files: { "main.flet": example } }), { source: strangerWindow });
const r0 = performance.now();
deliver(say("run", { runId: "r1", files: { "main.flet": example } }));
let exit = await exitOf("r1");
const firstOutputMs = performance.now() - r0;
const kinds = eventsOf("r1").map(event => event.kind).join(",");
check("a run sends started, stdout, diagnostics, exit", kinds === "started,stdout,diagnostics,exit" && exit.code === 0, show(eventsOf("r1")));
check("the output is the program's", eventsOf("r1").find(event => event.kind === "stdout")?.text === "{ \"city\": \"Lyon\", \"sky\": \"[sunny]\" }\n");
check("runs from another origin or window are dropped", eventsOf("x1").length === 0 && eventsOf("x2").length === 0);

deliver(say("run", { runId: "r2", files: { "main.flet": "import json.{nothing};" } }));
exit = await exitOf("r2");
const diagnostics = eventsOf("r2").find(event => event.kind === "diagnostics")?.diagnostics ?? [];
check("a compile error comes back as diagnostics, exit 1", exit?.code === 1 && diagnostics.length > 0 && diagnostics[0].line === 1, show(eventsOf("r2")));

deliver(say("run", { runId: "r3", files: { "main.flet": "var i = 0;\nwhile (true) { i = i + 1; }" } }));
await until(message => message.type === "event" && message.runId === "r3" && message.kind === "started");
await new Promise(resolve => setTimeout(resolve, 30));
deliver(say("run", { runId: "r4", files: { "main.flet": "print(\"after\");" } }));
const cancelled = await exitOf("r3");
exit = await exitOf("r4");
check("a new run cancels the one in progress", cancelled?.reason === "cancelled" && cancelled.code === 130, show(eventsOf("r3")));
check("and runs after it", exit?.code === 0 && eventsOf("r4").find(event => event.kind === "stdout")?.text === "after\n", show(eventsOf("r4")));

deliver(say("run", { runId: "r5", files: { "main.flet": "var i = 0;\nwhile (true) { i = i + 1; }" } }));
await until(message => message.type === "event" && message.runId === "r5" && message.kind === "started");
await new Promise(resolve => setTimeout(resolve, 30));
deliver(say("stop", { runId: "r5" }));
exit = await exitOf("r5");
check("stop ends a run", exit?.code === 130 && exit.reason === "stopped", show(eventsOf("r5")));

deliver(say("run", { runId: "r6", files: { "main.flet": "var i = 0;\nwhile (i < 100000000) { i = i + 1; }" } }));
exit = await exitOf("r6");
check("the instruction budget ends a long loop (FLET5001)", exit?.code === 2 &&
    (eventsOf("r6").find(event => event.kind === "diagnostics")?.diagnostics ?? []).some(item => item.code === "FLET5001"), show(eventsOf("r6")));

const budgetMs = exit?.wallMs ?? 0;

// ── a trace of values: what each line assigned or computed, sent before the diagnostics ──
deliver(say("run", { runId: "v1", files: { "main.flet": example }, trace: true }));
exit = await exitOf("v1");
let values = eventsOf("v1").find(event => event.kind === "values")?.values ?? [];
check("a traced run sends values between the output and the diagnostics",
    eventsOf("v1").map(event => event.kind).join(",") === "started,stdout,values,diagnostics,exit" && exit.code === 0, show(eventsOf("v1")));
check("the line of a print shows what it printed", values.some(value => value.line === 3 && value.name === null &&
    value.last === JSON.stringify("{ \"city\": \"Lyon\", \"sky\": \"[sunny]\" }")), show(values));
check("only the example's lines are traced, not the package's", values.length === 1, show(values));
check("an untraced run sends no values", !eventsOf("r1").some(event => event.kind === "values"));
deliver(say("run", { runId: "v2", files: { "main.flet": "var total = 0;\nfor (i in 0..10) {\n    total = total + i;\n}\nprint(total);" }, trace: true }));
exit = await exitOf("v2");
values = eventsOf("v2").find(event => event.kind === "values")?.values ?? [];
const loop = values.find(value => value.line === 2 && value.name === "i");
check("a loop's line shows its last value and its passes", loop?.last === "9" && loop.count === 10 && loop.values.join() === "0,1,2,3,4,5,6,7,8,9", show(values));
check("and the sum", values.find(value => value.line === 3 && value.name === "total")?.last === "45", show(values));
deliver(say("run", { runId: "v3", files: { "main.flet": "var i = 0;\nwhile (i < 100000000) { i = i + 1; }" }, trace: true }));
exit = await exitOf("v3");
values = eventsOf("v3").find(event => event.kind === "values")?.values ?? [];
check("traced, the instruction budget still ends the loop, not the clock", exit?.code === 2 && !exit.reason &&
    values.find(value => value.name === "i" && value.line === 2)?.count > 1000, show({ exit, values }));
console.log(`  budget loop (10 M instructions): ${Math.round(budgetMs)} ms untraced, ${Math.round(exit?.wallMs ?? 0)} ms traced`);

// ── froglet-embed/2 runs: modules, input, capabilities, a budget (the host above speaks /1) ──
const two = (type, fields = {}) => ({ ...fields, protocol: "froglet-embed/2", type });
check("a host that spoke /1 at init is answered in /1", sent.slice(1).every(item => item.message.protocol === PROTOCOL), show(sent.slice(-1)));
deliver(two("run", { runId: "m1", files: {
    "main.flet": "import util.{twice};\nvar line = readLine();\nprint(twice(line));",
    "util.flet": "export fun twice(text) { return text + text; }",
}, stdin: "ab\ncd\n" }));
exit = await exitOf("m1");
check("a run of two files reads its input", exit?.code === 0 && eventsOf("m1").find(event => event.kind === "stdout")?.text === "abab\n", show(eventsOf("m1")));
deliver(two("run", { runId: "m2", files: { "main.flet": "import util.{twice};\nprint(twice(1));", "util.flet": "export fun twice(x) { return x +; }" } }));
exit = await exitOf("m2");
const inUtil = (eventsOf("m2").find(event => event.kind === "diagnostics")?.diagnostics ?? []).find(item => item.file === "util.flet");
check("an error in another file names it", exit?.code === 1 && inUtil?.phase === "compile" && inUtil.line === 1, show(eventsOf("m2")));
deliver(two("run", { runId: "m3", files: { "main.flet": "print(1);" }, caps: ["net"] }));
exit = await exitOf("m3");
check("a declared capability is not run: exit 69, not-runnable", exit?.code === 69 && exit.reason === "not-runnable" &&
    !eventsOf("m3").some(event => event.kind === "stdout"), show(eventsOf("m3")));
deliver(two("run", { runId: "m4", files: { "main.flet": "print(1);" }, caps: ["teleport"] }));
exit = await exitOf("m4");
check("an unknown capability is an invalid example: exit 65", exit?.code === 65 && exit.reason === "invalid", show(eventsOf("m4")));
deliver(two("run", { runId: "m5", files: { "main.flet": "var i = 0;\nwhile (true) { i = i + 1; }" }, budget: 1000 }));
exit = await exitOf("m5");
check("a run's own budget", exit?.code === 2 && !exit.reason &&
    (eventsOf("m5").find(event => event.kind === "diagnostics")?.diagnostics ?? []).some(item => item.code === "FLET5001"), show(eventsOf("m5")));

deliver(say("lsp", { requestId: "l1", message: { jsonrpc: "2.0", id: 1, method: "initialize", params: { capabilities: {} } } }));
const answer = await until(message => message.type === "lsp" && message.requestId === "l1");
check("lsp answers through the frame", Array.isArray(answer?.messages) && answer.messages.some(item => item.id === 1 && item.result), show(answer));
// What the page's completion list asks: the example open, then completion after "pri".
const uri = "file:///frogpkg/example/main.flet";
deliver(say("lsp", { requestId: "l2", message: { jsonrpc: "2.0", method: "textDocument/didOpen", params: { textDocument: { uri, languageId: "froglet", version: 1, text: "pri" } } } }));
await until(message => message.type === "lsp" && message.requestId === "l2");
deliver(say("lsp", { requestId: "l3", message: { jsonrpc: "2.0", id: 3, method: "textDocument/completion", params: { textDocument: { uri }, position: { line: 0, character: 3 } } } }));
const completion = await until(message => message.type === "lsp" && message.requestId === "l3");
const result = completion?.messages?.find(item => item.id === 3)?.result;
const labels = (Array.isArray(result) ? result : result?.items ?? []).map(item => item.label);
check("completion after \"pri\" offers print", labels.includes("print"), show(labels.slice(0, 20)));

check("still only the registry was fetched", fetched.every(item => item.url.startsWith(`${REGISTRY}/`)) && fetched.length <= 3 * workers, show(fetched));

// ── A tampered archive, a hostile answer: each in a fresh frame (another process) ──────────────────

for (const mode of ["--tampered", "--hostile"]) {
    const second = spawnSync(process.execPath, [fileURLToPath(import.meta.url), config, mode], {
        env: { ...process.env, FROGLET_WWWROOT: wwwroot, FROGLET_RUNTIME_WORK: work }, encoding: "utf8",
    });
    for (const line of second.stdout.split("\n").filter(line => /^(ok|FAIL)/.test(line))) console.log(line);
    check(`the ${mode.slice(2)} frame passes`, second.status === 0, second.stderr.slice(-500));
}

if (!process.env.FROGLET_RUNTIME_WORK) rmSync(work, { recursive: true, force: true });
console.log(`\ninit to loaded ${Math.round(loadMs)} ms · first run to its exit ${Math.round(firstOutputMs)} ms`);
process.exit(failures === 0 ? 0 : 1);
