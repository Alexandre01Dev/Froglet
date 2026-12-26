"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const {
  createAutoImportEdit,
  createModuleIndex,
  findConventionalEntryRoot,
  getImportedSymbols,
  getAutoImportCandidates,
  getAvailableEvents,
  getIncludedSymbols,
  isProjectBlock,
  parseProjectManifest,
  parseFeatureManifest,
  parseModule
} = require("../src/froglet-modules");

test("source extension declarations preserve include aliases, use activations, and annotations", () => {
  const module = parseModule(
    "include core.window as window;\nuse vendor.feature\n@Replicated(7)\nfun start(): Void { }",
    "/virtual/extensions/main.flet",
    "/virtual/extensions"
  );
  assert.deepEqual(module.includes.map((entry) => [entry.moduleName, entry.alias]), [["core.window", "window"]]);
  assert.deepEqual(module.uses.map((entry) => entry.moduleName), ["vendor.feature"]);
  assert.deepEqual(module.annotations.map((entry) => entry.name), ["Replicated"]);
  assert.equal(module.includeAliases.get("window"), "core.window");
});

test("include imports exported source symbols globally and exposes qualified alias calls/events", () => {
  const root = path.resolve("/virtual/include-aliases");
  const mainPath = path.join(root, "main.flet");
  const sourcePath = path.join(root, "game/math.flet");
  const source = "export fun add(left: Int, right: Int): Int { return left + right; }\n" +
    "export event scored(points: Int);\n";
  const mainSource = "include game.math;\ninclude game.math as math;\n" +
    "var direct = add(1, 2);\nvar qualified = math.add(3, 4);\non math.scored(points) { }\n";
  const index = createModuleIndex([
    { path: mainPath, source: mainSource },
    { path: sourcePath, source }
  ], root);
  const imported = getImportedSymbols(index, mainPath);
  assert.equal(imported.get("add").returnType, "Int");
  const aliases = getIncludedSymbols(index, mainPath).aliases;
  assert.ok(aliases.some((entry) => entry.qualifiedName === "math.add"));
  assert.equal(getAvailableEvents(index, mainPath).get("math.scored").parameters[0].typeName, "Int");
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1262"), false);
});

test("import as binds the full module and leaves grouped and single imports alone", () => {
  const root = path.resolve("/virtual/import-alias");
  const mainPath = path.join(root, "main.flet");
  const index = createModuleIndex([
    { path: mainPath, source: "import game.math as calc;\nimport game.math.{add};\nimport game.math.subtract;\n" },
    { path: path.join(root, "game/math.flet"), source: "export fun add() { }\nexport fun subtract() { }\nexport fun twice() { }" }
  ], root);
  const main = index.modules[0];
  assert.equal(main.includeAliases.get("calc"), "game.math");
  assert.equal(main.imports.length, 2);
  assert.ok(getIncludedSymbols(index, mainPath).aliases.some(entry => entry.qualifiedName === "calc.twice"));
  assert.equal(getImportedSymbols(index, mainPath).has("twice"), false);
  assert.deepEqual(index.diagnostics, []);
  const file = parseModule("import calc using interop.c as c;\nimport lib as l without syntax;", mainPath, root);
  assert.deepEqual([...file.includeAliases], [["c", "calc"], ["l", "lib"]]);
});

test("include aliases and direct include names report FLET1308 conflicts", () => {
  const root = path.resolve("/virtual/include-alias-conflicts");
  const mainPath = path.join(root, "main.flet");
  const sourcePath = path.join(root, "game/math.flet");
  const index = createModuleIndex([
    { path: mainPath, source: "fun math() { }\ninclude game.math as math;\ninclude game.math as math;\ninclude game.math;" },
    { path: sourcePath, source: "export fun add() { return 1; }" }
  ], root);
  assert.ok(index.diagnostics.filter((entry) => entry.code === "FLET1308").length >= 2);
});

test("include aliases cannot be shadowed by local or ref declarations", () => {
  const root = path.resolve("/virtual/include-alias-scope");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source:
      "include game.math as math;\nclass Holder { readonly math: String = \"x\"; }\n" +
      "fun run(math: Int): Void { var math = 1; ref var math = value; }" },
    { path: path.join(root, "game/math.flet"), source: "export fun add() { return 1; }" }
  ], root);
  assert.ok(index.diagnostics.filter((entry) => entry.code === "FLET1308").length >= 4);
});

test("aliased native modules keep events qualified", () => {
  const root = path.resolve("/virtual/include-native-alias");
  const mainPath = path.join(root, "main.flet");
  const core = readFileSync(path.resolve(__dirname, "../interfaces/core.fleti"), "utf8");
  const interfaces = require("../src/froglet-interfaces").createInterfaceIndex([{
    path: path.resolve(__dirname, "../interfaces/core.fleti"), source: core
  }]);
  const index = createModuleIndex([
    { path: mainPath, source: "include core as engine;\non game.update(dt) { }\non engine.game.update(dt) { }" }
  ], root, interfaces.allFunctions(), { autoIncludes: [] }, [], interfaces);
  const events = getAvailableEvents(index, mainPath);
  assert.equal(events.has("game.update"), false);
  assert.equal(events.get("engine.game.update").parameters[0].type ??
    events.get("engine.game.update").parameters[0].typeName, "Float");
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1262"));
});

test("physical native types are exposed by direct and aliased includes", () => {
  const root = path.resolve("/virtual/include-native-types");
  const mainPath = path.join(root, "main.flet");
  const interfacePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const interfaceSource = readFileSync(interfacePath, "utf8");
  const interfaces = require("../src/froglet-interfaces").createInterfaceIndex([{
    path: interfacePath, source: interfaceSource, priority: 4
  }]);
  const index = createModuleIndex([{
    path: mainPath,
    source: "include generated.math;\ninclude generated.math as math;\n" +
      "GeneratedCounter direct = GeneratedCounter(1);\n" +
      "math.GeneratedCounter qualified = math.GeneratedCounter(2);\n" +
      "Int score = 1;\naddRef(ref score, 2);"
  }], root, interfaces.allFunctions(), { autoIncludes: [] }, [], interfaces);
  const imported = getImportedSymbols(index, mainPath);
  assert.equal(imported.get("GeneratedCounter").kind, "native-type");
  assert.equal(imported.get("GeneratedCounter").signature,
    "GeneratedCounter(initialValue: Int32): GeneratedCounter");
  assert.equal(imported.get("addRef").parameters[0].reference, true);
  assert.equal(imported.get("addRef").signature, "addRef(ref value: Int32, amount: Int32): Void");
  const aliases = getIncludedSymbols(index, mainPath).aliases;
  assert.equal(aliases.find((entry) => entry.qualifiedName === "math.GeneratedCounter").kind, "native-type");
  assert.ok(index.diagnostics.every((entry) => entry.code !== "FLET1302"));
});

test("physical native includes retain multiple ref parameters and object return contracts", () => {
  const root = path.resolve("/virtual/include-generated-ref-contracts");
  const mainPath = path.join(root, "main.flet");
  const interfacePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const interfaceSource = readFileSync(interfacePath, "utf8");
  const interfaces = require("../src/froglet-interfaces").createInterfaceIndex([{
    path: interfacePath, source: interfaceSource, priority: 4
  }]);
  const index = createModuleIndex([{
    path: mainPath,
    source: "include generated.math;\n" +
      "Int first = 1; Int second = 2;\n" +
      "accumulateRefs(ref first, ref second);\n" +
      "replaceCounter(ref counter);\n" +
      "ManagedCounter counter = echoCounter(ManagedCounter(1));\n" +
      "maybeCounter(counter);"
  }], root, interfaces.allFunctions(), { autoIncludes: [] }, [], interfaces);
  const imported = getImportedSymbols(index, mainPath);
  const accumulateRefs = imported.get("accumulateRefs");
  assert.equal(accumulateRefs.parameters.length, 2);
  assert.equal(accumulateRefs.parameters.every((parameter) => parameter.reference), true);
  assert.equal(accumulateRefs.signature,
    "accumulateRefs(ref first: Int32, ref second: Int32): Void");
  const replaceCounter = imported.get("replaceCounter");
  assert.equal(replaceCounter.signature, "replaceCounter(ref counter: ManagedCounter): Void");
  assert.equal(replaceCounter.parameters[0].reference, true);
  assert.equal(replaceCounter.parameters[0].type, "ManagedCounter");
  assert.equal(imported.get("echoCounter").returnType, "ManagedCounter");
  assert.equal(imported.get("maybeCounter").returnType, "ManagedCounter?");
  assert.equal(imported.get("maybeCounter").parameters[0].type, "ManagedCounter?");
  assert.equal(imported.get("ManagedCounter").kind, "native-type");
  assert.equal(imported.get("ManagedCounter").constructor.signature,
    "ManagedCounter(initialValue: Int32): ManagedCounter");
});

test("event contracts infer handler parameters, enforce availability, and protect native/source emitters", () => {
  const root = path.resolve("/virtual/events");
  const eventFile = path.join(root, "events.flet");
  const mainFile = path.join(root, "main.flet");
  const core = readFileSync(path.resolve(__dirname, "../interfaces/core.fleti"), "utf8");
  const interfaces = require("../src/froglet-interfaces").createInterfaceIndex([{
    path: path.resolve(__dirname, "../interfaces/core.fleti"), source: core
  }]);
  const index = createModuleIndex([
    { path: eventFile, source: "export event scored(points: Int);" },
    { path: mainFile, source: "include core;\nimport events.scored;\non scored(points) { }\non scored(other) { print(other); }\nemit scored(1);\nemit game.update(1);" }
  ], root, interfaces.allFunctions(), { autoIncludes: [] }, [], interfaces);
  assert.equal(getAvailableEvents(index, mainFile).get("scored").parameters[0].typeName, "Int");
  assert.equal(index.modules.find((module) => module.path === mainFile).eventHandlers.length, 2);
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1260"), false);
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1267"));
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1265"));
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1262"), false);
});

test("annotations are resolved only from authorized active feature manifests", () => {
  const root = path.resolve("/virtual/extensions-registry");
  const feature = parseFeatureManifest({
    feature: "vendor.feature",
    authorized: true,
    annotations: [{ name: "Replicated", summary: "metadata" }]
  });
  const index = createModuleIndex([{
    path: path.join(root, "main.flet"),
    source: "use vendor.feature; @Replicated\n@Missing\n"
  }], root, undefined, {
    autoIncludes: [],
    featureAuthorizations: [{ feature: "vendor.feature", permissions: ["declarative"] }]
  }, [feature]);
  const module = index.modules[0];
  assert.equal(module.activeManifests.length, 1);
  assert.deepEqual(module.inactiveAnnotations.map((entry) => entry.name), ["Missing"]);
  assert.ok(index.diagnostics.some((entry) => entry.code === "EXTENSION_ANNOTATION_INACTIVE"));
});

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

test("a project block is told from the line format, whose reader must not see it", () => {
  // The user's report: every line of a valid block came back as FLET1501 from the line reader.
  const block = "// ecs\n/* the manifest */\n# old comment\nproject ecs {\n    version = \"0.1.0\"\n    forbid net, process\n}\n";
  assert.equal(isProjectBlock(block), true);
  assert.equal(isProjectBlock("\uFEFFproject{}"), true);
  assert.equal(isProjectBlock("project"), true);
  assert.equal(isProjectBlock("name ecs\nversion 0.1.0\n"), false);
  assert.equal(isProjectBlock("projects ecs {}"), false);
  assert.equal(isProjectBlock("project_x = 1"), false);
  assert.equal(isProjectBlock("/* unterminated project {"), false);
  assert.equal(isProjectBlock(""), false);
});

test("nearest parent main.flet or project manifest defines the conventional entry root", () => {
  const workspace = path.resolve("/workspace");
  const entryRoot = path.join(workspace, "Examples/Froglet/modules");
  const importedFile = path.join(entryRoot, "game/math.flet");
  const standaloneRoot = path.join(workspace, "Examples/Froglet/core");
  const standaloneFile = path.join(standaloneRoot, "sprite_movement.flet");
  const legacyRoot = path.join(workspace, "Examples/Froglet/legacy");
  const legacyFile = path.join(legacyRoot, "old.flet");
  const knownFiles = new Set([
    path.join(entryRoot, "main.flet"),
    importedFile,
    path.join(standaloneRoot, "project.pad"),
    standaloneFile,
    path.join(legacyRoot, "froglet.fletproj"),
    legacyFile
  ]);
  assert.equal(
    findConventionalEntryRoot(legacyFile, workspace, (candidate) => knownFiles.has(candidate)),
    legacyRoot
  );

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

test("auto-import completion discovers exported enums and records", () => {
  const root = path.resolve("/virtual/froglet-type-auto-import");
  const mainPath = path.join(root, "main.flet");
  const index = createModuleIndex([
    { path: mainPath, source: "var key = GreetingKey.WORLD;" },
    { path: path.join(root, "greeting.flet"), source:
      "export enum GreetingKey { WORLD, FROG }\nexport record UserCard { title: String }\n" +
      "enum PrivateKey { SECRET }" }
  ], root);
  const candidates = getAutoImportCandidates(index, mainPath);
  assert.ok(candidates.some((candidate) => candidate.qualifiedName === "greeting.GreetingKey"));
  assert.ok(candidates.some((candidate) => candidate.qualifiedName === "greeting.UserCard"));
  assert.equal(candidates.some((candidate) => candidate.name === "PrivateKey"), false);
});

test("auto-import does not suggest entry-only exported globals", () => {
  const root = path.resolve("/virtual/froglet-global-auto-import");
  const mainPath = path.join(root, "main.flet");
  const index = createModuleIndex([
    { path: mainPath, source: "var result = player;" },
    { path: path.join(root, "game.flet"), source: "export Player player = Player();" }
  ], root);

  assert.equal(getAutoImportCandidates(index, mainPath).some((candidate) => candidate.name === "player"), false);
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

test("project manifests authorize feature bundles and reject malformed or duplicate declarations", () => {
  const parsed = parseProjectManifest(
    "feature acme.annotations\nfeature acme.assets runtime native\nfeature acme.annotations compiler\nfeature bad-name nope\n",
    "/virtual/froglet.fletproj",
    new Set(["std"])
  );
  assert.deepEqual(parsed.featureAuthorizations, [
    { feature: "acme.annotations", permissions: ["declarative"] },
    { feature: "acme.assets", permissions: ["declarative", "runtime", "native"] }
  ]);
  assert.deepEqual(parsed.diagnostics.map((entry) => entry.code), ["FLET1508", "FLET1507"]);
});

test("use diagnostics distinguish unavailable, unauthorized, permission, and duplicate features", () => {
  const root = path.resolve("/virtual/features");
  const manifests = [
    parseFeatureManifest({ feature: "acme.runtime", permissions: ["runtime"] }),
    parseFeatureManifest({ feature: "acme.first", incompatibleFeatures: ["acme.second"] }),
    parseFeatureManifest({ feature: "acme.second" })
  ];
  const project = {
    autoIncludes: ["std"],
    featureAuthorizations: [
      { feature: "acme.runtime", permissions: ["declarative"] },
      { feature: "acme.first", permissions: ["declarative"] },
      { feature: "acme.second", permissions: ["declarative"] }
    ],
    featureManifests: manifests,
    diagnostics: []
  };
  const index = createModuleIndex([{
    path: path.join(root, "main.flet"),
    source: "use acme.runtime\nuse acme.first\nuse acme.second\nuse acme.missing\nuse acme.second\n"
  }], root, undefined, project);
  const codes = index.diagnostics.filter((entry) => entry.path.endsWith("main.flet")).map((entry) => entry.code);
  assert.ok(codes.includes("FLET1603"));
  assert.ok(codes.includes("FLET1605"));
  assert.ok(codes.includes("FLET1601"));
  assert.ok(codes.includes("FLET1606"));
});

test("project manifests parse one safe startup declaration and reject duplicates or unsafe targets", () => {
  const manifest = parseProjectManifest(
    "include std\nstartup Scripts/Game.flet function main\nstartup Scripts/Other.flet root\n",
    "/virtual/froglet.fletproj",
    new Set(["std"])
  );
  assert.deepEqual(manifest.startup && {
    path: manifest.startup.path,
    targetKind: manifest.startup.targetKind,
    targetName: manifest.startup.targetName
  }, { path: "Scripts/Game.flet", targetKind: "function", targetName: "main" });
  assert.deepEqual(manifest.diagnostics.map((entry) => entry.code), ["FLET1506"]);

  const invalid = parseProjectManifest(
    "startup ../Game.flet root\nstartup /tmp/Game.flet root\nstartup Scripts/Game.txt root\n" +
    "startup Scripts/Game.flet function bad-name\nstartup Scripts/Game.flet event scored\nstartup\n",
    "/virtual/froglet.fletproj",
    new Set()
  );
  assert.equal(invalid.diagnostics.filter((entry) => entry.code === "FLET1505").length, 6);
});

test("startup validation resolves source functions/events and reports missing targets", () => {
  const root = path.resolve("/virtual/startup-validation");
  const gamePath = path.join(root, "Scripts/Game.flet");
  const manifest = parseProjectManifest(
    "startup Scripts/Game.flet function main\n",
    path.join(root, "froglet.fletproj"),
    new Set(),
    { files: [{ path: gamePath, source: "fun main(): Void { }\nevent scored(points: Int);" }] }
  );
  assert.equal(manifest.diagnostics.length, 0);
  const missing = parseProjectManifest(
    "startup Scripts/Game.flet function missing\n",
    path.join(root, "froglet.fletproj"),
    new Set(),
    { files: [{ path: gamePath, source: "fun main(): Void { }" }] }
  );
  assert.deepEqual(missing.diagnostics.map((entry) => entry.code), ["FLET1505"]);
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

test("private imports receive FLET1306", () => {
  const index = fixtureIndex();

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

  assert.equal(imported.get("createSprite").module, "core");
  assert.equal(imported.get("createSprite").returnType, "Sprite");
  assert.equal(imported.get("createSprite").sourcePath, undefined);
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

test("wildcard conflicts emit FLET1308", () => {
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

  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1308"));
});

test("class index exposes fields and method signatures", () => {
  const classFile = fixture("../classes/counter.flet");
  const index = createModuleIndex([classFile], path.dirname(classFile.path));
  const module = index.modules[0];

  assert.equal(module.classes[0].fields.length, 2);
  assert.equal(module.classes[0].methods[0].signature, "add(amount: Int): Int");
});

test("interfaces and abstract classes index inherited contracts and concrete dynamic dispatch", () => {
  const typeFile = fixture("../classes/inheritance.flet");
  const index = createModuleIndex([typeFile], path.dirname(typeFile.path));
  const module = index.modules[0];
  const named = module.classes.find((candidate) => candidate.name === "Named");
  const entity = module.classes.find((candidate) => candidate.name === "Entity");
  const frog = module.classes.find((candidate) => candidate.name === "Frog");

  assert.equal(named.isInterface, true);
  assert.equal(named.methods[0].hasBody, false);
  assert.equal(entity.isAbstract, true);
  assert.equal(frog.baseClass, entity);
  assert.deepEqual(frog.interfaces.map((candidate) => candidate.name), ["Updatable"]);
  assert.equal(index.diagnostics.some((entry) => /^FLET14(?:1[5-9]|2\d)$/u.test(entry.code)), false);
});

test("body detection preserves generic return types before following bodyless members", () => {
  const root = path.resolve("/virtual/froglet-interface-generic-methods");
  const source = `
interface Inventory {
    fun items(): List<Int>
    fun count(): Int
}
abstract class InventoryBase : Inventory {
    abstract fun items(): List<Int>
    abstract fun count(): Int
}
`;
  const index = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root);
  const inventory = index.modules[0].classes.find((candidate) => candidate.name === "Inventory");

  assert.deepEqual(inventory.methods.map((method) => [method.returnType, method.hasBody]), [
    ["List<Int>", false], ["Int", false]
  ]);
  assert.equal(index.diagnostics.some((entry) => ["FLET1416", "FLET1417"].includes(entry.code)), false);
});

test("override modifiers and super calls resolve direct base methods with focused diagnostics", () => {
  const root = path.resolve("/virtual/froglet-override-super");
  const source = `
abstract class Base {
    fun greet(value: String): String { return value; }
    abstract fun missing(): Void
}
class Child extends Base {
    override fun greet(value: String): String { return super.greet(value); }
    override fun missing(): Void { }
    fun invalid(): Void { super.noSuchMethod(); }
}
abstract class AbstractCaller extends Base {
    fun invalidAbstract(): Void { super.missing(); }
}
abstract class AbstractOverride extends Base {
    abstract override fun missing(): Void
}
interface Named { fun name(): String }
class InterfaceChild : Named {
    override fun name(): String { return "child"; }
}
class NoOverride extends Base {
    override fun noMatch(): Void { }
}
override fun root(): Void { }
`;
  const filePath = path.join(root, "main.flet");
  const index = createModuleIndex([{ path: filePath, source }], root);
  const child = index.modules[0].classes.find((candidate) => candidate.name === "Child");
  const abstractOverride = index.modules[0].classes.find((candidate) => candidate.name === "AbstractOverride");
  const codes = index.diagnostics.map((entry) => entry.code);

  assert.equal(child.baseClass.name, "Base");
  assert.equal(abstractOverride.methods[0].isOverride, true);
  for (const code of ["FLET1431", "FLET1432", "FLET1433", "FLET1434"]) {
    assert.ok(codes.includes(code), `Expected ${code}.`);
  }
  assert.ok(codes.includes("FLET1430"));
});

test("class hierarchy diagnostics cover bodies, base kinds, cycles, signatures, and construction", () => {
  const root = path.resolve("/virtual/froglet-hierarchy-diagnostics");
  const source = `
interface IBody { fun body(): Int { return 1; } init() {} }
interface IUnknown : Missing { fun run(value: Int): Int }
class ConcreteAbstract { abstract fun missing(): Int }
class Bodyless { fun missing(): Int }
abstract class AbstractBody { abstract fun bad(): Int { return 1; } }
class Plain { fun run(value: String): Int { return 1; } }
class WrongBase extends IBody : Plain, Missing { }
class MissingImpl : IUnknown { }
class WrongSignature : IUnknown { fun run(value: String): Int { return 1; } }
class CycleA extends CycleB { }
class CycleB extends CycleA { }
var interfaceValue = IBody();
var abstractValue = AbstractBody();
`;
  const codes = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.map((entry) => entry.code);

  for (const code of ["FLET1415", "FLET1416", "FLET1417", "FLET1418", "FLET1419", "FLET1420",
    "FLET1422", "FLET1423", "FLET1424", "FLET1425", "FLET1426", "FLET1427", "FLET1428"]) {
    assert.ok(codes.includes(code), `Expected ${code}.`);
  }
});

test("unknown base classes report FLET1421 and derived constructor arguments satisfy base/interface types", () => {
  const root = path.resolve("/virtual/froglet-hierarchy-assignability");
  const source = `
interface Named { fun name(): String }
abstract class Entity : Named { }
class Frog extends Entity { fun name(): String { return "frog"; } }
class UnknownDerived extends MissingBase { }
class Holder {
    init(named: Named, entity: Entity) { }
}
var valid = Holder(Frog(), Frog());
var invalid = Holder(1, Frog());
`;
  const diagnostics = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root).diagnostics;

  assert.equal(diagnostics.filter((entry) => entry.code === "FLET1421").length, 1);
  assert.equal(diagnostics.filter((entry) => entry.code === "FLET1216").length, 1);
});

test("derived classes cannot access inherited private fields or write inherited readonly fields", () => {
  const root = path.resolve("/virtual/froglet-inherited-field-access");
  const source = `
class Base {
    private var secret: Int = 1;
    readonly label: String = "base";
}
class Derived extends Base {
    fun invalid(): Void { this.secret = 2; this.label = "derived"; }
}
`;
  const modulePath = path.join(root, "main.flet");
  const index = createModuleIndex([{ path: modulePath, source }], root);

  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1411"));
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1412"));
});

test("class index exposes one typed constructor as the class callable", () => {
  const classFile = fixture("../classes/player.flet");
  const index = createModuleIndex([classFile], path.dirname(classFile.path));
  const module = index.modules[0];
  const classDefinition = module.classes[0];

  assert.equal(classDefinition.constructors.length, 1);
  assert.equal(classDefinition.constructor.parameters[0].typeName, "String");
  assert.equal(classDefinition.constructor.parameters[1].typeName, "Any");
  assert.equal(classDefinition.fields[0].isReadonly, true);
  assert.equal(classDefinition.fields[0].isConstant, false);
});

test("semicolon-free fields stop before init declarations", () => {
  const root = path.resolve("/virtual/froglet-field-init-boundary");
  const source = `
class Player {
    readonly name: String = "unknown"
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

  assert.deepEqual(fields.map((field) => field.declarationLayout), [
    "name-first", "type-first", "var-type-first", "const-type-first", "type-first"
  ]);
  assert.equal(fields[0].typeName, "Int");
  assert.equal(fields[3].readOnly, true);
  assert.equal(fields[4].typeName, "UnknownType");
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

test("default construction requires defaultable fields or a parameterless initializing constructor", () => {
  const root = path.resolve("/virtual/froglet-defaultable-classes");
  const source = `
class MissingField { var name: String; }
class Profile { var name: String; init() { this.name = "frog"; } }
class Inventory { List<String> items; init(firstItem: String) {} }
MissingField missing;
Profile profile;
Inventory inventory;
Inventory? optionalInventory;
`;
  const index = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root);

  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1234" && entry.message.includes("MissingField.name")));
  assert.equal(index.diagnostics.some((entry) => entry.message.includes("Profile.name")), false);
  // A generic collection field is defaultable through its base type.
  assert.equal(index.diagnostics.some((entry) => entry.message.includes("Inventory.items")), false);
  // The assertions on collectTypeDiagnostics went away with the home-grown type checker:
  // FLET1234 on a constructor is now produced by the compiler, through froglet-lsp.
});

test("a field whose generic type is not closed is not taken for that collection", () => {
  const root = path.resolve("/virtual/froglet-unclosed-generic-field");
  const source = `
class Inventory { var items: List<Int>; var broken: List<Int; }
`;
  const messages = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root)
    .diagnostics.filter((entry) => entry.code === "FLET1234").map((entry) => entry.message);

  assert.equal(messages.some((message) => message.includes("Inventory.items")), false);
  assert.ok(messages.some((message) => message.includes("Inventory.broken")), messages.join("\n"));
});

test("const is immutable while readonly is writable inside its declaring class", () => {
  const root = path.resolve("/virtual/froglet-field-access");
  const source = `
class Player {
    const id: Int = 1;
    readonly name: String = "unknown";
    private var health: Int = 100;
    init(name: String, other: Player) {
        this.name = name;
        other.name = "changed inside class";
        this.id = 2;
        other.health = 90;
    }
}
var player = Player("Froggy", null);
player.name = "outside";
print(player.health);
`;
  const diagnostics = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root).diagnostics;

  assert.equal(diagnostics.filter((entry) => entry.code === "FLET1404").length, 1);
  assert.equal(diagnostics.filter((entry) => entry.code === "FLET1412").length, 1);
  assert.equal(diagnostics.filter((entry) => entry.code === "FLET1411").length, 1);
});

test("class field modifiers drive validation", () => {
  const root = path.resolve("/virtual/froglet-field-modifiers");
  const source = `
class Vault {
    readonly const invalid: Int = 0;
    readonly label: String = "vault";
    private var secret: Int = 42;
    fun reveal(): Int { return this.secret; }
}
Vault vault = Vault();
`;
  const modulePath = path.join(root, "main.flet");
  const index = createModuleIndex([{ path: modulePath, source }], root);

  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1413"));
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

  assert.ok(invalidCodes.includes("FLET1409"));
  assert.ok(invalidCodes.includes("FLET1410"));
  assert.equal(validCodes.includes("FLET1409"), false);
  assert.equal(validCodes.includes("FLET1410"), false);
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

test("classes in imported source modules are source-visible when exported", () => {
  const root = path.resolve("/virtual/froglet-imported-class");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import game.model.Model;" },
    {
      path: path.join(root, "game/model.flet"),
      source: "export class Model { var id: Int = 0; } export fun make(): Int { return 1; }"
    }
  ], root);

  assert.equal(index.diagnostics.some((entry) => entry.path.endsWith("game/model.flet") &&
    ["FLET1305", "FLET1307"].includes(entry.code)), false);
  assert.equal(getImportedSymbols(index, path.join(root, "main.flet")).get("Model")?.kind, "class");
});

test("entry exported classes and typed globals are accepted (no FLET1305)", () => {
  const root = path.resolve("/virtual/froglet-csharp-exports");
  const modulePath = path.join(root, "main.flet");
  const source = `
export class Player {
    readonly name: String = "unknown";
    private var secret: Int = 7;
    var health: Int = 100;
    fun damage(amount: Int): Int { return this.health - amount; }
}
export Player player = Player();
export const gameTitle: String = "Froglet";
`;
  const index = createModuleIndex([{ path: modulePath, source }], root);

  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1305"), false);
});

test("imported modules allow exported classes but still reject exported globals", () => {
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
  const moduleDiagnostics = index.diagnostics.filter((entry) => entry.path.endsWith(path.join("game", "player.flet")));

  assert.equal(moduleDiagnostics.filter((entry) => entry.code === "FLET1305").length, 1);
  assert.equal(moduleDiagnostics.some((entry) => entry.code === "FLET1307"), false);
});

test("source type imports support direct, grouped, wildcard, and aliased include forms", () => {
  const root = path.resolve("/virtual/froglet-source-type-imports");
  const mainPath = path.join(root, "main.flet");
  const index = createModuleIndex([
    { path: mainPath, source: `
import models.Player;
import models.{Named};
import models.*;
include models as models;
models.Player player = models.Player();
` },
    { path: path.join(root, "models.flet"), source: `
export interface Named { fun name(): String }
export class Player : Named { fun name(): String { return "frog"; } }
` }
  ], root);
  const imported = getImportedSymbols(index, mainPath);
  assert.equal(imported.get("Player")?.kind, "class");
  assert.equal(imported.get("Named")?.kind, "interface");
  assert.ok(index.diagnostics.every((entry) => entry.code !== "FLET1305"));
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1308" || entry.code === "FLET1310") === false);
});

test("distinct source types with the same declared name report FLET1310, including aliases", () => {
  const root = path.resolve("/virtual/froglet-source-type-collision");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "include one as first;\ninclude two as second;\n" },
    { path: path.join(root, "one.flet"), source: "export class Player { }" },
    { path: path.join(root, "two.flet"), source: "export struct Player { }" }
  ], root);
  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1310"));
});

test("qualified imported source types participate in inheritance hierarchies", () => {
  const root = path.resolve("/virtual/froglet-source-type-hierarchy");
  const index = createModuleIndex([
    { path: path.join(root, "main.flet"), source: "import models.Base;\nclass Derived extends models.Base {}" },
    { path: path.join(root, "models.flet"), source: "export class Base { var id: Int = 0; fun ping(): Int { return 1; } }" }
  ], root);
  const derived = index.modulesByName.get("main").classes.find((entry) => entry.name === "Derived");
  assert.equal(derived.baseClass?.name, "Base");
  assert.deepEqual(derived.resolvedFields.map((field) => field.name), ["id"]);
  assert.ok(derived.resolvedMethods.some((method) => method.name === "ping"));
  assert.equal(index.diagnostics.some((entry) => entry.code === "FLET1421"), false);
});

test("calling a static member through an instance or an instance member through the type reports FLET1438", () => {
  const root = path.resolve("/virtual/froglet-struct-static");
  const modulePath = path.join(root, "main.flet");
  const source = `
struct Counter : Named {
  static var value: Int = 0;
  var amount: Int = 1;
  static fun next(): Int { return Counter.value; }
  fun copy(): Counter { return this; }
}
Counter current = Counter();
Counter.next();
Counter.copy();
current.copy();
current.next();
`;
  const index = createModuleIndex([{ path: modulePath, source }], root);

  assert.ok(index.diagnostics.some((entry) => entry.code === "FLET1438"));
});

test("struct inheritance restrictions and static modifier restrictions are diagnosed", () => {
  const root = path.resolve("/virtual/froglet-struct-static-errors");
  const source = `
abstract struct Bad extends Base { }
class Base { }
class Counter {
  abstract static fun invalid(): Int;
  override static fun alsoInvalid(): Int { return 1; }
}
`;
  const index = createModuleIndex([{ path: path.join(root, "main.flet"), source }], root);
  const codes = index.diagnostics.map((entry) => entry.code);
  assert.ok(codes.includes("FLET1436"));
  assert.ok(codes.includes("FLET1437"));
});
