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

test("mutable compound assignment is marked unsupported until the compiler implements it", () => {
  const diagnostics = collectTypeDiagnostics("var speed = 1; speed += 5;", "main.flet");

  assert.deepEqual(diagnostics.map((entry) => entry.code), ["FLET1102"]);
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
