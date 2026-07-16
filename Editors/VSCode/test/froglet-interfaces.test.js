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

  assert.equal(parsed.moduleName, "std");
  assert.equal(parsed.functions[0].signature, "print(values?: Any...): Void");
  assert.equal(parsed.functions[0].isVariadic, true);
  assert.deepEqual(parsed.types.map((type) => type.name), ["List", "Map", "String"]);
  assert.equal(get.signature, "get(key: Any, fallback?: Any): Any");
  assert.equal(get.parameters[0].description, "Key to read.");
  assert.equal(get.parameters[1].optional, true);
  assert.equal(get.realTimeSafe, true);
  assert.equal(get.mayAllocate, false);
  assert.equal(source.slice(get.start, get.end), "get");
  assert.match(source.slice(get.declarationStart, get.start), /@param fallback/u);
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
