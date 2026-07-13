"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const { collectCollectionDiagnostics } = require("../src/froglet-collections");
const { createInterfaceIndex } = require("../src/froglet-interfaces");
const { inferReceiverType, scanSymbols, tokenize } = require("../src/froglet-symbols");

const extensionRoot = path.resolve(__dirname, "..");
const interfaces = createInterfaceIndex(["std", "core"].map((name) => ({
  path: path.join(extensionRoot, `interfaces/${name}.fleti`),
  source: readFileSync(path.join(extensionRoot, `interfaces/${name}.fleti`), "utf8")
})));
const options = { getMember: (type, name) => interfaces.getMember(type, name) };

test("scanner infers List and Map literals, member chains, and conservative index results", () => {
  const source = `
var empty = [];
var values = [1, 2, 3,];
var scores = {frog: 4, "toad": 7,};
values.
`;
  const symbols = scanSymbols(source, source.length);

  assert.equal(symbols.visibleValues.get("empty").typeName, "List");
  assert.equal(symbols.visibleValues.get("values").typeName, "List");
  assert.equal(symbols.visibleValues.get("scores").typeName, "Map");
  assert.equal(inferReceiverType(source, source.length, symbols), "List");
  assert.deepEqual(interfaces.getMembers("Map").map((member) => member.name),
    ["clear", "containsKey", "get", "length", "remove", "set"]);
});

test("collection and range loop variables are scoped with the authoritative item types", () => {
  const collection = "List values = []; for (item in values) { item";
  const range = "for (index in 10..0 step -2) { index";
  const after = "for (item in []) { item } item";

  assert.equal(scanSymbols(collection, collection.length).visibleValues.get("item").typeName, "Any");
  const rangeItem = scanSymbols(range, range.length).visibleValues.get("index");
  assert.equal(rangeItem.typeName, "Int");
  assert.equal(rangeItem.declaredType, true);
  assert.equal(scanSymbols(after, after.length).visibleValues.has("item"), false);
});

test("tokenizer recognizes range punctuation while step stays an ordinary identifier", () => {
  const tokens = tokenize("var step = 2; for (i in 0..10 step step) {} on game.fixedUpdate(step) {}");

  assert.equal(tokens.filter((token) => token.text === "..").length, 1);
  assert.equal(tokens.filter((token) => token.text === "step").length, 4);
  assert.ok(tokens.filter((token) => token.text === "step").every((token) => token.kind === "identifier"));
});

test("diagnostics mirror known collection type, argument, indexing, and real-time failures", () => {
  const source = `
List values = [1];
Map scores = {};
values.removeAt("wrong");
var invalid = 42[0];
on game.update(dt) {
    var local = [2];
    var table = {frog: 1};
    values.add(2);
    scores["frog"] = 2;
    values[0] = 3;
    var safe = scores.get("frog");
}
`;
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);
  const codes = diagnostics.map((entry) => entry.code);

  assert.equal(codes.filter((code) => code === "FLET5004").length, 4);
  assert.ok(codes.includes("FLET1216"));
  assert.ok(codes.includes("FLET2503"));
  assert.equal(diagnostics.some((entry) => entry.message.includes("values[0]")), false);
  assert.equal(diagnostics.some((entry) => entry.message.includes("Map.get")), false);
});

test("for-in diagnostics reject known noncollections and conservatively flag direct mutation", () => {
  const source = `
for (item in 42) {}
List values = [1, 2];
for (value in values) {
    values.clear();
}
Map scores = {frog: 1};
for (key in scores) {
    scores[key] = 2;
}
`;
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1219", "FLET2504", "FLET2504"]);
  assert.ok(diagnostics.filter((entry) => entry.code === "FLET2504")
    .every((entry) => entry.severity === "warning"));
});

test("range diagnostics validate known Int bounds and zero steps without making step global syntax", () => {
  const source = `
List items = [1, 2];
for (i in 0..items.length) {}
for (i in 10..0 step -2) {}
for (i in "wrong"..10) {}
for (i in 0..10 step 0) {}
for (i in 0..1 + step + "wrong") {}
for (i in 10..0 step-2) {}
for (i in 0..10 step(+2)) {}
for (i in 0..10 /* delimiter */ step /* amount */ 2) {}
for (i in 0..10 step -0) {}
var step = 2;
on game.fixedUpdate(step) {
    for (i in 0..10 step step) {}
}
`;
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1220", "FLET1221", "FLET1220"]);
  assert.match(diagnostics[2].message, /range end/u);
});

test("preallocated collection and range iteration remain allocation-free in real-time callbacks", () => {
  const source = `
List values = [1, 2, 3];
on game.update(dt) {
    for (value in values) { var current = value; }
    for (index in 0..values.length) { var currentIndex = index; }
}
`;

  assert.deepEqual(collectCollectionDiagnostics(source, "/virtual/main.flet", options), []);
});

test("break and continue are accepted only inside while, collection, and range loops", () => {
  const valid = `
while (true) {
    if (true) { continue; }
    for (item in []) {
        if (true) { break; }
        for (i in 0..2) { continue; }
    }
    break;
}
`;
  const invalid = `
break;
continue;
while (true) { break; }
continue;
print("break continue");
// break;
`;

  assert.deepEqual(collectCollectionDiagnostics(valid, "/virtual/valid.flet", options), []);
  assert.deepEqual(
    collectCollectionDiagnostics(invalid, "/virtual/invalid.flet", options).map((entry) => entry.code),
    ["FLET1222", "FLET1223", "FLET1223"]
  );
});
