// The embed protocol, froglet-embed/2: what a host page and the frame that runs Froglet code say to each other
// with postMessage. Docs/froglet/embed-protocol.md is its specification; this module is its only parser, used
// by both sides, so a message one side accepts is a message the other side could have sent.
//
// Every message is a plain object { protocol: "froglet-embed/2", type, ... }. A message that does not parse is
// dropped without an answer. Nothing a message carries is ever turned into markup or a URL by either side.
//
// /2 is /1 with several files, declared capabilities and a budget on run, the file and phase of a diagnostic, and
// the exit reasons "invalid" and "not-runnable". Every /1 message is a /2 message; a frame answers in the protocol
// its host's init used, so a host page still on /1 (a cached copy) keeps understanding it.

export const PROTOCOL = "froglet-embed/2";

/** The versions this parser reads: every /1 message is also a /2 message. */
export const PROTOCOLS = Object.freeze(["froglet-embed/1", PROTOCOL]);

/** The output surfaces this version knows. A later one (a live preview) is added here and in the host. */
export const SURFACES = Object.freeze(["console"]);

/** The same limits as Froglet.CodeRun's (CodeRunLimits): what a page sends is what CI checked. */
export const LIMITS = Object.freeze({
    maxSourceChars: 64 * 1024,
    maxFiles: 16,
    maxTotalChars: 256 * 1024,
    maxStdinChars: 64 * 1024,
    maxCapabilities: 16,
    maxBudget: 100_000_000,
    maxIdChars: 64,
    maxMessageChars: 256 * 1024,
    maxDiagnostics: 200,
    maxTextChars: 64 * 1024,
    maxTraceEntries: 400,
    maxTraceValues: 50,
    maxValueChars: 64,
    maxLine: 1_000_000,
});

const ID = /^[A-Za-z0-9_-]{1,64}$/;
const NAME = /^[a-z][a-z0-9_-]{0,63}$/;
const VERSION = /^[0-9A-Za-z.+-]{1,64}$/;
// A module name, as CodeRunValidation.IsValidFileName: no folder, no dot, no upper case, no Windows device name.
const FILE = /^[a-z_][a-z0-9_]{0,63}\.flet$/;
const DEVICE = /^(con|prn|aux|nul|com[0-9]|lpt[0-9])\.flet$/;
const CAPABILITY = /^[a-z][a-z0-9-]{0,31}$/;
const VARIABLE = /^[A-Za-z_][A-Za-z0-9_]{0,127}$/;
const PHASES = ["compile", "runtime", "host"];
const EXIT_REASONS = ["timeout", "stopped", "cancelled", "failed", "invalid", "not-runnable"];

function isObject(value) {
    return value !== null && typeof value === "object" && !Array.isArray(value);
}

function id(value) {
    return typeof value === "string" && ID.test(value) ? value : null;
}

function text(value, max) {
    return typeof value === "string" ? value.slice(0, max) : null;
}

/** files: { "main.flet": source, "util.flet": source, … }: main.flet runs, the others are its modules. */
function files(value) {
    if (!isObject(value)) return null;
    const names = Object.keys(value);
    if (names.length === 0 || names.length > LIMITS.maxFiles || !names.includes("main.flet")) return null;
    const result = {};
    let total = 0;
    for (const name of names) {
        if (!FILE.test(name) || DEVICE.test(name) || typeof value[name] !== "string" || value[name].length > LIMITS.maxSourceChars)
            return null;
        total += value[name].length;
        result[name] = value[name];
    }
    return total <= LIMITS.maxTotalChars ? result : null;
}

/** caps: the capabilities the example declares, names only; which ones a run gives is the runner's decision. */
function capabilities(value) {
    if (value === undefined || value === null) return [];
    if (!Array.isArray(value) || value.length > LIMITS.maxCapabilities) return null;
    const result = [];
    for (const item of value) {
        if (typeof item !== "string" || !CAPABILITY.test(item)) return null;
        if (!result.includes(item)) result.push(item);
    }
    return result;
}

/** budget: VM instructions, a positive integer up to LIMITS.maxBudget; absent is the runner's default. */
function budget(value) {
    if (value === undefined || value === null) return 0;
    return Number.isSafeInteger(value) && value > 0 && value <= LIMITS.maxBudget ? value : null;
}

function surfaces(value) {
    if (value === undefined) return ["console"];
    if (!Array.isArray(value) || value.length === 0 || value.length > 8) return null;
    const result = [];
    for (const item of value) {
        if (typeof item !== "string" || !SURFACES.includes(item)) return null;
        if (!result.includes(item)) result.push(item);
    }
    return result;
}

function packageRef(value) {
    if (value === undefined || value === null) return null;
    if (!isObject(value) || typeof value.name !== "string" || typeof value.version !== "string" ||
        !NAME.test(value.name) || !VERSION.test(value.version))
        return undefined;
    return { name: value.name, version: value.version };
}

function common(data) {
    return isObject(data) && PROTOCOLS.includes(data.protocol) && typeof data.type === "string";
}

/**
 * A message the host page sends to the runtime frame, normalised; null when it does not parse.
 *   init  { package?: { name, version }, surfaces?: ["console"] }
 *   run   { runId, files: { "main.flet": source, … }, stdin?, caps?: [name], budget?, trace?: boolean }
 *   stop  { runId? }
 *   lsp   { requestId, message }   (a JSON-RPC object for the language server)
 * Each carries the protocol it came in (protocol), so the frame can answer in it.
 */
export function parseHostToRuntime(data) {
    if (!common(data)) return null;
    switch (data.type) {
        case "init": {
            const pkg = packageRef(data.package);
            const wanted = surfaces(data.surfaces);
            if (pkg === undefined || wanted === null) return null;
            return { type: "init", protocol: data.protocol, package: pkg, surfaces: wanted };
        }
        case "run": {
            const runId = id(data.runId);
            const sources = files(data.files);
            const caps = capabilities(data.caps);
            const instructions = budget(data.budget);
            if (!runId || !sources || !caps || instructions === null) return null;
            if (data.stdin != null && (typeof data.stdin !== "string" || data.stdin.length > LIMITS.maxStdinChars)) return null;
            const stdin = data.stdin == null ? null : data.stdin;
            return { type: "run", runId, files: sources, stdin, caps, budget: instructions, trace: data.trace === true };
        }
        case "stop": {
            const runId = data.runId === undefined ? null : id(data.runId);
            if (data.runId !== undefined && !runId) return null;
            return { type: "stop", runId };
        }
        case "lsp": {
            const requestId = id(data.requestId);
            if (!requestId || !isObject(data.message) || data.message.jsonrpc !== "2.0") return null;
            let size;
            try { size = JSON.stringify(data.message).length; } catch { return null; }
            if (size > LIMITS.maxMessageChars) return null;
            return { type: "lsp", requestId, message: data.message };
        }
        default:
            return null;
    }
}

/**
 * A message the runtime frame sends to its host, normalised; null when it does not parse.
 *   ready   { surfaces }                       once, when the frame's script has loaded (nothing else is loaded yet)
 *   status  { state: "loading" | "loaded" | "failed", message?, packages?, ms? }
 *   event   { runId, kind: "started" | "stdout" | "stderr" | "values" | "diagnostics" | "exit", ... }
 *   lsp     { requestId, messages } | { requestId, error }
 */
export function parseRuntimeToHost(data) {
    if (!common(data)) return null;
    switch (data.type) {
        case "ready":
            return { type: "ready", surfaces: Array.isArray(data.surfaces) ? data.surfaces.filter(item => SURFACES.includes(item)) : [] };
        case "status": {
            if (!["loading", "loaded", "failed"].includes(data.state)) return null;
            return {
                type: "status", state: data.state,
                message: text(data.message, 2000),
                packages: Array.isArray(data.packages) ? data.packages.filter(item => typeof item === "string").slice(0, 64).map(item => item.slice(0, 200)) : [],
                ms: Number.isFinite(data.ms) ? data.ms : null,
            };
        }
        case "event": {
            const runId = id(data.runId);
            if (!runId) return null;
            switch (data.kind) {
                case "started":
                    return { type: "event", runId, kind: "started" };
                case "stdout":
                case "stderr": {
                    const value = text(data.text, LIMITS.maxTextChars);
                    if (value === null) return null;
                    return { type: "event", runId, kind: data.kind, text: value, truncated: data.truncated === true };
                }
                case "values": {
                    if (!Array.isArray(data.values)) return null;
                    return {
                        type: "event", runId, kind: "values",
                        values: data.values.slice(0, LIMITS.maxTraceEntries).map(tracedValue).filter(Boolean),
                        truncated: data.truncated === true || data.values.length > LIMITS.maxTraceEntries,
                    };
                }
                case "diagnostics": {
                    if (!Array.isArray(data.diagnostics)) return null;
                    return { type: "event", runId, kind: "diagnostics", diagnostics: data.diagnostics.slice(0, LIMITS.maxDiagnostics).map(diagnostic).filter(Boolean) };
                }
                case "exit":
                    if (!Number.isInteger(data.code)) return null;
                    return {
                        type: "event", runId, kind: "exit", code: data.code,
                        wallMs: Number.isFinite(data.wallMs) ? data.wallMs : null,
                        reason: EXIT_REASONS.includes(data.reason) ? data.reason : null,
                    };
                default:
                    return null;
            }
        }
        case "lsp": {
            const requestId = id(data.requestId);
            if (!requestId) return null;
            if (typeof data.error === "string") return { type: "lsp", requestId, error: data.error.slice(0, 2000) };
            if (!Array.isArray(data.messages)) return null;
            return { type: "lsp", requestId, messages: data.messages.filter(isObject) };
        }
        default:
            return null;
    }
}

/**
 * One line's value after a run, from the runtime's trace: { line, name (a variable, or null for the line's
 * expression), count, last, values, more }. Shown as text only; a value that is not a short string is dropped.
 */
function tracedValue(value) {
    if (!isObject(value)) return null;
    if (!Number.isInteger(value.line) || value.line < 1 || value.line > LIMITS.maxLine) return null;
    if (value.name !== null && (typeof value.name !== "string" || !VARIABLE.test(value.name))) return null;
    if (!Number.isSafeInteger(value.count) || value.count < 1) return null;
    if (typeof value.last !== "string" || value.last.length > LIMITS.maxValueChars) return null;
    if (!Array.isArray(value.values) || value.values.length > LIMITS.maxTraceValues ||
        !value.values.every(item => typeof item === "string" && item.length <= LIMITS.maxValueChars))
        return null;
    return { line: value.line, name: value.name, count: value.count, last: value.last, values: [...value.values], more: value.more === true };
}

function diagnostic(value) {
    if (!isObject(value)) return null;
    const number = key => (Number.isInteger(value[key]) && value[key] >= 0 && value[key] < 1e7 ? value[key] : 0);
    return {
        code: text(value.code, 32) ?? "",
        message: text(value.message, 2000) ?? "",
        severity: value.severity === "warning" ? "warning" : "error",
        // The example's own file (main.flet, util.flet) or a package's; main.flet when it does not say.
        file: typeof value.file === "string" && value.file.length > 0 && value.file.length <= 200 ? value.file : "main.flet",
        phase: PHASES.includes(value.phase) ? value.phase : null,
        line: number("line"), column: number("column"), endLine: number("endLine"), endColumn: number("endColumn"),
    };
}

/** A message to send: the protocol stamp (this version's, or the one the other side spoke) and the fields. */
export function message(type, fields = {}, protocol = PROTOCOL) {
    return { ...fields, protocol: PROTOCOLS.includes(protocol) ? protocol : PROTOCOL, type };
}
