"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const language = require("../src/generated-language");
const { createInterfaceIndex } = require("../src/froglet-interfaces");
const { createModuleIndex, getClassMembers, getClassSymbols } = require("../src/froglet-modules");
const { inferReceiverType, scanSymbols } = require("../src/froglet-symbols");
const {
  getHoverInfo,
  getSignatureContext,
  isDefiniteTypeCompletionPosition,
  isTypeCompletionPosition,
  parameterLabel
} = require("../src/froglet-language-service");

const nativeCallables = new Map(language.nativeSymbols.map((symbol) => [symbol.name, symbol]));
const extensionRoot = path.resolve(__dirname, "..");
const interfaces = createInterfaceIndex(["std", "core"].map((name) => ({
  path: path.join(extensionRoot, `interfaces/${name}.fleti`),
  source: readFileSync(path.join(extensionRoot, `interfaces/${name}.fleti`), "utf8")
})));

test("native hover exposes descriptor signatures, summaries, and parameter descriptions", () => {
  const source = "var sprite = createSprite(10, 20);";
  const hover = getHoverInfo(source, source.indexOf("createSprite") + 3, nativeCallables);

  assert.equal(hover.signature,
    "createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite");
  assert.match(hover.documentation, /Creates a sprite/u);
  assert.equal(hover.parameters[0].description, "Initial X coordinate.");
  assert.equal(hover.parameters[2].optional, true);
});

test("value hover distinguishes declared and inferred types", () => {
  const source = "player.move(1, 2);";
  const values = new Map([["player", { name: "player", typeName: "Sprite", declaredType: true }]]);
  const hover = getHoverInfo(source, 2, new Map(), values);

  assert.equal(hover.signature, "player: Sprite");
  assert.equal(hover.documentation, "Declared Froglet type contract.");
});

test("signature context tracks nested calls and the active parameter", () => {
  const source = "createSprite(windowWidth(), 20, null, ";
  const context = getSignatureContext(source, source.length, nativeCallables);

  assert.equal(context.name, "createSprite");
  assert.equal(context.activeParameter, 3);
  assert.equal(context.symbol.returnType, "Sprite");
  assert.equal(parameterLabel(context.symbol.parameters[2], context.symbol, 2), "texture?: Any");
});

test("signature context supports imported descriptor aliases by their local final name", () => {
  const createSprite = language.nativeSymbols.find((symbol) => symbol.name === "createSprite");
  const imported = new Map([["spawn", { ...createSprite, name: "spawn" }]]);
  const context = getSignatureContext("spawn(1, ", 9, imported);

  assert.equal(context.name, "spawn");
  assert.equal(context.activeParameter, 1);
  assert.equal(context.symbol.parameters[1].description, "Initial Y coordinate.");
});

test("class descriptors provide constructor hover and active-parameter signature help", () => {
  const path = "/virtual/player.flet";
  const source = `
class Player { init(name: String, payload) {} }
var player = Player("Froggy", 42);
`;
  const index = createModuleIndex([{ path, source }], "/virtual");
  const classes = getClassSymbols(index, path);
  const callOffset = source.lastIndexOf("Player(") + 3;
  const hover = getHoverInfo(source, callOffset, classes);
  const signature = getSignatureContext(source, source.lastIndexOf("42"), classes);
  const expression = "Player(\"Froggy\", 42).";
  const symbols = scanSymbols(expression, expression.length, classes);

  assert.equal(hover.signature, "Player(name: String, payload: Any): Player");
  assert.equal(signature.activeParameter, 1);
  assert.equal(signature.symbol.returnType, "Player");
  assert.equal(inferReceiverType(expression, expression.length, symbols), "Player");
});

test("generated native constructors provide typed signature help", () => {
  const type = interfaces.getType("Sprite");
  assert.equal(type.constructor, undefined);
  const generatedInterfacePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const generated = createInterfaceIndex([{
    path: generatedInterfacePath,
    source: readFileSync(generatedInterfacePath, "utf8"),
    priority: 4
  }]);
  const constructor = generated.getConstructor("GeneratedCounter");
  const callables = new Map([[
    "GeneratedCounter",
    { ...constructor, name: "GeneratedCounter", kind: "constructor", returnType: "GeneratedCounter" }
  ]]);
  const signature = getSignatureContext("GeneratedCounter(10", "GeneratedCounter(10".length, callables);

  assert.equal(signature.name, "GeneratedCounter");
  assert.equal(signature.symbol.signature, "GeneratedCounter(initialValue: Int32): GeneratedCounter");
  assert.equal(signature.symbol.returnType, "GeneratedCounter");
});

test("generated native ref parameters remain visible in signatures and parameter hints", () => {
  const interfacePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const generated = createInterfaceIndex([{
    path: interfacePath,
    source: readFileSync(interfacePath, "utf8"),
    priority: 4
  }]);
  const addRef = generated.getFunction("generated.math", "addRef");
  assert.equal(addRef.signature, "addRef(ref value: Int32, amount: Int32): Void");
  assert.equal(addRef.parameters[0].reference, true);
  const signature = getSignatureContext("addRef(ref score, ", "addRef(ref score, ".length,
    new Map([["addRef", addRef]]));
  assert.equal(signature.symbol.signature, "addRef(ref value: Int32, amount: Int32): Void");
  assert.equal(parameterLabel(signature.symbol.parameters[0], signature.symbol, 0), "ref value: Int32");
});

test("generated native signatures expose two refs and registered object nullability", () => {
  const interfacePath = path.resolve(
    __dirname,
    "../../../Tests/Froglet.GeneratorIntegration/Snapshots/generated.math.fleti"
  );
  const generated = createInterfaceIndex([{
    path: interfacePath,
    source: readFileSync(interfacePath, "utf8"),
    priority: 4
  }]);
  const accumulateRefs = generated.getFunction("generated.math", "accumulateRefs");
  const callables = new Map([["accumulateRefs", accumulateRefs]]);
  const signature = getSignatureContext(
    "accumulateRefs(ref first, ref second",
    "accumulateRefs(ref first, ref second".length,
    callables
  );

  assert.equal(signature.symbol.signature,
    "accumulateRefs(ref first: Int32, ref second: Int32): Void");
  assert.equal(parameterLabel(signature.symbol.parameters[0], signature.symbol, 0), "ref first: Int32");
  assert.equal(parameterLabel(signature.symbol.parameters[1], signature.symbol, 1), "ref second: Int32");

  const echoCounter = generated.getFunction("generated.math", "echoCounter");
  const replaceCounter = generated.getFunction("generated.math", "replaceCounter");
  const maybeCounter = generated.getFunction("generated.math", "maybeCounter");
  const echoHover = getHoverInfo("echoCounter(counter)", 4,
    new Map([["echoCounter", echoCounter]]));
  assert.equal(echoHover.signature, "echoCounter(counter: ManagedCounter): ManagedCounter");
  assert.equal(echoHover.documentation, "Returns the same registered counter instance.");
  assert.equal(replaceCounter.signature, "replaceCounter(ref counter: ManagedCounter): Void");
  assert.equal(parameterLabel(replaceCounter.parameters[0], replaceCounter, 0), "ref counter: ManagedCounter");
  assert.equal(maybeCounter.returnType, "ManagedCounter?");
  assert.equal(maybeCounter.parameters[0].type, "ManagedCounter?");
});

test("member calls and unknown calls do not borrow global native signatures", () => {
  assert.equal(getSignatureContext("sprite.setPosition(1, ", 22, nativeCallables), undefined);
  assert.equal(getSignatureContext("unknown(1, ", 11, nativeCallables), undefined);
});

test("native member hover and signature help prefer physical interface documentation", () => {
  const source = "Map scores = {}; scores.get(\"frog\", {fallback: [1, 2]}, ";
  const symbols = scanSymbols(source, source.length);
  const options = {
    symbols,
    getMember: (type, name) => interfaces.getMember(type, name)
  };
  const hover = getHoverInfo(
    source,
    source.indexOf("get") + 1,
    nativeCallables,
    symbols.visibleValues,
    options
  );
  const signature = getSignatureContext(source, source.length, nativeCallables, options);

  assert.equal(hover.signature, "get(key: Any, fallback?: Any): Any");
  assert.equal(hover.parameters[1].description, "Value used when missing.");
  assert.equal(hover.realTimeSafe, true);
  assert.equal(signature.symbol.signature, hover.signature);
  assert.equal(signature.activeParameter, 2);
});

test("native type hover exposes interface summaries without treating step as a type or keyword", () => {
  const source = "List values = []; var step = 2;";
  const hover = getHoverInfo(source, 1, new Map(), new Map(), {
    getType: (name) => interfaces.getType(name)
  });

  assert.equal(hover.signature, "native type List");
  assert.match(hover.documentation, /ordered collection/u);
  assert.equal(language.keywords.control.includes("step"), false);
});

test("type completion recognizes name-first annotations and every type-first prefix", () => {
  for (const prefix of ["var player: Spr", "var alpha: UInt", "var values: List<In", "List<List<Str",
    "\nFloat3", "\nSpr", "\nvar Spr", "\nconst Spr", "{ Spr"]) {
    assert.equal(isTypeCompletionPosition(prefix), true, prefix);
  }
  for (const prefix of ["player.move", "var player = Spr", "fun run(Spr"]) {
    assert.equal(isTypeCompletionPosition(prefix), false, prefix);
  }
  assert.equal(isDefiniteTypeCompletionPosition("var player: Spr"), true);
  assert.equal(isDefiniteTypeCompletionPosition("\npri"), false,
    "A root statement identifier remains ambiguous so function calls stay in completion.");
});

test("type completion recognizes base classes and interface inheritance lists", () => {
  assert.equal(isDefiniteTypeCompletionPosition("class Frog extends "), true);
  assert.equal(isDefiniteTypeCompletionPosition("class Frog extends Ent"), true);
  assert.equal(isDefiniteTypeCompletionPosition("class Frog : Named, Up"), true);
  assert.equal(isDefiniteTypeCompletionPosition("interface Named : Tag"), true);
  assert.equal(isDefiniteTypeCompletionPosition("abstract class Entity : "), true);
});

test("interface and abstract-class type hover is not presented as construction", () => {
  const source = "Named named = value;";
  const hover = getHoverInfo(source, 2, new Map(), new Map(), {
    getType: (name) => name === "Named" ? { kind: "interface", documentation: "A naming contract." } : undefined
  });

  assert.equal(hover.signature, "interface Named");
  assert.equal(hover.documentation, "A naming contract.");
});

test("source interface methods provide hover and signature help through their static receiver type", () => {
  const root = path.resolve("/virtual/froglet-interface-language-service");
  const filePath = path.join(root, "main.flet");
  const source = `
interface Updatable { fun update(dt: Float): Void }
class Frog : Updatable { fun update(dt: Float): Void { } }
Updatable value = Frog();
value.update(
`;
  const index = createModuleIndex([{ path: filePath, source }], root);
  const classSymbols = getClassSymbols(index, filePath);
  const symbols = scanSymbols(source, source.length,
    new Map([...classSymbols].filter(([, symbol]) => symbol.isInstantiable)));
  const member = (type, name) => getClassMembers(index, filePath, type, source.length)
    .find((candidate) => candidate.name === name);
  const hoverOffset = source.lastIndexOf("update") + 2;
  const hover = getHoverInfo(source, hoverOffset, new Map(), symbols.visibleValues, {
    symbols,
    getMember: member
  });
  const signature = getSignatureContext(source, source.length, new Map(), { symbols, getMember: member });

  assert.equal(hover.signature, "update(dt: Float): Void");
  assert.equal(signature.symbol.signature, "update(dt: Float): Void");
  assert.equal(signature.symbol.parameters[0].typeName, "Float");
});

test("super calls provide base-method hover and signature help", () => {
  const root = path.resolve("/virtual/froglet-super-language-service");
  const filePath = path.join(root, "main.flet");
  const source = `
class Base {
    fun greet(value: String): String { return value; }
}
class Child extends Base {
    override fun greet(value: String): String { return super.greet(
`;
  const index = createModuleIndex([{ path: filePath, source }], root);
  const symbols = scanSymbols(source, source.length, getClassSymbols(index, filePath));
  symbols.visibleValues.set("super", { name: "super", typeName: "Base", declaredType: true });
  const member = (type, name) => getClassMembers(index, filePath, type, source.length)
    .find((candidate) => candidate.name === name);
  const hoverOffset = source.lastIndexOf("super.greet") + 8;
  const hover = getHoverInfo(source, hoverOffset, new Map(), symbols.visibleValues, {
    symbols,
    getMember: member
  });
  const signature = getSignatureContext(source, source.length, new Map(), {
    symbols,
    getMember: member
  });

  assert.equal(hover.signature, "greet(value: String): String");
  assert.equal(signature.symbol.signature, "greet(value: String): String");
});
