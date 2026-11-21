"use strict";

// End-to-end check of the Froglet debugger in a real VS Code, run as an extension test
// (`--extensionTestsPath`, see run-debug-e2e.sh). It drives the debugger through VS Code's own API and commands,
// the way a user's clicks would: a breakpoint in the gutter, F5, F10, a record expanded in the Variables view, an
// expression added to Watch, a hover, and a stop on an uncaught error. It checks what the adapter answered, and
// screenshots the window at each step through the renderer's DevTools port.
//
// Environment: FROGLET_E2E_OUT (folder for the report and the PNGs), FROGLET_E2E_CDP (DevTools port).

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vscode = require("vscode");

const out = process.env.FROGLET_E2E_OUT;
const cdpPort = process.env.FROGLET_E2E_CDP || "9333";
const demo = path.join(__dirname, "debug-demo");
const report = { steps: [] };

function log(step, details = {}) {
  report.steps.push({ step, ...details });
  fs.writeFileSync(path.join(out, "report.json"), JSON.stringify(report, null, 2));
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// ---------------------------------------------------------------- DevTools (screenshots, DOM clicks)

let cdp;
async function connectCdp() {
  const targets = await (await fetch(`http://127.0.0.1:${cdpPort}/json/list`)).json();
  const page = targets.find((target) => target.type === "page" && target.url.includes("workbench"));
  const socket = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.onopen = resolve;
    socket.onerror = reject;
  });
  let id = 0;
  const pending = new Map();
  socket.onmessage = (event) => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
      pending.get(message.id)(message);
      pending.delete(message.id);
    }
  };
  cdp = (method, params = {}) => new Promise((resolve) => {
    const messageId = ++id;
    pending.set(messageId, resolve);
    socket.send(JSON.stringify({ id: messageId, method, params }));
  });
  await cdp("Emulation.setDeviceMetricsOverride", { width: 1440, height: 900, deviceScaleFactor: 2, mobile: false });
  await sleep(800);
}

async function screenshot(name) {
  await vscode.commands.executeCommand("notifications.clearAll");
  await sleep(700);
  const result = await cdp("Page.captureScreenshot", { format: "png" });
  fs.writeFileSync(path.join(out, `${name}.png`), Buffer.from(result.result.data, "base64"));
}

async function inRenderer(expression) {
  const result = await cdp("Runtime.evaluate", { expression, returnByValue: true, awaitPromise: true });
  return result.result?.result?.value;
}

// Clicks the row of a debug tree (Variables, Watch) whose label starts with `label`, which toggles it open.
async function expandRow(view, label) {
  const clicked = await inRenderer(`(() => {
    const rows = [...document.querySelectorAll('${view} .monaco-list-row')];
    const labelOf = (candidate) => (candidate.querySelector('.expression .name')?.textContent
      || (candidate.getAttribute('aria-label') || '').replace(/^Scope /, '')).trim().replace(/\s*[=:]$/, '');
    const wanted = new RegExp('^' + ${JSON.stringify(label)} + '(?![A-Za-z0-9_])');
    const row = rows.find((candidate) => wanted.test(labelOf(candidate)));
    if (!row) return 'missing: ' + rows.map(labelOf).join(' | ');
    if (row.getAttribute('aria-expanded') === 'true') return 'already';
    const twistie = row.querySelector('.monaco-tl-twistie') || row;
    twistie.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    twistie.click();
    return 'ok';
  })()`);
  await sleep(600);
  return clicked;
}

// ---------------------------------------------------------------- debug session plumbing

const stops = [];
const ends = [];
let waiters = [];
function notify() {
  for (const waiter of waiters) waiter();
  waiters = [];
}

vscode.debug.registerDebugAdapterTrackerFactory("froglet", {
  createDebugAdapterTracker() {
    return {
      onDidSendMessage(message) {
        if (message.type === "event" && message.event === "stopped") {
          stops.push(message.body);
          notify();
        } else if (message.type === "event" && message.event === "terminated") {
          ends.push(message);
          notify();
        }
      },
    };
  },
});

async function waitFor(predicate, what, timeout = 20000) {
  const deadline = Date.now() + timeout;
  while (!predicate()) {
    if (Date.now() > deadline) throw new Error(`Timed out waiting for ${what}`);
    await Promise.race([new Promise((resolve) => waiters.push(resolve)), sleep(250)]);
  }
}

async function nextStop(previousCount) {
  await waitFor(() => stops.length > previousCount, "a stop");
  await sleep(900);
  return stops[stops.length - 1];
}

async function topFrame(session) {
  const trace = await session.customRequest("stackTrace", { threadId: 1 });
  return trace.stackFrames;
}

// ---------------------------------------------------------------- the scenario

async function run() {
  fs.mkdirSync(out, { recursive: true });
  await connectCdp();
  await vscode.commands.executeCommand("workbench.action.closeAllEditors");
  await vscode.commands.executeCommand("workbench.action.closeAuxiliaryBar");
  await vscode.commands.executeCommand("notifications.clearAll");
  // Open before the first stop, so the Variables view expands the first scope by itself, as it does for a user.
  await vscode.commands.executeCommand("workbench.view.debug");

  const mainUri = vscode.Uri.file(path.join(demo, "main.flet"));
  const document = await vscode.workspace.openTextDocument(mainUri);
  const editor = await vscode.window.showTextDocument(document);
  assert.equal(document.languageId, "froglet");

  // 1. A breakpoint on the first line of Player.move, then F5.
  const breakpointLine = 13;
  vscode.debug.addBreakpoints([
    new vscode.SourceBreakpoint(new vscode.Location(mainUri, new vscode.Position(breakpointLine - 1, 0))),
  ]);
  const folder = vscode.workspace.workspaceFolders[0];
  const started = await vscode.debug.startDebugging(folder, {
    type: "froglet", request: "launch", name: "Debug Froglet file", program: mainUri.fsPath,
  });
  assert.ok(started, "the debug session started");
  let stop = await nextStop(0);
  const session = vscode.debug.activeDebugSession;
  assert.equal(stop.reason, "breakpoint");
  let frames = await topFrame(session);
  assert.deepEqual(frames.map((frame) => frame.name), ["Player.move", "(module)"]);
  assert.equal(frames[0].line, breakpointLine);
  log("breakpoint hit", { frames: frames.map((frame) => `${frame.name}:${frame.line}`) });

  const scopes = await session.customRequest("scopes", { frameId: frames[0].id });
  const locals = await session.customRequest("variables", { variablesReference: scopes.scopes[0].variablesReference });
  assert.deepEqual(locals.variables.map((variable) => variable.name), ["this", "dx", "dy"]);
  assert.equal(locals.variables[0].type, "Player");
  const self = await session.customRequest("variables", { variablesReference: locals.variables[0].variablesReference });
  assert.deepEqual(self.variables.map((field) => `${field.name}: ${field.type}`),
    ["name: String", "score: Int", "position: Point"]);
  const position = await session.customRequest("variables", { variablesReference: self.variables[2].variablesReference });
  assert.deepEqual(position.variables.map((field) => `${field.name}=${field.value}`), ["x=0.0", "y=0.0"]);
  log("locals and an expanded object", {
    locals: locals.variables.map((variable) => `${variable.name}: ${variable.type} = ${variable.value}`),
    fields: self.variables.map((field) => `${field.name}: ${field.type} = ${field.value}`),
  });

  await sleep(800);
  log("expand Locals", { result: await expandRow(".debug-variables", "Locals") });
  log("expand this", { result: await expandRow(".debug-variables", "this") });
  log("expand position", { result: await expandRow(".debug-variables", "position") });
  await screenshot("1-breakpoint-variables");

  // 2. F10: past the declaration of `target`.
  let before = stops.length;
  await vscode.commands.executeCommand("workbench.action.debug.stepOver");
  stop = await nextStop(before);
  frames = await topFrame(session);
  assert.equal(stop.reason, "step");
  assert.equal(frames[0].line, breakpointLine + 1);
  log("step over", { line: frames[0].line });

  // 3. A watch expression, added the way a user does it: select it in the editor, "Add to Watch".
  const watchLine = document.lineAt(breakpointLine - 1).text;
  const watchText = "this.position.x + dx";
  const watchStart = watchLine.indexOf(watchText);
  editor.selection = new vscode.Selection(breakpointLine - 1, watchStart, breakpointLine - 1, watchStart + watchText.length);
  await vscode.commands.executeCommand("editor.debug.action.selectionToWatch");
  const watch = await session.customRequest("evaluate", { expression: watchText, frameId: frames[0].id, context: "watch" });
  assert.equal(watch.result, "2.5");
  const refused = await session.customRequest("evaluate", { expression: "this.move(1.0, 1.0)", frameId: frames[0].id, context: "watch" })
    .then(() => null, (error) => String(error.message || error));
  assert.match(refused, /Calls are not allowed/);
  log("watch", { expression: watchText, result: watch.result, refusedCall: refused });
  await vscode.commands.executeCommand("workbench.debug.action.focusWatchView");
  await sleep(600);
  await screenshot("2-step-and-watch");

  // 4. A hover over `target` shows the record, expandable.
  const hoverLine = breakpointLine - 1;
  const hoverColumn = watchLine.indexOf("target") + 2;
  editor.selection = new vscode.Selection(hoverLine, hoverColumn, hoverLine, hoverColumn);
  await vscode.commands.executeCommand("editor.debug.action.showDebugHover");
  await sleep(1200);
  const hover = await session.customRequest("evaluate", { expression: "target", frameId: frames[0].id, context: "hover" });
  assert.equal(hover.result, "Point(x: 2.5, y: -1.0)");
  log("hover", { expression: "target", result: hover.result });
  await screenshot("3-hover");

  // 5. Step out returns to the module, then continue to the end.
  await vscode.commands.executeCommand("editor.action.selectAll");
  await vscode.commands.executeCommand("cancelSelection");
  before = stops.length;
  await vscode.commands.executeCommand("workbench.action.debug.stepOut");
  stop = await nextStop(before);
  frames = await topFrame(session);
  assert.deepEqual([frames[0].name, frames[0].line], ["(module)", 30]);
  log("step out", { frame: `${frames[0].name}:${frames[0].line}` });
  await vscode.commands.executeCommand("workbench.action.debug.continue");
  await waitFor(() => ends.length > 0, "the end of the first session");
  log("program finished");
  vscode.debug.removeBreakpoints(vscode.debug.breakpoints);
  await vscode.commands.executeCommand("workbench.debug.viewlet.action.removeAllWatchExpressions");

  // 6. An uncaught runtime error stops where it was raised, with the error shown.
  const crashUri = vscode.Uri.file(path.join(demo, "crash.flet"));
  await vscode.window.showTextDocument(await vscode.workspace.openTextDocument(crashUri));
  const stopsBefore = stops.length;
  await vscode.debug.startDebugging(folder, {
    type: "froglet", request: "launch", name: "Debug Froglet file", program: crashUri.fsPath,
  });
  stop = await nextStop(stopsBefore);
  assert.equal(stop.reason, "exception");
  const crashSession = vscode.debug.activeDebugSession;
  const info = await crashSession.customRequest("exceptionInfo", { threadId: 1 });
  assert.match(info.exceptionId, /^FLET2/);
  frames = await topFrame(crashSession);
  assert.equal(frames[0].line, 3);
  log("uncaught error", { code: info.exceptionId, message: info.description, line: frames[0].line });
  await sleep(800);
  await screenshot("4-uncaught-error");
  await vscode.commands.executeCommand("workbench.action.debug.stop");
  await waitFor(() => ends.length > 1, "the end of the second session");

  report.passed = true;
  log("done");
}

module.exports = {
  async run() {
    try {
      await run();
    } catch (error) {
      report.passed = false;
      report.error = String(error && error.stack || error);
      fs.writeFileSync(path.join(out, "report.json"), JSON.stringify(report, null, 2));
      try {
        await screenshot("failure");
      } catch {
        // No window to capture.
      }
      throw error;
    }
  },
};
