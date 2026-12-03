#!/usr/bin/env node
// froglet-embed/1, the protocol between a host page and the frames that run or edit Froglet code
// (Docs/froglet/embed-protocol.md): its parser, on the messages each side may send, on the ones it must drop, and on
// seeded random input (every message a frame receives is untrusted). Needs nothing built.
//
//   node Web/Froglet.Playground.Wasm/test/embed-protocol.mjs [seed]

import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const wwwroot = join(dirname(fileURLToPath(import.meta.url)), "..", "wwwroot");
const {
    PROTOCOL, LIMITS, SURFACES, message, parseHostToRuntime, parseRuntimeToHost, parseHostToEditor, parseEditorToHost,
} = await import(pathToFileURL(join(wwwroot, "froglet-embed.js")).href);

let failures = 0;
let checks = 0;
function check(name, condition, detail = "") {
    checks++;
    if (!condition) {
        failures++;
        console.log(`FAIL ${name}${detail ? ` — ${detail}` : ""}`);
    }
}
const show = value => JSON.stringify(value)?.slice(0, 200);

// ── What each side may send ─────────────────────────────────────────────────

check("the protocol is versioned", PROTOCOL === "froglet-embed/1");
check("console is the only surface today", SURFACES.length === 1 && SURFACES[0] === "console");

let parsed = parseHostToRuntime(message("init", { package: { name: "json", version: "1.0.0" }, surfaces: ["console"] }));
check("init with a package", parsed?.type === "init" && parsed.package.name === "json" && parsed.surfaces[0] === "console", show(parsed));
parsed = parseHostToRuntime(message("init", {}));
check("init without a package runs plain Froglet on the console", parsed?.package === null && parsed.surfaces[0] === "console", show(parsed));
parsed = parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "print(1);" } }));
check("run", parsed?.type === "run" && parsed.files["main.flet"] === "print(1);" && parsed.stdin === null, show(parsed));
parsed = parseHostToRuntime(message("stop", {}));
check("stop without a run id stops whatever runs", parsed?.type === "stop" && parsed.runId === null, show(parsed));
parsed = parseHostToRuntime(message("lsp", { requestId: "h1", message: { jsonrpc: "2.0", id: 1, method: "initialize" } }));
check("lsp", parsed?.type === "lsp" && parsed.message.method === "initialize", show(parsed));

parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "stdout", text: "hi\n", truncated: true }));
check("stdout event", parsed?.kind === "stdout" && parsed.text === "hi\n" && parsed.truncated === true, show(parsed));
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "exit", code: 124, wallMs: 5001, reason: "timeout" }));
check("exit event", parsed?.code === 124 && parsed.reason === "timeout", show(parsed));
parsed = parseRuntimeToHost(message("status", { state: "loaded", packages: ["json 1.0.0"], ms: 812 }));
check("status", parsed?.state === "loaded" && parsed.ms === 812 && parsed.packages[0] === "json 1.0.0", show(parsed));
parsed = parseEditorToHost(message("change", { source: "x" }));
check("editor change", parsed?.type === "change" && parsed.source === "x", show(parsed));
parsed = parseHostToEditor(message("init", { source: "x", theme: "dark", language: true }));
check("editor init", parsed?.theme === "dark" && parsed.language === true, show(parsed));

// ── What is dropped ─────────────────────────────────────────────────────────

const dropped = [
    ["no protocol", parseHostToRuntime({ type: "run", runId: "r1", files: { "main.flet": "" } })],
    ["another protocol version", parseHostToRuntime({ protocol: "froglet-embed/2", type: "stop" })],
    ["an unknown type", parseHostToRuntime(message("eval", { code: "alert(1)" }))],
    ["a run id with markup", parseHostToRuntime(message("run", { runId: "<img src=x>", files: { "main.flet": "" } }))],
    ["a run id too long", parseHostToRuntime(message("run", { runId: "r".repeat(65), files: { "main.flet": "" } }))],
    ["a file other than main.flet", parseHostToRuntime(message("run", { runId: "r1", files: { "../main.flet": "" } }))],
    ["two files", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "", "other.flet": "" } }))],
    ["a __proto__ file", parseHostToRuntime(message("run", { runId: "r1", files: JSON.parse('{"__proto__": "x"}') }))],
    ["a source over the limit", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "x".repeat(LIMITS.maxSourceChars + 1) } }))],
    ["a source that is not text", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": 42 } }))],
    ["an unknown surface", parseHostToRuntime(message("init", { surfaces: ["preview"] }))],
    ["a package name with a slash", parseHostToRuntime(message("init", { package: { name: "../x", version: "1.0.0" } }))],
    ["a package version with a slash", parseHostToRuntime(message("init", { package: { name: "json", version: "1/../../x" } }))],
    ["an LSP message that is not JSON-RPC 2.0", parseHostToRuntime(message("lsp", { requestId: "h1", message: { id: 1 } }))],
    ["an LSP message too large", parseHostToRuntime(message("lsp", { requestId: "h1", message: { jsonrpc: "2.0", big: "x".repeat(LIMITS.maxMessageChars) } }))],
    ["an event with an unknown kind", parseRuntimeToHost(message("event", { runId: "r1", kind: "html", html: "<b>" }))],
    ["an exit without an integer code", parseRuntimeToHost(message("event", { runId: "r1", kind: "exit", code: "0" }))],
    ["a status with an unknown state", parseRuntimeToHost(message("status", { state: "navigate", url: "https://example.com" }))],
    ["an editor height that is not a number", parseEditorToHost(message("height", { height: "1e9px" }))],
    ["an editor source over the limit", parseEditorToHost(message("change", { source: "x".repeat(LIMITS.maxSourceChars + 1) }))],
];
for (const [name, result] of dropped)
    check(`dropped: ${name}`, result === null, show(result));

parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "stdout", text: "x".repeat(LIMITS.maxTextChars * 2) }));
check("text is capped", parsed?.text.length === LIMITS.maxTextChars, String(parsed?.text.length));
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "diagnostics", diagnostics: Array(1000).fill({ code: "E", line: 1 }) }));
check("diagnostics are capped", parsed?.diagnostics.length === LIMITS.maxDiagnostics, String(parsed?.diagnostics.length));
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "diagnostics", diagnostics: [{ code: "E", message: 7, line: -4, column: 1e12, severity: "<b>" }] }));
check("diagnostics keep only checked fields", parsed?.diagnostics[0].line === 0 && parsed.diagnostics[0].column === 0 &&
    parsed.diagnostics[0].message === "" && parsed.diagnostics[0].severity === "error", show(parsed));
check("message() cannot be told another protocol", message("run", { protocol: "x", type: "eval" }).protocol === PROTOCOL &&
    message("run", { type: "eval" }).type === "run");

// ── Seeded random input: never a throw, and whatever parses is within the limits ─────────────────────────

const seed = Number(process.argv[2] ?? 20261203);
let state = seed >>> 0;
const random = () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
};
const pick = items => items[Math.floor(random() * items.length)];
const KEYS = ["protocol", "type", "runId", "requestId", "files", "source", "package", "name", "version", "surfaces", "kind",
    "text", "code", "diagnostics", "message", "messages", "jsonrpc", "height", "stdin", "state", "__proto__", "constructor", "main.flet"];
const TYPES = ["init", "run", "stop", "lsp", "ready", "status", "event", "change", "height", "set", "markers", "eval", ""];
function value(depth) {
    switch (Math.floor(random() * (depth > 3 ? 6 : 9))) {
        case 0: return null;
        case 1: return undefined;
        case 2: return random() < 0.5;
        case 3: return pick([0, -1, 1.5, NaN, Infinity, 1e308, 2 ** 53, 124]);
        case 4: return pick(["", "r1", "main.flet", "console", "2.0", PROTOCOL, "<script>", "x".repeat(Math.floor(random() * 3) * 40000)]);
        case 5: return String.fromCharCode(...Array.from({ length: Math.floor(random() * 12) }, () => Math.floor(random() * 0xffff)));
        case 6: return Array.from({ length: Math.floor(random() * 4) }, () => value(depth + 1));
        default: {
            const object = {};
            for (let index = Math.floor(random() * 6); index > 0; index--) object[pick(KEYS)] = value(depth + 1);
            if (random() < 0.7) object.protocol = PROTOCOL;
            if (random() < 0.8) object.type = pick(TYPES);
            return object;
        }
    }
}
const ID = /^[A-Za-z0-9_-]{1,64}$/;
const parsers = { parseHostToRuntime, parseRuntimeToHost, parseHostToEditor, parseEditorToHost };
let accepted = 0;
const ROUNDS = 30_000;
for (let round = 0; round < ROUNDS; round++) {
    const input = value(0);
    for (const [name, parse] of Object.entries(parsers)) {
        let result;
        try {
            result = parse(input);
        } catch (error) {
            check(`${name} never throws (seed ${seed}, round ${round})`, false, `${error} on ${show(input)}`);
            continue;
        }
        if (result === null) continue;
        accepted++;
        if (result.runId !== undefined && result.runId !== null)
            check(`${name}: run ids are plain`, ID.test(result.runId), show(result));
        if (result.files) {
            const names = Object.keys(result.files);
            check(`${name}: only main.flet`, names.length === 1 && names[0] === "main.flet" &&
                typeof result.files["main.flet"] === "string" && result.files["main.flet"].length <= LIMITS.maxSourceChars, show(result));
        }
        if (typeof result.text === "string")
            check(`${name}: text capped`, result.text.length <= LIMITS.maxTextChars);
        if (typeof result.source === "string")
            check(`${name}: source capped`, result.source.length <= LIMITS.maxSourceChars);
        if (result.surfaces)
            check(`${name}: known surfaces only`, result.surfaces.every(item => SURFACES.includes(item)), show(result));
        if (result.package)
            check(`${name}: package names are plain`, /^[a-z][a-z0-9_-]*$/.test(result.package.name) && !result.package.version.includes("/"), show(result));
    }
}
check("the random input reaches the accepting paths", accepted > 100, String(accepted));

console.log(`${failures === 0 ? "ok" : "FAIL"} embed protocol: ${checks} checks, ${ROUNDS} random messages (seed ${seed}), ${accepted} accepted`);
process.exit(failures === 0 ? 0 : 1);
