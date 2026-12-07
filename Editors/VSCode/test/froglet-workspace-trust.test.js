"use strict";

// The extension's side of "opening a folder never runs its code" (Docs/froglet/security.md): what package.json
// declares to VS Code's workspace trust, and that no source file starts a process outside the places that ask first.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");

const manifest = JSON.parse(fs.readFileSync(path.join(__dirname, "..", "package.json"), "utf8"));
const properties = manifest.contributes.configuration.properties;

/** Settings whose value is a program the extension starts. */
const executableSettings = Object.keys(properties).filter((name) => /\.(path|adapterPath)$/.test(name));

test("every setting naming a program is restricted in untrusted folders", () => {
  assert.deepEqual(executableSettings.sort(),
    ["froglet.cli.path", "froglet.debug.adapterPath", "froglet.lsp.path", "froglet.pond.path"]);
  const trust = manifest.capabilities.untrustedWorkspaces;
  assert.equal(trust.supported, "limited");
  assert.ok(trust.description.length > 40);
  for (const name of executableSettings) {
    assert.ok(trust.restrictedConfigurations.includes(name), `${name} is not in restrictedConfigurations`);
    assert.equal(properties[name].scope, "machine-overridable", `${name} should be machine-overridable`);
  }
});

test("processes start only where the folder's trust and the user's consent are checked", () => {
  // Every child_process use and every VS Code execution API in the extension, and the file it is allowed in. A new
  // one must come with its own trust check and be listed here.
  const allowed = new Map([
    ["froglet-lsp-client.js", [
      "child_process.execFileSync", // the user's login shell, from home, to read its PATH
      "child_process.execFile", // `dotnet --list-runtimes`, the dotnet found outside the folder, from home
      "vscode.ProcessExecution", // "Build the Server" in a froglet checkout, on the user's click, behind requireTrust
    ]],
    ["extension.js", ["vscode.ProcessExecution"]], // the Run command, behind requireTrust
    ["pond-server.js", [
      "child_process.spawn", // `pond view --serve`, from home, no shell; its caller checks trust
      "child_process.execFile", // `pond --version`, for the log and the panel's messages: the same pond, same caller, same trust check
    ]],
    // Terminals the user sees, on their click: `frog tool install frogengine.pond`, or pond's `stats` so that frog
    // asks its native-code question there. Fixed words, no shell.
    ["pond-preview.js", ["vscode.createTerminal"]],
  ]);
  const source = path.join(__dirname, "..", "src");
  for (const file of fs.readdirSync(source).filter((name) => name.endsWith(".js"))) {
    const text = fs.readFileSync(path.join(source, file), "utf8");
    const used = [];
    // Any module bound to child_process, and every call made through it.
    for (const binding of text.matchAll(/(?:const|let|var)\s+(\w+)\s*=\s*require\("(?:node:)?child_process"\)/g)) {
      for (const call of text.matchAll(new RegExp(`\\b${binding[1]}\\s*\\.\\s*(\\w+)`, "g"))) {
        used.push(`child_process.${call[1]}`);
      }
    }
    for (const call of text.matchAll(/\bvscode\.(ProcessExecution|ShellExecution|CustomExecution)\b/g)) {
      used.push(`vscode.${call[1]}`);
    }
    // A terminal runs a program too (its shell, or shellPath).
    if (/\bcreateTerminal\s*\(/.test(text)) {
      used.push("vscode.createTerminal");
    }
    assert.deepEqual([...new Set(used)], allowed.get(file) ?? [], `${file} starts processes in a way this test does not know`);
  }
  const extension = fs.readFileSync(path.join(source, "extension.js"), "utf8");
  const run = extension.slice(extension.indexOf("async function runFrogletFile"));
  assert.ok(run.indexOf("requireTrust") < run.indexOf("ProcessExecution"), "Run must check trust before starting dotnet");
  const debug = fs.readFileSync(path.join(source, "froglet-debug.js"), "utf8");
  assert.match(debug, /requireTrust\("Debugging Froglet code"\)/);
  assert.match(debug, /consentToFolderChoice/);
  const client = fs.readFileSync(path.join(source, "froglet-lsp-client.js"), "utf8");
  assert.match(client, /consentToFolderChoice/);
  assert.match(client, /cwd: os\.homedir\(\)/);
  const build = client.slice(client.indexOf("async function buildInCheckout"));
  assert.ok(build.indexOf("requireTrust") > 0 && build.indexOf("requireTrust") < build.indexOf("ProcessExecution"),
    "Building the server must check trust before starting dotnet");
  const facts = client.slice(client.indexOf("async function launchFacts"));
  assert.match(facts.slice(0, facts.indexOf("\n}\n")), /resolve\.findDotnet\([^)]*\)[\s\S]*execFile\(\s*dotnet,[\s\S]*cwd: os\.homedir\(\)/,
    "dotnet --list-runtimes runs the dotnet found outside the folder, from home");

  // pond: never started in an untrusted folder, whichever pond was found; the folder's choices asked about once; from
  // home, without a shell; terminals only for the two fixed commands.
  const preview = fs.readFileSync(path.join(source, "pond-preview.js"), "utf8");
  const show = preview.slice(preview.indexOf("  async show(root)"), preview.indexOf("  status(message"));
  assert.ok(show.indexOf("vscode.workspace.isTrusted") > 0
    && show.indexOf("vscode.workspace.isTrusted") < show.indexOf("this.pool.get"), "pond must start only when trusted");
  assert.match(preview, /consentToFolderChoice\(this\.context, root, resolved, "pond"\)/);
  assert.deepEqual([...preview.matchAll(/this\.runInTerminal\(([^;]*)\);/g)].map((call) => call[1].replace(/\s+/g, " ")), [
    "\"pond: native code\", error.pond.command, [...error.pond.args, \"stats\"], root",
    "\"Install pond\", resolved.frog, [\"tool\", \"install\", pond.POND_PACKAGE], os.homedir()",
  ]);
  const terminal = preview.slice(preview.indexOf("  runInTerminal("));
  assert.match(terminal.slice(0, terminal.indexOf("\n  }\n")), /createTerminal\(\{ name, shellPath: command, shellArgs: args, cwd \}\)/);
  const pondServer = fs.readFileSync(path.join(source, "pond-server.js"), "utf8");
  assert.match(pondServer, /cwd: os\.homedir\(\),[\s\S]{0,200}shell: false/);
});

test("pond is asked its version, and the page's server asked its questions, only after the trust check", () => {
  const preview = fs.readFileSync(path.join(__dirname, "..", "src", "pond-preview.js"), "utf8");
  const start = preview.slice(preview.indexOf("  async startFor(root)"));
  assert.ok(start.indexOf("pondVersion") > 0);
  // startFor is reached only from the pool, which show() asks after `isTrusted`; show() says so before any server.
  const show = preview.slice(preview.indexOf("  async show(root)"), preview.indexOf("  /** Asks pond whether it has the editor page"));
  assert.ok(show.indexOf("isTrusted") > 0 && show.indexOf("isTrusted") < show.indexOf("this.pool.get(root)"), "trust is checked before the pool");
  assert.ok(show.indexOf("this.pool.get(root)") < show.indexOf("this.pageProblem"), "the server is asked about its page after it started");
});
