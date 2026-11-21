"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const {
  isIntegerType,
  isNumericAssignable,
  isUnsignedIntegerType,
  numericLiteralFits,
  parseTypeReference,
  promoteNumericTypes,
  runtimeType,
  listElementType
} = require("../src/froglet-types");

test("numeric aliases and assignment compatibility mirror Froglet type facts", () => {
  assert.equal(isIntegerType("Int"), true);
  assert.equal(isUnsignedIntegerType("Byte"), true);
  assert.equal(isNumericAssignable("Int8", "UInt64"), true);
  assert.equal(isNumericAssignable("UInt32", "Float32"), true);
  assert.equal(isNumericAssignable("Float32", "Int64"), false);
  assert.equal(isNumericAssignable("Float64", "UInt8"), false);
});

test("numeric promotion uses minimum 32-bit arithmetic and safe mixed signed widths", () => {
  assert.equal(promoteNumericTypes("Int8", "Int16"), "Int32");
  assert.equal(promoteNumericTypes("UInt8", "UInt16"), "UInt32");
  assert.equal(promoteNumericTypes("Int32", "UInt32"), "Int64");
  assert.equal(promoteNumericTypes("Float32", "Int32"), "Float32");
  assert.equal(promoteNumericTypes("Float32", "Int64"), "Float64");
  assert.equal(promoteNumericTypes("Int64", "UInt64"), "Number");
});

test("literal range checks retain full UInt64 precision", () => {
  assert.equal(numericLiteralFits("255", "UInt8"), true);
  assert.equal(numericLiteralFits("256", "UInt8"), false);
  assert.equal(numericLiteralFits("-129", "Int8"), false);
  assert.equal(numericLiteralFits("18446744073709551615", "UInt64"), true);
  assert.equal(numericLiteralFits("18446744073709551616", "UInt64"), false);
});

test("nullable type references remain recursive and preserve list element nullability", () => {
  const tokens = [
    { kind: "identifier", text: "List" }, { kind: "punctuation", text: "<" },
    { kind: "identifier", text: "Int" }, { kind: "punctuation", text: "?" },
    { kind: "punctuation", text: ">" }, { kind: "punctuation", text: "?" }
  ];
  const parsed = parseTypeReference(tokens, 0);
  assert.equal(parsed.name, "List<Int?>?");
  assert.equal(parsed.invalid, false);
  assert.equal(runtimeType(parsed.name), "List");
  assert.equal(listElementType(parsed.name), "Int?");
  assert.equal(parseTypeReference([
    { kind: "identifier", text: "Null" }, { kind: "punctuation", text: "?" }
  ], 0).invalid, true);
});

test("collections are invariant, except a persistent collection's elements and values", () => {
  const { isTypeAssignable } = require("../src/froglet-types");
  assert.equal(isTypeAssignable("Set<Int>", "Set<Int>"), true);
  assert.equal(isTypeAssignable("Set<Int>", "Set<Number>"), false);
  assert.equal(isTypeAssignable("Set<Int>", "Deque<Int>"), false);
  assert.equal(isTypeAssignable("PersistentList<Int>", "PersistentList<Number>"), true);
  assert.equal(isTypeAssignable("PersistentList<Int>", "PersistentList<Float>"), false);
  assert.equal(isTypeAssignable("PersistentMap<String, Int>", "PersistentMap<String, Number>"), true);
  assert.equal(isTypeAssignable("PersistentMap<String, Int>", "PersistentMap<Any, Int>"), false);
  assert.equal(isTypeAssignable("PersistentList<Int>", "List<Int>"), false);
});
