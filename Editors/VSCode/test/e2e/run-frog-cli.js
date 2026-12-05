"use strict";

// Runs, for real, the commands the Run action builds in a froglet checkout (no Core project): the CLI the extension
// finds (resolveRunner, as in a trusted folder) and the arguments it gives `frog run` (buildFrogArguments). Each case
// runs on the VM and on the IL tier and the two outputs must agree; the instruction limit must stop a loop with
// FLET5001; and the `dotnet run --project Tools/FrogCli` form must run too.
//
// Prerequisite, from the repository root: dotnet build Tools/FrogCli -c Release
// Usage, from Editors/VSCode: node test/e2e/run-frog-cli.js

const assert = require("node:assert/strict");
const childProcess = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { buildFrogArguments, repositoryCli, resolveRunner } = require("../../src/froglet-runner");

const repository = path.resolve(__dirname, "..", "..", "..", "..");
const examples = path.join(repository, "Examples", "Froglet");

function run(cli, options) {
  const frog = buildFrogArguments(options);
  const result = childProcess.spawnSync(cli.command, [...cli.args, ...frog.args], {
    cwd: frog.cwd, encoding: "utf8", timeout: 600_000, env: { ...process.env, NO_COLOR: "1" }
  });
  return { status: result.status, stdout: result.stdout ?? "", stderr: result.stderr ?? "", args: frog.args };
}

function check(name, body) {
  try {
    body();
    console.log(`ok   ${name}`);
    return true;
  } catch (error) {
    console.log(`FAIL ${name}\n     ${String(error.message).split("\n").join("\n     ")}`);
    return false;
  }
}

const hello = path.join(examples, "hello.flet");
const runner = resolveRunner(hello, repository, "", { PATH: "" }, "", { trusted: true });
assert.equal(runner.kind, "cli", "a froglet checkout has no Core project: the CLI must be chosen");
assert.ok(runner.command, `no Froglet CLI found in ${repository}: dotnet build Tools/FrogCli -c Release`);
console.log(`CLI: ${[runner.command, ...runner.args].join(" ")} (${runner.origin})`);

const cases = [
  { name: "a whole file", options: { entryFile: hello }, expect: /Hello from Froglet!/u },
  {
    name: "an event with a scalar argument",
    options: { entryFile: path.join(examples, "source_events.flet"), eventName: "scored", arguments: ["3"] },
    expect: /Score received 3 total 15/u
  },
  {
    name: "a manifest's startup file and function",
    options: {
      entryFile: path.join(examples, "project_startup", "froglet.fletproj"), startupFile: "game.flet", functionName: "main"
    },
    // Once: the file is given explicitly, so the manifest's own startup does not run main a second time.
    expect: /^Froglet project startup\n42\n$/u
  }
];

let passed = true;
for (const { name, options, expect } of cases) {
  const vm = run(runner, { ...options, mode: "vm" });
  const il = run(runner, { ...options, mode: "il" });
  passed = check(`${name}: VM and IL agree (${vm.args.slice(1).map((a) => path.basename(a)).join(" ")})`, () => {
    assert.equal(vm.status, 0, `VM exit ${vm.status}\n${vm.stdout}${vm.stderr}`);
    assert.equal(il.status, 0, `IL exit ${il.status}\n${il.stdout}${il.stderr}`);
    assert.match(vm.stdout, expect);
    assert.equal(il.stdout, vm.stdout);
  }) && passed;
}

const loop = path.join(fs.mkdtempSync(path.join(os.tmpdir(), "froglet-run-e2e-")), "loop.flet");
fs.writeFileSync(loop, "Int i = 0;\nwhile (true) {\n    i = i + 1;\n}\n");
const capped = run(runner, { entryFile: loop, mode: "vm", maxInstructions: 1000 });
passed = check("the VM instruction limit stops a loop with FLET5001", () => {
  assert.notEqual(capped.status, 0);
  assert.match(capped.stdout + capped.stderr, /FLET5001/u);
}) && passed;
fs.rmSync(path.dirname(loop), { recursive: true, force: true });

// The form used when the checkout has no build: dotnet run over the CLI project (a no-op build here).
const source = repositoryCli(repository, { existsSync: (candidate) => !candidate.endsWith("frog.dll") && fs.existsSync(candidate) });
const viaProject = run(source, { entryFile: hello, mode: "vm" });
passed = check(`dotnet run --project Tools/FrogCli runs the file too`, () => {
  assert.deepEqual(source.args.slice(0, 2), ["run", "--project"]);
  assert.equal(viaProject.status, 0, `exit ${viaProject.status}\n${viaProject.stdout}${viaProject.stderr}`);
  assert.match(viaProject.stdout, /Hello from Froglet!/u);
}) && passed;

process.exitCode = passed ? 0 : 1;
