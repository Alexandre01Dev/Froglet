// The runtime frame of froglet-embed/2 (Docs/froglet/embed-protocol.md): one per page, invisible, shared by every
// runnable example on it. Loading this page loads nothing but this script and the protocol: the .NET runtime, its
// worker and the packages are fetched on "init", which the host sends at the first Run or Edit.
//
// The page comes from the run origin, another host than the registry's (no cookie of the registry, no access to the
// host page), sandboxed, and every request it makes is anonymous. It fetches only the registry's runnable API and
// the archives that API names under /v1/packages/, and the runtime checks every archive against the integrity the
// registry published before anything is unpacked.

import { LIMITS, SURFACES, message, parseHostToRuntime } from "./froglet-embed.js";
import { FrogletPlayground } from "./froglet-playground.js";

const TIMEOUT_MS = 5000;
const MAX_OUTPUT_CHARS = 64 * 1024;
const registry = new URL("/", location.href);

let hostOrigin = null;        // the host's origin, learnt from its init; "*" only for "ready", which carries nothing
let hostProtocol = undefined; // the protocol of the host's init: answers are stamped with it (a /1 host keeps working)
let playground = null;
let loading = null;           // a promise: resolves once the runtime has the packages, rejects with the reason
let initialised = null;       // the package the init named (a frame serves one package version)
let current = null;           // the runId in progress

function send(type, fields) {
    window.parent.postMessage(message(type, fields, hostProtocol), hostOrigin ?? "*");
}

async function fetchPackages(pkg) {
    if (!pkg) return [];
    const api = new URL(`api/v2/packages/${encodeURIComponent(pkg.name)}/${encodeURIComponent(pkg.version)}/runnable`, registry);
    const response = await fetch(api, { credentials: "omit", referrerPolicy: "no-referrer" });
    const answer = await response.json();
    if (!answer.runnable)
        throw new Error(answer.reason ?? answer.error ?? "This package cannot run in the browser.");
    if (!Array.isArray(answer.packages) || answer.packages.length > 64)
        throw new Error("Unexpected answer from the registry.");
    return Promise.all(answer.packages.map(async item => {
        if (typeof item.url !== "string" || !/^\/v1\/packages\/[a-z][a-z0-9_-]*\/[0-9A-Za-z.+-]+\.zip$/.test(item.url))
            throw new Error("Unexpected archive location.");
        const archive = await fetch(new URL(item.url, registry), { credentials: "omit", referrerPolicy: "no-referrer" });
        if (!archive.ok)
            throw new Error(`${item.name} ${item.version} could not be downloaded (${archive.status}).`);
        return { name: item.name, version: item.version, integrity: item.integrity, archive: new Uint8Array(await archive.arrayBuffer()) };
    }));
}

function init(request) {
    if (loading) {
        const same = JSON.stringify(request.package) === JSON.stringify(initialised);
        if (!same) send("status", { state: "failed", message: "This frame already serves another package; open another frame." });
        return;
    }
    initialised = request.package;
    const started = performance.now();
    send("status", { state: "loading" });
    // The runtime boots in its worker while the archives download: neither waits for the other.
    playground = new FrogletPlayground();
    loading = (async () => {
        const [packages] = await Promise.all([fetchPackages(request.package), playground.ready]);
        if (packages.length > 0) {
            const loaded = await playground.usePackages(packages);
            if (!loaded.ok) throw new Error(loaded.error);
        }
        return packages.map(item => `${item.name} ${item.version}`);
    })();
    loading.then(
        packages => send("status", { state: "loaded", packages, ms: Math.round(performance.now() - started) }),
        error => send("status", { state: "failed", message: String(error?.message ?? error) }));
}

async function run(request) {
    if (!loading) {
        send("event", { runId: request.runId, kind: "exit", code: 70, reason: "failed" });
        return;
    }
    // A new run replaces the one in progress (run-on-edit): that one ends with reason "cancelled".
    if (current) playground.stop();
    current = request.runId;
    send("event", { runId: request.runId, kind: "started" });
    try {
        await loading;
    } catch (error) {
        send("event", { runId: request.runId, kind: "stderr", text: `${String(error?.message ?? error)}\n` });
        send("event", { runId: request.runId, kind: "exit", code: 70, reason: "failed" });
        if (current === request.runId) current = null;
        return;
    }
    let result;
    try {
        // The runner validates the files, refuses a capability it does not give (exit 69) and applies the budget.
        result = await playground.runRequest({
            files: request.files, stdin: request.stdin, caps: request.caps, budget: request.budget,
            outputLimit: MAX_OUTPUT_CHARS, trace: request.trace,
        }, { timeoutMs: TIMEOUT_MS });
    } catch (error) {
        // The host still gets its exit, and the frame takes the next run.
        send("event", { runId: request.runId, kind: "stderr", text: `${String(error?.message ?? error)}\n` });
        send("event", { runId: request.runId, kind: "exit", code: 70, reason: "failed" });
        if (current === request.runId) current = null;
        return;
    }
    const replaced = current !== request.runId;
    if (!replaced) current = null;
    if (result.stdout) send("event", { runId: request.runId, kind: "stdout", text: result.stdout, truncated: result.stdoutTruncated === true });
    if (result.stderr) send("event", { runId: request.runId, kind: "stderr", text: result.stderr });
    if (request.trace && Array.isArray(result.values))
        send("event", { runId: request.runId, kind: "values", values: result.values.slice(0, LIMITS.maxTraceEntries), truncated: result.valuesTruncated === true || result.values.length > LIMITS.maxTraceEntries });
    send("event", { runId: request.runId, kind: "diagnostics", diagnostics: (result.diagnostics ?? []).slice(0, LIMITS.maxDiagnostics) });
    const reason = replaced && result.stopped ? "cancelled" : result.timedOut ? "timeout" : result.stopped ? "stopped"
        : result.exitCode === 70 ? "failed" : result.reason === "invalid" || result.reason === "not-runnable" ? result.reason : undefined;
    send("event", { runId: request.runId, kind: "exit", code: result.exitCode, wallMs: result.wallMs, reason });
}

async function lsp(request) {
    try {
        if (!loading) throw new Error("The runtime is not initialised.");
        await loading;
        send("lsp", { requestId: request.requestId, messages: await playground.lsp(request.message) });
    } catch (error) {
        send("lsp", { requestId: request.requestId, error: String(error?.message ?? error) });
    }
}

window.addEventListener("message", event => {
    if (event.source !== window.parent) return;
    const request = parseHostToRuntime(event.data);
    if (!request) return;
    if (request.type === "init") {
        // The first init fixes who this frame answers to.
        hostOrigin ??= event.origin === "null" ? "*" : event.origin;
        hostProtocol ??= request.protocol;
        init(request);
    } else if (hostOrigin === null || (event.origin !== hostOrigin && hostOrigin !== "*")) {
        return;
    } else if (request.type === "run") {
        void run(request); // run answers every failure with an exit event
    } else if (request.type === "stop") {
        if (current && (request.runId === null || request.runId === current)) playground?.stop();
    } else if (request.type === "lsp") {
        void lsp(request); // lsp answers every failure with an error message
    }
});

send("ready", { surfaces: [...SURFACES] });
