"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const extensionRoot = path.resolve(__dirname, "..");

test("generated grammar covers every implemented keyword", () => {
  const metadata = JSON.parse(readFileSync(path.resolve(extensionRoot, "../Language/froglet-language.json"), "utf8"));
  const grammarText = readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8");

  for (const keyword of Object.values(metadata.keywords).flat()) {
    assert.match(grammarText, new RegExp(`\\b${keyword}\\b`, "u"));
  }
  for (const futureKeyword of metadata.futureKeywords) {
    assert.equal(grammarText.includes(`(?:${futureKeyword})`), false);
  }
});

test("language configuration has only implemented bracket pairs", () => {
  const configuration = JSON.parse(
    readFileSync(path.join(extensionRoot, "language-configuration.json"), "utf8")
  );
  assert.deepEqual(configuration.brackets, [["{", "}"], ["(", ")"], ["[", "]"]]);
});

test("generated grammar highlights annotations, null, colon, dot, and canonical types", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8")
  );
  const grammarText = JSON.stringify(grammar);

  assert.match(grammarText, /constant\.language\.null\.froglet/u);
  assert.match(grammarText, /punctuation\.separator\.type\.froglet/u);
  assert.match(grammarText, /punctuation\.accessor\.dot\.froglet/u);
  assert.match(grammarText, /support\.type\.froglet/u);
  assert.match(grammarText, /Sprite/u);
  assert.match(grammarText, /UInt8/u);
  assert.match(grammarText, /Float32/u);
});

test("the module alias snippet and import highlighting agree", () => {
  const snippets = require("../snippets/froglet.json");
  const snippet = Object.values(snippets).find(entry => entry.prefix === "importas");
  assert.deepEqual(snippet.body, ["import ${1:module} as ${2:alias};"]);
  const patterns = require("../syntaxes/froglet.tmLanguage.json").repository.importDeclaration.patterns;
  const alias = patterns.find(entry => entry.captures?.[1]?.name === "keyword.operator.alias.froglet");
  assert.equal(alias.captures[2].name, "entity.name.namespace.froglet");
  assert.equal(new RegExp(alias.match, "u").exec("import game.score as points;")[2], "points");
});

test("generated grammar highlights source module declarations and paths", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8")
  );
  const grammarText = JSON.stringify(grammar);

  assert.match(grammarText, /keyword\.declaration\.import\.froglet/u);
  assert.match(grammarText, /keyword\.declaration\.froglet/u);
  assert.match(grammarText, /export\|import/u);
  assert.match(grammarText, /support\.function\.imported\.froglet/u);
  assert.match(grammarText, /constant\.language\.wildcard\.froglet/u);
  assert.match(grammarText, /punctuation\.section\.import\.froglet/u);
});

test("generated grammar highlights initial classes and this", () => {
  const grammarText = readFileSync(
    path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"),
    "utf8"
  );

  assert.match(grammarText, /keyword\.declaration\.class\.froglet/u);
  assert.match(grammarText, /entity\.name\.type\.class\.froglet/u);
  assert.match(grammarText, /variable\.language\.this\.froglet/u);
  assert.match(grammarText, /keyword\.declaration\.constructor\.froglet/u);
  const grammar = JSON.parse(grammarText);
  assert.equal(grammar.repository.constructorDeclaration.begin, "\\b(init)\\b");
  assert.equal(grammarText.includes("\\b(?:new)\\b"), false);
});

test("generated grammar scopes initialized and defaultable nullable type-first layouts", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8")
  );
  const knownPattern = new RegExp(grammar.repository.knownTypeFirstDeclaration.match, "u");
  const unknownPattern = new RegExp(grammar.repository.typeFirstDeclaration.match, "u");

  for (const declaration of [
    "Sprite player = value", "var Sprite enemy = value", "const Sprite main = value",
    "Int score;", "Int? nullableScore;"
  ]) {
    assert.match(declaration, knownPattern);
  }
  assert.match("Mystery contract = value", unknownPattern);
  assert.match("Mystery? contract;", unknownPattern);
  for (const nonDeclaration of ["var player: Sprite = value", "Sprite(value)"]) {
    assert.equal(knownPattern.test(nonDeclaration), false);
    assert.equal(unknownPattern.test(nonDeclaration), false);
  }
});

test("generated grammar scopes collection/range loops while step remains contextual", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8")
  );
  const contextualStep = grammar.repository.forStatement.patterns.find(
    (pattern) => Object.values(pattern.captures ?? {}).some(
      (capture) => capture.name === "keyword.other.contextual.step.froglet"
    )
  );
  const stepPattern = new RegExp(contextualStep.match, "u");

  assert.match(grammar.repository.forStatement.begin, /\(for\)/u);
  assert.match(grammar.repository.forStatement.begin, /\(in\)/u);
  assert.ok(grammar.repository.forStatement.patterns.some(
    (pattern) => pattern.name === "keyword.operator.range.froglet"
  ));
  assert.match("10 step -2", stepPattern);
  assert.match("10 step-2", stepPattern);
  assert.match("10 step(+2)", stepPattern);
  assert.match("10 /* delimiter */ step /* amount */ -2", stepPattern);
  assert.equal(stepPattern.test("1 + step + 2"), false);
  assert.equal(JSON.stringify(grammar).includes("(?:step)"), false);
});

test("generated interface grammar and package register read-only declaration files separately", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet-interface.tmLanguage.json"), "utf8")
  );
  const packageManifest = JSON.parse(readFileSync(path.join(extensionRoot, "package.json"), "utf8"));
  const interfaceLanguage = packageManifest.contributes.languages.find(
    (entry) => entry.id === "froglet-interface"
  );
  const sourceLanguage = packageManifest.contributes.languages.find(
    (entry) => entry.id === "froglet"
  );

  assert.equal(grammar.scopeName, "source.froglet.interface");
  assert.deepEqual(grammar.fileTypes, ["fleti"]);
  assert.ok(grammar.patterns.some((pattern) => pattern.include === "#documentation"));
  assert.ok(grammar.repository.nativeTypeDeclaration);
  assert.ok(grammar.repository.nativeFunctionDeclaration);
  assert.ok(grammar.repository.nativeConstructorDeclaration);
  assert.ok(grammar.repository.nativePropertyDeclaration);
  assert.match(JSON.stringify(grammar), /event\\|ref/u);
  assert.deepEqual(interfaceLanguage.extensions, [".fleti"]);
  assert.deepEqual(sourceLanguage.icon, {
    light: "./icons/frog_normal.png",
    dark: "./icons/frog_normal.png"
  });
  assert.deepEqual(interfaceLanguage.icon, sourceLanguage.icon);
  assert.doesNotThrow(() => readFileSync(path.join(extensionRoot, "icons/frog_normal.ico")));
  assert.doesNotThrow(() => readFileSync(path.join(extensionRoot, "icons/frog_normal.png")));
  assert.ok(packageManifest.activationEvents.includes("onLanguage:froglet-interface"));
  assert.ok(packageManifest.contributes.grammars.some(
    (entry) => entry.language === "froglet-interface" && entry.scopeName === grammar.scopeName
  ));
});

test("generated project grammar and package register project.pad, .pad and the legacy froglet.fletproj", () => {
  const grammar = JSON.parse(readFileSync(
    path.join(extensionRoot, "syntaxes/froglet-project.tmLanguage.json"),
    "utf8"
  ));
  const packageManifest = JSON.parse(readFileSync(path.join(extensionRoot, "package.json"), "utf8"));
  const projectLanguage = packageManifest.contributes.languages.find((entry) => entry.id === "froglet-project");

  assert.equal(grammar.scopeName, "source.froglet.project");
  assert.deepEqual(projectLanguage.filenames, ["project.pad", "froglet.fletproj"]);
  assert.deepEqual(projectLanguage.extensions, [".pad"]);
  assert.deepEqual(grammar.fileTypes, ["pad", "fletproj"]);
  const froglet = packageManifest.contributes.languages.find((entry) => entry.id === "froglet");
  assert.ok(!froglet.extensions.includes(".pad"), "a .pad file is never a Froglet module");
  assert.deepEqual(projectLanguage.icon, froglet.icon, "the manifest's icon is the one beside .flet files");
  assert.ok(packageManifest.activationEvents.includes("onLanguage:froglet-project"));
  assert.match(JSON.stringify(grammar), /keyword\.declaration\.include/u);
  assert.match(JSON.stringify(grammar), /keyword\.declaration\.startup/u);
  assert.match(JSON.stringify(grammar), /keyword\.control\.startup-target/u);
});

test("package registers optional VM/IL function execution without a default function", () => {
  const packageManifest = JSON.parse(readFileSync(path.join(extensionRoot, "package.json"), "utf8"));

  assert.ok(packageManifest.contributes.commands.some((entry) => entry.command === "froglet.runFile"));
  assert.equal(packageManifest.contributes.configuration.properties["froglet.runner.function"].default, "");
  assert.match(
    packageManifest.contributes.configuration.properties["froglet.runner.function"].description,
    /named function for VM or strict IL execution/u
  );
  assert.match(
    packageManifest.contributes.configuration.properties["froglet.runner.maxInstructions"].description,
    /In IL it is used only when safe or exact budgeting is selected/u
  );
  assert.deepEqual(
    packageManifest.contributes.configuration.properties["froglet.runner.ilBudgetMode"].enum,
    ["off", "safe", "exact"]
  );
  assert.equal(
    packageManifest.contributes.configuration.properties["froglet.runner.ilBudgetMode"].default,
    "off"
  );
  assert.equal(
    packageManifest.contributes.configuration.properties["froglet.runner.ilFunction"].deprecationMessage,
    "Use froglet.runner.function instead."
  );
  assert.equal(packageManifest.contributes.configuration.properties["froglet.runner.root"].default, "");
  assert.equal(packageManifest.contributes.configuration.properties["froglet.runner.event"].default, "");
  assert.match(
    packageManifest.contributes.configuration.properties["froglet.runner.event"].description,
    /mutually exclusive with root and function/u
  );
});

test("generated completion metadata contains exact types, members, globals, and diagnostics", () => {
  const language = require("../src/generated-language");
  const typeNames = language.types.map((type) => type.name);
  const stringMembers = language.typeMembers
    .filter((member) => member.type === "String")
    .map((member) => member.name);
  const errorMembers = language.typeMembers
    .filter((member) => member.type === "Error")
    .map((member) => member.name);
  const spriteMembers = language.typeMembers
    .filter((member) => member.type === "Sprite")
    .map((member) => member.name);
  const listMembers = language.typeMembers
    .filter((member) => member.type === "List")
    .map((member) => member.name);
  const mapMembers = language.typeMembers
    .filter((member) => member.type === "Map")
    .map((member) => member.name);
  const diagnosticCodes = language.diagnostics.map((diagnostic) => diagnostic.code);

  assert.deepEqual(typeNames,
    [
      "Any", "Null", "Bool", "Int", "Int8", "Int16", "Int32", "Int64", "Byte", "UInt8", "UInt16",
      "UInt32", "UInt64", "Float", "Float32", "Float64", "Number", "String", "Error", "Duration", "Future",
      "Worker", "WorkerChannel", "Disposable", "List",
      "Map",
      "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap", "SortedSet", "SortedMap", "SlotMap",
      "Optional", "Void",
      "Sprite"
    ]);
  assert.deepEqual(stringMembers, [
    "length", "isEmpty", "contains", "startsWith", "endsWith", "indexOf",
    "substring", "replace", "trim", "toUpper", "toLower", "utf8Length"
  ]);
  assert.deepEqual(errorMembers, ["code", "message", "filePath"]);
  assert.ok(language.eventSymbols.some((event) => event.name === "runtime.error" &&
    event.signature === "runtime.error(error: Error)"));
  assert.deepEqual(spriteMembers, [
    "x", "y", "setPosition", "move", "setSize", "setColor", "setRotation", "setVisible", "destroy"
  ]);
  assert.deepEqual(listMembers, ["length", "add", "removeAt", "contains", "indexOf", "clear", "pop", "last",
    "resize", "truncate", "join", "sort"]);
  const membersOf = (typeName) => language.typeMembers
    .filter((member) => member.type === typeName)
    .map((member) => member.name);
  assert.deepEqual(membersOf("Set"), ["length", "add", "remove", "contains", "clear"]);
  assert.deepEqual(membersOf("Future"), ["cancel", "detach", "then"]);
  assert.deepEqual(membersOf("Deque"),
    ["length", "front", "back", "pushFront", "pushBack", "popFront", "popBack", "clear"]);
  assert.deepEqual(membersOf("PriorityQueue"), ["length", "push", "pop", "peek", "clear"]);
  assert.deepEqual(membersOf("PersistentList"), ["length", "last", "add", "set", "removeLast", "contains"]);
  assert.deepEqual(membersOf("PersistentMap"), ["length", "containsKey", "get", "set", "remove"]);
  assert.deepEqual(membersOf("SortedSet"),
    ["length", "first", "last", "add", "remove", "contains", "floor", "ceiling", "range", "clear"]);
  assert.deepEqual(membersOf("SortedMap"),
    ["length", "first", "last", "containsKey", "get", "set", "remove", "floor", "ceiling", "range", "clear"]);
  assert.deepEqual(membersOf("SlotMap"),
    ["length", "insert", "get", "contains", "set", "remove", "handleAt", "clear"]);
  assert.equal(language.typeMembers.find((member) => member.type === "PriorityQueue" && member.name === "push")
    .signature, "push(item: T, priority: Number): Void");
  assert.equal(language.typeMembers.find((member) => member.type === "Deque" && member.name === "front").returnType,
    "T");
  assert.equal(language.typeMembers.find((member) => member.type === "List" && member.name === "add").signature,
    "add(value: T): Void");
  assert.equal(language.typeMembers.find((member) => member.type === "List" && member.name === "removeAt").returnType,
    "T");
  assert.deepEqual(mapMembers, ["length", "containsKey", "get", "set", "remove", "clear"]);
  assert.ok(language.nativeSymbols.some((symbol) => symbol.name === "createSprite"));
  const createSprite = language.nativeSymbols.find((symbol) => symbol.name === "createSprite");
  const legacySetPosition = language.nativeSymbols.find((symbol) => symbol.name === "setPosition");
  assert.equal(createSprite.signature,
    "createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite");
  assert.equal(createSprite.returnType, "Sprite");
  assert.equal(createSprite.parameters[2].description, "Texture path or null for an untextured sprite.");
  assert.equal(legacySetPosition.parameters[0].type, "Any");
  for (const code of [
    "FLET1102", "FLET1105", "FLET1106", "FLET1107",
    "FLET1202", "FLET1204", "FLET1205", "FLET1206",
    "FLET1214", "FLET1215", "FLET1216", "FLET1217", "FLET1218", "FLET1219", "FLET1220", "FLET1221",
    "FLET1222", "FLET1223", "FLET1224", "FLET1225", "FLET1226", "FLET1227",
    "FLET1228", "FLET1229", "FLET1230", "FLET1231", "FLET1233", "FLET1234", "FLET1235",
    "FLET1237", "FLET1238", "FLET1240", "FLET1242", "FLET1243", "FLET1244", "FLET1245",
    "FLET1301", "FLET1302", "FLET1303", "FLET1304", "FLET1305",
    "FLET1306", "FLET1307", "FLET1308", "FLET1309",
    "FLET1401", "FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1407", "FLET1408", "FLET1409", "FLET1410",
    "FLET1411", "FLET1412", "FLET1413", "FLET1415", "FLET1416", "FLET1417", "FLET1418", "FLET1419",
    "FLET1420", "FLET1421", "FLET1422", "FLET1423", "FLET1424", "FLET1425", "FLET1426", "FLET1427", "FLET1428",
    "FLET1430", "FLET1431", "FLET1432", "FLET1433", "FLET1434", "FLET1435",
    "FLET2001", "FLET2005", "FLET2006", "FLET2007", "FLET2008", "FLET2403", "FLET2501", "FLET2502", "FLET2503", "FLET2504", "FLET2505",
    "FLET2506",
    "FLET3004", "FLET4005", "FLET4006", "FLET4007", "FLET5004"
  ]) {
    assert.ok(diagnosticCodes.includes(code));
  }
  assert.equal(language.modules.resolutionBase, "entryDirectory");
  assert.equal(language.modules.supportsGroupedImports, true);
  assert.equal(language.modules.supportsWildcards, true);
  assert.equal(language.classes.entryModuleOnly, true);
  assert.equal(language.classes.identityEquality, true);
  assert.equal(language.classes.constructorArguments, true);
  assert.equal(language.classes.constructorKeyword, "init");
  assert.equal(language.classes.constFieldInitialization, false);
  assert.equal(language.classes.readonlyFieldInitialization, true);
  assert.deepEqual(language.classes.fieldModifiers, ["private", "readonly", "static"]);
  assert.equal(language.classes.staticMembers, true);
  assert.equal(language.classes.privateFieldsInGeneratedWrappers, false);
  assert.deepEqual(language.classes.getterOnlyWrapperModifiers, ["const", "readonly"]);
  assert.equal(language.classes.inheritance, true);
  assert.equal(language.classes.singleBaseClass, true);
  assert.equal(language.classes.extendsKeyword, "extends");
  assert.equal(language.classes.interfaces, true);
  assert.equal(language.classes.interfaceInheritance, true);
  assert.equal(language.classes.multipleInterfaces, true);
  assert.equal(language.classes.interfaceListSeparator, ":");
  assert.equal(language.classes.abstractClasses, true);
  assert.equal(language.classes.abstractMethodKeyword, "abstract");
  assert.equal(language.classes.dynamicMethodDispatch, true);
  assert.equal(language.classes.inheritedFieldAccess, true);
  assert.equal(language.classes.interfaceInstantiation, false);
  assert.equal(language.classes.abstractClassInstantiation, false);
  assert.equal(language.classes.maximumConstructors, 1);
  assert.equal(language.classes.implicitThisReturn, true);
  assert.ok(language.nativeImportPaths.includes("core.createSprite"));
  assert.equal(language.variables.supportsTypeFirst, true);
  assert.equal(language.variables.preserveDeclarationLayout, true);
  assert.equal(language.interfaces.extension, ".fleti");
  assert.equal(language.collections.iteration, true);
  assert.deepEqual(language.collections.genericTypes,
    ["List", "Map", "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap", "SortedSet", "SortedMap",
      "SlotMap"]);
  assert.equal(language.collections.slices, true);
  assert.equal(language.collections.negativeIndexes, true);
  assert.equal(language.collections.rangeIteration, true);
  assert.equal(language.collections.rangeItemType, "Int");
  assert.equal(language.collections.stepGloballyReserved, false);
  assert.equal(language.collections.loopControl, true);
  assert.equal(language.collections.breakTarget, "innermostLoopExit");
  assert.equal(language.collections.continueTargets.while, "condition");
  assert.ok(language.keywords.control.includes("break"));
  assert.ok(language.keywords.control.includes("continue"));
  assert.ok(language.keywords.declaration.includes("ref"));
  assert.ok(language.keywords.declaration.includes("abstract"));
  assert.ok(language.keywords.declaration.includes("interface"));
  assert.ok(language.keywords.declaration.includes("extends"));
  assert.deepEqual(language.references.compoundAssignmentOperators, ["+=", "-=", "*=", "/=", "%="]);
  assert.equal(language.references.compoundMemberAndIndexAssignment, true);
  assert.equal(language.references.directWritableNativePropertyAssignment, true);
  assert.ok(language.references.targetKinds.includes("listIndex"));
  assert.ok(language.references.targetKinds.includes("mapIndex"));
  assert.equal(language.classes.equalsHashCodePairRequired, true);
  assert.deepEqual(language.classes.toStringConsumers, ["print", "display"]);
  assert.equal(language.typeMembers.find((member) => member.type === "Sprite" && member.name === "x").isWritable,
    true);
  assert.ok(language.snippets.some((snippet) => snippet.label === "break"));
  assert.ok(language.snippets.some((snippet) => snippet.label === "continue"));
  for (const label of [
    "fun", "if", "else", "while", "for", "forrange", "class", "interface", "abstractclass",
    "abstractfun", "init",
    "ongamestart", "ongameupdate", "ongamefixedupdate", "tostring", "equalshashcode",
    "hashcodeequals", "valuehooks"
  ]) {
    assert.ok(language.snippets.some((snippet) => snippet.label === label), label);
  }
  assert.ok(language.snippets.some((snippet) => snippet.label === "readonlyfield"));
  assert.ok(language.snippets.some((snippet) => snippet.label === "privatefield"));
  assert.equal(language.diagnostics.find((diagnostic) => diagnostic.code === "FLET1216").summary,
    "Statically known call argument type mismatch.");
  // FLET1232 once meant "compound member or index assignment is not implemented"; that limitation is gone and
  // the code now names the reference-aliasing rule (Part F1), so the retired meaning must not come back.
  assert.equal(language.diagnostics.find((diagnostic) => diagnostic.code === "FLET1232").summary,
    "A call cannot receive two references that may alias.");
});

test("the project grammar reads both formats of froglet.fletproj", () => {
  const grammar = JSON.parse(readFileSync(
    path.join(extensionRoot, "syntaxes/froglet-project.tmLanguage.json"),
    "utf8"
  ));
  // The first pattern that matches a line, at the earliest position, as TextMate picks it.
  const first = (line) => {
    let best = null;
    for (const pattern of grammar.patterns) {
      const source = pattern.match ?? pattern.begin;
      const found = new RegExp(source, "u").exec(line);
      if (found && (best === null || found.index < best.found.index)) best = { pattern, found };
    }
    return best;
  };
  const scopeOf = (line, group) => {
    const best = first(line);
    return group === undefined ? best.pattern.name : best.pattern.captures[String(group)].name;
  };

  assert.equal(JSON.stringify(grammar).includes("invalid.illegal"), false);
  assert.match(scopeOf("project ecs {", 1), /keyword\.declaration\.project/u);
  assert.equal(first("project ecs {").found[2], "ecs");
  assert.match(scopeOf("    version     = \"0.1.0\"", 1), /variable\.other\.property/u);
  assert.match(scopeOf("    core.ecs = [runtime]", 1), /variable\.other\.property/u);
  assert.match(scopeOf("    dependencies { json = \"^1.2.0\" }", 1), /keyword\.other\.block/u);
  assert.match(scopeOf("    native sqlite {", 2), /entity\.name\.section/u);
  assert.match(scopeOf("    include std, core", 1), /keyword\.declaration\.include/u);
  assert.match(scopeOf("    startup = \"main.flet\"", 1), /variable\.other\.property/u);
  assert.match(scopeOf("    forbid net, process", 1), /keyword\.other\.directive/u);
  assert.match(scopeOf("// a comment"), /comment\.line\.double-slash/u);
  // The line format, read until its end of support.
  assert.match(scopeOf("# a comment"), /comment\.line\.number-sign/u);
  assert.match(scopeOf("name ecs", 1), /keyword\.other\.directive/u);
  assert.match(scopeOf("dependency json ^1.2.0", 1), /keyword\.other\.directive/u);
  assert.match(scopeOf("startup main.flet function main", 4), /keyword\.control\.startup-target/u);
  assert.match(scopeOf("feature core.ecs runtime", 1), /keyword\.declaration\.feature/u);
});
