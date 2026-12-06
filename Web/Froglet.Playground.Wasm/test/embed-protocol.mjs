#!/usr/bin/env node
// froglet-embed/2, the protocol between a host page and the frame that runs Froglet code
// (Docs/froglet/embed-protocol.md): its parser, on the messages each side may send, on the ones it must drop, and on
// seeded random input (every message a frame receives is untrusted). Needs nothing built.
//
//   node Web/Froglet.Playground.Wasm/test/embed-protocol.mjs [seed]

import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const wwwroot = join(dirname(fileURLToPath(import.meta.url)), "..", "wwwroot");
const {
    PROTOCOL, LIMITS, SURFACES, message, parseHostToRuntime, parseRuntimeToHost,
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

check("the protocol is versioned", PROTOCOL === "froglet-embed/2");
check("console is the only surface today", SURFACES.length === 1 && SURFACES[0] === "console");

let parsed = parseHostToRuntime(message("init", { package: { name: "json", version: "1.0.0" }, surfaces: ["console"] }));
check("init with a package", parsed?.type === "init" && parsed.package.name === "json" && parsed.surfaces[0] === "console", show(parsed));
parsed = parseHostToRuntime(message("init", {}));
check("init without a package runs plain Froglet on the console", parsed?.package === null && parsed.surfaces[0] === "console", show(parsed));
parsed = parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "print(1);" } }));
check("run", parsed?.type === "run" && parsed.files["main.flet"] === "print(1);" && parsed.stdin === null && parsed.trace === false, show(parsed));
parsed = parseHostToRuntime(message("run", { runId: "r2", files: { "main.flet": "" }, trace: true }));
check("run with a trace of values", parsed?.trace === true, show(parsed));
parsed = parseHostToRuntime(message("run", { runId: "r2", files: { "main.flet": "" }, trace: "yes" }));
check("a trace is asked with true only", parsed?.trace === false, show(parsed));
parsed = parseHostToRuntime(message("stop", {}));
check("stop without a run id stops whatever runs", parsed?.type === "stop" && parsed.runId === null, show(parsed));
parsed = parseHostToRuntime(message("lsp", { requestId: "h1", message: { jsonrpc: "2.0", id: 1, method: "initialize" } }));
check("lsp", parsed?.type === "lsp" && parsed.message.method === "initialize", show(parsed));

// /2: several files, input, declared capabilities, a budget.
parsed = parseHostToRuntime(message("run", {
    runId: "r3", files: { "main.flet": "import util.{twice};\nprint(twice(readLine()));", "util.flet": "export fun twice(x) { return x + x; }", "_a9.flet": "" },
    stdin: "ab\n", caps: ["net", "fs", "net"], budget: 5000,
}));
check("run with modules, input, capabilities and a budget", parsed?.type === "run" && Object.keys(parsed.files).length === 3 &&
    parsed.files["util.flet"].startsWith("export") && parsed.stdin === "ab\n" && parsed.caps.join() === "net,fs" && parsed.budget === 5000, show(parsed));
parsed = parseHostToRuntime(message("run", { runId: "r4", files: { "main.flet": "" } }));
check("no capability and the runner's budget by default", parsed?.caps.length === 0 && parsed.budget === 0, show(parsed));
parsed = parseHostToRuntime({ protocol: "froglet-embed/1", type: "run", runId: "r5", files: { "main.flet": "print(1);" } });
check("a /1 message is a /2 message", parsed?.type === "run" && parsed.files["main.flet"] === "print(1);", show(parsed));
parsed = parseHostToRuntime({ protocol: "froglet-embed/1", type: "init" });
check("init says which protocol the host speaks", parsed?.protocol === "froglet-embed/1" &&
    parseHostToRuntime(message("init", {}))?.protocol === PROTOCOL, show(parsed));
check("the frame answers a /1 host in /1", message("event", { runId: "r1", kind: "started" }, "froglet-embed/1").protocol === "froglet-embed/1" &&
    parseRuntimeToHost(message("event", { runId: "r1", kind: "started" }, "froglet-embed/1"))?.kind === "started");
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "diagnostics", diagnostics: [
    { code: "FLET1301", message: "m", severity: "error", file: "util.flet", phase: "compile", line: 2, column: 3 },
    { code: "FLET2002", message: "m", file: "", phase: "<b>", line: 1, column: 1 }] }));
check("a diagnostic says its file and phase", parsed?.diagnostics[0].file === "util.flet" && parsed.diagnostics[0].phase === "compile" &&
    parsed.diagnostics[1].file === "main.flet" && parsed.diagnostics[1].phase === null, show(parsed));
for (const reason of ["invalid", "not-runnable"]) {
    parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "exit", code: reason === "invalid" ? 65 : 69, reason }));
    check(`exit reason ${reason}`, parsed?.reason === reason, show(parsed));
}
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "exit", code: 0, reason: "<b>" }));
check("an unknown exit reason is dropped, not the exit", parsed?.kind === "exit" && parsed.reason === null, show(parsed));

parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "stdout", text: "hi\n", truncated: true }));
check("stdout event", parsed?.kind === "stdout" && parsed.text === "hi\n" && parsed.truncated === true, show(parsed));
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "exit", code: 124, wallMs: 5001, reason: "timeout" }));
check("exit event", parsed?.code === 124 && parsed.reason === "timeout", show(parsed));
parsed = parseRuntimeToHost(message("status", { state: "loaded", packages: ["json 1.0.0"], ms: 812 }));
check("status", parsed?.state === "loaded" && parsed.ms === 812 && parsed.packages[0] === "json 1.0.0", show(parsed));
const traced = { line: 2, name: "i", count: 10, last: "9", values: ["0", "1"], more: true };
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "values", values: [traced, { ...traced, name: null, line: 3 }], truncated: false }));
check("values event", parsed?.kind === "values" && parsed.values.length === 2 && parsed.values[0].name === "i" &&
    parsed.values[0].count === 10 && parsed.values[0].more === true && parsed.values[1].name === null && parsed.truncated === false, show(parsed));
check("the editor frame's messages are gone", parseHostToRuntime(message("change", { source: "x" })) === null &&
    parseRuntimeToHost(message("height", { height: 10 })) === null);

// ── What is dropped ─────────────────────────────────────────────────────────

const dropped = [
    ["no protocol", parseHostToRuntime({ type: "run", runId: "r1", files: { "main.flet": "" } })],
    ["another protocol version", parseHostToRuntime({ protocol: "froglet-embed/3", type: "stop" })],
    ["an unknown type", parseHostToRuntime(message("eval", { code: "alert(1)" }))],
    ["a run id with markup", parseHostToRuntime(message("run", { runId: "<img src=x>", files: { "main.flet": "" } }))],
    ["a run id too long", parseHostToRuntime(message("run", { runId: "r".repeat(65), files: { "main.flet": "" } }))],
    ["a file name with a path", parseHostToRuntime(message("run", { runId: "r1", files: { "../main.flet": "" } }))],
    ["files without main.flet", parseHostToRuntime(message("run", { runId: "r1", files: { "other.flet": "" } }))],
    ...["Util.flet", "util.flet.flet", "a-b.flet", "1util.flet", "util.txt", "con.flet", "lpt1.flet", "dir/util.flet", "u\\v.flet", `${"a".repeat(65)}.flet`]
        .map(name => [`a module named ${JSON.stringify(name)}`, parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "", [name]: "" } }))]),
    ["more files than allowed", parseHostToRuntime(message("run", { runId: "r1", files: Object.fromEntries(
        Array.from({ length: LIMITS.maxFiles + 1 }, (_, index) => [index === 0 ? "main.flet" : `m${index}.flet`, ""])) }))],
    ["files over the total", parseHostToRuntime(message("run", { runId: "r1", files: Object.fromEntries(
        Array.from({ length: 5 }, (_, index) => [index === 0 ? "main.flet" : `m${index}.flet`, "x".repeat(LIMITS.maxSourceChars)])) }))],
    ["an input over the limit", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "" }, stdin: "x".repeat(LIMITS.maxStdinChars + 1) }))],
    ["an input that is not text", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "" }, stdin: 3 }))],
    ["capabilities that are not a list", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "" }, caps: "net" }))],
    ["a capability with markup", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "" }, caps: ["<b>"] }))],
    ["too many capabilities", parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "" }, caps: Array.from({ length: LIMITS.maxCapabilities + 1 }, (_, i) => `c${i}`) }))],
    ...[-1, 0.5, LIMITS.maxBudget + 1, "100", NaN, Infinity].map(budget =>
        [`a budget of ${String(budget)}`, parseHostToRuntime(message("run", { runId: "r1", files: { "main.flet": "" }, budget }))]),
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
    ["values that are not a list", parseRuntimeToHost(message("event", { runId: "r1", kind: "values", values: "x = 1" }))],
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
// One traced value that does not fit is dropped; the others stay.
const bad = [
    ["a line that is not a positive integer", { ...traced, line: 0 }],
    ["a line past the limit", { ...traced, line: LIMITS.maxLine + 1 }],
    ["a name with markup", { ...traced, name: "<img src=x>" }],
    ["a name that is not text", { ...traced, name: 7 }],
    ["a count of zero", { ...traced, count: 0 }],
    ["a count that is not an integer", { ...traced, count: 1.5 }],
    ["a last value too long", { ...traced, last: "x".repeat(LIMITS.maxValueChars + 1) }],
    ["a last value that is not text", { ...traced, last: { toString: "x" } }],
    ["too many values", { ...traced, values: Array(LIMITS.maxTraceValues + 1).fill("1") }],
    ["a value too long", { ...traced, values: ["x".repeat(LIMITS.maxValueChars + 1)] }],
    ["a value that is not text", { ...traced, values: [1] }],
];
for (const [name, entry] of bad) {
    parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "values", values: [traced, entry] }));
    check(`traced value dropped: ${name}`, parsed?.values.length === 1 && parsed.values[0].line === traced.line, show(parsed));
}
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "values", values: Array(LIMITS.maxTraceEntries + 5).fill(traced) }));
check("values are capped, and say so", parsed?.values.length === LIMITS.maxTraceEntries && parsed.truncated === true, show(parsed?.values.length));
parsed = parseRuntimeToHost(message("event", { runId: "r1", kind: "values", values: [{ ...traced, extra: "<b>", values: ["a"] }] }));
check("a traced value keeps only its fields", parsed && Object.keys(parsed.values[0]).sort((a, b) => a.localeCompare(b)).join() === "count,last,line,more,name,values", show(parsed));

check("message() cannot be told another protocol", message("run", { protocol: "x", type: "eval" }).protocol === PROTOCOL &&
    message("run", { type: "eval" }).type === "run" && message("run", {}, "froglet-embed/9").protocol === PROTOCOL);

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
    "text", "code", "diagnostics", "message", "messages", "jsonrpc", "height", "stdin", "state", "__proto__", "constructor", "main.flet",
    "trace", "values", "line", "count", "last", "more", "truncated", "caps", "budget", "util.flet", "Util.flet", "con.flet", "file", "phase", "reason"];
const TYPES = ["init", "run", "stop", "lsp", "ready", "status", "event", "change", "height", "set", "markers", "eval", ""];
const KINDS = ["started", "stdout", "stderr", "values", "diagnostics", "exit", "html"];
function value(depth) {
    switch (Math.floor(random() * (depth > 3 ? 6 : 9))) {
        case 0: return null;
        case 1: return undefined;
        case 2: return random() < 0.5;
        case 3: return pick([0, -1, 1.5, Number.NaN, Infinity, 1e308, 2 ** 53, 124]);
        case 4: return pick(["", "r1", "main.flet", "console", "2.0", PROTOCOL, "<script>", "x".repeat(Math.floor(random() * 3) * 40000)]);
        case 5: return String.fromCharCode(...Array.from({ length: Math.floor(random() * 12) }, () => Math.floor(random() * 0xffff)));
        case 6: return Array.from({ length: Math.floor(random() * 4) }, () => value(depth + 1));
        default: {
            const object = {};
            for (let index = Math.floor(random() * 6); index > 0; index--) object[pick(KEYS)] = value(depth + 1);
            if (random() < 0.7) object.protocol = PROTOCOL;
            if (random() < 0.8) object.type = pick(TYPES);
            if (random() < 0.3) object.kind = pick(KINDS);
            if (random() < 0.2) object.values = Array.from({ length: Math.floor(random() * 4) }, () => random() < 0.5 ? value(depth + 1) :
                { line: pick([1, 2, 0, -1, 1.5, 1e7]), name: pick([null, "i", "<b>", 3, "_x9"]), count: pick([1, 10, 0, Number.NaN, 2 ** 60]),
                  last: pick(["1", "", "x".repeat(70), 5]), values: pick([[], ["0"], [1], "x", Array(60).fill("1")]), more: pick([true, "yes"]) });
            return object;
        }
    }
}
const ID = /^[A-Za-z0-9_-]{1,64}$/;
const parsers = { parseHostToRuntime, parseRuntimeToHost };
const VARIABLE = /^[A-Za-z_][A-Za-z0-9_]{0,127}$/;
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
            const texts = Object.values(result.files);
            check(`${name}: main.flet and modules within the limits`, names.includes("main.flet") && names.length <= LIMITS.maxFiles &&
                names.every(file => /^[a-z_][a-z0-9_]{0,63}\.flet$/.test(file) && !/^(con|prn|aux|nul|com[0-9]|lpt[0-9])\.flet$/.test(file)) &&
                texts.every(text => typeof text === "string" && text.length <= LIMITS.maxSourceChars) &&
                texts.reduce((sum, text) => sum + text.length, 0) <= LIMITS.maxTotalChars, show(result));
        }
        if (result.caps)
            check(`${name}: capabilities are names`, result.caps.length <= LIMITS.maxCapabilities && result.caps.every(cap => /^[a-z][a-z0-9-]{0,31}$/.test(cap)), show(result));
        if (result.budget !== undefined)
            check(`${name}: a budget within the limit`, Number.isSafeInteger(result.budget) && result.budget >= 0 && result.budget <= LIMITS.maxBudget, show(result));
        if (typeof result.text === "string")
            check(`${name}: text capped`, result.text.length <= LIMITS.maxTextChars);
        if (typeof result.source === "string")
            check(`${name}: source capped`, result.source.length <= LIMITS.maxSourceChars);
        if (result.surfaces)
            check(`${name}: known surfaces only`, result.surfaces.every(item => SURFACES.includes(item)), show(result));
        if (result.values) {
            check(`${name}: values capped`, result.values.length <= LIMITS.maxTraceEntries, show(result.values.length));
            for (const entry of result.values) {
                check(`${name}: a traced value is checked`, Number.isInteger(entry.line) && entry.line >= 1 && entry.line <= LIMITS.maxLine &&
                    (entry.name === null || VARIABLE.test(entry.name)) && Number.isSafeInteger(entry.count) && entry.count >= 1 &&
                    typeof entry.last === "string" && entry.last.length <= LIMITS.maxValueChars &&
                    entry.values.length <= LIMITS.maxTraceValues && entry.values.every(item => typeof item === "string" && item.length <= LIMITS.maxValueChars) &&
                    typeof entry.more === "boolean", show(entry));
            }
        }
        if (result.trace !== undefined)
            check(`${name}: trace is a boolean`, typeof result.trace === "boolean", show(result));
        if (result.package)
            check(`${name}: package names are plain`, /^[a-z][a-z0-9_-]*$/.test(result.package.name) && !result.package.version.includes("/"), show(result));
    }
}
check("the random input reaches the accepting paths", accepted > 100, String(accepted));

console.log(`${failures === 0 ? "ok" : "FAIL"} embed protocol: ${checks} checks, ${ROUNDS} random messages (seed ${seed}), ${accepted} accepted`);
process.exit(failures === 0 ? 0 : 1);
