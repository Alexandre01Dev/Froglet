import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

const languageDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(languageDirectory, "../..");
const metadata = JSON.parse(await readFile(path.join(languageDirectory, "froglet-language.json"), "utf8"));
const syntaxFacts = await readFile(path.join(repositoryRoot, "Froglet/Syntax/SyntaxFacts.cs"), "utf8");
const syntaxKind = await readFile(path.join(repositoryRoot, "Froglet/Syntax/SyntaxKind.cs"), "utf8");
const syntaxNodes = await readFile(path.join(repositoryRoot, "Froglet/Syntax/SyntaxNodes.cs"), "utf8");
const standardLibrary = await readFile(
  path.join(repositoryRoot, "Froglet/StandardLibrary/StandardFletModule.cs"),
  "utf8"
);
const eventNames = await readFile(path.join(repositoryRoot, "Froglet/Hosting/FletEventNames.cs"), "utf8");
const typeFacts = await readFile(path.join(repositoryRoot, "Froglet/Runtime/FletTypeFacts.cs"), "utf8");
const coreModule = await readFile(
  path.join(repositoryRoot, "Core/Scripting/FrogletBindings/CoreFletModule.cs"),
  "utf8"
);
const compiler = await readFile(path.join(repositoryRoot, "Froglet/Compilation/BytecodeCompiler.cs"), "utf8");
const parser = await readFile(path.join(repositoryRoot, "Froglet/Parsing/Parser.cs"), "utf8");
const sourceModuleGraph = await readFile(
  path.join(repositoryRoot, "Froglet/Compilation/SourceModuleGraph.cs"),
  "utf8"
);
const virtualMachine = await readFile(
  path.join(repositoryRoot, "Froglet/Runtime/FletVirtualMachine.cs"),
  "utf8"
);
const generatedJava = await readFile(
  path.join(
    repositoryRoot,
    "Editors/JetBrains/src/main/java/com/frogengine/froglet/generated/FrogletGeneratedSyntax.java"
  ),
  "utf8"
);
const textMateGrammar = JSON.parse(await readFile(
  path.join(repositoryRoot, "Editors/VSCode/syntaxes/froglet.tmLanguage.json"),
  "utf8"
));

const implementedKeywords = Object.values(metadata.keywords).flat().sort();
const compilerKeywords = [...syntaxFacts.matchAll(/"([A-Za-z_][A-Za-z0-9_]*)"\s*=>\s*SyntaxKind\.\w+Keyword/gu)]
  .map((match) => match[1])
  .sort();
assert.deepEqual(implementedKeywords, compilerKeywords, "Shared keyword metadata drifted from SyntaxFacts.cs.");

for (const keyword of implementedKeywords) {
  const kindName = `${keyword[0].toUpperCase()}${keyword.slice(1)}Keyword`;
  assert.match(syntaxKind, new RegExp(`\\b${kindName}\\b`, "u"));
}

assert.match(syntaxKind, /\bColonToken\b/u);
assert.ok(metadata.punctuation.includes(":"), "ColonToken must be represented in editor punctuation.");
assert.ok(implementedKeywords.includes("null"), "null must be an implemented source literal.");
assert.ok(implementedKeywords.includes("import"), "import must be an implemented source declaration.");
assert.ok(implementedKeywords.includes("export"), "export must be an implemented source declaration.");
assert.equal(metadata.modules.sourceExtension, ".flet");
assert.equal(metadata.modules.resolutionBase, "entryDirectory");
assert.equal(metadata.modules.privateByDefault, true);
assert.equal(metadata.modules.supportsGroupedImports, true);
assert.equal(metadata.modules.supportsWildcards, true);
assert.deepEqual(
  metadata.modules.importedFileTopLevels,
  ["import", "privateFunction", "exportedFunction"]
);
assert.match(syntaxKind, /\bImportDeclaration\b/u);
assert.match(syntaxKind, /\bExportDeclaration\b/u);
assert.match(syntaxNodes, /class ImportDeclarationSyntax/u);
assert.match(syntaxNodes, /class ExportDeclarationSyntax/u);
assert.match(syntaxNodes, /public string QualifiedName/u);
assert.match(syntaxNodes, /public string ImportedName/u);
assert.match(syntaxNodes, /public string ModuleQualifiedName/u);
assert.match(syntaxNodes, /public IReadOnlyList<SyntaxToken> ImportedNames/u);
assert.match(syntaxNodes, /public bool IsGrouped/u);
assert.match(syntaxNodes, /public bool IsWildcard/u);

assert.equal(metadata.classes.entryModuleOnly, true);
assert.equal(metadata.classes.importable, false);
assert.equal(metadata.classes.exportable, false);
assert.equal(metadata.classes.constructorArguments, false);
assert.equal(metadata.classes.constructorMayAllocate, true);
assert.equal(metadata.classes.constructorRealTimeSafe, false);
assert.deepEqual(metadata.classes.fieldDeclarations, ["var", "const"]);
assert.equal(metadata.classes.fieldDefaults, "literal");
assert.equal(metadata.classes.thisKeyword, "this");
assert.equal(metadata.classes.identityEquality, true);
assert.equal(metadata.classes.stableIdentityHash, true);
assert.match(syntaxKind, /\bClassDeclaration\b/u);
assert.match(syntaxKind, /\bMemberAssignmentExpression\b/u);
assert.match(syntaxNodes, /class ClassDeclarationSyntax/u);
assert.match(syntaxNodes, /class MemberAssignmentExpressionSyntax/u);

const runtimeBuiltInTypes = [...typeFacts.matchAll(/public const string \w+ = "([A-Za-z_][A-Za-z0-9_]*)";/gu)]
  .map((match) => match[1])
  .sort();
const editorBuiltInTypes = metadata.types
  .filter((type) => type.kind === "builtin")
  .map((type) => type.name)
  .sort();
assert.deepEqual(editorBuiltInTypes, runtimeBuiltInTypes, "Built-in type metadata drifted from FletTypeFacts.cs.");
assert.ok(metadata.types.some((type) => type.name === "Sprite" && type.kind === "native"));

const nativeNames = metadata.nativeSymbols
  .filter((symbol) => symbol.module === "std")
  .map((symbol) => symbol.name)
  .sort();
const standardNativeNames = [...standardLibrary.matchAll(/module\.NativeFunction\(\s*"([A-Za-z_][A-Za-z0-9_]*)"/gu)]
  .map((match) => match[1])
  .sort();
assert.deepEqual(nativeNames, standardNativeNames, "Native completion metadata drifted from the standard library.");

const coreNativeNames = metadata.nativeSymbols
  .filter((symbol) => symbol.module === "core")
  .map((symbol) => symbol.name)
  .sort();
const registeredCoreNames = [...coreModule.matchAll(
  /module\.NativeFunction\(\s*"([A-Za-z_][A-Za-z0-9_]*)"/gu
)]
  .map((match) => match[1])
  .sort();
assert.deepEqual(coreNativeNames, registeredCoreNames, "Core global completion metadata drifted from CoreFletModule.");

const nativeImportPaths = metadata.nativeSymbols.map((symbol) => `${symbol.module}.${symbol.name}`);
assert.equal(new Set(nativeImportPaths).size, nativeImportPaths.length, "Native import paths must be unique.");
assert.ok(nativeImportPaths.includes("std.print"));
assert.ok(nativeImportPaths.includes("core.createSprite"));
assert.match(
  metadata.nativeSymbols.find((symbol) => symbol.name === "createSprite").signature,
  /null before layer/u
);
assert.match(generatedJava, /new Parameter\("dt", "Float", false\)/u);
assert.match(generatedJava, /List<Parameter> parameters/u);
assert.match(generatedJava, /CONTEXT_KEYWORDS/u);
assert.match(generatedJava, /ClassSystem CLASSES/u);
assert.ok(
  textMateGrammar.repository.importDeclaration.patterns.some((pattern) => pattern.include === "#comments"),
  "Import highlighting must preserve comments before newline or semicolon terminators."
);
assert.ok(
  textMateGrammar.repository.importDeclaration.patterns.some(
    (pattern) => pattern.name === "constant.language.wildcard.froglet"
  )
);
assert.ok(textMateGrammar.repository.classDeclaration);
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.name === "variable.language.this.froglet"));

const editorStringMembers = metadata.typeMembers
  .filter((member) => member.type === "String")
  .map((member) => member.name)
  .sort();
const registeredStringMembers = [...standardLibrary.matchAll(
  /module\.Native(?:Property|Method)\(FletTypeFacts\.String,\s*"([A-Za-z_][A-Za-z0-9_]*)"/gu
)].map((match) => match[1]).sort();
assert.deepEqual(
  editorStringMembers,
  registeredStringMembers,
  "String member metadata drifted from the standard library."
);

const editorSpriteMembers = metadata.typeMembers
  .filter((member) => member.type === "Sprite")
  .map((member) => member.name)
  .sort();
const registeredSpriteMembers = [...coreModule.matchAll(
  /module\.Native(?:Property|Method)\(SpriteTypeName,\s*"([A-Za-z_][A-Za-z0-9_]*)"/gu
)].map((match) => match[1]).sort();
assert.deepEqual(editorSpriteMembers, registeredSpriteMembers, "Sprite member metadata drifted from CoreFletModule.");

const editorEventNames = metadata.eventSymbols.map((symbol) => symbol.name).sort();
const runtimeEventNames = [...eventNames.matchAll(/=\s*"([A-Za-z_][A-Za-z0-9_.]*)"/gu)]
  .map((match) => match[1])
  .sort();
assert.deepEqual(editorEventNames, runtimeEventNames, "Event completion metadata drifted from FletEventNames.cs.");

const diagnosticSources = parser + compiler + sourceModuleGraph + virtualMachine + standardLibrary + coreModule;
for (const diagnostic of metadata.diagnostics) {
  assert.ok(
    diagnosticSources.includes(`"${diagnostic.code}"`),
    `${diagnostic.code} is absent from the runtime sources.`
  );
}

for (let number = 1301; number <= 1309; number++) {
  assert.ok(metadata.diagnostics.some((diagnostic) => diagnostic.code === `FLET${number}`));
}
for (const code of [
  "FLET1105", "FLET1106", "FLET1107",
  "FLET1401", "FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1406",
  "FLET2401", "FLET2402", "FLET2403"
]) {
  assert.ok(metadata.diagnostics.some((diagnostic) => diagnostic.code === code));
}

console.log("Froglet editor metadata matches the compiler, runtime, standard library, and Core bindings.");
