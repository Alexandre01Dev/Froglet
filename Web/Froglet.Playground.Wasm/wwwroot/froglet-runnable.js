// Runnable examples, the host side of froglet-embed/1 (Docs/froglet/embed-protocol.md). frogpkg's pages load this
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
//   first Edit  the same, plus the editor frame and Monaco; the language server is the runtime frame's
//   next runs   nothing: the runtime is shared by every example on the page; a time limit or Stop replaces its
//               worker, the frame stays
//
// Blocks: an element with data-froglet-run, data-package and data-version (optional: data-surface, default
// "console"; data-run-on-edit) holding a <pre><code> and a .run-bar with [data-run] and [data-edit] buttons.
// Elements are created and filled with textContent: nothing a frame sends becomes markup.

import { PROTOCOL, message, parseEditorToHost, parseRuntimeToHost } from "./froglet-embed.js";

export { PROTOCOL };

const BASE = new URL(".", import.meta.url);
const MIN_EDITOR_HEIGHT = 120;
const MAX_EDITOR_HEIGHT = 900;
const RUN_ON_EDIT_DEBOUNCE_MS = 400;

// ───────────────────────────── surfaces ─────────────────────────────

const surfaceFactories = new Map();

/**
 * An output surface: where a run's events are shown. It owns one DOM region under its block.
 *   factory(block) → { element, start(runId), status(text), event(event), dispose() }
 * Events: { kind: "started" } · { kind: "stdout" | "stderr", text, truncated } · { kind: "diagnostics", diagnostics }
 * · { kind: "exit", code, wallMs, reason }. A later surface (a live preview in its own frame) registers the same way.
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

    return {
        element,
        start() { output.replaceChildren(); wrote = false; state.textContent = "Running…"; },
        status(text) { state.textContent = text; },
        event(event) {
            if (event.kind === "stdout") {
                write(event.text);
                if (event.truncated) write("\n[output cut]\n", "note");
            } else if (event.kind === "stderr") {
                write(event.text, "stderr");
            } else if (event.kind === "exit") {
                if (!wrote) write(event.reason === "cancelled" ? "(replaced by a newer run)" : "(no output)", "note");
                const how = { timeout: "time limit reached", stopped: "stopped", cancelled: "replaced", failed: "could not run" }[event.reason];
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

    async run(runId, source, onEvent) {
        await this.ready;
        this.listeners.set(runId, onEvent);
        this.post("run", { runId, files: { "main.flet": source } });
    }

    async stop(runId) {
        await this.ready;
        this.post("stop", { runId });
    }

    /** Relays one LSP request of an editor frame; resolves to the runtime's answer (messages or error). */
    async lsp(requestId, payload) {
        await this.ready;
        const key = `h${requestId}`;
        return new Promise(resolve => {
            this.lspWaiting.set(key, { resolve });
            this.post("lsp", { requestId: key, message: payload });
        }).then(answer => ({ ...answer, requestId }));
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

function stateOf(block, frames) {
    let state = blocks.get(block);
    if (state) return state;
    const pre = block.querySelector("pre");
    const original = pre?.querySelector("code")?.textContent ?? pre?.textContent ?? "";
    state = {
        block, frames, pre, original, source: original, runId: null, surface: null, editor: null, runTimer: null,
        runtime: runtimeFor(frames, { name: block.dataset.package, version: block.dataset.version }),
        runButton: block.querySelector("[data-run]"),
        editButton: block.querySelector("[data-edit]"),
        stopButton: null, resetButton: null,
        highlighted: pre ?? null,   // the server's highlighted block, put back by Reset
    };
    const bar = block.querySelector(".run-bar");
    state.stopButton = button("Stop", "data-stop");
    state.resetButton = button("Reset", "data-reset");
    state.stopButton.hidden = true;
    state.resetButton.hidden = true;
    state.editButton?.after(state.stopButton, state.resetButton);
    if (!state.editButton) bar?.append(state.stopButton, state.resetButton);
    state.stopButton.addEventListener("click", () => stop(state));
    state.resetButton.addEventListener("click", () => reset(state));
    state.runtime.statusListeners.add(status => {
        if (!state.surface) return;
        if (status.state === "loading") state.surface.status("Loading Froglet…");
        else if (status.state === "failed") state.surface.status(`Could not load: ${status.message ?? "unknown reason"}`);
        else if (status.state === "loaded" && state.runId) state.surface.status(`Loaded in ${status.ms} ms · running…`);
    });
    blocks.set(block, state);
    return state;
}

function button(text, attribute) {
    const element = document.createElement("button");
    element.type = "button";
    element.className = "btn btn-sm";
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

function run(state) {
    const runId = `r${nextRun++}`;
    state.runId = runId;
    const surface = surfaceOf(state);
    surface.start(runId);
    if (state.runtime.state === "starting" || state.runtime.state === "loading") surface.status("Loading Froglet…");
    state.stopButton.hidden = false;
    // The download the Run buttons announced happens once per page: from now on they just run.
    for (const other of document.querySelectorAll("[data-froglet-run] [data-run]")) {
        other.textContent = "Run";
        other.removeAttribute("title");
    }
    state.runtime.run(runId, state.source, event => {
        if (state.runId !== runId && event.kind !== "exit") return;
        surface.event(event);
        if (event.kind === "diagnostics") state.editor?.post("markers", { diagnostics: event.diagnostics });
        if (event.kind === "exit" && state.runId === runId) {
            state.runId = null;
            state.stopButton.hidden = true;
        }
    });
}

function stop(state) {
    if (state.runId) state.runtime.stop(state.runId);
}

function reset(state) {
    state.source = state.original;
    if (state.editor) state.editor.post("set", { source: state.original });
    else if (state.highlighted && state.pre && state.pre !== state.highlighted) {
        state.pre.replaceWith(state.highlighted);
        state.pre = state.highlighted;
    }
    state.resetButton.hidden = true;
    state.surface?.dispose();
    state.surface = null;
}

function theme() {
    const root = document.documentElement;
    const chosen = root.getAttribute("data-theme");
    if (chosen === "dark" || chosen === "light") return chosen;
    return matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
}

/** Closes an editor: its text stays, as plain code, where the frame was. */
function closeEditor(state) {
    const editor = state.editor;
    if (!editor) return;
    editor.dispose();
    state.editor = null;
    const pre = document.createElement("pre");
    const code = document.createElement("code");
    code.className = "language-froglet";
    code.textContent = state.source;
    pre.append(code);
    editor.frame.replaceWith(pre);
    state.pre = pre;
    if (state.editButton) state.editButton.hidden = false;
    if (openEditor === state) openEditor = null;
}

function edit(state) {
    if (state.editor) return;
    if (openEditor && openEditor !== state) closeEditor(openEditor);
    openEditor = state;
    const origin = framesOrigin(state.frames);
    const frame = sandboxedFrame("runnable-editor");
    frame.title = `Edit the example of ${state.block.dataset.package} ${state.block.dataset.version}`;
    frame.style.height = `${Math.max(MIN_EDITOR_HEIGHT, (state.pre?.offsetHeight ?? 0) + 2)}px`;
    frame.src = frameUrl(state.frames, "editor.html");
    const post = (type, fields) => frame.contentWindow?.postMessage(message(type, fields), origin);
    function onMessage(event) {
        if (event.source !== frame.contentWindow || event.origin !== origin) return;
        const data = parseEditorToHost(event.data);
        if (!data) return;
        if (data.type === "ready") {
            post("init", { source: state.source, theme: theme(), language: true });
        } else if (data.type === "change") {
            state.source = data.source;
            state.resetButton.hidden = state.source === state.original;
            if ("runOnEdit" in state.block.dataset) {
                clearTimeout(state.runTimer);
                state.runTimer = setTimeout(() => run(state), RUN_ON_EDIT_DEBOUNCE_MS);
            }
        } else if (data.type === "run") {
            run(state);
        } else if (data.type === "height") {
            frame.style.height = `${Math.min(MAX_EDITOR_HEIGHT, Math.max(MIN_EDITOR_HEIGHT, Math.round(data.height)))}px`;
        } else if (data.type === "lsp") {
            state.runtime.lsp(data.requestId, data.message).then(answer =>
                post("lsp", answer.error ? { requestId: answer.requestId, error: answer.error } : { requestId: answer.requestId, messages: answer.messages }));
        }
    }
    window.addEventListener("message", onMessage);
    state.editor = { frame, post, dispose: () => window.removeEventListener("message", onMessage) };
    state.pre?.replaceWith(frame);
    if (state.editButton) state.editButton.hidden = true;
}

/**
 * Acts on one block: "run", "edit". frogpkg's app.js calls it on the click that loaded this module; enhance()
 * wires the buttons itself for other sites.
 * @param {Element} block an element with data-froglet-run
 * @param {"run"|"edit"} action
 * @param {{ frames?: string }} [options] the run origin's folder serving runtime.html and editor.html (default:
 *        this module's folder, which must then be on another origin than the page)
 */
export function activate(block, action, options = {}) {
    if (!block?.dataset?.package || !block.dataset.version) return;
    const frames = new URL(options.frames ?? BASE, location.href).href;
    const state = stateOf(block, frames);
    if (action === "edit") {
        edit(state);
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
        const bar = block.querySelector(".run-bar");
        if (!bar || !block.dataset.package || !block.dataset.version) continue;
        bar.hidden = false;
        block.querySelector("[data-run]")?.addEventListener("click", () => activate(block, "run", options));
        block.querySelector("[data-edit]")?.addEventListener("click", () => activate(block, "edit", options));
        block.querySelector("pre")?.addEventListener("click", () => {
            if (String(getSelection?.() ?? "").length === 0) activate(block, "edit", options);
        });
    }
}
