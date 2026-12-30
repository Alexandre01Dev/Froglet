import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

// Every list here holds strings: ordered by UTF-16 code unit, as sort() with no compare function orders them, but
// said explicitly. (localeCompare would interleave cases, and the lists compared must sort alike, not by locale.)
const byCodeUnit = (left, right) => Number(left > right) - Number(left < right);

const languageDirectory = path.dirname(fileURLToPath(import.meta.url));
const repositoryRoot = path.resolve(languageDirectory, "../..");
const metadata = JSON.parse(await readFile(path.join(languageDirectory, "froglet-language.json"), "utf8"));
const metadataSchema = JSON.parse(await readFile(
  path.join(languageDirectory, "froglet-language.schema.json"),
  "utf8"
));
validateJsonSchema(metadata, metadataSchema, metadataSchema, "$");
const readSource = (file) => readFile(path.join(repositoryRoot, file), "utf8");
const syntaxFacts = await readSource("Tools/FletSelfHost/Syntax/SyntaxFacts.flet");
const syntaxKind = await readSource("Tools/FletSelfHost/Syntax/SyntaxKind.flet");
const syntaxNodes = await readSource("Tools/FletSelfHost/Syntax/SyntaxNodes.flet");
const typeFacts = await readSource("Tools/FletSelfHost/Runtime/FletTypeFacts.flet");
const host = (await readSource("Tools/Ccmel/host-surface.txt")).split(/\r?\n/u).map((line) => line.split("\t"));
const catalog = await readSource("Tools/FrogCliSelfHost/src/Cli/ExplainCatalog.flet");
const generatedJava = await readFile(
  path.join(
    repositoryRoot,
    "Editors/JetBrains/src/main/java/com/frogengine/froglet/generated/FrogletGeneratedSyntax.java"
  ),
  "utf8"
);
const generatedJavaScriptSource = await readFile(
  path.join(repositoryRoot, "Editors/VSCode/src/generated-language.js"),
  "utf8"
);
const generatedLanguage = JSON.parse(generatedJavaScriptSource
  .slice(generatedJavaScriptSource.indexOf("module.exports = ") + "module.exports = ".length)
  .replace(/;\s*$/u, ""));
const textMateGrammar = JSON.parse(await readFile(
  path.join(repositoryRoot, "Editors/VSCode/syntaxes/froglet.tmLanguage.json"),
  "utf8"
));
const languageConfiguration = JSON.parse(await readFile(
  path.join(repositoryRoot, "Editors/VSCode/language-configuration.json"),
  "utf8"
));
const interfaceGrammar = JSON.parse(await readFile(
  path.join(repositoryRoot, "Editors/VSCode/syntaxes/froglet-interface.tmLanguage.json"),
  "utf8"
));
const standardInterface = await readFile(path.join(repositoryRoot, "Bundled/std.core/interfaces/std.fleti"), "utf8");
const coreInterface = await readFile(
  path.join(repositoryRoot, "EngineContracts/core.fleti"),
  "utf8"
);

const implementedKeywords = Object.values(metadata.keywords).flat().sort(byCodeUnit);
const compilerKeywords = [...syntaxFacts.matchAll(/kinds\["([A-Za-z_][A-Za-z0-9_]*)"\]\s*=\s*SyntaxKind\.\w+Keyword/gu)]
  .map((match) => match[1])
  .sort(byCodeUnit);
const declarativeExtensionKeywords = [metadata.extensionArchitecture.use.keyword];
assert.ok(
  implementedKeywords.every((keyword) => compilerKeywords.includes(keyword) || declarativeExtensionKeywords.includes(keyword)),
  "Shared keyword metadata advertises a keyword absent from SyntaxFacts.flet."
);
assert.deepEqual(
  implementedKeywords.filter((keyword) => compilerKeywords.includes(keyword)).sort(byCodeUnit),
  compilerKeywords,
  "Every compiler keyword must be classified as implemented editor syntax."
);
assert.ok(!metadata.futureKeywords.includes("match"),
  "match is a contextual construct and remains a valid identifier, not future reserved syntax.");

for (const keyword of implementedKeywords) {
  if (declarativeExtensionKeywords.includes(keyword)) continue;
  const kindName = `${keyword[0].toUpperCase()}${keyword.slice(1)}Keyword`;
  assert.match(syntaxKind, new RegExp(`\\b${kindName}\\b`, "u"));
}

assert.match(syntaxKind, /\bColonToken\b/u);
assert.match(syntaxKind, /\bOpenBracketToken\b/u);
assert.match(syntaxKind, /\bCloseBracketToken\b/u);
assert.ok(metadata.punctuation.includes(":"), "ColonToken must be represented in editor punctuation.");
assert.ok(metadata.punctuation.includes("[") && metadata.punctuation.includes("]"));
assert.ok(metadata.punctuation.includes("@"), "Generic annotation prefix must be represented in shared punctuation.");
assert.ok(implementedKeywords.includes("null"), "null must be an implemented source literal.");
assert.ok(implementedKeywords.includes("import"), "import must be an implemented source declaration.");
assert.ok(implementedKeywords.includes("include"), "include must be an implemented source declaration.");
assert.ok(implementedKeywords.includes("as"), "as must be an implemented include alias keyword.");
assert.ok(implementedKeywords.includes("export"), "export must be an implemented source declaration.");
assert.ok(implementedKeywords.includes("exclude"), "exclude must be an implemented source declaration.");
assert.ok(implementedKeywords.includes("init"), "init must be an implemented constructor keyword.");
assert.ok(implementedKeywords.includes("enum"), "enum must be an implemented declaration keyword.");
assert.ok(implementedKeywords.includes("for"), "for must be an implemented collection-iteration keyword.");
assert.ok(implementedKeywords.includes("in"), "in must be an implemented collection-iteration keyword.");
assert.ok(implementedKeywords.includes("break"), "break must be an implemented loop-control keyword.");
assert.ok(implementedKeywords.includes("continue"), "continue must be an implemented loop-control keyword.");
assert.ok(implementedKeywords.includes("ref"), "ref must be an implemented reference keyword.");
assert.ok(implementedKeywords.includes("use"), "use must be available as an extension activation declaration.");
assert.match(syntaxKind, /\bRefKeyword\b/u);
assert.match(syntaxKind, /\bReferenceExpression\b/u);
for (const token of ["PlusEqualsToken", "MinusEqualsToken", "StarEqualsToken", "SlashEqualsToken", "PercentEqualsToken"]) {
  assert.match(syntaxKind, new RegExp(`\\b${token}\\b`, "u"));
}
assert.match(syntaxNodes, /class ReferenceExpressionSyntax/u);
assert.match(syntaxNodes, /fun isReference\(\): Bool/u);
assert.equal(metadata.references.typeCompatibility, "invariant");
assert.deepEqual(metadata.references.compoundAssignmentOperators, ["+=", "-=", "*=", "/=", "%="]);
assert.equal(metadata.modules.sourceExtension, ".flet");
assert.equal(metadata.modules.supportsAliases, true);
assert.equal(metadata.modules.supportsQualifiedCalls, true);
assert.equal(metadata.modules.resolutionBase, "entryDirectory");
assert.equal(metadata.modules.privateByDefault, true);
assert.equal(metadata.modules.supportsGroupedImports, true);
assert.equal(metadata.modules.supportsWildcards, true);
assert.equal(metadata.variables.supportsNameFirst, true);
assert.equal(metadata.variables.supportsTypeFirst, true);
assert.equal(metadata.variables.typeFirstVarOptional, true);
assert.equal(metadata.variables.typeFirstConstExplicit, true);
assert.equal(metadata.variables.preserveDeclarationLayout, true);
assert.equal(metadata.nullability.supportsSuffix, true);
assert.equal(metadata.nullability.suffix, "?");
assert.equal(metadata.nullability.recursiveTypeReferences, true);
assert.equal(metadata.nullability.initializerOptional, true);
assert.deepEqual(metadata.nullability.invalidTypes, ["T??", "Null?", "Void?", "var?"]);
assert.equal(metadata.nullability.defaults.numeric, "zero");
assert.equal(metadata.nullability.defaults.bool, "false");
assert.equal(metadata.nullability.defaults.nullable, "null");
assert.equal(metadata.nullability.defaults.list, "emptyMutable");
assert.equal(metadata.nullability.defaults.map, "emptyMutable");
assert.equal(metadata.nullability.defaults.class, "parameterlessInitOrDefaultableFields");
assert.equal(metadata.nullability.explicitOptional.typeName, "Optional");
assert.equal(metadata.nullability.explicitOptional.representation, "nullableValue");
assert.deepEqual(metadata.nullability.explicitOptional.members, ["hasValue", "value", "orElse"]);
assert.deepEqual(
  metadata.modules.importedFileTopLevels,
  ["import", "exclude", "privateFunction", "exportedFunction"]
);
assert.deepEqual(metadata.modules.exportedDeclarations, ["function", "entryClass", "entryTypedGlobal"]);
assert.equal(metadata.modules.projectManifest.fileName, "project.pad");
assert.deepEqual(metadata.modules.projectManifest.defaultAutoIncludes, ["std"]);
assert.equal(metadata.modules.projectManifest.sourceExclusionKeyword, "exclude");
assert.equal(metadata.modules.projectManifest.startupKeyword, "startup");
assert.deepEqual(metadata.modules.projectManifest.startupTargets, ["root", "function", "event"]);
assert.equal(metadata.modules.projectManifest.startupFileExtension, ".flet");
assert.equal(metadata.modules.projectManifest.startupPathPolicy, "manifestRelativeSafe");
assert.equal(metadata.modules.projectManifest.maxStartupDeclarations, 1);
assert.deepEqual(metadata.modules.projectManifest.runnerOverrides, ["root", "function", "event"]);
assert.equal(metadata.extensionArchitecture.include.aliasSyntax, "include <qualified.module> as <alias>");
assert.equal(metadata.extensionArchitecture.use.scope, "module");
assert.equal(metadata.extensionArchitecture.annotations.declaredByManifests, true);
assert.deepEqual(metadata.extensionArchitecture.annotations.known, []);
assert.match(syntaxKind, /\bImportDeclaration\b/u);
assert.match(syntaxKind, /\bExcludeDeclaration\b/u);
assert.match(syntaxKind, /\bExportDeclaration\b/u);
assert.match(syntaxNodes, /class ImportDeclarationSyntax/u);
assert.match(syntaxNodes, /class ExportDeclarationSyntax/u);
assert.match(syntaxNodes, /fun qualifiedName\(\): String/u);
assert.match(syntaxNodes, /fun importedName\(\): String/u);
assert.match(syntaxNodes, /fun moduleQualifiedName\(\): String/u);
assert.match(syntaxNodes, /var importedNames: List<SyntaxToken>/u);
assert.match(syntaxNodes, /fun isGrouped\(\): Bool/u);
assert.match(syntaxNodes, /fun isWildcard\(\): Bool/u);

assert.equal(metadata.classes.entryModuleOnly, true);
assert.equal(metadata.classes.importable, false);
assert.equal(metadata.classes.exportable, true);
assert.equal(metadata.classes.generatedClassSuffix, "Flet");
assert.equal(metadata.classes.generatedGlobalGetterPrefix, "Get");
assert.equal(metadata.classes.generatedMethodsRealTimeCertified, false);
assert.equal(metadata.classes.constructorArguments, true);
assert.equal(metadata.classes.constructorMayAllocate, true);
assert.equal(metadata.classes.constructorRealTimeSafe, false);
assert.equal(metadata.classes.constructorKeyword, "init");
assert.equal(metadata.classes.maximumConstructors, 1);
assert.equal(metadata.classes.constructorParameters, true);
assert.equal(metadata.classes.implicitThisReturn, true);
assert.equal(metadata.classes.explicitReturnValue, false);
assert.equal(metadata.classes.constFieldInitialization, false);
assert.equal(metadata.classes.readonlyFieldInitialization, true);
assert.deepEqual(metadata.classes.fieldDeclarations, ["var", "const"]);
assert.deepEqual(metadata.classes.fieldModifiers, ["private", "readonly", "static"]);
assert.equal(metadata.classes.privateFieldsInGeneratedWrappers, false);
assert.deepEqual(metadata.classes.getterOnlyWrapperModifiers, ["const", "readonly"]);
assert.equal(metadata.classes.supportsTypeFirstFields, true);
assert.equal(metadata.classes.fieldDefaults, "literal");
assert.equal(metadata.classes.thisKeyword, "this");
assert.equal(metadata.classes.staticMembers, true);
assert.equal(metadata.classes.inheritance, true);
assert.equal(metadata.classes.singleBaseClass, true);
assert.equal(metadata.classes.extendsKeyword, "extends");
assert.equal(metadata.classes.interfaces, true);
assert.equal(metadata.classes.interfaceInheritance, true);
assert.equal(metadata.classes.multipleInterfaces, true);
assert.equal(metadata.classes.interfaceListSeparator, ":");
assert.equal(metadata.classes.abstractClasses, true);
assert.equal(metadata.classes.abstractMethodKeyword, "abstract");
assert.equal(metadata.classes.interfaceMethodsRequireNoBody, true);
assert.equal(metadata.classes.abstractMethodsRequireNoBody, true);
assert.equal(metadata.classes.concreteMethodsRequireBody, true);
assert.equal(metadata.classes.dynamicMethodDispatch, true);
assert.equal(metadata.classes.inheritedFieldAccess, true);
assert.equal(metadata.classes.interfaceInstantiation, false);
assert.equal(metadata.classes.abstractClassInstantiation, false);
assert.equal(metadata.classes.identityEquality, true);
assert.equal(metadata.classes.stableIdentityHash, true);
assert.match(syntaxKind, /\bClassDeclaration\b/u);
assert.match(syntaxKind, /\bInterfaceDeclaration\b/u);
assert.match(syntaxKind, /\bAbstractKeyword\b/u);
assert.match(syntaxKind, /\bOverrideKeyword\b/u);
assert.match(syntaxKind, /\bInterfaceKeyword\b/u);
assert.match(syntaxKind, /\bExtendsKeyword\b/u);
assert.match(syntaxKind, /\bSuperKeyword\b/u);
assert.match(syntaxKind, /\bMemberAssignmentExpression\b/u);
assert.match(syntaxKind, /\bConstructorDeclaration\b/u);
assert.match(syntaxNodes, /class ClassDeclarationSyntax/u);
assert.match(syntaxNodes, /class InterfaceDeclarationSyntax/u);
assert.match(syntaxNodes, /var abstractKeyword: SyntaxToken\?/u);
assert.match(syntaxNodes, /var overrideKeyword: SyntaxToken\?/u);
assert.match(syntaxNodes, /var extendsKeyword: SyntaxToken\?/u);
assert.match(syntaxNodes, /var interfaceTypes: List<TypeReferenceSyntax>/u);
assert.match(syntaxNodes, /var baseInterfaces: List<TypeReferenceSyntax>/u);
assert.match(syntaxNodes, /var privateKeyword: SyntaxToken\?/u);
assert.match(syntaxNodes, /var readonlyKeyword: SyntaxToken\?/u);
assert.match(syntaxNodes, /class MemberAssignmentExpressionSyntax/u);
assert.match(syntaxNodes, /class ConstructorDeclarationSyntax/u);
assert.match(syntaxNodes, /var initKeyword: SyntaxToken/u);
assert.match(syntaxNodes, /class VariableDeclarationSyntax/u);
assert.match(syntaxNodes, /var keyword: SyntaxToken\?/u);
assert.match(syntaxNodes, /fun isTypeFirst\(\): Bool/u);
for (const kind of [
  "ListExpression", "MapEntry", "MapExpression", "IndexExpression", "SliceExpression",
  "IndexAssignmentExpression"
]) {
  assert.match(syntaxKind, new RegExp(`\\b${kind}\\b`, "u"));
  assert.match(syntaxNodes, new RegExp(`class ${kind}Syntax`, "u"));
}
assert.match(syntaxKind, /\bForKeyword\b/u);
assert.match(syntaxKind, /\bInKeyword\b/u);
assert.match(syntaxKind, /\bForStatement\b/u);
assert.match(syntaxKind, /\bDotDotToken\b/u);
assert.ok(metadata.operators.range.includes(".."));
assert.match(syntaxKind, /\bRangeExpression\b/u);
assert.match(syntaxNodes, /class ForStatementSyntax/u);
assert.match(syntaxNodes, /class RangeExpressionSyntax/u);
assert.match(syntaxNodes, /var dotDotToken: SyntaxToken/u);
assert.match(syntaxNodes, /var stepToken: SyntaxToken\?/u);
assert.match(syntaxNodes, /var step: ExpressionSyntax\?/u);
assert.match(syntaxNodes, /var identifier: SyntaxToken/u);
assert.match(syntaxNodes, /var collection: ExpressionSyntax/u);
assert.match(syntaxKind, /\bBreakKeyword\b/u);
assert.match(syntaxKind, /\bContinueKeyword\b/u);
assert.match(syntaxKind, /\bBreakStatement\b/u);
assert.match(syntaxKind, /\bContinueStatement\b/u);
assert.match(syntaxNodes, /class BreakStatementSyntax/u);
assert.match(syntaxNodes, /class ContinueStatementSyntax/u);

const runtimeBuiltInTypes = [...typeFacts.matchAll(/static var \w+: String = "([A-Za-z_][A-Za-z0-9_]*)";/gu)]
  .map((match) => match[1])
  .sort(byCodeUnit);
const editorBuiltInTypes = metadata.types
  .filter((type) => type.kind === "builtin")
  .map((type) => type.name)
  .sort(byCodeUnit);
assert.ok(
  editorBuiltInTypes.every((typeName) => runtimeBuiltInTypes.includes(typeName)),
  "Built-in type metadata advertises a type absent from FletTypeFacts.flet."
);
assert.ok(editorBuiltInTypes.includes("List") && editorBuiltInTypes.includes("Map"),
  "Implemented List and Map types must be advertised by editors.");
assert.ok(metadata.types.some((type) => type.name === "Sprite" && type.kind === "native"));

const nativeNames = metadata.nativeSymbols
  .filter((symbol) => symbol.module === "std")
  .map((symbol) => symbol.name)
  .sort(byCodeUnit);
// Index 9 holds the constructed type. Constructors do not appear among the free functions of std.fleti.
const stdFunctions = host.filter((row) => row[0] === "function" && row[2] === "std" && row[9] === "\\N");
assert.deepEqual(nativeNames, stdFunctions.map((row) => row[3]).sort(byCodeUnit),
  "Native completion metadata drifted from CCMEL's host surface.");

for (const symbol of metadata.nativeSymbols) {
  const name = `${symbol.module}.${symbol.name}`;
  const source = symbol.module === "std" ? standardInterface : coreInterface;
  const block = source.split(/\r?\n\r?\n/u).find((text) => text.includes(`native fun ${symbol.signature};`));
  assert.ok(block, `Missing ${name} in ${symbol.module}.fleti.`);
  const lines = block.split(/\r?\n/u);
  const safety = symbol.realTimeSafe ? "safe" : "unsafe";
  const allocation = symbol.mayAllocate ? "possible" : "none";
  assert.ok(lines.includes(`/// Real-time: ${safety}. Allocation: ${allocation}.`), `Flag drift for ${name}.`);
  for (const parameter of symbol.parameters) {
    assert.ok(lines.includes(`/// @param ${parameter.name} ${parameter.description}`),
      `Parameter documentation drift for ${name}.${parameter.name}.`);
  }
  // Core's editor summaries abbreviate the longer camera descriptions in core.fleti.
  if (symbol.module === "std") {
    assert.ok(lines.includes(`/// ${symbol.documentation}`), `Summary drift for ${name}.`);
    const row = stdFunctions.find((entry) => entry[3] === symbol.name);
    assert.deepEqual(row.slice(7, 9), [symbol.realTimeSafe, symbol.mayAllocate].map((flag) => flag ? "1" : "0"));
    assert.deepEqual(row.slice(13, 15), [symbol.returnType, symbol.isVariadic ? "1" : "0"]);
    assert.equal(Number(row[16]), symbol.parameters.length);
    for (const [index, parameter] of symbol.parameters.entries()) {
      assert.deepEqual(row.slice(17 + 4 * index, 20 + 4 * index),
        [parameter.name, parameter.type, parameter.optional ? "1" : "0"], `Parameter drift for ${name}.`);
    }
  }
  const formattedParameters = symbol.parameters.map((parameter, index) => {
    const optional = parameter.optional ? "?" : "";
    const variadic = symbol.isVariadic && index === symbol.parameters.length - 1 ? "..." : "";
    return `${parameter.name}${optional}: ${parameter.type}${variadic}`;
  });
  assert.equal(symbol.signature, `${symbol.name}(${formattedParameters.join(", ")}): ${symbol.returnType}`);
}

const stringConversion = metadata.nativeSymbols.find((symbol) => symbol.module === "std" && symbol.name === "str");
assert.deepEqual(
  {
    signature: stringConversion.signature,
    returnType: stringConversion.returnType,
    parameters: stringConversion.parameters,
    isVariadic: stringConversion.isVariadic,
    realTimeSafe: stringConversion.realTimeSafe,
    mayAllocate: stringConversion.mayAllocate,
    documentation: stringConversion.documentation
  },
  {
    signature: "str(value: Any): String",
    returnType: "String",
    parameters: [{ name: "value", type: "Any", description: "Value to convert." }],
    isVariadic: false,
    realTimeSafe: false,
    mayAllocate: true,
    documentation: "Converts a value to its Froglet display String."
  },
  "std.str editor metadata must preserve the standard library's callable contract."
);
const nativeImportPaths = metadata.nativeSymbols.map((symbol) => `${symbol.module}.${symbol.name}`);
assert.equal(new Set(nativeImportPaths).size, nativeImportPaths.length, "Native import paths must be unique.");
assert.ok(nativeImportPaths.includes("std.print"));
assert.ok(nativeImportPaths.includes("std.str"));
assert.ok(nativeImportPaths.includes("core.createSprite"));
const createSprite = metadata.nativeSymbols.find((symbol) => symbol.name === "createSprite");
assert.equal(
  createSprite.signature,
  "createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite"
);
assert.equal(
  createSprite.documentation,
  "Creates a sprite at the requested position and returns its engine object."
);
assert.deepEqual(createSprite.parameters.map((parameter) => parameter.type), ["Number", "Number", "Any", "Int"]);
assert.equal(createSprite.returnType, "Sprite");
for (const name of ["destroySprite", "setPosition", "spriteX", "spriteY", "setSize", "setColor", "setRotation", "setVisible"]) {
  assert.equal(metadata.nativeSymbols.find((symbol) => symbol.name === name).parameters[0].type, "Any");
}
assert.match(generatedJava, /new Parameter\("dt", "Float", false\)/u);
assert.match(generatedJava, /List<Parameter> parameters/u);
assert.match(generatedJava, /List<NativeParameter> parameters/u);
assert.match(generatedJava, /new NativeParameter\("x", "Number", false, "Initial X coordinate\."\)/u);
assert.match(generatedJava, /CONTEXT_KEYWORDS/u);
assert.match(generatedJava, /ClassSystem CLASSES/u);
assert.match(generatedJava, /VariableDeclarations VARIABLES/u);
assert.match(generatedJava, /ReferenceSystem REFERENCES/u);
assert.match(generatedJava, /InterfaceSystem INTERFACES/u);
assert.match(generatedJava, /CollectionSystem COLLECTIONS/u);
assert.match(generatedJava, /InterfaceModule\("std", "std\.fleti", "Bundled\/std\.core\/interfaces\/std\.fleti"\)/u);
assert.match(generatedJava, /List<NativeParameter> parameters/u);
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
assert.ok(textMateGrammar.repository.interfaceDeclaration);
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.include === "#interfaceDeclaration"));
assert.equal(textMateGrammar.repository.classDeclaration.beginCaptures["1"].name,
  "storage.modifier.abstract.froglet");
assert.equal(textMateGrammar.repository.functionDeclaration.beginCaptures["1"].name,
  "storage.modifier.abstract.froglet");
assert.ok(textMateGrammar.repository.classDeclaration.patterns.some((pattern) =>
  pattern.captures?.["2"]?.name === "entity.other.inherited-class.froglet"));
assert.ok(textMateGrammar.repository.interfaceDeclaration.patterns.some((pattern) =>
  pattern.captures?.["3"]?.name === "entity.other.inherited-interface.froglet"));
assert.ok(textMateGrammar.repository.constructorDeclaration);
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.include === "#constructorDeclaration"));
assert.ok(textMateGrammar.repository.typeFirstDeclaration);
assert.ok(textMateGrammar.repository.knownTypeFirstDeclaration);
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.include === "#typeFirstDeclaration"));
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.include === "#knownTypeFirstDeclaration"));
assert.equal(
  textMateGrammar.repository.knownTypeFirstDeclaration.captures["2"].name,
  "support.type.froglet"
);
const knownTypeFirstPattern = new RegExp(textMateGrammar.repository.knownTypeFirstDeclaration.match, "u");
const customTypeFirstPattern = new RegExp(textMateGrammar.repository.typeFirstDeclaration.match, "u");
for (const [source, modifier, typeName, nullable] of [
  ["Sprite player = createSprite(0, 0);", undefined, "Sprite", undefined],
  ["var Sprite player = createSprite(0, 0);", "var", "Sprite", undefined],
  ["const Sprite player = createSprite(0, 0);", "const", "Sprite", undefined],
  ["Int? score;", undefined, "Int", "?"]
]) {
  const match = knownTypeFirstPattern.exec(source);
  assert.ok(match, `Type-first declaration was not highlighted: ${source}`);
  assert.equal(match[1], modifier);
  assert.equal(match[2], typeName);
  assert.equal(match[3], nullable);
  assert.equal(match[4], source.includes("score") ? "score" : "player");
}
assert.ok(customTypeFirstPattern.test("Counter counter = Counter();"));
assert.ok(customTypeFirstPattern.test("Custom? value;"));
for (const source of ["var score = 0;", "const title = \"Froglet\";", "var score: Int = 0;", "Sprite(value)"]) {
  assert.equal(knownTypeFirstPattern.test(source), false, `Name-first declaration was treated as type-first: ${source}`);
  assert.equal(customTypeFirstPattern.test(source), false, `Name-first declaration was treated as type-first: ${source}`);
}
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.name === "variable.language.this.froglet"));
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.include === "#forStatement"));
assert.ok(textMateGrammar.repository.forStatement);
assert.equal(textMateGrammar.repository.forStatement.beginCaptures["3"].name, "variable.other.definition.froglet");
assert.ok(textMateGrammar.repository.forStatement.patterns.some(
  (pattern) => pattern.name === "keyword.operator.range.froglet"
));
assert.ok(textMateGrammar.repository.forStatement.patterns.some(
  (pattern) => pattern.captures?.["1"]?.name === "keyword.other.contextual.step.froglet"
));
assert.ok(!Object.values(metadata.keywords).flat().includes("step"));
assert.ok(!metadata.futureKeywords.includes("step"));
assert.ok(textMateGrammar.patterns.some((pattern) => pattern.include === "#mapLiteral"));
assert.ok(textMateGrammar.repository.mapLiteral.patterns.some(
  (pattern) => pattern.name === "string.unquoted.key.froglet"
));
assert.ok(textMateGrammar.patterns.some(
  (pattern) => pattern.name === "punctuation.section.group.froglet" && pattern.match.includes("\\[")
));
assert.equal(interfaceGrammar.scopeName, "source.froglet.interface");
assert.deepEqual(interfaceGrammar.fileTypes, ["fleti"]);
assert.ok(interfaceGrammar.repository.documentation);
assert.ok(interfaceGrammar.repository.moduleDeclaration);
assert.ok(interfaceGrammar.repository.nativeFunctionDeclaration);
assert.ok(interfaceGrammar.repository.nativeConstructorDeclaration);
assert.ok(interfaceGrammar.repository.nativeTypeDeclaration);
assert.ok(interfaceGrammar.repository.nativePropertyDeclaration);
assert.ok(interfaceGrammar.repository.knownTypeReference);
assert.ok(interfaceGrammar.repository.typeReference);

assert.equal(metadata.interfaces.extension, ".fleti");
assert.equal(metadata.interfaces.readOnlyDeclarations, true);
for (const entry of metadata.interfaces.modules) {
  const canonical = await readFile(path.join(repositoryRoot, entry.sourcePath), "utf8");
  const vscodeCopy = await readFile(
    path.join(repositoryRoot, "Editors/VSCode/interfaces", entry.fileName),
    "utf8"
  );
  const jetBrainsCopy = await readFile(
    path.join(repositoryRoot, "Editors/JetBrains/src/main/resources/froglet-interfaces", entry.fileName),
    "utf8"
  );
  // std and http carry writable metadata themselves; core still receives it during packaging.
  const expected = canonical.includes("/// Writable:") ? (source) => source : stripWritableDocumentation;
  assert.equal(expected(vscodeCopy), canonical,
    `${entry.fileName} VS Code fallback drifted from its canonical interface.`);
  assert.equal(expected(jetBrainsCopy), canonical,
    `${entry.fileName} JetBrains fallback drifted from its canonical interface.`);
}
const interfaceDeclarations = new Map([
  ["std", parseInterfaceDeclarations(standardInterface)],
  ["core", parseInterfaceDeclarations(coreInterface)]
]);
for (const moduleName of ["std", "core"]) {
  assert.deepEqual(
    [...interfaceDeclarations.get(moduleName).functions.keys()].sort(byCodeUnit),
    metadata.nativeSymbols.filter((symbol) => symbol.module === moduleName)
      .map((symbol) => symbol.name).sort(byCodeUnit),
    `${moduleName} function metadata must cover every canonical .fleti declaration.`
  );
}
for (const symbol of metadata.nativeSymbols) {
  assert.equal(
    interfaceDeclarations.get(symbol.module).functions.get(symbol.name),
    symbol.signature,
    `${symbol.module}.${symbol.name} signature drifted from its .fleti declaration.`
  );
}
const builtinTypes = new Set(metadata.types.filter((type) => type.kind === "builtin").map((type) => type.name));
assert.deepEqual(
  [...interfaceDeclarations.get("std").members.keys()].sort(byCodeUnit),
  metadata.typeMembers.filter((member) => builtinTypes.has(member.type))
    .map((member) => `${member.type}.${member.name}`).sort(byCodeUnit),
  "Standard member metadata must cover every canonical .fleti member."
);
for (const member of metadata.typeMembers) {
  const moduleName = member.type === "Sprite" ? "core" : "std";
  const interfaceSignature = ["List", "Set", "Deque", "PriorityQueue", "PersistentList", "SortedSet", "SlotMap"]
    .includes(member.type)
    ? member.signature.replace(/\bT\b/gu, "Any")
    : member.signature;
  assert.equal(
    interfaceDeclarations.get(moduleName).members.get(`${member.type}.${member.name}`),
    interfaceSignature,
    `${member.type}.${member.name} signature drifted from its .fleti declaration.`
  );
}
const generatedMapGet = generatedLanguage.typeMembers.find(
  (member) => member.type === "Map" && member.name === "get"
);
assert.deepEqual(generatedMapGet.parameters, [
  { name: "key", type: "Any", optional: false, variadic: false, description: "Key to read." },
  { name: "fallback", type: "Any", optional: true, variadic: false, description: "Value used when missing." }
]);
assert.equal(generatedMapGet.isVariadic, false);
assert.equal(generatedMapGet.module, "std");
assert.equal(generatedMapGet.interfaceFileName, "std.fleti");
const stringLengthDocumentation = metadata.typeMembers.find(
  (member) => member.type === "String" && member.name === "length"
).documentation;
assert.equal(stringLengthDocumentation, "Returns the number of UTF-16 code units.");
assert.equal(generatedLanguage.typeMembers.find(
  (member) => member.type === "String" && member.name === "length"
).documentation, stringLengthDocumentation);
assert.equal(generatedLanguage.typeMembers.find(
  (member) => member.type === "Sprite" && member.name === "move"
).documentation, "Moves this sprite by a delta.");
assert.equal(generatedLanguage.typeMembers.find(
  (member) => member.type === "Sprite" && member.name === "x"
).isWritable, true);
assert.equal(generatedLanguage.typeMembers.find(
  (member) => member.type === "Sprite" && member.name === "y"
).isWritable, true);
assert.ok(generatedLanguage.typeMembers.filter((member) => member.kind === "property" &&
  !(member.type === "Sprite" && ["x", "y"].includes(member.name))).every((member) => !member.isWritable));

const stdMembers = host.filter((row) => row[0] === "member" && row[4] === "std");
assert.deepEqual(
  metadata.typeMembers.filter((member) => builtinTypes.has(member.type))
    .map((member) => `${member.type}.${member.name}`).sort(byCodeUnit),
  stdMembers.map((row) => `${row[2]}.${row[3]}`).sort(byCodeUnit),
  "Standard member metadata drifted from CCMEL's host surface."
);

const editorSpriteMembers = metadata.typeMembers
  .filter((member) => member.type === "Sprite")
  .map((member) => member.name)
  .sort(byCodeUnit);
assert.deepEqual(editorSpriteMembers.map((name) => `Sprite.${name}`),
  [...interfaceDeclarations.get("core").members.keys()].filter((name) => name.startsWith("Sprite.")).sort(byCodeUnit),
  "Sprite member metadata drifted from core.fleti.");

assert.deepEqual(metadata.collections.genericTypes,
  ["List", "Map", "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap", "SortedSet", "SortedMap",
    "SlotMap"]);
assert.deepEqual(metadata.collections.genericArity, {
  List: 1, Map: 2, Set: 1, Deque: 1, PriorityQueue: 1, PersistentList: 1, PersistentMap: 2, SortedSet: 1, SortedMap: 2,
  SlotMap: 1
});
assert.equal(metadata.collections.mutableVariance, "invariant");
assert.equal(metadata.collections.rawTypes, "gradual");
assert.equal(metadata.collections.recursiveTypeReferences, true);
assert.equal(metadata.collections.listElementInference, true);
assert.equal(metadata.collections.mixedIntFloatElementType, "Float");
assert.equal(metadata.collections.widerNumericElementType, "Number");
assert.equal(metadata.collections.incompatibleElementType, "Any");
assert.equal(metadata.collections.explicitAnyListIsDynamic, true);
assert.deepEqual(metadata.collections.elementTypePropagation, ["index", "removeAt", "for", "add"]);
assert.equal(metadata.collections.negativeIndexes, true);
assert.equal(metadata.collections.slices, true);
assert.equal(metadata.collections.sliceSyntax, "list[start:end:step]");
assert.equal(metadata.collections.sliceBoundsOptional, true);
assert.equal(metadata.collections.slicePreservesElementType, true);
assert.equal(metadata.collections.sliceMayAllocate, true);
assert.equal(metadata.collections.sliceRealTimeSafe, false);
assert.equal(metadata.collections.sliceZeroStepAllowed, false);
assert.equal(metadata.collections.iteration, true);
assert.equal(metadata.collections.iterationSyntax, "for (item in collection)");
assert.equal(metadata.collections.iterationItemType, "Any");
assert.equal(metadata.collections.iterationVariableScope, "body");
assert.deepEqual(metadata.collections.supportedIterationTypes,
  ["List", "Map", "Set", "Deque", "PersistentList", "PersistentMap", "SortedSet", "SortedMap", "SlotMap"]);
assert.equal(metadata.collections.listIterationValue, "value");
assert.equal(metadata.collections.mapIterationValue, "key");
assert.equal(metadata.collections.evaluateCollectionOnce, true);
assert.equal(metadata.collections.iterationMayAllocate, false);
assert.equal(metadata.collections.iterationRealTimeSafe, true);
assert.equal(metadata.collections.mutationDuringIterationAllowed, false);
assert.equal(metadata.collections.rangeIteration, true);
assert.equal(metadata.collections.rangeSyntax, "for (item in start..end step amount)");
assert.equal(metadata.collections.rangeExpressionContext, "for");
assert.equal(metadata.collections.rangeItemType, "Int");
assert.equal(metadata.collections.rangeStartInclusive, true);
assert.equal(metadata.collections.rangeEndExclusive, true);
assert.equal(metadata.collections.rangeDefaultStep, 1);
assert.equal(metadata.collections.rangePositiveStep, true);
assert.equal(metadata.collections.rangeNegativeStep, true);
assert.equal(metadata.collections.rangeZeroStepAllowed, false);
assert.equal(metadata.collections.rangeExpressionsEvaluatedOnce, true);
assert.equal(metadata.collections.rangeMayAllocate, false);
assert.equal(metadata.collections.rangeRealTimeSafe, true);
assert.equal(metadata.collections.contextualStepIdentifier, "step");
assert.equal(metadata.collections.stepGloballyReserved, false);
assert.equal(metadata.collections.cStyleIteration, false);
assert.equal(metadata.collections.typedIterationVariable, false);
assert.equal(metadata.collections.destructuringIteration, false);
assert.equal(metadata.collections.generalMembershipOperator, false);
assert.equal(metadata.collections.loopControl, true);
assert.equal(metadata.collections.loopControlScope, "loop");
assert.equal(metadata.collections.breakTarget, "innermostLoopExit");
assert.deepEqual(metadata.collections.continueTargets, {
  while: "condition",
  collectionFor: "increment",
  rangeFor: "increment"
});
assert.match(languageConfiguration.indentationRules.increaseIndentPattern, /\\\[/u);
assert.match(languageConfiguration.indentationRules.decreaseIndentPattern, /\\\]/u);
assert.equal(metadata.collections.literalMayAllocate, true);
assert.equal(metadata.collections.mapIndexAssignmentRealTimeSafe, false);

const editorEventNames = metadata.eventSymbols.map((symbol) => symbol.name).sort(byCodeUnit);
const runtimeEventNames = [...coreInterface.matchAll(/^native event ([\w.]+)\(/gmu)].map((match) => match[1]);
assert.deepEqual(editorEventNames, [...runtimeEventNames, "runtime.error"].sort(byCodeUnit),
  "Event completion metadata drifted from core.fleti.");

// The engine owns FLET3003 (legacy Sprite handles). FROGGEN101–114 describe the archived SDK.
// The explicit compatibility list below checks these entries separately from frog explain.
for (const { code } of metadata.diagnostics) {
  if (code === "FLET3003" || /^FROGGEN1(?:0[1-9]|1[0-4])$/u.test(code)) continue;
  assert.ok(catalog.includes(`"${code} `), `${code} is absent from frog explain.`);
}

for (let number = 1301; number <= 1310; number++) {
  assert.ok(metadata.diagnostics.some((diagnostic) => diagnostic.code === `FLET${number}`));
}
for (const code of [
  "FLET1205", "FLET1206",
  "FLET1102", "FLET1105", "FLET1106", "FLET1107",
  "FLET1401", "FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1407", "FLET1408", "FLET1409", "FLET1410",
  "FLET1411", "FLET1412", "FLET1413",
  "FLET1501", "FLET1502", "FLET1503", "FLET1504", "FLET1505", "FLET1506", "FLET1507", "FLET1508",
  "FLET1601", "FLET1602", "FLET1603", "FLET1604", "FLET1605", "FLET1606",
  "FLET1219", "FLET1220", "FLET1221", "FLET1222", "FLET1223", "FLET1224", "FLET1225", "FLET1226",
  "FLET1227",
  "FLET2401", "FLET2402", "FLET2403",
  "FLET2501", "FLET2502", "FLET2503", "FLET2504", "FLET2505", "FLET2506", "FLET2507", "FLET3003",
  "FLET4005", "FLET4006", "FLET4007",
  "FROGGEN101", "FROGGEN102", "FROGGEN103", "FROGGEN104", "FROGGEN105", "FROGGEN106",
  "FROGGEN107", "FROGGEN108", "FROGGEN109", "FROGGEN110", "FROGGEN111", "FROGGEN112", "FROGGEN113", "FROGGEN114"
]) {
  assert.ok(metadata.diagnostics.some((diagnostic) => diagnostic.code === code));
}

console.log("Froglet editor metadata matches the compiler facts it covers, standard library, and Core bindings.");

function validateJsonSchema(value, schema, rootSchema, location) {
  if (schema.$ref) {
    const referenced = schema.$ref.split("/").slice(1)
      .reduce((current, segment) => current[segment.replaceAll("~1", "/").replaceAll("~0", "~")], rootSchema);
    validateJsonSchema(value, referenced, rootSchema, location);
    return;
  }
  if (Object.hasOwn(schema, "const")) {
    assert.deepEqual(value, schema.const, `${location} does not match its schema constant.`);
  }
  if (schema.enum) {
    assert.ok(schema.enum.some((candidate) => JSON.stringify(candidate) === JSON.stringify(value)),
      `${location} is not one of the schema enum values.`);
  }
  if (schema.type === "object") {
    assert.ok(value !== null && typeof value === "object" && !Array.isArray(value),
      `${location} must be an object.`);
    for (const required of schema.required ?? []) {
      assert.ok(Object.hasOwn(value, required), `${location}.${required} is required by the schema.`);
    }
    for (const [key, child] of Object.entries(value)) {
      if (schema.properties?.[key]) {
        validateJsonSchema(child, schema.properties[key], rootSchema, `${location}.${key}`);
      } else if (schema.additionalProperties === false) {
        assert.fail(`${location}.${key} is not allowed by the schema.`);
      } else if (schema.additionalProperties && typeof schema.additionalProperties === "object") {
        validateJsonSchema(child, schema.additionalProperties, rootSchema, `${location}.${key}`);
      }
    }
  } else if (schema.type === "array") {
    assert.ok(Array.isArray(value), `${location} must be an array.`);
    assert.ok(value.length >= (schema.minItems ?? 0), `${location} has too few items.`);
    if (schema.uniqueItems) {
      assert.equal(new Set(value.map((entry) => JSON.stringify(entry))).size, value.length,
        `${location} must contain unique items.`);
    }
    for (let index = 0; index < value.length; index++) {
      if (schema.items) {
        validateJsonSchema(value[index], schema.items, rootSchema, `${location}[${index}]`);
      }
    }
  } else if (schema.type === "string") {
    assert.equal(typeof value, "string", `${location} must be a string.`);
    assert.ok(value.length >= (schema.minLength ?? 0), `${location} is shorter than allowed.`);
    if (schema.pattern) {
      assert.match(value, new RegExp(schema.pattern, "u"), `${location} does not match its schema pattern.`);
    }
  } else if (schema.type === "boolean") {
    assert.equal(typeof value, "boolean", `${location} must be a boolean.`);
  }
}

function parseInterfaceDeclarations(source) {
  const functions = new Map();
  const members = new Map();
  let currentType;
  for (const rawLine of source.split(/\r?\n/u)) {
    const line = rawLine.trim();
    const typeMatch = /^native type ([A-Za-z_][A-Za-z0-9_]*) \{$/u.exec(line);
    if (typeMatch) {
      currentType = typeMatch[1];
      continue;
    }
    if (line === "}") {
      currentType = undefined;
      continue;
    }
    // A return type may carry type arguments or a nullable suffix: std's range returns List<Int>.
    const functionMatch =
      /^native fun ([A-Za-z_][A-Za-z0-9_]*\([^;]*\): [A-Za-z_][A-Za-z0-9_]*(?:<[^;]*>)?\??);$/u.exec(line);
    if (functionMatch) {
      const signature = functionMatch[1];
      const name = signature.slice(0, signature.indexOf("("));
      (currentType ? members : functions).set(currentType ? `${currentType}.${name}` : name, signature);
      continue;
    }
    const propertyMatch = /^native property ([A-Za-z_][A-Za-z0-9_]*: [A-Za-z_][A-Za-z0-9_]*);$/u.exec(line);
    if (propertyMatch && currentType) {
      const signature = propertyMatch[1];
      members.set(`${currentType}.${signature.slice(0, signature.indexOf(":"))}`, signature);
    }
  }
  return { functions, members };
}

function stripWritableDocumentation(source) {
  return source.replace(/^[ \t]*\/\/\/ Writable: (?:yes|no)\.\r?\n/gmu, "");
}
