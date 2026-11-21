"use strict";

// End-to-end check of go-to-definition on natives in a real VS Code, run as an extension test
// (`--extensionTestsPath`, see run-navigation-e2e.sh). The extension under development starts the repository's
// language server; the scenario Cmd/Ctrl-clicks `print` and a List member with a real mouse gesture sent through
// the renderer's DevTools port, and checks that the editor lands on the declaration line of the .fleti contract.
// Then: the opened contract refuses typing (it is read-only, as C# metadata is), so does the same contract opened
// from disk as a plain file, while a contract the project writes itself stays editable; peek definition, the opened
// contract's diagnostics and outline, and find-references from inside it.
//
// Environment: FROGLET_E2E_OUT (folder for the report and the PNGs), FROGLET_E2E_CDP (DevTools port).

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vscode = require("vscode");

const out = process.env.FROGLET_E2E_OUT;
const cdpPort = process.env.FROGLET_E2E_CDP || "9334";
const report = { steps: [] };

function log(step, details = {}) {
  report.steps.push({ step, ...details });
  fs.writeFileSync(path.join(out, "report.json"), JSON.stringify(report, null, 2));
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function waitFor(probe, what, timeout = 60000) {
  const deadline = Date.now() + timeout;
  for (;;) {
    const value = await probe();
    if (value) return value;
    if (Date.now() > deadline) throw new Error(`Timed out waiting for ${what}`);
    await sleep(250);
  }
}

// ---------------------------------------------------------------- DevTools (screenshots, mouse)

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

// The centre of `column`..`column + length` on the rendered line whose text is `lineText`, in CSS pixels.
async function pointOnLine(lineText, column, length) {
  return inRenderer(`(() => {
    const wanted = ${JSON.stringify(lineText)};
    const normal = (text) => text.replace(/\\u00a0/g, ' ');
    const editor = document.activeElement?.closest('.monaco-editor') || document.querySelector('.editor-instance .monaco-editor');
    const lines = [...editor.querySelectorAll('.view-lines .view-line')];
    const line = lines.find((candidate) => normal(candidate.textContent) === wanted);
    if (!line) return { missing: lines.map((candidate) => normal(candidate.textContent)) };
    const walker = document.createTreeWalker(line, NodeFilter.SHOW_TEXT);
    let offset = 0;
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const size = node.textContent.length;
      if (${column} < offset + size) {
        const range = document.createRange();
        range.setStart(node, ${column} - offset);
        range.setEnd(node, Math.min(size, ${column} - offset + ${length}));
        const box = range.getBoundingClientRect();
        return { x: box.left + box.width / 2, y: box.top + box.height / 2 };
      }
      offset += size;
    }
    return { missing: ['column ' + ${column}] };
  })()`);
}

// What a user does: hold Cmd (Ctrl elsewhere), hover the name until VS Code underlines it, click.
async function modifierClick(lineText, word) {
  const point = await pointOnLine(lineText, lineText.indexOf(word), word.length);
  assert.ok(point && point.x !== undefined, `the word '${word}' is not rendered: ${JSON.stringify(point)}`);
  const modifiers = process.platform === "darwin" ? 4 : 2;
  const mouse = (type, extra = {}) => cdp("Input.dispatchMouseEvent", { type, x: point.x, y: point.y, modifiers, ...extra });
  await cdp("Input.dispatchKeyEvent", {
    type: "rawKeyDown",
    key: process.platform === "darwin" ? "Meta" : "Control",
    code: process.platform === "darwin" ? "MetaLeft" : "ControlLeft",
    windowsVirtualKeyCode: process.platform === "darwin" ? 91 : 17,
    modifiers,
  });
  await mouse("mouseMoved");
  await sleep(900);
  await mouse("mousePressed", { button: "left", buttons: 1, clickCount: 1 });
  await mouse("mouseReleased", { button: "left", buttons: 0, clickCount: 1 });
  await cdp("Input.dispatchKeyEvent", {
    type: "keyUp",
    key: process.platform === "darwin" ? "Meta" : "Control",
    code: process.platform === "darwin" ? "MetaLeft" : "ControlLeft",
    windowsVirtualKeyCode: process.platform === "darwin" ? 91 : 17,
  });
  return point;
}

// Types into the focused editor through the renderer, as a keyboard would.
async function typeText(text) {
  await vscode.commands.executeCommand("workbench.action.focusActiveEditorGroup");
  await sleep(300);
  await cdp("Input.insertText", { text });
  await sleep(400);
}

async function statusBarText() {
  return inRenderer(`[...document.querySelectorAll('.statusbar-item')].map((item) => item.textContent.trim()).join(' | ')`);
}

// ---------------------------------------------------------------- helpers

function positionOf(document, needle, occurrence = 0, delta = 1) {
  let index = -1;
  for (let seen = 0; seen <= occurrence; seen++) {
    index = document.getText().indexOf(needle, index + 1);
    assert.ok(index >= 0, `'${needle}' is not in ${document.uri.fsPath}`);
  }
  return document.positionAt(index + delta);
}

function targetOf(definition) {
  return { uri: definition.targetUri ?? definition.uri, range: definition.targetSelectionRange ?? definition.range };
}

// The `native type X {` block a contract line belongs to.
function ownerType(lines, line) {
  for (let index = line; index >= 0; index--) {
    const match = /^native\s+type\s+(\w+)/.exec(lines[index]);
    if (match) return match[1];
    if (index < line && /^}/.test(lines[index])) return null;
  }
  return null;
}

async function showMain() {
  const folder = vscode.workspace.workspaceFolders[0].uri.fsPath;
  const document = await vscode.workspace.openTextDocument(path.join(folder, "main.flet"));
  const editor = await vscode.window.showTextDocument(document, { preview: false, viewColumn: vscode.ViewColumn.One });
  await vscode.commands.executeCommand("workbench.action.focusActiveEditorGroup");
  await sleep(400);
  return editor;
}

async function landedOn(fileName, line) {
  return waitFor(() => {
    const active = vscode.window.activeTextEditor;
    return active && path.basename(active.document.uri.fsPath) === fileName && active.selection.active.line === line
      ? active
      : null;
  }, `${fileName}:${line + 1} to open`, 15000);
}

// ---------------------------------------------------------------- the scenario

async function run() {
  fs.mkdirSync(out, { recursive: true });
  await connectCdp();
  await vscode.commands.executeCommand("workbench.action.closeAllEditors");
  await vscode.commands.executeCommand("workbench.action.closeAuxiliaryBar");
  await vscode.commands.executeCommand("notifications.clearAll");

  let editor = await showMain();
  const main = editor.document;

  // 1. The server answers: `print` resolves into the std contract, on its declaration line.
  const printDefinitions = await waitFor(async () => {
    const found = await vscode.commands.executeCommand("vscode.executeDefinitionProvider", main.uri, positionOf(main, "print", 0, 2));
    return found && found.length > 0 ? found : null;
  }, "the language server to answer go-to-definition");
  assert.equal(printDefinitions.length, 1);
  const print = targetOf(printDefinitions[0]);
  assert.match(print.uri.fsPath, /interfaces[\\/]std\.fleti$/);
  // The bundled std contract is not the user's: it is served read-only.
  assert.equal(print.uri.scheme, "froglet-contract");
  const contractLines = fs.readFileSync(print.uri.fsPath, "utf8").split(/\r?\n/);
  assert.match(contractLines[print.range.start.line], /^native fun print\(/);
  log("definition of print", { contract: print.uri.fsPath, line: print.range.start.line + 1, text: contractLines[print.range.start.line] });

  // 2. A real Cmd/Ctrl-click on `print` opens the contract with the cursor on that line.
  const printLine = main.lineAt(positionOf(main, "print", 0).line).text;
  await modifierClick(printLine, "print");
  let active = await landedOn("std.fleti", print.range.start.line);
  log("cmd-click print", { opened: active.document.uri.fsPath, line: active.selection.active.line + 1, text: active.document.lineAt(active.selection.active.line).text });
  await screenshot("1-cmd-click-print");

  // Typing into it changes nothing: VS Code answers "Cannot edit in read-only editor".
  const before = active.document.getText();
  await typeText("edited ");
  assert.equal(active.document.getText(), before);
  assert.equal(active.document.isDirty, false);
  const refusal = await inRenderer(`document.querySelector('.monaco-editor-overlaymessage')?.textContent ?? ''`);
  log("typing refused in the std contract", { scheme: active.document.uri.scheme, dirty: active.document.isDirty, message: refusal, status: await statusBarText() });
  assert.match(refusal, /read-only/i);
  await screenshot("2-typing-refused");

  // The opened contract is not Froglet source: no syntax errors on `native fun …`.
  await sleep(1500);
  const contractDiagnostics = vscode.languages.getDiagnostics(active.document.uri);
  assert.equal(contractDiagnostics.length, 0, contractDiagnostics.map((item) => item.message).join(" | "));
  const outline = await vscode.commands.executeCommand("vscode.executeDocumentSymbolProvider", active.document.uri);
  assert.equal(outline.length, 1);
  assert.equal(outline[0].name, "std");
  assert.ok(outline[0].children.some((symbol) => symbol.name === "List"));
  log("contract document", { diagnostics: contractDiagnostics.length, outline: outline[0].children.map((symbol) => symbol.name) });

  // 3. A List member: `numbers.add` is List.add, not Set.add or PersistentList.add.
  editor = await showMain();
  const addDefinitions = await vscode.commands.executeCommand("vscode.executeDefinitionProvider", main.uri, positionOf(main, "add", 0, 1));
  assert.equal(addDefinitions.length, 1);
  const add = targetOf(addDefinitions[0]);
  assert.match(contractLines[add.range.start.line], /native fun add\(/);
  assert.equal(ownerType(contractLines, add.range.start.line), "List");
  const addLine = main.lineAt(positionOf(main, "add", 0).line).text;
  await modifierClick(addLine, "add");
  active = await landedOn("std.fleti", add.range.start.line);
  log("cmd-click numbers.add", { line: active.selection.active.line + 1, text: active.document.lineAt(active.selection.active.line).text, type: ownerType(contractLines, add.range.start.line) });
  await screenshot("3-cmd-click-list-add");

  // 4. Peek definition on `length` shows the List property inline.
  editor = await showMain();
  const length = positionOf(main, "length", 0, 2);
  editor.selection = new vscode.Selection(length, length);
  await vscode.commands.executeCommand("editor.action.peekDefinition");
  await sleep(1500);
  const lengthDefinition = targetOf((await vscode.commands.executeCommand("vscode.executeDefinitionProvider", main.uri, length))[0]);
  assert.match(contractLines[lengthDefinition.range.start.line], /native property length: Int;/);
  assert.equal(ownerType(contractLines, lengthDefinition.range.start.line), "List");
  log("peek numbers.length", { line: lengthDefinition.range.start.line + 1, text: contractLines[lengthDefinition.range.start.line].trim() });
  assert.equal(lengthDefinition.uri.scheme, "froglet-contract");
  await screenshot("4-peek-list-length");
  await vscode.commands.executeCommand("closeReferenceSearch");

  // 5. Find references from the contract's `native fun print` lists the call in main.flet.
  const declaration = new vscode.Position(print.range.start.line, print.range.start.character + 1);
  const references = await vscode.commands.executeCommand("vscode.executeReferenceProvider", print.uri, declaration);
  assert.ok(references.some((location) => path.basename(location.uri.fsPath) === "main.flet"),
    `references: ${references.map((location) => `${location.uri.fsPath}:${location.range.start.line + 1}`).join(", ")}`);
  const contract = await vscode.window.showTextDocument(await vscode.workspace.openTextDocument(print.uri), { preview: false });
  contract.selection = new vscode.Selection(declaration, declaration);
  contract.revealRange(new vscode.Range(declaration, declaration), vscode.TextEditorRevealType.InCenter);
  await vscode.commands.executeCommand("editor.action.referenceSearch.trigger");
  await sleep(1500);
  log("references from the contract", { references: references.map((location) => `${path.basename(location.uri.fsPath)}:${location.range.start.line + 1}`) });
  await screenshot("5-references-from-contract");
  await vscode.commands.executeCommand("closeReferenceSearch");

  // 6. The same contract opened from disk as a plain file (as from the Explorer) is made read-only too.
  await vscode.commands.executeCommand("workbench.action.closeAllEditors");
  const asFile = await vscode.window.showTextDocument(
    await vscode.workspace.openTextDocument(vscode.Uri.file(print.uri.fsPath)), { preview: false });
  assert.equal(asFile.document.uri.scheme, "file");
  await waitFor(async () => (await statusBarText()).includes("Read-only contract"), "the read-only lock", 10000);
  const fileBefore = asFile.document.getText();
  await typeText("edited ");
  assert.equal(asFile.document.getText(), fileBefore);
  assert.equal(asFile.document.isDirty, false);
  log("typing refused in the std contract opened as a file", { scheme: asFile.document.uri.scheme, status: await statusBarText() });
  await screenshot("6-file-opened-read-only");

  // 7. A contract the project writes itself (interfaces/garden.fleti) opens as an ordinary, editable file.
  editor = await showMain();
  const bloom = targetOf((await vscode.commands.executeCommand("vscode.executeDefinitionProvider", main.uri, positionOf(main, "bloom", 0, 2)))[0]);
  assert.equal(bloom.uri.scheme, "file");
  assert.match(bloom.uri.fsPath, /interfaces[\\/]garden\.fleti$/);
  const bloomLine = main.lineAt(positionOf(main, "bloom", 0).line).text;
  await modifierClick(bloomLine, "bloom");
  const own = await landedOn("garden.fleti", bloom.range.start.line);
  await sleep(1000);
  const ownBefore = own.document.getText();
  own.selection = new vscode.Selection(0, 0, 0, 0);
  await typeText("// Edited by this project: its own contract stays editable.\n");
  assert.notEqual(own.document.getText(), ownBefore);
  assert.equal(own.document.isDirty, true);
  assert.ok(!(await statusBarText()).includes("Read-only contract"));
  log("the project's own contract is editable", { file: own.document.uri.fsPath, dirty: own.document.isDirty });
  await screenshot("7-own-contract-editable");
  await vscode.commands.executeCommand("workbench.action.files.revert");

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
      }
      throw error;
    }
  },
};
