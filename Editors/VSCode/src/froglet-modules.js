"use strict";

const path = require("node:path");
const language = require("./generated-language");
const { tokenize } = require("./froglet-symbols");

const IDENTIFIER = /^[\p{L}_][\p{L}\p{Nd}_]*$/u;
const KEYWORDS = new Set([...Object.values(language.keywords).flat(), "class", "this"]);

function createModuleIndex(files, rootPath, nativeSymbols = language.nativeSymbols, projectManifest = undefined) {
  const normalizedRoot = normalizePath(rootPath);
  const modules = files.map((file) => parseModule(file.source, file.path, normalizedRoot));
  const modulesByPath = new Map(modules.map((module) => [module.path, module]));
  const modulesByName = new Map(modules.map((module) => [module.moduleName, module]));
  const nativeByPath = new Map();
  for (const symbol of nativeSymbols ?? []) {
    const qualifiedName = `${symbol.module}.${symbol.name}`;
    nativeByPath.set(qualifiedName, symbol);
  }
  const autoIncludes = new Set(projectManifest?.autoIncludes ??
    language.modules.projectManifest.defaultAutoIncludes);
  const index = { rootPath: normalizedRoot, modules, modulesByPath, modulesByName, nativeByPath, autoIncludes,
    projectManifest };
  for (const module of modules) {
    resolveTypeHierarchies(module);
  }
  index.diagnostics = [...collectModuleDiagnostics(index), ...(projectManifest?.diagnostics ?? [])];
  return index;
}

function parseModule(source, filePath, rootPath) {
  const normalizedPath = normalizePath(filePath);
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const functions = [];
  const imports = [];
  const classes = [];
  const globals = [];
  const syntaxIssues = [];
  const executableTokens = [];
  const exclusions = [];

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
    if (token.text === "exclude") {
      const parsed = parseModulePathDeclaration(tokens, index);
      exclusions.push(parsed.value);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "export") {
      if (tokens[index + 1]?.text === "fun") {
        const parsed = parseFunction(tokens, index + 1, true, token.start);
        if (parsed.value) {
          functions.push(parsed.value);
        }
        index = parsed.nextIndex;
        continue;
      }
      if (tokens[index + 1]?.text === "class" ||
          tokens[index + 1]?.text === "abstract" && tokens[index + 2]?.text === "class") {
        const classIndex = tokens[index + 1].text === "abstract" ? index + 2 : index + 1;
        const parsed = parseClass(tokens, classIndex, true, tokens[index + 1].text === "abstract");
        if (parsed.value) {
          classes.push(parsed.value);
        }
        syntaxIssues.push(...parsed.issues);
        index = parsed.nextIndex;
        continue;
      }
      if (isVariableDeclarationStart(tokens, index + 1)) {
        const parsed = parseGlobalDeclaration(tokens, index + 1, true);
        if (parsed.value) {
          globals.push(parsed.value);
        }
        syntaxIssues.push(...parsed.issues);
        index = parsed.nextIndex;
        continue;
      }
      syntaxIssues.push(issue(
        "FLET1305",
        token,
        "Only functions, entry classes, and typed entry globals can be exported."
      ));
      index = skipTopLevelStatement(tokens, index + 1);
      continue;
    }
    if (token.text === "fun" || token.text === "override" || token.text === "abstract") {
      const declaration = parseMethodModifiers(tokens, index);
      if (declaration && declaration.funIndex >= 0) {
        const parsed = parseFunction(tokens, declaration.funIndex, false, token.start,
          declaration.isAbstract, declaration.isOverride, declaration.overrideToken);
        if (parsed.value) {
          functions.push(parsed.value);
        }
        index = parsed.nextIndex;
        continue;
      }
    }
    if (token.text === "abstract" && tokens[index + 1]?.text === "class") {
      const parsed = parseClass(tokens, index + 1, false, true);
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
      executableTokens.push(token);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "class") {
      const parsed = parseClass(tokens, index, false, false);
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
      executableTokens.push(token);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "interface") {
      const parsed = parseInterface(tokens, index);
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
      executableTokens.push(token);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "init") {
      index = skipTopLevelStatement(tokens, index + 1);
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
    globals,
    syntaxIssues,
    executableTokens,
    exclusions
  };
}

function parseModulePathDeclaration(tokens, startIndex) {
  const keyword = tokens[startIndex];
  const segments = [];
  let cursor = startIndex + 1;
  while (tokens[cursor]?.kind === "identifier") {
    segments.push(tokens[cursor++]);
    if (tokens[cursor]?.text !== ".") break;
    cursor++;
  }
  if (tokens[cursor]?.text === ";") cursor++;
  return {
    value: {
      moduleName: segments.map((segment) => segment.text).join("."),
      segments,
      start: keyword.start,
      end: segments.at(-1)?.end ?? keyword.end
    },
    nextIndex: Math.max(cursor, startIndex + 1)
  };
}

function parseProjectManifest(source, filePath, registeredModules) {
  const autoIncludes = [];
  const diagnostics = [];
  const seen = new Set();
  let offset = 0;
  for (const rawLine of source.split(/(?<=\n)/u)) {
    const line = rawLine.replace(/\r?\n$/u, "");
    const code = line.split("#", 1)[0].trim();
    if (code) {
      const match = /^include\s+([\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)*)\s*;?$/u.exec(code);
      if (!match) {
        diagnostics.push(manifestDiagnostic(filePath, source, "FLET1501", offset, line.length,
          "Invalid project manifest declaration or module name."));
      } else if (seen.has(match[1])) {
        diagnostics.push(manifestDiagnostic(filePath, source, "FLET1502", offset, line.length,
          `Duplicate project auto-include '${match[1]}'.`));
      } else {
        seen.add(match[1]);
        autoIncludes.push(match[1]);
        if (!registeredModules.has(match[1])) {
          diagnostics.push(manifestDiagnostic(filePath, source, "FLET1504", offset, line.length,
            `Auto-included native module '${match[1]}' is not registered.`));
        }
      }
    }
    offset += rawLine.length;
  }
  return { path: normalizePath(filePath), source, autoIncludes, diagnostics };
}

function manifestDiagnostic(filePath, source, code, start, length, message) {
  return { path: normalizePath(filePath), source, code, start, end: start + Math.max(1, length), message };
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

function parseMethodModifiers(tokens, startIndex) {
  let cursor = startIndex;
  let isAbstract = false;
  let isOverride = false;
  let overrideToken;
  while (["abstract", "override"].includes(tokens[cursor]?.text)) {
    if (tokens[cursor].text === "abstract") {
      isAbstract = true;
    } else {
      isOverride = true;
      overrideToken ??= tokens[cursor];
    }
    cursor++;
  }
  return tokens[cursor]?.text === "fun"
    ? { funIndex: cursor, isAbstract, isOverride, overrideToken }
    : undefined;
}

function parseFunction(tokens, funIndex, exported, declarationStart, isAbstract = false, isOverride = false,
  overrideToken = undefined) {
  const nameToken = tokens[funIndex + 1];
  const openIndex = funIndex + 2;
  if (nameToken?.kind !== "identifier" || tokens[openIndex]?.text !== "(") {
    return { value: undefined, nextIndex: skipTopLevelStatement(tokens, funIndex + 1) };
  }

  const parameterList = parseParameterList(tokens, openIndex);
  const parameters = parameterList.parameters;
  let cursor = parameterList.nextIndex;
  let returnType = "Any";
  if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
    const typeReference = parseTypeName(tokens, cursor + 1);
    returnType = typeReference.name;
    cursor = typeReference.nextIndex;
  }
  const openBraceIndex = tokens[cursor]?.text === "{" ? cursor : -1;
  const closeBraceIndex = openBraceIndex >= 0 ? matchingCloseBrace(tokens, openBraceIndex) : -1;
  const formattedParameters = parameters
    .map((parameter) => `${parameter.isReference ? "ref " : ""}${parameter.name}: ${parameter.typeName}`)
    .join(", ");
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      declarationStart,
      exported,
      isAbstract,
      explicitlyAbstract: isAbstract,
      isOverride,
      overrideToken,
      hasBody: openBraceIndex >= 0,
      parameters,
      returnType,
      signature: `${nameToken.text}(${formattedParameters}): ${returnType}`,
      bodyStart: openBraceIndex >= 0 ? tokens[openBraceIndex].end : nameToken.end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : nameToken.end
    },
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : Math.max(cursor, funIndex + 1)
  };
}

function parseClass(tokens, classIndex, exported, isAbstract = false) {
  const issues = [];
  const keyword = tokens[classIndex];
  const nameToken = tokens[classIndex + 1];
  let cursor = classIndex + 2;
  let baseType;
  let baseTypeToken;
  const interfaceTypes = [];
  const interfaceTypeTokens = [];
  if (tokens[cursor]?.text === "extends") {
    baseTypeToken = tokens[cursor + 1];
    if (baseTypeToken?.kind === "identifier") {
      baseType = baseTypeToken.text;
      cursor += 2;
    }
  }
  if (tokens[cursor]?.text === ":") {
    cursor++;
    while (tokens[cursor]?.kind === "identifier") {
      interfaceTypes.push(tokens[cursor].text);
      interfaceTypeTokens.push(tokens[cursor]);
      cursor++;
      if (tokens[cursor]?.text !== ",") break;
      cursor++;
    }
  }
  const openBraceIndex = cursor;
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
  const constructors = [];
  cursor = openBraceIndex + 1;
  while (cursor < endIndex) {
    const token = tokens[cursor];
    if (token.text === ";") {
      cursor++;
      continue;
    }
    if (["var", "const", "private", "readonly"].includes(token.text) ||
        isTypeFirstFieldStart(tokens, cursor)) {
      const parsed = parseClassField(tokens, cursor, endIndex);
      if (parsed.value) {
        fields.push({ ...parsed.value, declaringClass: nameToken.text });
      }
      issues.push(...parsed.issues);
      cursor = parsed.nextIndex;
      continue;
    }
    const methodDeclaration = parseMethodModifiers(tokens, cursor);
    if (methodDeclaration) {
      const parsed = parseFunction(tokens, methodDeclaration.funIndex, false, token.start,
        methodDeclaration.isAbstract, methodDeclaration.isOverride, methodDeclaration.overrideToken);
      if (parsed.value) {
        methods.push({ ...parsed.value, declaringClass: nameToken.text });
      }
      cursor = Math.min(parsed.nextIndex, endIndex);
      continue;
    }
    if (token.text === "init") {
      const parsed = parseConstructor(tokens, cursor, nameToken.text);
      if (parsed.value) {
        constructors.push(parsed.value);
      }
      issues.push(...parsed.issues);
      cursor = Math.min(parsed.nextIndex, endIndex);
      continue;
    }
    issues.push(issue("FLET1106", token, "A class body can contain only fields and methods."));
    cursor = skipClassMember(tokens, cursor, endIndex);
  }
  return {
    value: {
      name: nameToken.text,
      kind: "class",
      isInterface: false,
      isAbstract,
      baseType,
      baseTypeToken,
      interfaceTypes,
      interfaceTypeTokens,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      start: keyword.start,
      end: closeBraceIndex >= 0 ? tokens[closeBraceIndex].end : nameToken.end,
      bodyStart: tokens[openBraceIndex].end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : nameToken.end,
      fields,
      methods,
      constructor: constructors[0],
      constructors,
      exported,
      generatedName: exported ? `${nameToken.text}${language.classes.generatedClassSuffix}` : undefined,
      generatedMethodsRealTimeCertified: language.classes.generatedMethodsRealTimeCertified
    },
    issues,
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : tokens.length
  };
}

function parseInterface(tokens, interfaceIndex) {
  const issues = [];
  const keyword = tokens[interfaceIndex];
  const nameToken = tokens[interfaceIndex + 1];
  let cursor = interfaceIndex + 2;
  const interfaceTypes = [];
  const interfaceTypeTokens = [];
  if (tokens[cursor]?.text === ":") {
    cursor++;
    while (tokens[cursor]?.kind === "identifier") {
      interfaceTypes.push(tokens[cursor].text);
      interfaceTypeTokens.push(tokens[cursor]);
      cursor++;
      if (tokens[cursor]?.text !== ",") break;
      cursor++;
    }
  }
  const openBraceIndex = cursor;
  if (nameToken?.kind !== "identifier" || tokens[openBraceIndex]?.text !== "{") {
    return {
      value: undefined,
      issues: [issue("FLET1401", keyword, "Invalid interface declaration.")],
      nextIndex: skipTopLevelStatement(tokens, interfaceIndex + 1)
    };
  }
  const closeBraceIndex = matchingCloseBrace(tokens, openBraceIndex);
  const endIndex = closeBraceIndex >= 0 ? closeBraceIndex : tokens.length;
  const methods = [];
  const constructors = [];
  cursor = openBraceIndex + 1;
  while (cursor < endIndex) {
    const token = tokens[cursor];
    if (token.text === ";") {
      cursor++;
      continue;
    }
    const methodDeclaration = parseMethodModifiers(tokens, cursor);
    if (methodDeclaration) {
      const parsed = parseFunction(tokens, methodDeclaration.funIndex, false, token.start,
        true, methodDeclaration.isOverride, methodDeclaration.overrideToken);
      if (parsed.value) {
        methods.push({ ...parsed.value, declaringClass: nameToken.text, isAbstract: true,
          explicitlyAbstract: methodDeclaration.isAbstract });
      }
      cursor = Math.min(parsed.nextIndex, endIndex);
      continue;
    }
    if (token.text === "init") {
      const parsed = parseConstructor(tokens, cursor, nameToken.text);
      if (parsed.value) constructors.push(parsed.value);
      issues.push(issue("FLET1419", token, `Interface '${nameToken.text}' cannot declare a constructor.`));
      cursor = Math.min(parsed.nextIndex, endIndex);
      continue;
    }
    if (["var", "const", "private", "readonly"].includes(token.text) ||
        isTypeFirstFieldStart(tokens, cursor)) {
      issues.push(issue("FLET1414", token, `Interface '${nameToken.text}' cannot declare fields.`));
    } else {
      issues.push(issue("FLET1106", token, "An interface body can contain only methods."));
    }
    cursor = skipClassMember(tokens, cursor, endIndex);
  }
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      kind: "interface",
      isInterface: true,
      isAbstract: true,
      baseType: undefined,
      interfaceTypes,
      interfaceTypeTokens,
      start: keyword.start,
      end: closeBraceIndex >= 0 ? tokens[closeBraceIndex].end : nameToken.end,
      bodyStart: tokens[openBraceIndex].end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : nameToken.end,
      fields: [],
      methods,
      constructors,
      constructor: undefined,
      exported: false,
      generatedMethodsRealTimeCertified: false
    },
    issues,
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : tokens.length
  };
}

function parseGlobalDeclaration(tokens, startIndex, exported) {
  const issues = [];
  const modifier = ["var", "const"].includes(tokens[startIndex]?.text) ? tokens[startIndex] : undefined;
  let cursor = startIndex + (modifier ? 1 : 0);
  const first = tokens[cursor];
  if (first?.kind !== "identifier") {
    return {
      value: undefined,
      issues: [issue("FLET1305", tokens[startIndex], "Exported globals must have an explicit type.")],
      nextIndex: skipTopLevelStatement(tokens, startIndex + 1)
    };
  }

  let nameToken = first;
  let typeName = "Any";
  if (tokens[cursor + 1]?.kind === "identifier" && tokens[cursor + 2]?.text === "=") {
    typeName = first.text;
    nameToken = tokens[cursor + 1];
    cursor += 2;
  } else {
    cursor++;
    if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
      typeName = tokens[cursor + 1].text;
      cursor += 2;
    }
  }
  if (typeName === "Any") {
    issues.push(issue("FLET1305", nameToken, "Exported globals must have an explicit type."));
  }
  const nextIndex = skipTopLevelStatement(tokens, cursor);
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      typeName,
      readOnly: modifier?.text === "const",
      exported,
      generatedName: exported
        ? `${language.classes.generatedGlobalGetterPrefix}${pascalIdentifier(nameToken.text)}`
        : undefined
    },
    issues,
    nextIndex
  };
}

function isVariableDeclarationStart(tokens, index) {
  return ["var", "const"].includes(tokens[index]?.text) || isTypeFirstFieldStart(tokens, index);
}

function pascalIdentifier(name) {
  return name.length ? name[0].toUpperCase() + name.slice(1) : name;
}

function parseConstructor(tokens, initIndex, className) {
  const initToken = tokens[initIndex];
  const openIndex = initIndex + 1;
  if (tokens[openIndex]?.text !== "(") {
    return {
      value: undefined,
      issues: [issue("FLET1407", initToken, "Invalid constructor declaration.")],
      nextIndex: skipClassMember(tokens, initIndex + 1, tokens.length)
    };
  }
  const parameterList = parseParameterList(tokens, openIndex);
  const openBraceIndex = findNextToken(tokens, parameterList.nextIndex, "{");
  const closeBraceIndex = openBraceIndex >= 0 ? matchingCloseBrace(tokens, openBraceIndex) : -1;
  const formattedParameters = parameterList.parameters
    .map((parameter) => `${parameter.isReference ? "ref " : ""}${parameter.name}: ${parameter.typeName}`)
    .join(", ");
  return {
    value: {
      name: className,
      keywordStart: initToken.start,
      keywordEnd: initToken.end,
      parameters: parameterList.parameters,
      signature: `${className}(${formattedParameters}): ${className}`,
      bodyStart: openBraceIndex >= 0 ? tokens[openBraceIndex].end : initToken.end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : initToken.end
    },
    issues: [],
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : Math.max(parameterList.nextIndex, initIndex + 1)
  };
}

function parseParameterList(tokens, openIndex) {
  const parameters = [];
  let cursor = openIndex + 1;
  while (cursor < tokens.length && tokens[cursor].text !== ")") {
    const isReference = tokens[cursor]?.text === "ref";
    if (isReference) cursor++;
    if (tokens[cursor].kind !== "identifier") {
      cursor++;
      continue;
    }
    const parameter = { name: tokens[cursor].text, typeName: "Any", isReference };
    if (tokens[cursor + 1]?.text === ":" && tokens[cursor + 2]?.kind === "identifier") {
      const typeReference = parseTypeName(tokens, cursor + 2);
      parameter.typeName = typeReference.name;
      cursor = typeReference.nextIndex - 1;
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
  return { parameters, nextIndex: tokens[cursor]?.text === ")" ? cursor + 1 : cursor };
}

function parseTypeName(tokens, startIndex) {
  const first = tokens[startIndex];
  if (first?.kind !== "identifier") return { name: "Any", nextIndex: startIndex };
  let cursor = startIndex + 1;
  let name = first.text;
  if (tokens[cursor]?.text !== "<") return { name, nextIndex: cursor };
  let depth = 0;
  while (cursor < tokens.length) {
    const token = tokens[cursor++];
    name += token.text;
    if (token.text === "<") depth++;
    if (token.text === ">" && --depth === 0) break;
  }
  return { name, nextIndex: cursor };
}

function parseClassField(tokens, startIndex, classEndIndex) {
  const issues = [];
  const firstToken = tokens[startIndex];
  let cursor = startIndex;
  let privateToken;
  let readonlyToken;
  while (["private", "readonly"].includes(tokens[cursor]?.text)) {
    if (tokens[cursor].text === "private") privateToken ??= tokens[cursor];
    if (tokens[cursor].text === "readonly") readonlyToken ??= tokens[cursor];
    cursor++;
  }
  const modifier = ["var", "const"].includes(tokens[cursor]?.text) ? tokens[cursor++] : undefined;
  const firstIdentifier = tokens[cursor];
  const typeFirst = firstIdentifier?.kind === "identifier" &&
    tokens[cursor + 1]?.kind === "identifier" && tokens[cursor + 2]?.text === "=";
  const nameToken = typeFirst ? tokens[cursor + 1] : firstIdentifier;
  if (nameToken?.kind !== "identifier") {
    return {
      value: undefined,
      issues: [issue("FLET1401", firstToken, "Invalid class field declaration.")],
      nextIndex: skipClassMember(tokens, startIndex + 1, classEndIndex)
    };
  }
  cursor += typeFirst ? 2 : 1;
  let typeName = typeFirst ? firstIdentifier.text : "Any";
  let annotatedNameFirst = false;
  if (!typeFirst && tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
    typeName = tokens[cursor + 1].text;
    annotatedNameFirst = true;
    cursor += 2;
  }
  const equalsToken = tokens[cursor];
  if (equalsToken?.text === "=") {
    cursor++;
  }
  const initializerStart = cursor;
  while (cursor < classEndIndex && tokens[cursor].text !== ";") {
    if (cursor > initializerStart &&
        (["var", "const", "private", "readonly", "fun", "init"].includes(tokens[cursor].text) ||
        isTypeFirstFieldStart(tokens, cursor))) {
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
  if (typeName === "Any" && initializerTokens.length === 1) {
    typeName = literalType(initializerTokens[0]) ?? typeName;
  }
  const isConstant = modifier?.text === "const";
  const isReadonly = Boolean(readonlyToken);
  const isPrivate = Boolean(privateToken);
  if (isConstant && isReadonly) {
    issues.push(issue("FLET1413", readonlyToken, `Field '${nameToken.text}' cannot be both const and readonly.`));
  }
  const signatureModifiers = [isPrivate ? "private" : "", isReadonly ? "readonly" : "",
    isConstant ? "const" : ""].filter(Boolean).join(" ");
  return {
    value: {
      name: nameToken.text,
      nameStart: nameToken.start,
      nameEnd: nameToken.end,
      typeName,
      isConstant,
      isReadonly,
      isPrivate,
      readOnly: isConstant || isReadonly,
      declarationLayout: typeFirst
        ? modifier ? `${modifier.text}-type-first` : "type-first"
        : annotatedNameFirst ? "name-first-annotated" : "name-first",
      signature: `${signatureModifiers ? `${signatureModifiers} ` : ""}${nameToken.text}: ${typeName}`,
      initializerStart: initializerTokens[0]?.start,
      initializerEnd: initializerTokens.at(-1)?.end
    },
    issues,
    nextIndex: Math.max(cursor, startIndex + 2)
  };
}

function isTypeFirstFieldStart(tokens, index) {
  return tokens[index]?.kind === "identifier" && tokens[index + 1]?.kind === "identifier" &&
    tokens[index + 2]?.text === "=";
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

function literalType(token) {
  if (token?.kind === "string") {
    return "String";
  }
  if (token?.kind === "number") {
    return token.text.includes(".") ? "Float" : "Int";
  }
  if (["true", "false"].includes(token?.text)) {
    return "Bool";
  }
  return token?.text === "null" ? "Null" : undefined;
}

function collectNestedModuleDeclarations(tokens, issues) {
  const scopes = ["module"];
  for (let index = 0; index < tokens.length; index++) {
    const token = tokens[index];
    if (token.text === "{") {
      const declarationBody = isTypeDeclarationOpenBrace(tokens, index);
      scopes.push(declarationBody ?? "block");
    } else if (token.text === "}") {
      if (scopes.length > 1) {
        scopes.pop();
      }
    } else if (scopes.length > 1 && ["import", "exclude", "export"].includes(token.text)) {
      issues.push(issue("FLET1309", token, "Import, exclude, and export declarations must be at module scope."));
    } else if (scopes.length > 1 && ["class", "interface"].includes(token.text)) {
      issues.push(issue("FLET1401", token, "Classes and interfaces are only allowed at module scope."));
    } else if (token.text === "init" && scopes.at(-1) !== "class") {
      issues.push(issue("FLET1407", token, "Constructors are only allowed directly inside a class."));
    }
  }
}

function isTypeDeclarationOpenBrace(tokens, openIndex) {
  for (let index = openIndex - 1; index >= 0 && index >= openIndex - 12; index--) {
    if (["class", "interface"].includes(tokens[index].text) && tokens[index + 1]?.kind === "identifier") {
      return tokens[index].text;
    }
    if (["{", "}", ";", "fun", "init", "on"].includes(tokens[index].text)) break;
  }
  return undefined;
}

function resolveTypeHierarchies(module) {
  const types = new Map();
  for (const definition of module.classes) {
    definition.declaredFields = definition.fields;
    definition.declaredMethods = definition.methods;
    definition.hierarchyIssues = [];
    definition.hierarchyResolved = false;
    if (!types.has(definition.name)) types.set(definition.name, definition);
  }

  function visit(definition, visiting = new Set()) {
    if (definition.hierarchyResolved) return;
    if (visiting.has(definition)) {
      const token = definition.baseTypeToken ?? definition.interfaceTypeTokens?.[0] ??
        { start: definition.nameStart, end: definition.nameEnd };
      definition.hierarchyIssues.push(issue("FLET1420", token,
        `Type '${definition.name}' participates in an inheritance cycle.`));
      return;
    }
    visiting.add(definition);
    let baseClass;
    if (definition.baseType) {
      const resolved = types.get(definition.baseType);
      if (!resolved) {
        definition.hierarchyIssues.push(issue("FLET1421", definition.baseTypeToken,
          `Unknown base class '${definition.baseType}'.`));
      } else if (resolved.isInterface) {
        definition.hierarchyIssues.push(issue("FLET1422", definition.baseTypeToken,
          `Type '${definition.baseType}' is an interface and cannot be extended as a class.`));
      } else {
        visit(resolved, visiting);
        baseClass = resolved;
      }
    }
    const interfaces = [];
    for (let index = 0; index < definition.interfaceTypes.length; index++) {
      const name = definition.interfaceTypes[index];
      const token = definition.interfaceTypeTokens[index];
      const resolved = types.get(name);
      if (!resolved) {
        definition.hierarchyIssues.push(issue("FLET1423", token, `Unknown interface '${name}'.`));
      } else if (!resolved.isInterface) {
        definition.hierarchyIssues.push(issue("FLET1424", token, `Type '${name}' is not an interface.`));
      } else {
        visit(resolved, visiting);
        interfaces.push(resolved);
      }
    }

    definition.baseClass = baseClass;
    definition.interfaces = interfaces;
    const fields = [...(baseClass?.resolvedFields ?? [])];
    const methods = new Map((baseClass?.resolvedMethods ?? []).map((method) => [method.name, method]));
    for (const inheritedInterface of interfaces) {
      for (const method of inheritedInterface.resolvedMethods ?? []) {
        const existing = methods.get(method.name);
        if (existing && !haveMatchingSignatures(existing, method)) {
          definition.hierarchyIssues.push(issue("FLET1425",
            { start: definition.nameStart, end: definition.nameEnd },
            `Method '${definition.name}.${method.name}' must match the inherited signature.`));
        } else if (!existing) {
          methods.set(method.name, method);
        }
      }
    }
    fields.push(...definition.declaredFields);
    for (const method of definition.declaredMethods) {
      const inherited = methods.get(method.name);
      if (method.isOverride && !definition.isInterface) {
        if (!inherited) {
          definition.hierarchyIssues.push(issue("FLET1430", method.overrideToken ??
            { start: method.declarationStart, end: method.declarationStart + 8 },
          `Override method '${definition.name}.${method.name}' does not match an inherited method.`));
        } else {
          const inheritedType = types.get(inherited.declaringClass);
          if (inheritedType?.isInterface) {
            definition.hierarchyIssues.push(issue("FLET1431", method.overrideToken ??
              { start: method.declarationStart, end: method.declarationStart + 8 },
            `Method '${definition.name}.${method.name}' cannot use override for an interface method.`));
          }
        }
      }
      if (inherited && !haveMatchingSignatures(inherited, method)) {
        definition.hierarchyIssues.push(issue("FLET1425",
          { start: method.nameStart, end: method.nameEnd },
          `Method '${definition.name}.${method.name}' must match the inherited signature.`));
      }
      methods.set(method.name, method);
    }
    definition.resolvedFields = fields;
    definition.resolvedMethods = [...methods.values()];
    if (!definition.isInterface && !definition.isAbstract) {
      for (const method of definition.resolvedMethods.filter((candidate) => candidate.isAbstract)) {
        definition.hierarchyIssues.push(issue("FLET1426",
          { start: definition.nameStart, end: definition.nameEnd },
          `Class '${definition.name}' must implement abstract method '${method.name}'.`));
      }
    }
    definition.hierarchyResolved = true;
    visiting.delete(definition);
  }

  for (const definition of module.classes) visit(definition);
}

function haveMatchingSignatures(left, right) {
  if (left.returnType !== right.returnType || left.parameters.length !== right.parameters.length) return false;
  return left.parameters.every((parameter, index) =>
    parameter.typeName === right.parameters[index].typeName &&
    Boolean(parameter.isReference) === Boolean(right.parameters[index].isReference));
}

function collectClassDiagnostics(module, diagnostics) {
  const classNames = new Set();
  for (const classDefinition of module.classes) {
    if (classNames.has(classDefinition.name)) {
      diagnostics.push(diagnostic(module.path, "FLET1402", classDefinition.nameStart, classDefinition.nameEnd,
        `Type '${classDefinition.name}' is already declared.`));
    }
    classNames.add(classDefinition.name);
    diagnostics.push(...classDefinition.hierarchyIssues.map((entry) => ({ ...entry, path: module.path })));
    const memberNames = new Set();
    for (const member of [...classDefinition.fields, ...classDefinition.methods]) {
      if (memberNames.has(member.name)) {
        diagnostics.push(diagnostic(module.path, "FLET1402", member.nameStart, member.nameEnd,
          `Class member '${member.name}' is already declared.`));
      }
      memberNames.add(member.name);
    }
    if (classDefinition.constructors.length > 1) {
      for (const constructor of classDefinition.constructors.slice(1)) {
        diagnostics.push(diagnostic(module.path, "FLET1402", constructor.keywordStart, constructor.keywordEnd,
          `Class '${classDefinition.name}' already has a constructor.`));
      }
    }
    if (!classDefinition.isInterface) {
      collectClassValueMethodDiagnostics(module, classDefinition, diagnostics);
    }
    for (const method of classDefinition.declaredMethods) {
      if (method.explicitlyAbstract && method.hasBody) {
        diagnostics.push(diagnostic(module.path, "FLET1415", method.declarationStart, method.bodyEnd,
          `Abstract method '${classDefinition.name}.${method.name}' cannot declare a body.`));
      }
      if (classDefinition.isInterface && method.hasBody) {
        diagnostics.push(diagnostic(module.path, "FLET1416", method.declarationStart, method.bodyEnd,
          `Interface method '${classDefinition.name}.${method.name}' cannot declare a body.`));
      }
      if (!classDefinition.isInterface && !method.isAbstract && !method.hasBody) {
        diagnostics.push(diagnostic(module.path, "FLET1417", method.declarationStart, method.nameEnd,
          `Method '${classDefinition.name}.${method.name}' requires a body.`));
      }
      if (method.isAbstract && !classDefinition.isAbstract) {
        diagnostics.push(diagnostic(module.path, "FLET1418", method.declarationStart, method.nameEnd,
          `Method '${classDefinition.name}.${method.name}' can be abstract only in an abstract class.`));
      }
      if (classDefinition.isInterface && method.isOverride) {
        diagnostics.push(diagnostic(module.path, "FLET1431", method.overrideToken?.start ?? method.declarationStart,
          method.overrideToken?.end ?? method.declarationStart + 8,
          `Interface method '${classDefinition.name}.${method.name}' cannot use the override modifier.`));
      }
    }
    const callables = [
      ...classDefinition.methods.map((callable) => ({ callable, isConstructor: false })),
      ...classDefinition.constructors.map((callable) => ({ callable, isConstructor: true }))
    ];
    for (const { callable, isConstructor } of callables) {
      const callableTokens = module.tokens.filter((token) =>
        token.start >= callable.bodyStart && token.end <= callable.bodyEnd
      );
      for (let index = 0; index + 2 < callableTokens.length; index++) {
        if (callableTokens[index + 1].text !== "." || callableTokens[index + 2].kind !== "identifier") {
          continue;
        }
        const receiverToken = callableTokens[index];
        const receiverClass = receiverToken.text === "this"
          ? classDefinition
          : inferReceiverClass(module, module.tokens.indexOf(receiverToken));
        if (!receiverClass) {
          continue;
        }
        const nameToken = callableTokens[index + 2];
        const field = receiverClass.resolvedFields.find((candidate) => candidate.name === nameToken.text);
        const classMethod = receiverClass.resolvedMethods.find((candidate) => candidate.name === nameToken.text);
        const call = callableTokens[index + 3]?.text === "(";
        if (receiverToken.text === "this" && (call ? !classMethod : !field)) {
          diagnostics.push(diagnostic(module.path, "FLET1403", nameToken.start, nameToken.end,
            `Class '${receiverClass.name}' has no ${call ? "method" : "field"} '${nameToken.text}'.`));
        }
      }
      for (let index = 0; index + 2 < callableTokens.length; index++) {
        if (callableTokens[index].text !== "super" || callableTokens[index + 1].text !== "." ||
            callableTokens[index + 2].kind !== "identifier") {
          continue;
        }
        const methodToken = callableTokens[index + 2];
        const baseClass = classDefinition.baseClass;
        const inherited = baseClass?.resolvedMethods?.find((candidate) => candidate.name === methodToken.text);
        if (!inherited) {
          diagnostics.push(diagnostic(module.path, "FLET1434", methodToken.start, methodToken.end,
            `No inherited method '${methodToken.text}' is available through super.`));
        } else if (inherited.isAbstract) {
          diagnostics.push(diagnostic(module.path, "FLET1433", methodToken.start, methodToken.end,
            `Abstract inherited method '${methodToken.text}' cannot be called through super.`));
        }
      }
      if (isConstructor) {
        for (let index = 0; index < callableTokens.length; index++) {
          if (callableTokens[index].text !== "return") {
            continue;
          }
          const next = callableTokens[index + 1];
          const separator = next ? module.source.slice(callableTokens[index].end, next.start) : "";
          if (next && ![";", "}"].includes(next.text) && !/[\r\n]/u.test(separator)) {
            diagnostics.push(diagnostic(module.path, "FLET1408", next.start, next.end,
              "A constructor cannot return an explicit value."));
          }
        }
      }
    }
  }

  collectFieldAccessDiagnostics(module, diagnostics);

  for (let index = 0; index + 1 < module.tokens.length; index++) {
    const token = module.tokens[index];
    const classDefinition = module.classes.find((candidate) => candidate.name === token.text);
    if (!classDefinition || module.tokens[index + 1]?.text !== "(") {
      continue;
    }
    const close = matchingCloseParenthesis(module.tokens, index + 1);
    if (close < 0) {
      continue;
    }
    const argumentsList = splitCallArguments(module.tokens, index + 2, close);
    if (classDefinition.isInterface) {
      diagnostics.push(diagnostic(module.path, "FLET1427", token.start, module.tokens[close].end,
        `Interface '${classDefinition.name}' cannot be instantiated.`));
      continue;
    }
    if (classDefinition.isAbstract) {
      diagnostics.push(diagnostic(module.path, "FLET1428", token.start, module.tokens[close].end,
        `Abstract class '${classDefinition.name}' cannot be instantiated.`));
      continue;
    }
    const parameters = classDefinition.constructor?.parameters ?? [];
    if (argumentsList.length !== parameters.length) {
      diagnostics.push(diagnostic(module.path, "FLET1205", token.start, module.tokens[close].end,
        `Constructor '${classDefinition.name}' expects ${parameters.length} argument(s), but received ` +
        `${argumentsList.length}.`));
      continue;
    }
    for (let argumentIndex = 0; argumentIndex < argumentsList.length; argumentIndex++) {
      const actualType = inferStaticArgumentType(argumentsList[argumentIndex], module);
      const expectedType = parameters[argumentIndex].typeName;
      if (actualType && !isTypeCompatible(actualType, expectedType, module)) {
        const argument = argumentsList[argumentIndex];
        diagnostics.push(diagnostic(module.path, "FLET1216", argument[0].start, argument.at(-1).end,
          `Argument ${argumentIndex + 1} expects '${expectedType}', but received '${actualType}'.`));
      }
    }
  }
}

function collectClassValueMethodDiagnostics(module, classDefinition, diagnostics) {
  const valueMethods = new Map(classDefinition.methods
    .filter((method) => ["toString", "equals", "hashCode"].includes(method.name))
    .map((method) => [method.name, method]));
  const toString = valueMethods.get("toString");
  const equals = valueMethods.get("equals");
  const hashCode = valueMethods.get("hashCode");
  if (toString && (toString.parameters.length !== 0 || toString.returnType !== "String")) {
    diagnostics.push(diagnostic(module.path, "FLET1409", toString.nameStart, toString.nameEnd,
      `Value method '${classDefinition.name}.toString' must have signature toString(): String.`));
  }
  if (equals && (equals.parameters.length !== 1 || equals.parameters[0].isReference ||
      equals.parameters[0].typeName !== classDefinition.name || equals.returnType !== "Bool")) {
    diagnostics.push(diagnostic(module.path, "FLET1409", equals.nameStart, equals.nameEnd,
      `Value method '${classDefinition.name}.equals' must have signature ` +
      `equals(other: ${classDefinition.name}): Bool.`));
  }
  if (hashCode && (hashCode.parameters.length !== 0 || hashCode.returnType !== "Int")) {
    diagnostics.push(diagnostic(module.path, "FLET1409", hashCode.nameStart, hashCode.nameEnd,
      `Value method '${classDefinition.name}.hashCode' must have signature hashCode(): Int.`));
  }
  if (Boolean(equals) !== Boolean(hashCode)) {
    const method = equals ?? hashCode;
    diagnostics.push(diagnostic(module.path, "FLET1410", method.nameStart, method.nameEnd,
      `Class '${classDefinition.name}' must declare equals and hashCode together.`));
  }
}

function collectFieldAccessDiagnostics(module, diagnostics) {
  for (let index = 0; index + 2 < module.tokens.length; index++) {
    const receiverToken = module.tokens[index];
    const nameToken = module.tokens[index + 2];
    if (module.tokens[index + 1].text !== "." || nameToken.kind !== "identifier") {
      continue;
    }
    const receiverClass = receiverToken.text === "this"
      ? module.classes.find((candidate) =>
        candidate.bodyStart <= receiverToken.start && receiverToken.end <= candidate.bodyEnd
      )
      : inferReceiverClass(module, index);
    const field = receiverClass?.resolvedFields.find((candidate) => candidate.name === nameToken.text);
    if (!field) {
      continue;
    }
    const declaringClass = module.classes.find((candidate) => candidate.name === field.declaringClass) ?? receiverClass;
    const insideDeclaringClass = declaringClass.bodyStart <= receiverToken.start &&
      receiverToken.end <= declaringClass.bodyEnd;
    const assignment = ["=", "+=", "-=", "*=", "/=", "%="].includes(module.tokens[index + 3]?.text);
    const reference = isReferenceFieldAccess(module.tokens, index);
    if (field.isPrivate && !insideDeclaringClass) {
      diagnostics.push(diagnostic(module.path, "FLET1411", nameToken.start, nameToken.end,
        `Private field '${nameToken.text}' is inaccessible outside class '${declaringClass.name}'.`));
    } else if (field.isConstant && (assignment || reference)) {
      diagnostics.push(diagnostic(module.path, "FLET1404", nameToken.start, nameToken.end,
        `Cannot assign or bind ref to constant field '${nameToken.text}'.`));
    } else if (field.isReadonly && !insideDeclaringClass && (assignment || reference)) {
      diagnostics.push(diagnostic(module.path, "FLET1412", nameToken.start, nameToken.end,
        `Readonly field '${nameToken.text}' can be written or referenced only inside its declaring class.`));
    }
  }
}

function isReferenceFieldAccess(tokens, receiverIndex) {
  if (tokens[receiverIndex - 1]?.text === "ref") return true;
  let start = receiverIndex - 1;
  while (start >= 0 && ![";", "{", "}"].includes(tokens[start].text)) start--;
  const prefix = tokens.slice(start + 1, receiverIndex).map((token) => token.text);
  return prefix[0] === "ref" && prefix.includes("=");
}

function splitCallArguments(tokens, startIndex, closeIndex) {
  if (startIndex >= closeIndex) {
    return [];
  }
  const argumentsList = [];
  let current = [];
  let depth = 0;
  for (let index = startIndex; index < closeIndex; index++) {
    const token = tokens[index];
    if (["(", "{"].includes(token.text)) {
      depth++;
    } else if ([")", "}"].includes(token.text) && depth > 0) {
      depth--;
    }
    if (token.text === "," && depth === 0) {
      argumentsList.push(current);
      current = [];
    } else {
      current.push(token);
    }
  }
  if (current.length) {
    argumentsList.push(current);
  }
  return argumentsList;
}

function inferStaticArgumentType(argument, module) {
  if (argument.length === 1) {
    return literalType(argument[0]);
  }
  if (argument[0]?.kind === "identifier" && argument[1]?.text === "(") {
    const classDefinition = module.classes.find((candidate) => candidate.name === argument[0].text);
    if (classDefinition) {
      return classDefinition.name;
    }
    return module.functions.find((candidate) => candidate.name === argument[0].text)?.returnType;
  }
  return undefined;
}

function isTypeCompatible(actualType, expectedType, module) {
  if (module && isObjectTypeAssignable(module, actualType, expectedType)) return true;
  return expectedType === "Any" || actualType === expectedType ||
    expectedType === "Number" && ["Int", "Float"].includes(actualType) ||
    expectedType === "Float" && actualType === "Int";
}

function isObjectTypeAssignable(module, actualType, expectedType) {
  if (actualType === expectedType) return true;
  const actual = module.classes.find((candidate) => candidate.name === actualType);
  const expected = module.classes.find((candidate) => candidate.name === expectedType);
  if (!actual || !expected) return false;
  const visited = new Set();
  const pending = [actual];
  while (pending.length) {
    const current = pending.pop();
    if (!current || visited.has(current)) continue;
    if (current === expected) return true;
    visited.add(current);
    pending.push(current.baseClass, ...(current.interfaces ?? []));
  }
  return false;
}

function collectModuleDiagnostics(index) {
  const diagnostics = [];
  const importedModulePaths = new Set();

  for (const module of index.modules) {
    diagnostics.push(...module.syntaxIssues.map((entry) => ({ ...entry, path: module.path })));
    for (let tokenIndex = 0; tokenIndex + 2 < module.tokens.length; tokenIndex++) {
      if (module.tokens[tokenIndex].text !== "super" || module.tokens[tokenIndex + 1].text !== "." ||
          module.tokens[tokenIndex + 2].kind !== "identifier") {
        continue;
      }
      const superToken = module.tokens[tokenIndex];
      const insideCallable = module.classes.some((classDefinition) =>
        [...classDefinition.methods, ...classDefinition.constructors].some((callable) =>
          callable.bodyStart <= superToken.start && superToken.end <= callable.bodyEnd));
      if (!insideCallable) {
        const methodToken = module.tokens[tokenIndex + 2];
        diagnostics.push(diagnostic(module.path, "FLET1434", methodToken.start, methodToken.end,
          `No inherited method '${methodToken.text}' is available through super.`));
      }
    }
    for (const fn of module.functions) {
      if (fn.isOverride) {
        diagnostics.push(diagnostic(module.path, "FLET1432", fn.overrideToken?.start ?? fn.declarationStart,
          fn.overrideToken?.end ?? fn.declarationStart + 8,
          `The override modifier is only valid on class methods.`));
      }
      if (fn.isAbstract) {
        diagnostics.push(diagnostic(module.path, "FLET1418", fn.declarationStart, fn.nameEnd,
          `Function '${fn.name}' can be abstract only in an abstract class or interface.`));
      }
      if (!fn.hasBody) {
        diagnostics.push(diagnostic(module.path, "FLET1417", fn.declarationStart, fn.nameEnd,
          `Function '${fn.name}' requires a body.`));
      }
    }
    const exportedNames = new Set();
    const exportedDeclarations = [
      ...module.functions.filter((candidate) => candidate.exported),
      ...module.classes.filter((candidate) => candidate.exported),
      ...module.globals.filter((candidate) => candidate.exported)
    ];
    for (const declaration of exportedDeclarations) {
      if (exportedNames.has(declaration.name)) {
        diagnostics.push(diagnostic(module.path, "FLET1304", declaration.nameStart, declaration.nameEnd,
          `Exported name '${declaration.name}' is declared more than once.`));
      }
      exportedNames.add(declaration.name);
    }

    const localNames = new Set([
      ...module.functions.map((fn) => fn.name),
      ...module.globals.map((global) => global.name)
    ]);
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
    const automaticNames = new Set();
    for (const includedModule of index.autoIncludes) {
      if (module.exclusions.some((exclusion) => exclusion.moduleName === includedModule)) continue;
      for (const symbol of index.nativeByPath.values()) {
        if (symbol.module !== includedModule || importedNames.has(symbol.name)) continue;
        if (automaticNames.has(symbol.name)) {
          diagnostics.push(diagnostic(module.path, "FLET1308", 0, 0,
            `Auto-included function name '${symbol.name}' is ambiguous.`));
          continue;
        }
        automaticNames.add(symbol.name);
      }
    }
    collectClassDiagnostics(module, diagnostics);
    collectUndefinedCallDiagnostics(index, module, diagnostics);
  }

  for (const modulePath of importedModulePaths) {
    const module = index.modulesByPath.get(modulePath);
    for (const declaration of [
      ...(module?.classes ?? []).filter((candidate) => candidate.exported),
      ...(module?.globals ?? []).filter((candidate) => candidate.exported)
    ]) {
      diagnostics.push(diagnostic(
        module.path,
        "FLET1305",
        declaration.nameStart,
        declaration.nameEnd,
        "Imported source modules can export only functions; classes and globals are entry-only C# contracts."
      ));
    }
    if (module?.executableTokens.length) {
      const token = module.executableTokens[0];
      diagnostics.push(diagnostic(module.path, "FLET1307", token.start, token.end,
        "Imported modules may contain only imports, exclusions, and function declarations."));
    }
  }
  diagnostics.push(...findCycleDiagnostics(index));
  return diagnostics;
}

function collectUndefinedCallDiagnostics(index, module, diagnostics) {
  const visible = new Set([
    ...module.functions.map((fn) => fn.name),
    ...module.classes.map((classDefinition) => classDefinition.name),
    ...module.globals.map((global) => global.name),
    ...getImportedSymbols(index, module.path).keys()
  ]);
  const declarations = new Set([
    ...module.functions.map((fn) => fn.nameStart),
    ...module.classes.flatMap((classDefinition) => classDefinition.methods.map((method) => method.nameStart))
  ]);
  const keywords = new Set(Object.values(language.keywords).flat());
  for (let tokenIndex = 0; tokenIndex + 1 < module.tokens.length; tokenIndex++) {
    const token = module.tokens[tokenIndex];
    if (token.kind !== "identifier" || module.tokens[tokenIndex + 1].text !== "(" ||
        module.tokens[tokenIndex - 1]?.text === "." || declarations.has(token.start) ||
        module.tokens[tokenIndex - 1]?.text === "fun" ||
        keywords.has(token.text) || visible.has(token.text)) {
      continue;
    }
    const suggestedImports = getAutoImportCandidates(index, module.path)
      .filter((candidate) => candidate.name === token.text)
      .map((candidate) => candidate.qualifiedName);
    diagnostics.push({
      ...diagnostic(module.path, "FLET1204", token.start, token.end,
        `Undefined function '${token.text}'.`),
      suggestedImports
    });
  }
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
      const match = nativeFunctions.find(([qualifiedName]) =>
        qualifiedName === `${importDeclaration.moduleName}.${name}`);
      if (match) {
        symbols.push({
          name,
          symbol: match[1],
          token: importDeclaration.selections.find((token) => token.text === name)
        });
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
        ...candidate,
        label: candidate.name,
        insertText: candidate.name,
        qualifiedName: `${moduleName}.${candidate.name}`
      }));
  }
  const candidates = [];
  for (const [qualifiedName, symbol] of index.nativeByPath) {
    candidates.push({ ...symbol, qualifiedName, kind: "native" });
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
        ...(terminal ? candidate : {}),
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
      ...symbol,
      name: qualifiedName.slice(qualifiedName.lastIndexOf(".") + 1),
      kind: "native"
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
  const localNames = new Set([
    ...(module?.functions ?? []).map((fn) => fn.name),
    ...(module?.classes ?? []).map((classDefinition) => classDefinition.name)
  ]);
  for (const [qualifiedName, symbol] of index.nativeByPath) {
    if (index.autoIncludes.has(symbol.module) &&
      !module?.exclusions.some((exclusion) => exclusion.moduleName === symbol.module) &&
      !localNames.has(symbol.name) && !symbols.has(symbol.name)) {
      symbols.set(symbol.name, { ...symbol, autoIncluded: true, qualifiedName });
    }
  }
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

function getAutoImportCandidates(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  if (!module) {
    return [];
  }
  const visibleNames = new Set([
    ...module.functions.map((fn) => fn.name),
    ...getImportedSymbols(index, modulePath).keys()
  ]);
  const candidates = [];
  for (const [qualifiedName, symbol] of index.nativeByPath) {
    if (!visibleNames.has(symbol.name)) {
      candidates.push({ ...symbol, qualifiedName, kind: "native" });
    }
  }
  for (const sourceModule of index.modules) {
    if (sourceModule.path === module.path) {
      continue;
    }
    for (const fn of sourceModule.functions.filter((candidate) => candidate.exported)) {
      if (!visibleNames.has(fn.name)) {
        candidates.push({
          ...fn,
          module: sourceModule.moduleName,
          qualifiedName: `${sourceModule.moduleName}.${fn.name}`,
          kind: "source"
        });
      }
    }
  }
  return candidates;
}

function createAutoImportEdit(index, modulePath, qualifiedName) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  if (!module) {
    return undefined;
  }
  const segments = qualifiedName.split(".");
  const name = segments.pop();
  const moduleName = segments.join(".");
  const covered = module.imports.some((declaration) => declaration.moduleName === moduleName &&
    (declaration.isWildcard || declaration.selections.some((selection) => selection.text === name)));
  const automatic = index.autoIncludes.has(moduleName) &&
    !module.exclusions.some((exclusion) => exclusion.moduleName === moduleName);
  if (covered || automatic) {
    return undefined;
  }

  const newline = module.source.includes("\r\n") ? "\r\n" : "\n";
  let offset = 0;
  if (module.imports.length) {
    const lastImport = module.imports.reduce((latest, declaration) =>
      declaration.end > latest.end ? declaration : latest);
    const lineEnd = module.source.indexOf("\n", lastImport.end);
    offset = lineEnd < 0 ? module.source.length : lineEnd + 1;
  }
  const separator = offset === 0 && module.source.length > 0 ? newline : "";
  return { offset, text: `import ${qualifiedName};${newline}${separator}` };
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
  const global = module.globals.find((candidate) => candidate.nameStart === token.start) ??
    module.globals.find((candidate) => candidate.name === token.text);
  if (global) {
    return globalTarget(module, global);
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
    const member = receiverClass && [...receiverClass.resolvedFields, ...receiverClass.resolvedMethods]
      .find((candidate) => candidate.name === token.text);
    if (receiverClass && member) {
      const declaringClass = module.classes.find((candidate) => candidate.name === member.declaringClass) ??
        receiverClass;
      return memberTarget(module, declaringClass, member);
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
  if (["class", "interface"].includes(symbolTarget.kind)) {
    return findClassReferences(definitionModule, symbolTarget, includeDeclaration);
  }
  if (symbolTarget.kind === "global") {
    return findGlobalReferences(definitionModule, symbolTarget, includeDeclaration);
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
  if (["class", "interface"].includes(symbolTarget.kind)) {
    const classDefinition = definitionModule?.classes.find((candidate) => candidate.name === symbolTarget.name);
    if (!classDefinition) {
      throw new Error("The Froglet class definition could not be resolved.");
    }
    if (definitionModule.classes.some((candidate) => candidate !== classDefinition && candidate.name === newName)) {
      throw new Error(`Class '${newName}' is already declared in this module.`);
    }
    return findReferences(index, symbolTarget, true).map((entry) => ({ ...entry, newText: newName }));
  }
  if (symbolTarget.kind === "global") {
    const global = definitionModule?.globals.find((candidate) => candidate.name === symbolTarget.name);
    if (!global) {
      throw new Error("The Froglet exported global definition could not be resolved.");
    }
    if (definitionModule.globals.some((candidate) => candidate !== global && candidate.name === newName)) {
      throw new Error(`Global '${newName}' is already declared in this module.`);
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
    const receiverClass = inferReceiverClass(module, index - 2);
    const resolvedMember = receiverClass && [...receiverClass.resolvedFields, ...receiverClass.resolvedMethods]
      .find((candidate) => candidate.name === member.name);
    if (resolvedMember?.declaringClass === classDefinition.name) {
      references.push(reference(module.path, token.start, token.end));
    }
  }
  return deduplicateReferences(references);
}

function findGlobalReferences(module, symbolTarget, includeDeclaration) {
  const global = module?.globals.find((candidate) => candidate.name === symbolTarget.name);
  if (!module || !global) {
    return [];
  }
  const references = [];
  for (const token of module.tokens) {
    if (token.text === global.name && (includeDeclaration || token.start !== global.nameStart)) {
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
  return { kind: classDefinition.kind, path: module.path, name: classDefinition.name,
    exported: classDefinition.exported,
    generatedName: classDefinition.generatedName,
    start: classDefinition.nameStart, end: classDefinition.nameEnd };
}

function globalTarget(module, global) {
  return { kind: "global", path: module.path, name: global.name, exported: global.exported,
    generatedName: global.generatedName, typeName: global.typeName,
    start: global.nameStart, end: global.nameEnd };
}

function memberTarget(module, classDefinition, member) {
  return { kind: classDefinition.fields.includes(member) ? "field" : "method", path: module.path,
    className: classDefinition.name, name: member.name, start: member.nameStart, end: member.nameEnd };
}

function getClassSymbols(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  return new Map((module?.classes ?? []).map((classDefinition) => {
    const parameters = classDefinition.constructor?.parameters ?? [];
    const formattedParameters = parameters
      .map((parameter) => `${parameter.name}: ${parameter.typeName}`)
      .join(", ");
    return [classDefinition.name, {
      name: classDefinition.name,
      kind: classDefinition.kind,
      isInterface: classDefinition.isInterface,
      isAbstract: classDefinition.isAbstract,
      isInstantiable: !classDefinition.isInterface && !classDefinition.isAbstract,
      signature: `${classDefinition.name}(${formattedParameters}): ${classDefinition.name}`,
      parameters,
      returnType: classDefinition.name,
      realTimeSafe: classDefinition.isInterface || classDefinition.isAbstract ? null : false,
      mayAllocate: !classDefinition.isInterface && !classDefinition.isAbstract,
      exported: classDefinition.exported,
      generatedName: classDefinition.generatedName,
      generatedMethodsRealTimeCertified: classDefinition.generatedMethodsRealTimeCertified,
      documentation: classDefinition.isInterface
        ? `Interface ${classDefinition.name}. Values use dynamic dispatch through their concrete runtime class.`
        : classDefinition.isAbstract
          ? `Abstract class ${classDefinition.name}. It cannot be instantiated; concrete derived values use ` +
            "dynamic method dispatch."
          : classDefinition.exported
        ? `Entry class exported to C# as ${classDefinition.generatedName}. Host-invoked methods are not yet ` +
          "certified real-time. Private fields are omitted from its wrapper; const and readonly fields are " +
          "getter-only."
        : `Constructs a new ${classDefinition.name} instance, runs its init body, and returns it with ` +
          "identity equality."
    }];
  }));
}

function getExportedGlobals(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  return (module?.globals ?? []).filter((global) => global.exported).map((global) => ({
    ...global,
    kind: "global",
    documentation: `Entry global exported to C# as ${global.generatedName} on IFletRuntimeExports.`
  }));
}

function getClassMembers(index, modulePath, className, offset) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const classDefinition = module?.classes.find((candidate) => candidate.name === className);
  if (!classDefinition) {
    return [];
  }
  return [
    ...classDefinition.resolvedFields.filter((field) => {
      const declaringClass = module.classes.find((candidate) => candidate.name === field.declaringClass);
      const insideFieldClass = Number.isInteger(offset) && declaringClass?.bodyStart <= offset &&
        offset <= declaringClass?.bodyEnd;
      return !field.isPrivate || insideFieldClass;
    }).map((field) => ({
      type: className,
      name: field.name,
      kind: "property",
      signature: field.signature,
      returnType: field.typeName,
      readOnly: field.isConstant || field.isReadonly && !isOffsetInsideType(module, field.declaringClass, offset),
      isPrivate: field.isPrivate,
      isReadonly: field.isReadonly,
      isConstant: field.isConstant,
      realTimeSafe: true,
      mayAllocate: false,
      documentation: classFieldDocumentation(className, field, isOffsetInsideType(module, field.declaringClass, offset))
    })),
    ...classDefinition.resolvedMethods.map((method) => ({
      type: className,
      name: method.name,
      kind: "method",
      signature: method.signature,
      parameters: method.parameters,
      returnType: method.returnType,
      realTimeSafe: null,
      mayAllocate: false,
      isAbstract: method.isAbstract,
      declaringClass: method.declaringClass,
      isOverride: method.isOverride,
      isInherited: method.declaringClass !== className,
      documentation: classMethodDocumentation(className, method.name, method.declaringClass)
    }))
  ];
}

function isOffsetInsideType(module, typeName, offset) {
  const definition = module.classes.find((candidate) => candidate.name === typeName);
  return Number.isInteger(offset) && Boolean(definition) && definition.bodyStart <= offset &&
    offset <= definition.bodyEnd;
}

function classFieldDocumentation(className, field, insideDeclaringClass) {
  if (field.isPrivate) {
    return `Private ${className} field, accessible only inside its declaring class and omitted from generated C# ` +
      "wrappers.";
  }
  if (field.isConstant) {
    return `Immutable ${className} field. Generated C# wrappers expose a getter only.`;
  }
  if (field.isReadonly) {
    return `Readonly ${className} field: ${insideDeclaringClass ? "writable here inside its declaring class" :
      "getter-only outside its declaring class"}. Generated C# wrappers expose a getter only.`;
  }
  return `Mutable ${className} field. It participates in value behavior only when class hooks reference it.`;
}

function classMethodDocumentation(className, methodName, declaringClass = className) {
  const realTime = "Real-time safety is validated transitively by the compiler.";
  const inherited = declaringClass !== className ? ` Inherited from ${declaringClass}; use an explicit override when replacing it.` : "";
  if (methodName === "toString") {
    return `Exact ${className} display hook used by print and nested List/Map display.${inherited} ${realTime}`;
  }
  if (methodName === "equals") {
    return `Exact ${className} equality hook used by ==, !=, List searches, and Map key equality. ` +
      `It must be declared with hashCode.${inherited} ${realTime}`;
  }
  if (methodName === "hashCode") {
    return `Exact ${className} Map-bucket hook. It must be declared with equals.${inherited} ${realTime}`;
  }
  return `${className} instance method.${inherited} ${realTime}`;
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
  const constructor = classDefinition.constructors.find((candidate) =>
    candidate.bodyStart <= offset && offset <= candidate.bodyEnd
  );
  return {
    classDefinition,
    method,
    constructor,
    insideMethod: Boolean(method),
    insideConstructor: Boolean(constructor),
    insideCallable: Boolean(method || constructor)
  };
}

function inferReceiverClass(module, receiverIndex) {
  const token = module.tokens[receiverIndex];
  if (!token) {
    return undefined;
  }
  if (token.text === "this") {
    return module.classes.find((candidate) => candidate.bodyStart <= token.start && token.end <= candidate.bodyEnd);
  }
  if (token.text === "super") {
    const owner = module.classes.find((candidate) => candidate.bodyStart <= token.start && token.end <= candidate.bodyEnd);
    return owner?.baseClass;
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
    if (module.tokens[index - 1]?.kind === "identifier" && module.tokens[index + 1]?.text === "=") {
      const typeName = module.tokens[index - 1].text;
      return module.classes.find((candidate) => candidate.name === typeName);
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
  return [":", "extends", ","].includes(tokens[index - 1]?.text) || tokens[index + 1]?.text === "(" ||
    tokens[index + 1]?.kind === "identifier" && tokens[index + 2]?.text === "=";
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

function findConventionalEntryRoot(filePath, workspaceRoot, fileExists) {
  const boundary = normalizePath(workspaceRoot ?? path.dirname(filePath));
  let current = path.dirname(normalizePath(filePath));
  while (current === boundary || current.startsWith(`${boundary}${path.sep}`)) {
    if (fileExists(path.join(current, "main.flet")) ||
        fileExists(path.join(current, language.modules.projectManifest.fileName))) {
      return current;
    }
    if (current === boundary) {
      break;
    }
    const parent = path.dirname(current);
    if (parent === current) {
      break;
    }
    current = parent;
  }
  return boundary;
}

module.exports = {
  createAutoImportEdit,
  createModuleIndex,
  findReferences,
  findConventionalEntryRoot,
  getClassContext,
  getClassMembers,
  getClassSymbols,
  getExportedGlobals,
  getAutoImportCandidates,
  getImportCompletions,
  getImportedSymbols,
  parseProjectManifest,
  parseModule,
  renameSymbol,
  resolveImport,
  resolveSymbolAt
};
