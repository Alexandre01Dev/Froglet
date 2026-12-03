// The editor frame of froglet-embed/1 (Docs/froglet/embed-protocol.md). The host opens it when a reader edits a
// runnable example: a plain text area at once, then Monaco if the registry serves it (/run/…/monaco/), with the
// Froglet grammar and a language client whose server is the page's runtime frame, reached through the host.
// The host gets the text back ("change"), runs it on Ctrl+Enter ("run") and sizes the frame ("height").
//
// Opaque origin (sandboxed by the registry): no cookie, no storage, no access to the host page.

import { message, parseHostToEditor } from "./froglet-embed.js";

const DOCUMENT_URI = "file:///frogpkg/example/main.flet";
const CHANGE_DEBOUNCE_MS = 150;
const LINE_HEIGHT = 20;
const PADDING = 16;
const root = document.getElementById("editor");

let hostOrigin = null;
let editor = null;            // { getValue(), setValue(text), markers(diagnostics), height() }
let changeTimer = null;
let nextRequest = 1;
const waiting = new Map();    // lsp requestId → { resolve, reject }

function send(type, fields) {
    window.parent.postMessage(message(type, fields), hostOrigin ?? "*");
}

function changed() {
    clearTimeout(changeTimer);
    changeTimer = setTimeout(() => send("change", { source: editor.getValue() }), CHANGE_DEBOUNCE_MS);
    reportHeight();
}

/** Ctrl+Enter: the text as it is now, then run (the debounced change may not have gone yet). */
function runNow() {
    clearTimeout(changeTimer);
    send("change", { source: editor.getValue() });
    send("run");
}

function reportHeight() {
    if (editor) send("height", { height: editor.height() });
}

/** The language server, as FrogletLanguageClient expects it: lsp(message) → the messages it answers with. */
const languageServer = {
    lsp(payload) {
        const requestId = `e${nextRequest++}`;
        return new Promise((resolve, reject) => {
            waiting.set(requestId, { resolve, reject });
            send("lsp", { requestId, message: payload });
            setTimeout(() => {
                if (waiting.delete(requestId)) reject(new Error("The language server did not answer."));
            }, 30_000);
        });
    },
};

function plainEditor(text) {
    const area = document.createElement("textarea");
    area.spellcheck = false;
    area.value = text;
    area.setAttribute("aria-label", "Example code");
    area.addEventListener("input", changed);
    area.addEventListener("keydown", event => {
        if ((event.ctrlKey || event.metaKey) && event.key === "Enter") { event.preventDefault(); runNow(); }
    });
    root.replaceChildren(area);
    area.focus();
    const lines = () => area.value.split("\n").length;
    return {
        getValue: () => area.value,
        setValue: value => { area.value = value; },
        markers() {},
        height: () => Math.max(area.scrollHeight, lines() * LINE_HEIGHT + 24),
    };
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

async function upgrade(theme, language) {
    let monaco;
    try {
        monaco = await loadMonaco();
    } catch {
        return;   // the text area stays
    }
    const { registerFrogletLanguage, FrogletLanguageClient } = await import("./froglet-monaco.js");
    const meta = await fetch("froglet-language.json").then(response => response.json());
    registerFrogletLanguage(monaco, meta);
    const text = editor.getValue();
    const model = monaco.editor.createModel(text, "froglet", monaco.Uri.parse(DOCUMENT_URI));
    root.replaceChildren();
    const instance = monaco.editor.create(root, {
        model, theme: theme === "dark" ? "froglet-dark" : "froglet-light", automaticLayout: true, minimap: { enabled: false },
        fontSize: 13, lineHeight: LINE_HEIGHT, tabSize: 4, scrollBeyondLastLine: false, padding: { top: 8, bottom: 8 },
        fixedOverflowWidgets: true, scrollbar: { alwaysConsumeMouseWheel: false },
    });
    instance.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, runNow);
    model.onDidChangeContent(changed);
    instance.onDidContentSizeChange(reportHeight);
    instance.focus();
    if (language) {
        const client = new FrogletLanguageClient(monaco, languageServer, meta, { documentUri: DOCUMENT_URI });
        client.start(model).catch(() => {});
    }
    editor = {
        getValue: () => model.getValue(),
        setValue: value => model.setValue(value),
        markers(diagnostics) {
            monaco.editor.setModelMarkers(model, "froglet-run", diagnostics.filter(d => d.line > 0).map(d => ({
                severity: d.severity === "warning" ? monaco.MarkerSeverity.Warning : monaco.MarkerSeverity.Error,
                message: `${d.code}: ${d.message}`,
                startLineNumber: d.line, startColumn: Math.max(1, d.column),
                endLineNumber: Math.max(d.line, d.endLine), endColumn: Math.max(d.endColumn, d.column + 1),
            })));
        },
        height: () => instance.getContentHeight() + PADDING,
    };
    reportHeight();
}

window.addEventListener("message", event => {
    if (event.source !== window.parent) return;
    const request = parseHostToEditor(event.data);
    if (!request) return;
    if (request.type === "init") {
        if (editor) return;
        hostOrigin = event.origin === "null" ? "*" : event.origin;
        document.documentElement.dataset.theme = request.theme;
        editor = plainEditor(request.source);
        reportHeight();
        upgrade(request.theme, request.language);
        return;
    }
    if (!editor || (hostOrigin !== "*" && event.origin !== hostOrigin)) return;
    if (request.type === "set") {
        editor.setValue(request.source);
        editor.markers([]);
        reportHeight();
    } else if (request.type === "markers") {
        editor.markers(request.diagnostics);
    } else if (request.type === "lsp") {
        const entry = waiting.get(request.requestId);
        if (!entry) return;
        waiting.delete(request.requestId);
        request.error ? entry.reject(new Error(request.error)) : entry.resolve(request.messages);
    }
});

new ResizeObserver(reportHeight).observe(document.body);
send("ready");
