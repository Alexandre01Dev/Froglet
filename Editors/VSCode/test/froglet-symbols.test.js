"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const {
  getCompletionContext,
  inferReceiverType,
  inferTypeAt,
  inferUnambiguousAnnotation,
  scanSymbols,
  tokenize
} = require("../src/froglet-symbols");

test("scanner finds forward functions and visible lexical values", () => {
  const source = `
var global = 1;
fun calculate(value) {
    var local = value + global;
    pri
}
fun later(other) { return other; }
`;
  const caret = source.indexOf("pri") + 3;
  const symbols = scanSymbols(source, caret);

  assert.equal(symbols.functions.get("calculate").signature, "calculate(value: Any): Any");
  assert.equal(symbols.functions.get("later").signature, "later(other: Any): Any");
  assert.deepEqual([...symbols.visibleValues.keys()], ["global", "value", "local"]);
});

test("scanner removes values after leaving a block", () => {
  const source = "if (true) { var hidden = 1; }\nvar visible = 2;\npri";
  const symbols = scanSymbols(source, source.length);

  assert.equal(symbols.visibleValues.has("hidden"), false);
  assert.equal(symbols.visibleValues.get("visible").typeName, "Int");
});

test("scanner infers the non-null type of null coalescing", () => {
  const source = "Int? optional = null; var value = optional ?? 42; value";
  const symbols = scanSymbols(source, source.length);

  assert.equal(symbols.visibleValues.get("value").typeName, "Int");
  assert.equal(inferTypeAt(source, source.lastIndexOf("value") + "value".length, symbols), "Int");
});

test("using resources are scoped to their block and retain their declared type", () => {
  const source = `using Resource resource = Resource() { resource. }\nresource`;
  const inside = scanSymbols(source, source.indexOf("resource. ") + "resource.".length);
  const outside = scanSymbols(source, source.length);

  assert.equal(inside.visibleValues.get("resource").typeName, "Resource");
  assert.equal(inside.visibleValues.get("resource").usingResource, true);
  assert.equal(outside.visibleValues.has("resource"), false);
});

test("scanner excludes unsupported nested functions", () => {
  const source = "fun outer() { fun nested() { return 1; } }\npri";
  const symbols = scanSymbols(source, source.length);

  assert.equal(symbols.functions.has("outer"), true);
  assert.equal(symbols.functions.has("nested"), false);
});

test("scanner does not expose class fields as bare local values", () => {
  const source = `
class Counter {
    var value: Int = 0;
    fun add(value: Int): Int {
        var next: Int = value + 1;
        pri
    }
}
`;
  const symbols = scanSymbols(source, source.indexOf("pri") + 3);

  assert.deepEqual([...symbols.visibleValues.keys()], ["value", "next"]);
});

test("event parameters are visible in event bodies", () => {
  const source = "on game.update(dt: Float) {\n    var elapsed: Float = dt;\n    pri\n}";
  const symbols = scanSymbols(source, source.lastIndexOf("pri") + 3);

  assert.equal(symbols.visibleValues.get("dt").typeName, "Float");
  assert.equal(symbols.visibleValues.get("elapsed").typeName, "Float");
  assert.equal(symbols.realTimeContext, true);
});

test("typed and dynamic constructor parameters are visible only in init bodies", () => {
  const source = `
class Player {
    init(name: String, payload) {
        var copy = name;
        pri
    }
}
`;
  const symbols = scanSymbols(source, source.indexOf("pri") + 3);

  assert.equal(symbols.visibleValues.get("name").typeName, "String");
  assert.equal(symbols.visibleValues.get("payload").typeName, "Any");
  assert.equal(symbols.visibleValues.get("copy").typeName, "String");
});

test("scanner preserves typed parameters, returns, variables, and dynamic Any", () => {
  const source = `
fun isOdd(value: Int): Bool { return false; }
fun inspect(value) { return value; }
var player: Sprite = createSprite(0, 0);
var title = "Froglet";
pri
`;
  const symbols = scanSymbols(source, source.lastIndexOf("pri") + 3);

  assert.equal(symbols.functions.get("isOdd").signature, "isOdd(value: Int): Bool");
  assert.equal(symbols.functions.get("inspect").signature, "inspect(value: Any): Any");
  assert.equal(symbols.visibleValues.get("player").typeName, "Sprite");
  assert.equal(symbols.visibleValues.get("player").declaredType, true);
  assert.equal(symbols.visibleValues.get("title").typeName, "String");
});

test("scanner preserves every type-first layout and unknown type contracts", () => {
  const source = `
Sprite player = createSprite(1, 2);
var Sprite enemy = createSprite(3, 4);
const Sprite mainCharacter = player;
UnknownType dynamicContract = null;
var inferred = createSprite(5, 6);
pri
`;
  const symbols = scanSymbols(source, source.lastIndexOf("pri") + 3);

  assert.equal(symbols.visibleValues.get("player").declarationLayout, "type-first");
  assert.equal(symbols.visibleValues.get("enemy").declarationLayout, "var-type-first");
  assert.equal(symbols.visibleValues.get("mainCharacter").declarationLayout, "const-type-first");
  assert.equal(symbols.visibleValues.get("mainCharacter").readOnly, true);
  assert.equal(symbols.visibleValues.get("dynamicContract").typeName, "UnknownType");
  assert.equal(symbols.visibleValues.get("dynamicContract").declaredType, true);
  assert.equal(symbols.visibleValues.get("inferred").typeName, "Sprite");
});

test("scanner preserves nullable type-first declarations without initializers", () => {
  const source = `
List<Int?>? values;
var title: String?;
Int count;
pri
`;
  const symbols = scanSymbols(source, source.lastIndexOf("pri") + 3);
  assert.equal(symbols.visibleValues.get("values").typeName, "List<Int?>?");
  assert.equal(symbols.visibleValues.get("title").typeName, "String?");
  assert.equal(symbols.visibleValues.get("count").typeName, "Int");
});

test("scanner preserves concrete numeric types and applies compiler arithmetic promotion", () => {
  const source = `
Int8 small = 1;
Int16 medium = 2;
UInt16 channel = 3;
UInt32 mask = 4;
Float32 delta = 0.5;
Int64 wide = 5;
var signed = small + medium;
var unsigned = channel + channel;
var mixed = medium + mask;
var decimal = delta + medium;
var precise = delta + wide;
var values = [small, medium];
marker
`;
  const symbols = scanSymbols(source, source.indexOf("marker"));

  assert.equal(symbols.visibleValues.get("signed").typeName, "Int32");
  assert.equal(symbols.visibleValues.get("unsigned").typeName, "UInt32");
  assert.equal(symbols.visibleValues.get("mixed").typeName, "Int64");
  assert.equal(symbols.visibleValues.get("decimal").typeName, "Float32");
  assert.equal(symbols.visibleValues.get("precise").typeName, "Float64");
  assert.equal(symbols.visibleValues.get("values").typeName, "List<Int32>");
});

test("scanner preserves ref parameters and infers ref aliases from their targets", () => {
  const source = `
fun addTen(ref value: Int): Void {
  Sprite player = createSprite(0, 0);
  ref x = player.x;
  ref var alias = value;
  ali
}
`;
  const symbols = scanSymbols(source, source.indexOf("ali\n") + 3);

  assert.equal(symbols.functions.get("addTen").parameters[0].reference, true);
  assert.equal(symbols.functions.get("addTen").signature, "addTen(ref value: Int): Void");
  assert.equal(symbols.visibleValues.get("x").typeName, "Float");
  assert.equal(symbols.visibleValues.get("x").reference, true);
  assert.equal(symbols.visibleValues.get("alias").typeName, "Int");
});

test("receiver inference supports annotations, literals, native returns, and member chains", () => {
  const typed = "var player: Sprite = createSprite(0, 0);\nplayer.";
  const typedSymbols = scanSymbols(typed, typed.length);
  assert.equal(inferReceiverType(typed, typed.length, typedSymbols), "Sprite");

  const literal = "\"frog\".";
  assert.equal(inferReceiverType(literal, literal.length, scanSymbols(literal, literal.length)), "String");

  const chain = "\" frog \".trim().";
  assert.equal(inferReceiverType(chain, chain.length, scanSymbols(chain, chain.length)), "String");

  const list = "[1, 2,].";
  assert.equal(inferReceiverType(list, list.length, scanSymbols(list, list.length)), "List<Int>");

  const map = "{frog: 1,}.";
  assert.equal(inferReceiverType(map, map.length, scanSymbols(map, map.length)), "Map");
});

test("scanner preserves imported source return types for member completion", () => {
  const source = "makeTitle().";
  const imports = new Map([["makeTitle", {
    name: "makeTitle",
    signature: "makeTitle(): String",
    returnType: "String"
  }]]);
  const symbols = scanSymbols(source, source.length, imports);

  assert.equal(inferReceiverType(source, source.length, symbols), "String");
});

test("scanner infers Bool for is and scopes typed catch parameters", () => {
  const source = "try { } catch (error: SaveError) { var match = error is SaveError; error. marker }";
  const offset = source.indexOf("marker");
  const symbols = scanSymbols(source, offset);

  assert.equal(symbols.visibleValues.get("error")?.typeName, "SaveError");
  assert.equal(symbols.visibleValues.get("match")?.typeName, "Bool");
  assert.equal(inferReceiverType(source, offset, symbols), "SaveError");
  const throwing = "throw Error(\"CODE\", \"message\")";
  assert.equal(inferTypeAt(throwing, throwing.length, scanSymbols(throwing, throwing.length)), "Never");
});

test("scanner narrows is bindings and non-null conditional values", () => {
  const bindings = "if (value is String text) { marker }";
  const nullable = "String? value = null; if (value != null) { marker }";

  assert.equal(scanSymbols(bindings, bindings.indexOf("marker")).visibleValues.get("text")?.typeName, "String");
  assert.equal(scanSymbols(nullable, nullable.indexOf("marker")).visibleValues.get("value")?.typeName, "String");
});

test("real-time context follows nested update blocks but not game.start", () => {
  const update = "on game.update(dt: Float) { if (true) { pla } }";
  const start = "on game.start() { pla }";
  assert.equal(scanSymbols(update, update.indexOf("pla") + 3).realTimeContext, true);
  assert.equal(scanSymbols(start, start.indexOf("pla") + 3).realTimeContext, false);
});

test("annotation quick fix is offered only for unambiguous initializers", () => {
  const literal = "var score = 42;";
  const dynamic = "var score = other + 1;";
  assert.deepEqual(inferUnambiguousAnnotation(literal, 4), { insertOffset: 9, typeName: "Int" });
  assert.equal(inferUnambiguousAnnotation(dynamic, 4), undefined);
  assert.equal(inferUnambiguousAnnotation("Sprite player = createSprite(0, 0);", 10), undefined);
  assert.equal(inferUnambiguousAnnotation("var Sprite player = createSprite(0, 0);", 14), undefined);
  assert.deepEqual(inferUnambiguousAnnotation("var values = [1, 2];", 4),
    { insertOffset: 10, typeName: "List<Int>" });
  assert.deepEqual(inferUnambiguousAnnotation("var scores = {frog: 1};", 4),
    { insertOffset: 10, typeName: "Map" });
});

test("completion context excludes comments and strings", () => {
  const comment = "// print";
  const string = "print(\"value\")";

  assert.equal(getCompletionContext(comment, comment.length), "comment");
  assert.equal(getCompletionContext(string, string.indexOf("value") + 2), "string");
  assert.equal(getCompletionContext(string, string.length), "code");
});

test("tokenizer follows implemented decimal and event punctuation", () => {
  const tokens = tokenize("on game.update(dt) { var value = 1.25; for (i in 0..2) {} }");
  assert.equal(tokens.some((token) => token.text === "1.25" && token.kind === "number"), true);
  assert.equal(tokens.filter((token) => token.text === ".").length, 1);
  assert.equal(tokens.filter((token) => token.text === "..").length, 1);
});

test("tokenizer follows Froglet Unicode identifier categories", () => {
  const tokens = tokenize("var vitesseÉlevée = 2; 😀");

  assert.equal(tokens.some((token) => token.text === "vitesseÉlevée" && token.kind === "identifier"), true);
  assert.equal(tokens.some((token) => token.text === "😀" && token.kind === "identifier"), false);
});
