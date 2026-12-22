"use strict";

// The no-republish path (LILYFRAME_FLETX_MOSS_PLAN.md §4.4): what the client does with the server's froglet/languages
// answer. The answer here is the one froglet-lsp gives for test/fixtures/languages, whose .froglet/languages/toy
// package no extension knows; the C# test LanguageServerRegistryTests checks the server side of the same package.

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const generated = require("../src/generated-registry");
const languages = require("../src/froglet-languages");

const toy = JSON.parse(readFileSync(
  path.join(__dirname, "fixtures/languages/.froglet/languages/toy/language.json"), "utf8"));

/** The server's answer: the shipped registry, as the extension knows it, plus the toy package. */
function answer() {
  const legend = ["keyword", "string", "number", "operator", "function", "comment", "type", "class", "variable",
    "styleName", "designToken", "toyRune"];
  return {
    schemaVersion: 1,
    tokenTypes: legend,
    languages: [
      { id: "froglet", kind: "language", editorLanguage: "froglet", analyzer: "froglet", match: { extensions: [".flet"] }, semanticTokenTypes: [], source: "builtin" },
      { id: "froglet-web", kind: "variant", base: "froglet", editorLanguage: "froglet", analyzer: "froglet", match: { patterns: ["*.web.flet"] }, semanticTokenTypes: [], source: "builtin" },
      { id: "froglet-project", kind: "language", editorLanguage: "froglet-project", analyzer: "none", match: { filenames: ["froglet.fletproj"] }, semanticTokenTypes: [], source: "builtin" },
      { id: "moss", kind: "language", editorLanguage: "moss", analyzer: "moss", match: { extensions: [".moss"] }, semanticTokenTypes: [{ id: "styleName", superType: "class" }, { id: "designToken", superType: "variable" }], source: "builtin" },
      { id: toy.id, kind: toy.kind, displayName: toy.displayName, editorLanguage: toy.id, analyzer: toy.analyzer, match: toy.match, semanticTokenTypes: toy.semanticTokenTypes, source: "workspace" },
      { id: "draft", kind: "language", editorLanguage: "draft", analyzer: "none", match: { extensions: [".draft"] }, semanticTokenTypes: [], source: "workspace" },
    ],
    problems: [],
  };
}

test("the static selector is the generated one: every contributed language the server analyses", () => {
  const selector = languages.staticSelector();
  assert.deepEqual(selector.map((filter) => filter.language).sort(), ["dialogue", "fletx", "froglet", "froglet-interface", "froglet-project", "froglet-workbench", "moss"]);
  assert.ok(selector.every((filter) => filter.scheme === "file"));
  assert.deepEqual(generated.servedLanguages.slice().sort(), ["dialogue", "fletx", "froglet", "froglet-interface", "froglet-project", "froglet-workbench", "moss"]);
});

test("a language the server brought is claimed by its file patterns; known and unanalysed ones are not", () => {
  const extras = languages.extraLanguages(answer());

  assert.deepEqual(extras, [{ id: "toy", displayName: "Toy", patterns: ["**/*.toy", "**/*.toy.txt"] }]);
  assert.deepEqual(languages.selectorFor(extras), [
    { scheme: "file", pattern: "**/*.toy" },
    { scheme: "file", pattern: "**/*.toy.txt" },
  ]);
});

test("a pattern that would reach into folders never reaches the selector", () => {
  const hostile = answer();
  hostile.languages.push({ id: "evil", editorLanguage: "evil", analyzer: "declarative", match: { patterns: ["../../*"], filenames: ["a/b"] } });
  assert.equal(languages.extraLanguages(hostile).some((extra) => extra.id === "evil"), false);
});

test("the client restarts only when the reported languages changed", () => {
  const extras = languages.extraLanguages(answer());
  assert.equal(languages.sameExtras(extras, languages.extraLanguages(answer())), true);
  assert.equal(languages.sameExtras(extras, []), false);
  assert.equal(languages.sameExtras([], undefined), true);
});

test("a token type no theme knows is shown as its superType; standard and declared ones stay", () => {
  const result = answer();
  const map = languages.tokenTypeMap(result.tokenTypes, result);
  const index = (type) => result.tokenTypes.indexOf(type);

  assert.equal(map[index("toyRune")], index("keyword"));
  assert.equal(map[index("styleName")], index("styleName"), "declared in package.json: VS Code knows its superType");
  assert.equal(map[index("comment")], index("comment"));

  // when (toyRune) on line 0, then a comment: the toyRune becomes a keyword, the rest is untouched.
  const data = [0, 0, 4, index("toyRune"), 0, 0, 13, 11, index("comment"), 0];
  assert.deepEqual([...languages.remapTokenData(data, map)], [0, 0, 4, index("keyword"), 0, 0, 13, 11, index("comment"), 0]);
});

test("nothing is remapped when every type is known", () => {
  assert.equal(languages.tokenTypeMap(["keyword", "styleName"], answer()), null);
  assert.equal(languages.remapTokenData([1, 2, 3, 0, 0], null).length, 5);
});

test("package.json contributes what the generated registry says", () => {
  const packageJson = JSON.parse(readFileSync(path.join(__dirname, "../package.json"), "utf8"));
  assert.deepEqual(packageJson.contributes.languages.map((language) => language.id), generated.knownLanguages);
  assert.deepEqual(packageJson.contributes.semanticTokenTypes.map((type) => type.id),
    generated.tokenTypes.map((type) => type.id));
  const fletx = packageJson.contributes.grammars.find((grammar) => grammar.language === "fletx");
  assert.deepEqual(fletx.embeddedLanguages, { "meta.embedded.block.html": "html" });
  for (const id of generated.knownLanguages) {
    assert.ok(packageJson.activationEvents.includes(`onLanguage:${id}`), id);
  }
});

test("the files a program can name are watched, those of every language the compiler reads", () => {
  const model = readFileSync(path.join(__dirname, "../../../Tools/FletSelfHost/Foreign/ForeignModel.flet"), "utf8");
  const read = [...model.matchAll(/ForeignLanguage\(foreign\w+, "[^"]+", \[([^\]]+)\]\)/gu)]
    .flatMap((match) => [...match[1].matchAll(/"(\.\w+)"/gu)].map((extension) => extension[1]));
  assert.ok(read.length >= 6, `the extensions of ForeignModel.flet: ${read}`);
  const watched = languages.watchedFiles().slice("**/*.{".length, -1).split(",");
  for (const extension of [...read, ".html", ".htm", ".css", ".moss", ".dew", ".flet", ".fletx", ".pad"]) {
    assert.ok(watched.includes(extension.slice(1)), `${extension} is watched`);
  }
  assert.equal(new Set(watched).size, watched.length, "each once");
  // They are not this extension's to serve: clangd, pyright and the others go on answering for them.
  assert.equal(languages.staticSelector().some((filter) => ["c", "rust", "python", "html"].includes(filter.language)), false);
});
