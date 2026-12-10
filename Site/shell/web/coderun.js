// The site's code runner, in the page: it answers the "Run" of Ribbit's <CodeBlock> without a server.
//
// A block sends {"coderun":2,"id":…,"files":{…},"stdin":…} on the page's channel "coderun" (froglet.channel); this
// script compiles and runs the files with Froglet's playground runtime (Web/Froglet.Playground.Wasm: the compiler and
// the VM in WebAssembly, in a worker), then answers with froglet.message("coderun", result): CodeRunJson's result
// (ok, exitCode, stdout, stderr, diagnostics) plus the block's id.
//
// The runtime (runner/, about 3 MB) loads on the first touch of a block, so a reader who never runs anything never
// downloads it. A site built without --runner has no runner/ folder: the block then says the runner did not answer,
// and keeps the expected output, which the build checked by running it.
const runnerBase = new URL("runner/", import.meta.url);
const RUN_TIMEOUT_MS = 10_000;
let loading = null;

function load() {
    loading ??= import(new URL("froglet-playground.js", runnerBase).href).then((module) => {
        const playground = new module.FrogletPlayground({ baseUrl: runnerBase.href });
        return playground.ready.then(() => playground);
    });
    loading.catch(() => { loading = null; });
    return loading;
}

function answer(result) {
    globalThis.froglet?.message("coderun", JSON.stringify(result));
}

async function run(payload) {
    let request;
    try {
        request = JSON.parse(payload);
    } catch {
        return;
    }
    if (!request || request.coderun !== 2) return;
    // {"coderun":2,"type":"warm"}: a block is about to be run (it was opened for editing, or Run was pointed at).
    // Load the runtime, and answer nothing.
    if (request.type === "warm") {
        load().catch(() => {});
        return;
    }
    try {
        const playground = await load();
        const result = await playground.runRequest(
            { files: request.files ?? {}, stdin: request.stdin ?? null },
            { timeoutMs: RUN_TIMEOUT_MS });
        answer({ ...result, id: request.id });
    } catch (error) {
        const message = `The runner in this page could not start: ${error?.message ?? error}`;
        answer({
            id: request.id, ok: false, exitCode: 70, stdout: "", stderr: message + "\n",
            diagnostics: [{ code: "FLETPG00", message, severity: "error", phase: "host", line: 1, column: 1 }],
        });
    }
}

// Start loading as soon as the reader reaches for a block (a click, a tap, the keyboard), before "Run".
for (const type of ["pointerdown", "focusin"]) {
    document.addEventListener(type, (event) => {
        if (event.target instanceof Element && event.target.closest('[data-ribbit="codeblock"]')) load().catch(() => {});
    }, { capture: true, passive: true });
}

// froglet.channel receives every channel of the page: keep "coderun", hand the others to what was there before.
function install() {
    const froglet = globalThis.froglet;
    if (!froglet) {
        setTimeout(install, 25);
        return;
    }
    const before = froglet.channel;
    froglet.channel = (channel, payload) => {
        if (channel === "coderun") run(payload);
        else if (before) before(channel, payload);
    };
}
install();
