"use strict";
// VS Code --extensionTestsPath entry. See Tools/FrogCliSelfHost/tests/lsp_examples.py.
const fs = require("node:fs");
const path = require("node:path");
const vscode = require("vscode");
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

async function run() {
  const cases = JSON.parse(fs.readFileSync(process.env.FROGLET_VSCODE_CASES, "utf8"));
  const out = process.env.FROGLET_VSCODE_RESULTS;
  fs.writeFileSync(out, "");
  const extension = vscode.extensions.getExtension("frogengine.froglet-language");
  if (!extension) throw new Error("Froglet extension not installed");
  await extension.activate();
  const clientPath = path.join(extension.extensionPath, "src/froglet-lsp-client.js");
  // VS Code may lowercase only the drive letter. Reuse the activated module, never a second instance.
  const keyOf = name => process.platform === "win32" ? name.toLowerCase() : name;
  const cached = Object.keys(require.cache).find(name => keyOf(name) === keyOf(clientPath));
  if (!cached) throw new Error("No activated module for " + clientPath);
  const api = require.cache[cached].exports;
  for (let i = 0; i < 100 && !api.current()?.isRunning(); i++) await sleep(100);
  const client = api.current();
  if (!client?.isRunning()) throw new Error("No running Froglet language client");
  const middleware = client.clientOptions.middleware;
  const previous = middleware.handleDiagnostics;
  const pending = new Map();
  middleware.handleDiagnostics = (uri, diagnostics, next) => {
    if (previous) previous(uri, diagnostics, next);
    else next(uri, diagnostics);
    pending.get(uri.toString())?.(diagnostics);
  };
  let failed = 0;
  let index = 0;
  try {
    for (const row of cases) {
      const uri = vscode.Uri.file(row.file);
      const key = uri.toString();
      const published = new Promise(resolve => pending.set(key, resolve));
      let timer;
      const start = Date.now();
      const record = { file: row.file, expected: row.expected, vscode: vscode.version, status: "ok" };
      try {
        const doc = await vscode.workspace.openTextDocument(uri);
        record.language = doc.languageId;
        if (!["froglet", "fletx"].includes(doc.languageId)) throw new Error("Unexpected language " + doc.languageId);
        const diagnostics = await Promise.race([published, new Promise((_, reject) => {
          timer = setTimeout(() => reject(new Error("No diagnostics notification")), 12000);
        })]);
        const errors = diagnostics.filter(item => item.severity === vscode.DiagnosticSeverity.Error);
        record.errors = errors.map(item => item.code?.value ?? item.code);
        const position = new vscode.Position(Number(row.line), Number(row.character));
        const result = await vscode.commands.executeCommand("vscode.executeCompletionItemProvider", uri, position);
        const labels = result?.items.map(item => item.label.label ?? item.label) ?? [];
        record.count = labels.length;
        record.matched = labels.includes(row.expected);
        record.status = [errors.length ? "diagnostic" : "", record.matched ? "" : "completion"].filter(Boolean).join("+") || "ok";
      } catch (error) {
        record.status = "error";
        record.detail = String(error);
      } finally {
        clearTimeout(timer);
        pending.delete(key);
      }
      record.ms = Date.now() - start;
      fs.appendFileSync(out, JSON.stringify(record) + "\n");
      if (record.status !== "ok") failed++;
      index++;
      if (index <= 3 && record.status === "error") throw new Error(record.detail);
      if (index % 100 === 0) console.log(index, "files checked,", failed, "failed");
    }
  } finally {
    middleware.handleDiagnostics = previous;
  }
  if (failed || !index) throw new Error(failed + " failed of " + index + " VS Code checks");
}

module.exports = { run };
