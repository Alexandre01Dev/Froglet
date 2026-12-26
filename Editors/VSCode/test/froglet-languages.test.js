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

test("a traversal or a filename with a separator never reaches the selector", () => {
  const hostile = answer();
  hostile.languages.push({ id: "evil", editorLanguage: "evil", analyzer: "declarative", match: { patterns: ["../../*"], filenames: ["a/b"] } });
  assert.equal(languages.extraLanguages(hostile).some((extra) => extra.id === "evil"), false);
});

const workspace = {
  workspace: { workspaceFolders: [
    { uri: { scheme: "file", fsPath: "/second" } },
  ] },
  RelativePattern: class {
    constructor(folder, pattern) { this.base = folder.uri.fsPath; this.pattern = pattern; }
  },
};

function projectAnswer() {
  return { languages: [
    { editorLanguage: "base", analyzer: "workbench", match: { extensions: [".t"] } },
    { editorLanguage: "archive", analyzer: "workbench", match: { patterns: ["Old/**/*.t", "Old/**/*.t"] } },
    { editorLanguage: "deeper", analyzer: "workbench", match: { patterns: ["Old/log/**/*.t"] } },
    { editorLanguage: "direct", analyzer: "workbench", match: { patterns: ["Old/log/*.t"] } },
    { editorLanguage: "special", analyzer: "workbench", match: { patterns: ["Old/log/top.t", "root.t"] } },
  ] };
}

test("project selectors are relative to local folders, ordered by specificity and stable across restarts", () => {
  const response = projectAnswer();
  const extras = languages.extraLanguages(response);
  response.languages.reverse();
  assert.ok(languages.sameExtras(extras, languages.extraLanguages(response)));
  assert.deepEqual(languages.selectorFor(extras), [], "no project without a root");
  const filters = languages.selectorFor(extras, workspace);
  const expected = ["Old/log/top.[tT]", "root.[tT]", "Old/log/*.[tT]", "Old/log/**/*.[tT]", "Old/**/*.[tT]", "**/*.[tT]"];
  assert.deepEqual(filters.map(filter => [filter.scheme, filter.pattern.base, filter.pattern.pattern]),
    expected.map(pattern => ["file", "/second", pattern]));
});

test("a merged language list cannot assign one project's paths to another root", () => {
  const extras = languages.extraLanguages({ languages: [...projectAnswer().languages, ...answer().languages] });
  const multi = { ...workspace, workspace: { workspaceFolders: [
    ...workspace.workspace.workspaceFolders, { uri: { scheme: "file", fsPath: "/work/[demo]" } },
  ] } };
  assert.deepEqual(languages.selectorFor(extras, multi), languages.selectorFor(languages.extraLanguages(answer())));
});

test("installed selectors stay scoped even when no extension fallback exists", () => {
  const patterns = ["inn.TALE", "rooms/**/*.tale", "a".repeat(511) + ".x"];
  const extras = languages.extraLanguages({ languages: [
    { editorLanguage: "tale", analyzer: "workbench", match: { extensions: [], patterns } },
  ] });
  assert.deepEqual(extras[0].patterns, []);
  assert.deepEqual(languages.selectorFor(extras, workspace).map(filter => filter.pattern.pattern),
    ["inn.[tT][aA][lL][eE]", "rooms/**/*.[tT][aA][lL][eE]"]);
});

test("exact, direct, nearest recursive, then extension under the root", { skip: !path.posix.matchesGlob }, () => {
  const filters = languages.selectorFor(languages.extraLanguages(projectAnswer()), workspace);
  const first = file => filters.find(({ pattern: { base, pattern } }) => {
    const relative = path.posix.relative(base, file);
    return !relative.startsWith("../") && path.posix.matchesGlob(relative, pattern);
  })?.pattern.pattern;
  assert.equal(first("/second/Old/log/top.T"), "Old/log/top.[tT]");
  assert.equal(first("/second/Old/log/other.t"), "Old/log/*.[tT]");
  assert.equal(first("/second/Old/log/deep/more/a.T"), "Old/log/**/*.[tT]");
  assert.equal(first("/second/Old/a.t"), "Old/**/*.[tT]");
  assert.equal(first("/second/root.t"), "root.[tT]");
  assert.equal(first("/second/sub/root.t"), "**/*.[tT]");
  assert.equal(first("/second/sub/Old/a.t"), "**/*.[tT]");
  assert.equal(first("/second-old/Old/log/top.t"), undefined);
  assert.equal(first("/second/../outside/root.t"), undefined);
});

test("only valid workbench selectors reach the fallback filters", () => {
  const patterns = ["../a.t", "x/../a.t", "x/./a.t", "/abs.t", "C:/bad.t", "x\\y.t", "x//*.t",
    "x/*/a.t", "x/**/a.t", "**/a.t", "x/a*.t", "x/*", "x/[ab].t", "x/{a,b}.t", "x/?.t",
    "x/\na.t", "x/*.flet", "x/abc.pad", "x/*.*", "x/", 42, null, "Old (2)/ok.t"];
  const extras = languages.extraLanguages({ languages: [{ editorLanguage: "safe", analyzer: "workbench", match: { patterns } }] });
  assert.deepEqual(extras[0].patterns, []);
  assert.deepEqual(extras[0].projectPatterns, ["Old (2)/ok.t"]);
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
