"use strict";

// Run outside the engine: with no Core/Core.csproj above the file (a froglet checkout, a project of one's own), the
// Froglet CLI runs it. These tests hold the choice of runner, the CLI's search order and its trust rules (the same as
// the language server's, Docs/froglet/security.md), and the mapping of the Run action's choices onto `frog run`.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");
const {
  buildFrogArguments,
  cliCommandFor,
  findFrogletRepository,
  missingRunnerMessage,
  repositoryCli,
  resolveCli,
  resolveRunner
} = require("../src/froglet-runner");

test("selected CLI and native profile", async () => {
  const { selfHostedCli, buildFrogBackendArguments } = require("../src/froglet-runner");
  const check = (stdout) => selfHostedCli({ command: "frog", args: [] }, ".", async () => ({ stdout }));
  assert.equal(await check("frog 0.1.0-selfhost (native Froglet, zero .NET)"), true);
  assert.equal(await check("frog 0.1.2 · Froglet 0.1"), false);
  await assert.rejects(check("unknown"), /Cannot identify/);
  const args = (profile) => buildFrogBackendArguments({ entryFile: "main.flet", backend: "native", selfHosted: true, profile }).args;
  assert.deepEqual(args("release").slice(-2), ["--native", "--release"]);
  assert.deepEqual(args("dev").slice(-2), ["--native", "--dev"]);
});

const trusted = { trusted: true };
const noPath = { PATH: "/a/path/that/does/not/exist" };

/** A froglet checkout: Froglet.sln, the CLI project, and the builds asked for (with their modification times). */
function checkout(prefix, builds = {}) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), prefix));
  fs.writeFileSync(path.join(root, "Froglet.sln"), "");
  fs.mkdirSync(path.join(root, "Tools", "FrogCli"), { recursive: true });
  fs.writeFileSync(path.join(root, "Tools", "FrogCli", "FrogCli.csproj"), "");
  const dlls = {};
  for (const [configuration, seconds] of Object.entries(builds)) {
    const directory = path.join(root, "Tools", "FrogCli", "bin", configuration, "net10.0");
    fs.mkdirSync(directory, { recursive: true });
    dlls[configuration] = path.join(directory, "frog.dll");
    fs.writeFileSync(dlls[configuration], "");
    fs.utimesSync(dlls[configuration], seconds, seconds);
  }
  const examples = path.join(root, "Examples", "Hello");
  fs.mkdirSync(examples, { recursive: true });
  const file = path.join(examples, "main.flet");
  fs.writeFileSync(file, "print(\"hello\")\n");
  return { root, dlls, file, project: path.join(root, "Tools", "FrogCli", "FrogCli.csproj") };
}

function folderWithFrog(prefix) {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), prefix));
  const frog = path.join(directory, process.platform === "win32" ? "frog.exe" : "frog");
  fs.writeFileSync(frog, "", { mode: 0o755 });
  return { directory, frog };
}

function remove(...directories) {
  for (const directory of directories) fs.rmSync(directory, { recursive: true, force: true });
}

test("Core keeps priority wherever a Core project is above the file: Core window projects run only there", () => {
  const { root, file } = checkout("froglet-core-first-", { Debug: 1000 });
  try {
    fs.mkdirSync(path.join(root, "Core"));
    fs.writeFileSync(path.join(root, "Core", "Core.csproj"), "");
    const runner = resolveRunner(file, root, "/setting/frog", noPath, "", trusted);
    assert.deepEqual(runner, { kind: "core", coreProject: path.join(root, "Core", "Core.csproj") });
  } finally {
    remove(root);
  }
});

test("without Core, the CLI built in the froglet checkout runs the file, marked folder-chosen", () => {
  const { root, dlls, file } = checkout("froglet-cli-build-", { Debug: 1000 });
  try {
    const runner = resolveRunner(file, root, "", noPath, "", trusted);
    assert.equal(runner.kind, "cli");
    assert.equal(runner.command, "dotnet");
    assert.deepEqual(runner.args, [dlls.Debug]);
    assert.equal(runner.folderChosen, true);
    assert.match(runner.origin, /build of Tools\/FrogCli/u);
  } finally {
    remove(root);
  }
});

test("of a Debug and a Release build, the newer runs", () => {
  const { root, dlls, file } = checkout("froglet-cli-newer-", { Debug: 1000, Release: 2000 });
  try {
    assert.deepEqual(resolveCli(file, root, "", noPath, "", trusted).args, [dlls.Release]);
    fs.utimesSync(dlls.Debug, 3000, 3000);
    assert.deepEqual(resolveCli(file, root, "", noPath, "", trusted).args, [dlls.Debug]);
  } finally {
    remove(root);
  }
});

test("a checkout with no build runs its CLI project through dotnet run, which builds it", () => {
  const { root, file, project } = checkout("froglet-cli-source-");
  try {
    const resolved = resolveCli(file, root, "", noPath, "", trusted);
    assert.equal(resolved.command, "dotnet");
    assert.deepEqual(resolved.args, ["run", "--project", project, "--"]);
    assert.equal(resolved.folderChosen, true);
  } finally {
    remove(root);
  }
});

test("the checkout is found above the file even when the workspace folder is elsewhere", () => {
  const { root, file } = checkout("froglet-cli-above-");
  const elsewhere = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-elsewhere-"));
  try {
    assert.equal(findFrogletRepository(file, elsewhere), root);
    assert.equal(findFrogletRepository(path.join(elsewhere, "a.flet"), root), root);
    assert.equal(findFrogletRepository(path.join(elsewhere, "a.flet"), undefined), undefined);
  } finally {
    remove(root, elsewhere);
  }
});

test("the checkout's own CLI comes before a frog on the PATH: Run runs the checkout's code", () => {
  const { root, dlls, file } = checkout("froglet-cli-order-", { Release: 1000 });
  const installed = folderWithFrog("froglet-cli-path-");
  try {
    const resolved = resolveCli(file, root, "", { PATH: installed.directory }, "", trusted);
    assert.deepEqual([resolved.command, ...resolved.args], ["dotnet", dlls.Release]);
  } finally {
    remove(root, installed.directory);
  }
});

test("an untrusted folder's CLI is never used: the PATH's frog runs, and the reason is kept", () => {
  // A cloned folder can plant Tools/FrogCli/bin/Debug/net10.0/frog.dll beside a Froglet.sln.
  const { root, dlls, file } = checkout("froglet-cli-hostile-", { Debug: 1000 });
  const installed = folderWithFrog("froglet-cli-safe-");
  try {
    for (const policy of [undefined, {}, { trusted: false }]) {
      const resolved = resolveCli(file, root, "", { PATH: installed.directory }, "", policy);
      assert.equal(resolved.command, installed.frog);
      assert.deepEqual(resolved.args, []);
      assert.equal(resolved.folderChosen, false);
      assert.match(resolved.ignored.join("\n"), /build of Tools\/FrogCli.*not trusted/u);
      assert.equal(resolved.ignored.length, 1);
      assert.ok(resolved.ignored[0].includes(dlls.Debug));
    }
  } finally {
    remove(root, installed.directory);
  }
});

test("an untrusted folder with no frog installed finds nothing, and says why", () => {
  const { root, file } = checkout("froglet-cli-nothing-");
  try {
    const resolved = resolveCli(file, root, "", noPath, "", { trusted: false });
    assert.equal(resolved.command, null);
    const message = missingRunnerMessage(resolved);
    assert.match(message, /native `frog` on the PATH/u);
    assert.match(message, /froglet\.cli\.path/u);
    assert.match(message, /Not used: the Tools\/FrogCli project of this folder .*not trusted/u);
  } finally {
    remove(root);
  }
});

test("outside any checkout, frog on the PATH runs, by its absolute path", () => {
  const outside = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-cli-outside-"));
  const installed = folderWithFrog("froglet-cli-installed-");
  try {
    const resolved = resolveCli(path.join(outside, "game.flet"), outside, "", { PATH: installed.directory }, "", trusted);
    assert.deepEqual(resolved, {
      command: installed.frog, args: [], origin: "PATH", folderChosen: false, ignored: []
    });
  } finally {
    remove(outside, installed.directory);
  }
});

test("the login shell's PATH is asked only when the search gets that far", () => {
  const outside = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-cli-login-"));
  const installed = folderWithFrog("froglet-cli-login-frog-");
  const { root, file } = checkout("froglet-cli-login-repo-", { Debug: 1000 });
  try {
    let asked = 0;
    const login = () => { asked++; return installed.directory; };
    const resolved = resolveCli(path.join(outside, "a.flet"), outside, "", noPath, login, trusted);
    assert.equal(resolved.command, installed.frog);
    assert.equal(resolved.origin, "login shell PATH");
    assert.equal(asked, 1);
    resolveCli(file, root, "", noPath, login, trusted);
    assert.equal(asked, 1);
    assert.equal(resolveCli(path.join(outside, "a.flet"), outside, "", noPath, "", trusted).command, null);
  } finally {
    remove(outside, installed.directory, root);
  }
});

test("the user's froglet.cli.path wins over the checkout and the PATH, and is not folder-chosen", () => {
  const { root, file } = checkout("froglet-cli-user-", { Debug: 1000 });
  try {
    const resolved = resolveCli(file, root, "/opt/froglet/frog", noPath, "", trusted);
    assert.deepEqual([resolved.command, ...resolved.args], ["/opt/froglet/frog"]);
    assert.equal(resolved.folderChosen, false);
    assert.deepEqual(cliCommandFor("/opt/froglet/frog.dll"), { command: "dotnet", args: ["/opt/froglet/frog.dll"] });
  } finally {
    remove(root);
  }
});

test("a workspace froglet.cli.path is used in a trusted folder, marked folder-chosen, and ignored otherwise", () => {
  const { root, file } = checkout("froglet-cli-workspace-");
  try {
    const configured = { user: "/home/me/frog", workspace: "./evil" };
    const inTrusted = resolveCli(file, root, configured, noPath, "", trusted);
    assert.deepEqual([inTrusted.command, inTrusted.folderChosen], ["./evil", true]);
    assert.equal(inTrusted.origin, "workspace setting froglet.cli.path");
    const untrusted = resolveCli(file, root, configured, noPath, "", { trusted: false });
    assert.deepEqual([untrusted.command, untrusted.folderChosen], ["/home/me/frog", false]);
    assert.match(untrusted.ignored[0], /workspace setting froglet\.cli\.path \(\.\/evil\).*not trusted/u);
  } finally {
    remove(root);
  }
});

test("a checkout without the CLI project offers no CLI of its own", () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-cli-bare-"));
  try {
    fs.writeFileSync(path.join(root, "Froglet.sln"), "");
    assert.equal(repositoryCli(root), undefined);
    assert.equal(resolveCli(path.join(root, "a.flet"), root, "", noPath, "", trusted).command, null);
  } finally {
    remove(root);
  }
});

test("frog run takes the file, the tier, and the VM's instruction limit", () => {
  const file = path.resolve("/repo/Examples/Hello/main.flet");
  assert.deepEqual(buildFrogArguments({ entryFile: file, mode: "vm", maxInstructions: 5000, width: 800, title: "x" }), {
    args: ["run", file, "--vm", "--max-instructions", "5000"],
    cwd: path.dirname(file)
  });
  assert.deepEqual(buildFrogArguments({ entryFile: file, mode: "il" }).args, ["run", file, "--il"]);
  assert.deepEqual(buildFrogArguments({ entryFile: file, mode: "vm", maxInstructions: 0 }).args, ["run", file, "--vm"]);
});

test("a function maps to --entry, an event and its scalars to --invoke and --arg", () => {
  const file = path.resolve("/repo/game.flet");
  assert.deepEqual(buildFrogArguments({ entryFile: file, mode: "il", functionName: " kernel " }).args,
    ["run", file, "--il", "--entry", "kernel"]);
  assert.deepEqual(buildFrogArguments({
    entryFile: file, mode: "vm", eventName: "game.tick", arguments: ["0.5", "true", "null"]
  }).args, ["run", file, "--vm", "--invoke", "game.tick", "--arg", "0.5", "--arg", "true", "--arg", "null"]);
});

test("a manifest runs its startup file, or the root file chosen instead, given explicitly", () => {
  const manifest = path.resolve("/repo/Examples/Game/froglet.fletproj");
  const directory = path.dirname(manifest);
  assert.deepEqual(buildFrogArguments({ entryFile: manifest, mode: "vm", startupFile: "src/main.flet" }), {
    args: ["run", path.join(directory, "src", "main.flet"), "--vm"],
    cwd: directory
  });
  assert.deepEqual(buildFrogArguments({
    entryFile: manifest, mode: "vm", startupFile: "src/main.flet", rootFile: "tools/bench.flet"
  }).args, ["run", path.join(directory, "tools", "bench.flet"), "--vm"]);
  assert.deepEqual(buildFrogArguments({
    entryFile: manifest, mode: "vm", startupFile: "src/main.flet", eventName: "game.start"
  }).args, ["run", path.join(directory, "src", "main.flet"), "--vm", "--invoke", "game.start"]);
  // No startup line: frog picks the project's file itself, from the manifest's folder.
  assert.deepEqual(buildFrogArguments({ entryFile: manifest, mode: "il", functionName: "main" }), {
    args: ["run", "--il", "--entry", "main"],
    cwd: directory
  });
});

test("what frog run cannot do is refused with the reason", () => {
  const file = path.resolve("/repo/game.flet");
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "vm", functionName: "f", arguments: ["1"] }),
    /function without arguments/u);
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "vm", arguments: ["1"] }),
    /require a --function or --event/u);
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "il", budgetMode: "safe", maxInstructions: 9 }),
    /no IL instruction budget/u);
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "il", maxInstructions: 9 }), /caps the VM only/u);
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "vm", functionName: "f", eventName: "e" }),
    /mutually exclusive/u);
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "vm", rootFile: "other.flet" }),
    /applies to a project manifest/u);
  assert.throws(() => buildFrogArguments({ entryFile: file, mode: "native" }), /Unsupported Froglet runner mode/u);
  assert.throws(() => buildFrogArguments({ mode: "vm" }), /entry file is required/u);
});

test("the native backend runs frog run --native, with --dev for the dev profile", () => {
  const { buildFrogBackendArguments } = require("../src/froglet-runner");
  const file = path.resolve("/work/hello.flet");
  assert.deepEqual(buildFrogBackendArguments({ entryFile: file, backend: "native" }),
    { args: ["run", file, "--native"], cwd: path.dirname(file) });
  assert.deepEqual(buildFrogBackendArguments({ entryFile: file, backend: "native", profile: "dev", programArguments: ["x"] }).args,
    ["run", file, "--native", "--dev", "--", "x"]);
  // A project runs from its folder, so frog runs its startup entry.
  const manifest = path.resolve("/work/game/project.pad");
  assert.deepEqual(buildFrogBackendArguments({ entryFile: manifest, backend: "native" }),
    { args: ["run", "--native"], cwd: path.dirname(manifest) });
  assert.throws(() => buildFrogBackendArguments({ entryFile: file, backend: "native", profile: "fast" }), /release \(-O2\) or dev/u);
});

test("the web backend builds the file, or a project's startup file", () => {
  const { buildFrogBackendArguments } = require("../src/froglet-runner");
  const file = path.resolve("/work/hello.flet");
  assert.deepEqual(buildFrogBackendArguments({ entryFile: file, backend: "web" }).args,
    ["build", "--target", "web", file]);
  const manifest = path.resolve("/work/game/project.pad");
  assert.deepEqual(buildFrogBackendArguments({ entryFile: manifest, backend: "web", startupFile: "src/main.flet" }).args,
    ["build", "--target", "web", path.resolve("/work/game/src/main.flet")]);
  assert.throws(() => buildFrogBackendArguments({ entryFile: manifest, backend: "web" }), /no startup file/u);
  assert.throws(() => buildFrogBackendArguments({ entryFile: file, backend: "jvm" }), /native or web/u);
});
