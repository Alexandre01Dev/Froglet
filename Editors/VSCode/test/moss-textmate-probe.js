"use strict";

// Run with VS Code's Electron in node mode. The test wrapper supplies its installation root.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const appRoot = process.argv[2];
const extensionRoot = path.resolve(__dirname, "..");
const modules = path.join(appRoot, "node_modules.asar");
const textmate = require(path.join(modules, "vscode-textmate"));
const oniguruma = require(path.join(modules, "vscode-oniguruma"));

async function run() {
  const wasm = fs.readFileSync(path.join(appRoot, "node_modules.asar.unpacked/vscode-oniguruma/release/onig.wasm"));
  await oniguruma.loadWASM(wasm);
  const files = {
    "source.moss": path.join(extensionRoot, "syntaxes/moss.tmLanguage.json"),
    "source.froglet": path.join(extensionRoot, "syntaxes/froglet.tmLanguage.json"),
    "source.css": path.join(appRoot, "extensions/css/syntaxes/css.tmLanguage.json")
  };
  const registry = new textmate.Registry({
    onigLib: Promise.resolve({
      createOnigScanner: (patterns) => new oniguruma.OnigScanner(patterns),
      createOnigString: (source) => new oniguruma.OnigString(source)
    }),
    loadGrammar: async (scope) => files[scope]
      ? textmate.parseRawGrammar(fs.readFileSync(files[scope], "utf8"), files[scope])
      : null
  });
  const scopeAt = (grammar, line, needle) => {
    const offset = line.indexOf(needle);
    assert.notEqual(offset, -1, needle);
    const token = grammar.tokenizeLine(line, textmate.INITIAL).tokens.find(
      (entry) => entry.startIndex <= offset && offset < entry.endIndex
    );
    assert.ok(token, `${needle}: ${line}`);
    return token.scopes;
  };
  const css = await registry.loadGrammar("source.css");
  const moss = await registry.loadGrammar("source.moss");
  const froglet = await registry.loadGrammar("source.froglet");
  assert.ok(css && moss && froglet);

  // These identical bytes are ambiguous. Explicit MOSS highlighting treats them as typed headers.
  for (const [line, keyword] of [
    ["style card { color:red }", "style"], ["tokens {}", "tokens"], ["breakpoints {}", "breakpoints"]
  ]) {
    assert.ok(scopeAt(moss, line, keyword).includes("keyword.declaration.moss"));
    assert.ok(scopeAt(css, line, keyword).every((scope) => !scope.includes("moss")));
  }
  assert.ok(scopeAt(moss, "style card { // typed", "//").includes("comment.line.double-slash.moss"));

  // In CSS mode the extension's source.moss grammar is not involved, including URLs and strings.
  for (const [line, needle] of [
    ["style card { background: url( //cdn.example.test/a.svg); }", "//cdn"],
    ["style card { content: \"// string\"; }", "// string"],
    [":root { --raw: alpha // beta; }", "// beta"]
  ]) {
    const scopes = scopeAt(css, line, needle);
    assert.ok(scopes.every((scope) => !scope.includes("moss") && !scope.startsWith("comment.")),
      `${needle} was ${scopes.join(" ")}`);
  }
  assert.ok(scopeAt(froglet, "class Example {", "class").includes("keyword.declaration.class.froglet"));
}

run().catch((error) => { console.error(error); process.exitCode = 1; });
