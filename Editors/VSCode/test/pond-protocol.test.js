"use strict";

// Every case of Editors/PondEmbed/protocol-v1, the cases the JetBrains plugin, pond and Tadpole test too: the same
// message is accepted or refused for the same reason everywhere.

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");

const protocol = require("../src/pond-protocol");

const fixtures = path.join(__dirname, "..", "..", "PondEmbed", "protocol-v1");
const load = (name) => JSON.parse(fs.readFileSync(path.join(fixtures, name), "utf8"));

/** The case's input: `raw` as text ('@<n>' is n spaces), else the message, sent as the JSON text it travels as. */
function input(testCase) {
  if (Object.prototype.hasOwnProperty.call(testCase, "raw")) {
    const spaces = /^@(\d+)$/u.exec(testCase.raw);
    return spaces ? " ".repeat(Number(spaces[1])) : testCase.raw;
  }
  return JSON.stringify(testCase.message);
}

for (const [file, run] of [
  ["page-to-host.json", (text) => protocol.check("page-to-host", text)],
  ["host-to-page.json", (text) => protocol.check("host-to-page", text)],
  ["serve.json", (text) => protocol.checkServeLine(text)],
]) {
  const suite = load(file);
  test(`${file} is protocol ${protocol.PROTOCOL} and has cases`, () => {
    assert.equal(suite.protocol, protocol.PROTOCOL);
    assert.ok(suite.cases.length > 10);
  });
  for (const testCase of suite.cases) {
    test(`${file}: ${testCase.name}`, () => {
      const result = run(input(testCase));
      if (testCase.valid) {
        assert.equal(result.ok, true, `refused as ${result.reason}`);
        if (testCase.kind) {
          assert.equal(result.kind, testCase.kind);
        }
      } else {
        assert.equal(result.ok, false, "accepted");
        assert.equal(result.reason, testCase.reason);
      }
    });
  }
}

test("a parsed message is checked like its text", () => {
  assert.deepEqual(protocol.check("page-to-host", { pond: 1, type: "open", file: "../x", line: 1 }),
    { ok: false, reason: "bad-path" });
  assert.equal(protocol.check("page-to-host", { pond: 1, type: "viewChanged", view: "map" }).ok, true);
});

test("the builders make only messages the protocol accepts, and say so when they cannot", () => {
  assert.deepEqual(protocol.hello("vscode"), { pond: 1, type: "hello", protocol: 1, host: "vscode" });
  assert.throws(() => protocol.hello("emacs"), /bad-field:host/u);
  assert.deepEqual(protocol.view("<script>"), { pond: 1, type: "view", view: "function" });
  assert.deepEqual(protocol.view("file"), { pond: 1, type: "view", view: "file" });
  assert.deepEqual(protocol.follow("shop/price.flet", 12, 4),
    { pond: 1, type: "follow", file: "shop/price.flet", line: 12, column: 4 });
  // Outside the project, or a path the rules refuse: no file, the cursor still goes.
  assert.deepEqual(protocol.follow(null, 0, -2), { pond: 1, type: "follow", line: 1, column: 1 });
  assert.deepEqual(protocol.follow("../x.flet", 3, 2), { pond: 1, type: "follow", line: 3, column: 2 });
  const colors = { background: "#000", foreground: "#fff", accent: "#00f", border: "#ccc", muted: "#888" };
  // A font that could break out of the CSS is left out, not sent.
  assert.deepEqual(protocol.theme("dark", colors, "a;}b{", 13),
    { pond: 1, type: "theme", kind: "dark", colors, fontSize: 13 });
  assert.throws(() => protocol.theme("dark", { ...colors, muted: "red" }), /bad-field:colors/u);
});

test("the function view is the default one, and the page may offer it first", () => {
  assert.equal(protocol.DEFAULT_VIEW, "function");
  assert.deepEqual(protocol.VIEWS, ["function", "file", "module", "map", "symbol"]);
  assert.deepEqual(protocol.view("function"), { pond: 1, type: "view", view: "function" });
  const ready = { pond: 1, type: "ready", protocol: 1, views: protocol.VIEWS };
  assert.equal(protocol.check("page-to-host", ready).ok, true);
  // Every view the extension knows is a name the protocol takes.
  for (const view of protocol.VIEWS) {
    assert.equal(protocol.check("host-to-page", { pond: 1, type: "view", view }).ok, true, view);
  }
});
