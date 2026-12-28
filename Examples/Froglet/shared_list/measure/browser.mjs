// A browser of our own, without a window and with an empty profile, driven through its debugging port. No package.
import { spawn } from "node:child_process";
import { existsSync, mkdtempSync, rmSync } from "node:fs";
import os from "node:os";
import path from "node:path";

const known = ["Google Chrome", "Chromium", "Brave Browser", "Microsoft Edge"].map((n) => `/Applications/${n}.app/Contents/MacOS/${n}`);

export async function openBrowser() {
    const program = process.env.BROWSER ?? known.find(existsSync);
    if (!program) throw new Error("no Chromium browser found: name one in BROWSER");
    const profile = mkdtempSync(path.join(os.tmpdir(), "shared-list-"));
    const child = spawn(program, ["--headless=new", "--remote-debugging-port=0", `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check",
        "--disable-background-timer-throttling", "--disable-renderer-backgrounding", "--disable-backgrounding-occluded-windows", "about:blank"], { stdio: ["ignore", "ignore", "pipe"] });
    const address = await new Promise((done, failed) => {
        let text = "";
        child.stderr.setEncoding("utf8").on("data", (t) => { text += t; const m = /DevTools listening on (ws:\S+)/.exec(text); if (m) done(m[1]); });
        child.on("exit", () => failed(new Error(text)));
    });
    const socket = new WebSocket(address);
    await new Promise((done) => { socket.onopen = done; });
    let last = 0;
    const waiting = new Map(), listeners = new Set();
    socket.onmessage = ({ data }) => {
        const message = JSON.parse(data);
        if (!message.id) { for (const l of listeners) l(message); return; }
        const { done, failed } = waiting.get(message.id);
        waiting.delete(message.id);
        if (message.error) failed(new Error(message.error.message)); else done(message.result);
    };
    const send = (method, params = {}, sessionId) => new Promise((done, failed) => { waiting.set(++last, { done, failed }); socket.send(JSON.stringify({ id: last, method, params, sessionId })); });
    return {
        /** A page with its own empty cache. `before` runs in it before anything of the site. */
        async page(before = "") {
            const { browserContextId } = await send("Target.createBrowserContext");
            const { targetId } = await send("Target.createTarget", { url: "about:blank", browserContextId, width: 900, height: 700 });
            const { sessionId } = await send("Target.attachToTarget", { targetId, flatten: true });
            const on = (method, params) => send(method, params, sessionId);
            const requests = new Map();
            const listener = (m) => {
                if (m.sessionId !== sessionId) return;
                if (m.method === "Network.responseReceived") requests.set(m.params.requestId, { url: m.params.response.url, type: m.params.type, sent: 0 });
                if (m.method === "Network.loadingFinished" && requests.has(m.params.requestId)) requests.get(m.params.requestId).sent = m.params.encodedDataLength;
            };
            listeners.add(listener);
            await on("Page.enable"); await on("Runtime.enable"); await on("Network.enable");
            await on("Page.addScriptToEvaluateOnNewDocument", { source: before });
            const run = async (expression) => {
                const r = await on("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, userGesture: true });
                if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
                return r.result.value;
            };
            return { run, on, requests, go: (url) => on("Page.navigate", { url }), close: async () => { listeners.delete(listener); await send("Target.disposeBrowserContext", { browserContextId }); } };
        },
        async close() { child.kill(); await new Promise((done) => child.on("exit", done)); rmSync(profile, { recursive: true, force: true, maxRetries: 5 }); },
    };
}
