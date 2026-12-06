// Runnable examples, the host side of froglet-embed/2 (Docs/froglet/embed-protocol.md). frogpkg's pages load this
// module on the reader's first click on Run or Edit, never before (app.js); another site can import it and call
// enhance(). Nothing here runs Froglet: the code runs in the page's runtime frame, served from the run origin
// (another host than the page's: its cookies, storage and DOM are out of reach), and comes back as run events that an
// output surface shows. A frame from the page's own origin is refused.
//
// What loads when:
//   page view   nothing (the blocks are the server's highlighted code; this module is not even fetched)
//   first Run   this module, the runtime frame, the .NET runtime and its worker, the package's archives (checked
//               against their digests in the runtime); all in parallel, once per page; fingerprinted URLs, cached
//               by the browser from one page to the next
//   first Edit  the same, plus froglet-code.js and its stylesheet (a few kB): the block itself becomes the editor,
//               no frame, no third-party code; completion comes from the runtime frame's language server
//   next runs   nothing: the runtime is shared by every example on the page; a time limit or Stop replaces its
//               worker, the frame stays
//
// Blocks: an element with data-froglet-run, data-package and data-version (optional: data-surface, default
// "console"; data-run-on-edit; data-values="off" to show no values) holding a <pre><code> and a .run-bar (or [data-run-bar]) with
// [data-run] and [data-edit] buttons. After a run, each line shows the values it computed (the runtime's trace).
// Elements are created and filled with textContent: nothing a frame sends becomes markup.

import { PROTOCOL, message, parseRuntimeToHost } from "./froglet-embed.js";
import { CodeBlock, loadStyles, positionOf, valueLabel } from "./froglet-code.js";

export { PROTOCOL };

const BASE = new URL(".", import.meta.url);
const RUN_ON_EDIT_DEBOUNCE_MS = 400;
const LSP_CHANGE_DEBOUNCE_MS = 300;
const DOCUMENT_URI = "file:///frogpkg/example/main.flet";

// ───────────────────────────── surfaces ─────────────────────────────

const surfaceFactories = new Map();

/**
 * An output surface: where a run's events are shown. It owns one DOM region under its block.
 *   factory(block) → { element, start(runId), status(text), event(event), dispose() }
 * Events: { kind: "started" } · { kind: "stdout" | "stderr", text, truncated } · { kind: "values", values, truncated }
 * · { kind: "diagnostics", diagnostics } · { kind: "exit", code, wallMs, reason }. A later surface (a live preview in its own frame) registers the same way.
 */
export function registerSurface(name, factory) {
    surfaceFactories.set(name, factory);
}

function consoleSurface(block) {
    const element = document.createElement("div");
    element.className = "run-output";
    const head = document.createElement("div");
    head.className = "run-output-head";
    const label = document.createElement("span");
    label.className = "label";
    label.textContent = "Output";
    const state = document.createElement("span");
    state.className = "run-status";
    state.setAttribute("role", "status");
    head.append(label, state);
    const output = document.createElement("pre");
    output.className = "run-console";
    output.setAttribute("aria-live", "polite");
    element.append(head, output);
    block.after(element);
    let wrote = false;

    function write(text, kind) {
        const span = document.createElement("span");
        if (kind) span.className = kind;
        span.textContent = text;
        output.append(span);
        wrote = true;
    }

    let list = null;
    return {
        element,
        start() { output.replaceChildren(); list?.remove(); list = null; wrote = false; state.textContent = "Running…"; },
        /** Every line's values as a list under the output; open when some are out of sight in the block. */
        values(values, hidden) {
            list?.remove();
            list = null;
            if (values.length === 0) return;
            list = document.createElement("details");
            list.className = "run-values";
            list.open = hidden > 0;
            const summary = document.createElement("summary");
            const lines = new Set(values.map(value => value.line)).size;
            summary.textContent = `Values · ${lines} ${lines === 1 ? "line" : "lines"}${hidden > 0 ? ` (${hidden} out of sight in the code)` : ""}`;
            const items = document.createElement("ol");
            for (const value of values) {
                const item = document.createElement("li");
                item.textContent = `line ${value.line}: ${valueLabel([value])}`;
                items.append(item);
            }
            list.append(summary, items);
            element.append(list);
        },
        status(text) { state.textContent = text; },
        event(event) {
            if (event.kind === "stdout") {
                write(event.text);
                if (event.truncated) write("\n[output cut]\n", "note");
            } else if (event.kind === "stderr") {
                write(event.text, "stderr");
            } else if (event.kind === "exit") {
                if (!wrote) write(event.reason === "cancelled" ? "(replaced by a newer run)" : "(no output)", "note");
                const how = {
                    timeout: "time limit reached", stopped: "stopped", cancelled: "replaced", failed: "could not run",
                    invalid: "not a valid example", "not-runnable": "not run in a page",
                }[event.reason];
                state.textContent = `Exit ${event.code}${how ? ` · ${how}` : ""}${event.wallMs != null ? ` · ${Math.round(event.wallMs)} ms` : ""}`;
            }
        },
        dispose() { element.remove(); },
    };
}

registerSurface("console", consoleSurface);

// ───────────────────────────── the runtime frame (one per page and package version) ─────────────────────────────

const runtimes = new Map();

function frameUrl(base, page) {
    return new URL(page, base).href;
}

/** The frames' origin: another one than this page's, or nothing runs. */
function framesOrigin(frames) {
    const origin = new URL(frames).origin;
    if (origin === location.origin || origin === "null")
        throw new Error("Runnable examples need their frames on another origin than the page's (the registry's run origin).");
    return origin;
}

/** A frame for the run origin: a real origin (its worker, its HTTP cache), still sandboxed (no navigation, popups, forms). */
function sandboxedFrame(className) {
    const frame = document.createElement("iframe");
    frame.className = className;
    frame.setAttribute("sandbox", "allow-scripts allow-same-origin");
    frame.setAttribute("referrerpolicy", "no-referrer");
    frame.setAttribute("allow", "");
    return frame;
}

class RuntimeFrame {
    constructor(frames, pkg) {
        this.pkg = pkg;
        this.origin = framesOrigin(frames);
        this.listeners = new Map();   // runId → surface-bound handler
        this.lspWaiting = new Map();  // requestId → { resolve, reject }
        this.statusListeners = new Set();
        this.state = "starting";
        this.detail = null;
        this.frame = sandboxedFrame("froglet-runtime-frame");
        this.frame.setAttribute("aria-hidden", "true");
        this.frame.tabIndex = -1;
        this.frame.title = "Froglet runtime";
        // Not display:none: browsers throttle hidden cross-origin frames. One pixel, transparent, out of the way.
        Object.assign(this.frame.style, {
            position: "fixed", width: "1px", height: "1px", right: "0", bottom: "0", border: "0", opacity: "0", pointerEvents: "none",
        });
        this.frame.src = frameUrl(frames, "runtime.html");
        this.ready = new Promise(resolve => { this.onReady = resolve; });
        window.addEventListener("message", event => this.receive(event));
        document.body.append(this.frame);
    }

    receive(event) {
        if (event.source !== this.frame.contentWindow || event.origin !== this.origin) return;
        const data = parseRuntimeToHost(event.data);
        if (!data) return;
        if (data.type === "ready") {
            this.post("init", { package: this.pkg, surfaces: ["console"] });
            this.onReady();
        } else if (data.type === "status") {
            this.state = data.state;
            this.detail = data;
            for (const listener of this.statusListeners) listener(data);
        } else if (data.type === "event") {
            this.listeners.get(data.runId)?.(data);
            if (data.kind === "exit") this.listeners.delete(data.runId);
        } else if (data.type === "lsp") {
            const entry = this.lspWaiting.get(data.requestId);
            if (!entry) return;
            this.lspWaiting.delete(data.requestId);
            entry.resolve(data);
        }
    }

    post(type, fields) {
        this.frame.contentWindow?.postMessage(message(type, fields), this.origin);
    }

    /**
     * Runs source as main.flet. files adds the example's other modules (util.flet…), stdin is what readLine() reads,
     * caps the capabilities it declares (a run the runtime cannot give exits 69, "not-runnable"), budget its
     * instructions.
     */
    async run(runId, source, onEvent, { trace = false, files = {}, stdin = null, caps = [], budget = undefined } = {}) {
        await this.ready;
        this.listeners.set(runId, onEvent);
        this.post("run", { runId, files: { ...files, "main.flet": source }, stdin, caps, budget, trace });
    }

    async stop(runId) {
        await this.ready;
        this.post("stop", { runId });
    }

    /** One JSON-RPC message for the language server; resolves to the messages it answers with. */
    async lsp(payload) {
        await this.ready;
        const key = `h${this.nextLsp = (this.nextLsp ?? 0) + 1}`;
        const answer = await new Promise(resolve => {
            this.lspWaiting.set(key, { resolve });
            this.post("lsp", { requestId: key, message: payload });
        });
        if (answer.error) throw new Error(answer.error);
        return answer.messages;
    }

    /** The language server's view of the open example: one document, opened once, changed as the reader types. */
    language() {
        if (this.session) return this.session;
        const runtime = this;
        let nextId = 1;
        let version = 0;
        let sent = null;           // the text the server has
        let pending = null;        // the text it should have
        let timer = null;
        let opened = null;
        let onDiagnostics = null;
        let editorText = null;     // the open editor's text: only its diagnostics are shown
        const handle = messages => {
            for (const item of messages ?? []) {
                if (item.method === "textDocument/publishDiagnostics" && item.params?.uri === DOCUMENT_URI &&
                    (item.params.version == null || item.params.version === version) && sent === editorText)
                    onDiagnostics?.(Array.isArray(item.params.diagnostics) ? item.params.diagnostics : []);
            }
            return messages;
        };
        const request = async (method, params) => {
            const id = nextId++;
            const messages = handle(await runtime.lsp({ jsonrpc: "2.0", id, method, params }));
            const response = (messages ?? []).find(item => item.id === id);
            if (response?.error) throw new Error(String(response.error.message ?? "language server error"));
            return response?.result ?? null;
        };
        const notify = async (method, params) => handle(await runtime.lsp({ jsonrpc: "2.0", method, params }));
        const open = () => opened ??= (async () => {
            await request("initialize", { processId: null, clientInfo: { name: "frogpkg" }, capabilities: { general: { positionEncodings: ["utf-16"] } }, rootUri: null });
            await notify("initialized", {});
            version = 1;
            sent = pending ?? "";
            await notify("textDocument/didOpen", { textDocument: { uri: DOCUMENT_URI, languageId: "froglet", version, text: sent } });
        })();
        const flush = async () => {
            clearTimeout(timer);
            await open();
            if (pending === null || pending === sent) return;
            sent = pending;
            version++;
            await notify("textDocument/didChange", { textDocument: { uri: DOCUMENT_URI, version }, contentChanges: [{ text: sent }] });
        };
        // A request at a place of the text: the server gets the text first (the latest wins; older answers are the
        // caller's to drop).
        const at = async (method, text, offset) => {
            pending = text;
            await flush();
            return request(method, { textDocument: { uri: DOCUMENT_URI }, position: positionOf(text, offset) });
        };
        this.session = {
            /** The text changed (or another example took the editor): the server learns it soon. */
            change(text, diagnostics) {
                pending = text;
                editorText = text;
                if (diagnostics !== undefined) onDiagnostics = diagnostics;
                clearTimeout(timer);
                timer = setTimeout(() => flush().catch(() => {}), LSP_CHANGE_DEBOUNCE_MS);
            },
            async complete(text, offset) {
                const result = await at("textDocument/completion", text, offset);
                return Array.isArray(result) ? result : Array.isArray(result?.items) ? result.items : [];
            },
            hover: (text, offset) => at("textDocument/hover", text, offset),
            signature: (text, offset) => at("textDocument/signatureHelp", text, offset),
            definition: (text, offset) => at("textDocument/definition", text, offset),
        };
        return this.session;
    }
}

function runtimeFor(frames, pkg) {
    const key = `${frames}\n${pkg.name}\n${pkg.version}`;
    let runtime = runtimes.get(key);
    if (!runtime) {
        runtime = new RuntimeFrame(frames, pkg);
        runtimes.set(key, runtime);
    }
    return runtime;
}

// ───────────────────────────── blocks ─────────────────────────────

const blocks = new WeakMap();
let nextRun = 1;
let openEditor = null;   // one editor at a time: the language server has one document

async function stateOf(block, frames) {
    let state = blocks.get(block);
    if (state) return state.ready;
    const pre = block.querySelector("pre");
    const original = pre?.querySelector("code")?.textContent ?? pre?.textContent ?? "";
    state = {
        block, frames, pre, original, runId: null, surface: null, code: null, runTimer: null,
        runtime: runtimeFor(frames, { name: block.dataset.package, version: block.dataset.version }),
        runButton: block.querySelector("[data-run]"),
        editButton: block.querySelector("[data-edit]"),
        stopButton: null, resetButton: null,
        values: block.dataset.values !== "off",
    };
    blocks.set(block, state);
    state.ready = (async () => {
        // The stylesheet first, so the block does not move when it becomes the code view.
        await loadStyles(new URL("froglet-code.css", BASE).href);
        if (pre) {
            state.code = new CodeBlock(pre, {
                source: original,
                values: state.values,
                label: `Example code of ${block.dataset.package} ${block.dataset.version}`,
                onChange: source => changed(state, source),
                onRun: () => run(state),
                language: {
                    complete: (source, offset) => state.runtime.language().complete(source, offset),
                    hover: (source, offset) => state.runtime.language().hover(source, offset),
                    signature: (source, offset) => state.runtime.language().signature(source, offset),
                    definition: (source, offset) => state.runtime.language().definition(source, offset),
                },
            });
        }
        // The bar is [data-run-bar] (frogpkg's pages, whose classes are MOSS's) or .run-bar; Stop and Reset take the
        // look of the bar's own buttons.
        const bar = block.querySelector("[data-run-bar], .run-bar");
        const like = state.editButton ?? state.runButton;
        state.stopButton = button("Stop", "data-stop", like);
        state.resetButton = button("Reset", "data-reset", like);
        state.stopButton.hidden = true;
        state.resetButton.hidden = true;
        if (state.editButton) state.editButton.after(state.stopButton, state.resetButton);
        else bar?.append(state.stopButton, state.resetButton);
        state.stopButton.addEventListener("click", () => stop(state));
        state.resetButton.addEventListener("click", () => reset(state));
        state.runtime.statusListeners.add(status => {
            if (!state.surface) return;
            if (status.state === "loading") state.surface.status("Loading Froglet…");
            else if (status.state === "failed") state.surface.status(`Could not load: ${status.message ?? "unknown reason"}`);
            else if (status.state === "loaded" && state.runId) state.surface.status(`Loaded in ${status.ms} ms · running…`);
        });
        return state;
    })();
    return state.ready;
}

function button(text, attribute, like) {
    const element = document.createElement("button");
    element.type = "button";
    element.className = like?.className || "btn btn-sm";
    element.setAttribute(attribute, "");
    element.textContent = text;
    return element;
}

function surfaceOf(state) {
    if (state.surface) return state.surface;
    const name = state.block.dataset.surface || "console";
    const factory = surfaceFactories.get(name) ?? surfaceFactories.get("console");
    state.surface = factory(state.block);
    return state.surface;
}

function sourceOf(state) {
    return state.code?.source ?? state.original;
}

function changed(state, source) {
    state.resetButton.hidden = source === state.original;
    if (openEditor === state) state.runtime.language().change(source);
    if ("runOnEdit" in state.block.dataset) {
        clearTimeout(state.runTimer);
        state.runTimer = setTimeout(() => run(state), RUN_ON_EDIT_DEBOUNCE_MS);
    }
}

function run(state) {
    const runId = `r${nextRun++}`;
    state.runId = runId;
    const surface = surfaceOf(state);
    surface.start(runId);
    if (state.runtime.state === "starting" || state.runtime.state === "loading") surface.status("Loading Froglet…");
    state.stopButton.hidden = false;
    // The download the Run buttons announced happens once per page: from now on they just run.
    loaded();
    state.runtime.run(runId, sourceOf(state), event => {
        if (state.runId !== runId && event.kind !== "exit") return;
        surface.event(event);
        if (event.kind === "values") surface.values?.(event.values, state.code?.showValues(event.values) ?? 0);
        // The block is main.flet: another file's diagnostics are in the output, not on its lines.
        if (event.kind === "diagnostics") state.code?.showDiagnostics(event.diagnostics.filter(item => item.file === "main.flet"));
        if (event.kind === "exit" && state.runId === runId) {
            state.runId = null;
            state.stopButton.hidden = true;
        }
    }, { trace: state.values });
}

/** Froglet is loaded for the page: the buttons drop the size they announced. */
function loaded() {
    for (const other of document.querySelectorAll("[data-froglet-run] [data-run], [data-froglet-run] [data-edit]")) {
        other.textContent = other.hasAttribute("data-run") ? "Run" : "Edit";
        other.removeAttribute("title");
    }
}

function stop(state) {
    if (state.runId) state.runtime.stop(state.runId);
}

function reset(state) {
    state.code?.setSource(state.original);
    if (openEditor === state) state.runtime.language().change(state.original);
    state.resetButton.hidden = true;
    state.surface?.dispose();
    state.surface = null;
}

/** Closes an editor: its text stays, highlighted, with its values. */
function closeEditor(state) {
    state.code?.view();
    if (state.editButton) state.editButton.hidden = false;
    if (openEditor === state) openEditor = null;
}

function edit(state, point) {
    if (!state.code) return;
    loaded();
    if (openEditor && openEditor !== state) closeEditor(openEditor);
    openEditor = state;
    state.code.edit({ point });
    // The language server learns the text of the example now in the editor; its errors are underlined as one types.
    state.runtime.language().change(state.code.source, diagnostics => {
        if (openEditor !== state) return;
        state.code.showDiagnostics(diagnostics.map(item => ({
            line: (item.range?.start?.line ?? -1) + 1,
            column: (item.range?.start?.character ?? 0) + 1,
            endLine: (item.range?.end?.line ?? -1) + 1,
            endColumn: (item.range?.end?.character ?? 0) + 1,
            severity: item.severity === 2 ? "warning" : item.severity === 1 ? "error" : "hint",
            code: typeof item.code === "string" ? item.code.slice(0, 32) : "",
            message: String(item.message ?? "").slice(0, 2000),
        })).filter(item => item.severity !== "hint"));
    });
    if (state.editButton) state.editButton.hidden = true;
}

/**
 * Acts on one block: "run", "edit". frogpkg's app.js calls it on the click that loaded this module; enhance()
 * wires the buttons itself for other sites.
 * @param {Element} block an element with data-froglet-run
 * @param {"run"|"edit"} action
 * @param {{ frames?: string, point?: { x: number, y: number } }} [options] frames: the run origin's folder serving
 *        runtime.html (default: this module's folder, which must then be on another origin than the page); point:
 *        where the reader clicked, for the caret
 */
export async function activate(block, action, options = {}) {
    if (!block?.dataset?.package || !block.dataset.version) return;
    const frames = new URL(options.frames ?? BASE, location.href).href;
    const state = await stateOf(block, frames);
    if (action === "edit") {
        edit(state, options.point);
        // The language server needs the runtime: starting it now makes the first Run instant too.
        state.runtime.ready.catch(() => {});
    } else if (action === "run") {
        run(state);
    }
}

/**
 * For sites other than frogpkg: reveals the Run bars under root and wires Run, Edit and a click into the code.
 * Loading this module is the only cost; the runtime still loads on the first Run.
 */
export function enhance(root = document, options = {}) {
    for (const block of root.querySelectorAll("[data-froglet-run]")) {
        const bar = block.querySelector("[data-run-bar], .run-bar");
        if (!bar || !block.dataset.package || !block.dataset.version) continue;
        bar.hidden = false;
        block.querySelector("[data-run]")?.addEventListener("click", () => activate(block, "run", options));
        block.querySelector("[data-edit]")?.addEventListener("click", () => activate(block, "edit", options));
        block.querySelector("pre")?.addEventListener("click", event => {
            if (String(getSelection?.() ?? "").length === 0 && !blocks.get(block)?.code?.editing)
                activate(block, "edit", { ...options, point: { x: event.clientX, y: event.clientY } })
                    .catch(error => console.warn("[froglet] the editor could not open:", error));
        });
    }
}
