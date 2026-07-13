"use strict";

const path = require("node:path");
const vscode = require("vscode");
const language = require("./generated-language");
const {
  createModuleIndex,
  findReferences,
  getClassContext,
  getClassMembers,
  getClassSymbols,
  getImportCompletions,
  getImportedSymbols,
  renameSymbol,
  resolveSymbolAt
} = require("./froglet-modules");
const {
  getCompletionContext,
  inferReceiverType,
  inferUnambiguousAnnotation,
  scanSymbols
} = require("./froglet-symbols");

function activate(context) {
  const moduleDiagnostics = vscode.languages.createDiagnosticCollection("froglet-modules");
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
        const importMatch = /^\s*import\s+([\p{L}\p{Nd}_.{},*\s]*)$/u.exec(linePrefix);
        if (importMatch) {
          const moduleIndex = await loadModuleIndex(document);
          return getImportCompletions(moduleIndex, importMatch[1]).map((candidate) => {
            const kind = ["module", "group", "wildcard"].includes(candidate.kind)
              ? vscode.CompletionItemKind.Module
              : vscode.CompletionItemKind.Function;
            const item = completion(
              candidate.label,
              kind,
              candidate.signature ?? candidate.qualifiedName,
              candidate.kind === "source"
                ? "Exported Froglet source function."
                : candidate.kind === "native" ? "Registered native Froglet function." : undefined
            );
            item.insertText = candidate.kind === "group"
              ? new vscode.SnippetString("{${1:symbol}}")
              : candidate.insertText;
            return item;
          });
        }
        if (/:\s*[\p{L}_][\p{L}\p{Nd}_]*$/u.test(beforeCaret) || /:\s*$/u.test(beforeCaret)) {
          const moduleIndex = await loadModuleIndex(document);
          const classTypes = [...getClassSymbols(moduleIndex, document.uri.fsPath).values()].map((classSymbol) => ({
            name: classSymbol.name,
            kind: "class",
            documentation: classSymbol.documentation
          }));
          return [...language.types, ...classTypes].map((type) => completion(
            type.name,
            vscode.CompletionItemKind.Class,
            `${type.kind} type`,
            type.documentation
          ));
        }
        if (/\bon\s+[A-Za-z_.]*$/u.test(beforeCaret)) {
          return language.eventSymbols.map((symbol) => completion(
            symbol.name,
            vscode.CompletionItemKind.Event,
            symbol.signature,
            symbol.documentation
          ));
        }

        const suggestions = new Map();
        const declarationName = /\b(?:var|const|fun)\s+[\p{L}_][\p{L}\p{Nd}_]*$/u.test(beforeCaret);
        const moduleIndex = await loadModuleIndex(document);
        const importedSymbols = getImportedSymbols(moduleIndex, document.uri.fsPath);
        const classSymbols = getClassSymbols(moduleIndex, document.uri.fsPath);
        const callableSymbols = new Map([...importedSymbols, ...classSymbols]);
        const symbols = scanSymbols(source, offset, callableSymbols);
        const classContext = getClassContext(moduleIndex, document.uri.fsPath, offset);
        if (classContext?.insideMethod) {
          symbols.visibleValues.set("this", {
            name: "this",
            typeName: classContext.classDefinition.name,
            declaredType: true
          });
        }
        if (/\.\s*[\p{L}_][\p{L}\p{Nd}_]*$/u.test(beforeCaret) || /\.\s*$/u.test(beforeCaret)) {
          const receiverType = inferReceiverType(source, offset, symbols);
          return [
            ...language.typeMembers.filter((member) => member.type === receiverType),
            ...getClassMembers(moduleIndex, document.uri.fsPath, receiverType)
          ]
            .map((member) => memberCompletion(member, symbols.realTimeContext));
        }
        if (!declarationName) {
          const afterClosingBrace = beforeCaret.trimEnd().endsWith("}");
          for (const [group, keywords] of Object.entries(language.keywords)) {
            for (const keyword of keywords) {
              if (keyword === "else" && !afterClosingBrace) {
                continue;
              }
              if (keyword === "this" && !classContext?.insideMethod) {
                continue;
              }
              suggestions.set(keyword, completion(keyword, vscode.CompletionItemKind.Keyword, group));
            }
          }

          for (const symbol of language.nativeSymbols) {
            const item = completion(
              symbol.name,
              vscode.CompletionItemKind.Function,
              `${symbol.signature} · ${status(symbol)}`,
              completionDocumentation(symbol.documentation, symbol)
            );
            markUnsafeInRealTime(item, symbol, symbols.realTimeContext);
            suggestions.set(symbol.name, item);
          }

          for (const [name, functionSymbol] of symbols.functions) {
            suggestions.set(name, completion(name, vscode.CompletionItemKind.Function, functionSymbol.signature));
          }
          for (const [name, importedSymbol] of importedSymbols) {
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
          for (const [name, classSymbol] of classSymbols) {
            const item = completion(
              name,
              vscode.CompletionItemKind.Class,
              `${classSymbol.signature} · ${status(classSymbol)}`,
              completionDocumentation(classSymbol.documentation, classSymbol)
            );
            item.insertText = new vscode.SnippetString(`${name}()`);
            markUnsafeInRealTime(item, classSymbol, symbols.realTimeContext);
            suggestions.set(name, item);
          }
          for (const [name, value] of symbols.visibleValues) {
            const typeDetail = value.declaredType ? value.typeName : `${value.typeName} (inferred)`;
            suggestions.set(name, completion(name, vscode.CompletionItemKind.Variable, typeDetail));
          }
          for (const snippet of language.snippets) {
            const item = completion(snippet.label, vscode.CompletionItemKind.Snippet, snippet.detail);
            item.insertText = new vscode.SnippetString(snippet.insertText);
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
      provideCodeActions(document, range) {
        const source = document.getText();
        const inference = inferUnambiguousAnnotation(source, document.offsetAt(range.start));
        if (!inference) {
          return [];
        }
        const action = new vscode.CodeAction(
          `Add type annotation '${inference.typeName}'`,
          vscode.CodeActionKind.QuickFix
        );
        const edit = new vscode.WorkspaceEdit();
        edit.insert(document.uri, document.positionAt(inference.insertOffset), `: ${inference.typeName}`);
        action.edit = edit;
        return [action];
      }
    },
    { providedCodeActionKinds: [vscode.CodeActionKind.QuickFix] }
  );
  const definitionProvider = vscode.languages.registerDefinitionProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideDefinition(document, position) {
        const moduleIndex = await loadModuleIndex(document);
        const target = resolveSymbolAt(moduleIndex, document.uri.fsPath, document.offsetAt(position));
        return target ? locationFor(moduleIndex, target) : undefined;
      }
    }
  );
  const referenceProvider = vscode.languages.registerReferenceProvider(
    { language: "froglet", scheme: "file" },
    {
      async provideReferences(document, position, referenceContext) {
        const moduleIndex = await loadModuleIndex(document);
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
        const moduleIndex = await loadModuleIndex(document);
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
        const moduleIndex = await loadModuleIndex(document);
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
  const refreshDiagnostics = (document) => {
    if (document?.languageId !== "froglet" || document.uri.scheme !== "file") {
      return;
    }
    publishModuleDiagnostics(document, moduleDiagnostics).catch((error) => {
      console.error("Unable to refresh Froglet module diagnostics.", error);
    });
  };
  const fileWatcher = vscode.workspace.createFileSystemWatcher("**/*.flet");
  context.subscriptions.push(
    provider,
    codeActions,
    definitionProvider,
    referenceProvider,
    renameProvider,
    moduleDiagnostics,
    fileWatcher,
    vscode.workspace.onDidOpenTextDocument(refreshDiagnostics),
    vscode.workspace.onDidChangeTextDocument((event) => refreshDiagnostics(event.document)),
    vscode.workspace.onDidSaveTextDocument(refreshDiagnostics),
    vscode.workspace.onDidChangeConfiguration((event) => {
      if (event.affectsConfiguration("froglet.entryFile")) {
        refreshDiagnostics(vscode.window.activeTextEditor?.document);
      }
    }),
    fileWatcher.onDidCreate(() => refreshDiagnostics(vscode.window.activeTextEditor?.document)),
    fileWatcher.onDidChange(() => refreshDiagnostics(vscode.window.activeTextEditor?.document)),
    fileWatcher.onDidDelete(() => refreshDiagnostics(vscode.window.activeTextEditor?.document))
  );
  for (const document of vscode.workspace.textDocuments) {
    refreshDiagnostics(document);
  }
}

async function loadModuleIndex(document) {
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
  return createModuleIndex(files, rootPath);
}

function moduleRootPath(document) {
  const workspaceFolder = vscode.workspace.getWorkspaceFolder(document.uri);
  const fallbackRoot = workspaceFolder?.uri.fsPath ?? path.dirname(document.uri.fsPath);
  const configuredEntry = vscode.workspace
    .getConfiguration("froglet", document.uri)
    .get("entryFile", "")
    .trim();
  if (!configuredEntry) {
    return fallbackRoot;
  }
  const entryPath = path.isAbsolute(configuredEntry)
    ? configuredEntry
    : path.resolve(fallbackRoot, configuredEntry);
  return path.dirname(entryPath);
}

async function publishModuleDiagnostics(document, collection) {
  const moduleIndex = await loadModuleIndex(document);
  collection.clear();
  const byPath = new Map();
  for (const entry of moduleIndex.diagnostics) {
    const module = moduleIndex.modulesByPath.get(entry.path);
    if (!module) {
      continue;
    }
    const item = new vscode.Diagnostic(
      rangeFor(module.source, entry.start, entry.end),
      entry.message,
      vscode.DiagnosticSeverity.Error
    );
    item.code = entry.code;
    item.source = "Froglet";
    if (!byPath.has(entry.path)) {
      byPath.set(entry.path, []);
    }
    byPath.get(entry.path).push(item);
  }
  for (const [filePath, diagnostics] of byPath) {
    collection.set(vscode.Uri.file(filePath), diagnostics);
  }
}

function locationFor(moduleIndex, entry) {
  const module = moduleIndex.modulesByPath.get(entry.path);
  return new vscode.Location(vscode.Uri.file(entry.path), rangeFor(module.source, entry.start, entry.end));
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
    `${member.signature} · ${status(member)}`,
    completionDocumentation(member.documentation, member)
  );
  if (member.kind === "method") {
    item.insertText = methodSnippet(member);
  }
  markUnsafeInRealTime(item, member, realTimeContext);
  return item;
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
  return `${documentation}\n\n${status(symbol)}.`;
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

function deactivate() {
}

module.exports = {
  activate,
  deactivate
};
