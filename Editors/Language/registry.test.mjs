import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import test from "node:test";
import {
  createRegistry, jetbrainsGeneratedLanguages, loadRegistry, neovimFtdetect,
  validateManifest, vscodeLanguages
} from "./registry.mjs";

const directory = new URL("../Languages/", import.meta.url);
const schema = JSON.parse(await readFile(new URL("registry.schema.json", directory), "utf8"));
const manifest = {
  schemaVersion: 1, id: "calc", displayName: "Calculator", kind: "language",
  analyzer: "workbench", workbench: { grammar: "calc.fgram" }
};
const language = (id, patterns, extensions = []) =>
  validateManifest({ ...manifest, id, match: { patterns, extensions } });

test("the schema selects workbench rules only with an explicit analyzer", () => {
  assert.deepEqual(schema.if.required, ["analyzer"]);
  assert.equal(schema.if.properties.analyzer.const, "workbench");
  // The unconditional schema applies as well as the chosen branch.
  assert.equal(schema.properties.match.properties.extensions.maxItems, undefined);
  assert.equal(schema.then.properties.match.properties.extensions.maxItems, 64);
  assert.equal(schema.else.properties.match.properties.extensions.maxItems, 16);
  assert.equal(schema.then.properties.match.properties.patterns.$ref, "#/$defs/workbenchPatterns");
  const legacy = new RegExp(schema.else.properties.match.properties.patterns.items.pattern, "u");
  for (const pattern of ["*.web.flet", "prefix*suffix", "file.*"]) assert.match(pattern, legacy);
  for (const pattern of ["item.calc", "path/*.calc", "**/*.calc"]) assert.doesNotMatch(pattern, legacy);
});

test("workbench selectors keep literal case, normalize suffixes and deduplicate aliases", () => {
  const names = ["Data/Été (1)..v2.Calc", "Now.calc", "Old/*.CALC", "Old/**/*.calc", "**/*.X", "*.x"];
  const { match } = language("calc", names);
  assert.deepEqual(match.patterns, ["Data/Été (1)..v2.calc", "Now.calc", "Old/*.calc", "Old/**/*.calc", "*.x"]);
  assert.deepEqual(match.extensions, []);
  language("calc", Array.from({ length: 64 }, (_, i) => `${i}.calc`));
  language("calc", [], Array.from({ length: 64 }, (_, i) => `.x${i}`));
  language("calc", ["a".repeat(510) + ".x", "*._" + "x".repeat(63)]);
  assert.throws(() => language("calc", Array(65).fill("a.calc")), /64/);
  assert.throws(() => language("calc", [], Array(65).fill(".x")), /64/);
  for (const invalid of ["*.calc", null, {}, [5], [null], [["a.calc"]]]) {
    assert.throws(() => language("calc", invalid), /pattern/);
  }
});

test("reject unsafe paths, partial globs and invalid or reserved extensions", () => {
  for (const bad of [
    "../a.t", "./a.t", "x/../a.t", "x/./a.t", "/abs.t", "C:/bad.t", "x\\y.t", "x//*.t",
    "x/*/a.t", "x/**/a.t", "**/a.t", "x/a*.t", "x/*", "x/[ab].t", "x/{a,b}.t", "x/?.t",
    "x/\na.t", "a.t\n", "a\0.t", "*.FLET", "x/*.fLeTx", "a.fleti", "a.fletPROJ", "x/abc.pad",
    "x/*.*", "x/", "*.a-b", "*.9x", "*.two.parts", "*." + "t".repeat(65), "a".repeat(511) + ".x"
  ]) assert.throws(() => language("calc", [bad]), /invalid workbench pattern/, bad);
});

test("resolve against the consuming root only; static associations never publish scoped paths", () => {
  const registry = createRegistry([
    language("base", ["**/*.fallback"], [".t"]),
    language("direct", ["Old/*.t"]),
    language("recursive", ["Old/**/*.t", "Old/**/*.only"]),
    language("deep", ["Old/log/**/*.t"]),
    language("exact", ["Old/report.T", "one.only", "private/one.only"])
  ]);
  const resolve = file => registry.resolve(file, null, "/game")?.entry.id;
  assert.equal(resolve("/game/Old/report.t"), "exact");
  assert.equal(resolve("/game/Old/Report.T"), "direct");
  assert.equal(resolve("/game/Old/log/sub/test.T"), "deep");
  assert.equal(resolve("/game/Old/sub/test.t"), "recursive");
  assert.equal(resolve("/game/old/sub/test.t"), "base");
  assert.equal(resolve("/game/Old/test.only"), "recursive");
  assert.equal(resolve("/game/one.ONLY"), "exact");
  for (const file of ["/game/else.only", "/game/sub/one.only", "/game/Old2/report.only",
    "/game/../private/one.only", "/game-copy/private/one.only"]) assert.equal(resolve(file), undefined, file);
  assert.equal(registry.resolve("one.only"), null);
  assert.equal(registry.resolve("/game/private/one.only"), null);
  assert.equal(registry.resolve("/game-copy/one.only", "exact", "/game"), null);
  assert.equal(registry.resolve("any.FALLBACK").entry.id, "base");
  assert.deepEqual(vscodeLanguages(registry).flatMap(entry => entry.filenamePatterns ?? []), ["*.fallback"]);
  assert.doesNotMatch(jetbrainsGeneratedLanguages(registry), /Old|one\.only/);
  assert.doesNotMatch(neovimFtdetect(registry, { patterns: [] }), /Old|only/);
});

test("shipped languages and single-star variants retain their corpus results", async () => {
  const registry = await loadRegistry(fileURLToPath(directory));
  for (const entry of registry.entries) {
    const text = await readFile(new URL(`${entry.id}/corpus/expect.json`, directory), "utf8").catch(error => {
      if (error.code !== "ENOENT") throw error;
    });
    if (!text) continue;
    for (const [file, expected] of Object.entries(JSON.parse(text).files)) {
      const actual = registry.resolve(file);
      assert.equal(registry.editorLanguageOf(actual.entry), expected.editorLanguage, file);
      assert.deepEqual(actual.options, expected.options, file);
    }
  }
  const variant = { ...registry.find("froglet-web"), analyzer: undefined };
  for (const pattern of ["*.web.flet", "prefix*suffix"]) validateManifest({ ...variant, match: { patterns: [pattern] } });
  for (const pattern of ["path/*.t", "item.t", "**/*.t"]) {
    assert.throws(() => validateManifest({ ...variant, match: { patterns: [pattern] } }), /exactly one/);
  }
});
