#!/usr/bin/env node
// Smoke test of the published module under Node (the same dotnet.js, no browser):
// compile, run, stdin, a runtime error, the instruction budget and the language server.
//
//   node Web/Froglet.Playground.Wasm/test/smoke.mjs [Release|Debug]
//
// Exit 0 when every check passes. Prints the cold start and the warm run times it saw.

import { existsSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const projectDir = join(dirname(fileURLToPath(import.meta.url)), "..");
const config = process.argv[2] ?? "Release";
const wwwroot = join(projectDir, "bin", config, "net10.0", "publish", "wwwroot");
if (!existsSync(join(wwwroot, "froglet-runtime.js"))) {
    console.error(`not published: ${wwwroot}`);
    process.exit(2);
}

const t0 = performance.now();
const { startFrogletRuntime } = await import(pathToFileURL(join(wwwroot, "froglet-runtime.js")).href);
const runtime = await startFrogletRuntime();
const coldMs = performance.now() - t0;

let failures = 0;
function check(name, condition, detail) {
    console.log(`${condition ? "ok  " : "FAIL"} ${name}${condition ? "" : ` — ${detail}`}`);
    if (!condition) failures++;
}

const hello = `fun square(n: Int): Int { return n * n; }
print("bonjour", square(7));`;

let r = runtime.handle("run", { source: hello });
check("run prints", r.exitCode === 0 && r.stdout === "bonjour 49\n", JSON.stringify(r));

r = runtime.handle("compile", { source: "var x = ;" });
check("compile error is reported", r.exitCode === 1 && r.diagnostics.length > 0 && r.diagnostics[0].line === 1,
    JSON.stringify(r));

r = runtime.handle("run", {
    source: `var total = 0;
var line = readLine();
while (line != null) { total = total + line.length; line = readLine(); }
print(total);`,
    stdin: "ab\ncde\n",
});
check("stdin through readLine()", r.exitCode === 0 && r.stdout === "5\n", JSON.stringify(r));

r = runtime.handle("run", { source: `List xs = [1, 2];\nprint(xs[5]);` });
check("runtime error has exit code 2", r.exitCode === 2 && r.diagnostics.some(d => d.phase === "runtime"),
    JSON.stringify(r));

r = runtime.handle("run", { source: "while (true) { }", maxInstructions: 2_000_000 });
check("instruction budget stops a loop", r.exitCode === 2 && r.diagnostics.some(d => d.code === "FLET5001"),
    JSON.stringify(r));

const lsp = message => runtime.handle("lsp", { message: { jsonrpc: "2.0", ...message } });
let answer = lsp({ id: 1, method: "initialize", params: { capabilities: {} } });
check("lsp initialize", answer[0]?.result?.capabilities?.completionProvider != null, JSON.stringify(answer));
answer = lsp({
    method: "textDocument/didOpen",
    params: { textDocument: { uri: "file:///main.flet", languageId: "froglet", version: 1, text: "var a = 1;\nprint(b);\n" } },
});
const published = answer.find(m => m.method === "textDocument/publishDiagnostics");
check("lsp publishes diagnostics", published?.params?.diagnostics?.length > 0, JSON.stringify(answer));
answer = lsp({ id: 2, method: "textDocument/completion", params: { textDocument: { uri: "file:///main.flet" }, position: { line: 1, character: 2 } } });
const labels = answer[0]?.result?.items?.map(i => i.label) ?? [];
check("lsp completion offers print and readLine", labels.includes("print") && labels.includes("readLine"), labels.slice(0, 20).join(","));
answer = lsp({ id: 3, method: "textDocument/hover", params: { textDocument: { uri: "file:///main.flet" }, position: { line: 1, character: 2 } } });
check("lsp hover", typeof answer[0]?.result?.contents?.value === "string", JSON.stringify(answer));
answer = lsp({ id: 4, method: "textDocument/semanticTokens/full", params: { textDocument: { uri: "file:///main.flet" } } });
check("lsp semantic tokens", (answer[0]?.result?.data?.length ?? 0) % 5 === 0 && answer[0].result.data.length > 0, JSON.stringify(answer));

// Every example of the site behaves as announced (the infinite loop: under a small budget,
// since no clock stops it here).
const { examples } = await import(pathToFileURL(join(wwwroot, "examples.js")).href);
for (const example of examples) {
    const looping = example.exitCode === 124;
    r = runtime.handle("run", { source: example.source, stdin: example.stdin ?? null, maxInstructions: looping ? 1_000_000 : 0 });
    const expected = looping ? 2 : example.exitCode;
    check(`example "${example.id}" exits with ${expected}`, r.exitCode === expected,
        `${r.exitCode}: ${r.diagnostics.map(d => `${d.line}:${d.column} ${d.code} ${d.message}`).join(" | ")}`);
}

// The integration page's exercise: learner code + hidden harness, checked on stdout.
r = runtime.handle("run", {
    source: `fun doubler(liste: List): List {
    List resultat = [];
    for (x in liste) {
        resultat.add(x * 2);
    }
    return resultat;
}
print(doubler([1, 2, 3]));
print(doubler([]));
print(doubler([-4, 10]));
`,
});
check("exercise harness output", r.stdout === "[2, 4, 6]\n[]\n[-8, 20]\n", JSON.stringify(r.stdout) + " " + JSON.stringify(r.diagnostics));

// Warm timings: the same program again, several times.
const warm = [];
for (let i = 0; i < 10; i++) {
    const start = performance.now();
    runtime.handle("run", { source: hello });
    warm.push(performance.now() - start);
}
warm.sort((a, b) => a - b);
console.log(`cold start ${coldMs.toFixed(0)} ms (runtime boot ${runtime.bootMs.toFixed(0)} ms); ` +
    `warm run median ${warm[5].toFixed(2)} ms, best ${warm[0].toFixed(2)} ms`);

process.exit(failures === 0 ? 0 : 1);
