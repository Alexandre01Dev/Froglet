"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const { collectTypeDiagnostics } = require("../src/froglet-type-diagnostics");

test("dynamic numeric operands receive a runtime-check warning", () => {
  const diagnostics = collectTypeDiagnostics("fun next(value) { return value - 1; }", "main.flet");

  assert.deepEqual(diagnostics.map((entry) => [entry.code, entry.severity]), [["FLET-ANY001", "warning"]]);
});

test("known invalid numeric operands receive FLET1224 while valid arithmetic stays clean", () => {
  const invalid = collectTypeDiagnostics(
    "fun next(value: Int): Int { return value - true; }",
    "main.flet"
  );
  const valid = collectTypeDiagnostics(
    "fun next(value: Int): Int { return value - 1; }",
    "main.flet"
  );

  assert.deepEqual(invalid.map((entry) => entry.code), ["FLET1224"]);
  assert.equal(invalid[0].message, "Operator '-' requires numeric operands, but found 'Int' and 'Bool'.");
  assert.deepEqual(valid, []);
});

test("known invalid unary minus receives FLET1224", () => {
  const diagnostics = collectTypeDiagnostics("var value = -true;", "main.flet");

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1224"]);
  assert.equal(diagnostics[0].message, "Unary '-' requires a numeric operand, but found 'Bool'.");
});

test("unsigned unary minus and declared literal ranges use the compiler diagnostics", () => {
  const source = `
UInt8 channel = 255;
Byte alias = 0;
UInt64 maximum = 18446744073709551615;
var invalid = -channel;
UInt8 overflow = 256;
Int8 underflow = -129;
`;
  const diagnostics = collectTypeDiagnostics(source, "/virtual/main.flet");

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1234", "FLET1234", "FLET1224"]);
  assert.match(diagnostics.at(-1).message, /unsigned type 'UInt8'/u);
});

test("all concrete numeric types participate in arithmetic without false operand diagnostics", () => {
  const source = `
Int8 left = 1;
UInt16 right = 2;
Float32 delta = 0.5;
var integer = left + right;
var decimal = integer * delta;
`;

  assert.deepEqual(collectTypeDiagnostics(source, "/virtual/main.flet"), []);
});

test("equality remains valid for dynamic values", () => {
  assert.deepEqual(
    collectTypeDiagnostics("fun same(value) { return value == 0; }", "main.flet"),
    []
  );
});

test("member-inferred variables and recursive calls keep their declared numeric types", () => {
  const source = `
    Sprite player = createSprite(0, 0);
    fun factorial(value: Int): Int {
      var x = player.x;
      x = x + 1;
      return value * factorial(value - 1);
    }
  `;

  assert.deepEqual(collectTypeDiagnostics(source, "main.flet"), []);
});

test("typed this fields participate in arithmetic without dynamic warnings", () => {
  const source = `
    class Counter {
      var value: Int = 0;
      fun add(amount: Int): Int {
        this.value = this.value + amount;
        return this.value;
      }
    }
  `;

  assert.deepEqual(collectTypeDiagnostics(source, "main.flet"), []);
});

test("sprite member inference avoids false errors while untyped dt remains a warning", () => {
  const diagnostics = collectTypeDiagnostics(`
    const Float speed = 240.0;
    Sprite player = createSprite(0, 0);
    on game.update(dt) {
      var x = player.x;
      x = x + speed * dt;
    }
  `, "main.flet");

  assert.equal(diagnostics.some((entry) => entry.severity === "error"), false);
  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET-ANY001"]);
});

test("constant assignments are rejected for direct and compound spelling", () => {
  const diagnostics = collectTypeDiagnostics(`
    const Float speed = 240.0;
    speed += 5;
    speed = 10;
  `, "main.flet");

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1206", "FLET1206"]);
  assert.ok(diagnostics.every((entry) => entry.message === "Cannot assign to constant 'speed'."));
});

test("mutable and ref-alias compound assignments are implemented", () => {
  const diagnostics = collectTypeDiagnostics("var speed = 1; speed += 5;", "main.flet");

  assert.deepEqual(diagnostics, []);
});

test("ref diagnostics cover aliases, explicit calls, and invariance", () => {
  const diagnostics = collectTypeDiagnostics(`
    fun addTen(ref value: Int): Void { value += 10; }
    Int score = 5;
    Float wider = 2.0;
    addTen(score);
    addTen(ref wider);
    on game.update(ref dt: Float) { }
    ref invalid = score;
  `, "main.flet");

  const codes = diagnostics.map((entry) => entry.code);
  assert.ok(codes.includes("FLET1233"));
  assert.ok(codes.includes("FLET1230"));
  assert.ok(codes.includes("FLET1229"));
  assert.ok(codes.includes("FLET1228"));
  assert.equal(codes.includes("FLET1232"), false);
});

test("compound member/index assignments and index ref targets are implemented", () => {
  const diagnostics = collectTypeDiagnostics(`
    class Counter { var value: Int = 0; }
    Counter counter = Counter();
    Sprite player = createSprite(0, 0);
    List<Int> items = [1, 2];
    Map values = {score: 3};
    fun mutate() {
      ref item = items[0];
      counter.value += 1;
      player.x -= 1;
      items[0] *= 2;
      values["score"] %= 2;
    }
  `, "main.flet");

  assert.deepEqual(diagnostics, []);
});

test("a mutable shadow does not inherit const diagnostics from an outer scope", () => {
  const diagnostics = collectTypeDiagnostics(`
    const Float speed = 240.0;
    fun accelerate(speed: Float) {
      speed = speed + 5;
    }
  `, "main.flet");

  assert.deepEqual(diagnostics, []);
});
