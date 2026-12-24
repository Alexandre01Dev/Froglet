// frog.mjs: runs a frog for the tools of this folder, whichever it is.
//
//   node frog.mjs <frog> <command> <arguments>...        one command, in the current folder
//   import { openFrog } from "./frog.mjs"
//
// <frog> is either
//   an executable file     the native frog, or a script that acts as one: a process for each command
//   a folder               what Site/design/page-compiler/build.sh writes (it holds frog-worker.js): the command line as
//                          JavaScript, kept in one thread for all the commands. It works on a disk held in memory, so the
//                          files under `roots` are put there before a command, and what the command wrote is written back.
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import { isUtf8 } from "node:buffer";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { Worker, isMainThread, parentPort, workerData } from "node:worker_threads";

const HOME = "/home/you"; // the home of page-compiler/cli/worker.js: nothing of it is written back

/** Every file under a folder (or the file itself), but for the folders no build reads. */
export function filesUnder(root) {
    if (!statSync(root).isDirectory()) return [root];
    return readdirSync(root, { withFileTypes: true }).sort((a, b) => (a.name < b.name ? -1 : 1)).flatMap((entry) =>
        entry.isDirectory() ? ([".git", "node_modules"].includes(entry.name) ? [] : filesUnder(path.join(root, entry.name)))
            : entry.isFile() ? [path.join(root, entry.name)] : []);
}

/** {kind, run(args, {cwd, roots}) -> {code, text, ms}, close()}; `text` is all it wrote, on both outputs. */
export async function openFrog(given) {
    const place = path.resolve(given);
    if (!existsSync(place)) throw new Error(`no frog at ${place}`);
    if (!statSync(place).isDirectory()) {
        return {
            kind: "native",
            close() {},
            run: (args, { cwd = process.cwd() } = {}) => new Promise((resolve, reject) => {
                const began = performance.now();
                const child = spawn(place, args, { cwd, stdio: ["ignore", "pipe", "pipe"] });
                let text = "";
                for (const pipe of [child.stdout, child.stderr]) pipe.setEncoding("utf8").on("data", (t) => { text += t; });
                child.on("error", reject);
                child.on("close", (code, signal) => resolve({ code: code ?? signal, text, ms: performance.now() - began }));
            }),
        };
    }
    if (!existsSync(path.join(place, "frog-worker.js"))) throw new Error(`${place} has no frog-worker.js: build it with Site/design/page-compiler/build.sh`);
    // The compiler goes deep: a thread's stack is its own, where the main thread's is the shell's limit.
    const thread = new Worker(fileURLToPath(import.meta.url), { workerData: { place }, resourceLimits: { stackSizeMb: 200, maxOldGenerationSizeMb: 4096 } });
    const waiting = new Map();
    let last = 0;
    thread.on("message", ({ id, ...answer }) => { waiting.get(id).resolve(answer); waiting.delete(id); });
    thread.on("error", (error) => { for (const w of waiting.values()) w.reject(error); waiting.clear(); });
    return {
        kind: "javascript",
        close: () => thread.terminate(),
        run: (args, { cwd = process.cwd(), roots = [cwd] } = {}) => new Promise((resolve, reject) => {
            waiting.set(++last, { resolve, reject });
            thread.postMessage({ id: last, args, cwd: path.resolve(cwd), roots: roots.map((r) => path.resolve(r)) });
        }),
    };
}

/** The thread: the Worker's own code, with a stand-in for its two ends. */
async function serve({ place }) {
    let heard = () => {};
    globalThis.self = { postMessage: (message) => heard(message) };
    globalThis.fetch = async (url) => ({ json: async () => JSON.parse(readFileSync(fileURLToPath(url), "utf8")) }); // frog-home.json
    await import(pathToFileURL(path.join(place, "frog-worker.js")).href);
    self.onmessage({ data: { files: {}, cwd: "/", env: {} } });
    const laid = new Map(); // a file put on the disk in memory -> when it was last changed: it is read again only then
    parentPort.on("message", ({ id, args, cwd, roots }) => {
        const files = {}, there = new Set();
        for (const root of roots) for (const file of existsSync(root) ? filesUnder(root) : []) {
            const changed = statSync(file).mtimeMs;
            there.add(file);
            if (laid.get(file) === changed) continue;
            const bytes = readFileSync(file);
            files[file] = isUtf8(bytes) ? bytes.toString("utf8") : new Uint8Array(bytes);
            laid.set(file, changed);
        }
        for (const file of laid.keys()) if (!there.has(file)) { files[file] = null; laid.delete(file); }
        const began = performance.now();
        let text = "";
        heard = (message) => {
            if (message.text !== undefined) text += message.text;
            else if (message.file !== undefined) {
                if (message.file.startsWith(HOME)) return;
                if (message.content === null) { rmSync(message.file, { force: true }); laid.delete(message.file); return; }
                mkdirSync(path.dirname(message.file), { recursive: true });
                writeFileSync(message.file, message.content);
                laid.set(message.file, statSync(message.file).mtimeMs);
            } else if (message.code !== undefined) parentPort.postMessage({ id, code: message.code, text, ms: performance.now() - began });
            else if (message.waits) parentPort.postMessage({ id, code: 1, text: text + "(it waits for a line to be typed)\n", ms: performance.now() - began });
        };
        self.onmessage({ data: { id, args, files, cwd } });
    });
}

if (!isMainThread && workerData?.place) await serve(workerData);
else if (isMainThread && process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const [given, ...args] = process.argv.slice(2);
    if (!given || args.length === 0) { console.error("usage: node frog.mjs <frog> <command> <arguments>..."); process.exit(1); }
    const frog = await openFrog(given), { code, text } = await frog.run(args);
    process.stdout.write(text);
    process.exitCode = typeof code === "number" ? code : 1;
    await frog.close();
}
