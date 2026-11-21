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
    fs.writeFileSync(path.join(root, "FrogEngine.sln"), "");
    const dll = path.join(root, "Tools", "FrogletCli", "bin", "Debug", "net10.0", "FrogletCli.dll");
    fs.mkdirSync(path.dirname(dll), { recursive: true });
    fs.writeFileSync(dll, "");
    const workspace = path.join(root, "Examples");
    fs.mkdirSync(workspace);

    assert.equal(resolveAdapter(workspace, "/x/froglet", { PATH: "" }).origin, "setting froglet.debug.adapterPath");
    assert.equal(resolveAdapter(workspace, "", { PATH: "", FROGLET_DAP: "/y/FrogletCli.dll" }).origin, "$FROGLET_DAP");
    const built = resolveAdapter(workspace, "", { PATH: "" });
    assert.equal(built.origin, "repository build");
    assert.deepEqual(built.args, [dll, "debug"]);
    assert.equal(resolveAdapter(os.tmpdir(), "", { PATH: "" }), null);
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
