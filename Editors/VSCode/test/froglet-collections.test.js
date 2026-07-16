"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const { collectCollectionDiagnostics } = require("../src/froglet-collections");
const { genericTypeMembers } = require("../src/froglet-types");
const { createInterfaceIndex } = require("../src/froglet-interfaces");
const { inferReceiverType, inferTypeAt, scanSymbols, tokenize } = require("../src/froglet-symbols");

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

  assert.equal(symbols.visibleValues.get("empty").typeName, "List<Any>");
  assert.equal(symbols.visibleValues.get("values").typeName, "List<Int>");
  assert.equal(symbols.visibleValues.get("scores").typeName, "Map");
  assert.equal(inferReceiverType(source, source.length, symbols), "List<Int>");
  assert.deepEqual(interfaces.getMembers("Map").map((member) => member.name),
    ["clear", "containsKey", "get", "length", "remove", "set"]);
});

test("collection and range loop variables are scoped with the authoritative item types", () => {
  const collection = "List values = [1, 2]; for (item in values) { item";
  const range = "for (index in 10..0 step -2) { index";
  const after = "for (item in []) { item } item";

  assert.equal(scanSymbols(collection, collection.length).visibleValues.get("item").typeName, "Int");
  const rangeItem = scanSymbols(range, range.length).visibleValues.get("index");
  assert.equal(rangeItem.typeName, "Int");
  assert.equal(rangeItem.declaredType, true);
  assert.equal(scanSymbols(after, after.length).visibleValues.has("item"), false);
});

test("typed Lists infer and propagate their element type through indexes, removal, and loops", () => {
  const source = `
List integers = [10, 20];
var decimals = [10, 2.5];
List<Number> numbers = [10, 2.5];
List<Any> dynamic = [10, 20];
var removed = integers.removeAt(-1);
var indexed = integers[-1];
var sliced = integers[::-1];
for (item in integers) { item }
`;
  const symbols = scanSymbols(source, source.length - 2);

  assert.equal(symbols.visibleValues.get("integers").typeName, "List<Int>");
  assert.equal(symbols.visibleValues.get("decimals").typeName, "List<Float>");
  assert.equal(symbols.visibleValues.get("numbers").typeName, "List<Number>");
  assert.equal(symbols.visibleValues.get("dynamic").typeName, "List<Any>");
  assert.equal(symbols.visibleValues.get("removed").typeName, "Int");
  assert.equal(symbols.visibleValues.get("indexed").typeName, "Int");
  assert.equal(symbols.visibleValues.get("sliced").typeName, "List<Int>");
  assert.equal(symbols.visibleValues.get("item").typeName, "Int");
  const sliceEnd = source.indexOf("[::-1]") + "[::-1]".length;
  assert.equal(inferTypeAt(source, sliceEnd, scanSymbols(source, sliceEnd)), "List<Int>");
});

test("generic List construction returns its element contract and validates arity/allocation", () => {
  const source = `
var nullableValues = List<Int?>();
var invalidArguments = List<String>("frog");
List();
on game.update(dt) { var forbidden = List<Int>(); }
nullableValues.
`;
  const symbols = scanSymbols(source, source.length);
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);

  assert.equal(symbols.visibleValues.get("nullableValues").typeName, "List<Int?>");
  assert.equal(inferReceiverType(source, source.length, symbols), "List<Int?>");
  assert.ok(diagnostics.some((entry) => entry.code === "FLET1205"));
  assert.equal(diagnostics.filter((entry) => entry.code === "FLET1225").length, 1);
  assert.ok(diagnostics.some((entry) => entry.code === "FLET5004"));
});

test("typed Map and Optional construction propagate key/value and presence contracts", () => {
  const source = `
Map<String, Int> scores = Map<String, Int>();
Optional<Int> maybe = Optional<Int>(3);
var score = scores["frog"];
var fallback = maybe.orElse(4);
for (key in scores) { key }
scores.set("frog", 8);
`;
  const symbols = scanSymbols(source, source.indexOf("key }") + 3);
  assert.equal(symbols.visibleValues.get("score").typeName, "Int");
  assert.equal(symbols.visibleValues.get("fallback").typeName, "Int");
  assert.equal(symbols.visibleValues.get("key").typeName, "String");
  assert.deepEqual(collectCollectionDiagnostics(source, "/virtual/main.flet", options), []);
  assert.deepEqual(genericTypeMembers("Optional<Int>").map((member) => member.signature), [
    "hasValue: Bool", "value: Int", "orElse(fallback: Int): Int"
  ]);
  assert.equal(genericTypeMembers("Map<String, Int>").find((member) => member.name === "get").returnType, "Int?");
});

test("Map and Optional generic shapes and constructor arity are diagnosed", () => {
  const source = `
Map<String> invalid = {};
Optional<Int?> nullable = Optional<Int?>();
Optional<Int>? nested = Optional<Int>();
Map<String, Int> scores = Map<String, Int>("wrong");
Optional<Int> tooMany = Optional<Int>(1, 2);
List<Int> integers = List<Number>();
`;
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);
  assert.ok(diagnostics.filter((entry) => entry.code === "FLET1225").length >= 2);
  assert.ok(diagnostics.some((entry) => entry.code === "FLET1205"));
  assert.ok(diagnostics.some((entry) => entry.code === "FLET1226"));
});

test("typed List diagnostics cover generic shapes, mutation, slice bounds, zero step, and real-time allocation", () => {
  const source = `
Map<String> unsupported = {};
List<Int> values = [1, 2, 3];
values.add("wrong");
values[0] = "wrong";
var badIndex = values["wrong"];
var negative = values[-1];
var reversed = values[::-1];
var zero = values[::0];
var badBound = values[1.5:];
on game.update(dt) { var forbidden = values[:-1]; }
`;
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);
  const codes = diagnostics.map((entry) => entry.code);

  assert.ok(codes.includes("FLET1225"));
  assert.equal(codes.filter((code) => code === "FLET1226").length, 2);
  assert.equal(codes.filter((code) => code === "FLET1227").length, 2);
  assert.ok(codes.includes("FLET2506"));
  assert.ok(codes.includes("FLET5004"));
  assert.equal(diagnostics.some((entry) => entry.start === source.indexOf("-1") && entry.code === "FLET1227"), false);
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

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1220", "FLET1221"]);
});

test("all exact-width integers are valid List indexes, slice bounds, and range values", () => {
  const source = `
UInt8 index = 1;
Int16 start = -2;
UInt32 end = 3;
Int64 amount = 1;
List<Int> values = [10, 20, 30];
var selected = values[index];
var sliced = values[start:end:amount];
for (i in start..end step amount) {}
Float32 invalid = 1.5;
var bad = values[invalid];
for (i in invalid..end) {}
`;
  const diagnostics = collectCollectionDiagnostics(source, "/virtual/main.flet", options);

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1227", "FLET1220"]);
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
