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
  assert.deepEqual(executableSettings.sort(), ["froglet.cli.path", "froglet.debug.adapterPath", "froglet.lsp.path"]);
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
});
