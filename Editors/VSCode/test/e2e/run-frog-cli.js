"use strict";

// Run the extension's native command on a file and on the project that starts it.
// FROG=/absolute/path/to/frog-next node Editors/VSCode/test/e2e/run-frog-cli.js
// The VM/IL comparison and .NET project launch are at the pinned bootstrap revision.

const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const path = require("node:path");
const { buildFrogBackendArguments, resolveRunner } = require("../../src/froglet-runner");

const repository = path.resolve(__dirname, "../../../..");
const example = path.join(repository, "Examples", "Froglet", "bare-conditions");
const expected = fs.readFileSync(path.join(example, "expected.txt"), "utf8").replace(/\r\n/gu, "\n");

for (const name of ["main.flet", "project.pad"]) {
  const entryFile = path.join(example, name);
  const cli = resolveRunner(entryFile, repository, process.env.FROG, process.env, "", { trusted: true });
  assert.equal(cli.kind, "cli");
  assert.ok(cli.command, "Set FROG to the absolute path of a native frog.");
  const { args, cwd } = buildFrogBackendArguments({ entryFile, backend: "native", profile: "dev" });
  const result = spawnSync(cli.command, [...cli.args, ...args], {
    cwd, encoding: "utf8", timeout: 300_000, env: { ...process.env, FROG_REPO_ROOT: repository, NO_COLOR: "1" }
  });
  assert.ifError(result.error);
  assert.equal(result.status, 0, result.stdout + result.stderr);
  assert.equal(result.stdout.replace(/\r\n/gu, "\n"), expected);
  console.log(`ok   native Run from ${name}`);
}
