"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");

const {
  atLeast,
  commandFor,
  consentKey,
  findOnPath,
  findRepositoryBuild,
  resolveServer,
  startFailureAdvice,
} = require("../src/froglet-lsp-resolve");

// These tests describe the contract the three editor plugins share. It is written twice — here and in
// Editors/Neovim/lua/froglet/server.lua — because the editors share no language; they must behave alike, and that is
// what is checked. The trust cases come from Docs/froglet/security.md: a program the opened folder chose never starts
// in an untrusted folder, and comes back `folderChosen` in a trusted one.

const trusted = { trusted: true };

test("native packages start their own frog in Restricted Mode and respect a user override", (t) => {
  const extensionPath = fs.mkdtempSync(path.join(os.tmpdir(), "frog-native-"));
  t.after(() => fs.rmSync(extensionPath, { recursive: true, force: true }));
  const frog = path.join(extensionPath, "server", process.platform === "win32" ? "frog.exe" : "frog");
  fs.mkdirSync(path.dirname(frog));
  fs.writeFileSync(frog, "");
  const policy = { trusted: false, extensionPath };
  const server = resolveServer("", { workspace: "/untrusted/frog" }, {}, "", policy);
  assert.equal(server.command, frog);
  assert.deepEqual(server.args, ["lsp", "--stdio"]);
  assert.equal(server.folderChosen, false);
  assert.equal(resolveServer("", "/opt/user/frog", {}, "", policy).command, "/opt/user/frog");
});

/** A folder holding Froglet.sln and a built server, as a clone of the repository (or a hostile copy) does. */
function repositoryWithBuild(prefix) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), prefix));
  fs.writeFileSync(path.join(root, "Froglet.sln"), "");
  const binary = path.join(root, "Tools", "FrogletLanguageServer", "bin", "Debug", "net10.0");
  fs.mkdirSync(binary, { recursive: true });
  fs.writeFileSync(path.join(binary, "FrogletLanguageServer.dll"), "");
  return { root, dll: path.join(binary, "FrogletLanguageServer.dll") };
}

test("a native frog runs as frog lsp", () => {
  assert.deepEqual(commandFor("/opt/froglet/frog"), { command: "/opt/froglet/frog", args: ["lsp", "--stdio"] });
  assert.deepEqual(commandFor("C:\\froglet\\frog.exe"), { command: "C:\\froglet\\frog.exe", args: ["lsp", "--stdio"] });
  assert.deepEqual(commandFor("/out/frog-next"), { command: "/out/frog-next", args: ["lsp", "--stdio"] });
  assert.deepEqual(commandFor("/opt/froglet/froglet-lsp"), { command: "/opt/froglet/froglet-lsp", args: ["--stdio"] });
});

test("on Windows, a path to frog starts the frog.exe beside it", { skip: process.platform !== "win32" }, () => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), "frog-exe-"));
  fs.writeFileSync(path.join(folder, "frog.exe"), "");
  assert.deepEqual(commandFor(path.join(folder, "frog")), { command: path.join(folder, "frog.exe"), args: ["lsp", "--stdio"] });
});

test("FROGLET_LSP naming a native frog runs frog lsp", () => {
  const resolved = resolveServer("/nowhere", "", { FROGLET_LSP: "/opt/froglet/frog", PATH: "" });
  assert.deepEqual([resolved.command, resolved.args], ["/opt/froglet/frog", ["lsp", "--stdio"]]);
});

test("a .dll path runs with dotnet", () => {
  assert.deepEqual(commandFor("/x/FrogletLanguageServer.dll"), {
    command: "dotnet",
    args: ["/x/FrogletLanguageServer.dll", "--stdio"],
  });
});

test("an executable runs as it is", () => {
  assert.deepEqual(commandFor("/usr/local/bin/froglet-lsp"), {
    command: "/usr/local/bin/froglet-lsp",
    args: ["--stdio"],
  });
});

test("the user's setting wins over everything else, and is not folder-chosen", () => {
  const resolved = resolveServer("/tmp", "/setting/froglet-lsp", { FROGLET_LSP: "/env/froglet-lsp" });
  assert.equal(resolved.command, "/setting/froglet-lsp");
  assert.equal(resolved.origin, "setting froglet.lsp.path");
  assert.equal(resolved.folderChosen, false);
});

test("the environment variable comes before detection", () => {
  const resolved = resolveServer("/tmp", "", { FROGLET_LSP: "/env/S.dll" });
  assert.equal(resolved.command, "dotnet");
  assert.equal(resolved.origin, "$FROGLET_LSP");
  assert.equal(resolved.folderChosen, false);
});

test("with nothing configured, the bare command is the last resort", () => {
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-empty-"));
  try {
    const resolved = resolveServer(empty, "", {});
    assert.equal(resolved.command, "froglet-lsp");
    assert.equal(resolved.origin, "$PATH");
  } finally {
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("a repository build is found by walking up", () => {
  const { root, dll } = repositoryWithBuild("froglet-repo-");
  try {
    const nested = path.join(root, "Examples", "Project", "Scripts");
    fs.mkdirSync(nested, { recursive: true });
    assert.equal(findRepositoryBuild(nested), dll);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("versions compare by number, not by text", () => {
  assert.equal(atLeast("0.1.0", "0.1.0"), true);
  assert.equal(atLeast("0.0.9", "0.1.0"), false);
  assert.equal(atLeast("1.2", "0.1.0"), true);
  // 10 is newer than 9, which a string comparison would get wrong.
  assert.equal(atLeast("0.10.0", "0.9.0"), true);
  assert.equal(atLeast(undefined, "0.1.0"), false);
});

test("a server installed on the PATH comes before a repository build, by its absolute path", () => {
  // The cross-editor rule: a development build never silently hides an installed server. The path is absolute, so
  // starting it searches nothing again (on Windows that search would include the current folder).
  const { root } = repositoryWithBuild("froglet-order-");
  const installed = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-path-"));
  try {
    fs.writeFileSync(path.join(installed, "froglet-lsp"), "");
    const resolved = resolveServer(root, "", { PATH: installed }, "", trusted);
    assert.equal(resolved.command, path.join(installed, "froglet-lsp"));
    assert.equal(resolved.origin, "$PATH");
    assert.equal(resolved.folderChosen, false);
  } finally {
    fs.rmSync(installed, { recursive: true, force: true });
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("with nothing on the PATH, a trusted folder's repository build takes over, marked folder-chosen", () => {
  const { root, dll } = repositoryWithBuild("froglet-fallback-");
  try {
    const resolved = resolveServer(root, "", { PATH: "/a/path/that/does/not/exist" }, "", trusted);
    assert.equal(resolved.command, "dotnet");
    assert.deepEqual(resolved.args, [dll, "--stdio"]);
    assert.equal(resolved.origin, "repository build");
    assert.equal(resolved.folderChosen, true);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("an untrusted folder's repository build is never used", () => {
  // A cloned repository can plant Tools/FrogletLanguageServer/bin/Debug/net10.0/FrogletLanguageServer.dll beside a
  // Froglet.sln: opening it must not run that file.
  const { root, dll } = repositoryWithBuild("froglet-hostile-");
  try {
    for (const policy of [undefined, {}, { trusted: false }]) {
      const resolved = resolveServer(root, "", { PATH: "/nowhere" }, "", policy);
      assert.notEqual(resolved.command, "dotnet");
      assert.ok(!resolved.args.includes(dll));
      assert.equal(resolved.folderChosen, false);
      assert.match(resolved.ignored.join("\n"), /built inside this folder/);
    }
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("a workspace value of froglet.lsp.path is ignored in an untrusted folder, and the user's value used", () => {
  const configured = { user: "/home/me/froglet-lsp", workspace: "./evil.sh" };
  const resolved = resolveServer("/tmp", configured, {}, "", { trusted: false });
  assert.equal(resolved.command, "/home/me/froglet-lsp");
  assert.equal(resolved.folderChosen, false);
  assert.match(resolved.ignored.join("\n"), /workspace setting froglet\.lsp\.path \(\.\/evil\.sh\)/);

  const alone = resolveServer("/tmp", { workspace: "./evil.sh" }, { FROGLET_LSP: "/env/froglet-lsp" });
  assert.equal(alone.command, "/env/froglet-lsp");
});

test("a workspace value of froglet.lsp.path in a trusted folder is used, marked folder-chosen", () => {
  const resolved = resolveServer("/tmp", { user: "/home/me/froglet-lsp", workspace: "/repo/dev.dll" }, {}, "", trusted);
  assert.equal(resolved.command, "dotnet");
  assert.deepEqual(resolved.args, ["/repo/dev.dll", "--stdio"]);
  assert.equal(resolved.origin, "workspace setting froglet.lsp.path");
  assert.equal(resolved.folderChosen, true);
});

test("the consent key depends on the folder and on the exact program", () => {
  const a = consentKey("/repo", { command: "dotnet", args: ["/repo/a.dll", "--stdio"] });
  assert.equal(a, consentKey("/repo", { command: "dotnet", args: ["/repo/a.dll", "--stdio"] }));
  assert.notEqual(a, consentKey("/other", { command: "dotnet", args: ["/repo/a.dll", "--stdio"] }));
  assert.notEqual(a, consentKey("/repo", { command: "dotnet", args: ["/repo/b.dll", "--stdio"] }));
});

test("a relative or empty PATH entry is never searched: it would be the opened folder", () => {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-cwd-"));
  const previous = process.cwd();
  try {
    fs.writeFileSync(path.join(folder, "froglet-lsp"), "");
    process.chdir(folder);
    const separator = process.platform === "win32" ? ";" : ":";
    assert.equal(findOnPath("froglet-lsp", { PATH: ["", ".", "bin"].join(separator) }), null);
  } finally {
    process.chdir(previous);
    fs.rmSync(folder, { recursive: true, force: true });
  }
});

test("the login shell's PATH catches a VS Code started from the Dock", () => {
  // Started from the Dock, the application gets a minimal PATH: a server installed by Homebrew is invisible. The path
  // returned must be ABSOLUTE, since the child inherits VS Code's truncated PATH and a bare name would still fail.
  const installed = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-login-"));
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-empty-"));
  try {
    const binary = path.join(installed, "froglet-lsp");
    fs.writeFileSync(binary, "");

    const resolved = resolveServer(empty, "", { PATH: "/usr/bin" }, installed);

    assert.equal(resolved.command, binary);
    assert.deepEqual(resolved.args, ["--stdio"]);
    assert.equal(resolved.origin, "login shell PATH");
  } finally {
    fs.rmSync(installed, { recursive: true, force: true });
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("the process PATH keeps priority over the login shell's", () => {
  const visible = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-visible-"));
  const login = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-login-"));
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-empty-"));
  try {
    fs.writeFileSync(path.join(visible, "froglet-lsp"), "");
    fs.writeFileSync(path.join(login, "froglet-lsp"), "");

    const resolved = resolveServer(empty, "", { PATH: visible }, login);

    assert.equal(resolved.command, path.join(visible, "froglet-lsp"));
    assert.equal(resolved.origin, "$PATH");
  } finally {
    fs.rmSync(visible, { recursive: true, force: true });
    fs.rmSync(login, { recursive: true, force: true });
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("a server the login shell sees comes before the repository build", () => {
  const { root } = repositoryWithBuild("froglet-repo-");
  const login = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-login-"));
  try {
    fs.writeFileSync(path.join(login, "froglet-lsp"), "");
    const resolved = resolveServer(root, "", {}, login, trusted);
    assert.equal(resolved.command, path.join(login, "froglet-lsp"));
    assert.equal(resolved.origin, "login shell PATH");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
    fs.rmSync(login, { recursive: true, force: true });
  }
});

test("an empty login shell PATH changes nothing", () => {
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-empty-"));
  try {
    const resolved = resolveServer(empty, "", {}, "");
    assert.equal(resolved.command, "froglet-lsp");
    assert.equal(resolved.origin, "$PATH");
  } finally {
    fs.rmSync(empty, { recursive: true, force: true });
  }
});

test("a checkout with no server built says the exact command that builds it", () => {
  // The case of a fresh worktree: nothing on the PATH, no build, so the bare command fails to start.
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-unbuilt-"));
  try {
    fs.writeFileSync(path.join(root, "Froglet.sln"), "");
    const nested = path.join(root, "Examples");
    fs.mkdirSync(nested);
    const resolved = resolveServer(nested, "", { PATH: "/nowhere" }, "", trusted);
    assert.equal(resolved.command, "froglet-lsp");
    const advice = startFailureAdvice(nested, resolved);
    assert.match(advice, /`dotnet build Tools\/FrogletLanguageServer -c Release` in /u);
    assert.ok(advice.includes(root));
    assert.match(advice, /froglet\.lsp\.path/u);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("a checkout whose build the folder's trust ruled out says so, not that nothing is built", () => {
  const { root } = repositoryWithBuild("froglet-built-untrusted-");
  try {
    const resolved = resolveServer(root, "", { PATH: "/nowhere" }, "", { trusted: false });
    const advice = startFailureAdvice(root, resolved);
    assert.doesNotMatch(advice, /dotnet build/u);
    assert.match(advice, /Not used: the language server built inside this folder .*not trusted/u);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("outside a checkout, or for a server that was found, the advice is the settings", () => {
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-no-checkout-"));
  try {
    const bare = resolveServer(empty, "", { PATH: "/nowhere" });
    assert.equal(startFailureAdvice(empty, bare),
      "Put the native frog on the PATH, or set the user setting froglet.lsp.path or the FROGLET_LSP variable.");
    const configured = resolveServer(empty, "/opt/froglet-lsp", {});
    assert.equal(startFailureAdvice(empty, configured),
      "Check the user setting froglet.lsp.path or the FROGLET_LSP variable.");
  } finally {
    fs.rmSync(empty, { recursive: true, force: true });
  }
});
