"use strict";

const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const extensionRoot = path.resolve(__dirname, "..");

test("generated grammar covers every implemented keyword", () => {
  const metadata = JSON.parse(readFileSync(path.resolve(extensionRoot, "../Language/froglet-language.json"), "utf8"));
  const grammarText = readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8");

  for (const keyword of Object.values(metadata.keywords).flat()) {
    assert.match(grammarText, new RegExp(`\\b${keyword}\\b`, "u"));
  }
  for (const futureKeyword of metadata.futureKeywords) {
    assert.equal(grammarText.includes(`(?:${futureKeyword})`), false);
  }
});

test("language configuration has only implemented bracket pairs", () => {
  const configuration = JSON.parse(
    readFileSync(path.join(extensionRoot, "language-configuration.json"), "utf8")
  );
  assert.deepEqual(configuration.brackets, [["{", "}"], ["(", ")"]]);
});

test("generated grammar highlights annotations, null, colon, dot, and canonical types", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8")
  );
  const grammarText = JSON.stringify(grammar);

  assert.match(grammarText, /constant\.language\.null\.froglet/u);
  assert.match(grammarText, /punctuation\.separator\.type\.froglet/u);
  assert.match(grammarText, /punctuation\.accessor\.dot\.froglet/u);
  assert.match(grammarText, /support\.type\.froglet/u);
  assert.match(grammarText, /Sprite/u);
});

test("generated grammar highlights source module declarations and paths", () => {
  const grammar = JSON.parse(
    readFileSync(path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"), "utf8")
  );
  const grammarText = JSON.stringify(grammar);

  assert.match(grammarText, /keyword\.declaration\.import\.froglet/u);
  assert.match(grammarText, /keyword\.declaration\.froglet/u);
  assert.match(grammarText, /export\|import/u);
  assert.match(grammarText, /support\.function\.imported\.froglet/u);
  assert.match(grammarText, /constant\.language\.wildcard\.froglet/u);
  assert.match(grammarText, /punctuation\.section\.group\.begin\.froglet/u);
});

test("generated grammar highlights initial classes and this", () => {
  const grammarText = readFileSync(
    path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"),
    "utf8"
  );

  assert.match(grammarText, /keyword\.declaration\.class\.froglet/u);
  assert.match(grammarText, /entity\.name\.type\.class\.froglet/u);
  assert.match(grammarText, /variable\.language\.this\.froglet/u);
});

test("generated completion metadata contains exact types, members, globals, and diagnostics", () => {
  const language = require("../src/generated-language");
  const typeNames = language.types.map((type) => type.name);
  const stringMembers = language.typeMembers
    .filter((member) => member.type === "String")
    .map((member) => member.name);
  const spriteMembers = language.typeMembers
    .filter((member) => member.type === "Sprite")
    .map((member) => member.name);
  const diagnosticCodes = language.diagnostics.map((diagnostic) => diagnostic.code);

  assert.deepEqual(typeNames, ["Any", "Null", "Bool", "Int", "Float", "Number", "String", "Void", "Sprite"]);
  assert.deepEqual(stringMembers, [
    "length", "isEmpty", "contains", "startsWith", "endsWith", "indexOf",
    "substring", "replace", "trim", "toUpper", "toLower"
  ]);
  assert.deepEqual(spriteMembers, [
    "x", "y", "setPosition", "move", "setSize", "setColor", "setRotation", "setVisible", "destroy"
  ]);
  assert.ok(language.nativeSymbols.some((symbol) => symbol.name === "createSprite"));
  for (const code of [
    "FLET1105", "FLET1106", "FLET1107",
    "FLET1214", "FLET1215", "FLET1216", "FLET1217", "FLET1218",
    "FLET1301", "FLET1302", "FLET1303", "FLET1304", "FLET1305",
    "FLET1306", "FLET1307", "FLET1308", "FLET1309",
    "FLET1401", "FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1406",
    "FLET2005", "FLET2006", "FLET3004"
  ]) {
    assert.ok(diagnosticCodes.includes(code));
  }
  assert.equal(language.modules.resolutionBase, "entryDirectory");
  assert.equal(language.modules.supportsGroupedImports, true);
  assert.equal(language.modules.supportsWildcards, true);
  assert.equal(language.classes.entryModuleOnly, true);
  assert.equal(language.classes.identityEquality, true);
  assert.equal(language.classes.constructorArguments, false);
  assert.ok(language.nativeImportPaths.includes("core.createSprite"));
});
