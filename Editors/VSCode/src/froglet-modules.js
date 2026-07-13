"use strict";

const path = require("node:path");
const language = require("./generated-language");
const { tokenize } = require("./froglet-symbols");

const IDENTIFIER = /^[\p{L}_][\p{L}\p{Nd}_]*$/u;
const KEYWORDS = new Set([...Object.values(language.keywords).flat(), "class", "this"]);

function createModuleIndex(files, rootPath) {
  const normalizedRoot = normalizePath(rootPath);
  const modules = files.map((file) => parseModule(file.source, file.path, normalizedRoot));
  const modulesByPath = new Map(modules.map((module) => [module.path, module]));
  const modulesByName = new Map(modules.map((module) => [module.moduleName, module]));
  const nativeByPath = new Map();
  for (const qualifiedName of language.nativeImportPaths ?? []) {
    const symbolName = qualifiedName.slice(qualifiedName.lastIndexOf(".") + 1);
    const symbol = language.nativeSymbols.find((candidate) =>
      candidate.name === symbolName && `${candidate.module}.${candidate.name}` === qualifiedName
    );
    nativeByPath.set(qualifiedName, symbol ?? {
      name: symbolName,
      module: qualifiedName.slice(0, qualifiedName.lastIndexOf(".")),
      signature: `${symbolName}(...)`,
      returnType: "Any"
    });
  }
  const index = { rootPath: normalizedRoot, modules, modulesByPath, modulesByName, nativeByPath };
  index.diagnostics = collectModuleDiagnostics(index);
  return index;
}

function parseModule(source, filePath, rootPath) {
  const normalizedPath = normalizePath(filePath);
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const functions = [];
  const imports = [];
  const classes = [];
  const syntaxIssues = [];
  const executableTokens = [];

  collectNestedModuleDeclarations(tokens, syntaxIssues);

  for (let index = 0; index < tokens.length;) {
    const token = tokens[index];
    if (token.text === ";") {
      index++;
      continue;
    }
    if (token.text === "import") {
      const parsed = parseImport(tokens, index);
      imports.push(parsed.value);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "export") {
      if (tokens[index + 1]?.text !== "fun") {
        syntaxIssues.push(issue("FLET1305", token, "Only functions can be exported."));
        index = skipTopLevelStatement(tokens, index + 1);
        continue;
      }
      const parsed = parseFunction(tokens, index + 1, true, token.start);
      if (parsed.value) {
        functions.push(parsed.value);
      }
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "fun") {
      const parsed = parseFunction(tokens, index, false, token.start);
      if (parsed.value) {
        functions.push(parsed.value);
      }
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "class") {
      const parsed = parseClass(tokens, index);
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
      executableTokens.push(token);
      index = parsed.nextIndex;
      continue;
    }

    executableTokens.push(token);
    index = skipTopLevelStatement(tokens, index);
  }

  const relativePath = path.relative(rootPath, normalizedPath).split(path.sep).join("/");
  const extension = language.modules?.sourceExtension ?? ".flet";
  const moduleName = relativePath.endsWith(extension)
    ? relativePath.slice(0, -extension.length).replaceAll("/", ".")
    : relativePath.replaceAll("/", ".");
  return {
    path: normalizedPath,
    moduleName,
    source,
    tokens,
    functions,
    imports,
    classes,
    syntaxIssues,
    executableTokens
  };
}

function parseImport(tokens, startIndex) {
  const keyword = tokens[startIndex];
  const pathSegments = [];
  const dots = [];
  let cursor = startIndex + 1;
  if (tokens[cursor]?.kind === "identifier") {
    pathSegments.push(tokens[cursor++]);
  }
  let grouped = false;
  let wildcard = false;
  let starToken;
  let openBraceToken;
  let closeBraceToken;
  const importedNames = [];
  while (tokens[cursor]?.text === ".") {
    dots.push(tokens[cursor++]);
    if (tokens[cursor]?.text === "*") {
      wildcard = true;
      starToken = tokens[cursor++];
      break;
    }
    if (tokens[cursor]?.text === "{") {
      grouped = true;
      openBraceToken = tokens[cursor++];
      while (cursor < tokens.length && tokens[cursor].text !== "}") {
        if (tokens[cursor].kind === "identifier") {
          importedNames.push(tokens[cursor++]);
          if (tokens[cursor]?.text === ",") {
            cursor++;
          }
          continue;
        }
        break;
      }
      if (tokens[cursor]?.text === "}") {
        closeBraceToken = tokens[cursor++];
      }
      break;
    }
    if (tokens[cursor]?.kind !== "identifier") {
      break;
    }
    pathSegments.push(tokens[cursor++]);
  }
  if (tokens[cursor]?.text === ";") {
    cursor++;
  }
  const singleNameToken = !grouped && !wildcard ? pathSegments.at(-1) : undefined;
  const moduleSegments = grouped || wildcard ? pathSegments : pathSegments.slice(0, -1);
  const selections = grouped ? importedNames : singleNameToken ? [singleNameToken] : [];
  const moduleName = moduleSegments.map((segment) => segment.text).join(".");
  const qualifiedName = pathSegments.map((segment) => segment.text).join(".");
  const endToken = closeBraceToken ?? starToken ?? pathSegments.at(-1) ?? keyword;
  return {
    value: {
      qualifiedName,
      moduleName,
      importedName: singleNameToken?.text ?? "",
      selections,
      segments: pathSegments,
      dots,
      isGrouped: grouped,
      isWildcard: wildcard,
      starToken,
      openBraceToken,
      closeBraceToken,
      start: keyword.start,
      end: endToken.end,
      valid: moduleSegments.length >= 1 && (wildcard || grouped || selections.length === 1)
    },
    nextIndex: Math.max(cursor, startIndex + 1)
  };
}

function parseFunction(tokens, funIndex, exported, declarationStart) {
  const nameToken = tokens[funIndex + 1];
  const openIndex = funIndex + 2;
  if (nameToken?.kind !== "identifier" || tokens[openIndex]?.text !== "(") {
    return { value: undefined, nextIndex: skipTopLevelStatement(tokens, funIndex + 1) };
  }

  const parameters = [];
  let cursor = openIndex + 1;
  while (cursor < tokens.length && tokens[cursor].text !== ")") {
    if (tokens[cursor].kind !== "identifier") {
      cursor++;
      continue;
    }
    const parameter = { name: tokens[cursor].text, typeName: "Any" };
    if (tokens[cursor + 1]?.text === ":" && tokens[cursor + 2]?.kind === "identifier") {
      parameter.typeName = tokens[cursor + 2].text;
      cursor += 2;
    }
    parameters.push(parameter);
    cursor++;
    while (cursor < tokens.length && ![",", ")"].includes(tokens[cursor].text)) {
      cursor++;
    }
    if (tokens[cursor]?.text === ",") {
      cursor++;
    }
  }
  if (tokens[cursor]?.text === ")") {
    cursor++;
  }
  let returnType = "Any";
  if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
    returnType = tokens[cursor + 1].text;
    cursor += 2;
  }
  const openBraceIndex = findNextToken(tokens, cursor, "{");
  const closeBraceIndex = openBraceIndex >= 0 ? matchingCloseBrace(tokens, openBraceIndex) : -1;
  const formattedParameters = parameters
    .map((parameter) => `${parameter.name}: ${parameter.typeName}`)
    .join(", ");
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      declarationStart,
      exported,
      parameters,
      returnType,
      signature: `${nameToken.text}(${formattedParameters}): ${returnType}`,
      bodyStart: openBraceIndex >= 0 ? tokens[openBraceIndex].end : nameToken.end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : nameToken.end
    },
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : Math.max(cursor, funIndex + 1)
  };
}

function parseClass(tokens, classIndex) {
  const issues = [];
  const keyword = tokens[classIndex];
  const nameToken = tokens[classIndex + 1];
  const openBraceIndex = classIndex + 2;
  if (nameToken?.kind !== "identifier" || tokens[openBraceIndex]?.text !== "{") {
    return {
      value: undefined,
      issues: [issue("FLET1401", keyword, "Invalid class declaration.")],
      nextIndex: skipTopLevelStatement(tokens, classIndex + 1)
    };
  }
  const closeBraceIndex = matchingCloseBrace(tokens, openBraceIndex);
  const endIndex = closeBraceIndex >= 0 ? closeBraceIndex : tokens.length;
  const fields = [];
  const methods = [];
  let cursor = openBraceIndex + 1;
  while (cursor < endIndex) {
    const token = tokens[cursor];
    if (token.text === ";") {
      cursor++;
      continue;
    }
    if (token.text === "var" || token.text === "const") {
      const parsed = parseClassField(tokens, cursor, endIndex);
      if (parsed.value) {
        fields.push(parsed.value);
      }
      issues.push(...parsed.issues);
      cursor = parsed.nextIndex;
      continue;
    }
    if (token.text === "fun") {
      const parsed = parseFunction(tokens, cursor, false, token.start);
      if (parsed.value) {
        methods.push({ ...parsed.value, declaringClass: nameToken.text });
      }
      cursor = Math.min(parsed.nextIndex, endIndex);
      continue;
    }
    issues.push(issue("FLET1106", token, "A class body can contain only fields and methods."));
    cursor = skipClassMember(tokens, cursor, endIndex);
  }
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      start: keyword.start,
      end: closeBraceIndex >= 0 ? tokens[closeBraceIndex].end : nameToken.end,
      bodyStart: tokens[openBraceIndex].end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : nameToken.end,
      fields,
      methods
    },
    issues,
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : tokens.length
  };
}

function parseClassField(tokens, startIndex, classEndIndex) {
  const issues = [];
  const keyword = tokens[startIndex];
  const nameToken = tokens[startIndex + 1];
  if (nameToken?.kind !== "identifier") {
    return {
      value: undefined,
      issues: [issue("FLET1401", keyword, "Invalid class field declaration.")],
      nextIndex: skipClassMember(tokens, startIndex + 1, classEndIndex)
    };
  }
  let cursor = startIndex + 2;
  let typeName = "Any";
  if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
    typeName = tokens[cursor + 1].text;
    cursor += 2;
  }
  const equalsToken = tokens[cursor];
  if (equalsToken?.text === "=") {
    cursor++;
  }
  const initializerStart = cursor;
  while (cursor < classEndIndex && tokens[cursor].text !== ";") {
    if (cursor > initializerStart && ["var", "const", "fun"].includes(tokens[cursor].text)) {
      break;
    }
    cursor++;
  }
  const initializerTokens = tokens.slice(initializerStart, cursor);
  if (initializerTokens.length !== 1 || !isLiteralToken(initializerTokens[0])) {
    const token = initializerTokens[0] ?? equalsToken ?? nameToken;
    issues.push(issue("FLET1405", token, "Class field defaults must be literals."));
  }
  if (tokens[cursor]?.text === ";") {
    cursor++;
  }
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      typeName,
      readOnly: keyword.text === "const",
      signature: `${nameToken.text}: ${typeName}`,
      initializerStart: initializerTokens[0]?.start,
      initializerEnd: initializerTokens.at(-1)?.end
    },
    issues,
    nextIndex: Math.max(cursor, startIndex + 2)
  };
}

function skipClassMember(tokens, start, end) {
  for (let index = start; index < end; index++) {
    if (tokens[index].text === ";") {
      return index + 1;
    }
    if (tokens[index].text === "{") {
      const close = matchingCloseBrace(tokens, index);
      return close >= 0 ? close + 1 : end;
    }
  }
  return end;
}

function isLiteralToken(token) {
  return token?.kind === "string" || token?.kind === "number" ||
    ["true", "false", "null"].includes(token?.text);
}

function collectNestedModuleDeclarations(tokens, issues) {
  let braceDepth = 0;
  for (const token of tokens) {
    if (token.text === "{") {
      braceDepth++;
    } else if (token.text === "}") {
      braceDepth = Math.max(0, braceDepth - 1);
    } else if (braceDepth > 0 && (token.text === "import" || token.text === "export")) {
      issues.push(issue("FLET1309", token, "Import and export declarations must be at module scope."));
    } else if (braceDepth > 0 && token.text === "class") {
      issues.push(issue("FLET1401", token, "Classes are only allowed at module scope."));
    }
  }
}

function collectClassDiagnostics(module, diagnostics) {
  const classNames = new Set();
  for (const classDefinition of module.classes) {
    if (classNames.has(classDefinition.name)) {
      diagnostics.push(diagnostic(module.path, "FLET1402", classDefinition.nameStart, classDefinition.nameEnd,
        `Class '${classDefinition.name}' is already declared.`));
    }
    classNames.add(classDefinition.name);
    const memberNames = new Set();
    for (const member of [...classDefinition.fields, ...classDefinition.methods]) {
      if (memberNames.has(member.name)) {
        diagnostics.push(diagnostic(module.path, "FLET1402", member.nameStart, member.nameEnd,
          `Class member '${member.name}' is already declared.`));
      }
      memberNames.add(member.name);
    }
    for (const method of classDefinition.methods) {
      const methodTokens = module.tokens.filter((token) =>
        token.start >= method.bodyStart && token.end <= method.bodyEnd
      );
      for (let index = 0; index + 2 < methodTokens.length; index++) {
        if (methodTokens[index].text !== "this" || methodTokens[index + 1].text !== "." ||
            methodTokens[index + 2].kind !== "identifier") {
          continue;
        }
        const nameToken = methodTokens[index + 2];
        const field = classDefinition.fields.find((candidate) => candidate.name === nameToken.text);
        const classMethod = classDefinition.methods.find((candidate) => candidate.name === nameToken.text);
        const call = methodTokens[index + 3]?.text === "(";
        if (call ? !classMethod : !field) {
          diagnostics.push(diagnostic(module.path, "FLET1403", nameToken.start, nameToken.end,
            `Class '${classDefinition.name}' has no ${call ? "method" : "field"} '${nameToken.text}'.`));
        } else if (!call && field.readOnly && methodTokens[index + 3]?.text === "=") {
          diagnostics.push(diagnostic(module.path, "FLET1404", nameToken.start, nameToken.end,
            `Cannot assign to constant field '${nameToken.text}'.`));
        }
      }
    }
  }

  for (let index = 0; index + 1 < module.tokens.length; index++) {
    const token = module.tokens[index];
    const classDefinition = module.classes.find((candidate) => candidate.name === token.text);
    if (!classDefinition || module.tokens[index + 1]?.text !== "(") {
      continue;
    }
    const close = matchingCloseParenthesis(module.tokens, index + 1);
    if (close > index + 2) {
      diagnostics.push(diagnostic(module.path, "FLET1406", token.start, module.tokens[close].end,
        `Class '${classDefinition.name}' currently expects no constructor arguments.`));
    }
  }
}

function collectModuleDiagnostics(index) {
  const diagnostics = [];
  const importedModulePaths = new Set();

  for (const module of index.modules) {
    diagnostics.push(...module.syntaxIssues.map((entry) => ({ ...entry, path: module.path })));
    const exportedNames = new Set();
    for (const fn of module.functions.filter((candidate) => candidate.exported)) {
      if (exportedNames.has(fn.name)) {
        diagnostics.push(diagnostic(module.path, "FLET1304", fn.nameStart, fn.nameEnd,
          `Exported name '${fn.name}' is declared more than once.`));
      }
      exportedNames.add(fn.name);
    }

    const localNames = new Set(module.functions.map((fn) => fn.name));
    for (const classDefinition of module.classes) {
      localNames.add(classDefinition.name);
    }
    const importedNames = new Set();
    for (const importDeclaration of module.imports) {
      if (importDeclaration.isGrouped && importDeclaration.selections.length === 0) {
        diagnostics.push(diagnostic(module.path, "FLET1105", importDeclaration.start, importDeclaration.end,
          "A grouped import must contain at least one symbol."));
      }
      if (!importDeclaration.valid) {
        diagnostics.push(diagnostic(module.path, "FLET1301", importDeclaration.start, importDeclaration.end,
          "Invalid import path."));
        continue;
      }
      const resolution = expandImport(index, importDeclaration);
      if (resolution.kind === "source") {
        importedModulePaths.add(resolution.module.path);
      } else if (resolution.kind === "missingModule") {
        diagnostics.push(diagnostic(module.path, "FLET1302", importDeclaration.start, importDeclaration.end,
          `Source module '${resolution.moduleName}' could not be found.`));
      }
      for (const missingName of resolution.missing ?? []) {
        diagnostics.push(diagnostic(module.path, "FLET1306", importDeclaration.start, importDeclaration.end,
          `Module '${importDeclaration.moduleName}' does not export '${missingName}'.`));
      }
      for (const imported of resolution.symbols ?? []) {
        if (importedNames.has(imported.name) || localNames.has(imported.name)) {
          diagnostics.push(diagnostic(module.path, "FLET1308", importDeclaration.start, importDeclaration.end,
            `Imported name '${imported.name}' conflicts with another module-scope name.`));
        }
        importedNames.add(imported.name);
      }
    }
    collectClassDiagnostics(module, diagnostics);
  }

  for (const modulePath of importedModulePaths) {
    const module = index.modulesByPath.get(modulePath);
    if (module?.executableTokens.length) {
      const token = module.executableTokens[0];
      diagnostics.push(diagnostic(module.path, "FLET1307", token.start, token.end,
        "Imported modules may contain only imports and function declarations."));
    }
  }
  diagnostics.push(...findCycleDiagnostics(index));
  return diagnostics;
}

function findCycleDiagnostics(index) {
  const diagnostics = [];
  const visited = new Set();
  const active = new Set();

  function visit(module) {
    if (active.has(module.path) || visited.has(module.path)) {
      return;
    }
    active.add(module.path);
    for (const importDeclaration of module.imports) {
      const resolution = expandImport(index, importDeclaration);
      if (resolution.kind !== "source") {
        continue;
      }
      if (active.has(resolution.module.path)) {
        diagnostics.push(diagnostic(module.path, "FLET1303", importDeclaration.start, importDeclaration.end,
          `Import '${importDeclaration.qualifiedName}' creates a source module cycle.`));
      } else {
        visit(resolution.module);
      }
    }
    active.delete(module.path);
    visited.add(module.path);
  }

  for (const module of index.modules) {
    visit(module);
  }
  return diagnostics;
}

function expandImport(index, importDeclaration) {
  if (!importDeclaration.isGrouped && !importDeclaration.isWildcard) {
    const native = index.nativeByPath.get(importDeclaration.qualifiedName);
    if (native) {
      return { kind: "native", symbols: [{ name: importDeclaration.importedName, symbol: native,
        token: importDeclaration.selections[0] }], missing: [] };
    }
  }
  const nativeFunctions = [...index.nativeByPath.entries()]
    .filter(([qualifiedName]) => qualifiedName.startsWith(`${importDeclaration.moduleName}.`) &&
      !qualifiedName.slice(importDeclaration.moduleName.length + 1).includes("."));
  if ((importDeclaration.isGrouped || importDeclaration.isWildcard) && nativeFunctions.length) {
    const requested = importDeclaration.isWildcard
      ? nativeFunctions.map(([qualifiedName]) => qualifiedName.slice(qualifiedName.lastIndexOf(".") + 1))
      : importDeclaration.selections.map((selection) => selection.text);
    const symbols = [];
    const missing = [];
    for (const name of requested) {
      const match = nativeFunctions.find(([qualifiedName]) => qualifiedName === `${importDeclaration.moduleName}.${name}`);
      if (match) {
        symbols.push({ name, symbol: match[1], token: importDeclaration.selections.find((token) => token.text === name) });
      } else {
        missing.push(name);
      }
    }
    return { kind: "native", symbols, missing };
  }
  const module = index.modulesByName.get(importDeclaration.moduleName);
  if (!module) {
    return { kind: "missingModule", moduleName: importDeclaration.moduleName, symbols: [], missing: [] };
  }
  const requested = importDeclaration.isWildcard
    ? module.functions.filter((fn) => fn.exported).map((fn) => fn.name)
    : importDeclaration.selections.map((selection) => selection.text);
  const symbols = [];
  const missing = [];
  for (const name of requested) {
    const symbol = module.functions.find((fn) => fn.exported && fn.name === name);
    if (symbol) {
      symbols.push({ name, symbol, token: importDeclaration.selections.find((token) => token.text === name) });
    } else {
      missing.push(name);
    }
  }
  return { kind: "source", module, symbols, missing };
}

function resolveImport(index, importDeclaration) {
  const expanded = expandImport(index, importDeclaration);
  if ((expanded.symbols?.length ?? 0) === 1) {
    return { ...expanded, symbol: expanded.symbols[0].symbol };
  }
  return expanded;
}

function getImportCompletions(index, prefix) {
  const grouped = /^(.*)\.\{([^}]*)$/u.exec(prefix);
  if (grouped) {
    const moduleName = grouped[1];
    const selections = grouped[2].split(",").map((part) => part.trim());
    const partial = selections.pop() ?? "";
    const excluded = new Set(selections.filter(Boolean));
    return importableSymbols(index, moduleName)
      .filter((candidate) => !excluded.has(candidate.name) && candidate.name.startsWith(partial))
      .map((candidate) => ({
        label: candidate.name,
        insertText: candidate.name,
        kind: candidate.kind,
        qualifiedName: `${moduleName}.${candidate.name}`,
        signature: candidate.signature
      }));
  }
  const candidates = [];
  for (const [qualifiedName, symbol] of index.nativeByPath) {
    candidates.push({ qualifiedName, kind: "native", signature: symbol.signature });
  }
  for (const module of index.modules) {
    for (const fn of module.functions.filter((candidate) => candidate.exported)) {
      candidates.push({
        qualifiedName: `${module.moduleName}.${fn.name}`,
        kind: "source",
        signature: fn.signature
      });
    }
  }

  const prefixParts = prefix.split(".");
  const partial = prefixParts.pop() ?? "";
  const parentParts = prefixParts;
  const completions = new Map();
  for (const candidate of candidates) {
    const parts = candidate.qualifiedName.split(".");
    if (parentParts.some((part, index) => parts[index] !== part)) {
      continue;
    }
    const next = parts[parentParts.length];
    if (!next?.startsWith(partial)) {
      continue;
    }
    const terminal = parts.length === parentParts.length + 1;
    const existing = completions.get(next);
    const completionKind = terminal ? candidate.kind : "module";
    if (!existing || completionPriority(completionKind) > completionPriority(existing.kind)) {
      completions.set(next, {
        label: next,
        insertText: next,
        kind: completionKind,
        qualifiedName: candidate.qualifiedName,
        signature: terminal ? candidate.signature : undefined
      });
    }
  }
  if (prefix.endsWith(".")) {
    const moduleName = prefix.slice(0, -1);
    if (importableSymbols(index, moduleName).length) {
      completions.set("*", { label: "*", insertText: "*", kind: "wildcard", qualifiedName: `${moduleName}.*` });
      completions.set("{…}", { label: "{…}", insertText: "{", kind: "group",
        qualifiedName: `${moduleName}.{…}` });
    }
  }
  return [...completions.values()];
}

function importableSymbols(index, moduleName) {
  const native = [...index.nativeByPath.entries()]
    .filter(([qualifiedName]) => qualifiedName.startsWith(`${moduleName}.`) &&
      !qualifiedName.slice(moduleName.length + 1).includes("."))
    .map(([qualifiedName, symbol]) => ({
      name: qualifiedName.slice(qualifiedName.lastIndexOf(".") + 1),
      kind: "native",
      signature: symbol.signature
    }));
  if (native.length) {
    return native;
  }
  return (index.modulesByName.get(moduleName)?.functions ?? [])
    .filter((fn) => fn.exported)
    .map((fn) => ({ name: fn.name, kind: "source", signature: fn.signature }));
}

function completionPriority(kind) {
  return kind === "native" ? 3 : kind === "source" ? 2 : 1;
}

function getImportedSymbols(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const symbols = new Map();
  for (const importDeclaration of module?.imports ?? []) {
    const resolution = expandImport(index, importDeclaration);
    for (const imported of resolution.symbols ?? []) {
      if (resolution.kind === "source") {
        symbols.set(imported.name, {
          ...imported.symbol,
          module: resolution.module.moduleName,
          sourcePath: resolution.module.path
        });
      } else if (resolution.kind === "native") {
        symbols.set(imported.name, imported.symbol);
      }
    }
  }
  return symbols;
}

function resolveSymbolAt(index, modulePath, offset) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  if (!module) {
    return undefined;
  }
  const token = module.tokens.find((candidate) =>
    candidate.kind === "identifier" && candidate.start <= offset && offset <= candidate.end
  );
  if (!token) {
    return undefined;
  }
  const classDefinition = module.classes.find((candidate) => candidate.nameStart === token.start) ??
    module.classes.find((candidate) => candidate.name === token.text && isClassReference(module.tokens, token));
  if (classDefinition) {
    return classTarget(module, classDefinition);
  }
  for (const candidateClass of module.classes) {
    const member = [...candidateClass.fields, ...candidateClass.methods]
      .find((candidate) => candidate.nameStart === token.start);
    if (member) {
      return memberTarget(module, candidateClass, member);
    }
  }
  const tokenIndex = module.tokens.indexOf(token);
  if (module.tokens[tokenIndex - 1]?.text === ".") {
    const receiverClass = inferReceiverClass(module, tokenIndex - 2);
    const member = receiverClass && [...receiverClass.fields, ...receiverClass.methods]
      .find((candidate) => candidate.name === token.text);
    if (receiverClass && member) {
      return memberTarget(module, receiverClass, member);
    }
  }
  const local = module.functions.find((fn) =>
    fn.nameStart === token.start || fn.name === token.text && isDirectCall(module.tokens, token)
  );
  if (local) {
    return target(module, local);
  }
  for (const importDeclaration of module.imports) {
    const resolution = expandImport(index, importDeclaration);
    const imported = resolution.symbols?.find((entry) =>
      entry.token?.start === token.start || entry.name === token.text && isDirectCall(module.tokens, token)
    );
    if (resolution.kind === "source" && imported) {
      return target(resolution.module, imported.symbol);
    }
  }
  return undefined;
}

function findReferences(index, symbolTarget, includeDeclaration = true) {
  const definitionModule = index.modulesByPath.get(normalizePath(symbolTarget.path));
  if (symbolTarget.kind === "class") {
    return findClassReferences(definitionModule, symbolTarget, includeDeclaration);
  }
  if (symbolTarget.kind === "field" || symbolTarget.kind === "method") {
    return findMemberReferences(definitionModule, symbolTarget, includeDeclaration);
  }
  const definition = definitionModule?.functions.find((fn) => fn.name === symbolTarget.name);
  if (!definitionModule || !definition) {
    return [];
  }
  const references = [];
  if (includeDeclaration) {
    references.push(reference(definitionModule.path, definition.nameStart, definition.nameEnd));
  }
  addCallReferences(references, definitionModule, definition.name);
  if (!definition.exported) {
    return deduplicateReferences(references);
  }
  for (const module of index.modules) {
    if (module.path === definitionModule.path) {
      continue;
    }
    const matchingImports = module.imports.filter((entry) => importResolvesSymbol(index, entry,
      definitionModule.path, definition.name));
    for (const importDeclaration of matchingImports) {
      const resolution = expandImport(index, importDeclaration);
      const imported = resolution.symbols.find((entry) => entry.name === definition.name);
      if (imported.token) {
        references.push(reference(module.path, imported.token.start, imported.token.end));
      }
      if (!module.functions.some((fn) => fn.name === definition.name)) {
        addCallReferences(references, module, definition.name);
      }
    }
  }
  return deduplicateReferences(references);
}

function renameSymbol(index, symbolTarget, newName) {
  if (!IDENTIFIER.test(newName) || KEYWORDS.has(newName)) {
    throw new Error(`'${newName}' is not a valid Froglet function name.`);
  }
  const definitionModule = index.modulesByPath.get(normalizePath(symbolTarget.path));
  if (symbolTarget.kind === "class") {
    const classDefinition = definitionModule?.classes.find((candidate) => candidate.name === symbolTarget.name);
    if (!classDefinition) {
      throw new Error("The Froglet class definition could not be resolved.");
    }
    if (definitionModule.classes.some((candidate) => candidate !== classDefinition && candidate.name === newName)) {
      throw new Error(`Class '${newName}' is already declared in this module.`);
    }
    return findReferences(index, symbolTarget, true).map((entry) => ({ ...entry, newText: newName }));
  }
  if (symbolTarget.kind === "field" || symbolTarget.kind === "method") {
    const classDefinition = definitionModule?.classes.find((candidate) => candidate.name === symbolTarget.className);
    const members = classDefinition ? [...classDefinition.fields, ...classDefinition.methods] : [];
    if (!classDefinition || members.some((member) => member.name !== symbolTarget.name && member.name === newName)) {
      throw new Error(`Class member '${newName}' is already declared or the class could not be resolved.`);
    }
    return findReferences(index, symbolTarget, true).map((entry) => ({ ...entry, newText: newName }));
  }
  const definition = definitionModule?.functions.find((fn) => fn.name === symbolTarget.name);
  if (!definitionModule || !definition) {
    throw new Error("The Froglet function definition could not be resolved.");
  }
  if (definitionModule.functions.some((fn) => fn !== definition && fn.name === newName)) {
    throw new Error(`Function '${newName}' is already declared in this module.`);
  }
  if (definition.exported) {
    for (const module of index.modules) {
      const importsTarget = module.imports.some((entry) =>
        importResolvesSymbol(index, entry, definitionModule.path, definition.name));
      if (importsTarget && (module.functions.some((fn) => fn.name === newName) ||
          [...getImportedSymbols(index, module.path).keys()].some((name) =>
            name === newName && name !== definition.name))) {
        throw new Error(`Renaming to '${newName}' would conflict in '${module.moduleName}'.`);
      }
    }
  }
  return findReferences(index, symbolTarget, true).map((entry) => ({ ...entry, newText: newName }));
}

function findClassReferences(module, symbolTarget, includeDeclaration) {
  const classDefinition = module?.classes.find((candidate) => candidate.name === symbolTarget.name);
  if (!module || !classDefinition) {
    return [];
  }
  const references = [];
  if (includeDeclaration) {
    references.push(reference(module.path, classDefinition.nameStart, classDefinition.nameEnd));
  }
  for (const token of module.tokens) {
    if (token.text === classDefinition.name && token.start !== classDefinition.nameStart &&
        isClassReference(module.tokens, token)) {
      references.push(reference(module.path, token.start, token.end));
    }
  }
  return deduplicateReferences(references);
}

function findMemberReferences(module, symbolTarget, includeDeclaration) {
  const classDefinition = module?.classes.find((candidate) => candidate.name === symbolTarget.className);
  const member = classDefinition && [...classDefinition.fields, ...classDefinition.methods]
    .find((candidate) => candidate.name === symbolTarget.name);
  if (!module || !classDefinition || !member) {
    return [];
  }
  const references = [];
  if (includeDeclaration) {
    references.push(reference(module.path, member.nameStart, member.nameEnd));
  }
  for (let index = 2; index < module.tokens.length; index++) {
    const token = module.tokens[index];
    if (token.text !== member.name || module.tokens[index - 1].text !== ".") {
      continue;
    }
    if (inferReceiverClass(module, index - 2)?.name === classDefinition.name) {
      references.push(reference(module.path, token.start, token.end));
    }
  }
  return deduplicateReferences(references);
}

function importResolvesSymbol(index, importDeclaration, modulePath, symbolName) {
  const resolution = expandImport(index, importDeclaration);
  return resolution.kind === "source" && resolution.module.path === modulePath &&
    resolution.symbols.some((entry) => entry.name === symbolName);
}

function addCallReferences(references, module, name) {
  for (const token of module.tokens) {
    if (token.text === name && isDirectCall(module.tokens, token)) {
      references.push(reference(module.path, token.start, token.end));
    }
  }
}

function isDirectCall(tokens, token) {
  const index = tokens.indexOf(token);
  return tokens[index + 1]?.text === "(" && tokens[index - 1]?.text !== ".";
}

function target(module, fn) {
  return { kind: "function", path: module.path, name: fn.name, exported: fn.exported,
    start: fn.nameStart, end: fn.nameEnd };
}

function classTarget(module, classDefinition) {
  return { kind: "class", path: module.path, name: classDefinition.name,
    start: classDefinition.nameStart, end: classDefinition.nameEnd };
}

function memberTarget(module, classDefinition, member) {
  return { kind: classDefinition.fields.includes(member) ? "field" : "method", path: module.path,
    className: classDefinition.name, name: member.name, start: member.nameStart, end: member.nameEnd };
}

function getClassSymbols(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  return new Map((module?.classes ?? []).map((classDefinition) => [classDefinition.name, {
    name: classDefinition.name,
    kind: "class",
    signature: `${classDefinition.name}(): ${classDefinition.name}`,
    returnType: classDefinition.name,
    realTimeSafe: false,
    mayAllocate: true,
    documentation: `Constructs a new ${classDefinition.name} instance with identity equality.`
  }]));
}

function getClassMembers(index, modulePath, className) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const classDefinition = module?.classes.find((candidate) => candidate.name === className);
  if (!classDefinition) {
    return [];
  }
  return [
    ...classDefinition.fields.map((field) => ({
      type: className,
      name: field.name,
      kind: "property",
      signature: field.signature,
      returnType: field.typeName,
      readOnly: field.readOnly,
      realTimeSafe: true,
      mayAllocate: false,
      documentation: `${field.readOnly ? "Read-only" : "Mutable"} ${className} field. Object equality uses identity, not field values.`
    })),
    ...classDefinition.methods.map((method) => ({
      type: className,
      name: method.name,
      kind: "method",
      signature: method.signature,
      returnType: method.returnType,
      realTimeSafe: null,
      mayAllocate: false,
      documentation: `${className} instance method. Real-time safety is validated transitively by the compiler.`
    }))
  ];
}

function getClassContext(index, modulePath, offset) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const classDefinition = module?.classes.find((candidate) =>
    candidate.bodyStart <= offset && offset <= candidate.bodyEnd
  );
  if (!classDefinition) {
    return undefined;
  }
  const method = classDefinition.methods.find((candidate) =>
    candidate.bodyStart <= offset && offset <= candidate.bodyEnd
  );
  return { classDefinition, method, insideMethod: Boolean(method) };
}

function inferReceiverClass(module, receiverIndex) {
  const token = module.tokens[receiverIndex];
  if (!token) {
    return undefined;
  }
  if (token.text === "this") {
    return module.classes.find((candidate) => candidate.bodyStart <= token.start && token.end <= candidate.bodyEnd);
  }
  if (token.text === ")") {
    const openIndex = matchingOpenParenthesis(module.tokens, receiverIndex);
    const className = openIndex > 0 ? module.tokens[openIndex - 1]?.text : undefined;
    return module.classes.find((candidate) => candidate.name === className);
  }
  if (token.kind !== "identifier") {
    return undefined;
  }
  for (let index = receiverIndex - 1; index >= 0; index--) {
    if (module.tokens[index].text !== token.text) {
      continue;
    }
    const previous = module.tokens[index - 1]?.text;
    if (["var", "const"].includes(previous)) {
      if (module.tokens[index + 1]?.text === ":") {
        const typeName = module.tokens[index + 2]?.text;
        return module.classes.find((candidate) => candidate.name === typeName);
      }
      if (module.tokens[index + 1]?.text === "=" && module.tokens[index + 3]?.text === "(") {
        const typeName = module.tokens[index + 2]?.text;
        return module.classes.find((candidate) => candidate.name === typeName);
      }
    }
    if (module.tokens[index + 1]?.text === ":") {
      const typeName = module.tokens[index + 2]?.text;
      return module.classes.find((candidate) => candidate.name === typeName);
    }
  }
  return undefined;
}

function isClassReference(tokens, token) {
  const index = tokens.indexOf(token);
  return tokens[index - 1]?.text === ":" || tokens[index + 1]?.text === "(";
}

function reference(filePath, start, end) {
  return { path: filePath, start, end };
}

function deduplicateReferences(references) {
  const unique = new Map(references.map((entry) => [`${entry.path}:${entry.start}:${entry.end}`, entry]));
  return [...unique.values()];
}

function issue(code, token, message) {
  return { code, start: token.start, end: token.end, message };
}

function diagnostic(filePath, code, start, end, message) {
  return { path: filePath, code, start, end, message };
}

function findNextToken(tokens, start, text) {
  for (let index = start; index < tokens.length; index++) {
    if (tokens[index].text === text) {
      return index;
    }
    if (tokens[index].text === ";") {
      return -1;
    }
  }
  return -1;
}

function matchingCloseBrace(tokens, openIndex) {
  let depth = 0;
  for (let index = openIndex; index < tokens.length; index++) {
    if (tokens[index].text === "{") {
      depth++;
    } else if (tokens[index].text === "}" && --depth === 0) {
      return index;
    }
  }
  return -1;
}

function matchingCloseParenthesis(tokens, openIndex) {
  let depth = 0;
  for (let index = openIndex; index < tokens.length; index++) {
    if (tokens[index].text === "(") {
      depth++;
    } else if (tokens[index].text === ")" && --depth === 0) {
      return index;
    }
  }
  return -1;
}

function matchingOpenParenthesis(tokens, closeIndex) {
  let depth = 0;
  for (let index = closeIndex; index >= 0; index--) {
    if (tokens[index].text === ")") {
      depth++;
    } else if (tokens[index].text === "(" && --depth === 0) {
      return index;
    }
  }
  return -1;
}

function skipTopLevelStatement(tokens, start) {
  for (let index = start; index < tokens.length; index++) {
    if (tokens[index].text === ";") {
      return index + 1;
    }
    if (tokens[index].text === "{") {
      const close = matchingCloseBrace(tokens, index);
      return close >= 0 ? close + 1 : tokens.length;
    }
  }
  return tokens.length;
}

function normalizePath(filePath) {
  return path.resolve(filePath);
}

module.exports = {
  createModuleIndex,
  findReferences,
  getClassContext,
  getClassMembers,
  getClassSymbols,
  getImportCompletions,
  getImportedSymbols,
  parseModule,
  renameSymbol,
  resolveImport,
  resolveSymbolAt
};
