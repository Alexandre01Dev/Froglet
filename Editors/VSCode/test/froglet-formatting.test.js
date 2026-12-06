"use strict";

const assert = require("node:assert/strict");
const test = require("node:test");
const { indentationEdits } = require("../src/froglet-formatting");

test("formatter indents blocks, collection literals, and collection/range loops with four spaces", () => {
  const source = `for (item in values) {
print(item);
Map nested = {
frog: [
1,
2,
],
};
}
for (i in 10..0 step -2) {
print(i);
}
`;
  const expected = `for (item in values) {
    print(item);
    Map nested = {
        frog: [
            1,
            2,
        ],
    };
}
for (i in 10..0 step -2) {
    print(i);
}
`;

  assert.equal(applyEdits(source, indentationEdits(source)), expected);
});

test("formatter ignores structural characters inside strings and comments", () => {
  const source = `fun show() {
print("[{");
// ] }
/* [ */
print("done");
}
`;
  const expected = `fun show() {
    print("[{");
    // ] }
    /* [ */
    print("done");
}
`;

  assert.equal(applyEdits(source, indentationEdits(source)), expected);
});

test("formatter supports tabs and .fleti native type bodies", () => {
  const source = `native type List {
/// Docs.
native fun add(value: Any): Void;
}
`;
  const expected = `native type List {
\t/// Docs.
\tnative fun add(value: Any): Void;
}
`;

  assert.equal(applyEdits(source, indentationEdits(source, "\t")), expected);
});

test("formatter canonicalizes the accepted ref var alias spelling", () => {
  const source = "fun move() {\nref var x = player.x;\n}";
  const edits = indentationEdits(source);
  const formatted = applyEdits(source, edits);

  assert.equal(formatted, "fun move() {\n    ref x = player.x;\n}");
});

test("formatter canonicalizes ref var with a declared type too", () => {
  const source = "fun move() {\nref var x: Float = player.x;\nref var y:Float=player.y;\n}";
  const formatted = applyEdits(source, indentationEdits(source));

  assert.equal(formatted, "fun move() {\n    ref x: Float = player.x;\n    ref y:Float=player.y;\n}");
});

function applyEdits(source, edits) {
  let result = source;
  for (const edit of [...edits].reverse()) {
    result = result.slice(0, edit.start) + edit.newText + result.slice(edit.end);
  }
  return result;
}
