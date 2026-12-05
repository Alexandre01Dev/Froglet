#!/usr/bin/env node
// Route 2 of "Froglet in the browser", measured against route 1.
//
// Route 1: the .NET browser-wasm runtime runs Froglet's compiler and bytecode VM (Web/Froglet.Playground.Wasm).
// Route 2: Froglet's native C backend emits C for a kernel; that C and the runtime (froglet-rt.c/.h, untouched)
//          are compiled to wasm32 by Emscripten and run by the same engine (V8) — in Node, and once in Chrome.
//
//   node Web/FrogletWasmRoute2/compare.mjs [--kernels=control,calls,sort] [--chrome=calls]
//
// Needs: emcc (brew install emscripten), clang, node, the published playground (Release) and a Chromium for the
// browser run. dotnet, emcc and clang are looked up once in a fixed list of directories, not on PATH (tools.mjs);
// FROG_DOTNET, FROG_EMCC and FROG_CLANG give an absolute path instead. Writes results.json next to this file and
// prints a table. Kernels come from the benchmark suite
// (Tools/FrogletBenchmarks/Suite/Kernels); every route must agree on the checksum or the row is marked.

import { execFileSync, spawn } from "node:child_process";
import { createServer } from "node:http";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync, statSync } from "node:fs";
import { dirname, join, extname } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { tmpdir } from "node:os";
import { brotliCompressSync, gzipSync, constants as zlib } from "node:zlib";
import { resolveTool } from "./tools.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const dotnet = resolveTool("dotnet", { override: process.env.FROG_DOTNET, overrideVariable: "FROG_DOTNET" });
const emcc = resolveTool("emcc", { override: process.env.FROG_EMCC, overrideVariable: "FROG_EMCC" });
const clang = resolveTool("clang", { override: process.env.FROG_CLANG, overrideVariable: "FROG_CLANG" });
const node = process.execPath;
const repo = join(here, "..", "..");
const kernelsDir = join(repo, "Tools/FrogletBenchmarks/Suite/Kernels");
const playground = join(repo, "Web/Froglet.Playground.Wasm/bin/Release/net10.0/publish/wwwroot");
const args = new Map(process.argv.slice(2).map(a => { const [k, ...v] = a.replace(/^--/, "").split("="); return [k, v.join("=")]; }));

// Of the suite's 24 kernels, the C backend emits five today (calls, float, nested, record-list, units); the
// others are refused with the codes the suite report lists. float returns a Float, which this Int harness skips.
// `n` sizes the VM run (route 1, about a second); the C runs repeat the kernel `cScale` times more, so that a
// timed run lasts tens of milliseconds — a browser's clock is coarsened to 0.1 ms without cross-origin
// isolation. Times are compared per iteration; checksums are compared at the same n.
const counts = { calls: 40, nested: 3_000, "record-list": 2_560, units: 20_000 };
const cScale = { calls: 1_000, nested: 100, "record-list": 100, units: 1_000 };
const kernels = (args.get("kernels") || "calls,nested,record-list,units").split(",");
const chromeKernel = args.get("chrome") ?? "calls";
const work = mkdtempSync(join(tmpdir(), "froglet-route2-"));

const brotli = bytes => brotliCompressSync(bytes, { params: { [zlib.BROTLI_PARAM_QUALITY]: 11 } }).length;
const sizeOf = file => { const bytes = readFileSync(file); return { raw: bytes.length, br: brotli(bytes), gz: gzipSync(bytes, { level: 9 }).length }; };

// clock_gettime is POSIX: strict C11 hides it in Emscripten's libc unless asked for.
const harness = entry => `#define _POSIX_C_SOURCE 199309L
#include "froglet-rt.h"
#include <stdio.h>
#include <stdlib.h>
#include <time.h>

int64_t ${entry}(int64_t, FrogletStatus *);

int main(int argc, char **argv) {
    long long iterations = argc > 1 ? atoll(argv[1]) : 1;
    int warmups = argc > 2 ? atoi(argv[2]) : 1;
    int repeats = argc > 3 ? atoi(argv[3]) : 5;
    FrogletStatus status = FROGLET_OK;
    volatile int64_t sink = 0;
    for (int warm = 0; warm < warmups; warm++)
        sink = ${entry}(iterations, &status);
    for (int repeat = 0; repeat < repeats; repeat++) {
        struct timespec before, after;
        clock_gettime(CLOCK_MONOTONIC, &before);
        sink = ${entry}(iterations, &status);
        clock_gettime(CLOCK_MONOTONIC, &after);
        printf("elapsed %.6f\\n", (after.tv_sec - before.tv_sec) * 1000.0 + (after.tv_nsec - before.tv_nsec) / 1000000.0);
    }
    printf("checksum %lld\\n", (long long)sink);
    froglet_pool_drain();
    if (status.code != NULL) fprintf(stderr, "%s: %s\\n", status.code, status.message);
    return status.code != NULL;
}
`;

function parse(output) {
    const elapsed = [...output.matchAll(/elapsed ([\d.]+)/g)].map(m => Number(m[1]));
    const checksum = output.match(/checksum (-?\d+)/)?.[1];
    return { best: Math.min(...elapsed), median: elapsed.sort((a, b) => a - b)[elapsed.length >> 1], checksum };
}

// ── Emitter ───────────────────────────────────────────────────────────────
const emitProject = join(here, "EmitC/EmitC.csproj");
execFileSync(dotnet, ["build", emitProject, "-c", "Release", "-v", "q", "-nologo", "-p:SkipNativeEngineBuild=true"], { stdio: "inherit" });
const emitDll = join(here, "EmitC/bin/Release/net10.0/EmitC.dll");

// ── Route 1 runtime ───────────────────────────────────────────────────────
if (!existsSync(join(playground, "froglet-runtime.js"))) {
    console.error(`publish the playground first: DOTNET_ROOT=$HOME/.dotnet $HOME/.dotnet/dotnet publish Web/Froglet.Playground.Wasm -c Release`);
    process.exit(2);
}
const { startFrogletRuntime } = await import(pathToFileURL(join(playground, "froglet-runtime.js")).href);
const route1 = await startFrogletRuntime();

const results = [];
for (const name of kernels) {
    const n = counts[name] ?? 1000;
    const dir = join(work, name);
    mkdirSync(dir, { recursive: true });
    const flet = readFileSync(join(kernelsDir, `${name}.flet`), "utf8");
    try {
        execFileSync(dotnet, [emitDll, join(kernelsDir, `${name}.flet`), String(n), dir], { stdio: ["ignore", "inherit", "pipe"] });
    } catch (error) {
        results.push({ kernel: name, n, refused: String(error.stderr ?? error.message).trim() });
        console.log(`${name}: the C backend refused it — ${String(error.stderr).trim()}`);
        continue;
    }
    const entry = readFileSync(join(dir, "entry.txt"), "utf8").trim();
    writeFileSync(join(dir, "main.c"), harness(entry));
    const sources = ["kernel.c", "froglet-rt.c", "main.c"].map(f => join(dir, f));

    // Route 2: wasm32 through Emscripten, speed build (-O2) and size build (-Oz).
    for (const [flag, out] of [["-O2", "kernel"], ["-Oz", "kernel-oz"]]) {
        execFileSync(emcc, ["-std=c11", flag, "-I", dir, ...sources, "-o", join(dir, `${out}.js`),
            "-sENVIRONMENT=web,node", "-sEXIT_RUNTIME=1", "-sALLOW_MEMORY_GROWTH=1"], { stdio: "inherit" });
    }
    const big = n * (cScale[name] ?? 100);
    const runC = (command, prefix, iterations, repeats) =>
        parse(execFileSync(command, [...prefix, String(iterations), "2", String(repeats)], { encoding: "utf8" }));
    const wasmCheck = runC(node, [join(dir, "kernel.js")], n, 1);
    const wasmRun = runC(node, [join(dir, "kernel.js")], big, 7);
    const wasmOzRun = runC(node, [join(dir, "kernel-oz.js")], big, 7);

    // Native reference: the same C for the host.
    execFileSync(clang, ["-std=c11", "-O2", "-I", dir, ...sources, "-o", join(dir, "native"), "-lm"], { stdio: "inherit" });
    const nativeCheck = runC(join(dir, "native"), [], n, 1);
    const nativeRun = runC(join(dir, "native"), [], big, 7);

    // Route 1: the same program through the VM in mono-wasm (same V8).
    const program = `Int iterationCount = ${n};\n${flet}\nprint(checksum);\n`;
    route1.handle("run", { source: program, maxInstructions: 4e9 });   // warm-up
    const vmTimes = [];
    let vm;
    for (let i = 0; i < 3; i++) {
        vm = route1.handle("run", { source: program, maxInstructions: 4e9 });
        vmTimes.push(vm.timings.runMs);
    }
    const vmChecksum = vm.stdout.trim();

    const agree = wasmCheck.checksum === nativeCheck.checksum && vmChecksum === nativeCheck.checksum &&
        wasmRun.checksum === nativeRun.checksum && wasmOzRun.checksum === nativeRun.checksum;
    const perIteration = (ms, iterations) => ms * 1000 / iterations;
    const row = {
        kernel: name, n, cIterations: big, agree, checksum: nativeCheck.checksum,
        route1VmMs: Math.min(...vmTimes), route1Instructions: vm.instructions, route1ExitCode: vm.exitCode,
        route2WasmO2Ms: wasmRun.best, route2WasmOzMs: wasmOzRun.best, nativeMs: nativeRun.best,
        usPerIteration: {
            route1Vm: perIteration(Math.min(...vmTimes), n),
            route2WasmO2: perIteration(wasmRun.best, big),
            route2WasmOz: perIteration(wasmOzRun.best, big),
            native: perIteration(nativeRun.best, big),
        },
        route2Wasm: sizeOf(join(dir, "kernel.wasm")), route2Glue: sizeOf(join(dir, "kernel.js")),
        route2WasmOz: sizeOf(join(dir, "kernel-oz.wasm")), route2GlueOz: sizeOf(join(dir, "kernel-oz.js")),
        nativeRunChecksum: nativeRun.checksum,
        dir,
    };
    results.push(row);
    const u = row.usPerIteration;
    console.log(`${name.padEnd(11)} µs/iteration: VM/mono-wasm ${u.route1Vm.toFixed(2)} · C→wasm -O2 ${u.route2WasmO2.toFixed(4)} · ` +
        `-Oz ${u.route2WasmOz.toFixed(4)} · native ${u.native.toFixed(4)} · route 2 is ${(u.route1Vm / u.route2WasmO2).toFixed(0)}x route 1 · ` +
        `wasm ${(row.route2Wasm.raw / 1024).toFixed(1)} KiB (${(row.route2Wasm.br / 1024).toFixed(1)} KiB br) + glue ${(row.route2Glue.br / 1024).toFixed(1)} KiB br · checksums ${agree ? "agree" : "DIFFER"}`);
}

// ── One kernel in a Chromium browser ──────────────────────────────────────────────────
const chromeRow = results.find(r => r.kernel === chromeKernel && r.dir);
const browserPath = [process.env.FROG_WASM_BROWSER, "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser"].find(p => p && existsSync(p));
if (chromeRow && browserPath) {
    writeFileSync(join(chromeRow.dir, "index.html"), `<!doctype html><meta charset="utf-8"><title>route 2</title>
<script>var lines = []; var Module = { arguments: ["${chromeRow.cIterations}", "2", "7"], print: t => lines.push(t), onExit: c => { window.exitCode = c; } };</script>
<script src="kernel.js"></script>`);
    const mime = { ".html": "text/html", ".js": "text/javascript", ".wasm": "application/wasm" };
    const server = createServer((req, res) => {
        const file = join(chromeRow.dir, new URL(req.url, "http://x").pathname);
        if (!existsSync(file) || !statSync(file).isFile()) { res.writeHead(404).end(); return; }
        res.writeHead(200, { "Content-Type": mime[extname(file)] ?? "application/octet-stream" }).end(readFileSync(file));
    });
    await new Promise(r => server.listen(0, "127.0.0.1", r));
    const profile = mkdtempSync(join(tmpdir(), "route2-chrome-"));
    const browser = spawn(browserPath, ["--headless=new", "--remote-debugging-port=0", "--no-first-run", `--user-data-dir=${profile}`,
        `http://127.0.0.1:${server.address().port}/index.html`], { stdio: ["ignore", "ignore", "pipe"] });
    const ws = new WebSocket(await new Promise(res => { let b = ""; browser.stderr.on("data", d => { b += d; const m = b.match(/DevTools listening on (ws:\/\/\S+)/); if (m) res(m[1]); }); }));
    await new Promise(r => { ws.onopen = r; });
    let id = 0; const pending = new Map();
    ws.onmessage = e => { const m = JSON.parse(e.data); pending.get(m.id)?.(m.result); pending.delete(m.id); };
    const send = (method, params = {}, sessionId) => new Promise(res => { pending.set(++id, res); ws.send(JSON.stringify({ id, method, params, sessionId })); });
    const { targetInfos } = await send("Target.getTargets");
    const { sessionId } = await send("Target.attachToTarget", { targetId: targetInfos.find(t => t.type === "page").targetId, flatten: true });
    let output = null;
    for (let i = 0; i < 200 && output == null; i++) {
        const r = await send("Runtime.evaluate", { expression: "window.exitCode === undefined ? null : lines.join('\\n')", returnByValue: true }, sessionId);
        output = r?.result?.value ?? null;
        if (output == null) await new Promise(r => setTimeout(r, 100));
    }
    const chrome = output ? parse(output) : null;
    chromeRow.browserWasmO2Ms = chrome?.best ?? null;
    chromeRow.usPerIteration.browserWasmO2 = chrome ? chrome.best * 1000 / chromeRow.cIterations : null;
    chromeRow.browserChecksum = chrome?.checksum ?? null;
    chromeRow.browserAgrees = chrome?.checksum === chromeRow.nativeRunChecksum;
    chromeRow.browser = browserPath.split("/").pop();
    console.log(`${chromeRow.browser} (headless): ${chromeKernel} C→wasm -O2 ${chrome ? (chrome.best * 1000 / chromeRow.cIterations).toFixed(4) + " µs/iteration, checksum " + (chromeRow.browserAgrees ? "agrees" : "DIFFERS") : "did not finish"}`);
    browser.kill("SIGKILL"); server.close(); ws.close();
    // The browser may still be flushing its profile when killed; a leftover temporary folder is harmless.
    await new Promise(r => setTimeout(r, 300));
    try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { }
}

writeFileSync(join(here, "results.json"), JSON.stringify({ date: new Date().toISOString(), loadAverage: (await import("node:os")).loadavg(), results: results.map(({ dir, ...r }) => r) }, null, 2));
try { rmSync(work, { recursive: true, force: true }); } catch { }
console.log(`results written to ${join(here, "results.json")}`);
