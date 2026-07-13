"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const {
  createAutoImportEdit,
  createModuleIndex,
  findConventionalEntryRoot,
  findReferences,
  getImportCompletions,
  getImportedSymbols,
  getClassContext,
  getClassMembers,
  getClassSymbols,
  getExportedGlobals,
  getAutoImportCandidates,
  renameSymbol,
  parseProjectManifest,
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

test("nearest parent main.flet or project manifest defines the conventional entry root", () => {
  const workspace = path.resolve("/workspace");
  const entryRoot = path.join(workspace, "Examples/Froglet/modules");
  const importedFile = path.join(entryRoot, "game/math.flet");
  const standaloneRoot = path.join(workspace, "Examples/Froglet/core");
  const standaloneFile = path.join(standaloneRoot, "sprite_movement.flet");
  const knownFiles = new Set([
    path.join(entryRoot, "main.flet"),
    importedFile,
    path.join(standaloneRoot, "froglet.fletproj"),
    standaloneFile
  ]);

  assert.equal(
    findConventionalEntryRoot(importedFile, workspace, (candidate) => knownFiles.has(candidate)),
    entryRoot
  );
  assert.equal(
    findConventionalEntryRoot(standaloneFile, workspace, (candidate) => knownFiles.has(candidate)),
    standaloneRoot
  );
  assert.equal(
    findConventionalEntryRoot(path.join(workspace, "loose/script.flet"), workspace, () => false),
    workspace
  );
});

test("imported symbol completion includes source signatures and native metadata", () => {
  const index = fixtureIndex();
  const imported = getImportedSymbols(index, path.join(fixtureRoot, "main.flet"));

  assert.equal(imported.get("isOdd").signature, "isOdd(value: Int): Bool");
  assert.equal(imported.get("isOdd").returnType, "Bool");
  assert.equal(imported.get("createSprite").returnType, "Sprite");
  assert.equal(imported.has("hidden"), false);
});

test("auto-import completion discovers native and exported source functions but keeps std global", () => {
  const index = fixtureIndex();
  const mainPath = path.join(fixtureRoot, "main.flet");
  const emptyPath = path.join(fixtureRoot, "empty.flet");
  const emptyIndex = createModuleIndex([
    ...index.modules.map((module) => ({ path: module.path, source: module.source })),
    { path: emptyPath, source: "pri" }
  ], fixtureRoot);
  const candidates = getAutoImportCandidates(emptyIndex, emptyPath);

  assert.ok(candidates.some((candidate) => candidate.qualifiedName === "core.createSprite"));
  assert.ok(candidates.some((candidate) => candidate.qualifiedName === "game.math.isOdd"));
  assert.equal(candidates.some((candidate) => candidate.qualifiedName === "std.print"), false);
  assert.equal(getAutoImportCandidates(index, mainPath).some((candidate) =>
    candidate.qualifiedName === "core.createSprite" || candidate.qualifiedName === "game.math.isOdd"), false);
});

test("auto-import edits insert exact imports once and preserve global std calls", () => {
  const root = path.resolve("/virtual/froglet-auto-import");
  const mainPath = path.join(root, "main.flet");
  const source = "import game.math.isOdd;\n\ncreateSpr";
  const index = createModuleIndex([{ path: mainPath, source }], root);

  assert.deepEqual(createAutoImportEdit(index, mainPath, "core.createSprite"), {
    offset: source.indexOf("\n") + 1,
    text: "import core.createSprite;\n"
  });
  assert.equal(createAutoImportEdit(index, mainPath, "game.math.isOdd"), undefined);
  assert.equal(createAutoImportEdit(index, mainPath, "std.print"), undefined);
});

test("project manifests replace default std and report duplicate or unknown includes", () => {
  const manifest = parseProjectManifest(
    "# project modules\ninclude core;\ninclude core\ninclude missing\n",
    "/virtual/froglet.fletproj",
    new Set(["std", "core"])
  );

  assert.deepEqual(manifest.autoIncludes, ["core", "missing"]);
  assert.deepEqual(manifest.diagnostics.map((entry) => entry.code), ["FLET1502", "FLET1504"]);
});

test("auto-includes obey per-file exclude while explicit imports win", () => {
  const root = path.resolve("/virtual/froglet-project-includes");
  const excludedPath = path.join(root, "excluded.flet");
  const explicitPath = path.join(root, "explicit.flet");
  const manifest = { autoIncludes: ["std", "core"], diagnostics: [] };
  const index = createModuleIndex([
    { path: excludedPath, source: "exclude core;\ncreateSpr" },
    { path: explicitPath, source: "exclude core;\nimport core.createSprite;\ncreateSprite()" }
  ], root, undefined, manifest);

  const excluded = getImportedSymbols(index, excludedPath);
  const explicit = getImportedSymbols(index, explicitPath);
  assert.equal(excluded.has("print"), true);
  assert.equal(excluded.has("createSprite"), false);
  assert.equal(explicit.has("createSprite"), true);
  assert.ok(getAutoImportCandidates(index, excludedPath).some((candidate) =>
    candidate.qualifiedName === "core.createSprite"));
});

test("local functions shadow automatic native names", () => {
  const manifest = parseProjectManifest("include std\n", "/workspace/froglet.fletproj", new Set(["std"]));
  const source = "fun print(value: Any) { return; }\nprint(1);\n";
  const index = createModuleIndex(
    [{ path: "/workspace/main.flet", source }],
    "/workspace",
    undefined,
    manifest
  );

  assert.equal(getImportedSymbols(index, "/workspace/main.flet").has("print"), false);
});

test("known but unavailable native calls receive FLET1204 and an import candidate", () => {
  const root = path.resolve("/virtual/froglet-missing-import");
  const mainPath = path.join(root, "main.flet");
  const index = createModuleIndex(
    [{ path: mainPath, source: "createSprite(0, 0);\nprint(\"ok\");" }],
    root,
    undefined,
    { autoIncludes: ["std"], diagnostics: [] }
  );

  const diagnostic = index.diagnostics.find((entry) => entry.code === "FLET1204");
  assert.equal(diagnostic?.message, "Undefined function 'createSprite'.");
  assert.deepEqual(diagnostic?.suggestedImports, ["core.createSprite"]);
  assert.equal(index.diagnostics.some((entry) => entry.message.includes("'print'")), false);
});

test("class method declarations and member calls are not treated as undefined global functions", () => {
  const source = `
    class Counter {
      fun add(amount: Int): Int { return amount; }
    }
    Counter counter = Counter();
    counter.add(2);
  `;
  const index = createModuleIndex([{ path: "/workspace/main.flet", source }], "/workspace");

  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1204"), false);
});

test("ambiguous automatic function names report FLET1308 unless an explicit import wins", () => {
  const nativeSymbols = [
    { module: "first", name: "shared", signature: "shared(): Void" },
    { module: "second", name: "shared", signature: "shared(): Void" }
  ];
  const manifest = { autoIncludes: ["first", "second"], diagnostics: [] };
  const ambiguous = createModuleIndex(
    [{ path: "/workspace/main.flet", source: "shared();" }],
    "/workspace",
    nativeSymbols,
    manifest
  );
  const explicit = createModuleIndex(
    [{ path: "/workspace/main.flet", source: "import first.shared;\nshared();" }],
    "/workspace",
    nativeSymbols,
    manifest
  );

  assert.ok(ambiguous.diagnostics.some((entry) => entry.code === "FLET1308"));
  assert.equal(explicit.diagnostics.some((entry) => entry.code === "FLET1308"), false);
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
  assert.equal(imported.get("createSprite").parameters[0].description, "Initial X coordinate.");
  assert.equal(imported.get("createSprite").signature,
    "createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite");
  assert.equal(imported.has("hidden"), false);
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1306"), false);
});

test("native grouped import completion retains structured descriptors", () => {
  const index = fixtureIndex();
  const createSprite = getImportCompletions(index, "core.{create")
    .find((candidate) => candidate.name === "createSprite");

  assert.equal(createSprite.returnType, "Sprite");
  assert.equal(createSprite.parameters.length, 4);
  assert.equal(createSprite.parameters[2].optional, true);
  assert.match(createSprite.documentation, /returns its engine object/u);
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

test("class index exposes one typed constructor as the class callable", () => {
  const classFile = fixture("../classes/player.flet");
  const index = createModuleIndex([classFile], path.dirname(classFile.path));
  const module = index.modules[0];
  const classDefinition = module.classes[0];
  const classSymbol = getClassSymbols(index, classFile.path).get("Player");
  const constructorOffset = classFile.source.indexOf("this.name =") + 2;
  const context = getClassContext(index, classFile.path, constructorOffset);

  assert.equal(classDefinition.constructors.length, 1);
  assert.equal(classDefinition.constructor.parameters[0].typeName, "String");
  assert.equal(classDefinition.constructor.parameters[1].typeName, "Any");
  assert.equal(classSymbol.signature, "Player(name: String, x: Any): Player");
  assert.equal(classSymbol.parameters.length, 2);
  assert.equal(context.insideConstructor, true);
  assert.equal(context.insideCallable, true);
});

test("semicolon-free fields stop before init declarations", () => {
  const root = path.resolve("/virtual/froglet-field-init-boundary");
  const source = `
class Player {
    const name: String = "unknown"
    init(name: String) { this.name = name; }
}
var player = Player("Froggy");
`;
  const index = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root);
  const classDefinition = index.modules[0].classes[0];

  assert.equal(classDefinition.fields.length, 1);
  assert.equal(classDefinition.fields[0].name, "name");
  assert.equal(classDefinition.constructor.signature, "Player(name: String): Player");
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1405"), false);
});

test("class fields preserve name-first and every type-first declaration layout", () => {
  const root = path.resolve("/virtual/froglet-type-first-fields");
  const source = `
class Counter {
    var inferred = 1
    Int value = 0
    var Int step = 1
    const Int minimum = 0
    UnknownType extension = null
}
Counter counter = Counter();
var result = counter.value;
`;
  const modulePath = path.join(root, "main.flet");
  const index = createModuleIndex([{ path: modulePath, source }], root);
  const fields = index.modules[0].classes[0].fields;
  const fieldTarget = resolveSymbolAt(index, modulePath, source.lastIndexOf("counter.value") + 9);

  assert.deepEqual(fields.map((field) => field.declarationLayout), [
    "name-first", "type-first", "var-type-first", "const-type-first", "type-first"
  ]);
  assert.equal(fields[0].typeName, "Int");
  assert.equal(fields[3].readOnly, true);
  assert.equal(fields[4].typeName, "UnknownType");
  assert.equal(fieldTarget.kind, "field");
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

test("class diagnostics cover duplicate members, constants, defaults, constructor calls, and missing members", () => {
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

  for (const code of ["FLET1205", "FLET1402", "FLET1403", "FLET1404", "FLET1405"]) {
    assert.ok(codes.includes(code), `Expected ${code}.`);
  }
});

test("constructor diagnostics cover arity, types, placement, duplicates, returns, and const rules", () => {
  const root = path.resolve("/virtual/froglet-constructor-diagnostics");
  const source = `
init() {}
class Player {
    const name: String = "unknown";
    init(name: String) { this.name = name; }
    init(other) { return 42; }
    fun reset() { this.name = "reset"; }
}
var missing = Player();
var wrong = Player(42);
`;
  const codes = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.map((entry) => entry.code);

  for (const code of ["FLET1205", "FLET1216", "FLET1402", "FLET1404", "FLET1407", "FLET1408"]) {
    assert.ok(codes.includes(code), `Expected ${code}.`);
  }
});

test("constructor const initialization is allowed only through this", () => {
  const root = path.resolve("/virtual/froglet-constructor-const");
  const source = `
class Player {
    const name: String = "unknown";
    init(name: String, other: Player) {
        this.name = name;
        other.name = "changed";
    }
}
var player = Player("Froggy", null);
`;
  const diagnostics = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.filter((entry) => entry.code === "FLET1404");

  assert.equal(diagnostics.length, 1);
  assert.match(diagnostics[0].message, /constant field 'name'/u);
});

test("class value hooks require exact signatures and a paired equals/hashCode contract", () => {
  const root = path.resolve("/virtual/froglet-value-hooks");
  const invalid = `
class Broken {
    fun toString(): Int { return 1; }
    fun equals(ref other: Broken): Bool { return true; }
}
`;
  const valid = `
class PlayerKey {
    fun toString(): String { return "key"; }
    fun equals(other: PlayerKey): Bool { return true; }
    fun hashCode(): Int { return 0; }
}
`;
  const invalidCodes = createModuleIndex([
    { path: path.join(root, "main.flet"), source: invalid }
  ], root).diagnostics.map((entry) => entry.code);
  const validIndex = createModuleIndex([
    { path: path.join(root, "valid/main.flet"), source: valid }
  ], path.join(root, "valid"));
  const validCodes = validIndex.diagnostics.map((entry) => entry.code);
  const equalsMember = getClassMembers(validIndex, path.join(root, "valid/main.flet"), "PlayerKey")
    .find((member) => member.name === "equals");

  assert.ok(invalidCodes.includes("FLET1409"));
  assert.ok(invalidCodes.includes("FLET1410"));
  assert.equal(validCodes.includes("FLET1409"), false);
  assert.equal(validCodes.includes("FLET1410"), false);
  assert.match(equalsMember.documentation, /List searches.*Map key equality/u);
});

test("compound assignment to a const class field remains invalid", () => {
  const root = path.resolve("/virtual/froglet-const-compound-field");
  const source = `
class Config { const value: Int = 0; }
Config config = Config();
config.value += 1;
`;
  const diagnostics = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.filter((entry) => entry.code === "FLET1404");

  assert.equal(diagnostics.length, 1);
});

test("constant-field assignments are diagnosed in module, function, and event executable code", () => {
  const root = path.resolve("/virtual/froglet-const-executable-code");
  const source = `
class Config { const value: Int = 0; }
Config config = Config();
config.value = 1;
fun mutate(target: Config) { target.value = 2; }
on game.start() {
    var local: Config = config;
    local.value = 3;
}
`;
  const diagnostics = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.filter((entry) => entry.code === "FLET1404");

  assert.equal(diagnostics.length, 3);
  assert.ok(diagnostics.every((entry) => entry.message.includes("constant field 'value'")));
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

test("entry exported classes and typed globals expose C# binding names", () => {
  const root = path.resolve("/virtual/froglet-csharp-exports");
  const modulePath = path.join(root, "main.flet");
  const source = `
export class Player {
    var health: Int = 100;
    fun damage(amount: Int): Int { return this.health - amount; }
}
export Player player = Player();
export const gameTitle: String = "Froglet";
`;
  const index = createModuleIndex([{ path: modulePath, source }], root);
  const playerClass = getClassSymbols(index, modulePath).get("Player");
  const globals = getExportedGlobals(index, modulePath);

  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1305"), false);
  assert.equal(playerClass.exported, true);
  assert.equal(playerClass.generatedName, "PlayerFlet");
  assert.equal(playerClass.generatedMethodsRealTimeCertified, false);
  assert.deepEqual(globals.map((global) => [global.name, global.typeName, global.generatedName]), [
    ["player", "Player", "GetPlayer"],
    ["gameTitle", "String", "GetGameTitle"]
  ]);
  assert.equal(resolveSymbolAt(index, modulePath, source.indexOf("Player {") + 1).generatedName, "PlayerFlet");
  assert.equal(resolveSymbolAt(index, modulePath, source.indexOf("player =") + 1).generatedName, "GetPlayer");
});

test("imported modules reject exported classes and globals but retain exported functions", () => {
  const root = path.resolve("/virtual/froglet-imported-csharp-exports");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import game.player.make;" },
    {
      path: path.join(root, "game/player.flet"),
      source: `
export class Player { var health: Int = 100; }
export Player player = Player();
export fun make(): Int { return 1; }
`
    }
  ], root);
  const moduleDiagnostics = index.diagnostics.filter((entry) => entry.path.endsWith("game/player.flet"));

  assert.equal(moduleDiagnostics.filter((entry) => entry.code === "FLET1305").length, 2);
  assert.equal(moduleDiagnostics.some((entry) => entry.code === "FLET1307"), false);
});
