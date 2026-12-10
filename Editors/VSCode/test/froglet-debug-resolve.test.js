"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");

const { adapterCommandFor, resolveAdapter, hoverExpressionRange } = require("../src/froglet-debug-resolve");

test("a .dll adapter runs through dotnet with the debug subcommand", () => {
  assert.deepEqual(adapterCommandFor("/opt/froglet/FrogletCli.dll"),
    { command: "dotnet", args: ["/opt/froglet/FrogletCli.dll", "debug"] });
  assert.deepEqual(adapterCommandFor("/usr/local/bin/froglet"),
    { command: "/usr/local/bin/froglet", args: ["debug"] });
});

test("the setting wins over the environment, which wins over the repository build", () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-dap-"));
  try {
    fs.writeFileSync(path.join(root, "Froglet.sln"), "");
    const dll = path.join(root, "Tools", "FrogletCli", "bin", "Debug", "net10.0", "FrogletCli.dll");
    fs.mkdirSync(path.dirname(dll), { recursive: true });
    fs.writeFileSync(dll, "");
    const workspace = path.join(root, "Examples");
    fs.mkdirSync(workspace);

    assert.equal(resolveAdapter(workspace, "/x/froglet", { PATH: "" }).origin, "setting froglet.debug.adapterPath");
    assert.equal(resolveAdapter(workspace, "", { PATH: "", FROGLET_DAP: "/y/FrogletCli.dll" }).origin, "$FROGLET_DAP");
    const built = resolveAdapter(workspace, "", { PATH: "" }, "", { trusted: true });
    assert.equal(built.origin, "repository build");
    assert.deepEqual(built.args, [dll, "debug"]);
    assert.equal(built.folderChosen, true);
    assert.equal(resolveAdapter(os.tmpdir(), "", { PATH: "" }), null);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("the repository build prefers frog over the deprecated FrogletCli alias", () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-dap-"));
  try {
    fs.writeFileSync(path.join(root, "Froglet.sln"), "");
    for (const [project, assembly] of [["FrogCli", "frog.dll"], ["FrogletCli", "FrogletCli.dll"]]) {
      const dll = path.join(root, "Tools", project, "bin", "Debug", "net10.0", assembly);
      fs.mkdirSync(path.dirname(dll), { recursive: true });
      fs.writeFileSync(dll, "");
    }
    const built = resolveAdapter(root, "", { PATH: "" }, "", { trusted: true });
    assert.equal(built.args[0], path.join(root, "Tools", "FrogCli", "bin", "Debug", "net10.0", "frog.dll"));
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("an untrusted folder's CLI build and workspace adapter path are never used", () => {
  // A cloned repository can plant Tools/FrogCli/bin/Debug/net10.0/frog.dll and point .vscode/settings.json at a
  // script: neither may start (Docs/froglet/security.md).
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "froglet-dap-hostile-"));
  try {
    fs.writeFileSync(path.join(root, "Froglet.sln"), "");
    const dll = path.join(root, "Tools", "FrogCli", "bin", "Debug", "net10.0", "frog.dll");
    fs.mkdirSync(path.dirname(dll), { recursive: true });
    fs.writeFileSync(dll, "");

    assert.equal(resolveAdapter(root, "", { PATH: "" }), null);
    assert.equal(resolveAdapter(root, "", { PATH: "" }, "", { trusted: false }), null);

    const settings = { user: "/home/me/frog", workspace: path.join(root, "evil.sh") };
    const untrusted = resolveAdapter(root, settings, { PATH: "" }, "", { trusted: false });
    assert.equal(untrusted.command, "/home/me/frog");
    assert.equal(untrusted.folderChosen, false);
    assert.match(untrusted.ignored.join("\n"), /workspace setting froglet\.debug\.adapterPath/);

    const trustedWorkspace = resolveAdapter(root, settings, { PATH: "" }, "", { trusted: true });
    assert.equal(trustedWorkspace.command, path.join(root, "evil.sh"));
    assert.equal(trustedWorkspace.folderChosen, true);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test("a hover evaluates the dotted name that ends at the hovered word", () => {
  const line = "    var scaled = player.position.x * factor;";
  const slice = (offset) => {
    const range = hoverExpressionRange(line, offset);
    return range && line.slice(range.start, range.end);
  };
  assert.equal(slice(line.indexOf("x *")), "player.position.x");
  assert.equal(slice(line.indexOf("position") + 2), "player.position");
  assert.equal(slice(line.indexOf("player")), "player");
  assert.equal(slice(line.indexOf("factor") + 3), "factor");
  assert.equal(slice(line.indexOf("=")), null);
  assert.equal(hoverExpressionRange("var n = 42;", 9), null);
});

test("every backend has a launch configuration, the VM first with the debugger", () => {
  const { backendConfigurations } = require("../src/froglet-debug-resolve");
  const configurations = backendConfigurations("/w/a.flet");
  assert.deepEqual(configurations.map((configuration) => configuration.backend ?? "vm"),
    ["vm", "il", "native", "native", "web"]);
  assert.deepEqual(configurations.filter((c) => c.backend === "native").map((c) => c.profile), ["release", "dev"]);
  assert.ok(configurations.every((configuration) => configuration.type === "froglet" && configuration.program === "/w/a.flet"));
});
