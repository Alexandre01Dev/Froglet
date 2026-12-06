// The Froglet Playground page: Monaco + the Froglet language server (wasm) for editing, a
// second wasm runtime for running. Two runtimes so that a program that loops never delays a
// completion, and stopping it never restarts the language server.

import { FrogletPlayground } from "./froglet-playground.js";
import { registerFrogletLanguage, FrogletLanguageClient } from "./froglet-monaco.js";
import { examples } from "./examples.js";

const MONACO = "https://cdn.jsdelivr.net/npm/monaco-editor@0.52.2/min";
const STORAGE_KEY = "froglet-playground:source";
const isMac = /Mac|iPhone|iPad/.test(navigator.platform);

const $ = id => document.getElementById(id);
const ui = {
    example: $("example"), run: $("run"), stop: $("stop"), share: $("share"), clear: $("clear"),
    timeout: $("timeout"), stdin: $("stdin"), stdinPane: $("stdin-pane"), output: $("output"),
    summary: $("run-summary"), problems: $("problems"), problemCount: $("problem-count"),
    engine: $("engine-status"), lsp: $("lsp-status"), cursor: $("cursor"), versions: $("versions"),
    editor: $("editor"), shortcut: $("run-shortcut"),
};
ui.shortcut.textContent = isMac ? "⌘ ↵" : "Ctrl ↵";

const runner = new FrogletPlayground();
const language = new FrogletPlayground();
const state = { lspDiagnostics: [], runDiagnostics: [], lspReady: false, running: false, lastResult: null, editor: null };
// Read by the proof driver (test/browser-proof.mjs); runnerRun measures warm runs.
state.runnerRun = source => runner.run(source);
globalThis.frogletPlaygroundPage = state;

// ── Storage and sharing (both optional: private windows may refuse) ─────────

function safeStorage(action) {
    try { return action(localStorage); } catch { return null; }
}

function encodeSource(text) {
    const bytes = new TextEncoder().encode(text);
    let binary = "";
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/={1,2}$/, ""); // base64 pads with at most two
}

function decodeSource(encoded) {
    const binary = atob(encoded.replace(/-/g, "+").replace(/_/g, "/"));
    return new TextDecoder().decode(Uint8Array.from(binary, c => c.charCodeAt(0)));
}

function initialSource() {
    const match = location.hash.match(/^#code=([\w-]+)/);
    if (match) {
        try { return decodeSource(match[1]); } catch { /* a broken link falls through */ }
    }
    return safeStorage(storage => storage.getItem(STORAGE_KEY)) ?? examples[0].source;
}

function toast(message) {
    const element = document.createElement("div");
    element.className = "toast";
    element.setAttribute("role", "status");
    element.textContent = message;
    document.body.append(element);
    setTimeout(() => element.remove(), 2200);
}

// ── Status ──────────────────────────────────────────────────────────────────

function setEngine(stateName, label) {
    ui.engine.dataset.state = stateName;
    ui.engine.querySelector(".label").textContent = label;
}

runner.ready.then(
    ({ info, bootMs }) => {
        setEngine("ready", "Ready");
        ui.run.disabled = false;
        state.runtimeLabel = `${info.runtime} · WebAssembly`;
        renderVersions();
        state.bootMs = bootMs;
    },
    error => setEngine("error", `Engine unavailable: ${error.message}`));

function renderVersions() {
    ui.versions.textContent = [state.languageVersion && `Froglet ${state.languageVersion}`, state.runtimeLabel]
        .filter(Boolean).join(" · ");
}

// ── Problems panel ──────────────────────────────────────────────────────────

const severityLabel = { error: "Error", warning: "Warning", information: "Information", hint: "Hint" };
const phaseLabel = { compile: "compilation", runtime: "runtime", host: "playground" };

function lspToProblem(d) {
    const severity = { 1: "error", 2: "warning", 3: "information", 4: "hint" }[d.severity] ?? "error";
    return {
        severity, code: d.code, message: d.message, phase: "compile",
        line: d.range.start.line + 1, column: d.range.start.character + 1,
    };
}

function renderProblems() {
    // Live analysis covers compile errors; a run adds what only running can find.
    const compileFromRun = state.lspReady ? [] : state.runDiagnostics.filter(d => d.phase === "compile");
    // A stop (time limit, the Stop button) is told by the output panel, not listed as a problem.
    const problems = [
        ...state.lspDiagnostics.map(lspToProblem),
        ...compileFromRun,
        ...state.runDiagnostics.filter(d => d.phase !== "compile" && d.code !== "FLETPG01" && d.code !== "FLETPG05"),
    ];

    ui.problems.replaceChildren();
    if (problems.length === 0) {
        const empty = document.createElement("li");
        empty.className = "empty";
        empty.textContent = "No problems.";
        ui.problems.append(empty);
    }
    for (const problem of problems) {
        const item = document.createElement("li");
        const button = document.createElement("button");
        button.type = "button";
        button.className = "problem";
        button.dataset.severity = problem.severity;
        button.setAttribute("aria-label", problem.phase === "host"
            ? `${severityLabel[problem.severity] ?? "Error"}: ${problem.message}`
            : `${severityLabel[problem.severity] ?? "Error"} at line ${problem.line}, column ${problem.column}: ${problem.message}`);
        const icon = document.createElement("span");
        icon.className = "icon";
        const message = document.createElement("span");
        message.className = "message";
        message.textContent = problem.message;
        const code = document.createElement("span");
        code.className = "code";
        code.textContent = problem.code;
        message.append(code);
        if (problem.phase && problem.phase !== "compile") {
            const phase = document.createElement("span");
            phase.className = "phase";
            phase.textContent = `· ${phaseLabel[problem.phase] ?? problem.phase}`;
            message.append(phase);
        }
        const where = document.createElement("span");
        where.className = "where";
        // Playground problems (truncated output, a failure of the runtime) have no place in the code.
        const located = problem.phase !== "host";
        where.textContent = located ? `${problem.line}:${problem.column}` : "";
        button.append(icon, message, where);
        if (located) button.addEventListener("click", () => state.editor.reveal(problem.line, problem.column));
        else button.disabled = true;
        item.append(button);
        ui.problems.append(item);
    }

    const errors = problems.filter(p => p.severity === "error").length;
    ui.problemCount.hidden = problems.length === 0;
    ui.problemCount.textContent = String(problems.length);
    ui.problemCount.classList.toggle("warning", errors === 0);
}

// ── Output panel ────────────────────────────────────────────────────────────

const number = new Intl.NumberFormat("en-US");

function formatMs(ms) {
    if (ms == null) return "";
    return ms < 10 ? `${ms.toFixed(1)} ms` : `${number.format(Math.round(ms))} ms`;
}

function renderOutput(result) {
    ui.output.replaceChildren();
    if (result.stdout) {
        ui.output.append(Object.assign(document.createElement("span"), { className: "stdout", textContent: result.stdout }));
    }
    // What the command line would print on stderr: the compile errors, or the runtime error.
    if (result.stderr && !result.timedOut && !result.stopped) {
        ui.output.append(Object.assign(document.createElement("span"), { className: "stderr", textContent: result.stderr.trimEnd() }));
    }

    const meta = document.createElement("span");
    meta.className = "meta";
    const parts = [];
    if (result.exitCode === 0) {
        parts.push("Finished");
    } else if (result.timedOut) {
        meta.classList.add("stopped");
        parts.push(`Stopped: time limit reached (${Number(ui.timeout.value) / 1000} s)`);
    } else if (result.stopped) {
        meta.classList.add("stopped");
        parts.push("Stopped on request");
    } else if (result.diagnostics.some(d => d.code === "FLET5001")) {
        meta.classList.add("stopped");
        parts.push("Stopped: instruction budget exhausted");
    } else if (result.exitCode === 1) {
        meta.classList.add("failed");
        parts.push("The program does not compile");
    } else {
        meta.classList.add("failed");
        parts.push("Runtime error");
    }
    parts.push(`exit code ${result.exitCode}`);
    if (result.stdoutTruncated) parts.push("output truncated");
    meta.textContent = parts.join(" · ");
    if (!result.stdout && result.exitCode === 0) {
        ui.output.append(Object.assign(document.createElement("span"), { className: "stdout placeholder", textContent: "(no output)" }));
    }
    ui.output.append(meta);

    const timing = [];
    if (result.timings?.compileMs != null) timing.push(`compilation ${formatMs(result.timings.compileMs)}`);
    if (result.timings?.runMs) timing.push(`run ${formatMs(result.timings.runMs)}`);
    if (result.instructions) timing.push(`${number.format(result.instructions)} instructions`);
    ui.summary.textContent = timing.join(" · ");
}

// ── Running ─────────────────────────────────────────────────────────────────

async function run() {
    if (state.running || ui.run.disabled) return;
    state.running = true;
    ui.run.disabled = true;
    ui.stop.hidden = false;
    setEngine("running", "Running…");
    ui.summary.textContent = "";
    ui.output.replaceChildren(Object.assign(document.createElement("span"), { className: "placeholder", textContent: "Running…" }));

    const source = state.editor.getValue();
    const stdin = ui.stdin.value;
    try {
        const result = await runner.run(source, { stdin: stdin === "" ? null : stdin, timeoutMs: Number(ui.timeout.value) });
        state.lastResult = result;
        state.runDiagnostics = result.diagnostics;
        state.editor.setRunMarkers(result.diagnostics.filter(d => d.phase === "runtime"));
        renderOutput(result);
        renderProblems();
        setEngine("ready", "Ready");
        state.runs = (state.runs ?? 0) + 1;
    } catch (error) {
        // A runner that fails (its worker gone) must not leave Run disabled for good.
        ui.output.replaceChildren(Object.assign(document.createElement("span"), { className: "placeholder", textContent: `The run failed: ${error?.message ?? error}` }));
        setEngine("error", "Run failed");
    } finally {
        state.running = false;
        ui.stop.hidden = true;
        ui.run.disabled = false;
    }
}

ui.run.addEventListener("click", () => void run()); // run settles on its own: a failure is shown in the output
ui.stop.addEventListener("click", () => runner.stop());
function clearOutput() {
    ui.output.replaceChildren(Object.assign(document.createElement("span"), { className: "placeholder", textContent: "The program's output will appear here." }));
    ui.summary.textContent = "";
    state.runDiagnostics = [];
    state.editor.setRunMarkers([]);
    renderProblems();
}
ui.clear.addEventListener("click", clearOutput);
document.addEventListener("keydown", event => {
    if (event.key === "Enter" && (event.metaKey || event.ctrlKey)) {
        event.preventDefault();
        void run();
    }
});

for (const example of examples) {
    const option = document.createElement("option");
    option.value = example.id;
    option.textContent = example.title;
    ui.example.append(option);
}
ui.example.addEventListener("change", () => {
    const example = examples.find(e => e.id === ui.example.value);
    if (!example) return;
    state.editor.setValue(example.source);
    state.lspDiagnostics = [];
    state.client?.flush();   // analyse the new text now, not after the typing debounce
    ui.stdin.value = example.stdin ?? "";
    ui.stdinPane.open = Boolean(example.stdin);
    // The previous output belongs to another program.
    clearOutput();
    ui.example.selectedIndex = 0;
    state.editor.focus();
});

ui.share.addEventListener("click", async () => {
    const url = `${location.origin}${location.pathname}#code=${encodeSource(state.editor.getValue())}`;
    history.replaceState(null, "", url);
    try {
        await navigator.clipboard.writeText(url);
        toast("Link copied to the clipboard.");
    } catch {
        toast("Link ready in the address bar.");
    }
});

// ── Editors ─────────────────────────────────────────────────────────────────

function loadMonaco() {
    return new Promise((resolve, reject) => {
        const timer = setTimeout(() => reject(new Error("Monaco did not answer")), 15_000);
        const script = document.createElement("script");
        script.src = `${MONACO}/vs/loader.js`;
        script.onerror = () => { clearTimeout(timer); reject(new Error("Monaco could not be loaded")); };
        script.onload = () => {
            // Monaco's own workers come from the CDN too: a data: URL bootstraps them.
            globalThis.MonacoEnvironment = {
                getWorkerUrl: () => `data:text/javascript;charset=utf-8,${encodeURIComponent(
                    `self.MonacoEnvironment={baseUrl:'${MONACO}/'};importScripts('${MONACO}/vs/base/worker/workerMain.js');`)}`,
            };
            globalThis.require.config({ paths: { vs: `${MONACO}/vs` } });
            globalThis.require(["vs/editor/editor.main"], () => { clearTimeout(timer); resolve(globalThis.monaco); },
                error => { clearTimeout(timer); reject(error); });
        };
        document.head.append(script);
    });
}

function monacoEditor(monaco, meta, source) {
    registerFrogletLanguage(monaco, meta);
    const dark = matchMedia("(prefers-color-scheme: dark)");
    const theme = () => (dark.matches ? "froglet-dark" : "froglet-light");
    const model = monaco.editor.createModel(source, "froglet", monaco.Uri.parse("file:///main.flet"));
    const editor = monaco.editor.create(ui.editor, {
        model,
        theme: theme(),
        automaticLayout: true,
        minimap: { enabled: false },
        fontFamily: getComputedStyle(document.body).getPropertyValue("--mono"),
        fontSize: 13.5,
        lineHeight: 21,
        tabSize: 4,
        scrollBeyondLastLine: false,
        padding: { top: 10, bottom: 10 },
        renderLineHighlight: "line",
        fixedOverflowWidgets: true,
        "semanticHighlighting.enabled": true,
        quickSuggestionsDelay: 80,
        ariaLabel: "Froglet code editor",
    });
    dark.addEventListener("change", () => monaco.editor.setTheme(theme()));
    editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, run);
    editor.onDidChangeCursorPosition(e => { ui.cursor.textContent = `Ln ${e.position.lineNumber}, Col ${e.position.column}`; });
    model.onDidChangeContent(() => {
        safeStorage(storage => storage.setItem(STORAGE_KEY, model.getValue()));
        monaco.editor.setModelMarkers(model, "froglet-run", []);
    });

    return {
        kind: "monaco",
        monaco, model, editor,
        getValue: () => model.getValue(),
        setValue(text) {
            // An edit, not model.setValue: loading an example can be undone.
            editor.executeEdits("example", [{ range: model.getFullModelRange(), text }]);
            // The old text's diagnostics must not be carried over onto the new one: Monaco would
            // move them along with the edit and underline unrelated code until the next analysis.
            monaco.editor.setModelMarkers(model, "froglet-lsp", []);
            const last = model.getLineCount();
            editor.setPosition({ lineNumber: last, column: model.getLineMaxColumn(last) });
            editor.revealLine(1);
        },
        focus: () => editor.focus(),
        reveal(line, column) {
            editor.setPosition({ lineNumber: line, column });
            editor.revealLineInCenterIfOutsideViewport(line);
            editor.focus();
        },
        setRunMarkers(diagnostics) {
            monaco.editor.setModelMarkers(model, "froglet-run", diagnostics.map(d => ({
                severity: monaco.MarkerSeverity.Error,
                message: d.message, code: d.code, source: "runtime",
                startLineNumber: d.line, startColumn: d.column,
                endLineNumber: d.endLine, endColumn: Math.max(d.endColumn, d.column + 1),
            })));
        },
    };
}

/** Without Monaco (offline, CDN blocked): a plain textarea, diagnostics from compile(). */
function textareaEditor(source) {
    const area = document.createElement("textarea");
    area.className = "fallback";
    area.spellcheck = false;
    area.value = source;
    area.setAttribute("aria-label", "Froglet code editor");
    ui.editor.replaceChildren(area);
    let timer;
    const analyse = async () => {
        let result;
        try {
            result = await language.compile(area.value);
        } catch (error) {
            console.warn("[playground] analysis failed:", error);
            return;
        }
        state.lspDiagnostics = result.diagnostics.map(d => ({
            severity: { error: 1, warning: 2, information: 3, hint: 4 }[d.severity] ?? 1,
            code: d.code, message: d.message,
            range: { start: { line: d.line - 1, character: d.column - 1 } },
        }));
        state.lspReady = true;
        renderProblems();
    };
    area.addEventListener("input", () => {
        safeStorage(storage => storage.setItem(STORAGE_KEY, area.value));
        clearTimeout(timer);
        timer = setTimeout(analyse, 300);
    });
    area.addEventListener("keydown", event => {
        if (event.key === "Tab") {
            event.preventDefault();
            area.setRangeText("    ", area.selectionStart, area.selectionEnd, "end");
        }
    });
    void analyse(); // settles on its own: a failed analysis is logged
    return {
        kind: "textarea",
        getValue: () => area.value,
        setValue: text => { area.value = text; void analyse(); },
        focus: () => area.focus(),
        reveal(line, column) {
            const lines = area.value.split("\n");
            const offset = lines.slice(0, line - 1).reduce((sum, l) => sum + l.length + 1, 0) + column - 1;
            area.focus();
            area.setSelectionRange(offset, offset);
        },
        setRunMarkers() {},
    };
}

async function start() {
    const source = initialSource();
    const metaPromise = fetch("froglet-language.json").then(response => response.json());
    metaPromise.then(meta => {
        state.languageVersion = String(meta.languageVersion ?? "").replace(/-implemented$/, "");
        renderVersions();
    }, () => {});
    try {
        const [monaco, meta] = await Promise.all([loadMonaco(), metaPromise]);
        state.editor = monacoEditor(monaco, meta, source);
        const client = new FrogletLanguageClient(monaco, language, meta, {
            onDiagnostics: diagnostics => { state.lspDiagnostics = diagnostics; renderProblems(); },
            onStatus: (status, info) => {
                ui.lsp.textContent = status === "ready"
                    ? `Language server ${info?.name ?? ""} ${info?.version ?? ""} · WebAssembly`
                    : "Language server: starting…";
            },
        });
        state.client = client;
        await client.start(state.editor.model);
        state.lspReady = true;
    } catch (error) {
        console.warn("[playground] Monaco unavailable, falling back to a textarea:", error);
        state.editor = textareaEditor(source);
        ui.lsp.textContent = "Plain editor (Monaco unavailable) · analysis in WebAssembly";
    }
    state.editor.focus();
    renderProblems();
    state.editorReady = true;
}

start().catch(error => console.error("[playground] could not start:", error));
