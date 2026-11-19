"use strict";

const assert = require("node:assert/strict");
const { existsSync } = require("node:fs");
const path = require("node:path");
const { spawnSync } = require("node:child_process");
const test = require("node:test");

// Optional: VS Code contains the actual TextMate/Oniguruma engines and its CSS grammar.
// Override these for a non-default installation; no network or new dependency is required.
const appRoot = process.env.VSCODE_APP_ROOT || "/Applications/Visual Studio Code.app/Contents/Resources/app";
const electron = process.env.VSCODE_ELECTRON || "/Applications/Visual Studio Code.app/Contents/MacOS/Code";
const available = [
  electron,
  path.join(appRoot, "node_modules.asar"),
  path.join(appRoot, "node_modules.asar.unpacked/vscode-oniguruma/release/onig.wasm"),
  path.join(appRoot, "extensions/css/syntaxes/css.tmLanguage.json")
].every(existsSync);

test("real TextMate scopes distinguish explicitly selected CSS, typed MOSS, and Froglet", {
  skip: available ? false : "VS Code bundled TextMate/Oniguruma not available"
}, () => {
  const result = spawnSync(electron, [path.join(__dirname, "moss-textmate-probe.js"), appRoot], {
    env: { ...process.env, ELECTRON_RUN_AS_NODE: "1" }, encoding: "utf8", timeout: 30000
  });
  assert.ifError(result.error);
  assert.equal(result.status, 0, `${result.stdout}\n${result.stderr}`);
});
