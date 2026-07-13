import assert from "node:assert/strict";
import { mkdir, readFile, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const languageDirectory = path.dirname(fileURLToPath(import.meta.url));
const editorsDirectory = path.dirname(languageDirectory);
const metadataPath = path.join(languageDirectory, "froglet-language.json");
const checkOnly = process.argv.includes("--check");
const metadata = JSON.parse(await readFile(metadataPath, "utf8"));

validateMetadata(metadata);

const outputs = new Map([
  [
    path.join(editorsDirectory, "JetBrains/src/main/java/com/frogengine/froglet/generated/FrogletGeneratedSyntax.java"),
    generateJava(metadata)
  ],
  [
    path.join(editorsDirectory, "VSCode/language-configuration.json"),
    asJson(generateLanguageConfiguration(metadata))
  ],
  [
    path.join(editorsDirectory, "VSCode/syntaxes/froglet.tmLanguage.json"),
    asJson(generateTextMateGrammar(metadata))
  ],
  [
    path.join(editorsDirectory, "VSCode/src/generated-language.js"),
    generateJavaScript(metadata)
  ],
  [
    path.join(editorsDirectory, "VSCode/snippets/froglet.json"),
    asJson(generateSnippets(metadata))
  ]
]);

let hasDrift = false;
for (const [outputPath, expected] of outputs) {
  if (checkOnly) {
    let actual = "";
    try {
      actual = await readFile(outputPath, "utf8");
    } catch {
      // A missing generated file is reported as drift below.
    }

    if (actual !== expected) {
      console.error(`Generated file is stale: ${path.relative(editorsDirectory, outputPath)}`);
      hasDrift = true;
    }
  } else {
    await mkdir(path.dirname(outputPath), { recursive: true });
    await writeFile(outputPath, expected);
    console.log(`Generated ${path.relative(editorsDirectory, outputPath)}`);
  }
}

if (hasDrift) {
  process.exitCode = 1;
}

function validateMetadata(value) {
  assert.equal(value.schemaVersion, 4, "Unsupported metadata schema version.");
  assert.equal(value.id, "froglet");
  assert.deepEqual(value.extensions, [".flet"]);

  const implementedKeywords = Object.values(value.keywords).flat();
  assert.equal(new Set(implementedKeywords).size, implementedKeywords.length, "Implemented keywords must be unique.");
  for (const keyword of implementedKeywords) {
    assert.match(keyword, /^[A-Za-z_][A-Za-z0-9_]*$/u);
    assert.ok(!value.futureKeywords.includes(keyword), `${keyword} cannot be implemented and future syntax.`);
  }
  assert.ok(value.keywords.literals.includes("null"), "null must be an implemented literal keyword.");
  assert.ok(value.keywords.declaration.includes("import"), "import must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("export"), "export must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("class"), "class must be an implemented declaration keyword.");
  assert.deepEqual(value.keywords.context, ["this"]);
  assert.ok(value.punctuation.includes(":"), "Colon punctuation is required for type annotations.");

  assert.equal(value.modules.sourceExtension, ".flet");
  assert.equal(value.modules.resolutionBase, "entryDirectory");
  assert.equal(value.modules.privateByDefault, true);
  assert.deepEqual(value.modules.exportedDeclarations, ["function"]);
  assert.deepEqual(
    value.modules.importedFileTopLevels,
    ["import", "privateFunction", "exportedFunction"]
  );
  assert.equal(value.modules.supportsAliases, false);
  assert.equal(value.modules.supportsGroupedImports, true);
  assert.equal(value.modules.supportsWildcards, true);
  assert.equal(value.modules.supportsReExports, false);
  assert.equal(value.modules.supportsQualifiedCalls, false);

  assert.equal(value.classes.entryModuleOnly, true);
  assert.equal(value.classes.importable, false);
  assert.equal(value.classes.exportable, false);
  assert.equal(value.classes.constructorArguments, false);
  assert.equal(value.classes.constructorMayAllocate, true);
  assert.equal(value.classes.constructorRealTimeSafe, false);
  assert.deepEqual(value.classes.fieldDeclarations, ["var", "const"]);
  assert.equal(value.classes.fieldDefaults, "literal");
  assert.equal(value.classes.methods, true);
  assert.equal(value.classes.thisKeyword, "this");
  assert.equal(value.classes.staticMembers, false);
  assert.equal(value.classes.inheritance, false);
  assert.equal(value.classes.identityEquality, true);
  assert.equal(value.classes.stableIdentityHash, true);

  const typeNames = value.types.map((type) => type.name);
  assert.equal(new Set(typeNames).size, typeNames.length, "Type names must be unique.");
  assert.deepEqual(
    typeNames.filter((name) => name !== "Sprite").sort(),
    ["Any", "Bool", "Float", "Int", "Null", "Number", "String", "Void"],
    "Canonical built-in types must match Froglet."
  );
  assert.ok(typeNames.includes("Sprite"), "The Core Sprite native type is required.");

  const memberKeys = new Set();
  for (const member of value.typeMembers) {
    assert.ok(typeNames.includes(member.type), `Unknown member receiver type: ${member.type}`);
    assert.ok(typeNames.includes(member.returnType), `Unknown member return type: ${member.returnType}`);
    assert.ok(!memberKeys.has(`${member.type}.${member.name}`), `Duplicate member: ${member.type}.${member.name}`);
    memberKeys.add(`${member.type}.${member.name}`);
  }
  for (const symbol of value.nativeSymbols) {
    assert.ok(typeNames.includes(symbol.returnType), `Unknown native return type: ${symbol.returnType}`);
  }

  const diagnosticCodes = value.diagnostics.map((diagnostic) => diagnostic.code);
  assert.equal(new Set(diagnosticCodes).size, diagnosticCodes.length, "Diagnostic codes must be unique.");
  for (const requiredCode of [
    "FLET1105", "FLET1106", "FLET1107",
    "FLET1214", "FLET1215", "FLET1216", "FLET1217", "FLET1218",
    "FLET1301", "FLET1302", "FLET1303", "FLET1304", "FLET1305", "FLET1306", "FLET1307", "FLET1308", "FLET1309",
    "FLET1401", "FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1406",
    "FLET2005", "FLET2006", "FLET2401", "FLET2402", "FLET2403", "FLET3004"
  ]) {
    assert.ok(diagnosticCodes.includes(requiredCode), `Missing diagnostic metadata for ${requiredCode}.`);
  }

  const operators = Object.values(value.operators).flat();
  assert.ok(operators.length > 0, "At least one operator is required.");
  assert.ok(value.brackets.some(([open, close]) => open === "{" && close === "}"));
  assert.ok(value.brackets.some(([open, close]) => open === "(" && close === ")"));
}

function generateJava(value) {
  const declarations = value.keywords.declaration;
  const controls = value.keywords.control;
  const contexts = value.keywords.context;
  const literals = value.keywords.literals;
  const operators = [...new Set(Object.values(value.operators).flat())]
    .sort((left, right) => right.length - left.length || left.localeCompare(right));
  const nativeSymbols = value.nativeSymbols;
  const eventSymbols = value.eventSymbols;
  const types = value.types;
  const typeMembers = value.typeMembers;
  const diagnostics = value.diagnostics;
  const nativeImportPaths = nativeSymbols.map((symbol) => `${symbol.module}.${symbol.name}`);

  return `// Generated by Editors/Language/generate.mjs. Do not edit manually.\n` +
    `package com.frogengine.froglet.generated;\n\n` +
    `import java.util.List;\n` +
    `import java.util.Set;\n\n` +
    `public final class FrogletGeneratedSyntax {\n` +
    `    public static final Set<String> DECLARATION_KEYWORDS = ${javaSet(declarations)};\n` +
    `    public static final Set<String> CONTROL_KEYWORDS = ${javaSet(controls)};\n` +
    `    public static final Set<String> CONTEXT_KEYWORDS = ${javaSet(contexts)};\n` +
    `    public static final Set<String> LITERAL_KEYWORDS = ${javaSet(literals)};\n` +
    `    public static final Set<String> KEYWORDS = ` +
    `${javaSet([...declarations, ...controls, ...contexts, ...literals])};\n` +
    `    public static final List<String> OPERATORS = ${javaList(operators)};\n` +
    `    public static final Set<String> TYPE_NAMES = ${javaSet(types.map((type) => type.name))};\n` +
    `    public static final List<String> NATIVE_IMPORT_PATHS = ${javaList(nativeImportPaths)};\n` +
    `    public static final ModuleSystem MODULES = new ModuleSystem(\n` +
    `        ${javaString(value.modules.sourceExtension)},\n` +
    `        ${javaString(value.modules.resolutionBase)},\n` +
    `        ${value.modules.privateByDefault},\n` +
    `        ${javaList(value.modules.exportedDeclarations)},\n` +
    `        ${javaList(value.modules.importedFileTopLevels)},\n` +
    `        ${value.modules.supportsAliases},\n` +
    `        ${value.modules.supportsGroupedImports},\n` +
    `        ${value.modules.supportsWildcards},\n` +
    `        ${value.modules.supportsReExports},\n` +
    `        ${value.modules.supportsQualifiedCalls}\n` +
    `    );\n` +
    `    public static final ClassSystem CLASSES = new ClassSystem(\n` +
    `        ${value.classes.entryModuleOnly},\n` +
    `        ${value.classes.importable},\n` +
    `        ${value.classes.exportable},\n` +
    `        ${value.classes.constructorArguments},\n` +
    `        ${value.classes.constructorMayAllocate},\n` +
    `        ${value.classes.constructorRealTimeSafe},\n` +
    `        ${javaList(value.classes.fieldDeclarations)},\n` +
    `        ${javaString(value.classes.fieldDefaults)},\n` +
    `        ${value.classes.methods},\n` +
    `        ${javaString(value.classes.thisKeyword)},\n` +
    `        ${value.classes.staticMembers},\n` +
    `        ${value.classes.inheritance},\n` +
    `        ${value.classes.identityEquality},\n` +
    `        ${value.classes.stableIdentityHash}\n` +
    `    );\n` +
    `    public static final List<TypeInfo> TYPES = List.of(\n` +
    types.map((type) =>
      `        new TypeInfo(${javaString(type.name)}, ${javaString(type.kind)}, ` +
      `${javaString(type.documentation)})`).join(",\n") + `\n    );\n\n` +
    `    public static final List<NativeSymbol> NATIVE_SYMBOLS = List.of(\n` +
    nativeSymbols.map((symbol) =>
      `        new NativeSymbol(\n` +
      `            ${javaString(symbol.name)},\n` +
      `            ${javaString(symbol.module)},\n` +
      `            ${javaString(symbol.signature)},\n` +
      `            ${javaString(symbol.returnType)},\n` +
      `            ${symbol.realTimeSafe},\n` +
      `            ${symbol.mayAllocate},\n` +
      `            ${javaString(symbol.documentation)}\n` +
      `        )`).join(",\n") + `\n    );\n\n` +
    `    public static final List<EventSymbol> EVENT_SYMBOLS = List.of(\n` +
    eventSymbols.map((symbol) =>
      `        new EventSymbol(\n` +
      `            ${javaString(symbol.name)},\n` +
      `            ${javaString(symbol.signature)},\n` +
      `            ${javaParameterList(symbol.parameters)},\n` +
      `            ${symbol.realTime},\n` +
      `            ${javaString(symbol.documentation)}\n` +
      `        )`).join(",\n") + `\n    );\n\n` +
    `    public static final List<TypeMember> TYPE_MEMBERS = List.of(\n` +
    typeMembers.map((member) =>
      `        new TypeMember(\n` +
      `            ${javaString(member.type)},\n` +
      `            ${javaString(member.name)},\n` +
      `            ${javaString(member.kind)},\n` +
      `            ${javaString(member.signature)},\n` +
      `            ${javaString(member.returnType)},\n` +
      `            ${member.realTimeSafe},\n` +
      `            ${member.mayAllocate},\n` +
      `            ${javaString(member.documentation)}\n` +
      `        )`).join(",\n") + `\n    );\n\n` +
    `    public static final List<DiagnosticInfo> DIAGNOSTICS = List.of(\n` +
    diagnostics.map((diagnostic) =>
      `        new DiagnosticInfo(${javaString(diagnostic.code)}, ${javaString(diagnostic.summary)})`)
      .join(",\n") + `\n    );\n\n` +
    `    private FrogletGeneratedSyntax() {\n` +
    `    }\n\n` +
    `    public record TypeInfo(String name, String kind, String documentation) {\n` +
    `    }\n` +
    `\n    public record NativeSymbol(\n` +
    `        String name,\n` +
    `        String module,\n` +
    `        String signature,\n` +
    `        String returnType,\n` +
    `        boolean realTimeSafe,\n` +
    `        boolean mayAllocate,\n` +
    `        String documentation\n` +
    `    ) {\n` +
    `        public String qualifiedName() {\n` +
    `            return module + "." + name;\n` +
    `        }\n` +
    `    }\n` +
    `\n    public record EventSymbol(\n` +
    `        String name,\n` +
    `        String signature,\n` +
    `        List<Parameter> parameters,\n` +
    `        boolean realTime,\n` +
    `        String documentation\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record Parameter(String name, String type, boolean optional) {\n` +
    `    }\n` +
    `\n    public record TypeMember(\n` +
    `        String type,\n` +
    `        String name,\n` +
    `        String kind,\n` +
    `        String signature,\n` +
    `        String returnType,\n` +
    `        boolean realTimeSafe,\n` +
    `        boolean mayAllocate,\n` +
    `        String documentation\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record DiagnosticInfo(String code, String summary) {\n` +
    `    }\n` +
    `\n    public record ModuleSystem(\n` +
    `        String sourceExtension,\n` +
    `        String resolutionBase,\n` +
    `        boolean privateByDefault,\n` +
    `        List<String> exportedDeclarations,\n` +
    `        List<String> importedFileTopLevels,\n` +
    `        boolean supportsAliases,\n` +
    `        boolean supportsGroupedImports,\n` +
    `        boolean supportsWildcards,\n` +
    `        boolean supportsReExports,\n` +
    `        boolean supportsQualifiedCalls\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record ClassSystem(\n` +
    `        boolean entryModuleOnly,\n` +
    `        boolean importable,\n` +
    `        boolean exportable,\n` +
    `        boolean constructorArguments,\n` +
    `        boolean constructorMayAllocate,\n` +
    `        boolean constructorRealTimeSafe,\n` +
    `        List<String> fieldDeclarations,\n` +
    `        String fieldDefaults,\n` +
    `        boolean methods,\n` +
    `        String thisKeyword,\n` +
    `        boolean staticMembers,\n` +
    `        boolean inheritance,\n` +
    `        boolean identityEquality,\n` +
    `        boolean stableIdentityHash\n` +
    `    ) {\n` +
    `    }\n` +
    `}\n`;
}

function generateLanguageConfiguration(value) {
  return {
    comments: {
      lineComment: value.comments.line,
      blockComment: value.comments.block
    },
    brackets: value.brackets,
    autoClosingPairs: [
      ...value.brackets.map(([open, close]) => ({ open, close })),
      { open: "\"", close: "\"", notIn: ["string", "comment"] }
    ],
    surroundingPairs: [
      ...value.brackets.map(([open, close]) => ({ open, close })),
      { open: "\"", close: "\"" }
    ],
    indentationRules: {
      increaseIndentPattern: "^.*\\{[^}]*$",
      decreaseIndentPattern: "^\\s*\\}"
    }
  };
}

function generateTextMateGrammar(value) {
  const declarationKeywords = regexAlternation(value.keywords.declaration);
  const controlKeywords = regexAlternation(value.keywords.control);
  const contextKeywords = regexAlternation(value.keywords.context);
  const booleanKeywords = regexAlternation(value.keywords.literals.filter((keyword) => keyword !== "null"));
  const operators = regexAlternation([...new Set(Object.values(value.operators).flat())]);
  const nativeSymbolNames = regexAlternation(value.nativeSymbols.map((symbol) => symbol.name));
  const typeNames = regexAlternation(value.types.map((type) => type.name));

  return {
    $schema: "https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json",
    name: value.displayName,
    scopeName: "source.froglet",
    fileTypes: value.extensions.map((extension) => extension.slice(1)),
    patterns: [
      { include: "#comments" },
      { include: "#strings" },
      { include: "#numbers" },
      { include: "#importDeclaration" },
      { include: "#classDeclaration" },
      { include: "#functionDeclaration" },
      { include: "#knownTypeReference" },
      { include: "#typeReference" },
      { name: "keyword.declaration.froglet", match: `\\b(?:${declarationKeywords})\\b` },
      { name: "keyword.control.froglet", match: `\\b(?:${controlKeywords})\\b` },
      { name: "variable.language.this.froglet", match: `\\b(?:${contextKeywords})\\b` },
      { name: "constant.language.boolean.froglet", match: `\\b(?:${booleanKeywords})\\b` },
      { name: "constant.language.null.froglet", match: "\\bnull\\b" },
      { name: "keyword.operator.froglet", match: operators },
      { name: "punctuation.separator.froglet", match: "[,;:]" },
      { name: "punctuation.accessor.dot.froglet", match: "\\." },
      { name: "punctuation.section.group.froglet", match: "[(){}]" },
      { name: "support.function.builtin.froglet", match: `\\b(?:${nativeSymbolNames})(?=\\s*\\()` },
      {
        name: "entity.name.function.call.froglet",
        match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?=\\s*\\()"
      }
    ],
    repository: {
      comments: {
        patterns: [
          { name: "comment.line.double-slash.froglet", begin: "//", end: "$" },
          { name: "comment.block.froglet", begin: "/\\*", end: "\\*/" }
        ]
      },
      strings: {
        name: "string.quoted.double.froglet",
        begin: "\"",
        end: "\"|$",
        patterns: [
          { name: "constant.character.escape.froglet", match: "\\\\(?:[nrt\"\\\\])" },
          { name: "invalid.illegal.escape.froglet", match: "\\\\." }
        ]
      },
      numbers: {
        name: "constant.numeric.froglet",
        match: "(?<![\\p{L}\\p{Nd}_])\\p{Nd}+(?:\\.\\p{Nd}+)?(?![\\p{L}\\p{Nd}_])"
      },
      importDeclaration: {
        begin: "\\b(import)\\b",
        beginCaptures: {
          "1": { name: "keyword.declaration.import.froglet" }
        },
        end: "(?=;|$)",
        patterns: [
          { include: "#comments" },
          {
            name: "entity.name.namespace.froglet",
            match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?=\\s*\\.)"
          },
          {
            name: "support.function.imported.froglet",
            match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?=\\s*(?://|/\\*|;|$))"
          },
          {
            match: "([,{])(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)(?=\\s*(?:,|}))",
            captures: {
              "1": { name: "punctuation.section.import.froglet" },
              "3": { name: "support.function.imported.froglet" }
            }
          },
          { name: "constant.language.wildcard.froglet", match: "\\*" },
          { name: "punctuation.section.import.froglet", match: "[{}]" },
          { name: "punctuation.separator.import.froglet", match: "," },
          { name: "punctuation.accessor.dot.froglet", match: "\\." }
        ]
      },
      classDeclaration: {
        begin: "\\b(class)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        beginCaptures: {
          "1": { name: "keyword.declaration.class.froglet" },
          "2": { name: "entity.name.type.class.froglet" }
        },
        end: "(?=\\{)"
      },
      functionDeclaration: {
        begin: "\\b(fun)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        beginCaptures: {
          "1": { name: "keyword.declaration.function.froglet" },
          "2": { name: "entity.name.function.froglet" }
        },
        end: "(?=\\()"
      },
      knownTypeReference: {
        match: `(:)(\\s*)(${typeNames})\\b`,
        captures: {
          "1": { name: "punctuation.separator.type.froglet" },
          "3": { name: "support.type.froglet" }
        }
      },
      typeReference: {
        match: "(:)(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        captures: {
          "1": { name: "punctuation.separator.type.froglet" },
          "3": { name: "entity.name.type.froglet" }
        }
      }
    }
  };
}

function generateJavaScript(value) {
  const generated = {
    keywords: value.keywords,
    modules: value.modules,
    classes: value.classes,
    nativeImportPaths: value.nativeSymbols.map((symbol) => `${symbol.module}.${symbol.name}`),
    nativeSymbols: value.nativeSymbols,
    eventSymbols: value.eventSymbols,
    types: value.types,
    typeMembers: value.typeMembers,
    diagnostics: value.diagnostics,
    snippets: value.snippets
  };
  return `// Generated by Editors/Language/generate.mjs. Do not edit manually.\n` +
    `"use strict";\n\nmodule.exports = ${JSON.stringify(generated, null, 2)};\n`;
}

function generateSnippets(value) {
  return Object.fromEntries(value.snippets.map((snippet) => [
    snippet.detail,
    {
      prefix: snippet.label,
      body: snippet.insertText.split("\n"),
      description: snippet.detail
    }
  ]));
}

function javaSet(values) {
  return javaCollection("Set", values);
}

function javaList(values) {
  return javaCollection("List", values);
}

function javaCollection(type, values) {
  if (values.length <= 4) {
    return `${type}.of(${values.map(javaString).join(", ")})`;
  }
  return `${type}.of(\n        ${values.map(javaString).join(",\n        ")}\n    )`;
}

function javaString(value) {
  return JSON.stringify(value);
}

function javaParameterList(parameters) {
  if (parameters.length === 0) {
    return "List.of()";
  }
  const values = parameters.map((parameter) =>
    `new Parameter(${javaString(parameter.name)}, ${javaString(parameter.type)}, ${parameter.optional ?? false})`
  );
  return `List.of(${values.join(", ")})`;
}

function regexAlternation(values) {
  return [...values]
    .sort((left, right) => right.length - left.length || left.localeCompare(right))
    .map((entry) => entry.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&"))
    .join("|");
}

function asJson(value) {
  return `${JSON.stringify(value, null, 2)}\n`;
}
