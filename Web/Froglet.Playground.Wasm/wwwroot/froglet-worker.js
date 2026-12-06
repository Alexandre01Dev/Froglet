// One Froglet runtime per worker. froglet-playground.js owns the workers; nothing else should
// post to one.
//
//   → { id, op: "compile" | "run" | "request" | "packages" | "lsp" | "info", args }
//   ← { id, ok: true, result }  |  { id, ok: false, error }
//   ← { type: "ready", info, bootMs }   once, when the runtime has started
//   ← { type: "boot-failed", error }    instead, when it cannot start
//
// Running in a worker is what makes a program that never ends harmless: the page's thread never
// runs Froglet code, and the page can terminate this worker at any moment.

import { startFrogletRuntime } from "./froglet-runtime.js";

const pending = [];
let runtime = null;

function handle({ id, op, args }) {
    try {
        self.postMessage({ id, ok: true, result: runtime.handle(op, args) });
    } catch (error) {
        self.postMessage({ id, ok: false, error: String(error?.stack ?? error) });
    }
}

self.onmessage = event => {
    if (runtime) handle(event.data);
    else pending.push(event.data);
};

startFrogletRuntime().then(
    started => {
        runtime = started;
        self.postMessage({ type: "ready", info: started.info, bootMs: started.bootMs });
        while (pending.length) handle(pending.shift());
    },
    error => self.postMessage({ type: "boot-failed", error: String(error?.stack ?? error) }));
