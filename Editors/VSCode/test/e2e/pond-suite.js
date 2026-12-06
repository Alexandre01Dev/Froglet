"use strict";

// End-to-end check of Pond: Open Graph to the Side in a real VS Code, run as an extension test (`--extensionTestsPath`,
// see run-pond-e2e.sh). froglet.pond.path is test/fixtures/fake-pond/fake-pond.js, which serves a page speaking the
// protocol like Tadpole's embed and records, in FAKE_POND_RECORD, every message the page receives through the panel's
// shell. FAKE_POND_OPEN makes the page ask to open shop/price.flet:3 once greeted.
//
// Checked: the panel opens beside the editor; the page gets hello, the view, the theme and the active file and cursor;
// a cursor move reaches it; its `open` lands in the editor's column on the right line; pond stops when the extension
// does. Environment: FROGLET_E2E_OUT (folder for report.json), FAKE_POND_RECORD.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vscode = require("vscode");

const out = process.env.FROGLET_E2E_OUT;
const recordFile = process.env.FAKE_POND_RECORD;
const report = { steps: [] };
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

function received() {
  if (!fs.existsSync(recordFile)) return [];
  return fs.readFileSync(recordFile, "utf8").split(/\r?\n/u)
    .filter((line) => line.startsWith("RECEIVED "))
    .map((line) => JSON.parse(line.slice(9)));
}

async function waitFor(probe, what, timeout = 30000) {
  const deadline = Date.now() + timeout;
  for (;;) {
    const value = await probe();
    if (value) return value;
    if (Date.now() > deadline) throw new Error(`Timed out waiting for ${what}`);
    await sleep(200);
  }
}

async function step(name, body) {
  try {
    await body();
    report.steps.push({ name, ok: true });
  } catch (error) {
    report.steps.push({ name, ok: false, error: error.message });
    throw error;
  }
}

exports.run = async function run() {
  const root = vscode.workspace.workspaceFolders[0].uri.fsPath;
  try {
    await step("open main.flet and the graph beside it", async () => {
      const document = await vscode.workspace.openTextDocument(path.join(root, "main.flet"));
      const editor = await vscode.window.showTextDocument(document, vscode.ViewColumn.One);
      editor.selection = new vscode.Selection(3, 4, 3, 4);
      await vscode.commands.executeCommand("froglet.pond.openGraphToTheSide");
      await waitFor(() => received().some((m) => m.type === "hello"), "hello reaching the page");
    });

    await step("the page gets hello, the view, the theme and the cursor", async () => {
      const messages = await waitFor(() => {
        const all = received();
        return all.some((m) => m.type === "follow") && all.some((m) => m.type === "theme") ? all : null;
      }, "follow and theme");
      assert.deepEqual(messages[0], { pond: 1, type: "hello", protocol: 1, host: "vscode" });
      assert.deepEqual(messages.find((m) => m.type === "view"), { pond: 1, type: "view", view: "file" });
      const theme = messages.find((m) => m.type === "theme");
      assert.match(theme.colors.background, /^#[0-9a-f]{6}/iu);
      report.theme = theme;
      // main.flet's cursor, or shop/price.flet's once the page asked to open it: either is the active editor's.
      const follow = messages.find((m) => m.type === "follow");
      assert.ok(follow.file === "main.flet" || follow.file === "shop/price.flet", JSON.stringify(follow));
    });

    await step("the page's open lands on shop/price.flet line 3, in the editor's column", async () => {
      const editor = await waitFor(() => {
        const active = vscode.window.activeTextEditor;
        return active && active.document.uri.fsPath.endsWith(path.join("shop", "price.flet")) ? active : null;
      }, "shop/price.flet in the editor");
      assert.equal(editor.selection.active.line, 2);
      assert.equal(editor.viewColumn, vscode.ViewColumn.One);
      await waitFor(() => received().some((m) => m.type === "follow" && m.file === "shop/price.flet" && m.line === 3),
        "the page following the opened file");
    });

    await step("a cursor move reaches the page", async () => {
      const editor = vscode.window.activeTextEditor;
      editor.selection = new vscode.Selection(1, 6, 1, 6);
      await waitFor(() => received().some((m) => m.type === "follow" && m.line === 2 && m.column === 7),
        "follow line 2 column 7");
    });
  } finally {
    report.record = fs.existsSync(recordFile) ? fs.readFileSync(recordFile, "utf8").split(/\r?\n/u) : [];
    if (out) {
      fs.mkdirSync(out, { recursive: true });
      fs.writeFileSync(path.join(out, "report.json"), `${JSON.stringify(report, null, 2)}\n`);
    }
  }
};
