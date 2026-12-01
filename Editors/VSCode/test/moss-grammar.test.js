"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const root = path.resolve(__dirname, "..");
const readJson = (file) => JSON.parse(readFileSync(path.join(root, file), "utf8"));
const manifest = readJson("package.json");
const grammar = readJson("syntaxes/moss.tmLanguage.json");
const config = readJson("moss-language-configuration.json");

function typedRule(name) {
  return grammar.repository.typedContent.patterns.find((rule) => rule.name === name);
}

test("MOSS is a separate language without changing Froglet associations", () => {
  const languages = manifest.contributes.languages;
  assert.deepEqual(languages.find((entry) => entry.id === "moss").extensions, [".moss"]);
  assert.deepEqual(languages.find((entry) => entry.id === "froglet").extensions, [".flet"]);
  assert.equal(languages.filter((entry) => entry.extensions?.includes(".moss")).length, 1);
  assert.ok(manifest.contributes.grammars.some((entry) => entry.language === "moss" &&
    entry.scopeName === grammar.scopeName && entry.path === "./syntaxes/moss.tmLanguage.json"));
  assert.ok(manifest.contributes.grammars.some((entry) => entry.language === "froglet" &&
    entry.scopeName === "source.froglet"));
  assert.deepEqual(config.comments.blockComment, ["/*", "*/"]);
  assert.deepEqual(config.brackets, [["{", "}"], ["(", ")"], ["[", "]"]]);
});

test("typed declaration shapes are recognized without mistaking CSS functions for declarations", () => {
  const pattern = new RegExp(grammar.repository.typedBlock.begin, "u");
  for (const example of ["tokens {", "breakpoints {", "style page {", "style card extends page {"]) {
    assert.match(example, pattern);
  }
  for (const css of [
    "style()", "tokens()", ".card:hover {", "@media (min-width: 20rem) {",
    "@layer components;", "@container card (width > 20rem) {", "a { color: red }",
    "--gap: 1rem;", "background: url(https://example.test/a.png);"
  ]) {
    assert.doesNotMatch(css, pattern);
  }
  assert.ok(grammar.patterns.some((entry) => entry.include === "source.css"));
  assert.ok(grammar.repository.typedContent.patterns.some((entry) =>
    entry.name === "meta.block.nested.moss" && entry.patterns[0].include === "#typedContent"));
});

test("typed rules cover comments, values, conditions and nested style references", () => {
  const matches = (scope, sample) => assert.match(sample, new RegExp(typedRule(scope).match, "u"));
  matches("keyword.control.at-rule.moss", "@compact {");
  matches("entity.other.attribute-name.pseudo-class.moss", ":hover {");
  matches("support.type.property-name.moss", "font-family: Inter");
  matches("constant.other.color.moss", "#EDEDF2");
  for (const value of ["16px", "140ms", "50%", "1.5rem", "2fr"]) {
    matches("constant.numeric.moss", value);
  }
  matches("variable.other.token.moss", "space.md");
  matches("comment.line.double-slash.moss", "// typed comment");
  assert.equal(typedRule("comment.block.moss").begin, "/\\*");
  assert.ok(typedRule("string.quoted.double.moss"));
});

test("MOSS fallback includes CSS but does not inject into the explicitly selected CSS language", () => {
  assert.equal(grammar.scopeName, "source.moss");
  assert.equal(JSON.stringify(grammar).includes("source.froglet"), false);
  // froglet-lsp analyses MOSS now (LilyFrame's compiler, Editors/Languages/moss): a .moss file starts the client.
  assert.equal(manifest.activationEvents.includes("onLanguage:moss"), true);
  assert.ok(manifest.contributes.grammars.find((entry) => entry.language === "moss"));
  // Fallback is only inside source.moss; it is not an injection into CSS mode.
  assert.equal(grammar.patterns.at(-1).include, "source.css");
  assert.equal(manifest.contributes.grammars.some((entry) =>
    entry.language === "css" || entry.injectTo?.includes("source.css")), false);
  assert.equal(manifest.contributes.languages.some((entry) => entry.id === "css"), false);
});
