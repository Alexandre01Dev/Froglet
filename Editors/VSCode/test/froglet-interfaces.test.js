"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const language = require("../src/generated-language");
const {
  createInterfaceIndex,
  parseInterface,
  resolveInterfaceSymbol
} = require("../src/froglet-interfaces");
const { createModuleIndex, getImportedSymbols } = require("../src/froglet-modules");
const { scanSymbols } = require("../src/froglet-symbols");

const extensionRoot = path.resolve(__dirname, "..");

test("interface parser preserves modules, declarations, documentation, parameters, and spans", () => {
  const filePath = path.join(extensionRoot, "interfaces/std.fleti");
  const source = readFileSync(filePath, "utf8");
  const parsed = parseInterface(source, filePath);
  const map = parsed.types.find((type) => type.name === "Map");
  const get = map.members.find((member) => member.name === "get");

  // Declarations are rendered in ordinal order, so print is found by name rather than by position.
  const print = parsed.functions.find((declaration) => declaration.name === "print");
  assert.equal(parsed.moduleName, "std");
  assert.equal(print.signature, "print(values?: Any...): Void");
  assert.equal(print.isVariadic, true);
  assert.equal(print.documentation, "Writes values to the host output separated by spaces.");
  const range = parsed.functions.find((declaration) => declaration.name === "range");
  assert.equal(range.signature, "range(start: Int, end: Int, step?: Int): List<Int>");
  assert.equal(range.returnType, "List<Int>");
  for (const name of ["Error", "List", "Map", "String"]) {
    assert.ok(parsed.types.some((type) => type.name === name), `Missing standard type ${name}`);
  }
  const error = parsed.types.find((type) => type.name === "Error");
  for (const name of ["code", "filePath", "message"]) {
    const member = error.members.find((candidate) => candidate.name === name);
    assert.equal(member.signature, `${name}: String`);
    assert.equal(member.isWritable, false);
    assert.equal(member.realTimeSafe, true);
    assert.equal(member.mayAllocate, false);
  }
  assert.equal(get.signature, "get(key: Any, fallback?: Any): Any");
  assert.equal(get.parameters[0].description, "Key to read.");
  assert.equal(get.parameters[1].optional, true);
  assert.equal(get.realTimeSafe, true);
  assert.equal(get.mayAllocate, false);
  assert.equal(source.slice(get.start, get.end), "get");
  assert.match(source.slice(get.declarationStart, get.start), /@param fallback/u);
});

test("all standard physical declarations agree with generated editor descriptors", () => {
  const filePath = path.join(extensionRoot, "interfaces/std.fleti");
  const source = readFileSync(filePath, "utf8");
  const expectedFunctions = language.nativeSymbols.filter((entry) => entry.module === "std");
  const expectedMembers = language.typeMembers.filter((entry) => entry.module === "std");
  const byName = (left, right) => left.name.localeCompare(right.name);
  for (const text of [source, source.replace(/\r?\n/gu, "\r\n")]) {
    const parsed = parseInterface(text, filePath);
    const members = parsed.types.flatMap((type) => type.members);
    assert.deepEqual(parsed.functions.map((entry) => entry.name).sort(),
      expectedFunctions.map((entry) => entry.name).sort());
    assert.deepEqual(members.map((entry) => `${entry.type}.${entry.name}`).sort(),
      expectedMembers.map((entry) => `${entry.type}.${entry.name}`).sort());
    assert.equal(parsed.events.length, 0);
    // std's only constructors are std.workers': Worker.spawn and WorkerChannel<T>(…) compile to them.
    assert.deepEqual(parsed.types.filter((type) => type.constructor).map((type) => type.name).sort(),
      ["Worker", "WorkerChannel"]);

    for (const actual of [...parsed.functions, ...members].sort(byName)) {
      const expected = actual.kind === "function"
        ? expectedFunctions.find((entry) => entry.name === actual.name)
        : expectedMembers.find((entry) => entry.type === actual.type && entry.name === actual.name);
      // List<T> and the element collections are a compiler/editor specialization of the host's raw Any contract.
      const isElementCollection = ["List", "Set", "Deque", "PriorityQueue", "PersistentList", "SortedSet", "SlotMap"]
        .includes(actual.type);
      const rawType = (type) => isElementCollection && type === "T" ? "Any" : type;
      const rawSignature = isElementCollection ? expected.signature.replace(/\bT\b/gu, "Any") : expected.signature;
      assert.equal(actual.kind, expected.kind ?? "function");
      assert.equal(actual.signature, rawSignature);
      assert.equal(actual.returnType, rawType(expected.returnType));
      assert.equal(actual.realTimeSafe, expected.realTimeSafe);
      assert.equal(actual.mayAllocate, expected.mayAllocate);
      assert.equal(actual.isVariadic, expected.isVariadic);
      if (actual.kind === "property") assert.equal(actual.isWritable, expected.isWritable);
      assert.equal(actual.documentation, expected.documentation);
      assert.deepEqual(actual.parameters.map((parameter) => ({
        name: parameter.name, type: parameter.type, optional: parameter.optional,
        variadic: parameter.variadic, reference: parameter.reference, description: parameter.description
      })), expected.parameters.map((parameter, index) => ({
        name: parameter.name, type: rawType(parameter.type), optional: parameter.optional ?? false,
        variadic: parameter.variadic ?? (expected.isVariadic && index === expected.parameters.length - 1),
        reference: parameter.reference ?? parameter.isReference ?? false, description: parameter.description
      })));
    }
  }
});

test("interface index prefers higher-priority physical declarations and retains generated fallback", () => {
  const low = "module demo; /// Low.\nnative fun ping(): Int;";
  const high = "module demo; /// High.\nnative fun ping(): Int;\nnative type Audio { native property volume: Float; }";
  const index = createInterfaceIndex([
    { path: "/virtual/low.fleti", source: low, priority: 1 },
    { path: "/virtual/high.fleti", source: high, priority: 3 }
  ]);
  const fallback = createInterfaceIndex([]);

  assert.equal(index.getFunction("demo", "ping").path, path.resolve("/virtual/high.fleti"));
  assert.equal(index.getFunction("demo", "ping").documentation, "High.");
  assert.ok(index.allTypes().some((type) => type.name === "Audio" && type.physical));
  assert.equal(index.getMember("Audio", "volume").signature, "volume: Float");
  assert.equal(fallback.getMember("Map", "get").physical, false);
  assert.equal(fallback.getMember("Map", "get").parameters[1].description, "Value used when missing.");
  assert.equal(fallback.getFunction("core", "createSprite").physical, false);
});

test("native functions, types, and members navigate to physical interfaces for exact, grouped, and wildcard imports", () => {
  const interfaceFiles = ["std", "core"].map((name) => ({
    path: path.join(extensionRoot, `interfaces/${name}.fleti`),
    source: readFileSync(path.join(extensionRoot, `interfaces/${name}.fleti`), "utf8"),
    priority: 1
  }));
  const interfaces = createInterfaceIndex(interfaceFiles);
  const filePath = "/virtual/main.flet";
  const source = `
import core.{createSprite, windowWidth};
import std.*;
var sprite: Sprite = createSprite(0, 0);
sprite.move(1, 2);
print(windowWidth());
`;
  const modules = createModuleIndex([{ path: filePath, source }], "/virtual", interfaces.allFunctions());
  const imported = getImportedSymbols(modules, filePath);
  const symbols = scanSymbols(source, source.length, imported);

  for (const [needle, expectedFile, offset] of [
    ["createSprite", "core.fleti", source.lastIndexOf("createSprite") + 1],
    ["Sprite", "core.fleti", source.indexOf(": Sprite") + 3],
    ["move", "core.fleti", source.indexOf(".move") + 2],
    ["print", "std.fleti", source.indexOf("print") + 1]
  ]) {
    const target = resolveInterfaceSymbol(source, offset, interfaces, symbols, imported);
    assert.equal(path.basename(target.path), expectedFile, needle);
    assert.equal(target.source.slice(target.start, target.end), needle);
  }
});

test("generated descriptors remain useful when a physical interface is unavailable", () => {
  const interfaces = createInterfaceIndex([], language);
  const source = "import core.createSprite; createSprite(0, 0);";
  const filePath = "/virtual/main.flet";
  const modules = createModuleIndex([{ path: filePath, source }], "/virtual", interfaces.allFunctions());
  const imported = getImportedSymbols(modules, filePath);
  const symbols = scanSymbols(source, source.length, imported);

  assert.equal(resolveInterfaceSymbol(
    source,
    source.lastIndexOf("createSprite") + 1,
    interfaces,
    symbols,
    imported
  ), undefined);
  assert.equal(imported.get("createSprite").signature,
    "createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite");
});

test("native property interfaces preserve writable ref-target metadata", () => {
  const source = readFileSync(path.join(extensionRoot, "interfaces/core.fleti"), "utf8");
  const interfaces = createInterfaceIndex([{
    path: path.join(extensionRoot, "interfaces/core.fleti"), source, priority: 1
  }]);

  assert.equal(interfaces.getMember("Sprite", "x").isWritable, true);
  assert.equal(interfaces.getMember("Sprite", "y").isWritable, true);
  assert.equal(interfaces.getMember("Sprite", "setPosition").isWritable, false);
  assert.match(source, /Writable: yes/u);
});

test("native event interfaces preserve qualified names, typed parameters, and physical navigation", () => {
  const filePath = path.join(extensionRoot, "interfaces/core.fleti");
  const parsed = parseInterface(readFileSync(filePath, "utf8"), filePath);
  const update = parsed.events.find((event) => event.eventName === "game.update");
  assert.equal(update.module, "core");
  assert.equal(update.parameters[0].type, "Float");
  assert.equal(update.canEmit, false);
  const index = createInterfaceIndex([{ path: filePath, source: readFileSync(filePath, "utf8") }]);
  assert.equal(index.getEvent("core", "game.update").path, path.resolve(filePath));
});

test("generated native types preserve init constructors for completion, signature help, and navigation", () => {
  const filePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const source = readFileSync(filePath, "utf8");
  const parsed = parseInterface(source, filePath);
  const type = parsed.types.find((candidate) => candidate.name === "GeneratedCounter");

  assert.equal(parsed.moduleName, "generated.math");
  assert.ok(type);
  const addRef = parsed.functions.find((candidate) => candidate.name === "addRef");
  assert.equal(addRef.signature, "addRef(ref value: Int32, amount: Int32): Void");
  assert.equal(addRef.parameters[0].reference, true);
  assert.equal(addRef.parameters[0].isReference, true);
  const addTo = type.members.find((candidate) => candidate.name === "addTo");
  assert.equal(addTo.signature, "addTo(ref value: Int32): Void");
  assert.equal(addTo.parameters[0].reference, true);
  assert.equal(type.documentation, "A handle-backed counter exposed without runtime reflection.");
  assert.equal(type.constructor.kind, "constructor");
  assert.equal(type.constructor.signature, "GeneratedCounter(initialValue: Int32): GeneratedCounter");
  assert.equal(type.constructor.parameters[0].description, "Initial counter value.");

  const index = createInterfaceIndex([{ path: filePath, source, priority: 4 }]);
  assert.equal(index.getConstructor("GeneratedCounter").path, path.resolve(filePath));
  assert.equal(index.getConstructor("GeneratedCounter").start,
    source.indexOf("native init") + "native ".length);

  const callSource = "GeneratedCounter(10);";
  const target = resolveInterfaceSymbol(callSource, callSource.indexOf("GeneratedCounter") + 3,
    index, new Map(), new Map());
  assert.equal(path.basename(target.path), "generated.math.fleti");
  assert.equal(target.source.slice(target.start, target.end), "init");
});

test("physical interfaces preserve refs, object types, nullability, and navigation", () => {
  const filePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const source = readFileSync(filePath, "utf8");
  const interfaces = createInterfaceIndex([{ path: filePath, source, priority: 4 }]);

  const accumulateRefs = interfaces.getFunction("generated.math", "accumulateRefs");
  assert.equal(accumulateRefs.signature,
    "accumulateRefs(ref first: Int32, ref second: Int32): Void");
  assert.deepEqual(accumulateRefs.parameters.map((parameter) => [
    parameter.name, parameter.type, parameter.reference, parameter.isReference
  ]), [
    ["first", "Int32", true, true],
    ["second", "Int32", true, true]
  ]);

  const echoCounter = interfaces.getFunction("generated.math", "echoCounter");
  assert.equal(echoCounter.signature, "echoCounter(counter: ManagedCounter): ManagedCounter");
  assert.equal(echoCounter.returnType, "ManagedCounter");
  const replaceCounter = interfaces.getFunction("generated.math", "replaceCounter");
  assert.equal(replaceCounter.signature, "replaceCounter(ref counter: ManagedCounter): Void");
  assert.equal(replaceCounter.parameters[0].type, "ManagedCounter");
  assert.equal(replaceCounter.parameters[0].reference, true);
  assert.equal(replaceCounter.parameters[0].isReference, true);
  const maybeCounter = interfaces.getFunction("generated.math", "maybeCounter");
  assert.equal(maybeCounter.signature, "maybeCounter(counter: ManagedCounter?): ManagedCounter?");
  assert.equal(maybeCounter.parameters[0].type, "ManagedCounter?");
  assert.equal(maybeCounter.returnType, "ManagedCounter?");

  const type = interfaces.getType("ManagedCounter");
  assert.ok(type);
  assert.equal(type.constructor.signature, "ManagedCounter(initialValue: Int32): ManagedCounter");
  assert.equal(interfaces.getMember("ManagedCounter", "accumulate").signature,
    "accumulate(ref first: Int32, ref second: Int32): Void");
  assert.equal(interfaces.getMember("ManagedCounter", "accumulate").parameters[1].isReference, true);
  assert.equal(interfaces.getMember("ManagedCounter", "value").isWritable, true);

  const mainSource = "include generated.math;\n" +
    "Int first = 1; Int second = 2;\n" +
    "accumulateRefs(ref first, ref second);\n" +
    "replaceCounter(ref counter);\n" +
    "ManagedCounter counter = ManagedCounter(1);\n" +
    "counter.accumulate(ref first, ref second);";
  const modules = createModuleIndex([
    { path: "/virtual/main.flet", source: mainSource }
  ], "/virtual", interfaces.allFunctions(), { autoIncludes: [] }, [], interfaces);
  const imported = getImportedSymbols(modules, "/virtual/main.flet");
  const symbols = scanSymbols(mainSource, mainSource.length, imported);

  const globalTarget = resolveInterfaceSymbol(
    mainSource,
    mainSource.indexOf("accumulateRefs") + 3,
    interfaces,
    symbols,
    imported
  );
  assert.equal(path.basename(globalTarget.path), "generated.math.fleti");
  assert.equal(globalTarget.source.slice(globalTarget.start, globalTarget.end), "accumulateRefs");

  const memberTarget = resolveInterfaceSymbol(
    mainSource,
    mainSource.lastIndexOf("accumulate") + 3,
    interfaces,
    symbols,
    imported
  );
  assert.equal(path.basename(memberTarget.path), "generated.math.fleti");
  assert.equal(memberTarget.source.slice(memberTarget.start, memberTarget.end), "accumulate");
});
