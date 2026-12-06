// Off-screen proof of frogpkg's runnable examples in a real Chromium (VERIF-WINDOWS.md §6b): a page view, the first
// Run and its values, the block becoming its own editor without moving, completion, Ctrl+Enter, an error underlined
// with its message on hover, a loop's values, Stop, the 5 s limit, Reset, probes inside the runtime frame, and a warm
// reload. Light and dark. Screenshots and report.json go to <out dir>; exit 0 when every check passed.
//
//   node frogpkg-proof.mjs <chrome or chrome-headless-shell> <out dir> [page url]
//
// Needs Node 22 (fetch, WebSocket) and a registry serving the json sample with the playground
// (Examples/FrogPackages/run-frogpkg.sh with KEEP=1), reachable at the page URL, its run origin on run.localhost.
import { spawn } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";

const [CHROME, OUT, PAGE = "http://127.0.0.1:8790/packages/json/1.0.0"] = process.argv.slice(2);
if (!CHROME || !OUT) {
    console.error("usage: node frogpkg-proof.mjs <chrome> <out dir> [page url]");
    process.exit(2);
}
mkdirSync(OUT, { recursive: true });
const port = 9334;
const chrome = spawn(CHROME, ["--headless=new", `--remote-debugging-port=${port}`, `--user-data-dir=${join(OUT, "profile")}`,
    "--no-first-run", "--no-default-browser-check", "--window-size=1280,900",
    "--host-resolver-rules=MAP localhost 127.0.0.1, MAP run.localhost 127.0.0.1", "about:blank"], { stdio: "ignore" });
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const report = { page: PAGE, checks: [], phases: {} };
let failures = 0;
function check(name, ok, detail) {
    report.checks.push({ name, ok: Boolean(ok), detail });
    if (!ok) failures++;
    console.log(`${ok ? "ok  " : "FAIL"} ${name}${detail === undefined ? "" : ` — ${typeof detail === "string" ? detail : JSON.stringify(detail)}`}`);
}

try {
    let version;
    for (let attempt = 0; attempt < 100 && !version; attempt++) {
        try { version = await (await fetch(`http://127.0.0.1:${port}/json/version`)).json(); } catch { await sleep(200); }
    }
    report.browser = version.Browser;
    const ws = new WebSocket(version.webSocketDebuggerUrl);
    await new Promise(resolve => { ws.onopen = resolve; });
    let nextId = 0;
    const pending = new Map();
    const requests = new Map();
    const contexts = [];
    const sessions = new Map();
    const consoleLines = [];
    const send = (method, params = {}, sessionId) => new Promise((resolve, reject) => {
        const id = ++nextId;
        pending.set(id, { resolve, reject });
        ws.send(JSON.stringify({ id, method, params, sessionId }));
    });
    const attach = async (sessionId, info) => {
        sessions.set(sessionId, info);
        await send("Network.enable", {}, sessionId).catch(() => {});
        await send("Runtime.enable", {}, sessionId).catch(() => {});
        await send("Target.setAutoAttach", { autoAttach: true, waitForDebuggerOnStart: false, flatten: true }, sessionId).catch(() => {});
    };
    ws.onmessage = event => {
        const message = JSON.parse(event.data);
        if (message.id && pending.has(message.id)) {
            const { resolve, reject } = pending.get(message.id);
            pending.delete(message.id);
            message.error ? reject(new Error(JSON.stringify(message.error))) : resolve(message.result);
            return;
        }
        const params = message.params || {};
        const key = `${message.sessionId}:${params.requestId}`;
        if (message.method === "Network.requestWillBeSent") requests.set(key, { url: params.request.url, bytes: 0 });
        else if (message.method === "Network.responseReceived") {
            const request = requests.get(key);
            if (request) {
                request.status = params.response.status;
                request.disk = Boolean(params.response.fromDiskCache);
                request.csp = params.response.headers["content-security-policy"] || params.response.headers["Content-Security-Policy"];
            }
        } else if (message.method === "Network.loadingFinished") {
            const request = requests.get(key);
            if (request) request.bytes = params.encodedDataLength;
        } else if (message.method === "Network.loadingFailed") {
            const request = requests.get(key);
            if (request) request.failed = params.errorText + (params.blockedReason ? ` (${params.blockedReason})` : "");
        } else if (message.method === "Target.attachedToTarget") void attach(params.sessionId, params.targetInfo); // attach catches each of its own commands
        else if (message.method === "Runtime.executionContextCreated") contexts.push({ session: message.sessionId, ...params.context });
        else if (message.method === "Runtime.consoleAPICalled" || message.method === "Runtime.exceptionThrown") {
            consoleLines.push(JSON.stringify(params.args?.map(arg => arg.value ?? arg.description) ??
                params.exceptionDetails?.exception?.description ?? params.exceptionDetails?.text).slice(0, 300));
        }
    };
    const { targetId } = await send("Target.createTarget", { url: "about:blank" });
    const { sessionId: S } = await send("Target.attachToTarget", { targetId, flatten: true });
    await send("Page.enable", {}, S);
    await attach(S, { url: "main" });
    await send("Emulation.setDeviceMetricsOverride", { width: 1280, height: 900, deviceScaleFactor: 1, mobile: false }, S);
    report.plantedCookie = await send("Network.setCookie", { name: "probe_session", value: "planted", url: new URL(PAGE).origin + "/" }, S);

    const ev = async (expression, sessionId = S, contextId) => {
        const result = await send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, contextId }, sessionId);
        return result.exceptionDetails ? `EXCEPTION ${result.exceptionDetails.exception?.description ?? result.exceptionDetails.text}` : result.result.value;
    };
    const shot = async name => {
        const { data } = await send("Page.captureScreenshot", { format: "png" }, S);
        writeFileSync(join(OUT, name), Buffer.from(data, "base64"));
    };
    const since = mark => [...requests.values()].slice(mark);
    const bytesOf = list => list.reduce((sum, request) => sum + (request.bytes || 0), 0);
    const summary = list => list.map(request => `${request.status ?? "-"}${request.disk ? " disk" : ""} ${request.bytes}B ` +
        request.url.replace(/^https?:\/\/(127\.0\.0\.1|localhost):\d+/, "").replace(/^http:\/\/run\.localhost:\d+/, "RUN") +
        (request.failed ? ` FAILED ${request.failed}` : ""));
    const waitFor = async (expression, ms) => {
        const started = Date.now();
        while (Date.now() - started < ms) {
            if (await ev(expression)) return Date.now() - started;
            await sleep(100);
        }
        return -1;
    };
    const load = async () => {
        await send("Page.navigate", { url: PAGE }, S);
        await sleep(300);
        await waitFor("document.readyState === 'complete'", 15000);
        await sleep(1200);
    };
    const click = async (x, y) => {
        await send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y }, S);
        await send("Input.dispatchMouseEvent", { type: "mousePressed", x, y, button: "left", clickCount: 1 }, S);
        await send("Input.dispatchMouseEvent", { type: "mouseReleased", x, y, button: "left", clickCount: 1 }, S);
    };
    const hover = (x, y) => send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y }, S);
    const KEYS = { Enter: [13, "Enter", "\r"], Tab: [9, "Tab", "\t"], Escape: [27, "Escape"], ArrowDown: [40, "ArrowDown"], " ": [32, "Space", " "], z: [90, "KeyZ", "z"] };
    const press = async (name, { ctrl = false, shift = false } = {}) => {
        const [code, physical, text] = KEYS[name];
        const modifiers = (ctrl ? 2 : 0) | (shift ? 8 : 0);
        const typed = !ctrl && text !== undefined;
        await send("Input.dispatchKeyEvent", { type: typed ? "keyDown" : "rawKeyDown", key: name, code: physical, windowsVirtualKeyCode: code, modifiers, text: typed ? text : undefined }, S);
        await send("Input.dispatchKeyEvent", { type: "keyUp", key: name, code: physical, windowsVirtualKeyCode: code, modifiers }, S);
    };
    const type = async text => {
        for (const char of text) {
            await send("Input.dispatchKeyEvent", { type: "keyDown", key: char, text: char, unmodifiedText: char }, S);
            await send("Input.dispatchKeyEvent", { type: "keyUp", key: char }, S);
        }
    };
    // Replaces the whole text as a reader would by selecting all and typing over it (one undoable edit).
    const replaceAll = async text => {
        await ev("(() => { const t = document.querySelector('.fc-input'); t.focus(); t.setSelectionRange(0, t.value.length); return true; })()");
        await send("Input.insertText", { text }, S);
        await sleep(200);
    };
    const BLOCK = "document.querySelector('[data-froglet-run]')";
    const status = `(${BLOCK}.nextElementSibling?.querySelector('.run-status')?.textContent ?? '')`;
    const button = label => `[...${BLOCK}.querySelectorAll('button')].find(b => b.textContent.trim().startsWith('${label}') && !b.hidden)`;
    const rectOf = expression => ev(`(() => { const e = ${expression}; if (!e) return null; const r = e.getBoundingClientRect(); return { x: r.x, y: r.y, w: r.width, h: r.height }; })()`);
    const runAndWait = async (how, ms = 30000) => {
        await ev(`window.__exits = (window.__exits ?? 0); ${status}`);
        const before = await ev(status);
        await how();
        return waitFor(`/^Exit \\d+/.test(${status}) && ${status} !== ${JSON.stringify(before)}`, ms);
    };

    for (const theme of ["light", "dark"]) {
        await send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: theme }] }, S);
        const phase = report.phases[theme] = {};

        // 1. Page view: nothing from /run/.
        let mark = requests.size;
        await load();
        phase.view = summary(since(mark));
        check(`${theme}: a page view loads nothing of the runner`, !since(mark).some(request => /\/run\/|run\.localhost/.test(request.url)), phase.view);
        await ev(`${BLOCK}.scrollIntoView({ block: 'center' })`);
        await sleep(300);
        await shot(`${theme}_1_view.png`);
        const originalSource = await ev(`${BLOCK}.querySelector('pre code').textContent`);
        const preBefore = await rectOf(`${BLOCK}.querySelector('pre')`);
        const tokenBefore = await rectOf(`${BLOCK}.querySelector('pre .tok-kw')`);

        // 2. First Run: the output, then the values at the end of the lines.
        mark = requests.size;
        let ms = await runAndWait(async () => { await ev(`${button("Run")}.click()`); }, 90000);
        await waitFor(`document.querySelectorAll('.fc-value').length > 0`, 5000);
        await sleep(400);
        const runList = since(mark);
        phase.firstRun = { msToExit: ms, requests: runList.length, bytes: bytesOf(runList), status: await ev(status), list: summary(runList) };
        phase.values = await ev("[...document.querySelectorAll('.fc-value')].map(v => v.textContent)");
        check(`${theme}: the first Run exits 0`, /^Exit 0/.test(phase.firstRun.status), phase.firstRun.status);
        check(`${theme}: the lines show their values`, phase.values.length > 0 && phase.values.some(text => /(?:^→ )|=/.test(text)), phase.values);
        await shot(`${theme}_2_values.png`);

        // The values stay inside the block's frame (its border, corners and background), at every width and once
        // scrolled to the far right; the scrollable width counts them. (Regression: they were drawn past the
        // frame's right edge, over the page, with the scroll bar floating under the block.)
        if (theme === "light") {
            phase.frame = {};
            for (const width of [600, 960, 1400]) {
                await send("Emulation.setDeviceMetricsOverride", { width, height: 900, deviceScaleFactor: 1, mobile: false }, S);
                await sleep(300);
                phase.frame[width] = await ev(`(async () => {
                  const block = ${BLOCK};
                  const framed = [...block.querySelectorAll('.fc-stack, .fc-stack > pre')].find(e => getComputedStyle(e).borderTopStyle !== 'none' && parseFloat(getComputedStyle(e).borderTopWidth) > 0);
                  const stack = block.querySelector('.fc-stack');
                  stack.scrollLeft = stack.scrollWidth;
                  await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                  const frame = framed.getBoundingClientRect();
                  const chips = [...block.querySelectorAll('.fc-value')].map(c => c.getBoundingClientRect());
                  const outside = chips.filter(c => c.right > frame.right + 1 || c.left < frame.left - 1 || c.bottom > frame.bottom + 1);
                  const result = { frame: framed === stack ? 'stack' : 'pre', chips: chips.length, outside: outside.length,
                    scrollWidth: stack.scrollWidth, clientWidth: stack.clientWidth };
                  stack.scrollLeft = 0;
                  return result; })()`);
                await shot(`light_2b_values_${width}.png`);
            }
            check("values never drawn outside the block's frame (600, 960, 1400 px, scrolled to the right)",
                Object.values(phase.frame).every(item => item.chips > 0 && item.outside === 0 && item.frame === "stack"), phase.frame);
            await send("Emulation.setDeviceMetricsOverride", { width: 1280, height: 900, deviceScaleFactor: 1, mobile: false }, S);
            await sleep(300);
        }

        // 3. A click into the code: the block becomes its editor where it is, and nothing is downloaded.
        mark = requests.size;
        const target = await rectOf(`${BLOCK}.querySelector('pre .tok-kw')`);
        await click(target.x + 2, target.y + target.h / 2);
        await waitFor("document.activeElement?.classList.contains('fc-input')", 5000);
        await sleep(300);
        const preAfter = await rectOf(`${BLOCK}.querySelector('pre')`);
        const tokenAfter = await rectOf(`${BLOCK}.querySelector('pre .tok-kw')`);
        const same = (a, b) => a && b && Math.abs(a.x - b.x) < 0.5 && Math.abs(a.y - b.y) < 0.5 && Math.abs(a.w - b.w) < 0.5;
        phase.edit = { requests: summary(since(mark)), bytes: bytesOf(since(mark)), preBefore, preAfter, tokenBefore, tokenAfter };
        check(`${theme}: editing downloads nothing more`, since(mark).length === 0, phase.edit.requests);
        check(`${theme}: the code does not move when the block becomes its editor`, same(tokenBefore, tokenAfter) && Math.abs(preBefore.x - preAfter.x) < 0.5, phase.edit);
        check(`${theme}: the caret lands where the reader clicked`, await ev("document.querySelector('.fc-input').selectionStart") < 12,
            await ev("document.querySelector('.fc-input').selectionStart"));
        check(`${theme}: no Monaco, no editor frame`, !(await ev("!!document.querySelector('iframe.runnable-editor, .monaco-editor')")));
        await shot(`${theme}_3_editor.png`);

        // 4. Completion from the runtime's language server, drawn by the page.
        await ev("(() => { const t = document.querySelector('.fc-input'); t.setSelectionRange(t.value.length, t.value.length); return true; })()");
        await press("Enter");
        const afterEnter = await ev("document.querySelector('.fc-input').value");
        // (The language server does not complete a package's own symbols yet: a standard name is asked for.)
        await type("pri");
        const shown = await waitFor("document.querySelectorAll('.fc-complete li').length > 0", 15000);
        phase.completion = await ev("[...document.querySelectorAll('.fc-complete li')].slice(0, 8).map(li => li.textContent)");
        check(`${theme}: completion lists what the language server offers`, shown >= 0 && phase.completion.some(text => text.startsWith("print")), phase.completion);
        await shot(`${theme}_4_completion.png`);
        await press("Enter");
        await sleep(200);
        await type("(");
        await sleep(100);
        const accepted = await ev("document.querySelector('.fc-input').value");
        check(`${theme}: Enter takes the completion, the bracket closes itself`, /print\(\)\s*$/.test(accepted), accepted.slice(-40));
        check(`${theme}: Enter kept the line's indent`, afterEnter.endsWith("\n"), JSON.stringify(afterEnter.slice(-20)));
        await press("z", { ctrl: true });
        await sleep(150);
        check(`${theme}: undo is the text area's`, (await ev("document.querySelector('.fc-input').value")) !== accepted);

        // 5. Ctrl+Enter runs what is in the editor; a loop's values: last value, passes, then the list.
        await replaceAll("var total = 0;\nfor (i in 0..10) {\n    total = total + i;\n}\nprint(total);");
        check(`${theme}: values go stale when the code changes`, await ev("!!document.querySelector('.fc-values.fc-stale') || document.querySelectorAll('.fc-value').length === 0"));
        ms = await runAndWait(() => press("Enter", { ctrl: true }));
        await waitFor("[...document.querySelectorAll('.fc-value')].some(v => v.textContent.includes('×10'))", 5000);
        phase.loop = { msToExit: ms, status: await ev(status), values: await ev("[...document.querySelectorAll('.fc-value')].map(v => v.textContent)") };
        check(`${theme}: Ctrl+Enter runs`, ms >= 0 && /^Exit 0/.test(phase.loop.status), phase.loop);
        check(`${theme}: a loop shows its last value and its passes`, phase.loop.values.includes("i = 9 ×10") && phase.loop.values.includes("total = 45 ×10"), phase.loop.values);
        const chip = await rectOf("[...document.querySelectorAll('button.fc-value')].find(v => v.textContent === 'i = 9 ×10')");
        if (chip) await click(chip.x + chip.w / 2, chip.y + chip.h / 2);
        await waitFor("!!document.querySelector('.fc-sequence')", 3000);
        phase.sequence = await ev("document.querySelector('.fc-sequence')?.innerText ?? ''");
        const first = phase.sequence.indexOf("0");
        check(`${theme}: a click lists the loop's values`, first >= 0 && phase.sequence.lastIndexOf("9") > first, phase.sequence);
        await shot(`${theme}_5_sequence.png`);
        await press("Escape");

        // 6. An error: underlined after the run, its message on hover.
        await ev("document.querySelector('.fc-input').focus()");
        await replaceAll("var x = 1;\nprint(nothing);");
        ms = await runAndWait(() => press("Enter", { ctrl: true }));
        await waitFor("!!document.querySelector('.fc-diag')", 5000);
        const mark6 = await rectOf("document.querySelector('.fc-diag')");
        if (mark6) await hover(mark6.x + mark6.w / 2, mark6.y + mark6.h / 2);
        await waitFor("!document.querySelector('.fc-tip').hidden", 3000);
        phase.error = { status: await ev(status), tip: await ev("document.querySelector('.fc-tip')?.textContent") };
        check(`${theme}: a compile error is underlined, its message on hover`, /^Exit 1/.test(phase.error.status) && /nothing/.test(phase.error.tip ?? ""), phase.error);
        await shot(`${theme}_6_error.png`);

        if (theme === "light") {
            // 7. Stop.
            await replaceAll("var i = 0;\nwhile (true) { i = i + 1; }");
            await press("Enter", { ctrl: true });
            await waitFor(`!!${button("Stop")}`, 10000);
            await sleep(500);
            const stopStarted = Date.now();
            await ev(`${button("Stop")}.click()`);
            await waitFor(`/^Exit 130/.test(${status})`, 10000);
            phase.stop = { status: await ev(status), msToStop: Date.now() - stopStarted };
            check("Stop ends a run (exit 130, stopped)", /^Exit 130 · stopped/.test(phase.stop.status), phase.stop);
            await shot("light_7_stopped.png");

            // 8. The 5 s limit: slow work that stays under the instruction budget.
            await replaceAll("var s = \"ab\";\nfor (k in 0..19) { s = s + s; }\nvar n = 0;\nwhile (true) {\n    var t = s + s;\n    n = n + 1;\n}");
            const limitStarted = Date.now();
            await press("Enter", { ctrl: true });
            await waitFor(`/^Exit (124|2)/.test(${status})`, 20000);
            phase.timeLimit = { status: await ev(status), ms: Date.now() - limitStarted };
            check("the 5 s limit ends a run that never finishes (exit 124)", /^Exit 124 · time limit reached/.test(phase.timeLimit.status), phase.timeLimit);
            await shot("light_8_time_limit.png");

            // 9. Reset: the example's own text, no output.
            await ev(`${button("Reset")}.click()`);
            await sleep(300);
            phase.reset = { value: await ev("document.querySelector('.fc-input')?.value ?? ''"), output: await ev(`!!${BLOCK}.nextElementSibling?.classList.contains('run-output')`) };
            check("Reset puts the example back and clears the output", phase.reset.value === originalSource && !phase.reset.output, phase.reset);
            await shot("light_9_reset.png");

            // 10. Probes inside the runtime frame.
            const PROBE = `(async () => { const r = { origin: self.origin, href: location.href }; const v = [];
              document.addEventListener('securitypolicyviolation', e => v.push(e.violatedDirective + ' ' + e.blockedURI));
              try { r.cookie = JSON.stringify(document.cookie); } catch (e) { r.cookie = 'throws ' + e.name; }
              try { r.parentDocument = 'readable: ' + parent.document.title; } catch (e) { r.parentDocument = 'throws ' + e.name; }
              try { const x = await fetch('https://example.com/', { mode: 'no-cors' }); r.fetchExternal = 'allowed ' + x.type; } catch (e) { r.fetchExternal = 'throws ' + e.name; }
              try { const x = await fetch('${new URL(PAGE).origin}/account', { credentials: 'include' }); r.fetchAccountRegistry = 'status ' + x.status; } catch (e) { r.fetchAccountRegistry = 'throws ' + e.name; }
              try { const s = document.createElement('style'); s.textContent = 'body{color:red}'; document.head.append(s); r.inlineStyle = getComputedStyle(document.body).color; } catch (e) { r.inlineStyle = 'throws ' + e.name; }
              try { top.location = 'about:blank#probe'; r.topNavigation = 'no exception'; } catch (e) { r.topNavigation = 'throws ' + e.name; }
              await new Promise(z => setTimeout(z, 300)); r.cspViolations = v; return r; })()`;
            report.probes = {};
            for (const [sessionId, info] of sessions) {
                if (info.type !== "iframe") continue;
                report.probes[info.url ?? sessionId] = await ev(PROBE, sessionId);
            }
            const tree = await send("Page.getFrameTree", {}, S);
            for (const child of tree.frameTree.childFrames ?? []) {
                const context = contexts.find(item => item.session === S && item.auxData?.frameId === child.frame.id && item.auxData?.isDefault);
                if (context) report.probes[child.frame.url] = await ev(PROBE, S, context.id);
            }
            const probes = Object.values(report.probes);
            check("the runtime frame sees no cookie of the registry", probes.length > 0 && probes.every(probe => probe.cookie === "\"\""), report.probes);
            check("the runtime frame cannot read the page, fetch elsewhere, or style itself", probes.every(probe =>
                /^throws/.test(probe.parentDocument) && /^throws/.test(probe.fetchExternal) && probe.inlineStyle !== "rgb(255, 0, 0)"), report.probes);
            check("the page was not navigated", (await ev("location.href")) === PAGE);
        }
    }

    // 11. Warm cache: a reload, then Run: the runtime from the cache.
    await send("Emulation.setEmulatedMedia", { features: [{ name: "prefers-color-scheme", value: "light" }] }, S);
    await load();
    const mark = requests.size;
    const warmMs = await (async () => { await ev(`${BLOCK}.querySelector('[data-run]').click()`); return waitFor(`/^Exit \\d+/.test(${status})`, 60000); })();
    await sleep(800);
    const warm = since(mark).filter(request => /\/run\/|\/v1\/packages\/|\/api\/v2\//.test(request.url));
    report.phases.warmRun = { msToExit: warmMs, fromCache: warm.filter(request => request.disk || request.status === 304 || request.bytes === 0).length, total: warm.length, bytes: bytesOf(warm), list: summary(warm) };
    check("a warm Run comes from the cache", report.phases.warmRun.fromCache >= report.phases.warmRun.total - 2, report.phases.warmRun);
    report.console = consoleLines.slice(0, 60);
    await send("Browser.close").catch(() => {});
} catch (error) {
    report.error = String(error.stack || error);
    failures++;
    console.log(`FAIL ${report.error}`);
} finally {
    report.failures = failures;
    writeFileSync(join(OUT, "report.json"), JSON.stringify(report, null, 2));
    console.log(`${failures === 0 ? "ok" : "FAIL"} frogpkg proof: ${report.checks.length} checks, ${failures} failed; ${OUT}`);
    setTimeout(() => { try { chrome.kill(); } catch {} process.exit(failures === 0 ? 0 : 1); }, 500);
}
