"use strict";

const path = require("node:path");
const fsSync = require("node:fs");
const fs = require("node:fs/promises");
const vscode = require("vscode");
const language = require("./generated-language");
const { collectCollectionDiagnostics } = require("./froglet-collections");
const {
  beginDiagnosticRefresh,
  createDiagnosticRefreshState,
  finishDiagnosticRefresh
} = require("./froglet-diagnostic-state");
const { collectTypeDiagnostics } = require("./froglet-type-diagnostics");
const { genericTypeMembers, instantiateGenericMember, instantiateListMember, isListType, runtimeType } = require("./froglet-types");
const {
  backendStatus,
  buildRunnerArguments,
  parseFunctionArguments,
  resolveCoreProject
} = require("./froglet-runner");
const { indentationEdits } = require("./froglet-formatting");
const { createInterfaceIndex, resolveInterfaceSymbol } = require("./froglet-interfaces");
const {
  createAutoImportEdit,
  createModuleIndex,
  findConventionalEntryRoot,
  findReferences,
  getClassContext,
  getClassMembers,
  getClassSymbols,
  getVisibleTypeSymbols,
  getExportedGlobals,
  getAutoImportCandidates,
  getAvailableEvents,
  getIncludedSymbols,
  getImportCompletions,
  getImportedSymbols,
  parseProjectManifest,
  parseFeatureManifest,
  parseModule,
  validateStartupTarget,
  renameSymbol,
  resolveSymbolAt
} = require("./froglet-modules");
const {
  getCompletionContext,
  inferReceiverType,
  inferUnambiguousAnnotation,
  scanSymbols
} = require("./froglet-symbols");
const {
  getHoverInfo,
  getSignatureContext,
  isDefiniteTypeCompletionPosition,
  isTypeCompletionPosition,
  parameterLabel
} = require("./froglet-language-service");
const lspClient = require("./froglet-lsp-client");

/**
 * Le serveur de langage porte-t-il déjà cette responsabilité ?
 *
 * Les fournisseurs hérités restent enregistrés pour ce que le serveur ne couvre pas encore —
 * aller-à-la-définition et références inter-fichiers, renommage inter-fichiers, formatage —
 * et se taisent pour le reste dès que le serveur répond. Voir Editors/PARITY.md : rien n'est
 * supprimé tant que la parité n'est pas vérifiée point par point.
 */
function serverOwns(feature) {
  if (!lspClient.current()) {
    return false;
  }

  return [
    "diagnostics",
    "completion",
    "hover",
    "signatureHelp",
    "documentSymbol",
    "semanticTokens",
  ].includes(feature);
}

function activate(context) {
  const lspOutput = vscode.window.createOutputChannel("Froglet Language Server");
  context.subscriptions.push(lspOutput);

  // Démarré sans attendre : les fournisseurs hérités fonctionnent pendant ce temps et se
  // retirent d'eux-mêmes une fois le serveur en place.
  lspClient.start(context, lspOutput).catch((error) => {
    lspOutput.appendLine(`froglet-lsp : démarrage impossible — ${error.message}`);
  });

  const moduleDiagnostics = vscode.languages.createDiagnosticCollection("froglet-modules");
  const projectDiagnostics = vscode.languages.createDiagnosticCollection("froglet-project");
  const moduleDiagnosticState = createDiagnosticRefreshState();
  const runFileCommand = vscode.commands.registerCommand("froglet.runFile", () => runFrogletFile());
  const provider = vscode.languages.registerCompletionItemProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideCompletionItems(document, position) {
        const source = document.getText();
        const offset = document.offsetAt(position);
        if (getCompletionContext(source, offset) !== "code") {
          return [];
        }

        const beforeCaret = source.slice(0, offset);
        const linePrefix = document.lineAt(position.line).text.slice(0, position.character);
        const includeAliasMatch = /^\s*include\s+([\p{L}_][\p{L}\p{Nd}_.]*)\s+as(?:\s+([\p{L}_][\p{L}\p{Nd}_]*)?)?$/u.exec(linePrefix);
        if (includeAliasMatch) {
          const moduleName = includeAliasMatch[1];
          const partialAlias = includeAliasMatch[2] ?? "";
          const defaultAlias = moduleName.split(".").at(-1) ?? moduleName;
          if (defaultAlias.startsWith(partialAlias)) {
            return [completion(defaultAlias, vscode.CompletionItemKind.Module,
              `alias for ${moduleName} · qualified calls/events` )];
          }
          return [];
        }
        const includeMatch = /^\s*include\s+([\p{L}\p{Nd}_.]*)(?:\s+as\s+[\p{L}\p{Nd}_]*)?$/u.exec(linePrefix);
        if (includeMatch) {
          if (/\s+as\s*$/u.test(linePrefix)) {
            const moduleName = includeMatch[1];
            const defaultAlias = moduleName.split(".").at(-1) ?? moduleName;
            return [completion(defaultAlias, vscode.CompletionItemKind.Module,
              `alias for ${moduleName} · qualified calls/events` )];
          }
          if (/\s+$/u.test(linePrefix)) {
            return [completion("as", vscode.CompletionItemKind.Keyword,
              "Alias this included module for qualified calls and events.")];
          }
          const moduleIndex = await loadModuleIndex(document, context);
          const partial = includeMatch[1];
          const candidates = [...new Set([
            ...moduleIndex.interfaceIndex.modulesByName.keys(),
            ...moduleIndex.interfaceIndex.allFunctions().map((symbol) => `${symbol.module}.${symbol.name}`)
          ])]
            .filter((moduleName) => moduleName.startsWith(partial));
          return candidates.map((moduleName) => completion(
            moduleName,
            vscode.CompletionItemKind.Module,
            `${moduleName}.fleti · declarative include · ${language.extensionArchitecture.include.aliasSyntax}`
          ));
        }
        const useMatch = /^\s*use\s+([\p{L}\p{Nd}_.]*)$/u.exec(linePrefix);
        if (useMatch) {
          const partial = useMatch[1];
          const configured = vscode.workspace.getConfiguration("froglet").get("featureManifests", []);
          const features = [...new Set([
            ...language.extensionArchitecture.include.qualifiedNames,
            ...(Array.isArray(configured) ? configured : []).map((entry) => entry?.feature)
          ])].filter((feature) => typeof feature === "string" && feature.startsWith(partial));
          return features.map((feature) => completion(
            feature,
            vscode.CompletionItemKind.Module,
            `use activation · ${language.extensionArchitecture.use.activates.join(", ")}`
          ));
        }
        const annotationMatch = /(?:^|\s)@([\p{L}\p{Nd}_]*)$/u.exec(linePrefix);
        if (annotationMatch) {
          return language.extensionArchitecture.annotations.known
            .filter((entry) => entry.name.startsWith(annotationMatch[1])).map((entry) => {
            const item = completion(
              entry.name,
              vscode.CompletionItemKind.Keyword,
              `@${entry.name} · ${entry.feature} · declared by an authorized manifest`,
              entry.summary
            );
            item.insertText = entry.name;
            return item;
          });
        }
        const importMatch = /^\s*import\s+([\p{L}\p{Nd}_.{},*\s]*)$/u.exec(linePrefix);
        if (importMatch) {
          const moduleIndex = await loadModuleIndex(document, context);
          return getImportCompletions(moduleIndex, importMatch[1]).map((candidate) => {
            const kind = ["module", "group", "wildcard"].includes(candidate.kind)
              ? vscode.CompletionItemKind.Module
              : ["native-event", "source-event"].includes(candidate.kind)
                ? vscode.CompletionItemKind.Event
                : ["class", "struct", "interface"].includes(candidate.kind)
                  ? candidate.kind === "interface" ? vscode.CompletionItemKind.Interface
                    : candidate.kind === "struct" ? vscode.CompletionItemKind.Struct : vscode.CompletionItemKind.Class
                : vscode.CompletionItemKind.Function;
            const item = completion(
              candidate.label,
              kind,
              candidate.signature ?? candidate.qualifiedName,
              ["class", "struct", "interface"].includes(candidate.kind)
                ? `Exported Froglet ${candidate.kind} type.`
                : candidate.kind === "source"
                ? "Exported Froglet source function."
                : candidate.kind === "native"
                  ? completionDocumentation(candidate.documentation, candidate)
                  : undefined
            );
            item.insertText = candidate.kind === "group"
              ? new vscode.SnippetString("{${1:symbol}}")
              : candidate.insertText;
            return item;
          });
        }
        if (/^\s*exclude\s+[\p{L}\p{Nd}_.]*$/u.test(linePrefix)) {
          const moduleIndex = await loadModuleIndex(document, context);
          return [...moduleIndex.interfaceIndex.modulesByName.keys()].map((moduleName) => completion(
            moduleName,
            vscode.CompletionItemKind.Module,
            `${moduleName}.fleti · auto-include exclusion`
          ));
        }
        const typeCompletionPosition = isTypeCompletionPosition(beforeCaret);
        let typeCompletions = [];
        if (typeCompletionPosition) {
          const moduleIndex = await loadModuleIndex(document, context);
          const inheritanceKind = inheritanceTypeCompletionKind(beforeCaret);
          const classTypes = [...getVisibleTypeSymbols(moduleIndex, document.uri.fsPath).values()]
            .filter((classSymbol) => inheritanceKind === "base" ? !classSymbol.isInterface :
              inheritanceKind === "interface" ? classSymbol.isInterface : true)
            .map((classSymbol) => ({
            name: classSymbol.name,
            kind: classSymbol.kind,
            documentation: classSymbol.documentation
          }));
          const nativeTypes = inheritanceKind ? [] : moduleIndex.interfaceIndex.allTypes();
          typeCompletions = [...nativeTypes, ...classTypes].map((type) => completion(
            type.name,
            type.kind === "interface" ? vscode.CompletionItemKind.Interface :
              type.kind === "struct" ? vscode.CompletionItemKind.Struct : vscode.CompletionItemKind.Class,
            `${type.kind} type${type.module ? ` · ${type.module}.fleti · globally available` : ""}`,
            type.documentation
          ));
          if (isNullableSuffixPosition(beforeCaret)) {
            typeCompletions.push(completion(
              "?",
              vscode.CompletionItemKind.Operator,
              "nullable type suffix · defaults to null"
            ));
          }
          if (isDefiniteTypeCompletionPosition(beforeCaret)) {
            return typeCompletions;
          }
        }
        if (/\b(?:event|on|emit)\s+[A-Za-z_.]*$/u.test(beforeCaret)) {
          const moduleIndex = await loadModuleIndex(document, context);
          const events = getAvailableEvents(moduleIndex, document.uri.fsPath);
          const eventPrefix = /\b(?:event|on|emit)\s+([\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)*)$/u.exec(beforeCaret)?.[1] ?? "";
          return [...events.values()]
            .filter((symbol) => !eventPrefix || (symbol.eventName ?? symbol.name).startsWith(eventPrefix))
            .map((symbol) => {
            const item = completion(
              symbol.eventName ?? symbol.name,
              vscode.CompletionItemKind.Event,
              `${symbol.signature}${symbol.module ? ` · ${symbol.module}.fleti` : ""}`,
              completionDocumentation(symbol.documentation, symbol)
            );
            item.insertText = symbol.eventName ?? symbol.name;
            return item;
          });
        }

        const suggestions = new Map();
        for (const item of typeCompletions) {
          suggestions.set(item.label, item);
        }
        const declarationName = /\bfun\s+[\p{L}_][\p{L}\p{Nd}_]*$/u.test(beforeCaret) ||
          /(?:(?:private|readonly)\s+)*(?:(?:var|const)\s+)?[\p{L}_][\p{L}\p{Nd}_]*\s+[\p{L}_][\p{L}\p{Nd}_]*$/u
            .test(beforeCaret);
        const moduleIndex = await loadModuleIndex(document, context);
        const autoImports = getAutoImportCandidates(moduleIndex, document.uri.fsPath);
        const autoImportsByQualifiedName = new Map(autoImports.map((candidate) =>
          [candidate.qualifiedName, candidate]));
        const importedSymbols = getImportedSymbols(moduleIndex, document.uri.fsPath);
        const includedSymbols = getIncludedSymbols(moduleIndex, document.uri.fsPath);
        const classSymbols = getClassSymbols(moduleIndex, document.uri.fsPath);
        const exportedGlobals = new Map(getExportedGlobals(moduleIndex, document.uri.fsPath)
          .map((global) => [global.name, global]));
        const callableSymbols = new Map([...importedSymbols, ...instantiableClassSymbols(classSymbols)]);
        for (const type of moduleIndex.interfaceIndex.allTypes()) {
          if (!type.constructor || !type.name) continue;
          callableSymbols.set(type.name, {
            ...type.constructor,
            name: type.name,
            kind: "constructor",
            returnType: type.name,
            signature: type.constructor.signature ?? `${type.name}(): ${type.name}`
          });
        }
        const symbols = scanSymbols(source, offset, callableSymbols,
          getAvailableEvents(moduleIndex, document.uri.fsPath));
        const classContext = getClassContext(moduleIndex, document.uri.fsPath, offset);
        if (classContext?.insideCallable) {
          symbols.visibleValues.set("this", {
            name: "this",
            typeName: classContext.classDefinition.name,
            declaredType: true
          });
          if (classContext.insideMethod && classContext.classDefinition.baseType) {
            symbols.visibleValues.set("super", {
              name: "super",
              typeName: classContext.classDefinition.baseType,
              declaredType: true
            });
          }
        }
        if (/(?:\.|\?\.)\s*[\p{L}_][\p{L}\p{Nd}_]*$/u.test(beforeCaret) ||
            /(?:\.|\?\.)\s*$/u.test(beforeCaret)) {
          const aliasMatch = /([\p{L}_][\p{L}\p{Nd}_]*)\s*\.\s*[\p{L}\p{Nd}_]*$/u.exec(beforeCaret);
          const alias = aliasMatch && includedSymbols.aliases.find((entry) => entry.alias === aliasMatch[1]);
          if (alias) {
            const partial = beforeCaret.slice(beforeCaret.lastIndexOf(".") + 1);
            return includedSymbols.aliases
              .filter((entry) => entry.alias === alias.alias && entry.name.startsWith(partial))
              .map((entry) => {
                if (entry.kind === "native-type") {
                  const descriptor = {
                    ...entry.symbol,
                    name: entry.name,
                    kind: "constructor",
                    returnType: entry.name,
                    signature: entry.symbol.signature ?? `${entry.name}(): ${entry.name}`
                  };
                  const item = completion(entry.name, vscode.CompletionItemKind.Class,
                    `${descriptor.signature} · ${entry.module} · ${status(descriptor)}`,
                    completionDocumentation(descriptor.documentation, descriptor));
                  item.insertText = methodSnippet(descriptor);
                  markUnsafeInRealTime(item, descriptor, symbols.realTimeContext);
                  return item;
                }
                const descriptor = {
                  ...entry.symbol,
                  name: entry.name,
                  signature: entry.symbol.signature ?? entry.name,
                  kind: entry.kind === "native-event" || entry.kind === "source-event" ? "event" : "method"
                };
                if (descriptor.kind === "event") {
                  const item = completion(entry.name, vscode.CompletionItemKind.Event,
                    `${descriptor.signature} · ${entry.module}`, completionDocumentation(descriptor.documentation, descriptor));
                  markUnsafeInRealTime(item, descriptor, symbols.realTimeContext);
                  return item;
                }
                return memberCompletion(descriptor, symbols.realTimeContext);
              });
          }
          const superAccess = classContext?.insideMethod === true &&
            (/\bsuper\.\s*[\p{L}_][\p{L}\p{Nd}_]*$/u.test(beforeCaret) ||
              /\bsuper\.\s*$/u.test(beforeCaret));
          const superClass = superAccess && classContext?.classDefinition?.baseType;
          const receiverType = superClass ?? inferReceiverType(source, offset, symbols);
          const memberReceiverType = runtimeType(receiverType);
          const receiverMatch = /([\p{L}_][\p{L}\p{Nd}_]*)\s*(?:\.|\?\.)\s*[\p{L}\p{Nd}_]*$/u.exec(beforeCaret);
          const visibleTypeSymbols = getVisibleTypeSymbols(moduleIndex, document.uri.fsPath);
          const qualifiedReceiverMatch = /([\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)*)\s*(?:\.|\?\.)\s*[\p{L}\p{Nd}_]*$/u.exec(beforeCaret);
          const staticReceiver = Boolean(qualifiedReceiverMatch && visibleTypeSymbols.has(qualifiedReceiverMatch[1])) || Boolean(receiverMatch &&
            moduleIndex.modulesByPath.get(document.uri.fsPath)?.classes.some((candidate) =>
              candidate.name === receiverMatch[1]));
          if (staticReceiver) receiverType = qualifiedReceiverMatch?.[1] ?? receiverMatch[1];
          const genericMembers = genericTypeMembers(receiverType);
          const genericNames = new Set(genericMembers.map((member) => member.name));
          const members = [
            ...genericMembers,
            ...moduleIndex.interfaceIndex.getMembers(memberReceiverType).filter((member) => !genericNames.has(member.name)),
            ...getClassMembers(moduleIndex, document.uri.fsPath, memberReceiverType, offset, staticReceiver)
          ].filter((member) => !superAccess || member.kind === "method");
          if (receiverMatch && symbols.visibleValues.get(receiverMatch[1])?.usingResource &&
              !members.some((member) => member.name === "dispose")) {
            members.push({ name: "dispose", kind: "method", signature: "dispose(): Void",
              documentation: "Automatically called when this using scope exits." });
          }
          return members
            .map((member) => {
              if (!isListType(receiverType)) return member;
              const canonical = language.typeMembers.find(
                (candidate) => candidate.type === "List" && candidate.name === member.name
              );
              return instantiateListMember(canonical ?? member, receiverType);
            })
            .map((member) => memberCompletion(member, symbols.realTimeContext));
        }
        if (!declarationName) {
          const afterClosingBrace = beforeCaret.trimEnd().endsWith("}");
          for (const [group, keywords] of Object.entries(language.keywords)) {
            for (const keyword of keywords) {
              if (keyword === "else" && !afterClosingBrace) {
                continue;
              }
              if (keyword === "defer" && insideTryBlock(source, offset)) {
                continue;
              }
              if (keyword === "this" && !classContext?.insideCallable) {
                continue;
              }
              if (keyword === "super" && (!classContext?.insideMethod ||
                  !classContext.classDefinition.baseType)) {
                continue;
              }
              if (keyword === "init" && (!classContext || classContext.insideCallable ||
                  classContext.classDefinition.constructor || classContext.classDefinition.isInterface)) {
                continue;
              }
              if (["private", "readonly"].includes(keyword) &&
                  (!classContext || classContext.insideCallable || classContext.classDefinition.isInterface)) {
                continue;
              }
              if (keyword === "interface" && classContext || keyword === "extends" &&
                  !/\b(?:abstract\s+)?class\s+[\p{L}_][\p{L}\p{Nd}_]*\s+[\p{L}_]*$/u.test(beforeCaret)) {
                continue;
              }
              if (keyword === "abstract" && classContext && (classContext.insideCallable ||
                  !classContext.classDefinition.isAbstract && !classContext.classDefinition.isInterface)) {
                continue;
              }
              if (keyword === "override" && (!classContext || classContext.insideCallable ||
                  classContext.classDefinition.isInterface ||
                  !(classContext.classDefinition.resolvedMethods ?? []).some((method) =>
                    method.declaringClass !== classContext.classDefinition.name &&
                    !classContext.classDefinition.methods.some((declared) => declared.name === method.name)))) {
                continue;
              }
              suggestions.set(keyword, completion(keyword, vscode.CompletionItemKind.Keyword, group));
            }
          }
          if (isAssignmentOperatorPosition(linePrefix)) {
            for (const operator of language.references.compoundAssignmentOperators) {
              suggestions.set(operator, completion(
                operator,
                vscode.CompletionItemKind.Operator,
                "compound assignment"
              ));
            }
          }

          for (const symbol of moduleIndex.interfaceIndex.allFunctions()) {
            const qualifiedName = `${symbol.module}.${symbol.name}`;
            const autoImport = autoImportsByQualifiedName.get(qualifiedName);
            const visible = importedSymbols.get(symbol.name);
            const autoIncluded = visible?.autoIncluded === true && visible.module === symbol.module;
            const item = completion(
              symbol.name,
              vscode.CompletionItemKind.Function,
              `${symbol.signature} · ${symbol.module}` +
                `${autoImport ? " · auto-import" : autoIncluded ? " · project auto-include" : ""}` +
                ` · ${status(symbol)}`,
              completionDocumentation(symbol.documentation, symbol)
            );
            addAutoImportEdit(item, autoImport, moduleIndex, document);
            markUnsafeInRealTime(item, symbol, symbols.realTimeContext);
            suggestions.set(symbol.name, item);
          }

          for (const type of moduleIndex.interfaceIndex.allTypes()) {
            const constructor = type.constructor;
            if (!constructor || !type.name) continue;
            const callable = {
              ...constructor,
              name: type.name,
              kind: "constructor",
              signature: constructor.signature ?? `${type.name}(): ${type.name}`,
              returnType: type.name,
              documentation: constructor.documentation || type.documentation
            };
            const item = completion(
              type.name,
              vscode.CompletionItemKind.Class,
              `${callable.signature} · ${type.module ?? "native"} · ${status(callable)}`,
              completionDocumentation(callable.documentation, callable)
            );
            item.insertText = methodSnippet(callable);
            markUnsafeInRealTime(item, callable, symbols.realTimeContext);
            suggestions.set(`native-constructor:${type.name}`, item);
          }

          for (const [name, functionSymbol] of symbols.functions) {
            suggestions.set(name, completion(name, vscode.CompletionItemKind.Function, functionSymbol.signature));
          }
          for (const [name, importedSymbol] of importedSymbols) {
            if (importedSymbol.kind === "native-type") {
              const descriptor = {
                ...importedSymbol,
                name,
                kind: "constructor",
                returnType: name,
                signature: importedSymbol.signature ?? `${name}(): ${name}`
              };
              const item = completion(name, vscode.CompletionItemKind.Class,
                `${descriptor.signature} · ${descriptor.module ?? "native"} · ${status(descriptor)}`,
                completionDocumentation(descriptor.documentation, descriptor));
              item.insertText = methodSnippet(descriptor);
              markUnsafeInRealTime(item, descriptor, symbols.realTimeContext);
              suggestions.set(name, item);
              continue;
            }
            const detail = importedSymbol.realTimeSafe === undefined
              ? importedSymbol.signature
              : `${importedSymbol.signature} · ${status(importedSymbol)}`;
            const documentation = importedSymbol.realTimeSafe === undefined
              ? "Imported exported Froglet source function."
              : completionDocumentation(importedSymbol.documentation, importedSymbol);
            const item = completion(name, vscode.CompletionItemKind.Function, detail, documentation);
            if (importedSymbol.realTimeSafe !== undefined) {
              markUnsafeInRealTime(item, importedSymbol, symbols.realTimeContext);
            }
            suggestions.set(name, item);
          }
          for (const candidate of autoImports.filter((symbol) => symbol.kind === "source")) {
            const item = completion(
              candidate.name,
              vscode.CompletionItemKind.Function,
              `${candidate.signature} · ${candidate.module} · auto-import`,
              "Exported Froglet source function."
            );
            addAutoImportEdit(item, candidate, moduleIndex, document);
            suggestions.set(`auto:${candidate.qualifiedName}`, item);
          }
          for (const [name, classSymbol] of classSymbols) {
            const item = completion(
              name,
              classSymbol.isInterface ? vscode.CompletionItemKind.Interface :
                classSymbol.isStruct ? vscode.CompletionItemKind.Struct : vscode.CompletionItemKind.Class,
              classSymbol.isInstantiable ? `${classSymbol.signature} · ${status(classSymbol)}` :
                `${classSymbol.kind}${classSymbol.isAbstract && !classSymbol.isInterface ? " · abstract" : ""}`,
              completionDocumentation(classSymbol.documentation, classSymbol)
            );
            if (classSymbol.isInstantiable) {
              item.insertText = methodSnippet(classSymbol);
              markUnsafeInRealTime(item, classSymbol, symbols.realTimeContext);
            }
            suggestions.set(name, item);
          }
          for (const [name, value] of symbols.visibleValues) {
            const typeDetail = value.declaredType ? value.typeName : `${value.typeName} (inferred)`;
            const exported = exportedGlobals.get(name);
            suggestions.set(name, completion(
              name,
              vscode.CompletionItemKind.Variable,
              exported ? `${typeDetail} · C# ${exported.generatedName}` : typeDetail,
              exported?.documentation
            ));
          }
          if (classContext && !classContext.insideCallable && !classContext.classDefinition.isInterface) {
            const inheritedMethods = (classContext.classDefinition.resolvedMethods ?? [])
              .filter((method) => method.declaringClass !== classContext.classDefinition.name &&
                !classContext.classDefinition.methods.some((declared) => declared.name === method.name));
            for (const method of inheritedMethods) {
              const item = completion(
                `override ${method.name}`,
                vscode.CompletionItemKind.Method,
                `override ${method.signature} · inherited from ${method.declaringClass}`,
                "Generate an explicit override for the inherited method."
              );
              item.insertText = new vscode.SnippetString(generatedOverrideSnippet(method));
              suggestions.set(`override:${method.name}`, item);
            }
          }
          for (const snippet of language.snippets) {
            if (snippet.label === "defer" && insideTryBlock(source, offset)) continue;
            if (snippet.label === "rethrow" && !insideCatchBlock(source, offset)) continue;
            const insertText = contextualSnippetText(snippet, classContext, afterClosingBrace);
            if (insertText === undefined) continue;
            const item = completion(snippet.label, vscode.CompletionItemKind.Snippet, snippet.detail);
            item.insertText = new vscode.SnippetString(insertText);
            suggestions.set(`snippet:${snippet.label}`, item);
          }
        }
        return [...suggestions.values()];
      }
    },
    "."
  );
  const codeActions = vscode.languages.registerCodeActionsProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideCodeActions(document, range, codeActionContext) {
        const source = document.getText();
        const actions = [];
        if (codeActionContext.diagnostics.some((diagnostic) => diagnostic.code === "FLET1204")) {
          const moduleIndex = await loadModuleIndex(document, context);
          const name = document.getText(document.getWordRangeAtPosition(range.start) ?? range);
          for (const candidate of getAutoImportCandidates(moduleIndex, document.uri.fsPath)
            .filter((entry) => entry.name === name)) {
            const importEdit = createAutoImportEdit(
              moduleIndex,
              document.uri.fsPath,
              candidate.qualifiedName
            );
            if (!importEdit) continue;
            const action = new vscode.CodeAction(
              `Import '${candidate.qualifiedName}'`,
              vscode.CodeActionKind.QuickFix
            );
            const edit = new vscode.WorkspaceEdit();
            edit.insert(document.uri, document.positionAt(importEdit.offset), importEdit.text);
            action.edit = edit;
            action.diagnostics = codeActionContext.diagnostics.filter(
              (diagnostic) => diagnostic.code === "FLET1204"
            );
            actions.push(action);
          }
        }
        const inference = inferUnambiguousAnnotation(source, document.offsetAt(range.start));
        if (!inference) {
          return actions;
        }
        const action = new vscode.CodeAction(
          `Add type annotation '${inference.typeName}'`,
          vscode.CodeActionKind.QuickFix
        );
        const edit = new vscode.WorkspaceEdit();
        edit.insert(document.uri, document.positionAt(inference.insertOffset), `: ${inference.typeName}`);
        action.edit = edit;
        actions.push(action);
        return actions;
      }
    },
    { providedCodeActionKinds: [vscode.CodeActionKind.QuickFix] }
  );
  const hoverProvider = vscode.languages.registerHoverProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideHover(document, position) {
        const source = document.getText();
        const offset = document.offsetAt(position);
        if (getCompletionContext(source, offset) !== "code") {
          return undefined;
        }
        const analysis = await analyzeDocument(document, source, offset, context);
        const hover = getHoverInfo(
          source,
          offset,
          analysis.callables,
          analysis.symbols.visibleValues,
          {
            symbols: analysis.symbols,
            getMember: (type, name) => typedMember(analysis.moduleIndex.interfaceIndex, type, name) ??
              sourceClassMember(analysis.moduleIndex, document.uri.fsPath, type, name, offset),
            getQualifiedMember: (qualifiedName) => getIncludedSymbols(analysis.moduleIndex, document.uri.fsPath)
              .aliases.find((entry) => entry.qualifiedName === qualifiedName)?.symbol,
            getType: (name) => analysis.moduleIndex.interfaceIndex.getType(name) ??
              getVisibleTypeSymbols(analysis.moduleIndex, document.uri.fsPath).get(name) ??
              analysis.classSymbols.get(name)
          }
        );
        return hover
          ? new vscode.Hover(hoverMarkdown(hover), rangeFor(source, hover.start, hover.end))
          : undefined;
      }
    }
  );
  const signatureProvider = vscode.languages.registerSignatureHelpProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideSignatureHelp(document, position) {
        const source = document.getText();
        const offset = document.offsetAt(position);
        if (getCompletionContext(source, offset) !== "code") {
          return undefined;
        }
        const analysis = await analyzeDocument(document, source, offset, context);
        const signatureContext = getSignatureContext(source, offset, analysis.callables, {
          symbols: analysis.symbols,
          getMember: (type, name) => typedMember(analysis.moduleIndex.interfaceIndex, type, name) ??
            sourceClassMember(analysis.moduleIndex, document.uri.fsPath, type, name, offset)
        });
        if (!signatureContext) {
          return undefined;
        }
        const signature = new vscode.SignatureInformation(
          signatureContext.symbol.signature,
          signatureContext.symbol.documentation
        );
        signature.parameters = (signatureContext.symbol.parameters ?? []).map((parameter, index) =>
          new vscode.ParameterInformation(
            parameterLabel(parameter, signatureContext.symbol, index),
            parameter.description
          )
        );
        const help = new vscode.SignatureHelp();
        help.signatures = [signature];
        help.activeSignature = 0;
        help.activeParameter = signatureContext.activeParameter;
        return help;
      }
    },
    "(",
    ","
  );
  const definitionProvider = vscode.languages.registerDefinitionProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideDefinition(document, position) {
        const moduleIndex = await loadModuleIndex(document, context);
        const offset = document.offsetAt(position);
        const target = resolveSymbolAt(moduleIndex, document.uri.fsPath, offset) ??
          resolveNativeTarget(moduleIndex, document, offset);
        if (!target) {
          return undefined;
        }
        if (target.exported && target.generatedName && target.start <= offset && offset <= target.end) {
          const generated = await generatedBindingLocations(document, target.generatedName);
          if (generated.length) {
            return generated;
          }
        }
        return locationFor(moduleIndex, target);
      }
    }
  );
  const referenceProvider = vscode.languages.registerReferenceProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideReferences(document, position, referenceContext) {
        const moduleIndex = await loadModuleIndex(document, context);
        const target = resolveSymbolAt(moduleIndex, document.uri.fsPath, document.offsetAt(position));
        if (!target) {
          return [];
        }
        return findReferences(moduleIndex, target, referenceContext.includeDeclaration)
          .map((entry) => locationFor(moduleIndex, entry));
      }
    }
  );
  const renameProvider = vscode.languages.registerRenameProvider(
    { language: "froglet", scheme: "file" },
    {
      async prepareRename(document, position) {
        const moduleIndex = await loadModuleIndex(document, context);
        const target = resolveSymbolAt(moduleIndex, document.uri.fsPath, document.offsetAt(position));
        if (!target) {
          return undefined;
        }
        return {
          range: rangeFor(moduleIndex.modulesByPath.get(target.path).source, target.start, target.end),
          placeholder: target.name
        };
      },
      async provideRenameEdits(document, position, newName) {
        const moduleIndex = await loadModuleIndex(document, context);
        const target = resolveSymbolAt(moduleIndex, document.uri.fsPath, document.offsetAt(position));
        if (!target) {
          return undefined;
        }
        const workspaceEdit = new vscode.WorkspaceEdit();
        for (const edit of renameSymbol(moduleIndex, target, newName)) {
          const module = moduleIndex.modulesByPath.get(edit.path);
          workspaceEdit.replace(
            vscode.Uri.file(edit.path),
            rangeFor(module.source, edit.start, edit.end),
            edit.newText
          );
        }
        return workspaceEdit;
      }
    }
  );
  const formattingProvider = vscode.languages.registerDocumentFormattingEditProvider(
    [{ language: "froglet", scheme: "file" }, { language: "froglet-interface", scheme: "file" }],
    {
      provideDocumentFormattingEdits(document, options) {
        const indentUnit = options.insertSpaces ? " ".repeat(options.tabSize) : "\t";
        return indentationEdits(document.getText(), indentUnit).map((edit) =>
          vscode.TextEdit.replace(rangeFor(document.getText(), edit.start, edit.end), edit.newText)
        );
      }
    }
  );
  const projectCompletionProvider = vscode.languages.registerCompletionItemProvider(
    { language: "froglet-project", scheme: "file" },
    {
      async provideCompletionItems(document, position) {
        const prefix = document.lineAt(position.line).text.slice(0, position.character);
        const startup = await startupCompletionItems(document, prefix, context);
        if (startup) return startup;
        const feature = /^\s*feature(?:\s+([\p{L}_][\p{L}\p{Nd}_.]*))?(?:\s+([\p{L}\p{Nd}_\s]*))?$/u.exec(prefix);
        if (feature) {
          const configured = vscode.workspace.getConfiguration("froglet").get("featureManifests", []);
          const names = (Array.isArray(configured) ? configured : [])
            .map((entry) => entry && entry.feature).filter((name) => typeof name === "string");
          if (!feature[1] || !/\s$/u.test(prefix)) {
            return names.filter((name) => name.startsWith(feature[1] ?? ""))
              .map((name) => completion(name, vscode.CompletionItemKind.Module, "Installed Froglet feature manifest"));
          }
          const selected = configured.find((entry) => entry?.feature === feature[1]);
          const permissions = ["declarative", "runtime", "compiler", "native"];
          return permissions.filter((permission) => !(selected?.permissions ?? []).includes(permission))
            .map((permission) => completion(permission, vscode.CompletionItemKind.Keyword,
              "Feature authorization permission"));
        }
        if (!/^\s*include\s+[\p{L}\p{Nd}_.]*$/u.test(prefix)) return [];
        const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
        return [...interfaces.modulesByName.keys()].map((moduleName) => completion(
          moduleName,
          vscode.CompletionItemKind.Module,
          `${moduleName}.fleti · native module`
        ));
      }
    }
  );
  const projectDefinitionProvider = vscode.languages.registerDefinitionProvider(
    { language: "froglet-project", scheme: "file" },
    {
      async provideDefinition(document, position) {
        const range = document.getWordRangeAtPosition(position, /[\p{L}_][\p{L}\p{Nd}_.]*/u);
        if (!range) return undefined;
        const manifestLine = document.lineAt(position.line).text;
        const startupTarget = parseStartupLine(manifestLine);
        if (startupTarget) {
          const token = document.getText(range);
          const manifestDirectory = path.dirname(document.uri.fsPath);
          const startupFile = normalizeStartupFile(manifestDirectory, startupTarget.path);
          if (token === startupTarget.path || startupTarget.path.includes(token)) {
            if (startupFile) return new vscode.Location(vscode.Uri.file(startupFile), new vscode.Position(0, 0));
          }
          if (startupTarget.targetName && token === startupTarget.targetName) {
            const target = await resolveStartupTargetDefinition(startupFile, startupTarget, document, context);
            if (target) return target;
          }
        }
        const moduleName = document.getText(range);
        const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
        const target = interfaces.modulesByName.get(moduleName);
        return target ? new vscode.Location(vscode.Uri.file(target.path), new vscode.Position(0, 0)) : undefined;
      }
    }
  );
  const refreshDiagnostics = (document) => {
    if (document?.languageId !== "froglet" || document.uri.scheme !== "file") {
      return;
    }
    publishModuleDiagnostics(document, moduleDiagnostics, context, moduleDiagnosticState).catch((error) => {
      console.error("Unable to refresh Froglet module diagnostics.", error);
    });
  };
  const fileWatcher = vscode.workspace.createFileSystemWatcher("**/*.{flet,fleti,fletproj}");
  context.subscriptions.push(
    runFileCommand,
    provider,
    codeActions,
    hoverProvider,
    signatureProvider,
    definitionProvider,
    referenceProvider,
    renameProvider,
    formattingProvider,
    projectCompletionProvider,
    projectDefinitionProvider,
    moduleDiagnostics,
    projectDiagnostics,
    fileWatcher,
    vscode.workspace.onDidOpenTextDocument(refreshDiagnostics),
    vscode.workspace.onDidChangeTextDocument((event) => refreshDiagnostics(event.document)),
    vscode.workspace.onDidSaveTextDocument(refreshDiagnostics),
    vscode.workspace.onDidChangeConfiguration((event) => {
      if (event.affectsConfiguration("froglet.entryFile") || event.affectsConfiguration("froglet.interfacePaths")) {
        refreshDiagnostics(vscode.window.activeTextEditor?.document);
      }
    }),
    fileWatcher.onDidCreate(() => refreshDiagnostics(vscode.window.activeTextEditor?.document)),
    fileWatcher.onDidChange(() => refreshDiagnostics(vscode.window.activeTextEditor?.document)),
    fileWatcher.onDidDelete(() => refreshDiagnostics(vscode.window.activeTextEditor?.document))
  );

  const refreshProject = (document) => {
    if (document?.languageId !== "froglet-project" || document.uri.scheme !== "file") return;
    publishProjectDiagnostics(document, projectDiagnostics, context).catch((error) =>
      console.error("Unable to refresh Froglet project diagnostics.", error));
  };
  context.subscriptions.push(
    vscode.workspace.onDidOpenTextDocument(refreshProject),
    vscode.workspace.onDidChangeTextDocument((event) => refreshProject(event.document)),
    vscode.workspace.onDidSaveTextDocument(refreshProject)
  );
  for (const document of vscode.workspace.textDocuments) {
    refreshDiagnostics(document);
    refreshProject(document);
  }
}

function isNullableSuffixPosition(prefix) {
  return /(?:^|:|\b(?:var|const)\s+)[\p{L}_][\p{L}\p{Nd}_]*(?:<[^>]*>)?$/u.test(prefix);
}

function parseStartupLine(line) {
  const match = /^\s*startup\s+([^\s;]+)\s+(root|function|event)(?:\s+([^\s;]+))?\s*;?\s*$/u.exec(line);
  if (!match) return undefined;
  return { path: match[1].replaceAll("\\", "/"), targetKind: match[2], targetName: match[3] ?? "" };
}

function normalizeStartupFile(manifestDirectory, relativePath) {
  if (!relativePath || path.isAbsolute(relativePath) || /^[A-Za-z]:[\\/]/u.test(relativePath)) return undefined;
  const normalized = relativePath.replaceAll("\\", "/");
  const segments = normalized.split("/");
  if (!normalized.toLowerCase().endsWith(".flet") || segments.some((segment) => !segment || segment === "." || segment === "..")) {
    return undefined;
  }
  return path.resolve(manifestDirectory, ...segments);
}

async function startupSourceFiles(document) {
  const root = path.dirname(document.uri.fsPath);
  const uris = await vscode.workspace.findFiles(
    new vscode.RelativePattern(root, "**/*.flet"),
    "**/{.git,bin,obj,node_modules}/**"
  );
  return Promise.all(uris.map(async (uri) => ({
    path: uri.fsPath,
    source: Buffer.from(await vscode.workspace.fs.readFile(uri)).toString("utf8")
  })));
}

async function startupCompletionItems(document, prefix, context) {
  const match = /^\s*startup(?:\s+([^\s;]*)(?:\s+(root|function|event)?(?:\s+([^\s;]*))?)?)?$/u.exec(prefix);
  if (!match) return undefined;
  const manifestDirectory = path.dirname(document.uri.fsPath);
  const filePrefix = (match[1] ?? "").replaceAll("\\", "/");
  const kind = match[2];
  const targetPrefix = match[3] ?? "";
  const hasTrailingWhitespace = /\s$/u.test(prefix);
  if (!match[1] || (!kind && !hasTrailingWhitespace)) {
    const files = await startupSourceFiles(document);
    return files
      .map((file) => path.relative(manifestDirectory, file.path).split(path.sep).join("/"))
      .filter((file) => file.startsWith(filePrefix))
      .map((file) => completion(file, vscode.CompletionItemKind.File,
        "Startup Froglet source file relative to this manifest."));
  }
  if (!kind && hasTrailingWhitespace && normalizeStartupFile(manifestDirectory, filePrefix)) {
    return ["root", "function", "event"].map((target) => completion(
      target,
      target === "event" ? vscode.CompletionItemKind.Event : vscode.CompletionItemKind.Keyword,
      target === "root" ? "Execute the whole startup file." :
        target === "function" ? "Invoke a named function after module initialization." :
          "Dispatch a qualified event contract."
    ));
  }
  if (!kind) return [];
  const startupFile = normalizeStartupFile(manifestDirectory, filePrefix);
  if (kind === "function") {
    if (!startupFile) return [];
    const files = await startupSourceFiles(document);
    const sourceFile = files.find((file) => path.resolve(file.path) === startupFile);
    if (!sourceFile) return [];
    const parsed = parseModule(sourceFile.source, sourceFile.path, manifestDirectory);
    return parsed.functions
      .filter((entry) => entry.name.startsWith(targetPrefix))
      .map((entry) => completion(entry.name, vscode.CompletionItemKind.Function,
        `${entry.signature ?? entry.name} · startup function`));
  }
  const interfaces = await loadInterfaceIndex(document, manifestDirectory, context);
  const files = await startupSourceFiles(document);
  const events = new Map();
  for (const file of files) {
    const parsed = parseModule(file.source, file.path, manifestDirectory);
    for (const event of parsed.events ?? []) {
      events.set(`${parsed.moduleName}.${event.eventName ?? event.name}`, {
        ...event,
        module: parsed.moduleName,
        path: file.path,
        source: file.source
      });
    }
  }
  for (const event of interfaces.allEvents?.() ?? []) {
    events.set(event.eventName ?? `${event.module}.${event.name}`, event);
  }
  return [...events.values()]
    .filter((event) => (event.eventName ?? event.name).startsWith(targetPrefix))
    .map((event) => completion(
      event.eventName ?? event.name,
      vscode.CompletionItemKind.Event,
      `${event.signature ?? event.name} · event startup target`
    ));
}

async function resolveStartupTargetDefinition(startupFile, startup, document, context) {
  if (!startupFile) return undefined;
  const files = await startupSourceFiles(document);
  const sourceFile = files.find((file) => path.resolve(file.path) === startupFile);
  if (sourceFile) {
    const parsed = parseModule(sourceFile.source, sourceFile.path, path.dirname(document.uri.fsPath));
    if (startup.targetKind === "function") {
      const target = parsed.functions.find((entry) => entry.name === startup.targetName);
      if (target) return new vscode.Location(vscode.Uri.file(sourceFile.path), rangeFor(sourceFile.source, target.nameStart, target.nameEnd));
    }
    if (startup.targetKind === "event") {
      const target = parsed.events?.find((entry) => `${parsed.moduleName}.${entry.eventName ?? entry.name}` === startup.targetName);
      if (target) return new vscode.Location(vscode.Uri.file(sourceFile.path), rangeFor(sourceFile.source, target.nameStart, target.nameEnd));
    }
  }
  if (startup.targetKind === "event") {
    const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
    const target = (interfaces.allEvents?.() ?? []).find((event) =>
      (event.eventName ?? `${event.module}.${event.name}`) === startup.targetName);
    if (target) return new vscode.Location(vscode.Uri.file(target.path), rangeFor(target.source, target.start, target.end));
  }
  return undefined;
}

async function runFrogletFile() {
  const editor = vscode.window.activeTextEditor;
  const document = editor?.document;
  const isProjectManifest = document?.languageId === "froglet-project";
  if (!document || (!isProjectManifest && document.languageId !== "froglet") || document.uri.scheme !== "file") {
    await vscode.window.showErrorMessage("Open a physical .flet or froglet.fletproj file before running Froglet.");
    return;
  }
  if (document.isDirty && !await document.save()) return;
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const coreProject = resolveCoreProject(
    document.uri.fsPath,
    workspaceFolder?.uri.fsPath,
    fsSync.existsSync
  );
  if (!coreProject) {
    await vscode.window.showErrorMessage(
      "Core/Core.csproj could not be found in the Froglet file or workspace parent directories."
    );
    return;
  }
  const configuration = vscode.workspace.getConfiguration("froglet", document.uri);
  const defaultMode = configuration.get("runner.defaultMode", "vm");
  const modes = [
    {
      label: "VM",
      description: "Run the whole script or invoke a named function after module initialization.",
      detail: "Function mode preserves globals and applies an independent VM instruction budget.",
      mode: "vm"
    },
    {
      label: "IL",
      description: "Shared typed IL module for supported scripts, including Core event dispatch.",
      detail: "Preserves globals across callbacks; no budget by default, optional safe or exact accounting.",
      mode: "il"
    }
  ].sort((left, right) => left.mode === defaultMode ? -1 : right.mode === defaultMode ? 1 : 0);
  const selected = await vscode.window.showQuickPick(modes, {
    title: "Run Froglet File",
    placeHolder: "Execution mode"
  });
  if (!selected) return;

  const legacyIlFunction = selected.mode === "il" ? configuration.get("runner.ilFunction", "") : "";
  let functionName = configuration.get("runner.function", "") || legacyIlFunction;
  let eventName = "";
  let rootFile = "";
  if (isProjectManifest) {
    const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
    const registered = new Set(interfaces.modulesByName.keys());
    for (const symbol of interfaces.allFunctions()) registered.add(symbol.module);
    const manifest = parseProjectManifest(document.getText(), document.uri.fsPath, registered);
    const startup = manifest.startup;
    const configuredRoot = configuration.get("runner.root", "").trim();
    const configuredEvent = configuration.get("runner.event", "").trim();
    const configuredFunction = configuration.get("runner.function", "").trim();
    if ([configuredRoot, configuredEvent, configuredFunction].filter(Boolean).length > 1) {
      await vscode.window.showErrorMessage("Froglet startup overrides --root, --function, and --event are mutually exclusive.");
      return;
    }
    const startupChoices = [
      {
        label: "Root file",
        description: startup?.targetKind === "root" ? `${startup.path} · manifest startup` :
          "Execute the manifest startup file as a whole module.",
        kind: "root",
        value: configuredRoot || (startup?.targetKind === "root" ? startup.path : "")
      },
      {
        label: "Function",
        description: configuredFunction ? `${configuredFunction} · configured override` :
          startup?.targetKind === "function" ? `${startup.path} · ${startup.targetName}` :
          "Invoke a function from the manifest startup file.",
        kind: "function",
        value: startup
      },
      {
        label: "Event",
        description: configuredEvent ? `${configuredEvent} · configured override` :
          startup?.targetKind === "event" ? `${startup.path} · ${startup.targetName}` :
          "Dispatch an event contract from the manifest startup file.",
        kind: "event",
        value: startup
      }
    ];
    const startupSelection = await vscode.window.showQuickPick(startupChoices, {
      title: "Froglet Startup Target",
      placeHolder: "Choose the mutually exclusive root, function, or event override."
    });
    if (!startupSelection) return;
    if (startupSelection.kind === "root") {
      rootFile = startupSelection.value;
      functionName = "";
    } else if (startupSelection.kind === "function") {
      const configured = configuredFunction || (startup?.targetKind === "function" ? startup.targetName : functionName);
      functionName = await vscode.window.showInputBox({
        title: "Startup Function",
        prompt: "One function identifier from the startup .flet file.",
        value: configured ?? ""
      });
      if (functionName === undefined) return;
    } else {
      const configured = configuredEvent || (startup?.targetKind === "event" ? startup.targetName : "");
      eventName = await vscode.window.showInputBox({
        title: "Startup Event",
        prompt: "Qualified event name (for example game.start).",
        value: configured
      });
      if (eventName === undefined) return;
      functionName = "";
    }
  } else {
    functionName = await vscode.window.showInputBox({
      title: selected.mode === "vm" ? "VM Function (Optional)" : "Strict IL Function (Optional)",
      prompt: selected.mode === "vm"
        ? "Leave empty for the whole script. A function run initializes the module and preserves its globals."
        : "Leave empty for whole-file execution through the shared IL module and Core event dispatch.",
      value: functionName
    });
    if (functionName === undefined) return;
  }

  let functionArguments = [];
  if (functionName.trim() || eventName.trim()) {
    functionArguments = configuration.get("runner.arguments", []);
    if (!functionArguments.length && selected.mode === "il") {
      functionArguments = configuration.get("runner.ilArguments", []);
    }
    const argumentText = await vscode.window.showInputBox({
      title: `${selected.mode === "vm" ? "VM" : "Strict IL"} Startup Arguments`,
      prompt: "JSON scalar array: String, Bool, numeric, or null. Objects, Lists, Maps, and ref values require C#.",
      value: JSON.stringify(functionArguments),
      validateInput: (value) => {
        try {
          parseFunctionArguments(value);
          return undefined;
        } catch (error) {
          return error.message;
        }
      }
    });
    if (argumentText === undefined) return;
    functionArguments = parseFunctionArguments(argumentText);
  }

  let maxInstructions = configuration.get("runner.maxInstructions", 0);
  let ilBudgetMode = "off";
  if (selected.mode === "il") {
    const configuredBudgetMode = configuration.get("runner.ilBudgetMode", "off");
    const budgetModes = [
      {
        label: "Off",
        description: "Recommended performance default",
        detail: "Generates no IL counter, wrapper, or checks.",
        mode: "off"
      },
      {
        label: "Safe",
        description: "Low overhead, approximate count",
        detail: "Checks function entries and taken backward loop edges; protects loops and recursion.",
        mode: "safe"
      },
      {
        label: "Exact",
        description: "Deterministic VM-equivalent count",
        detail: "Counts every reachable Froglet opcode in basic-block batches with higher overhead.",
        mode: "exact"
      }
    ].sort((left, right) =>
      left.mode === configuredBudgetMode ? -1 : right.mode === configuredBudgetMode ? 1 : 0
    );
    const selectedBudget = await vscode.window.showQuickPick(budgetModes, {
      title: "IL Instruction Budget",
      placeHolder: "Off is recommended unless runaway-code protection or deterministic accounting is needed."
    });
    if (!selectedBudget) return;
    ilBudgetMode = selectedBudget.mode;
    if (ilBudgetMode === "off") {
      maxInstructions = 0;
    } else {
      const limit = await vscode.window.showInputBox({
        title: `${selectedBudget.label} IL Instruction Limit`,
        prompt: ilBudgetMode === "safe"
          ? "Positive approximate limit; resets for each root invocation."
          : "Positive deterministic Froglet-opcode limit; resets for each root invocation.",
        value: Number(maxInstructions) > 0 ? String(maxInstructions) : "",
        validateInput: (value) => /^[1-9]\d*$/u.test(value.trim())
          ? undefined
          : "Enter a positive instruction count."
      });
      if (limit === undefined) return;
      maxInstructions = limit.trim();
    }
  }

  const argumentsList = buildRunnerArguments({
    coreProject,
    entryFile: document.uri.fsPath,
    mode: selected.mode,
    functionName,
    eventName,
    rootFile,
    arguments: functionArguments,
    budgetMode: selected.mode === "il" && ilBudgetMode !== "off" ? ilBudgetMode : undefined,
    maxInstructions,
    width: configuration.get("runner.width", 0),
    height: configuration.get("runner.height", 0),
    title: configuration.get("runner.title", "")
  });
  const backendLabel = backendStatus(selected.mode, functionName, ilBudgetMode, maxInstructions, eventName).label;
  const task = new vscode.Task(
    {
      type: "froglet",
      mode: selected.mode,
      functionName: functionName.trim(),
      eventName: eventName.trim(),
      rootFile,
      budgetMode: ilBudgetMode,
      entryFile: document.uri.fsPath
    },
    workspaceFolder ?? vscode.TaskScope.Workspace,
    `Run ${path.basename(document.uri.fsPath)} (${backendLabel})`,
    "Froglet",
    new vscode.ProcessExecution("dotnet", argumentsList, { cwd: path.dirname(path.dirname(coreProject)) }),
    []
  );
  task.presentationOptions = {
    reveal: vscode.TaskRevealKind.Always,
    panel: vscode.TaskPanelKind.Dedicated,
    focus: true,
    clear: false
  };
  await vscode.tasks.executeTask(task);
}

function isAssignmentOperatorPosition(linePrefix) {
  return /(?:[\p{L}_][\p{L}\p{Nd}_]*(?:\s*\.\s*[\p{L}_][\p{L}\p{Nd}_]*)?|[\p{L}_][\p{L}\p{Nd}_]*\s*\[[^\r\n]+\])\s*$/u
    .test(linePrefix);
}

function inheritanceTypeCompletionKind(prefix) {
  const qualified = "[\\p{L}_][\\p{L}\\p{Nd}_]*(?:\\.[\\p{L}_][\\p{L}\\p{Nd}_]*)*";
  if (new RegExp(`\\b(?:abstract\\s+)?class\\s+${qualified}\\s+extends\\s+${qualified}$`, "u")
    .test(prefix)) {
    return "base";
  }
  if (new RegExp(`\\b(?:abstract\\s+class|class|interface)\\s+${qualified}(?:\\s+extends\\s+${qualified})?\\s*:\\s*(?:${qualified}\\s*,\\s*)*${qualified}$`, "u")
    .test(prefix)) {
    return "interface";
  }
  return undefined;
}

function instantiableClassSymbols(classSymbols) {
  return [...classSymbols].filter(([, symbol]) => symbol.isInstantiable);
}

function sourceClassMember(moduleIndex, modulePath, type, name, offset) {
  return getClassMembers(moduleIndex, modulePath, runtimeType(type), offset)
    .find((member) => member.name === name);
}

function contextualSnippetText(snippet, classContext, afterClosingBrace) {
  const classOnly = [
    "init", "readonlyfield", "privatefield", "tostring", "equalshashcode", "hashcodeequals", "valuehooks"
  ]
    .includes(snippet.label);
  const directClassBody = Boolean(classContext && !classContext.insideCallable);
  const moduleOnly = ["class", "interface", "abstractclass"].includes(snippet.label) ||
    snippet.label.startsWith("ongame");
  const abstractMethod = snippet.label === "abstractfun";
  const supportsAbstractMethod = directClassBody &&
    (classContext.classDefinition.isAbstract || classContext.classDefinition.isInterface);
  if (classOnly && !directClassBody || moduleOnly && classContext ||
      abstractMethod && !supportsAbstractMethod ||
      snippet.label === "else" && !afterClosingBrace) {
    return undefined;
  }
  if (classOnly && classContext.classDefinition.isInterface) return undefined;
  if (!classOnly) return snippet.insertText;
  return generatedClassSnippet(snippet.label, classContext.classDefinition);
}

function insideTryBlock(source, offset) {
  return /\btry\s*\{[^}]*$/su.test(source.slice(0, offset));
}

function insideCatchBlock(source, offset) {
  return /\bcatch\s*\([^)]*\)\s*\{[^}]*$/su.test(source.slice(0, offset));
}

function generatedClassSnippet(label, classDefinition) {
  const className = classDefinition.name;
  const methods = new Set(classDefinition.methods.map((method) => method.name));
  const inheritedMethods = new Set((classDefinition.resolvedMethods ?? [])
    .filter((method) => method.declaringClass !== className)
    .map((method) => method.name));
  const hookPrefix = (name) => inheritedMethods.has(name) ? "override " : "";
  if (label === "init") {
    if (classDefinition.constructor) return undefined;
    const assignableFields = classDefinition.fields.filter((field) => !field.isConstant);
    const parameters = assignableFields.map((field) => `${field.name}: ${field.typeName}`).join(", ");
    const assignments = assignableFields.map((field) => `    this.${field.name} = ${field.name};`);
    return `init(${parameters}) {${assignments.length ? `\n${assignments.join("\n")}\n` : ""}}`;
  }
  const toString = methods.has("toString") ? undefined :
    `${hookPrefix("toString")}fun toString(): String {\n    return "${className}";\n}`;
  // Value hooks intentionally start as safe stubs.  The compiler owns the
  // exact hook contract; do not guess that every field participates in value
  // equality or hashing.
  const equals = methods.has("equals") ? undefined :
    `${hookPrefix("equals")}fun equals(other: ${className}): Bool {\n    return true;\n}`;
  const hashCode = methods.has("hashCode") ? undefined :
    `${hookPrefix("hashCode")}fun hashCode(): Int {\n    return 0;\n}`;
  if (label === "tostring") return toString;
  if (["equalshashcode", "hashcodeequals"].includes(label)) {
    const equalityHooks = [equals, hashCode].filter(Boolean);
    return equalityHooks.length ? equalityHooks.join("\n\n") : undefined;
  }
  const hooks = [toString, equals, hashCode].filter(Boolean);
  return hooks.length ? hooks.join("\n\n") : undefined;
}

function generatedOverrideSnippet(method) {
  const parameters = (method.parameters ?? [])
    .map((parameter) => `${parameter.isReference ? "ref " : ""}${parameter.name}: ${parameter.typeName}`)
    .join(", ");
  const returnType = method.returnType ?? "Any";
  const body = returnType === "Void" ? "" : "\n    \${0}\n";
  return `override fun ${method.name}(${parameters}): ${returnType} {${body}}`;
}

async function analyzeDocument(document, source, offset, context) {
  const moduleIndex = await loadModuleIndex(document, context);
  const importedSymbols = getImportedSymbols(moduleIndex, document.uri.fsPath);
  const eventContracts = getAvailableEvents(moduleIndex, document.uri.fsPath);
  const classSymbols = getClassSymbols(moduleIndex, document.uri.fsPath);
  const callableSymbols = new Map([...importedSymbols, ...instantiableClassSymbols(classSymbols)]);
  for (const type of moduleIndex.interfaceIndex.allTypes()) {
    if (!type.constructor || !type.name) continue;
    callableSymbols.set(type.name, {
      ...type.constructor,
      name: type.name,
      kind: "constructor",
      returnType: type.name,
      signature: type.constructor.signature ?? `${type.name}(): ${type.name}`
    });
  }
  const symbols = scanSymbols(source, offset, callableSymbols, eventContracts);
  const classContext = getClassContext(moduleIndex, document.uri.fsPath, offset);
  if (classContext?.insideCallable) {
    symbols.visibleValues.set("this", {
      name: "this",
      typeName: classContext.classDefinition.name,
      declaredType: true
    });
    if (classContext.insideMethod && classContext.classDefinition.baseType) {
      symbols.visibleValues.set("super", {
        name: "super",
        typeName: classContext.classDefinition.baseType,
        declaredType: true
      });
    }
  }
  const callables = new Map(moduleIndex.interfaceIndex.allFunctions().map((symbol) => [symbol.name, symbol]));
  for (const type of moduleIndex.interfaceIndex.allTypes()) {
    if (!type.constructor || !type.name) continue;
    callables.set(type.name, {
      ...type.constructor,
      name: type.name,
      kind: "constructor",
      signature: type.constructor.signature ?? `${type.name}(): ${type.name}`,
      returnType: type.name,
      documentation: type.constructor.documentation || type.documentation
    });
  }
  for (const entry of getIncludedSymbols(moduleIndex, document.uri.fsPath).aliases) {
    if (entry.kind !== "native-type") continue;
    callables.set(entry.qualifiedName, {
      ...entry.symbol,
      name: entry.name,
      kind: "constructor",
      signature: entry.symbol.signature ?? `${entry.name}(): ${entry.name}`,
      returnType: entry.name,
      documentation: entry.symbol.constructor?.documentation || entry.symbol.documentation
    });
  }
  for (const event of getAvailableEvents(moduleIndex, document.uri.fsPath).values()) {
    callables.set(event.eventName ?? event.name, event);
    callables.set(event.name, event);
  }
  for (const entry of getIncludedSymbols(moduleIndex, document.uri.fsPath).aliases) {
    const symbol = { ...entry.symbol, name: entry.name,
      signature: entry.symbol.signature ?? entry.name };
    callables.set(`${entry.alias}.${entry.name}`, symbol);
  }
  for (const [name, symbol] of symbols.functions) {
    callables.set(name, symbol);
  }
  return { moduleIndex, symbols, callables, classSymbols };
}

async function loadModuleIndex(document, context) {
  const rootPath = moduleRootPath(document);
  const uris = await vscode.workspace.findFiles(
    new vscode.RelativePattern(rootPath, "**/*.flet"),
    "**/{.git,bin,obj,node_modules}/**"
  );
  const openDocuments = new Map(vscode.workspace.textDocuments
    .filter((candidate) => candidate.uri.scheme === "file" && candidate.languageId === "froglet")
    .map((candidate) => [path.resolve(candidate.uri.fsPath), candidate.getText()]));
  const files = await Promise.all(uris.map(async (uri) => ({
    path: uri.fsPath,
    source: openDocuments.get(path.resolve(uri.fsPath)) ??
      Buffer.from(await vscode.workspace.fs.readFile(uri)).toString("utf8")
  })));
  if (!files.some((file) => path.resolve(file.path) === path.resolve(document.uri.fsPath))) {
    files.push({ path: document.uri.fsPath, source: document.getText() });
  }
  const interfaceIndex = await loadInterfaceIndex(document, rootPath, context);
  const projectManifest = await discoverProjectManifest(projectEntryDirectory(document), interfaceIndex);
  const moduleIndex = createModuleIndex(files, rootPath, interfaceIndex.allFunctions(), projectManifest,
    projectManifest?.featureManifests ?? [], interfaceIndex);
  return moduleIndex;
}

async function generatedBindingLocations(document, symbolName) {
  const rootPath = moduleRootPath(document);
  const uris = await vscode.workspace.findFiles(
    new vscode.RelativePattern(rootPath, "**/FrogletBindings.g.cs"),
    undefined,
    20
  );
  const locations = [];
  const pattern = new RegExp(`\\b${escapeRegExp(symbolName)}\\b`, "gu");
  for (const uri of uris) {
    const source = Buffer.from(await vscode.workspace.fs.readFile(uri)).toString("utf8");
    const match = pattern.exec(source);
    if (match) {
      locations.push(new vscode.Location(uri, rangeFor(source, match.index, match.index + symbolName.length)));
    }
  }
  return locations;
}

function escapeRegExp(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
}

async function discoverProjectManifest(entryDirectory, interfaceIndex) {
  const registered = new Set(interfaceIndex.modulesByName.keys());
  for (const symbol of interfaceIndex.allFunctions()) registered.add(symbol.module);
  let directory = path.resolve(entryDirectory);
  while (true) {
    const manifestPath = path.join(directory, language.modules.projectManifest.fileName);
    try {
      const source = await fs.readFile(manifestPath, "utf8");
      const projectFiles = await fs.readdir(directory, { recursive: true, withFileTypes: true });
      const files = [];
      for (const entry of projectFiles) {
        if (!entry.isFile() || !entry.name.toLowerCase().endsWith(".flet")) continue;
        const parentDirectory = entry.parentPath ?? entry.path ?? directory;
        const relative = path.relative(directory, parentDirectory);
        const sourcePath = path.join(directory, relative, entry.name);
        try {
          files.push({ path: sourcePath, source: await fs.readFile(sourcePath, "utf8") });
        } catch {
          // The manifest itself remains useful even when one source file disappears during a refresh.
        }
      }
      const manifest = parseProjectManifest(source, manifestPath, registered, { files, interfaceIndex });
      const configured = vscode.workspace.getConfiguration("froglet").get("featureManifests", []);
      manifest.featureManifests = (Array.isArray(configured) ? configured : [])
        .map(parseFeatureManifest).filter(Boolean);
      return manifest;
    } catch (error) {
      if (error?.code !== "ENOENT") {
        return {
          path: manifestPath,
          source: "",
          autoIncludes: [],
          diagnostics: [{
            path: manifestPath,
            source: " ",
            code: "FLET1503",
            start: 0,
            end: 1,
            message: "Project manifest cannot be read."
          }]
        };
      }
    }
    const parent = path.dirname(directory);
    if (parent === directory) break;
    directory = parent;
  }
  return {
    autoIncludes: language.modules.projectManifest.defaultAutoIncludes,
    featureAuthorizations: [],
    featureManifests: [],
    diagnostics: []
  };
}

async function publishProjectDiagnostics(document, collection, context) {
  const interfaces = await loadInterfaceIndex(document, path.dirname(document.uri.fsPath), context);
  const registered = new Set(interfaces.modulesByName.keys());
  for (const symbol of interfaces.allFunctions()) registered.add(symbol.module);
  const files = await startupSourceFiles(document);
  const manifest = parseProjectManifest(document.getText(), document.uri.fsPath, registered, {
    files,
    interfaceIndex: interfaces
  });
  collection.set(document.uri, manifest.diagnostics.map((entry) => {
    const item = new vscode.Diagnostic(
      rangeFor(document.getText(), entry.start, entry.end),
      entry.message,
      vscode.DiagnosticSeverity.Error
    );
    item.code = entry.code;
    item.source = "Froglet";
    return item;
  }));
}

async function loadInterfaceIndex(document, rootPath, context) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const interfaceRoot = workspaceFolder?.uri.fsPath ?? rootPath;
  const discovered = await vscode.workspace.findFiles(
    new vscode.RelativePattern(interfaceRoot, "**/*.fleti"),
    "**/{.git,bin,obj,node_modules}/**"
  );
  const generated = await vscode.workspace.findFiles(
    new vscode.RelativePattern(interfaceRoot, "**/obj/Froglet/interfaces/*.fleti"),
    "**/{.git,bin,node_modules}/**"
  );
  const configuredPaths = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("interfacePaths", []);
  const configuredUris = configuredPaths.map((configuredPath) => vscode.Uri.file(
    path.isAbsolute(configuredPath)
      ? configuredPath
      : path.resolve(workspaceFolder?.uri.fsPath ?? rootPath, configuredPath)
  ));
  const packagedUris = (language.interfaces?.modules ?? []).map((entry) =>
    vscode.Uri.file(path.join(context.extensionPath, "interfaces", entry.fileName))
  );
  const canonicalUris = workspaceFolder
    ? (language.interfaces?.modules ?? []).filter((entry) => entry.sourcePath).map((entry) =>
      vscode.Uri.file(path.resolve(workspaceFolder.uri.fsPath, entry.sourcePath))
    )
    : [];
  const openDocuments = new Map(vscode.workspace.textDocuments
    .filter((candidate) => candidate.uri.scheme === "file" && candidate.languageId === "froglet-interface")
    .map((candidate) => [path.resolve(candidate.uri.fsPath), candidate.getText()]));
  const candidates = [
    ...packagedUris.map((uri) => ({ uri, priority: 1 })),
    ...canonicalUris.map((uri) => ({ uri, priority: 2 })),
    ...discovered.map((uri) => ({ uri, priority: 3 })),
    ...generated.map((uri) => ({ uri, priority: 4 })),
    ...configuredUris.map((uri) => ({ uri, priority: 5 }))
  ];
  const unique = new Map(candidates.map((candidate) => [path.resolve(candidate.uri.fsPath), candidate]));
  const files = [];
  for (const candidate of unique.values()) {
    try {
      files.push({
        path: candidate.uri.fsPath,
        source: openDocuments.get(path.resolve(candidate.uri.fsPath)) ??
          Buffer.from(await vscode.workspace.fs.readFile(candidate.uri)).toString("utf8"),
        priority: candidate.priority
      });
    } catch {
      // Missing configured or packaged declarations fall back to generated descriptors.
    }
  }
  return createInterfaceIndex(files);
}

function moduleRootPath(document) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const fallbackRoot = workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath);
  const configuredEntry = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("entryFile", "")
    .trim();
  if (!configuredEntry) {
    return findConventionalEntryRoot(document.uri.fsPath, fallbackRoot, fsSync.existsSync);
  }
  const entryPath = path.isAbsolute(configuredEntry)
    ? configuredEntry
    : path.resolve(fallbackRoot, configuredEntry);
  return path.dirname(entryPath);
}

function projectEntryDirectory(document) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const configuredEntry = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("entryFile", "")
    .trim();
  if (!configuredEntry) return moduleRootPath(document);
  const entryPath = path.isAbsolute(configuredEntry)
    ? configuredEntry
    : path.resolve(workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath), configuredEntry);
  return path.dirname(entryPath);
}

async function publishModuleDiagnostics(document, collection, context, state) {
  const ticket = beginDiagnosticRefresh(state, moduleRootPath(document));
  const moduleIndex = await loadModuleIndex(document, context);
  const byPath = new Map();
  const collectionDiagnostics = [];
  const typeDiagnostics = [];
  for (const module of moduleIndex.modules) {
    const importedSymbols = getImportedSymbols(moduleIndex, module.path);
    const includedAliases = getIncludedSymbols(moduleIndex, module.path).aliases;
    const qualifiedSymbols = new Map(includedAliases.map((entry) => [
      `${entry.alias}.${entry.name}`,
      { ...entry.symbol, name: entry.name, module: entry.module, qualifiedName: `${entry.alias}.${entry.name}` }
    ]));
    const classSymbols = getClassSymbols(moduleIndex, module.path);
    collectionDiagnostics.push(...collectCollectionDiagnostics(module.source, module.path, {
      callables: new Map([...importedSymbols, ...qualifiedSymbols, ...instantiableClassSymbols(classSymbols)]),
      getMember: (type, name) => moduleIndex.interfaceIndex.getMember(type, name)
    }));
    typeDiagnostics.push(...collectTypeDiagnostics(
      module.source,
      module.path,
      new Map([...importedSymbols, ...qualifiedSymbols, ...instantiableClassSymbols(classSymbols)]),
      module.classes
    ));
  }
  for (const entry of [...moduleIndex.diagnostics, ...collectionDiagnostics, ...typeDiagnostics]) {
    const module = moduleIndex.modulesByPath.get(entry.path);
    const diagnosticSource = module?.source ?? entry.source;
    if (diagnosticSource === undefined) continue;
    const item = new vscode.Diagnostic(
      rangeFor(diagnosticSource, entry.start, entry.end),
      entry.message,
      entry.severity === "warning" ? vscode.DiagnosticSeverity.Warning : vscode.DiagnosticSeverity.Error
    );
    item.code = entry.code;
    item.source = "Froglet";
    if (!byPath.has(entry.path)) {
      byPath.set(entry.path, []);
    }
    byPath.get(entry.path).push(item);
  }
  const currentPaths = new Set([
    ...moduleIndex.modules.map((module) => module.path),
    ...byPath.keys()
  ]);
  const replacement = finishDiagnosticRefresh(state, ticket, currentPaths);
  if (!replacement) {
    return;
  }
  for (const filePath of replacement.stalePaths) {
    collection.delete(vscode.Uri.file(filePath));
  }
  for (const filePath of replacement.currentPaths) {
    collection.set(vscode.Uri.file(filePath), byPath.get(filePath) ?? []);
  }
}

function resolveNativeTarget(moduleIndex, document, offset) {
  const importedSymbols = getImportedSymbols(moduleIndex, document.uri.fsPath);
  const qualifiedSymbols = new Map(getIncludedSymbols(moduleIndex, document.uri.fsPath).aliases.map((entry) => [
    `${entry.alias}.${entry.name}`, { ...entry.symbol, module: entry.module, name: entry.name }
  ]));
  const classSymbols = getClassSymbols(moduleIndex, document.uri.fsPath);
  const symbols = scanSymbols(document.getText(), offset,
    new Map([...importedSymbols, ...qualifiedSymbols, ...instantiableClassSymbols(classSymbols)]));
  const eventSymbols = new Map([...getAvailableEvents(moduleIndex, document.uri.fsPath)]);
  return resolveInterfaceSymbol(
    document.getText(),
    offset,
    moduleIndex.interfaceIndex,
    symbols,
    new Map([...importedSymbols, ...qualifiedSymbols, ...eventSymbols])
  );
}

function locationFor(moduleIndex, entry) {
  const module = moduleIndex.modulesByPath.get(entry.path);
  const source = module?.source ?? entry.source ?? moduleIndex.interfaceIndex.filesByPath.get(entry.path)?.source;
  return source === undefined
    ? undefined
    : new vscode.Location(vscode.Uri.file(entry.path), rangeFor(source, entry.start, entry.end));
}

function rangeFor(source, start, end) {
  return new vscode.Range(positionFor(source, start), positionFor(source, end));
}

function positionFor(source, offset) {
  const before = source.slice(0, offset);
  const lines = before.split(/\r\n|\r|\n/u);
  return new vscode.Position(lines.length - 1, lines.at(-1).length);
}

function memberCompletion(member, realTimeContext) {
  const kind = member.kind === "property"
    ? vscode.CompletionItemKind.Property
    : vscode.CompletionItemKind.Method;
  const item = completion(
    member.name,
    kind,
    `${member.signature} · ${member.isWritable ? "writable · " : ""}${status(member)}`,
    completionDocumentation(member.documentation, member)
  );
  if (member.kind === "method") {
    item.insertText = methodSnippet(member);
  }
  markUnsafeInRealTime(item, member, realTimeContext);
  return item;
}

function typedMember(interfaceIndex, receiverType, name) {
  const generic = genericTypeMembers(receiverType).find((member) => member.name === name);
  if (generic) return generic;
  const physical = interfaceIndex.getMember(runtimeType(receiverType), name);
  if (!isListType(receiverType)) return physical;
  const canonical = language.typeMembers.find(
    (member) => member.type === "List" && member.name === name
  );
  return canonical || physical ? instantiateListMember(canonical ?? physical, receiverType) : undefined;
}

function methodSnippet(member) {
  const parameters = member.signature.match(/\((.*)\)/u)?.[1] ?? "";
  if (!parameters) {
    return new vscode.SnippetString(`${member.name}()`);
  }
  const placeholders = parameters.split(",").map((parameter, index) => {
    const name = parameter.trim().split(":")[0].replace("?", "");
    return `\${${index + 1}:${name}}`;
  });
  return new vscode.SnippetString(`${member.name}(${placeholders.join(", ")})`);
}

function status(symbol) {
  return [
    symbol.realTimeSafe === null
      ? "real-time safety validated transitively"
      : symbol.realTimeSafe ? "real-time safe" : "not real-time safe (FLET5004)",
    symbol.mayAllocate ? "allocates" : "no allocation"
  ].join(" · ");
}

function completionDocumentation(documentation, symbol) {
  const parameterDocumentation = (symbol.parameters ?? [])
    .filter((parameter) => parameter.description)
    .map((parameter, index) =>
      `- \`${parameterLabel(parameter, symbol, index)}\` — ${parameter.description}`
    );
  return [
    documentation ?? "Registered native Froglet function.",
    symbol.kind === "property" ? `**Writable:** ${symbol.isWritable ? "yes" : "no"}.` : undefined,
    parameterDocumentation.length ? `**Parameters**\n\n${parameterDocumentation.join("\n")}` : undefined,
    `${status(symbol)}.`
  ].filter(Boolean).join("\n\n");
}

function addAutoImportEdit(item, candidate, moduleIndex, document) {
  if (!candidate) {
    return;
  }
  const edit = createAutoImportEdit(moduleIndex, document.uri.fsPath, candidate.qualifiedName);
  if (edit) {
    item.additionalTextEdits = [vscode.TextEdit.insert(document.positionAt(edit.offset), edit.text)];
  }
}

function hoverMarkdown(hover) {
  const markdown = new vscode.MarkdownString();
  markdown.appendCodeblock(hover.signature, "froglet");
  if (hover.documentation) {
    markdown.appendMarkdown(`\n${hover.documentation}\n`);
  }
  const parameters = (hover.parameters ?? [])
    .map((parameter, index) => ({ parameter, index }))
    .filter(({ parameter }) => parameter.description);
  if (parameters.length) {
    markdown.appendMarkdown("\n**Parameters**\n\n");
    for (const { parameter, index } of parameters) {
      markdown.appendMarkdown(`- \`${parameterLabel(parameter, hover, index)}\` — ${parameter.description}\n`);
    }
  }
  if (hover.realTimeSafe !== undefined) {
    markdown.appendMarkdown(`\n${status(hover)}.`);
  }
  return markdown;
}

function markUnsafeInRealTime(item, symbol, realTimeContext) {
  if (realTimeContext && symbol.realTimeSafe === false) {
    item.tags = [vscode.CompletionItemTag.Deprecated];
    item.sortText = `z_${item.label}`;
  }
}

function completion(label, kind, detail, documentation) {
  const item = new vscode.CompletionItem(label, kind);
  item.detail = detail;
  if (documentation) {
    item.documentation = new vscode.MarkdownString(documentation);
  }
  return item;
}

async function deactivate() {
  await lspClient.stop();
}

module.exports = {
  activate,
  deactivate,
  serverOwns
};
