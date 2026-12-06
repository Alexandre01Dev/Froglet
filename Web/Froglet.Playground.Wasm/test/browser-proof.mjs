#!/usr/bin/env node
// Browser proof of the playground: a real Chromium — Chrome, or Brave when Chrome is absent (headless, CDP over the built-in WebSocket,
// no npm dependency) loads the published site from a static server that serves Brotli like a
// production host, then:
//
//   1. runs an example with a real click on "Run" and reads the output panel;
//   2. loads a program that does not compile and waits for the language server's squiggles;
//   3. asks for completions (Ctrl+Space) inside the editor;
//   4. runs an infinite loop under a 2 s limit and checks the page stayed responsive;
//   5. checks an exercise on embed.html;
//
// and records the bytes transferred for a cold load, the cold start and warm run times, and a
// screenshot of each step (Web/Froglet.Playground.Wasm/proof/).
//
//   node Web/Froglet.Playground.Wasm/test/browser-proof.mjs [--root=<wwwroot>] [--out=<dir>]
//
// Exit 0 when every step passed. Monaco is loaded from jsDelivr, so this needs the network.

import { createServer } from "node:http";
import { readFile, writeFile, mkdir, stat } from "node:fs/promises";
import { existsSync, mkdtempSync, rmSync } from "node:fs";
import { spawn } from "node:child_process";
import { dirname, extname, join, normalize, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { tmpdir } from "node:os";

const projectDir = join(dirname(fileURLToPath(import.meta.url)), "..");
const args = new Map(process.argv.slice(2).map(a => { const [k, ...v] = a.replace(/^--/, "").split("="); return [k, v.join("=") || "true"]; }));
const root = resolve(args.get("root") ?? join(projectDir, "bin/Release/net10.0/publish/wwwroot"));
const outDir = resolve(args.get("out") ?? join(projectDir, "proof"));
if (!existsSync(join(root, "_framework/dotnet.js"))) { console.error(`not published: ${root}`); process.exit(2); }
await mkdir(outDir, { recursive: true });

// ── Static server with byte accounting ─────────────────────────────────────

const mime = { ".html": "text/html; charset=utf-8", ".js": "text/javascript", ".css": "text/css", ".json": "application/json", ".wasm": "application/wasm" };
const served = [];
const server = createServer(async (request, response) => {
    let rel = decodeURIComponent(new URL(request.url, "http://x").pathname); // NOSONAR: a dummy base to parse the request path; nothing is fetched
    if (rel.endsWith("/")) rel += "index.html";
    const path = normalize(join(root, rel));
    if (!path.startsWith(root + sep)) { response.writeHead(403).end(); return; }
    try { if (!(await stat(path)).isFile()) throw 0; } catch { response.writeHead(404).end(); return; }
    const headers = { "Content-Type": mime[extname(path)] ?? "application/octet-stream", "Cache-Control": "no-cache" };
    const raw = await readFile(path);
    let body = raw;
    if (String(request.headers["accept-encoding"]).includes("br") && existsSync(path + ".br")) {
        body = await readFile(path + ".br");
        headers["Content-Encoding"] = "br";
    }
    served.push({ path: rel, bytes: body.length, raw: raw.length, at: performance.now() });
    response.writeHead(200, headers);
    response.end(body);
});
await new Promise(r => server.listen(0, "127.0.0.1", r));
const origin = `http://127.0.0.1:${server.address().port}`;

// ── Browser ────────────────────────────────────────────────────────────────

const browserPath = [process.env.FROG_WASM_BROWSER,
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser"].find(p => p && existsSync(p));
if (!browserPath) { console.error("no Chromium browser found"); process.exit(2); }
const profile = mkdtempSync(join(tmpdir(), "froglet-proof-"));
const browser = spawn(browserPath, ["--headless=new", "--remote-debugging-port=0", "--no-first-run",
    "--no-default-browser-check", `--user-data-dir=${profile}`, "--window-size=1440,900", "about:blank"],
    { stdio: ["ignore", "ignore", "pipe"] });
function finish(code) {
    try { browser.kill("SIGKILL"); } catch {}
    try { server.close(); } catch {}
    try { rmSync(profile, { recursive: true, force: true }); } catch {}
    process.exit(code);
}
setTimeout(() => { console.error("[proof] global timeout (180 s)"); finish(2); }, 180_000);

const wsUrl = await new Promise((res, rej) => {
    let buffer = "";
    browser.stderr.on("data", d => { buffer += d; const m = buffer.match(/DevTools listening on (ws:\/\/\S+)/); if (m) res(m[1]); });
    browser.on("exit", c => rej(new Error(`browser exited (${c})`)));
});
const ws = new WebSocket(wsUrl);
let nextId = 1;
const pending = new Map();
const consoleLines = [];
ws.onmessage = event => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
        const { res, rej } = pending.get(message.id);
        pending.delete(message.id);
        message.error ? rej(new Error(message.error.message)) : res(message.result);
    } else if (message.method === "Runtime.consoleAPICalled") {
        consoleLines.push(`[${message.params.type}] ` + message.params.args.map(a => a.value ?? a.description ?? "").join(" "));
    } else if (message.method === "Runtime.exceptionThrown") {
        consoleLines.push(`[exception] ${message.params.exceptionDetails.exception?.description ?? message.params.exceptionDetails.text}`);
    }
};
await new Promise(r => { ws.onopen = r; });
const send = (method, params = {}, sessionId) => new Promise((res, rej) => {
    const id = nextId++;
    pending.set(id, { res, rej });
    ws.send(JSON.stringify({ id, method, params, sessionId }));
});

const { targetInfos } = await send("Target.getTargets");
const { sessionId } = await send("Target.attachToTarget", { targetId: targetInfos.find(t => t.type === "page").targetId, flatten: true });
await send("Runtime.enable", {}, sessionId);
await send("Page.enable", {}, sessionId);
await send("Emulation.setDeviceMetricsOverride", { width: 1440, height: 900, deviceScaleFactor: 1, mobile: false }, sessionId);

const evaluate = async (expression, awaitPromise = true) => {
    const { result, exceptionDetails } = await send("Runtime.evaluate", { expression, returnByValue: true, awaitPromise }, sessionId);
    if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
    return result.value;
};
async function waitFor(expression, timeoutMs, label) {
    const start = performance.now();
    for (;;) {
        const value = await evaluate(expression).catch(() => null);
        if (value) return value;
        if (performance.now() - start > timeoutMs) throw new Error(`timed out waiting for ${label}`);
        await new Promise(r => setTimeout(r, 50));
    }
}
async function click(selector) {
    const box = await evaluate(`(() => { const r = document.querySelector(${JSON.stringify(selector)}).getBoundingClientRect(); return { x: r.x + r.width / 2, y: r.y + r.height / 2 }; })()`);
    for (const type of ["mouseMoved", "mousePressed", "mouseReleased"])
        await send("Input.dispatchMouseEvent", { type, x: box.x, y: box.y, button: "left", clickCount: 1 }, sessionId);
}
async function key(keyName, code, modifiers = 0, text) {
    await send("Input.dispatchKeyEvent", { type: text ? "keyDown" : "rawKeyDown", key: keyName, code, modifiers, text, windowsVirtualKeyCode: keyName.length === 1 ? keyName.toUpperCase().charCodeAt(0) : undefined }, sessionId);
    await send("Input.dispatchKeyEvent", { type: "keyUp", key: keyName, code, modifiers }, sessionId);
}
async function shot(name) {
    const { data } = await send("Page.captureScreenshot", { format: "png" }, sessionId);
    const file = join(outDir, name);
    await writeFile(file, Buffer.from(data, "base64"));
    return file;
}
async function runAndWait(label) {
    const before = await evaluate(`frogletPlaygroundPage.runs ?? 0`);
    await click("#run");
    await waitFor(`(frogletPlaygroundPage.runs ?? 0) > ${before}`, 30_000, label);
    return evaluate(`({ ...frogletPlaygroundPage.lastResult, text: document.getElementById("output").innerText })`);
}
async function chooseExample(id) {
    await evaluate(`(() => { const s = document.getElementById("example"); s.value = ${JSON.stringify(id)}; s.dispatchEvent(new Event("change")); })()`);
    // Let the language server's analysis of the new text land before anything is judged.
    await waitFor(`frogletPlaygroundPage.client ? !frogletPlaygroundPage.client.dirty : true`, 5_000, "the language server");
    await new Promise(r => setTimeout(r, 250));
}

const report = { steps: [] };
let failures = 0;
function step(name, ok, detail) {
    report.steps.push({ name, ok, detail });
    console.log(`${ok ? "ok  " : "FAIL"} ${name}${detail ? ` — ${detail}` : ""}`);
    if (!ok) failures++;
}

try {
    // ── Cold load ─────────────────────────────────────────────────────────
    const navigationStart = performance.now();
    await send("Page.navigate", { url: `${origin}/index.html` }, sessionId);
    await waitFor(`!document.getElementById("run").disabled`, 60_000, "the run button");
    const engineReadyMs = performance.now() - navigationStart;
    await waitFor(`globalThis.frogletPlaygroundPage?.editorReady && globalThis.frogletPlaygroundPage.lspReady`, 60_000, "editor + language server");
    const editorReadyMs = performance.now() - navigationStart;
    const editorKind = await evaluate(`frogletPlaygroundPage.editor.kind`);
    const coldBytes = served.reduce((sum, r) => sum + r.bytes, 0);
    const coldRaw = served.reduce((sum, r) => sum + r.raw, 0);
    report.coldLoad = {
        engineReadyMs: Math.round(engineReadyMs), editorReadyMs: Math.round(editorReadyMs), editorKind,
        requests: served.length, transferredBytes: coldBytes, uncompressedBytes: coldRaw,
        files: served.map(r => ({ path: r.path, bytes: r.bytes, raw: r.raw })),
    };
    step("cold load", editorKind === "monaco", `runtime ready ${Math.round(engineReadyMs)} ms, editor+LSP ${Math.round(editorReadyMs)} ms, ` +
        `${served.length} requests (${(coldBytes / 1024).toFixed(0)} KiB transferred, ${(coldRaw / 1024).toFixed(0)} KiB uncompressed, both runtimes; Monaco from the CDN not counted)`);

    step('"Stop" hidden while idle', await evaluate(`getComputedStyle(document.getElementById("stop")).display === "none"`));

    // ── 1. Run an example with a real click ───────────────────────────────
    await chooseExample("functions");
    await new Promise(r => setTimeout(r, 300));
    const output1 = (await runAndWait("the first run")).text;
    step("run prints the program's output", output1.includes("5! = 120") && output1.includes("Finished"), JSON.stringify(output1.slice(0, 80)));
    await shot("playground_run.png");

    // Warm runs through the page's own runner.
    const warm = await evaluate(`(async () => {
        const times = [];
        for (let i = 0; i < 8; i++) { const t = performance.now(); await frogletPlaygroundPage.runnerRun("print(1 + 2);"); times.push(performance.now() - t); }
        return times.sort((a, b) => a - b);
    })()`).catch(() => null);
    if (warm) report.warmRunMs = { best: warm[0], median: warm[4] };

    // ── 2. Compile error: the language server underlines it ───────────────
    await chooseExample("compile-error");
    await waitFor(`document.querySelectorAll("#problems .problem").length >= 1`, 10_000, "the language server's diagnostics");
    await new Promise(r => setTimeout(r, 400));
    const problems = await evaluate(`[...document.querySelectorAll("#problems .problem")].map(p => p.innerText.replace(/\\s+/g, " "))`);
    const markers = await evaluate(`frogletPlaygroundPage.editor.monaco.editor.getModelMarkers({ owner: "froglet-lsp" }).length`);
    step("compile errors shown by the language server", problems.length >= 2 && markers >= 2, problems.join(" | "));
    const output2 = (await runAndWait("the compile-error run")).text;
    step("running it reports exit code 1 and the errors", output2.includes("does not compile") && output2.includes("exit code 1") && output2.includes("FLET1216"), JSON.stringify(output2));
    await shot("playground_compile_error.png");

    // ── 2b. Runtime error: located in the editor ──────────────────────────
    await chooseExample("runtime-error");
    const runtime = await runAndWait("the runtime-error run");
    const runMarkers = await evaluate(`frogletPlaygroundPage.editor.monaco.editor.getModelMarkers({ owner: "froglet-run" }).map(m => m.startLineNumber)`);
    step("runtime error located in the editor", runtime.exitCode === 2 && runMarkers.includes(3), `exit ${runtime.exitCode}, marker on line(s) ${runMarkers.join(",")}`);
    await shot("playground_runtime_error.png");

    // ── 3. Completion from the wasm language server ───────────────────────
    await chooseExample("hello");
    await evaluate(`(() => { const e = frogletPlaygroundPage.editor.editor; const m = e.getModel();
        e.setPosition({ lineNumber: m.getLineCount(), column: 1 }); e.focus(); })()`);
    for (const ch of "pri") await key(ch, `Key${ch.toUpperCase()}`, 0, ch);
    await key(" ", "Space", 2);   // Ctrl+Space
    await waitFor(`document.querySelector(".suggest-widget.visible .monaco-list-row") != null`, 8_000, "the completion widget");
    await new Promise(r => setTimeout(r, 500));
    const suggestions = await evaluate(`[...document.querySelectorAll(".suggest-widget.visible .monaco-list-row")].map(r => r.getAttribute("aria-label"))`);
    step("completion from the language server", suggestions.some(s => s?.startsWith("print")), suggestions.slice(0, 6).join(", "));
    await shot("playground_completion.png");
    await key("Escape", "Escape");

    // ── 4. Infinite loop under a 2 s limit, page responsive meanwhile ─────
    await chooseExample("infinite-loop");
    await evaluate(`(() => { const s = document.getElementById("timeout"); s.value = "2000"; s.dispatchEvent(new Event("change")); })()`);
    const loopBefore = await evaluate(`frogletPlaygroundPage.runs ?? 0`);
    await click("#run");
    await new Promise(r => setTimeout(r, 700));
    const probes = [];
    for (let i = 0; i < 5; i++) {
        const t = performance.now();
        await evaluate(`1 + 1`);
        probes.push(performance.now() - t);
        await new Promise(r => setTimeout(r, 150));
    }
    const stopVisible = await evaluate(`!document.getElementById("stop").hidden`);
    await shot("playground_running.png");
    await waitFor(`(frogletPlaygroundPage.runs ?? 0) > ${loopBefore}`, 30_000, "the infinite loop to be stopped");
    const loop = await evaluate(`({ exitCode: frogletPlaygroundPage.lastResult.exitCode, timedOut: frogletPlaygroundPage.lastResult.timedOut, wallMs: frogletPlaygroundPage.lastResult.wallMs, text: document.getElementById("output").innerText })`);
    step("infinite loop stopped, page responsive", loop.exitCode === 124 && loop.timedOut && stopVisible && Math.max(...probes) < 250,
        `exit ${loop.exitCode} after ${Math.round(loop.wallMs)} ms; main-thread probes ${probes.map(p => p.toFixed(0)).join("/")} ms during the loop`);
    await shot("playground_infinite_loop.png");
    // The runner restarts right away: the next run works.
    await chooseExample("hello");
    const after = await runAndWait("a run after the restart");
    step("next run after a stop works", after.exitCode === 0, `wall ${Math.round(after.wallMs)} ms (includes the fresh runtime's boot)`);

    // ── Light theme and phone width ───────────────────────────────────────
    await send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: "light" }] }, sessionId);
    await chooseExample("collections");
    await runAndWait("the light-theme run");
    await new Promise(r => setTimeout(r, 300));
    await shot("playground_light.png");
    await send("Emulation.setDeviceMetricsOverride", { width: 390, height: 844, deviceScaleFactor: 2, mobile: true }, sessionId);
    await new Promise(r => setTimeout(r, 600));
    const overflow = await evaluate(`document.documentElement.scrollWidth - document.documentElement.clientWidth`);
    step("phone width: no horizontal scroll", overflow <= 0, `overflow ${overflow}px`);
    await shot("playground_phone.png");
    await send("Emulation.setDeviceMetricsOverride", { width: 1440, height: 900, deviceScaleFactor: 1, mobile: false }, sessionId);
    await send("Emulation.setEmulatedMedia", { features: [] }, sessionId);

    // ── 5. The integration page ───────────────────────────────────────────
    served.length = 0;
    await send("Page.navigate", { url: `${origin}/embed.html` }, sessionId);
    await waitFor(`globalThis.embedReady`, 60_000, "embed.html");
    await click("#check");
    const check = await waitFor(`globalThis.embedLastCheck`, 20_000, "the exercise check");
    step("embed.html checks an exercise", check.passed === check.total, `${check.passed}/${check.total}`);
    await new Promise(r => setTimeout(r, 200));
    await shot("embed_check.png");
    report.embedReload = { requests: served.length, transferredBytes: served.reduce((s, r) => s + r.bytes, 0) };
} catch (error) {
    step("driver", false, error.message);
    await shot("failure.png").catch(() => {});
}

for (const line of consoleLines.filter(l => !l.startsWith("[debug]"))) console.log(`  console ${line}`);
await writeFile(join(outDir, "browser-proof.json"), JSON.stringify(report, null, 2));
console.log(`[proof] ${failures === 0 ? "all steps passed" : `${failures} failure(s)`}; report and screenshots in ${outDir}`);
finish(failures === 0 ? 0 : 1);
