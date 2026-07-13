"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const {
  createModuleIndex,
  findReferences,
  getImportCompletions,
  getImportedSymbols,
  getClassContext,
  getClassMembers,
  getClassSymbols,
  renameSymbol,
  resolveSymbolAt
} = require("../src/froglet-modules");

const fixtureRoot = path.resolve(__dirname, "fixtures/modules");

function fixture(relativePath) {
  const filePath = path.join(fixtureRoot, relativePath);
  return { path: filePath, source: readFileSync(filePath, "utf8") };
}

function fixtureIndex() {
  return createModuleIndex([
    fixture("main.flet"),
    fixture("game/math.flet"),
    fixture("game/private.flet"),
    fixture("private-import.flet")
  ], fixtureRoot);
}

test("index exposes exported source functions and exact native import paths", () => {
  const index = fixtureIndex();
  const root = getImportCompletions(index, "").map((item) => item.label);
  const game = getImportCompletions(index, "game.").map((item) => item.label);
  const math = getImportCompletions(index, "game.math.");
  const core = getImportCompletions(index, "core.").map((item) => item.label);

  assert.ok(root.includes("game"));
  assert.ok(root.includes("core"));
  assert.deepEqual(game, ["math"]);
  assert.deepEqual(math.map((item) => item.label), ["isOdd", "*", "{…}"]);
  assert.equal(math[0].signature, "isOdd(value: Int): Bool");
  assert.ok(core.includes("createSprite"));
  assert.equal(core.includes("hidden"), false);
});

test("imported symbol completion includes source signatures and native metadata", () => {
  const index = fixtureIndex();
  const imported = getImportedSymbols(index, path.join(fixtureRoot, "main.flet"));

  assert.equal(imported.get("isOdd").signature, "isOdd(value: Int): Bool");
  assert.equal(imported.get("isOdd").returnType, "Bool");
  assert.equal(imported.get("createSprite").returnType, "Sprite");
  assert.equal(imported.has("hidden"), false);
});

test("definition and references resolve exported functions across files", () => {
  const index = fixtureIndex();
  const main = index.modulesByName.get("main");
  const callOffset = main.source.indexOf("isOdd(9)") + 2;
  const target = resolveSymbolAt(index, main.path, callOffset);
  const references = findReferences(index, target, true);

  assert.equal(target.path, path.join(fixtureRoot, "game/math.flet"));
  assert.equal(target.name, "isOdd");
  assert.equal(target.exported, true);
  assert.equal(references.filter((entry) => entry.path === main.path).length, 2);
  assert.ok(references.some((entry) => entry.path.endsWith("game/math.flet")));
});

test("rename updates the export, imports, calls, and recursion without touching private helpers", () => {
  const index = fixtureIndex();
  const math = index.modulesByName.get("game.math");
  const definition = math.functions.find((fn) => fn.name === "isOdd");
  const target = resolveSymbolAt(index, math.path, definition.nameStart + 1);
  const edits = renameSymbol(index, target, "isUneven");

  assert.ok(edits.length >= 4);
  assert.ok(edits.every((edit) => edit.newText === "isUneven"));
  assert.ok(edits.some((edit) => edit.path.endsWith("main.flet")));
  assert.equal(edits.some((edit) => math.source.slice(edit.start, edit.end) === "isEven"), false);
  assert.throws(() => renameSymbol(index, target, "isEven"), /already declared/u);
  assert.throws(() => renameSymbol(index, target, "import"), /not a valid/u);
});

test("private functions stay local and private imports receive FLET1306", () => {
  const index = fixtureIndex();
  const privateModule = index.modulesByName.get("game.private");
  const hidden = privateModule.functions[0];
  const target = resolveSymbolAt(index, privateModule.path, hidden.nameStart + 1);
  const references = findReferences(index, target, true);

  assert.equal(target.exported, false);
  assert.ok(references.every((entry) => entry.path === privateModule.path));
  assert.ok(index.diagnostics.some((entry) =>
    entry.code === "FLET1306" && entry.path.endsWith("private-import.flet")
  ));
});

test("safe module diagnostics cover conflicts, invalid exports, imported code, and cycles", () => {
  const root = path.resolve("/virtual/froglet");
  const files = [
    { path: path.join(root, "main.flet"), source: "import game.a.run; import game.b.run;" },
    { path: path.join(root, "game/a.flet"), source: "import game.b.run; export fun run() { return 1; }" },
    { path: path.join(root, "game/b.flet"), source: "import game.a.run; var state = 1; export const nope = 2; export fun run() { return 2; }" }
  ];
  const codes = createModuleIndex(files, root).diagnostics.map((entry) => entry.code);

  assert.ok(codes.includes("FLET1303"));
  assert.ok(codes.includes("FLET1305"));
  assert.ok(codes.includes("FLET1307"));
  assert.ok(codes.includes("FLET1308"));
});

test("missing two-segment source imports receive FLET1302", () => {
  const root = path.resolve("/virtual/froglet-missing");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import missing.run;" }
  ], root);

  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1302"));
});

test("transitive imports stay anchored to the entry directory", () => {
  const root = path.resolve("/virtual/froglet-transitive");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import package.worker.run;" },
    {
      path: path.join(root, "package/worker.flet"),
      source: "import shared.helper.help; export fun run() { return help(); }"
    },
    { path: path.join(root, "shared/helper.flet"), source: "export fun help() { return 1; }" }
  ], root);
  const worker = index.modulesByName.get("package.worker");
  const imported = getImportedSymbols(index, worker.path);

  assert.equal(imported.get("help").sourcePath, path.join(root, "shared/helper.flet"));
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1302"), false);
});

test("exact native import paths take precedence over matching source exports", () => {
  const root = path.resolve("/virtual/froglet-native-precedence");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import core.createSprite;" },
    { path: path.join(root, "core.flet"), source: "export fun createSprite(): Int { return 1; }" }
  ], root);
  const imported = getImportedSymbols(index, path.join(root, "main.flet"));
  const completion = getImportCompletions(index, "core.")
    .find((item) => item.label === "createSprite");

  assert.equal(imported.get("createSprite").module, "core");
  assert.equal(imported.get("createSprite").returnType, "Sprite");
  assert.equal(imported.get("createSprite").sourcePath, undefined);
  assert.equal(completion.kind, "native");
});

test("grouped and wildcard imports expand exported source and native symbols", () => {
  const root = path.resolve("/virtual/froglet-groups");
  const index = createModuleIndex([
    {
      path: path.join(root, "main.flet"),
      source: "import game.math.{add, subtract}; import core.*;"
    },
    {
      path: path.join(root, "game/math.flet"),
      source: "export fun add() { return 1; } export fun subtract() { return 1; } fun hidden() { return 0; }"
    }
  ], root);
  const imported = getImportedSymbols(index, path.join(root, "main.flet"));

  assert.ok(imported.has("add"));
  assert.ok(imported.has("subtract"));
  assert.ok(imported.has("createSprite"));
  assert.equal(imported.has("hidden"), false);
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1306"), false);
});

test("grouped and wildcard source imports support navigation, references, and rename", () => {
  const root = path.resolve("/virtual/froglet-group-navigation");
  const groupPath = path.join(root, "group.flet");
  const wildcardPath = path.join(root, "wildcard.flet");
  const sourcePath = path.join(root, "game/math.flet");
  const index = createModuleIndex([
    { path: groupPath, source: "import game.math.{add}; var grouped = add();" },
    { path: wildcardPath, source: "import game.math.*; var wildcard = add();" },
    { path: sourcePath, source: "export fun add(): Int { return 1; }" }
  ], root);
  const grouped = index.modulesByPath.get(groupPath);
  const target = resolveSymbolAt(index, groupPath, grouped.source.lastIndexOf("add()") + 1);
  const references = findReferences(index, target, true);
  const edits = renameSymbol(index, target, "sum");

  assert.equal(target.path, sourcePath);
  assert.ok(references.some((entry) => entry.path === groupPath));
  assert.ok(references.some((entry) => entry.path === wildcardPath));
  assert.ok(edits.some((entry) => entry.path === groupPath &&
    grouped.source.slice(entry.start, entry.end) === "add"));
  assert.ok(edits.some((entry) => entry.path === wildcardPath));
});

test("group completion excludes selected symbols and wildcard conflicts emit FLET1308", () => {
  const root = path.resolve("/virtual/froglet-group-completion");
  const index = createModuleIndex([
    {
      path: path.join(root, "main.flet"),
      source: "import game.first.*; import game.second.*;"
    },
    { path: path.join(root, "game/first.flet"), source: "export fun run() { return 1; }" },
    {
      path: path.join(root, "game/second.flet"),
      source: "export fun run() { return 2; } export fun reset() { return 0; }"
    }
  ], root);
  const completion = getImportCompletions(index, "game.second.{run, re");

  assert.deepEqual(completion.map((item) => item.label), ["reset"]);
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1308"));
});

test("class index exposes constructors, fields, methods, and method context", () => {
  const classFile = fixture("../classes/counter.flet");
  const index = createModuleIndex([classFile], path.dirname(classFile.path));
  const module = index.modules[0];
  const classes = getClassSymbols(index, classFile.path);
  const members = getClassMembers(index, classFile.path, "Counter");
  const methodOffset = classFile.source.indexOf("this.value =") + 2;
  const context = getClassContext(index, classFile.path, methodOffset);

  assert.equal(module.classes[0].fields.length, 2);
  assert.equal(module.classes[0].methods[0].signature, "add(amount: Int): Int");
  assert.equal(classes.get("Counter").returnType, "Counter");
  assert.equal(classes.get("Counter").realTimeSafe, false);
  assert.equal(members.find((member) => member.name === "minimum").readOnly, true);
  assert.equal(members.find((member) => member.name === "add").realTimeSafe, null);
  assert.equal(context.classDefinition.name, "Counter");
  assert.equal(context.method.name, "add");
});

test("class, field, and method definitions, references, and rename stay type-aware", () => {
  const classFile = fixture("../classes/counter.flet");
  const index = createModuleIndex([classFile], path.dirname(classFile.path));
  const module = index.modules[0];
  const classCall = classFile.source.lastIndexOf("Counter()") + 2;
  const fieldUse = classFile.source.lastIndexOf("counter.value") + "counter.".length + 2;
  const methodUse = classFile.source.lastIndexOf("counter.add") + "counter.".length + 1;
  const classTarget = resolveSymbolAt(index, module.path, classCall);
  const fieldTarget = resolveSymbolAt(index, module.path, fieldUse);
  const methodTarget = resolveSymbolAt(index, module.path, methodUse);

  assert.equal(classTarget.kind, "class");
  assert.equal(fieldTarget.kind, "field");
  assert.equal(methodTarget.kind, "method");
  assert.ok(findReferences(index, classTarget, true).length >= 3);
  assert.ok(findReferences(index, fieldTarget, true).length >= 4);
  assert.ok(findReferences(index, methodTarget, true).length >= 2);
  assert.ok(renameSymbol(index, classTarget, "Accumulator").length >= 3);
  assert.ok(renameSymbol(index, fieldTarget, "total").length >= 4);
  assert.throws(() => renameSymbol(index, fieldTarget, "add"), /already declared/u);
});

test("class diagnostics cover duplicate members, constants, defaults, constructors, and missing members", () => {
  const root = path.resolve("/virtual/froglet-class-diagnostics");
  const source = `
class Invalid {
    const fixed: Int = 0;
    var fixed: Int = 1 + 2;
    fun run(): Void { this.fixed = 3; this.missing(); }
}
var invalid = Invalid(1);
`;
  const codes = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.map((entry) => entry.code);

  for (const code of ["FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1406"]) {
    assert.ok(codes.includes(code), `Expected ${code}.`);
  }
});

test("classes in imported source modules remain entry-only", () => {
  const root = path.resolve("/virtual/froglet-imported-class");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import game.model.make;" },
    {
      path: path.join(root, "game/model.flet"),
      source: "class Model { var id: Int = 0; } export fun make(): Int { return 1; }"
    }
  ], root);

  assert.ok(index.diagnostics.some((entry) =>
    entry.code === "FLET1307" && entry.path.endsWith("game/model.flet")
  ));
});
