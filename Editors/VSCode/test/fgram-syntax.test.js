const assert = require("node:assert/strict");
const test = require("node:test");
const syntax = require("../syntaxes/fgram.tmLanguage.json");

function firstMatch(text) {
    for (const { name, match } of syntax.patterns) {
        if (match && new RegExp(match).exec(text)?.index === 0) return name;
    }
}

test("grammar keys, checks and diagnostic annotations have dedicated scopes", () => {
    for (const word of ["kernel", "kernelApi", "layout", "indentation"]) {
        assert.equal(firstMatch(`${word} = `), "keyword.control.fgram");
    }
    assert.equal(firstMatch("checks {"), "keyword.control.fgram");
    assert.equal(firstMatch("numeric as number"), "keyword.control.fgram");
    assert.equal(firstMatch("@highlight(Member, value)"), "storage.modifier.fgram");
    assert.equal(firstMatch("@highlighted("), undefined);
    assert.equal(firstMatch("kernel.add("), undefined);
    assert.equal(firstMatch("checks("), "entity.name.function.fgram");
});
