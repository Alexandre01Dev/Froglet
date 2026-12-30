import assert from "node:assert/strict";
import { mkdir, readFile, writeFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";

import { generateDocumentationSite } from "./docs-site.mjs";
import {
  baseGrammar,
  jetbrainsGeneratedLanguages,
  jetbrainsPluginXmlBlock,
  loadRegistry,
  neovimBaseSyntax,
  neovimFtdetect,
  neovimRegistry,
  vscodeClientRegistry,
  vscodeGrammars,
  vscodeLanguageConfiguration,
  vscodeLanguages,
  vscodeSemanticTokenTypes
} from "./registry.mjs";

const languageDirectory = path.dirname(fileURLToPath(import.meta.url));
const editorsDirectory = path.dirname(languageDirectory);
const repositoryDirectory = path.dirname(editorsDirectory);
const metadataPath = path.join(languageDirectory, "froglet-language.json");
const checkOnly = process.argv.includes("--check");
const metadata = JSON.parse(await readFile(metadataPath, "utf8"));
const frogIconIco = await readFile(path.join(repositoryDirectory, "Editors/Language/icons/frog_normal.ico"));
const frogIconPng = await readFile(path.join(repositoryDirectory, "Editors/Language/icons/frog_normal.png"));

// The collections whose members the metadata writes over their element type T, where the .fleti says Any.
const elementCollectionTypes =
  new Set(["List", "Set", "Deque", "PriorityQueue", "PersistentList", "SortedSet", "SlotMap"]);

validateMetadata(metadata);
const interfaceSources = new Map(await Promise.all(metadata.interfaces.modules.map(async (entry) => [
  entry.fileName,
  await readFile(path.join(repositoryDirectory, entry.sourcePath), "utf8")
])));
enrichNativeMemberMetadata(metadata, interfaceSources);
validateEnrichedNativeMembers(metadata);
const packagedInterfaceSources = new Map([...interfaceSources].map(([fileName, source]) => [
  fileName,
  addWritableInterfaceDocumentation(source, fileName, metadata)
]));

const outputs = new Map([
  [
    // The reference site is one more consumer of the same metadata, which is what puts it
    // under the same drift check: if the language moves and the site does not, `--check` fails.
    path.join(repositoryDirectory, "Docs/index.html"),
    generateDocumentationSite(metadata)
  ],
  [
    path.join(editorsDirectory, "JetBrains/src/main/resources/icons/frog_normal.ico"),
    frogIconIco
  ],
  [
    path.join(editorsDirectory, "JetBrains/src/main/resources/icons/frog_normal.png"),
    frogIconPng
  ],
  [
    path.join(editorsDirectory, "VSCode/icons/frog_normal.ico"),
    frogIconIco
  ],
  [
    path.join(editorsDirectory, "VSCode/icons/frog_normal.png"),
    frogIconPng
  ],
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
    path.join(editorsDirectory, "VSCode/syntaxes/froglet-interface.tmLanguage.json"),
    asJson(generateInterfaceTextMateGrammar(metadata))
  ],
  [
    path.join(editorsDirectory, "VSCode/syntaxes/froglet-project.tmLanguage.json"),
    asJson(generateProjectTextMateGrammar(metadata))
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

for (const [fileName, source] of packagedInterfaceSources) {
  outputs.set(path.join(editorsDirectory, "VSCode/interfaces", fileName), source);
  outputs.set(path.join(editorsDirectory, "JetBrains/src/main/resources/froglet-interfaces", fileName), source);
}

// The language registry (Editors/Languages, LILYFRAME_FLETX_MOSS_PLAN.md §4.1): which files are which language, in
// every editor. froglet-language.json stays the source of Froglet's syntax; the registry owns the identity, and the two
// must agree on what they both say.
const languagesDirectory = path.join(editorsDirectory, "Languages");
const registry = await loadRegistry(languagesDirectory);
checkRegistryAgreesWithMetadata(registry, metadata);
for (const [outputPath, source] of await registryOutputs(registry)) {
  outputs.set(outputPath, source);
}

validateGeneratedOutputPaths(outputs.keys());

let hasDrift = false;
for (const [outputPath, expected] of outputs) {
  let actual = Buffer.alloc(0);
  try {
    actual = await readFile(outputPath);
  } catch {
    // A missing generated file is reported as drift below or written during generation.
  }

  // A text output is compared without its line endings: a Windows checkout (core.autocrlf) holds CRLF, and rewriting
  // keeps the file's own ending.
  const isText = !Buffer.isBuffer(expected);
  const expectedBytes = isText ? Buffer.from(expected, "utf8") : expected;
  const same = isText
    ? actual.toString("utf8").replace(/\r\n/gu, "\n") === expected.replace(/\r\n/gu, "\n")
    : actual.equals(expectedBytes);
  if (checkOnly) {
    if (!same) {
      console.error(`Generated file is stale: ${path.relative(editorsDirectory, outputPath)}`);
      hasDrift = true;
    }
  } else if (!same) {
    const keepsCrlf = isText && actual.includes("\r\n");
    await mkdir(path.dirname(outputPath), { recursive: true });
    await writeFile(outputPath, keepsCrlf ? Buffer.from(expected.replace(/\r?\n/gu, "\r\n"), "utf8") : expectedBytes);
    console.log(`Generated ${path.relative(editorsDirectory, outputPath)}`);
  }
}

if (hasDrift) {
  process.exitCode = 1;
}

function validateGeneratedOutputPaths(outputPaths) {
  const repositoryRoot = path.resolve(repositoryDirectory);
  const documentationDirectory = path.join(repositoryRoot, "Docs");
  const generatedDocumentationPath = path.join(documentationDirectory, "index.html");

  for (const outputPath of outputPaths) {
    const absolutePath = path.resolve(outputPath);
    const relativePath = path.relative(repositoryRoot, absolutePath);
    assert.ok(relativePath !== ".." && !relativePath.startsWith(`..${path.sep}`) && !path.isAbsolute(relativePath),
      `Generated output must stay inside the repository: ${outputPath}`);

    const documentationRelativePath = path.relative(documentationDirectory, absolutePath);
    const isDocumentationOutput = documentationRelativePath !== ".." &&
      !documentationRelativePath.startsWith(`..${path.sep}`) && !path.isAbsolute(documentationRelativePath);
    if (isDocumentationOutput) {
      // Docs/index.html is generated; the guide and any other documentation are hand-authored.
      assert.equal(absolutePath, generatedDocumentationPath,
        `Only Docs/index.html may be generated under Docs/: ${outputPath}`);
    }
  }
}

/**
 * Whether a native signature's type is built from known types: a name, its type arguments, and an optional nullable
 * suffix, as in `List<Int>` or `Any?`.
 */
function isKnownTypeExpression(typeNames, type) {
  const match = /^([A-Za-z_][A-Za-z0-9_]*)(?:<(.+)>)?\??$/u.exec(type);
  if (!match || !typeNames.includes(match[1])) {
    return false;
  }
  return match[2] === undefined ||
    match[2].split(",").every((argument) => isKnownTypeExpression(typeNames, argument.trim()));
}

function validateMetadata(value) {
  assert.equal(value.schemaVersion, 14, "Unsupported metadata schema version.");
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
  assert.ok(value.keywords.declaration.includes("include"), "include must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("as"), "as must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("export"), "export must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("exclude"), "exclude must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("class"), "class must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("struct"), "struct must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("static"), "static must be an implemented member modifier.");
  assert.ok(value.keywords.declaration.includes("init"), "init must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("ref"), "ref must be an implemented declaration keyword.");
  assert.ok(value.keywords.declaration.includes("abstract"), "abstract must be implemented.");
  assert.ok(value.keywords.declaration.includes("interface"), "interface must be implemented.");
  assert.ok(value.keywords.declaration.includes("extends"), "extends must be implemented.");
  assert.ok(value.keywords.declaration.includes("override"), "override must be implemented.");
  assert.ok(value.keywords.declaration.includes("use"), "use must be an extension activation declaration keyword.");
  assert.ok(value.keywords.control.includes("for"), "for must be an implemented control keyword.");
  assert.ok(value.keywords.control.includes("in"), "in must be an implemented control keyword.");
  assert.ok(!implementedKeywords.includes("step") && !value.futureKeywords.includes("step"),
    "step is contextual and must remain an ordinary identifier token.");
  assert.deepEqual(value.keywords.context, ["super", "this"]);
  assert.ok(value.punctuation.includes(":"), "Colon punctuation is required for type annotations.");
  assert.ok(value.punctuation.includes("[") && value.punctuation.includes("]"),
    "Collection punctuation requires square brackets.");
  assert.ok(value.punctuation.includes("@"), "Annotation prefix punctuation is required.");

  assert.equal(value.modules.sourceExtension, ".flet");
  assert.equal(value.modules.resolutionBase, "entryDirectory");
  assert.equal(value.modules.privateByDefault, true);
  assert.deepEqual(value.modules.exportedDeclarations, ["function", "entryClass", "entryTypedGlobal"]);
  assert.deepEqual(
    value.modules.importedFileTopLevels,
    ["import", "exclude", "privateFunction", "exportedFunction"]
  );
  assert.equal(value.modules.supportsAliases, true);
  assert.equal(value.modules.supportsGroupedImports, true);
  assert.equal(value.modules.supportsWildcards, true);
  assert.equal(value.modules.supportsReExports, false);
  assert.equal(value.modules.supportsQualifiedCalls, true);
  assert.equal(value.modules.projectManifest.fileName, "project.pad");
  assert.equal(value.modules.projectManifest.legacyFileName, "froglet.fletproj");
  assert.equal(value.modules.projectManifest.declarationKeyword, "include");
  assert.deepEqual(value.modules.projectManifest.defaultAutoIncludes, ["std"]);
  assert.equal(value.modules.projectManifest.existingManifestReplacesDefault, true);
  assert.equal(value.modules.projectManifest.sourceExclusionKeyword, "exclude");
  assert.equal(value.modules.projectManifest.startupKeyword, "startup");
  assert.deepEqual(value.modules.projectManifest.startupTargets, ["root", "function", "event"]);
  assert.equal(value.modules.projectManifest.startupFileExtension, ".flet");
  assert.equal(value.modules.projectManifest.startupPathPolicy, "manifestRelativeSafe");
  assert.equal(value.modules.projectManifest.maxStartupDeclarations, 1);
  assert.deepEqual(value.modules.projectManifest.runnerOverrides, ["root", "function", "event"]);
  assert.equal(value.modules.projectManifest.featureKeyword, "feature");
  assert.deepEqual(value.modules.projectManifest.featurePermissions,
    ["declarative", "runtime", "compiler", "native"]);

  assert.deepEqual(value.extensionArchitecture.permissionLevels.map((level) => level.id),
    ["declarative", "runtime", "compiler", "native"]);
  assert.equal(value.extensionArchitecture.include.keyword, "include");
  assert.equal(value.extensionArchitecture.include.resolves, "moduleAndApiAvailability");
  assert.equal(value.extensionArchitecture.include.supportsAliases, true);
  assert.equal(value.extensionArchitecture.include.aliasSyntax, "include <qualified.module> as <alias>");
  assert.equal(value.extensionArchitecture.use.keyword, "use");
  assert.equal(value.extensionArchitecture.use.scope, "module");
  assert.ok(value.extensionArchitecture.use.activates.includes("annotations"));
  assert.ok(value.extensionArchitecture.use.manifestFields.includes("generators"));
  assert.equal(value.extensionArchitecture.annotations.prefix, "@");
  assert.equal(value.extensionArchitecture.annotations.requireUse, true);
  assert.equal(value.extensionArchitecture.annotations.declaredByManifests, true);
  assert.deepEqual(value.extensionArchitecture.annotations.known, []);
  assert.equal(value.extensionArchitecture.pluginPermissions.grammarRewrite, "forbidden");

  assert.equal(value.interfaces.extension, ".fleti");
  assert.equal(value.interfaces.readOnlyDeclarations, true);
  assert.deepEqual(value.interfaces.keywords, ["module", "native", "fun", "init", "type", "property", "event", "ref"]);
  assert.ok(value.interfaces.modules.some((entry) =>
    entry.name === "std" && entry.fileName === "std.fleti" &&
    entry.sourcePath === "Bundled/std.core/interfaces/std.fleti"));
  assert.ok(value.interfaces.modules.some((entry) =>
    entry.name === "core" && entry.fileName === "core.fleti" &&
    entry.sourcePath === "EngineContracts/core.fleti"));
  assert.ok(value.interfaces.modules.some((entry) =>
    entry.name === "std.http" && entry.fileName === "http.fleti" &&
    entry.sourcePath === "Bundled/std.http/interfaces/http.fleti"));

  assert.equal(value.variables.supportsNameFirst, true);
  assert.equal(value.variables.supportsTypeFirst, true);
  assert.equal(value.variables.typeFirstVarOptional, true);
  assert.equal(value.variables.typeFirstConstExplicit, true);
  assert.equal(value.variables.preserveDeclarationLayout, true);
  assert.equal(value.nullability.supportsSuffix, true);
  assert.equal(value.nullability.suffix, "?");
  assert.deepEqual(value.nullability.invalidTypes, ["T??", "Null?", "Void?", "var?"]);
  assert.equal(value.nullability.initializerOptional, true);
  assert.equal(value.nullability.defaults.numeric, "zero");
  assert.equal(value.nullability.defaults.class, "parameterlessInitOrDefaultableFields");
  assert.equal(value.references.keyword, "ref");
  assert.equal(value.references.parameterModifier, true);
  assert.equal(value.references.callSiteModifier, true);
  assert.equal(value.references.aliasCanonicalSyntax, "ref name = target");
  assert.equal(value.references.aliasAlternateSyntax, "ref var name = target");
  assert.equal(value.references.aliasScope, "callableLocal");
  assert.equal(value.references.eventParameters, false);
  assert.equal(value.references.typeCompatibility, "invariant");
  assert.deepEqual(value.references.targetKinds,
    ["mutableVariable", "mutableField", "writableNativeProperty", "listIndex", "mapIndex"]);
  assert.deepEqual(value.references.compoundAssignmentOperators, ["+=", "-=", "*=", "/=", "%="]);
  assert.equal(value.references.compoundMemberAndIndexAssignment, true);
  assert.equal(value.references.directWritableNativePropertyAssignment, true);
  assert.equal(value.references.generatedCSharpModifier, "ref");

  assert.equal(value.classes.entryModuleOnly, true);
  assert.equal(value.classes.importable, false);
  assert.equal(value.classes.exportable, true);
  assert.equal(value.classes.generatedClassSuffix, "Flet");
  assert.equal(value.classes.generatedGlobalGetterPrefix, "Get");
  assert.deepEqual(value.classes.runtimeApiTypes, [
    "IFletRuntimeExports", "FletObjectHandle", "FletFieldHandle", "FletMethodHandle", "FletInvocationResult"
  ]);
  assert.equal(value.classes.generatedMethodsRealTimeCertified, false);
  assert.equal(value.classes.constructorArguments, true);
  assert.equal(value.classes.constructorMayAllocate, true);
  assert.equal(value.classes.constructorRealTimeSafe, false);
  assert.equal(value.classes.constructorKeyword, "init");
  assert.equal(value.classes.maximumConstructors, 1);
  assert.equal(value.classes.constructorParameters, true);
  assert.equal(value.classes.implicitThisReturn, true);
  assert.equal(value.classes.explicitReturnValue, false);
  assert.equal(value.classes.constFieldInitialization, false);
  assert.equal(value.classes.readonlyFieldInitialization, true);
  assert.deepEqual(value.classes.fieldDeclarations, ["var", "const"]);
  assert.deepEqual(value.classes.fieldModifiers, ["private", "readonly", "static"]);
  assert.equal(value.classes.privateFieldsInGeneratedWrappers, false);
  assert.deepEqual(value.classes.getterOnlyWrapperModifiers, ["const", "readonly"]);
  assert.equal(value.classes.supportsTypeFirstFields, true);
  assert.equal(value.classes.fieldDefaults, "literal");
  assert.equal(value.classes.methods, true);
  assert.equal(value.classes.thisKeyword, "this");
  assert.equal(value.classes.staticMembers, true);
  assert.equal(value.classes.inheritance, true);
  assert.equal(value.classes.singleBaseClass, true);
  assert.equal(value.classes.extendsKeyword, "extends");
  assert.equal(value.classes.interfaces, true);
  assert.equal(value.classes.interfaceInheritance, true);
  assert.equal(value.classes.multipleInterfaces, true);
  assert.equal(value.classes.interfaceListSeparator, ":");
  assert.equal(value.classes.abstractClasses, true);
  assert.equal(value.classes.abstractMethodKeyword, "abstract");
  assert.equal(value.classes.interfaceMethodsRequireNoBody, true);
  assert.equal(value.classes.abstractMethodsRequireNoBody, true);
  assert.equal(value.classes.concreteMethodsRequireBody, true);
  assert.equal(value.classes.dynamicMethodDispatch, true);
  assert.equal(value.classes.inheritedFieldAccess, true);
  assert.equal(value.classes.interfaceInstantiation, false);
  assert.equal(value.classes.abstractClassInstantiation, false);
  assert.equal(value.classes.identityEquality, true);
  assert.equal(value.classes.stableIdentityHash, true);
  assert.equal(value.classes.valueMethods, true);
  assert.deepEqual(value.classes.valueMethodSignatures, [
    "toString(): String", "equals(other: ExactClassName): Bool", "hashCode(): Int"
  ]);
  assert.equal(value.classes.equalsHashCodePairRequired, true);
  assert.deepEqual(value.classes.toStringConsumers, ["print", "display"]);
  assert.deepEqual(value.classes.equalsConsumers, ["equality", "listSearch", "mapKeyEquality"]);
  assert.equal(value.classes.hashCodeConsumer, "mapBuckets");

  assert.equal(value.collections.listType, "List");
  assert.equal(value.collections.mapType, "Map");
  assert.deepEqual(value.collections.genericTypes,
    ["List", "Map", "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap", "SortedSet", "SortedMap",
      "SlotMap"]);
  assert.equal(value.collections.recursiveTypeReferences, true);
  assert.equal(value.collections.listElementInference, true);
  assert.equal(value.collections.mixedIntFloatElementType, "Float");
  assert.equal(value.collections.widerNumericElementType, "Number");
  assert.equal(value.collections.incompatibleElementType, "Any");
  assert.equal(value.collections.explicitAnyListIsDynamic, true);
  assert.deepEqual(value.collections.elementTypePropagation, ["index", "removeAt", "for", "add"]);
  assert.equal(value.collections.negativeIndexes, true);
  assert.equal(value.collections.slices, true);
  assert.equal(value.collections.sliceSyntax, "list[start:end:step]");
  assert.equal(value.collections.sliceBoundsOptional, true);
  assert.equal(value.collections.slicePreservesElementType, true);
  assert.equal(value.collections.sliceMayAllocate, true);
  assert.equal(value.collections.sliceRealTimeSafe, false);
  assert.equal(value.collections.sliceZeroStepAllowed, false);
  assert.equal(value.collections.iteration, true);
  assert.equal(value.collections.iterationSyntax, "for (item in collection)");
  assert.equal(value.collections.iterationItemType, "Any");
  assert.equal(value.collections.iterationVariableScope, "body");
  assert.deepEqual(value.collections.supportedIterationTypes,
    ["List", "Map", "Set", "Deque", "PersistentList", "PersistentMap", "SortedSet", "SortedMap", "SlotMap"]);
  assert.equal(value.collections.listIterationValue, "value");
  assert.equal(value.collections.mapIterationValue, "key");
  assert.equal(value.collections.evaluateCollectionOnce, true);
  assert.equal(value.collections.iterationMayAllocate, false);
  assert.equal(value.collections.iterationRealTimeSafe, true);
  assert.equal(value.collections.mutationDuringIterationAllowed, false);
  assert.equal(value.collections.rangeIteration, true);
  assert.equal(value.collections.rangeSyntax, "for (item in start..end step amount)");
  assert.equal(value.collections.rangeExpressionContext, "for");
  assert.equal(value.collections.rangeItemType, "Int");
  assert.equal(value.collections.rangeStartInclusive, true);
  assert.equal(value.collections.rangeEndExclusive, true);
  assert.equal(value.collections.rangeDefaultStep, 1);
  assert.equal(value.collections.rangePositiveStep, true);
  assert.equal(value.collections.rangeNegativeStep, true);
  assert.equal(value.collections.rangeZeroStepAllowed, false);
  assert.equal(value.collections.rangeExpressionsEvaluatedOnce, true);
  assert.equal(value.collections.rangeMayAllocate, false);
  assert.equal(value.collections.rangeRealTimeSafe, true);
  assert.equal(value.collections.contextualStepIdentifier, "step");
  assert.equal(value.collections.stepGloballyReserved, false);
  assert.equal(value.collections.cStyleIteration, false);
  assert.equal(value.collections.typedIterationVariable, false);
  assert.equal(value.collections.destructuringIteration, false);
  assert.equal(value.collections.generalMembershipOperator, false);
  assert.equal(value.collections.loopControl, true);
  assert.equal(value.collections.loopControlScope, "loop");
  assert.equal(value.collections.breakTarget, "innermostLoopExit");
  assert.deepEqual(value.collections.continueTargets, {
    while: "condition",
    collectionFor: "increment",
    rangeFor: "increment"
  });
  assert.equal(value.collections.bareIdentifierMapKeys, true);
  assert.equal(value.collections.trailingCommas, true);
  assert.equal(value.collections.multilineLiterals, true);
  assert.equal(value.collections.literalMayAllocate, true);
  assert.equal(value.collections.literalRealTimeSafe, false);
  assert.equal(value.collections.listIndexAssignmentRealTimeSafe, true);
  assert.equal(value.collections.mapIndexAssignmentRealTimeSafe, false);
  assert.equal(value.collections.stableIdentityHash, true);

  const typeNames = value.types.map((type) => type.name);
  assert.equal(new Set(typeNames).size, typeNames.length, "Type names must be unique.");
  assert.deepEqual(
    typeNames.filter((name) => name !== "Sprite").sort(),
    [
      "Any", "Bool", "Byte", "Deque", "Disposable", "Duration", "Error", "Float", "Float32", "Float64", "Future", "Int", "Int16",
      "Int32", "Int64",
      "Int8", "List", "Map", "Null", "Number", "Optional", "PersistentList", "PersistentMap", "PriorityQueue", "Set",
      "SlotMap", "SortedMap", "SortedSet", "String", "UInt16", "UInt32", "UInt64", "UInt8", "Void", "Worker",
      "WorkerChannel"
    ],
    "Canonical built-in types must match Froglet."
  );
  assert.ok(typeNames.includes("Sprite"), "The Core Sprite native type is required.");

  const memberKeys = new Set();
  for (const member of value.typeMembers) {
    assert.ok(typeNames.includes(member.type), `Unknown member receiver type: ${member.type}`);
    assert.ok(typeNames.includes(member.returnType) ||
      elementCollectionTypes.has(member.type) && member.returnType === "T",
      `Unknown member return type: ${member.returnType}`);
    assert.ok(!memberKeys.has(`${member.type}.${member.name}`), `Duplicate member: ${member.type}.${member.name}`);
    assert.equal(typeof (member.isWritable ?? false), "boolean");
    memberKeys.add(`${member.type}.${member.name}`);
  }
  for (const symbol of value.nativeSymbols) {
    // `Never` is produced by the checker and written by no source file, so it is a return type only: std's panic.
    assert.ok(symbol.returnType === "Never" || isKnownTypeExpression(typeNames, symbol.returnType),
      `Unknown native return type: ${symbol.returnType}`);
    assert.equal(typeof symbol.isVariadic, "boolean", `Missing variadic metadata for ${symbol.name}`);
    assert.ok(Array.isArray(symbol.parameters), `Missing parameter metadata for ${symbol.name}`);
    let foundOptional = false;
    for (const parameter of symbol.parameters) {
      assert.ok(isKnownTypeExpression(typeNames, parameter.type), `Unknown native parameter type: ${parameter.type}`);
      assert.ok(parameter.description?.length > 0, `Missing native parameter documentation: ${symbol.name}.${parameter.name}`);
      assert.ok(!foundOptional || parameter.optional,
        `Required native parameter follows an optional parameter: ${symbol.name}.${parameter.name}`);
      foundOptional ||= parameter.optional === true;
    }
    assert.ok(!symbol.isVariadic || symbol.parameters.length > 0,
      `Variadic native symbol requires a final parameter: ${symbol.name}`);
  }

  const diagnosticCodes = value.diagnostics.map((diagnostic) => diagnostic.code);
  assert.equal(new Set(diagnosticCodes).size, diagnosticCodes.length, "Diagnostic codes must be unique.");
  for (const requiredCode of [
    "FLET1102", "FLET1105", "FLET1106", "FLET1107",
    "FLET1205", "FLET1206", "FLET1214", "FLET1215", "FLET1216", "FLET1217", "FLET1218", "FLET1219",
    "FLET1220", "FLET1221", "FLET1222", "FLET1223", "FLET1224", "FLET1225", "FLET1226", "FLET1227",
    "FLET1228", "FLET1229", "FLET1230", "FLET1231", "FLET1233",
    "FLET1301", "FLET1302", "FLET1303", "FLET1304", "FLET1305", "FLET1306", "FLET1307", "FLET1308", "FLET1309", "FLET1310",
    "FLET1401", "FLET1402", "FLET1403", "FLET1404", "FLET1405", "FLET1407", "FLET1408", "FLET1409", "FLET1410",
    "FLET1411", "FLET1412", "FLET1413", "FLET1415", "FLET1416", "FLET1417", "FLET1418", "FLET1419",
    "FLET1420", "FLET1421", "FLET1422", "FLET1423", "FLET1424", "FLET1425", "FLET1426", "FLET1427", "FLET1428",
    "FLET1501", "FLET1502", "FLET1503", "FLET1504", "FLET1505", "FLET1506", "FLET1507", "FLET1508",
    "FLET1601", "FLET1602", "FLET1603", "FLET1604", "FLET1605", "FLET1606",
    "FLET2005", "FLET2006", "FLET2007", "FLET2008", "FLET2401", "FLET2402", "FLET2403",
    "FLET2501", "FLET2502", "FLET2503", "FLET2504", "FLET2505", "FLET2506", "FLET3003", "FLET3004",
    "FLET3201", "FLET3202", "FLET3301", "FLET3302", "FLET3303",
    "FLET4005", "FLET4006", "FLET4007",
    "FROGGEN101", "FROGGEN102", "FROGGEN103", "FROGGEN104", "FROGGEN105", "FROGGEN106",
    "FROGGEN107", "FROGGEN108", "FROGGEN109", "FROGGEN110", "FROGGEN111", "FROGGEN112",
    "FROGGEN113", "FROGGEN114"
  ]) {
    assert.ok(diagnosticCodes.includes(requiredCode), `Missing diagnostic metadata for ${requiredCode}.`);
  }

  const operators = Object.values(value.operators).flat();
  assert.ok(operators.length > 0, "At least one operator is required.");
  for (const operator of value.references.compoundAssignmentOperators) {
    assert.ok(value.operators.assignment.includes(operator), `Missing compound assignment operator ${operator}.`);
  }
  assert.ok(value.brackets.some(([open, close]) => open === "{" && close === "}"));
  assert.ok(value.brackets.some(([open, close]) => open === "(" && close === ")"));
  assert.ok(value.brackets.some(([open, close]) => open === "[" && close === "]"));
}

function enrichNativeMemberMetadata(value, sources) {
  const descriptors = new Map();
  for (const module of value.interfaces.modules) {
    const source = sources.get(module.fileName);
    let currentType;
    let documentation = [];
    for (const rawLine of source.split(/\r?\n/u)) {
      const line = rawLine.trim();
      if (line.startsWith("///")) {
        documentation.push(line.slice(3).trim());
        continue;
      }
      const typeMatch = /^native type ([A-Za-z_][A-Za-z0-9_]*) \{$/u.exec(line);
      if (typeMatch) {
        currentType = typeMatch[1];
        documentation = [];
        continue;
      }
      if (line === "}") {
        currentType = undefined;
        documentation = [];
        continue;
      }
      const functionMatch = /^native fun ([A-Za-z_][A-Za-z0-9_]*\([^;]*\): ([A-Za-z_][A-Za-z0-9_]*\??));$/u
        .exec(line);
      const propertyMatch = /^native property ([A-Za-z_][A-Za-z0-9_]*): ([A-Za-z_][A-Za-z0-9_]*);$/u.exec(line);
      if (currentType && (functionMatch || propertyMatch)) {
        const signature = functionMatch ? functionMatch[1] : `${propertyMatch[1]}: ${propertyMatch[2]}`;
        const name = functionMatch ? signature.slice(0, signature.indexOf("(")) : propertyMatch[1];
        const parameters = functionMatch
          ? parseInterfaceParameters(signature, documentation)
          : [];
        const safety = parseInterfaceSafety(documentation);
        descriptors.set(`${currentType}.${name}`, {
          signature,
          returnType: functionMatch ? functionMatch[2] : propertyMatch[2],
          parameters,
          isVariadic: parameters.some((parameter) => parameter.variadic),
          module: module.name,
          interfaceFileName: module.fileName,
          documentation: documentation.find((entry) =>
            entry.length > 0 && !entry.startsWith("@param ") && !entry.startsWith("Real-time:") &&
              !entry.startsWith("Writable:")) ?? "",
          isWritable: parseInterfaceWritable(documentation),
          ...safety
        });
      }
      if (line.length > 0 && !line.startsWith("//")) {
        documentation = [];
      }
    }
  }
  value.typeMembers = value.typeMembers.map((member) => {
    const descriptor = descriptors.get(`${member.type}.${member.name}`);
    assert.ok(descriptor, `Missing .fleti declaration for ${member.type}.${member.name}.`);
    const merged = {
      ...member,
      ...descriptor,
      isWritable: descriptor.isWritable ?? member.isWritable ?? false
    };
    if (elementCollectionTypes.has(member.type) && /\bT\b/u.test(member.signature)) {
      merged.signature = member.signature;
      merged.returnType = member.returnType;
      if (member.kind === "method") {
        const semanticParameters = parseInterfaceParameters(member.signature, []);
        merged.parameters = descriptor.parameters.map((parameter, index) => ({
          ...parameter,
          type: semanticParameters[index]?.type ?? parameter.type
        }));
      }
    }
    return merged;
  });
}

function parseInterfaceParameters(signature, documentation) {
  const open = signature.indexOf("(");
  const close = signature.lastIndexOf(")");
  const source = signature.slice(open + 1, close).trim();
  if (source.length === 0) {
    return [];
  }
  const descriptions = new Map(documentation
    .map((entry) => /^@param ([A-Za-z_][A-Za-z0-9_]*) (.+)$/u.exec(entry))
    .filter(Boolean)
    .map((match) => [match[1], match[2]]));
  return splitTopLevelParameters(source).map((entry) => {
    // Keep a collection type such as List<UInt8> together when reading the interface.
    const match = /^([A-Za-z_][A-Za-z0-9_]*)(\?)?: ([A-Za-z_][A-Za-z0-9_]*(?:<[^();]+>)?\??|fun\(.*\): [A-Za-z_][A-Za-z0-9_]*\??)(\.\.\.)?$/u
      .exec(entry.trim());
    assert.ok(match, `Unsupported .fleti parameter: ${entry.trim()}.`);
    return {
      name: match[1],
      type: match[3],
      optional: Boolean(match[2]),
      variadic: Boolean(match[4]),
      description: descriptions.get(match[1]) ?? ""
    };
  });
}

// Splits a parameter list on the commas that separate parameters, not on those inside a function type.
function splitTopLevelParameters(source) {
  const parts = [];
  let depth = 0;
  let start = 0;
  for (let index = 0; index < source.length; index++) {
    const character = source[index];
    if (character === "(" || character === "<") depth++;
    else if (character === ")" || character === ">") depth--;
    else if (character === "," && depth === 0) {
      parts.push(source.slice(start, index));
      start = index + 1;
    }
  }
  parts.push(source.slice(start));
  return parts;
}

function parseInterfaceSafety(documentation) {
  const line = documentation.find((entry) => entry.startsWith("Real-time:"));
  assert.ok(line, "Native member declaration is missing real-time/allocation documentation.");
  const match = /^Real-time: (safe|unsafe)\. Allocation: (none|possible)\.$/u.exec(line);
  assert.ok(match, `Invalid .fleti safety documentation: ${line}.`);
  return { realTimeSafe: match[1] === "safe", mayAllocate: match[2] === "possible" };
}

function parseInterfaceWritable(documentation) {
  const line = documentation.find((entry) => entry.startsWith("Writable:"));
  if (!line) return undefined;
  const match = /^Writable: (yes|no)\.$/u.exec(line);
  assert.ok(match, `Invalid .fleti writable documentation: ${line}.`);
  return match[1] === "yes";
}

function addWritableInterfaceDocumentation(source, fileName, value) {
  const moduleName = value.interfaces.modules.find((entry) => entry.fileName === fileName)?.name;
  const output = [];
  let currentType;
  for (const rawLine of source.split(/(?<=\n)/u)) {
    const line = rawLine.replace(/\r?\n$/u, "").trim();
    const type = /^native type ([A-Za-z_][A-Za-z0-9_]*) \{$/u.exec(line);
    if (type) currentType = type[1];
    const property = /^native property ([A-Za-z_][A-Za-z0-9_]*):/u.exec(line);
    if (currentType && property && !output.at(-1)?.includes("/// Writable:")) {
      const member = value.typeMembers.find((candidate) =>
        candidate.module === moduleName && candidate.type === currentType && candidate.name === property[1]);
      const indentation = rawLine.match(/^\s*/u)?.[0] ?? "";
      const newline = rawLine.endsWith("\r\n") ? "\r\n" : "\n";
      output.push(`${indentation}/// Writable: ${member?.isWritable ? "yes" : "no"}.${newline}`);
    }
    output.push(rawLine);
    if (line === "}") currentType = undefined;
  }
  return output.join("");
}

function validateEnrichedNativeMembers(value) {
  for (const member of value.typeMembers) {
    assert.ok(Array.isArray(member.parameters), `${member.type}.${member.name} parameters are missing.`);
    assert.equal(typeof member.isVariadic, "boolean");
    assert.equal(typeof member.isWritable, "boolean");
    assert.ok(member.module.length > 0 && member.interfaceFileName.endsWith(".fleti"));
    for (const parameter of member.parameters) {
      assert.ok(parameter.description.length > 0,
        `${member.type}.${member.name}.${parameter.name} parameter documentation is missing.`);
    }
  }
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
  const snippets = value.snippets;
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
    `    public static final InterfaceSystem INTERFACES = new InterfaceSystem(\n` +
    `        ${javaString(value.interfaces.extension)},\n` +
    `        ${value.interfaces.readOnlyDeclarations},\n` +
    `        ${javaSet(value.interfaces.keywords)},\n` +
    `        List.of(\n` +
    value.interfaces.modules.map((entry) =>
      `            new InterfaceModule(${javaString(entry.name)}, ${javaString(entry.fileName)}, ` +
      `${javaString(entry.sourcePath)})`)
      .join(",\n") + `\n        )\n` +
    `    );\n` +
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
    `        ${value.modules.supportsQualifiedCalls},\n` +
    `        new ProjectManifest(\n` +
    `            ${javaString(value.modules.projectManifest.fileName)},\n` +
    `            ${javaString(value.modules.projectManifest.legacyFileName)},\n` +
    `            ${javaString(value.modules.projectManifest.declarationKeyword)},\n` +
    `            ${javaString(value.modules.projectManifest.commentPrefix)},\n` +
    `            ${value.modules.projectManifest.optionalSemicolon},\n` +
    `            ${javaString(value.modules.projectManifest.discovery)},\n` +
    `            ${javaList(value.modules.projectManifest.defaultAutoIncludes)},\n` +
    `            ${value.modules.projectManifest.existingManifestReplacesDefault},\n` +
    `            ${javaString(value.modules.projectManifest.sourceExclusionKeyword)},\n` +
    `            ${javaString(value.modules.projectManifest.startupKeyword)},\n` +
    `            ${javaList(value.modules.projectManifest.startupTargets)},\n` +
    `            ${javaString(value.modules.projectManifest.startupFileExtension)},\n` +
    `            ${javaString(value.modules.projectManifest.startupPathPolicy)},\n` +
    `            ${value.modules.projectManifest.maxStartupDeclarations},\n` +
    `            ${javaList(value.modules.projectManifest.runnerOverrides)},\n` +
    `            ${javaString(value.modules.projectManifest.featureKeyword)},\n` +
    `            ${javaList(value.modules.projectManifest.featurePermissions)}\n` +
    `        )\n` +
    `    );\n` +
    `    public static final List<String> EXTENSION_PERMISSION_LEVELS = ${javaList(
      value.extensionArchitecture.permissionLevels.map((level) => level.id))};\n` +
    `    public static final String INCLUDE_ALIAS_SYNTAX = ${javaString(
      value.extensionArchitecture.include.aliasSyntax)};\n` +
    `    public static final String USE_KEYWORD = ${javaString(value.extensionArchitecture.use.keyword)};\n` +
    `    public static final String ANNOTATION_PREFIX = ${javaString(value.extensionArchitecture.annotations.prefix)};\n` +
    `    public static final List<String> ANNOTATION_NAMES = ${javaList(
      value.extensionArchitecture.annotations.known.map((entry) => entry.name))};\n` +
    `    public static final ClassSystem CLASSES = new ClassSystem(\n` +
    `        ${value.classes.entryModuleOnly},\n` +
    `        ${value.classes.importable},\n` +
    `        ${value.classes.exportable},\n` +
    `        ${javaString(value.classes.generatedClassSuffix)},\n` +
    `        ${javaString(value.classes.generatedGlobalGetterPrefix)},\n` +
    `        ${javaList(value.classes.runtimeApiTypes)},\n` +
    `        ${value.classes.generatedMethodsRealTimeCertified},\n` +
    `        ${value.classes.constructorArguments},\n` +
    `        ${value.classes.constructorMayAllocate},\n` +
    `        ${value.classes.constructorRealTimeSafe},\n` +
    `        ${javaString(value.classes.constructorKeyword)},\n` +
    `        ${value.classes.maximumConstructors},\n` +
    `        ${value.classes.constructorParameters},\n` +
    `        ${value.classes.implicitThisReturn},\n` +
    `        ${value.classes.explicitReturnValue},\n` +
    `        ${value.classes.constFieldInitialization},\n` +
    `        ${value.classes.readonlyFieldInitialization},\n` +
    `        ${javaList(value.classes.fieldDeclarations)},\n` +
    `        ${javaList(value.classes.fieldModifiers)},\n` +
    `        ${value.classes.privateFieldsInGeneratedWrappers},\n` +
    `        ${javaList(value.classes.getterOnlyWrapperModifiers)},\n` +
    `        ${value.classes.supportsTypeFirstFields},\n` +
    `        ${javaString(value.classes.fieldDefaults)},\n` +
    `        ${value.classes.methods},\n` +
    `        ${javaString(value.classes.thisKeyword)},\n` +
    `        ${value.classes.staticMembers},\n` +
    `        ${value.classes.inheritance},\n` +
    `        ${value.classes.singleBaseClass},\n` +
    `        ${javaString(value.classes.extendsKeyword)},\n` +
    `        ${value.classes.interfaces},\n` +
    `        ${value.classes.interfaceInheritance},\n` +
    `        ${value.classes.multipleInterfaces},\n` +
    `        ${javaString(value.classes.interfaceListSeparator)},\n` +
    `        ${value.classes.abstractClasses},\n` +
    `        ${javaString(value.classes.abstractMethodKeyword)},\n` +
    `        ${value.classes.interfaceMethodsRequireNoBody},\n` +
    `        ${value.classes.abstractMethodsRequireNoBody},\n` +
    `        ${value.classes.concreteMethodsRequireBody},\n` +
    `        ${value.classes.dynamicMethodDispatch},\n` +
    `        ${value.classes.inheritedFieldAccess},\n` +
    `        ${value.classes.interfaceInstantiation},\n` +
    `        ${value.classes.abstractClassInstantiation},\n` +
    `        ${value.classes.identityEquality},\n` +
    `        ${value.classes.stableIdentityHash},\n` +
    `        ${value.classes.valueMethods},\n` +
    `        ${javaList(value.classes.valueMethodSignatures)},\n` +
    `        ${value.classes.equalsHashCodePairRequired},\n` +
    `        ${javaList(value.classes.toStringConsumers)},\n` +
    `        ${javaList(value.classes.equalsConsumers)},\n` +
    `        ${javaString(value.classes.hashCodeConsumer)}\n` +
    `    );\n` +
    `    public static final VariableDeclarations VARIABLES = new VariableDeclarations(\n` +
    `        ${value.variables.supportsNameFirst},\n` +
    `        ${value.variables.supportsTypeFirst},\n` +
    `        ${value.variables.typeFirstVarOptional},\n` +
    `        ${value.variables.typeFirstConstExplicit},\n` +
    `        ${value.variables.preserveDeclarationLayout}\n` +
    `    );\n` +
    `    public static final ReferenceSystem REFERENCES = new ReferenceSystem(\n` +
    `        ${javaString(value.references.keyword)},\n` +
    `        ${value.references.parameterModifier},\n` +
    `        ${value.references.callSiteModifier},\n` +
    `        ${javaString(value.references.aliasCanonicalSyntax)},\n` +
    `        ${javaString(value.references.aliasAlternateSyntax)},\n` +
    `        ${javaString(value.references.aliasScope)},\n` +
    `        ${value.references.eventParameters},\n` +
    `        ${javaString(value.references.typeCompatibility)},\n` +
    `        ${javaList(value.references.targetKinds)},\n` +
    `        ${javaList(value.references.compoundAssignmentOperators)},\n` +
    `        ${value.references.compoundMemberAndIndexAssignment},\n` +
    `        ${value.references.directWritableNativePropertyAssignment},\n` +
    `        ${javaString(value.references.generatedCSharpModifier)}\n` +
    `    );\n` +
    `    public static final String NULLABLE_SUFFIX = ${javaString(value.nullability.suffix)};\n` +
    `    public static final List<String> INVALID_NULLABLE_TYPES = ${javaList(value.nullability.invalidTypes)};\n` +
    `    public static final boolean NULLABLE_INITIALIZERS_OPTIONAL = ${value.nullability.initializerOptional};\n` +
    `    public static final CollectionSystem COLLECTIONS = new CollectionSystem(\n` +
    `        ${javaString(value.collections.listType)},\n` +
    `        ${javaString(value.collections.mapType)},\n` +
    `        ${javaList(value.collections.genericTypes)},\n` +
    `        ${value.collections.recursiveTypeReferences},\n` +
    `        ${value.collections.listElementInference},\n` +
    `        ${javaString(value.collections.mixedIntFloatElementType)},\n` +
    `        ${javaString(value.collections.widerNumericElementType)},\n` +
    `        ${javaString(value.collections.incompatibleElementType)},\n` +
    `        ${value.collections.explicitAnyListIsDynamic},\n` +
    `        ${javaList(value.collections.elementTypePropagation)},\n` +
    `        ${value.collections.negativeIndexes},\n` +
    `        ${value.collections.slices},\n` +
    `        ${javaString(value.collections.sliceSyntax)},\n` +
    `        ${value.collections.sliceBoundsOptional},\n` +
    `        ${value.collections.slicePreservesElementType},\n` +
    `        ${value.collections.sliceMayAllocate},\n` +
    `        ${value.collections.sliceRealTimeSafe},\n` +
    `        ${value.collections.sliceZeroStepAllowed},\n` +
    `        ${value.collections.iteration},\n` +
    `        ${javaString(value.collections.iterationSyntax)},\n` +
    `        ${javaString(value.collections.iterationItemType)},\n` +
    `        ${javaString(value.collections.iterationVariableScope)},\n` +
    `        ${javaList(value.collections.supportedIterationTypes)},\n` +
    `        ${javaString(value.collections.listIterationValue)},\n` +
    `        ${javaString(value.collections.mapIterationValue)},\n` +
    `        ${value.collections.evaluateCollectionOnce},\n` +
    `        ${value.collections.iterationMayAllocate},\n` +
    `        ${value.collections.iterationRealTimeSafe},\n` +
    `        ${value.collections.mutationDuringIterationAllowed},\n` +
    `        ${value.collections.rangeIteration},\n` +
    `        ${javaString(value.collections.rangeSyntax)},\n` +
    `        ${javaString(value.collections.rangeExpressionContext)},\n` +
    `        ${javaString(value.collections.rangeItemType)},\n` +
    `        ${value.collections.rangeStartInclusive},\n` +
    `        ${value.collections.rangeEndExclusive},\n` +
    `        ${value.collections.rangeDefaultStep},\n` +
    `        ${value.collections.rangePositiveStep},\n` +
    `        ${value.collections.rangeNegativeStep},\n` +
    `        ${value.collections.rangeZeroStepAllowed},\n` +
    `        ${value.collections.rangeExpressionsEvaluatedOnce},\n` +
    `        ${value.collections.rangeMayAllocate},\n` +
    `        ${value.collections.rangeRealTimeSafe},\n` +
    `        ${javaString(value.collections.contextualStepIdentifier)},\n` +
    `        ${value.collections.stepGloballyReserved},\n` +
    `        ${value.collections.cStyleIteration},\n` +
    `        ${value.collections.typedIterationVariable},\n` +
    `        ${value.collections.destructuringIteration},\n` +
    `        ${value.collections.generalMembershipOperator},\n` +
    `        ${value.collections.loopControl},\n` +
    `        ${javaString(value.collections.loopControlScope)},\n` +
    `        ${javaString(value.collections.breakTarget)},\n` +
    `        ${javaString(value.collections.continueTargets.while)},\n` +
    `        ${javaString(value.collections.continueTargets.collectionFor)},\n` +
    `        ${javaString(value.collections.continueTargets.rangeFor)},\n` +
    `        ${value.collections.bareIdentifierMapKeys},\n` +
    `        ${value.collections.trailingCommas},\n` +
    `        ${value.collections.multilineLiterals},\n` +
    `        ${value.collections.literalMayAllocate},\n` +
    `        ${value.collections.literalRealTimeSafe},\n` +
    `        ${value.collections.listIndexAssignmentRealTimeSafe},\n` +
    `        ${value.collections.mapIndexAssignmentRealTimeSafe},\n` +
    `        ${value.collections.stableIdentityHash}\n` +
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
      `            ${javaNativeParameterList(symbol.parameters)},\n` +
      `            ${symbol.isVariadic},\n` +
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
      `            ${javaNativeParameterList(member.parameters)},\n` +
      `            ${member.isVariadic},\n` +
      `            ${javaString(member.module)},\n` +
      `            ${javaString(member.interfaceFileName)},\n` +
      `            ${member.realTimeSafe},\n` +
      `            ${member.mayAllocate},\n` +
      `            ${member.isWritable},\n` +
      `            ${javaString(member.documentation)}\n` +
    `        )`).join(",\n") + `\n    );\n\n` +
    `    public static final List<DiagnosticInfo> DIAGNOSTICS = List.of(\n` +
    diagnostics.map((diagnostic) => {
      const code = javaString(diagnostic.code);
      const summary = javaString(diagnostic.summary);
      const singleLine = `        new DiagnosticInfo(${code}, ${summary})`;
      return singleLine.length <= 120
        ? singleLine
        : `        new DiagnosticInfo(\n            ${code},\n            ${summary}\n        )`;
    })
      .join(",\n") + `\n    );\n\n` +
    `    public static final List<Snippet> SNIPPETS = List.of(\n` +
    snippets.map((snippet) =>
      `        new Snippet(${javaString(snippet.label)}, ${javaString(snippet.detail)}, ` +
      `${javaString(snippet.insertText)})`).join(",\n") + `\n    );\n\n` +
    `    private FrogletGeneratedSyntax() {\n` +
    `    }\n\n` +
    `    public record TypeInfo(String name, String kind, String documentation) {\n` +
    `    }\n` +
    `\n    public record NativeSymbol(\n` +
    `        String name,\n` +
    `        String module,\n` +
    `        String signature,\n` +
    `        String returnType,\n` +
    `        List<NativeParameter> parameters,\n` +
    `        boolean isVariadic,\n` +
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
    `\n    public record NativeParameter(String name, String type, boolean optional, String description) {\n` +
    `    }\n` +
    `\n    public record TypeMember(\n` +
    `        String type,\n` +
    `        String name,\n` +
    `        String kind,\n` +
    `        String signature,\n` +
    `        String returnType,\n` +
    `        List<NativeParameter> parameters,\n` +
    `        boolean isVariadic,\n` +
    `        String module,\n` +
    `        String interfaceFileName,\n` +
    `        boolean realTimeSafe,\n` +
    `        boolean mayAllocate,\n` +
    `        boolean isWritable,\n` +
    `        String documentation\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record DiagnosticInfo(String code, String summary) {\n` +
    `    }\n` +
    `\n    public record Snippet(String label, String detail, String insertText) {\n` +
    `    }\n` +
    `\n    public record InterfaceSystem(\n` +
    `        String extension,\n` +
    `        boolean readOnlyDeclarations,\n` +
    `        Set<String> keywords,\n` +
    `        List<InterfaceModule> modules\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record InterfaceModule(String name, String fileName, String sourcePath) {\n` +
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
    `        boolean supportsQualifiedCalls,\n` +
    `        ProjectManifest projectManifest\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record ProjectManifest(\n` +
    `        String fileName,\n` +
    `        String legacyFileName,\n` +
    `        String declarationKeyword,\n` +
    `        String commentPrefix,\n` +
    `        boolean optionalSemicolon,\n` +
    `        String discovery,\n` +
    `        List<String> defaultAutoIncludes,\n` +
    `        boolean existingManifestReplacesDefault,\n` +
    `        String sourceExclusionKeyword,\n` +
    `        String startupKeyword,\n` +
    `        List<String> startupTargets,\n` +
    `        String startupFileExtension,\n` +
    `        String startupPathPolicy,\n` +
    `        int maxStartupDeclarations,\n` +
    `        List<String> runnerOverrides,\n` +
    `        String featureKeyword,\n` +
    `        List<String> featurePermissions\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record ClassSystem(\n` +
    `        boolean entryModuleOnly,\n` +
    `        boolean importable,\n` +
    `        boolean exportable,\n` +
    `        String generatedClassSuffix,\n` +
    `        String generatedGlobalGetterPrefix,\n` +
    `        List<String> runtimeApiTypes,\n` +
    `        boolean generatedMethodsRealTimeCertified,\n` +
    `        boolean constructorArguments,\n` +
    `        boolean constructorMayAllocate,\n` +
    `        boolean constructorRealTimeSafe,\n` +
    `        String constructorKeyword,\n` +
    `        int maximumConstructors,\n` +
    `        boolean constructorParameters,\n` +
    `        boolean implicitThisReturn,\n` +
    `        boolean explicitReturnValue,\n` +
    `        boolean constFieldInitialization,\n` +
    `        boolean readonlyFieldInitialization,\n` +
    `        List<String> fieldDeclarations,\n` +
    `        List<String> fieldModifiers,\n` +
    `        boolean privateFieldsInGeneratedWrappers,\n` +
    `        List<String> getterOnlyWrapperModifiers,\n` +
    `        boolean supportsTypeFirstFields,\n` +
    `        String fieldDefaults,\n` +
    `        boolean methods,\n` +
    `        String thisKeyword,\n` +
    `        boolean staticMembers,\n` +
    `        boolean inheritance,\n` +
    `        boolean singleBaseClass,\n` +
    `        String extendsKeyword,\n` +
    `        boolean interfaces,\n` +
    `        boolean interfaceInheritance,\n` +
    `        boolean multipleInterfaces,\n` +
    `        String interfaceListSeparator,\n` +
    `        boolean abstractClasses,\n` +
    `        String abstractMethodKeyword,\n` +
    `        boolean interfaceMethodsRequireNoBody,\n` +
    `        boolean abstractMethodsRequireNoBody,\n` +
    `        boolean concreteMethodsRequireBody,\n` +
    `        boolean dynamicMethodDispatch,\n` +
    `        boolean inheritedFieldAccess,\n` +
    `        boolean interfaceInstantiation,\n` +
    `        boolean abstractClassInstantiation,\n` +
    `        boolean identityEquality,\n` +
    `        boolean stableIdentityHash,\n` +
    `        boolean valueMethods,\n` +
    `        List<String> valueMethodSignatures,\n` +
    `        boolean equalsHashCodePairRequired,\n` +
    `        List<String> toStringConsumers,\n` +
    `        List<String> equalsConsumers,\n` +
    `        String hashCodeConsumer\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record VariableDeclarations(\n` +
    `        boolean supportsNameFirst,\n` +
    `        boolean supportsTypeFirst,\n` +
    `        boolean typeFirstVarOptional,\n` +
    `        boolean typeFirstConstExplicit,\n` +
    `        boolean preserveDeclarationLayout\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record ReferenceSystem(\n` +
    `        String keyword,\n` +
    `        boolean parameterModifier,\n` +
    `        boolean callSiteModifier,\n` +
    `        String aliasCanonicalSyntax,\n` +
    `        String aliasAlternateSyntax,\n` +
    `        String aliasScope,\n` +
    `        boolean eventParameters,\n` +
    `        String typeCompatibility,\n` +
    `        List<String> targetKinds,\n` +
    `        List<String> compoundAssignmentOperators,\n` +
    `        boolean compoundMemberAndIndexAssignment,\n` +
    `        boolean directWritableNativePropertyAssignment,\n` +
    `        String generatedCSharpModifier\n` +
    `    ) {\n` +
    `    }\n` +
    `\n    public record CollectionSystem(\n` +
    `        String listType,\n` +
    `        String mapType,\n` +
    `        List<String> genericTypes,\n` +
    `        boolean recursiveTypeReferences,\n` +
    `        boolean listElementInference,\n` +
    `        String mixedIntFloatElementType,\n` +
    `        String widerNumericElementType,\n` +
    `        String incompatibleElementType,\n` +
    `        boolean explicitAnyListIsDynamic,\n` +
    `        List<String> elementTypePropagation,\n` +
    `        boolean negativeIndexes,\n` +
    `        boolean slices,\n` +
    `        String sliceSyntax,\n` +
    `        boolean sliceBoundsOptional,\n` +
    `        boolean slicePreservesElementType,\n` +
    `        boolean sliceMayAllocate,\n` +
    `        boolean sliceRealTimeSafe,\n` +
    `        boolean sliceZeroStepAllowed,\n` +
    `        boolean iteration,\n` +
    `        String iterationSyntax,\n` +
    `        String iterationItemType,\n` +
    `        String iterationVariableScope,\n` +
    `        List<String> supportedIterationTypes,\n` +
    `        String listIterationValue,\n` +
    `        String mapIterationValue,\n` +
    `        boolean evaluateCollectionOnce,\n` +
    `        boolean iterationMayAllocate,\n` +
    `        boolean iterationRealTimeSafe,\n` +
    `        boolean mutationDuringIterationAllowed,\n` +
    `        boolean rangeIteration,\n` +
    `        String rangeSyntax,\n` +
    `        String rangeExpressionContext,\n` +
    `        String rangeItemType,\n` +
    `        boolean rangeStartInclusive,\n` +
    `        boolean rangeEndExclusive,\n` +
    `        int rangeDefaultStep,\n` +
    `        boolean rangePositiveStep,\n` +
    `        boolean rangeNegativeStep,\n` +
    `        boolean rangeZeroStepAllowed,\n` +
    `        boolean rangeExpressionsEvaluatedOnce,\n` +
    `        boolean rangeMayAllocate,\n` +
    `        boolean rangeRealTimeSafe,\n` +
    `        String contextualStepIdentifier,\n` +
    `        boolean stepGloballyReserved,\n` +
    `        boolean cStyleIteration,\n` +
    `        boolean typedIterationVariable,\n` +
    `        boolean destructuringIteration,\n` +
    `        boolean generalMembershipOperator,\n` +
    `        boolean loopControl,\n` +
    `        String loopControlScope,\n` +
    `        String breakTarget,\n` +
    `        String whileContinueTarget,\n` +
    `        String collectionForContinueTarget,\n` +
    `        String rangeForContinueTarget,\n` +
    `        boolean bareIdentifierMapKeys,\n` +
    `        boolean trailingCommas,\n` +
    `        boolean multilineLiterals,\n` +
    `        boolean literalMayAllocate,\n` +
    `        boolean literalRealTimeSafe,\n` +
    `        boolean listIndexAssignmentRealTimeSafe,\n` +
    `        boolean mapIndexAssignmentRealTimeSafe,\n` +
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
      increaseIndentPattern: "^.*[\\{\\[][^}\\]]*$",
      decreaseIndentPattern: "^\\s*[}\\]]"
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
  const nullableSuffix = value.nullability?.supportsSuffix ? "(\\?)?" : "";
  const typeFirstTerminator = "(?=\\s*(?:=|;|$))";

  return {
    $schema: "https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json",
    name: value.displayName,
    scopeName: "source.froglet",
    fileTypes: value.extensions.map((extension) => extension.slice(1)),
    patterns: [
      { include: "#comments" },
      { include: "#strings" },
      { include: "#numbers" },
      { include: "#forStatement" },
      { include: "#mapLiteral" },
      { include: "#importDeclaration" },
      { include: "#extensionDeclaration" },
      { include: "#interfaceDeclaration" },
      { include: "#classDeclaration" },
      { include: "#constructorDeclaration" },
      { include: "#functionDeclaration" },
      { include: "#genericTypeReference" },
      { include: "#knownTypeFirstDeclaration" },
      { include: "#typeFirstDeclaration" },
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
      { name: "punctuation.section.group.froglet", match: "[(){}\\[\\]]" },
      { name: "support.function.builtin.froglet", match: `\\b(?:${nativeSymbolNames})(?=\\s*\\()` },
      {
        name: "entity.name.function.call.froglet",
        match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?=\\s*\\()"
      }
    ],
    repository: {
      genericTypeReference: {
        begin: "\\b(List)(\\s*)(<)",
        beginCaptures: {
          "1": { name: "support.type.froglet" },
          "3": { name: "punctuation.definition.generic.begin.froglet" }
        },
        end: `(>)${nullableSuffix}`,
        endCaptures: {
          "1": { name: "punctuation.definition.generic.end.froglet" },
          ...(value.nullability?.supportsSuffix
            ? { "2": { name: "punctuation.definition.nullable.froglet" } }
            : {})
        },
        patterns: [
          { include: "#genericTypeReference" },
          { name: "support.type.froglet", match: `\\b(?:${typeNames})\\b` },
          { name: "entity.name.type.froglet", match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*\\b" },
          { name: "punctuation.separator.generic.froglet", match: "," }
        ]
      },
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
      forStatement: {
        begin: "\\b(for)(\\s*\\(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)(\\s+)(in)\\b",
        beginCaptures: {
          "1": { name: "keyword.control.loop.froglet" },
          "3": { name: "variable.other.definition.froglet" },
          "5": { name: "keyword.control.loop.froglet" }
        },
        end: "(?=\\)\\s*\\{)",
        patterns: [
          { include: "#comments" },
          { include: "#strings" },
          { include: "#numbers" },
          { name: "keyword.operator.range.froglet", match: "\\.\\." },
          {
            match: "(?:(?<=[\\p{L}\\p{Nd}_)\\]])\\s+|(?<=\\*/)\\s*)(step)\\b" +
              "(?=(?:\\s|/\\*[\\s\\S]*?\\*/|//[^\\n]*(?:\\n|$))*" +
              "(?:[+\\-(\\p{L}\\p{Nd}_]))",
            captures: {
              "1": { name: "keyword.other.contextual.step.froglet" }
            }
          }
        ]
      },
      mapLiteral: {
        name: "meta.structure.dictionary.froglet",
        begin: "(?<=[=(:,\\[])(\\s*)(\\{)",
        beginCaptures: {
          "2": { name: "punctuation.section.dictionary.begin.froglet" }
        },
        end: "(\\})",
        endCaptures: {
          "1": { name: "punctuation.section.dictionary.end.froglet" }
        },
        patterns: [
          { include: "#comments" },
          { include: "#strings" },
          {
            name: "string.unquoted.key.froglet",
            match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?=\\s*:)"
          },
          { include: "$self" }
        ]
      },
      importDeclaration: {
        begin: "\\b(import)\\b",
        beginCaptures: {
          "1": { name: "keyword.declaration.import.froglet" }
        },
        end: "(?=;|$)",
        patterns: [
          { include: "#comments" },
          { include: "#strings" },
          {
            match: "\\b(as)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
            captures: {
              "1": { name: "keyword.operator.alias.froglet" },
              "2": { name: "entity.name.namespace.froglet" }
            }
          },
          {
            name: "entity.name.namespace.froglet",
            match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*(?=\\s*\\.|\\s+(?:as|using)\\b)"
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
      extensionDeclaration: {
        patterns: [
          {
            name: "keyword.declaration.extension.froglet",
            match: "\\b(?:include|use)\\b"
          },
          {
            name: "entity.name.namespace.extension.froglet",
            match: "(?<=\\b(?:include|use)\\s+)[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*"
          },
          {
            name: "keyword.operator.extension.froglet",
            match: "\\bas\\b"
          },
          {
            name: "entity.name.annotation.froglet",
            match: "@[A-Za-z_][A-Za-z0-9_]*"
          }
        ]
      },
      classDeclaration: {
        begin: "\\b(?:(abstract)(\\s+))?(class|struct)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        beginCaptures: {
          "1": { name: "storage.modifier.abstract.froglet" },
          "3": { name: "keyword.declaration.class.froglet" },
          "4": { name: "entity.name.type.class.froglet" }
        },
        end: "(?=\\{)",
        patterns: [
          {
            match: "\\b(extends)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
            captures: {
              "1": { name: "keyword.declaration.inheritance.froglet" },
              "2": { name: "entity.other.inherited-class.froglet" }
            }
          },
          {
            match: "([:,])(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)(?=\\s*(?:,|\\{))",
            captures: {
              "1": { name: "punctuation.separator.inheritance.froglet" },
              "3": { name: "entity.other.inherited-interface.froglet" }
            }
          }
        ]
      },
      interfaceDeclaration: {
        begin: "\\b(interface)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        beginCaptures: {
          "1": { name: "keyword.declaration.interface.froglet" },
          "2": { name: "entity.name.type.interface.froglet" }
        },
        end: "(?=\\{)",
        patterns: [
          {
            match: "([:,])(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)(?=\\s*(?:,|\\{))",
            captures: {
              "1": { name: "punctuation.separator.inheritance.froglet" },
              "3": { name: "entity.other.inherited-interface.froglet" }
            }
          }
        ]
      },
      constructorDeclaration: {
        begin: "\\b(init)\\b",
        beginCaptures: {
          "1": { name: "keyword.declaration.constructor.froglet" }
        },
        end: "(?=\\()"
      },
      functionDeclaration: {
        begin: "\\b(?:(abstract)(\\s+))?(fun)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        beginCaptures: {
          "1": { name: "storage.modifier.abstract.froglet" },
          "3": { name: "keyword.declaration.function.froglet" },
          "4": { name: "entity.name.function.froglet" }
        },
        end: "(?=\\()"
      },
      knownTypeFirstDeclaration: {
        match: `\\b(?:(var|const)\\s+)?(${typeNames})${nullableSuffix}\\s+` +
          `([\\p{L}_][\\p{L}\\p{Nd}_]*)${typeFirstTerminator}`,
        captures: {
          "1": { name: "storage.modifier.froglet" },
          "2": { name: "support.type.froglet" },
          ...(value.nullability?.supportsSuffix
            ? { "3": { name: "punctuation.definition.nullable.froglet" },
              "4": { name: "variable.other.definition.froglet" } }
            : { "3": { name: "variable.other.definition.froglet" } })
        }
      },
      typeFirstDeclaration: {
        match: "\\b(?:(var|const)\\s+)?((?!(?:var|const)\\b)[\\p{L}_][\\p{L}\\p{Nd}_]*)" +
          `${nullableSuffix}\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)${typeFirstTerminator}`,
        captures: {
          "1": { name: "storage.modifier.froglet" },
          "2": { name: "entity.name.type.froglet" },
          ...(value.nullability?.supportsSuffix
            ? { "3": { name: "punctuation.definition.nullable.froglet" },
              "4": { name: "variable.other.definition.froglet" } }
            : { "3": { name: "variable.other.definition.froglet" } })
        }
      },
      knownTypeReference: {
        match: `(:)(\\s*)(${typeNames})\\b${nullableSuffix}`,
        captures: {
          "1": { name: "punctuation.separator.type.froglet" },
          "3": { name: "support.type.froglet" },
          ...(value.nullability?.supportsSuffix
            ? { "4": { name: "punctuation.definition.nullable.froglet" } }
            : {})
        }
      },
      typeReference: {
        match: `(:)(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)${nullableSuffix}`,
        captures: {
          "1": { name: "punctuation.separator.type.froglet" },
          "3": { name: "entity.name.type.froglet" },
          ...(value.nullability?.supportsSuffix
            ? { "4": { name: "punctuation.definition.nullable.froglet" } }
            : {})
        }
      }
    }
  };
}

function generateInterfaceTextMateGrammar(value) {
  const typeNames = regexAlternation(value.types.map((type) => type.name));
  return {
    $schema: "https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json",
    name: `${value.displayName} Interface`,
    scopeName: "source.froglet.interface",
    fileTypes: [value.interfaces.extension.slice(1)],
    patterns: [
      { include: "#documentation" },
      { include: "#comments" },
      { include: "#genericTypeReference" },
      { include: "#moduleDeclaration" },
      { include: "#nativeTypeDeclaration" },
      { include: "#nativeFunctionDeclaration" },
      { include: "#nativeConstructorDeclaration" },
      { include: "#nativeEventDeclaration" },
      { include: "#nativePropertyDeclaration" },
      { include: "#knownTypeReference" },
      { include: "#typeReference" },
      { name: "support.type.froglet.interface", match: `\\b(?:${typeNames})\\b` },
      {
        name: "keyword.declaration.froglet.interface",
        match: "\\b(?:module|native|fun|init|type|property|event|ref)\\b"
      },
      { name: "punctuation.definition.optional.froglet.interface", match: "\\?" },
      { name: "keyword.operator.variadic.froglet.interface", match: "\\.\\.\\." },
      { name: "punctuation.separator.froglet.interface", match: "[,;:]" },
      { name: "punctuation.section.group.froglet.interface", match: "[(){}]" }
    ],
    repository: {
      genericTypeReference: {
        begin: "\\b(List)(\\s*)(<)",
        beginCaptures: {
          "1": { name: "support.type.froglet.interface" },
          "3": { name: "punctuation.definition.generic.begin.froglet.interface" }
        },
        end: "(>)",
        endCaptures: {
          "1": { name: "punctuation.definition.generic.end.froglet.interface" }
        },
        patterns: [
          { include: "#genericTypeReference" },
          { name: "support.type.froglet.interface", match: `\\b(?:${typeNames})\\b` },
          { name: "entity.name.type.froglet.interface", match: "\\b[\\p{L}_][\\p{L}\\p{Nd}_]*\\b" },
          { name: "punctuation.separator.generic.froglet.interface", match: "," }
        ]
      },
      documentation: {
        name: "comment.line.documentation.froglet.interface",
        begin: "///",
        end: "$",
        patterns: [
          { name: "keyword.other.documentation.param.froglet.interface", match: "@param" },
          {
            name: "variable.parameter.documentation.froglet.interface",
            match: "(?<=@param\\s)[\\p{L}_][\\p{L}\\p{Nd}_]*"
          }
        ]
      },
      comments: {
        patterns: [
          { name: "comment.line.double-slash.froglet.interface", begin: "//(?!/)", end: "$" },
          { name: "comment.block.froglet.interface", begin: "/\\*", end: "\\*/" }
        ]
      },
      moduleDeclaration: {
        match: "\\b(module)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        captures: {
          "1": { name: "keyword.declaration.module.froglet.interface" },
          "2": { name: "entity.name.namespace.froglet.interface" }
        }
      },
      nativeTypeDeclaration: {
        match: "\\b(native)\\s+(type)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        captures: {
          "1": { name: "storage.modifier.native.froglet.interface" },
          "2": { name: "keyword.declaration.type.froglet.interface" },
          "3": { name: "entity.name.type.native.froglet.interface" }
        }
      },
      nativeFunctionDeclaration: {
        match: "\\b(native)\\s+(fun)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        captures: {
          "1": { name: "storage.modifier.native.froglet.interface" },
          "2": { name: "keyword.declaration.function.froglet.interface" },
          "3": { name: "entity.name.function.native.froglet.interface" }
        }
      },
      nativeConstructorDeclaration: {
        match: "\\b(native)\\s+(init)\\b",
        captures: {
          "1": { name: "storage.modifier.native.froglet.interface" },
          "2": { name: "keyword.declaration.constructor.froglet.interface" }
        }
      },
      nativeEventDeclaration: {
        match: "\\b(native)\\s+(event)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)",
        captures: {
          "1": { name: "storage.modifier.native.froglet.interface" },
          "2": { name: "keyword.declaration.event.froglet.interface" },
          "3": { name: "entity.name.event.native.froglet.interface" }
        }
      },
      nativePropertyDeclaration: {
        match: "\\b(native)\\s+(property)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        captures: {
          "1": { name: "storage.modifier.native.froglet.interface" },
          "2": { name: "keyword.declaration.property.froglet.interface" },
          "3": { name: "variable.other.property.native.froglet.interface" }
        }
      },
      knownTypeReference: {
        match: `(:)(\\s*)(${typeNames})\\b`,
        captures: {
          "1": { name: "punctuation.separator.type.froglet.interface" },
          "3": { name: "support.type.froglet.interface" }
        }
      },
      typeReference: {
        match: "(:)(\\s*)([\\p{L}_][\\p{L}\\p{Nd}_]*)",
        captures: {
          "1": { name: "punctuation.separator.type.froglet.interface" },
          "3": { name: "entity.name.type.froglet.interface" }
        }
      }
    }
  };
}

// The manifest (project.pad, or froglet.fletproj while it is read) in both of its formats (Docs/MANIFEST.md): the
// project block, written in Froglet's syntax
// (`project ecs { version = "0.1.0" … }`), and the line format read until its end of support (`name ecs`, `# comment`).
function generateProjectTextMateGrammar(value) {
  const manifest = value.modules.projectManifest;
  const startupTargets = manifest.startupTargets.join("|");
  // A name of the manifest: words joined by '-' or '.', as `core.ecs` or `osx-arm64`.
  const name = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:[-.][\\p{L}\\p{Nd}_]+)*";
  return {
    $schema: "https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json",
    name: "Froglet Project",
    scopeName: "source.froglet.project",
    fileTypes: [manifest.fileName.slice(manifest.fileName.lastIndexOf(".") + 1), "fletproj"],
    patterns: [
      { name: "comment.line.double-slash.froglet.project", begin: "//", end: "$" },
      { name: "comment.block.froglet.project", begin: "/\\*", end: "\\*/" },
      { name: "comment.line.number-sign.froglet.project", begin: "#", end: "$" },
      {
        name: "string.quoted.double.froglet.project",
        begin: "\"",
        end: "\"|$",
        patterns: [{ name: "constant.character.escape.froglet.project", match: "\\\\." }]
      },
      {
        match: `^\\s*(project)\\b(?:\\s+(${name}))?`,
        captures: {
          "1": { name: "keyword.declaration.project.froglet.project" },
          "2": { name: "entity.name.namespace.froglet.project" }
        }
      },
      {
        match: `^\\s*(${manifest.declarationKeyword})(\\s+)([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)(?:\\s+(as)\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*))?(;?)`,
        captures: {
          "1": { name: "keyword.declaration.include.froglet.project" },
          "3": { name: "entity.name.namespace.froglet.project" },
          "4": { name: "keyword.operator.alias.froglet.project" },
          "5": { name: "entity.name.namespace.alias.froglet.project" },
          "6": { name: "punctuation.terminator.statement.froglet.project" }
        }
      },
      {
        match: `^\\s*(${manifest.startupKeyword})(?!\\s*[={])(\\s+)([^\\s;]+)(?:\\s+(${startupTargets})(?:\\s+([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)))?(;?)`,
        captures: {
          "1": { name: "keyword.declaration.startup.froglet.project" },
          "3": { name: "string.unquoted.path.froglet.project" },
          "4": { name: "keyword.control.startup-target.froglet.project" },
          "5": { name: "entity.name.function-or-event.froglet.project" },
          "6": { name: "punctuation.terminator.statement.froglet.project" }
        }
      },
      {
        match: `^\\s*(${manifest.featureKeyword})(\\s+)([\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*)(?:\\s+((?:${manifest.featurePermissions.join("|")})(?:\\s+(?:${manifest.featurePermissions.join("|")}))*))?(;?)`,
        captures: {
          "1": { name: "keyword.declaration.feature.froglet.project" },
          "3": { name: "entity.name.namespace.feature.froglet.project" },
          "4": { name: "storage.modifier.permission.froglet.project" },
          "5": { name: "punctuation.terminator.statement.froglet.project" }
        }
      },
      {
        // A property of the block: `version = "0.1.0"`, `core.ecs = [runtime]`.
        match: `(${name})\\s*(=)`,
        captures: {
          "1": { name: "variable.other.property.froglet.project" },
          "2": { name: "keyword.operator.assignment.froglet.project" }
        }
      },
      {
        // A block: `dependencies {`, `native sqlite {`, `win-x64 {`.
        match: `(${name})((?:\\s+${name})*)(?=\\s*\\{)`,
        captures: {
          "1": { name: "keyword.other.block.froglet.project" },
          "2": { name: "entity.name.section.froglet.project" }
        }
      },
      {
        // A statement of the block or a line of the line format: `include std, core`, `name ecs`, `dependency json ^1`.
        match: `^\\s*(${name})(?=[ \\t]+[^\\s={])(?![^{]*\\{)`,
        captures: { "1": { name: "keyword.other.directive.froglet.project" } }
      },
      { name: "constant.language.boolean.froglet.project", match: "\\b(?:true|false)\\b" },
      { name: "constant.numeric.froglet.project", match: "\\b\\d+(?:\\.\\d+)*\\b" },
      { name: "punctuation.section.block.froglet.project", match: "[{}]" },
      { name: "punctuation.section.list.froglet.project", match: "[\\[\\]]" },
      { name: "punctuation.separator.froglet.project", match: "[,;]" }
    ]
  };
}

function generateJavaScript(value) {
  const generated = {
    keywords: value.keywords,
    modules: value.modules,
    extensionArchitecture: value.extensionArchitecture,
    nullability: value.nullability,
    interfaces: value.interfaces,
    variables: value.variables,
    references: value.references,
    classes: value.classes,
    collections: value.collections,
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

function javaNativeParameterList(parameters) {
  if (parameters.length === 0) {
    return "List.of()";
  }
  const values = parameters.map((parameter) =>
    `new NativeParameter(${javaString(parameter.name)}, ${javaString(parameter.type)}, ` +
    `${parameter.optional ?? false}, ${javaString(parameter.description ?? "")})`
  );
  return `List.of(\n                ${values.join(",\n                ")}\n            )`;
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

/**
 * froglet-language.json and Editors/Languages/froglet/language.json both name Froglet: the same id, extensions,
 * comments and brackets, or the generation stops.
 */
function checkRegistryAgreesWithMetadata(registry, value) {
  const froglet = registry.find(value.id);
  assert.ok(froglet, `Editors/Languages has no '${value.id}' entry for froglet-language.json`);
  assert.deepEqual(froglet.match.extensions, value.extensions,
    "Editors/Languages/froglet/language.json and froglet-language.json disagree on the extensions");
  assert.deepEqual(froglet.comments, value.comments,
    "Editors/Languages/froglet/language.json and froglet-language.json disagree on the comments");
  assert.deepEqual(froglet.brackets, value.brackets,
    "Editors/Languages/froglet/language.json and froglet-language.json disagree on the brackets");
}

/** Every file the registry generates for the three editors, and the corpus checked against the registry. */
async function registryOutputs(registry) {
  const outputs = new Map();
  const vscode = path.join(editorsDirectory, "VSCode");
  const jetbrains = path.join(editorsDirectory, "JetBrains");
  const neovim = path.join(editorsDirectory, "Neovim");

  // VS Code: the contributions in package.json, the language configurations, the grammars, the client's own copy.
  const packagePath = path.join(vscode, "package.json");
  const packageJson = JSON.parse((await readFile(packagePath, "utf8")).replace(/\r\n/gu, "\n"));
  const languages = vscodeLanguages(registry);
  packageJson.contributes.languages = languages;
  packageJson.contributes.grammars = vscodeGrammars(registry);
  const tokenTypes = vscodeSemanticTokenTypes(registry);
  if (tokenTypes.length > 0) packageJson.contributes.semanticTokenTypes = tokenTypes;
  else delete packageJson.contributes.semanticTokenTypes;
  packageJson.activationEvents = [
    ...languages.map((language) => `onLanguage:${language.id}`),
    ...packageJson.activationEvents.filter((event) => !event.startsWith("onLanguage:"))
  ];
  outputs.set(packagePath, asJson(packageJson));

  for (const entry of registry.editorLanguages()) {
    const configuration = entry.editors.vscode?.configuration;
    // Froglet's own configuration comes from froglet-language.json (generateLanguageConfiguration), shared by its
    // variants; any other is the entry's.
    if (configuration && configuration !== "language-configuration.json") {
      outputs.set(path.join(vscode, configuration), asJson(vscodeLanguageConfiguration(entry)));
    }
    const grammarPath = entry.editors.vscode?.grammarPath;
    if (grammarPath && entry.grammar?.kind === "provided") {
      outputs.set(path.join(vscode, "syntaxes", grammarPath),
        await readFile(path.join(languagesDirectory, entry.id, entry.grammar.file), "utf8"));
    } else if (grammarPath && entry.grammar?.kind === "base") {
      outputs.set(path.join(vscode, "syntaxes", grammarPath), asJson(baseGrammar(registry, entry)));
    }
  }
  outputs.set(path.join(vscode, "src/generated-registry.js"),
    "// Generated by Editors/Language/generate.mjs from Editors/Languages. Do not edit manually.\n" +
    `"use strict";\n\nmodule.exports = ${JSON.stringify(vscodeClientRegistry(registry), null, 2)};\n`);

  // JetBrains: the file types (between markers in plugin.xml) and the files the LSP client hands the server.
  outputs.set(path.join(jetbrains, "src/main/java/com/frogengine/froglet/generated/FrogletGeneratedLanguages.java"),
    jetbrainsGeneratedLanguages(registry));
  const pluginXmlPath = path.join(jetbrains, "src/main/resources/META-INF/plugin.xml");
  const pluginXml = (await readFile(pluginXmlPath, "utf8")).replace(/\r\n/gu, "\n");
  const begin = "<!-- generated:file-types:begin -->";
  const end = "<!-- generated:file-types:end -->";
  const beginAt = pluginXml.indexOf(begin);
  const endAt = pluginXml.indexOf(end);
  assert.ok(beginAt >= 0 && endAt > beginAt, `${pluginXmlPath} needs the markers ${begin} and ${end}`);
  const indent = pluginXml.slice(pluginXml.lastIndexOf("\n", beginAt) + 1, beginAt);
  outputs.set(pluginXmlPath,
    `${pluginXml.slice(0, beginAt + begin.length)}\n${jetbrainsPluginXmlBlock(registry, indent)}\n${indent}${pluginXml.slice(endAt)}`);

  // Neovim: filetype detection, the LSP filetypes and token types, the syntax of an entry that reads as its base.
  outputs.set(path.join(neovim, "ftdetect/froglet.lua"), neovimFtdetect(registry, {
    // FrogEngine's JSON documents, outside the registry (no language server reads them as a language).
    patterns: [[".*%.frogproj", "json"], [".*%.frogscene", "json"], [".*%.frogview", "json"]]
  }));
  outputs.set(path.join(neovim, "lua/froglet/registry.lua"), neovimRegistry(registry));
  for (const entry of registry.editorLanguages()) {
    if (entry.editors.neovim?.syntax === "base") {
      outputs.set(path.join(neovim, "syntax", `${entry.id}.vim`), neovimBaseSyntax(registry, entry));
    }
  }

  await checkCorpus(registry);
  return outputs;
}

/** Every corpus file (Editors/Languages/<id>/corpus/expect.json) resolves to the language and options it expects. */
async function checkCorpus(registry) {
  for (const entry of registry.entries) {
    let expectations;
    try {
      expectations = JSON.parse(await readFile(path.join(languagesDirectory, entry.id, "corpus", "expect.json"), "utf8"));
    } catch {
      continue;
    }
    for (const [fileName, expected] of Object.entries(expectations.files)) {
      const resolved = registry.resolve(fileName);
      const where = `Editors/Languages/${entry.id}/corpus/${fileName}`;
      assert.ok(resolved, `${where} resolves to no language`);
      assert.equal(resolved.entry.id, expected.language, `${where}: language`);
      assert.equal(registry.editorLanguageOf(resolved.entry), expected.editorLanguage, `${where}: editor language`);
      assert.deepEqual(resolved.options, expected.options, `${where}: options`);
    }
  }
}
