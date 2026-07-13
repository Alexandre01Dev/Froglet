"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const {
  getCompletionContext,
  inferReceiverType,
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

test("receiver inference supports annotations, literals, native returns, and member chains", () => {
  const typed = "var player: Sprite = createSprite(0, 0);\nplayer.";
  const typedSymbols = scanSymbols(typed, typed.length);
  assert.equal(inferReceiverType(typed, typed.length, typedSymbols), "Sprite");

  const literal = "\"frog\".";
  assert.equal(inferReceiverType(literal, literal.length, scanSymbols(literal, literal.length)), "String");

  const chain = "\" frog \".trim().";
  assert.equal(inferReceiverType(chain, chain.length, scanSymbols(chain, chain.length)), "String");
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
});

test("completion context excludes comments and strings", () => {
  const comment = "// print";
  const string = "print(\"value\")";

  assert.equal(getCompletionContext(comment, comment.length), "comment");
  assert.equal(getCompletionContext(string, string.indexOf("value") + 2), "string");
  assert.equal(getCompletionContext(string, string.length), "code");
});

test("tokenizer follows implemented decimal and event punctuation", () => {
  const tokens = tokenize("on game.update(dt) { var value = 1.25; }");
  assert.equal(tokens.some((token) => token.text === "1.25" && token.kind === "number"), true);
  assert.equal(tokens.filter((token) => token.text === ".").length, 1);
});

test("tokenizer follows Froglet Unicode identifier categories", () => {
  const tokens = tokenize("var vitesseÉlevée = 2; 😀");

  assert.equal(tokens.some((token) => token.text === "vitesseÉlevée" && token.kind === "identifier"), true);
  assert.equal(tokens.some((token) => token.text === "😀" && token.kind === "identifier"), false);
});
