#!/usr/bin/env node
// Runnable examples under Node, on the published module (the same dotnet.js as in a browser): a package's real
// archives loaded into the playground (checked against their integrity), an example importing them, a tampered
// archive refused, the budgets, and the language server seeing the package.
//
//   node Web/Froglet.Playground.Wasm/test/runnable.mjs [Release|Debug]
//
// It publishes Examples/FrogPackages' text and json with the built frog (Tools/FrogCli, Debug) into a temporary
// folder registry, so the archives are exactly what frog publish sends. Exit 0 when every check passes.

import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const projectDir = join(dirname(fileURLToPath(import.meta.url)), "..");
const repository = join(projectDir, "..", "..");
const config = process.argv[2] ?? "Release";
// FROGLET_WWWROOT: another folder laid out like the published site (a Debug build's _framework beside wwwroot's files).
const wwwroot = process.env.FROGLET_WWWROOT ?? join(projectDir, "bin", config, "net10.0", "publish", "wwwroot");
const frog = join(repository, "Tools", "FrogCli", "bin", "Debug", "net10.0", process.platform === "win32" ? "frog.exe" : "frog");
for (const needed of [join(wwwroot, "froglet-runtime.js"), frog]) {
    if (!existsSync(needed)) {
        console.error(`missing: ${needed} (publish the playground, build Tools/FrogCli)`);
        process.exit(2);
    }
}

let failures = 0;
function check(name, condition, detail) {
    console.log(`${condition ? "ok  " : "FAIL"} ${name}${condition ? "" : ` — ${detail}`}`);
    if (!condition) failures++;
}

// The archives, as frog publish makes them.
const work = mkdtempSync(join(tmpdir(), "froglet-runnable-"));
const registry = join(work, "registry");
const environment = { ...process.env, FROG_HOME: join(work, "home"), FROG_REGISTRY: registry, NO_COLOR: "1" };
cpSync(join(repository, "Examples", "FrogPackages", "libraries"), join(work, "libraries"), { recursive: true });
execFileSync(frog, ["publish", "--plain", "--no-sign"], { cwd: join(work, "libraries", "text"), env: environment, stdio: "pipe" });
execFileSync(frog, ["install", "--plain"], { cwd: join(work, "libraries", "json"), env: environment, stdio: "pipe" });
execFileSync(frog, ["publish", "--plain", "--no-sign"], { cwd: join(work, "libraries", "json"), env: environment, stdio: "pipe" });
function archive(name, version) {
    const index = JSON.parse(readFileSync(join(registry, "packages", name, "index.json"), "utf8"));
    const entry = index.versions.find(item => item.version === version);
    return { name, version, integrity: entry.integrity, archive: readFileSync(join(registry, "packages", name, `${version}.zip`)).toString("base64") };
}
const packages = [archive("json", "1.0.0"), archive("text", "0.1.0")];

const t0 = performance.now();
const { startFrogletRuntime } = await import(pathToFileURL(join(wwwroot, "froglet-runtime.js")).href);
const runtime = await startFrogletRuntime();
const bootMs = performance.now() - t0;

// A tampered archive refuses them all.
const tampered = Buffer.from(packages[1].archive, "base64");
tampered[tampered.length - 40] ^= 0x55;
let answer = runtime.handle("packages", { packages: [packages[0], { ...packages[1], archive: tampered.toString("base64") }] });
check("a tampered archive is refused", answer.ok === false && /integrity of text 0\.1\.0 does not match/.test(answer.error), JSON.stringify(answer));
let r = runtime.handle("run", { source: "import json.{quote};\nprint(quote(\"x\"));" });
check("after a refusal nothing is loaded", r.exitCode === 1, JSON.stringify(r).slice(0, 300));

const loadStart = performance.now();
answer = runtime.handle("packages", { packages });
const loadMs = performance.now() - loadStart;
check("the closure loads", answer.ok === true && answer.packages.length === 2, JSON.stringify(answer));

const example = `import json.{field, decoratedField};
import json.format.{object};
print(object(field("city", "Lyon"), decoratedField("sky", "sunny")));`;
r = runtime.handle("run", { source: example });
check("an example imports the package and its sub-module", r.exitCode === 0 && r.stdout === "{ \"city\": \"Lyon\", \"sky\": \"[sunny]\" }\n",
    JSON.stringify(r).slice(0, 400));
r = runtime.handle("run", { source: "import text.{repeat};\nprint(repeat(\"ab\", 3));" });
check("a dependency of the package is importable too", r.exitCode === 0 && r.stdout === "ababab\n", JSON.stringify(r).slice(0, 300));
r = runtime.handle("compile", { source: "import json.{nothing};" });
check("an unknown import is an error in main.flet", r.exitCode === 1 && r.diagnostics.some(d => d.file === "main.flet" && d.line === 1),
    JSON.stringify(r).slice(0, 400));
r = runtime.handle("run", { source: "import json.{quote};\nwhile (true) { quote(\"x\"); }", maxInstructions: 1_000_000 });
check("the instruction budget stops a loop", r.exitCode === 2 && r.diagnostics.some(d => d.code === "FLET5001"), JSON.stringify(r).slice(0, 300));
r = runtime.handle("run", { source: "import json.{quote};\nvar i = 0;\nwhile (i < 1000) { print(quote(\"0123456789\")); i = i + 1; }", maxOutputChars: 500 });
check("the output cap cuts a flood", r.stdoutTruncated === true && r.stdout.length <= 500, JSON.stringify({ ...r, stdout: r.stdout.length }));

r = runtime.handle("run", { source: "include http;\nimport json.{quote};\nprint(quote(\"x\"));" });
check("an example cannot reach the network (no http module here)", r.exitCode === 1, JSON.stringify(r).slice(0, 300));

// The language server sees the package in the workspace.
const lsp = message => runtime.handle("lsp", { message: { jsonrpc: "2.0", ...message } });
lsp({ id: 1, method: "initialize", params: { capabilities: {} } });
lsp({ method: "initialized", params: {} });
const uri = "file:///frogpkg/example/main.flet";
const opened = lsp({ method: "textDocument/didOpen", params: { textDocument: { uri, languageId: "froglet", version: 1, text: example } } });
const published = opened.find(message => message.method === "textDocument/publishDiagnostics");
check("the language server finds the package (no diagnostics)", published && published.params.diagnostics.length === 0,
    JSON.stringify(published).slice(0, 400));
const hover = lsp({ id: 2, method: "textDocument/hover", params: { textDocument: { uri }, position: { line: 2, character: 1 } } })
    .find(message => message.id === 2);
check("hover works in the package's workspace (print, from std)", JSON.stringify(hover?.result ?? "").includes("print("), JSON.stringify(hover).slice(0, 300));
// Known gap of the language server, not of the workspace: it compiles against the package (no diagnostics above) but
// does not yet answer hover or member completion for a package's own symbols. Reported, not failed.
const packageHover = lsp({ id: 3, method: "textDocument/hover", params: { textDocument: { uri }, position: { line: 2, character: 16 } } })
    .find(message => message.id === 3);
console.log(`note hover on a package's function: ${packageHover?.result ? "answered" : "not answered yet (language server)"}`);

rmSync(work, { recursive: true, force: true });
console.log(`\nboot ${Math.round(bootMs)} ms · packages loaded in ${Math.round(loadMs)} ms`);
process.exit(failures === 0 ? 0 : 1);
