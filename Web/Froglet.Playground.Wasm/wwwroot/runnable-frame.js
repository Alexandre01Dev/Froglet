// The frame side of a runnable example. Receives the example's code from the embedding page, loads the
// package's version and its Froglet dependencies from the registry (each archive checked in the runtime against
// the integrity the registry published), and runs the code in the Froglet playground's worker, under its
// instruction budget, its time limit and an output cap. Monaco when the registry serves it, a plain editor else.
//
// This page has an opaque origin (sandbox without allow-same-origin): it has no cookie and no storage, and every
// request it makes is anonymous. No HTML strings are built from data: elements get textContent.

import { FrogletPlayground } from "./froglet-playground.js";

const MAX_SOURCE_CHARS = 64 * 1024;
const MAX_OUTPUT_CHARS = 64 * 1024;
const TIMEOUT_MS = 5000;
const DOCUMENT_URI = "file:///frogpkg/example/main.flet";

const params = new URLSearchParams(location.hash.slice(1));
const packageName = params.get("package") ?? "";
const packageVersion = params.get("version") ?? "";
const registry = new URL("../", location.href);
const ui = {
    editor: document.getElementById("editor"),
    run: document.getElementById("run"),
    stop: document.getElementById("stop"),
    reset: document.getElementById("reset"),
    status: document.getElementById("status"),
    console: document.getElementById("console"),
};

let original = null;
let editor = null;            // { getValue(), setValue(text), markers(diagnostics) }
let playground = null;
let loading = null;
let loadMs = null;

function post(message) {
    window.parent.postMessage(message, "*");   // the parent's origin is the registry's; the message carries no secret
}

function status(text) {
    ui.status.textContent = text;
}

function reportHeight() {
    post({ type: "froglet-runnable-height", height: Math.ceil(document.documentElement.scrollHeight) });
}
new ResizeObserver(reportHeight).observe(document.body);

function line(text, kind) {
    const span = document.createElement("span");
    if (kind) span.className = kind;
    span.textContent = text;
    ui.console.append(span);
}

/** The archives of the version's closure, as the registry lists them (paths of its own, nothing else is fetched). */
async function fetchPackages() {
    const answer = await fetch(new URL(`api/v2/packages/${encodeURIComponent(packageName)}/${encodeURIComponent(packageVersion)}/runnable`, registry),
        { credentials: "omit" }).then(response => response.json());
    if (!answer.runnable)
        throw new Error(answer.reason ?? answer.error ?? "This package cannot run in the browser.");
    return Promise.all(answer.packages.map(async item => {
        if (typeof item.url !== "string" || !item.url.startsWith("/v1/packages/"))
            throw new Error("Unexpected archive location.");
        const response = await fetch(new URL(item.url.slice(1), registry), { credentials: "omit" });
        if (!response.ok)
            throw new Error(`${item.name} ${item.version} could not be downloaded (${response.status}).`);
        return { name: item.name, version: item.version, integrity: item.integrity, archive: new Uint8Array(await response.arrayBuffer()) };
    }));
}

function load() {
    loading ??= (async () => {
        const started = performance.now();
        status("Loading Froglet…");
        playground = new FrogletPlayground();
        const packages = await fetchPackages();
        const loaded = await playground.usePackages(packages);
        if (!loaded.ok)
            throw new Error(loaded.error);
        loadMs = Math.round(performance.now() - started);
        status(`Ready in ${loadMs} ms · ${packages.map(item => `${item.name} ${item.version}`).join(", ")}`);
        upgradeEditor();
    })();
    return loading;
}

async function run() {
    ui.run.disabled = true;
    ui.stop.disabled = false;
    ui.console.replaceChildren();
    try {
        await load();
    } catch (error) {
        line(String(error.message ?? error), "error");
        status("Not loaded");
        loading = null;
        ui.run.disabled = false;
        ui.stop.disabled = true;
        return;
    }
    status("Running…");
    const source = editor.getValue().slice(0, MAX_SOURCE_CHARS);
    const result = await playground.run(source, { timeoutMs: TIMEOUT_MS, maxOutputChars: MAX_OUTPUT_CHARS });
    if (result.stdout) line(result.stdout);
    if (result.stdoutTruncated) line(`\n[output cut at ${MAX_OUTPUT_CHARS} characters]\n`, "note");
    if (result.stderr) line(result.stderr, "stderr");
    if (!result.stdout && !result.stderr) line("(no output)", "note");
    editor.markers(result.diagnostics ?? []);
    status(`Exit ${result.exitCode} · ${Math.round(result.wallMs ?? 0)} ms${loadMs != null ? ` · loaded in ${loadMs} ms` : ""}`);
    ui.run.disabled = false;
    ui.stop.disabled = true;
}

// ── Editors: a plain one at once, Monaco once loaded (if the registry serves it) ──────────────────────────

function plainEditor(text) {
    const area = document.createElement("textarea");
    area.spellcheck = false;
    area.value = text;
    area.setAttribute("aria-label", "Example code");
    area.addEventListener("keydown", event => {
        if ((event.ctrlKey || event.metaKey) && event.key === "Enter") { event.preventDefault(); run(); }
    });
    ui.editor.replaceChildren(area);
    return { getValue: () => area.value, setValue: value => { area.value = value; }, markers() {} };
}

function loadMonaco() {
    return new Promise((resolve, reject) => {
        const base = new URL("monaco/", location.href).href;
        const script = document.createElement("script");
        script.src = `${base}vs/loader.js`;
        script.onerror = () => reject(new Error("no Monaco on this registry"));
        script.onload = () => {
            globalThis.MonacoEnvironment = {
                getWorkerUrl: () => URL.createObjectURL(new Blob(
                    [`self.MonacoEnvironment={baseUrl:${JSON.stringify(base)}};importScripts(${JSON.stringify(`${base}vs/base/worker/workerMain.js`)});`],
                    { type: "text/javascript" })),
            };
            globalThis.require.config({ paths: { vs: `${base}vs` } });
            globalThis.require(["vs/editor/editor.main"], () => resolve(globalThis.monaco), reject);
        };
        document.head.append(script);
    });
}

async function upgradeEditor() {
    let monaco;
    try {
        monaco = await loadMonaco();
    } catch {
        return;   // the plain editor stays
    }
    const { registerFrogletLanguage, FrogletLanguageClient } = await import("./froglet-monaco.js");
    const meta = await fetch("froglet-language.json").then(response => response.json());
    registerFrogletLanguage(monaco, meta);
    const dark = matchMedia("(prefers-color-scheme: dark)");
    const model = monaco.editor.createModel(editor.getValue(), "froglet", monaco.Uri.parse(DOCUMENT_URI));
    const instance = monaco.editor.create(ui.editor, {
        model, theme: dark.matches ? "froglet-dark" : "froglet-light", automaticLayout: true, minimap: { enabled: false },
        fontSize: 13, lineHeight: 20, tabSize: 4, scrollBeyondLastLine: false, padding: { top: 8, bottom: 8 },
        fixedOverflowWidgets: true,
    });
    ui.editor.querySelector("textarea")?.remove();
    instance.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, run);
    const client = new FrogletLanguageClient(monaco, playground, meta, { documentUri: DOCUMENT_URI });
    client.start(model).catch(() => {});
    editor = {
        getValue: () => model.getValue(),
        setValue: value => model.setValue(value),
        markers(diagnostics) {
            monaco.editor.setModelMarkers(model, "froglet-run", diagnostics.filter(d => d.length > 0 || d.line).map(d => ({
                severity: d.severity === "warning" ? monaco.MarkerSeverity.Warning : monaco.MarkerSeverity.Error,
                message: `${d.code}: ${d.message}`,
                startLineNumber: d.line, startColumn: d.column, endLineNumber: d.endLine, endColumn: Math.max(d.endColumn, d.column + 1),
            })));
        },
    };
}

// ── Wiring ──────────────────────────────────────────────────────────────────

ui.run.addEventListener("click", run);
ui.stop.addEventListener("click", () => { playground?.stop(); });
ui.reset.addEventListener("click", () => {
    if (original != null) editor.setValue(original);
    ui.console.replaceChildren();
    editor.markers([]);
});

window.addEventListener("message", event => {
    if (event.source !== window.parent) return;
    const data = event.data;
    if (!data || data.type !== "froglet-runnable-source" || typeof data.source !== "string" || original != null) return;
    original = data.source.slice(0, MAX_SOURCE_CHARS);
    editor = plainEditor(original);
    reportHeight();
    if (data.autorun) run();
});

if (!packageName || !packageVersion) {
    status("No package named.");
} else {
    status(`${packageName} ${packageVersion}`);
    post({ type: "froglet-runnable-ready" });
}
