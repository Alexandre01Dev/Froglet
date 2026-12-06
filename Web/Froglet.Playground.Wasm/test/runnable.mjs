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
import { cpSync, existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync } from "node:fs";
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
// A package's own symbols (PackageSymbols: the model frog doc reads), answered by the page's own runtime.
const ask = (id, method, line, character, text) => {
    if (text !== undefined)
        lsp({ method: "textDocument/didChange", params: { textDocument: { uri, version: id }, contentChanges: [{ text }] } });
    return lsp({ id, method, params: { textDocument: { uri }, position: { line, character } } }).find(message => message.id === id)?.result;
};
const packageHover = ask(3, "textDocument/hover", 2, 16);
check("hover on a package's function: its signature, doc and page", packageHover?.frogpkg?.signature?.includes("field(name: String, value: String): String") &&
    /quoted/.test(packageHover.frogpkg.doc ?? "") && packageHover.frogpkg.path === "/docs/json/1.0.0/api/json#sym-json.field",
    JSON.stringify(packageHover).slice(0, 400));
const labelsOf = result => (Array.isArray(result) ? result : result?.items ?? []).map(item => item.label);
let items = ask(4, "textDocument/completion", 0, 13, "import json.{");
check("completion inside import json.{…}: the module's exports", ["quote", "field", "decoratedField"].every(name => labelsOf(items).includes(name)), JSON.stringify(labelsOf(items)));
items = ask(5, "textDocument/completion", 0, 9, "import js");
check("completion after import: the packages' modules", labelsOf(items).includes("json") && labelsOf(items).includes("json.format"), JSON.stringify(labelsOf(items)));
items = ask(6, "textDocument/completion", 1, 11, "import json;\nprint(json.)");
check("after json. only the package's names (not the standard library's generic members)",
    labelsOf(items).length > 0 && labelsOf(items).every(label => ["quote", "field", "decoratedField"].includes(label)), JSON.stringify(labelsOf(items).slice(0, 10)));
check("completion after json.: its functions, with signature and doc", labelsOf(items).includes("quote") &&
    (items.items ?? items).find(item => item.label === "quote")?.detail?.includes("quote(value: String)"), JSON.stringify((items?.items ?? items ?? []).slice(0, 3)));
items = ask(7, "textDocument/completion", 1, 3, "import json.{field};\nfie");
check("completion of an imported name", labelsOf(items).includes("field"), JSON.stringify(labelsOf(items).slice(0, 30)));
const help = ask(8, "textDocument/signatureHelp", 1, 17, "import json.{field};\nprint(field(\"a\", ));");
check("signature help in a package call: the label, the argument being typed", help?.signatures?.[0]?.label === "field(name: String, value: String): String" &&
    help.activeParameter === 1, JSON.stringify(help));
const stdHelp = ask(9, "textDocument/signatureHelp", 0, 6, "print();");
check("signature help on the standard library", (stdHelp?.signatures?.length ?? 0) > 0, JSON.stringify(stdHelp).slice(0, 200));
const definition = ask(10, "textDocument/definition", 1, 8, "import json.{field};\nprint(field(\"a\", \"b\"));");
check("definition of a package's function: its documentation page", definition?.[0]?.uri === "frogpkg-docs:/docs/json/1.0.0/api/json#sym-json.field", JSON.stringify(definition));
// Cost of one keystroke's analysis (didChange: parse, compile, diagnostics) and of a completion, in the runtime.
let started = performance.now();
for (let version = 20; version < 40; version++)
    lsp({ method: "textDocument/didChange", params: { textDocument: { uri, version }, contentChanges: [{ text: example + "\n// " + version }] } });
const changeMs = (performance.now() - started) / 20;
started = performance.now();
for (let id = 100; id < 120; id++) ask(id, "textDocument/completion", 1, 3, undefined);
const completeMs = (performance.now() - started) / 20;
console.log(`  language server: ${changeMs.toFixed(1)} ms per analysed change, ${completeMs.toFixed(1)} ms per completion (in the worker, not the page)`);

// The weight budget of the first Run (and Edit: the same files) in Brotli, counted as the registry counts it for the
// Run button (RunHost.FirstRunFiles and the runtime's _framework files). A change that grows it past the budget fails
// here: raise the budget only on purpose, with the reason in the commit.
// 1.95 MB until Froglet.CodeRun (one runner for pages and CI: several files, validation, diagnostics with spans,
// tiers): main measured 1,951,136 B before it, 1,965,864 B with it.
const RUN_BUDGET_BYTES = 1_980_000;
const FIRST_RUN_FILES = ["froglet-runnable.js", "froglet-embed.js", "froglet-code.js", "froglet-code.css", "runtime.html", "runtime-frame.js",
    "froglet-playground.js", "froglet-worker.js", "froglet-runtime.js"];
const sent = file => existsSync(file + ".br") ? statSync(file + ".br").size : existsSync(file) ? statSync(file).size : 0;
let firstRun = FIRST_RUN_FILES.reduce((sum, name) => sum + sent(join(wwwroot, name)), 0);
for (const name of readdirSync(join(wwwroot, "_framework")))
    if (/\.(wasm|js|dat)$/.test(name) && !name.startsWith("Microsoft.DotNet.HotReload")) firstRun += sent(join(wwwroot, "_framework", name));
const editorBytes = sent(join(wwwroot, "froglet-code.js")) + sent(join(wwwroot, "froglet-code.css"));
check(`the first Run stays within its budget (${(RUN_BUDGET_BYTES / 1e6).toFixed(2)} MB in Brotli)`, firstRun <= RUN_BUDGET_BYTES, `${firstRun} B`);
console.log(`  first Run: ${firstRun} B in Brotli (the editor ${editorBytes} B of it); Edit after Run: 0 B; a second page: 0 B (immutable, shared)`);

rmSync(work, { recursive: true, force: true });
console.log(`\nboot ${Math.round(bootMs)} ms · packages loaded in ${Math.round(loadMs)} ms`);
process.exit(failures === 0 ? 0 : 1);
