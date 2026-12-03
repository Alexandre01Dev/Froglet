// The embed protocol, froglet-embed/1: what a host page and the frame that runs Froglet code say to each other
// with postMessage. Docs/froglet/embed-protocol.md is its specification; this module is its only parser, used
// by both sides, so a message one side accepts is a message the other side could have sent.
//
// Every message is a plain object { protocol: "froglet-embed/1", type, ... }. A message that does not parse is
// dropped without an answer. Nothing a message carries is ever turned into markup or a URL by either side.

export const PROTOCOL = "froglet-embed/1";

/** The output surfaces this version knows. A later one (a live preview) is added here and in the host. */
export const SURFACES = Object.freeze(["console"]);

export const LIMITS = Object.freeze({
    maxSourceChars: 64 * 1024,
    maxFiles: 1,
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
const FILE = /^[A-Za-z0-9_-]{1,64}\.flet$/;
const VARIABLE = /^[A-Za-z_][A-Za-z0-9_]{0,127}$/;

function isObject(value) {
    return value !== null && typeof value === "object" && !Array.isArray(value);
}

function id(value) {
    return typeof value === "string" && ID.test(value) ? value : null;
}

function text(value, max) {
    return typeof value === "string" ? value.slice(0, max) : null;
}

/** files: { "main.flet": source }. This version accepts exactly main.flet; the shape leaves room for more. */
function files(value) {
    if (!isObject(value)) return null;
    const names = Object.keys(value);
    if (names.length === 0 || names.length > LIMITS.maxFiles) return null;
    const result = {};
    for (const name of names) {
        if (!FILE.test(name) || name !== "main.flet" || typeof value[name] !== "string" || value[name].length > LIMITS.maxSourceChars)
            return null;
        result[name] = value[name];
    }
    return result;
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
    return isObject(data) && data.protocol === PROTOCOL && typeof data.type === "string";
}

/**
 * A message the host page sends to the runtime frame, normalised; null when it does not parse.
 *   init  { package?: { name, version }, surfaces?: ["console"] }
 *   run   { runId, files: { "main.flet": source }, stdin?, trace?: boolean }
 *   stop  { runId? }
 *   lsp   { requestId, message }   (a JSON-RPC object for the language server)
 */
export function parseHostToRuntime(data) {
    if (!common(data)) return null;
    switch (data.type) {
        case "init": {
            const pkg = packageRef(data.package);
            const wanted = surfaces(data.surfaces);
            if (pkg === undefined || wanted === null) return null;
            return { type: "init", package: pkg, surfaces: wanted };
        }
        case "run": {
            const runId = id(data.runId);
            const sources = files(data.files);
            if (!runId || !sources) return null;
            const stdin = data.stdin === undefined || data.stdin === null ? null : text(data.stdin, LIMITS.maxSourceChars);
            if (stdin === null && data.stdin != null) return null;
            return { type: "run", runId, files: sources, stdin, trace: data.trace === true };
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
                        reason: ["timeout", "stopped", "cancelled", "failed"].includes(data.reason) ? data.reason : null,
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
        line: number("line"), column: number("column"), endLine: number("endLine"), endColumn: number("endColumn"),
    };
}

/** A message to send: the protocol stamp and the fields. */
export function message(type, fields = {}) {
    return { ...fields, protocol: PROTOCOL, type };
}
