// Froglet in the browser — the public API.
//
//   import { loadFroglet } from "./froglet-playground.js";
//   const froglet = await loadFroglet();
//   const { diagnostics } = await froglet.compile(source);
//   const { stdout, diagnostics, exitCode } = await froglet.run(source, { stdin, timeoutMs: 3000 });
//
// The compiler and the VM run in a dedicated worker, so the page never freezes: a program
// stops at its instruction budget (exit code 2, FLET5001), and a run that outlives timeoutMs is
// stopped by terminating its worker (exit code 124, FLETPG01). A fresh worker is started at
// once, so the next run does not pay for it.
//
// Exit codes: 0 success · 1 compile error · 2 runtime error · 70 playground failure ·
// 124 time limit · 130 stopped by stop(). stdout is the program's output; stderr is what
// FrogletCli would print (one diagnostic per line). Diagnostics: { code, message, severity, phase, line, column, endLine,
// endColumn, start, length, help?, notes? } — lines and columns 1-based, columns in UTF-16
// code units, start/length UTF-16 offsets into the source.

export const DEFAULT_TIMEOUT_MS = 5000;
const BOOT_TIMEOUT_MS = 120_000;

const EXIT_TIMEOUT = 124;
const EXIT_STOPPED = 130;
const EXIT_PLAYGROUND = 70;

/** A worker for a module URL, same origin or not (a cross-origin worker needs a blob shim). */
function spawnWorker(moduleUrl) {
    // The document's origin, not its URL's: in a sandboxed frame with an opaque origin they differ ("null"), and only
    // the blob shim can start a worker there.
    const origin = globalThis.origin ?? globalThis.location?.origin;
    if (new URL(moduleUrl).origin === origin)
        return new Worker(moduleUrl, { type: "module", name: "froglet" });
    const shim = URL.createObjectURL(new Blob(
        [`import ${JSON.stringify(String(moduleUrl))};`], { type: "text/javascript" }));
    const worker = new Worker(shim, { type: "module", name: "froglet" });
    setTimeout(() => URL.revokeObjectURL(shim), 60_000);
    return worker;
}

function hostFailure(code, message, extra = {}) {
    return {
        ok: false,
        exitCode: EXIT_PLAYGROUND,
        stdout: "",
        stderr: `${code}: ${message}\n`,
        stdoutTruncated: false,
        instructions: 0,
        diagnostics: [{
            code, message, severity: "error", phase: "host",
            line: 1, column: 1, endLine: 1, endColumn: 1, start: 0, length: 0,
        }],
        ...extra,
    };
}

/** One runtime in one worker; requests are answered in order. */
class WorkerChannel {
    constructor(moduleUrl) {
        this.worker = spawnWorker(moduleUrl);
        this.nextId = 1;
        this.waiting = new Map();
        this.ready = new Promise((resolve, reject) => {
            const timer = setTimeout(() => reject(new Error("Froglet runtime did not start in time.")), BOOT_TIMEOUT_MS);
            this.worker.onmessage = ({ data }) => {
                if (data?.type === "ready") { clearTimeout(timer); resolve(data); return; }
                if (data?.type === "boot-failed") { clearTimeout(timer); reject(new Error(data.error)); return; }
                const entry = this.waiting.get(data.id);
                if (!entry) return;
                this.waiting.delete(data.id);
                data.ok ? entry.resolve(data.result) : entry.reject(new Error(data.error));
            };
            this.worker.onerror = event => {
                clearTimeout(timer);
                const error = new Error(event.message || "Froglet worker failed.");
                reject(error);
                for (const entry of this.waiting.values()) entry.reject(error);
                this.waiting.clear();
            };
        });
        this.ready.catch(() => {});
    }

    request(op, args) {
        const id = this.nextId++;
        return new Promise((resolve, reject) => {
            this.waiting.set(id, { resolve, reject });
            this.worker.postMessage({ id, op, args });
        });
    }

    terminate() {
        this.worker.terminate();
        const error = new Error("terminated");
        for (const entry of this.waiting.values()) entry.reject(error);
        this.waiting.clear();
    }
}

/** The runtime on the page's own thread ({ isolation: "none" }): no time limit possible. */
class InlineChannel {
    constructor(runtimeUrl) {
        this.ready = import(runtimeUrl)
            .then(module => module.startFrogletRuntime())
            .then(runtime => { this.runtime = runtime; return { info: runtime.info, bootMs: runtime.bootMs }; });
        this.ready.catch(() => {});
    }

    async request(op, args) {
        await this.ready;
        return this.runtime.handle(op, args);
    }

    terminate() {}
}

export class FrogletPlayground {
    /**
     * @param {object} [options]
     * @param {string|URL} [options.baseUrl] Folder holding froglet-worker.js and _framework/
     *        (default: this module's folder).
     * @param {"worker"|"none"} [options.isolation] "worker" (default) runs Froglet off the page's
     *        thread and enforces timeoutMs; "none" runs it on the page's thread.
     */
    constructor(options = {}) {
        const base = new URL(options.baseUrl ?? ".", import.meta.url);
        if (!base.href.endsWith("/")) base.href += "/";
        this.baseUrl = base.href;
        this.isolation = options.isolation === "none" ? "none" : "worker";
        this.timeouts = 0;
        this._stopCurrent = null;
        this._tail = Promise.resolve();
        this._packages = null;
        this._channel = this._spawn();
        /** Resolves to { info, bootMs } once the runtime has started. */
        this.ready = this._channel.ready;
    }

    _spawn() {
        return this.isolation === "none"
            ? new InlineChannel(new URL("froglet-runtime.js", this.baseUrl).href)
            : new WorkerChannel(new URL("froglet-worker.js", this.baseUrl).href);
    }

    /** Serialises calls: one request at a time per runtime, each timed from when it starts. */
    _enqueue(task) {
        const result = this._tail.then(task, task);
        this._tail = result.catch(() => {});
        return result;
    }

    async _call(op, args, timeoutMs) {
        let channel = this._channel;
        try {
            await channel.ready;
        } catch (error) {
            return { failed: hostFailure("FLETPG03", `The Froglet runtime could not start: ${error.message}`) };
        }
        // A runtime started after a stop or a time limit gets the packages again before its first request.
        if (this._packages && channel.packages !== this._packages) {
            let loaded;
            try {
                loaded = await channel.request("packages", { packages: this._packages });
            } catch (error) {
                return { failed: hostFailure("FLETPG06", `The packages could not be loaded: ${error.message}`) };
            }
            if (!loaded?.ok)
                return { failed: hostFailure("FLETPG06", loaded?.error ?? "The packages could not be loaded.") };
            channel.packages = this._packages;
        }

        if (this.isolation === "none" || !(timeoutMs > 0) || !Number.isFinite(timeoutMs)) {
            try {
                return { result: await channel.request(op, args) };
            } catch (error) {
                return { failed: hostFailure("FLETPG02", `The playground failed: ${error.message}`) };
            }
        }

        let timer;
        const started = performance.now();
        const outcome = await Promise.race([
            channel.request(op, args).then(result => ({ result }), error => ({ error })),
            new Promise(resolve => { timer = setTimeout(() => resolve({ timedOut: true }), timeoutMs); }),
            new Promise(resolve => { this._stopCurrent = () => resolve({ stopped: true }); }),
        ]);
        clearTimeout(timer);
        this._stopCurrent = null;

        if (outcome.stopped) {
            channel.terminate();
            this._channel = this._spawn();
            this.ready = this._channel.ready;
            return {
                failed: {
                    ...hostFailure("FLETPG05", "Execution was stopped on request."),
                    exitCode: EXIT_STOPPED,
                    stopped: true,
                },
            };
        }
        if (outcome.timedOut) {
            // The only way to stop a busy wasm thread: drop the worker, start the next one now.
            this.timeouts++;
            channel.terminate();
            this._channel = this._spawn();
            this.ready = this._channel.ready;
            const elapsed = Math.round(performance.now() - started);
            return {
                failed: {
                    ...hostFailure("FLETPG01", `Execution was stopped after ${elapsed} ms: the time limit is ${timeoutMs} ms.`),
                    exitCode: EXIT_TIMEOUT,
                    timedOut: true,
                },
            };
        }
        if (outcome.error) {
            // A crashed runtime is not reused.
            channel.terminate();
            this._channel = this._spawn();
            this.ready = this._channel.ready;
            return { failed: hostFailure("FLETPG02", `The playground failed: ${outcome.error.message}`) };
        }
        return { result: outcome.result };
    }

    /**
     * Compiles without running.
     * @returns {Promise<{ ok: boolean, exitCode: number, diagnostics: object[], timings: object }>}
     */
    compile(source, { timeoutMs = 10_000 } = {}) {
        return this._enqueue(async () => {
            const { result, failed } = await this._call("compile", { source }, timeoutMs);
            return result ?? failed;
        });
    }

    /**
     * Compiles and runs.
     * @param {string} source
     * @param {object} [options]
     * @param {string} [options.stdin] What readLine() reads, line by line.
     * @param {number} [options.timeoutMs] Wall-clock limit (default 5000; worker isolation only).
     * @param {number} [options.maxInstructions] VM instruction budget (default 10 000 000).
     * @param {number} [options.maxOutputChars] Output cap (default 1 048 576).
     * @param {boolean} [options.traceValues] Also answer with values: [{ line, name, count, last, values, more }],
     *        what each line assigned or computed (a little slower: the instructions the trace watches leave the VM's fast path).
     * @returns {Promise<{ ok: boolean, exitCode: number, stdout: string, stdoutTruncated: boolean,
     *           diagnostics: object[], instructions: number, timings?: object, timedOut?: boolean,
     *           wallMs: number }>}
     */
    run(source, { stdin = null, timeoutMs = DEFAULT_TIMEOUT_MS, maxInstructions = 0, maxOutputChars = 0, traceValues = false } = {}) {
        return this._enqueue(async () => {
            const started = performance.now();
            const { result, failed } = await this._call(
                "run", { source, stdin, maxInstructions, maxOutputChars, traceValues: traceValues === true }, timeoutMs);
            const answer = result ?? failed;
            answer.wallMs = Math.round((performance.now() - started) * 1000) / 1000;
            return answer;
        });
    }

    /**
     * Runs a whole Froglet.CodeRun request, as frog examples check runs it: several files, standard input, the
     * capabilities the example declares (one this runtime does not give ends the run with exit 69 and reason
     * "not-runnable"), an instruction budget, an output cap, a trace of values.
     * @param {{ files: Record<string, string>, stdin?: string|null, caps?: string[], budget?: number,
     *           outputLimit?: number, trace?: boolean }} request
     * @param {object} [options]
     * @param {number} [options.timeoutMs] Wall-clock limit (default 5000; worker isolation only).
     * @returns {Promise<object>} The same answer as run(), plus reason when it was not run.
     */
    runRequest(request, { timeoutMs = DEFAULT_TIMEOUT_MS } = {}) {
        return this._enqueue(async () => {
            const started = performance.now();
            const { result, failed } = await this._call("request", { request }, timeoutMs);
            const answer = result ?? failed;
            answer.wallMs = Math.round((performance.now() - started) * 1000) / 1000;
            return answer;
        });
    }

    /**
     * Gives every later compile, run and LSP request a project holding these packages, so that the source
     * may import them (frogpkg's runnable examples). Each archive is checked in the runtime against its
     * integrity, as frog install checks it, and unpacked as an install does; a mismatch refuses them all.
     * @param {{ name: string, version: string, integrity: string, archive: Uint8Array }[]} packages
     * @returns {Promise<{ ok: boolean, packages?: string[], entry?: string, error?: string }>}
     */
    usePackages(packages) {
        const encoded = packages.map(({ name, version, integrity, archive }) => ({
            name: String(name), version: String(version), integrity: String(integrity), archive: toBase64(archive),
        }));
        return this._enqueue(async () => {
            this._packages = encoded;
            const { result, failed } = await this._call("info", {}, 0);
            if (failed) {
                this._packages = null;
                return { ok: false, error: failed.diagnostics[0].message };
            }
            return { ok: true, info: result };
        });
    }

    /**
     * Sends one LSP message (object or JSON text) to the language server; resolves to the
     * messages it answers with (a response, then notifications such as publishDiagnostics).
     */
    async lsp(message) {
        return this._enqueue(async () => {
            const { result, failed } = await this._call("lsp", { message }, 0);
            if (failed) throw new Error(failed.diagnostics[0].message);
            return result;
        });
    }

    /**
     * Stops the request in progress, if any (worker isolation only): its promise resolves with
     * exit code 130 and FLETPG05, and a fresh runtime starts for the next request.
     * @returns {boolean} whether something was running.
     */
    stop() {
        if (!this._stopCurrent) return false;
        this._stopCurrent();
        return true;
    }

    /** Stops the runtime; the instance is unusable afterwards. */
    dispose() {
        this._channel.terminate();
    }
}

function toBase64(bytes) {
    const view = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
    let text = "";
    for (let index = 0; index < view.length; index += 0x8000)
        text += String.fromCharCode(...view.subarray(index, index + 0x8000));
    return btoa(text);
}

/** Creates a playground and waits until its runtime has started. */
export async function loadFroglet(options) {
    const playground = new FrogletPlayground(options);
    await playground.ready;
    return playground;
}

let shared = null;
function sharedPlayground() {
    shared ??= new FrogletPlayground();
    return shared;
}

/** compile() on a shared playground created on first use. */
export function compile(source, options) {
    return sharedPlayground().compile(source, options);
}

/** run() on a shared playground created on first use. */
export function run(source, options) {
    return sharedPlayground().run(source, options);
}
