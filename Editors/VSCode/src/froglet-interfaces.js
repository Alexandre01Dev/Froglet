"use strict";

const path = require("node:path");
const language = require("./generated-language");
const { inferReceiverType, tokenize } = require("./froglet-symbols");

const IDENTIFIER = /^[\p{L}_][\p{L}\p{Nd}_]*$/u;

function parseInterface(source, filePath, priority = 0) {
  const tokens = tokenizeInterface(source);
  const state = { tokens, cursor: 0, pendingDocumentation: [] };
  const functions = [];
  const events = [];
  const types = [];
  let moduleName = "";
  let readingModuleHeaders = false;

  while (state.cursor < tokens.length) {
    collectDocumentation(state);
    const token = current(state);
    if (!token) {
      break;
    }
    if (token.text === "module") {
      advance(state);
      const segments = [];
      const first = takeIdentifier(state);
      if (first) segments.push(first.text);
      while (take(state, ".")) {
        const segment = takeIdentifier(state);
        if (!segment) break;
        segments.push(segment.text);
      }
      moduleName = segments.join(".");
      skipTo(state, ";");
      take(state, ";");
      state.pendingDocumentation = [];
      readingModuleHeaders = true;
      continue;
    }
    if (readingModuleHeaders) {
      // Renderer headers describe the module, not the first native declaration.
      state.pendingDocumentation = state.pendingDocumentation.filter((entry) =>
        !/^\/\/\/\s*(?:Library version|Froglet API):\s*\S+\s*$/u.test(entry.text));
      readingModuleHeaders = false;
    }
    if (token.text !== "native") {
      advance(state);
      state.pendingDocumentation = [];
      continue;
    }

    const declaration = parseNativeDeclaration(state, moduleName, undefined, source, filePath, priority);
    if (declaration?.kind === "type") {
      types.push(declaration);
    } else if (declaration?.kind === "event") {
      events.push(declaration);
    } else if (declaration) {
      functions.push(declaration);
    }
  }

  return {
    moduleName,
    path: normalizePath(filePath),
    source,
    priority,
    functions,
    events,
    types
  };
}

function parseNativeDeclaration(state, moduleName, ownerType, source, filePath, priority) {
  const documentationTokens = state.pendingDocumentation;
  state.pendingDocumentation = [];
  const nativeToken = take(state, "native");
  const declarationKind = advance(state);
  if (!nativeToken || !declarationKind) {
    return undefined;
  }

  if (declarationKind.text === "type") {
    const name = takeIdentifier(state);
    if (!name) {
      return undefined;
    }
    const type = descriptorBase(
      "type",
      moduleName,
      undefined,
      name,
      documentationTokens,
      source,
      filePath,
      priority
    );
    type.members = [];
    type.constructor = undefined;
    if (!take(state, "{")) {
      return type;
    }
    while (state.cursor < state.tokens.length && current(state)?.text !== "}") {
      collectDocumentation(state);
      if (current(state)?.text === "native") {
        const member = parseNativeDeclaration(state, moduleName, name.text, source, filePath, priority);
        if (member) {
          if (member.kind === "constructor") type.constructor = member;
          else type.members.push(member);
        }
      } else {
        advance(state);
        state.pendingDocumentation = [];
      }
    }
    take(state, "}");
    type.end = current(state)?.start ?? name.end;
    return type;
  }

  if (declarationKind.text === "property") {
    const name = takeIdentifier(state);
    if (!name) {
      return undefined;
    }
    take(state, ":");
    const returnType = takeTypeName(state) ?? "Any";
    skipTo(state, ";");
    take(state, ";");
    const descriptor = descriptorBase(
      "property",
      moduleName,
      ownerType,
      name,
      documentationTokens,
      source,
      filePath,
      priority
    );
    descriptor.returnType = returnType;
    descriptor.signature = `${name.text}: ${returnType}`;
    descriptor.parameters = [];
    descriptor.isVariadic = false;
    descriptor.isWritable = parseDocumentation(documentationTokens).isWritable;
    return descriptor;
  }

  if (declarationKind.text === "init") {
    if (!take(state, "(")) {
      return undefined;
    }
    const parameters = parseInterfaceParameters(state, documentationTokens);
    take(state, ")");
    skipTo(state, ";");
    take(state, ";");
    const docs = parseDocumentation(documentationTokens);
    const ownerName = ownerType ?? "Any";
    const declarationSignature = `init(${parameters.map(formatParameter).join(", ")})`;
    const descriptor = descriptorBase(
      "constructor",
      moduleName,
      ownerType,
      { text: "init", start: declarationKind.start, end: declarationKind.end },
      documentationTokens,
      source,
      filePath,
      priority
    );
    descriptor.parameters = parameters.map((parameter) => ({
      ...parameter,
      description: docs.parameters.get(parameter.name)
    }));
    descriptor.isVariadic = parameters.some((parameter) => parameter.variadic);
    descriptor.declarationSignature = declarationSignature;
    descriptor.signature = `${ownerName}(${parameters.map(formatParameter).join(", ")}): ${ownerName}`;
    descriptor.returnType = ownerName;
    descriptor.mayAllocate = true;
    descriptor.realTimeSafe = false;
    return descriptor;
  }

  if (declarationKind.text === "event") {
    const nameTokens = [];
    const firstName = takeIdentifier(state);
    if (!firstName) {
      return undefined;
    }
    nameTokens.push(firstName);
    while (take(state, ".")) {
      const segment = takeIdentifier(state);
      if (!segment) break;
      nameTokens.push(segment);
    }
    if (!take(state, "(")) {
      return undefined;
    }
    const parameters = parseInterfaceParameters(state, documentationTokens);
    take(state, ")");
    if (current(state)?.text === ":") {
      // Event handlers never return a value; tolerate a malformed return
      // annotation here so the editor can still navigate to the declaration.
      advance(state);
      advance(state);
    }
    skipTo(state, ";");
    take(state, ";");
    const qualifiedEventName = nameTokens.map((part) => part.text).join(".");
    const descriptor = descriptorBase(
      "event",
      moduleName,
      ownerType,
      { text: qualifiedEventName, start: nameTokens[0].start, end: nameTokens.at(-1).end },
      documentationTokens,
      source,
      filePath,
      priority
    );
    const docs = parseDocumentation(documentationTokens);
    descriptor.eventName = qualifiedEventName;
    descriptor.shortName = nameTokens.at(-1).text;
    descriptor.parameters = parameters.map((parameter) => ({
      ...parameter,
      description: docs.parameters.get(parameter.name)
    }));
    descriptor.signature = `${qualifiedEventName}(${parameters.map(formatParameter).join(", ")})`;
    descriptor.returnType = "Void";
    descriptor.canEmit = false;
    return descriptor;
  }

  if (declarationKind.text !== "fun") {
    return undefined;
  }
  const name = takeIdentifier(state);
  if (!name || !take(state, "(")) {
    return undefined;
  }
  const parameters = [];
  while (state.cursor < state.tokens.length && current(state)?.text !== ")") {
    const reference = Boolean(take(state, "ref"));
    const parameterName = takeIdentifier(state);
    if (!parameterName) {
      advance(state);
      continue;
    }
    const optional = Boolean(take(state, "?"));
    take(state, ":");
    const typeName = takeTypeName(state) ?? "Any";
    const variadic = Boolean(take(state, "..."));
    parameters.push({ name: parameterName.text, type: typeName, optional, variadic,
      reference, isReference: reference });
    if (!take(state, ",")) {
      break;
    }
  }
  take(state, ")");
  take(state, ":");
  const returnType = takeTypeName(state) ?? "Any";
  skipTo(state, ";");
  take(state, ";");

  const descriptor = descriptorBase(
    ownerType ? "method" : "function",
    moduleName,
    ownerType,
    name,
    documentationTokens,
    source,
    filePath,
    priority
  );
  const docs = parseDocumentation(documentationTokens);
  descriptor.parameters = parameters.map((parameter) => ({
    ...parameter,
    description: docs.parameters.get(parameter.name)
  }));
  descriptor.isVariadic = parameters.some((parameter) => parameter.variadic);
  descriptor.returnType = returnType;
  descriptor.signature = `${name.text}(${parameters.map(formatParameter).join(", ")}): ${returnType}`;
  return descriptor;
}

function descriptorBase(kind, moduleName, ownerType, name, documentationTokens, source, filePath, priority) {
  const docs = parseDocumentation(documentationTokens);
  return {
    kind,
    module: moduleName,
    type: ownerType,
    name: name.text,
    start: name.start,
    end: name.end,
    declarationStart: documentationTokens[0]?.start ?? name.start,
    path: normalizePath(filePath),
    source,
    priority,
    documentation: docs.summary,
    realTimeSafe: docs.realTimeSafe,
    mayAllocate: docs.mayAllocate,
    physical: true
  };
}

function parseDocumentation(tokens) {
  const summary = [];
  const parameters = new Map();
  let realTimeSafe;
  let mayAllocate;
  let isWritable;
  for (const token of tokens) {
    const text = token.text.replace(/^\/\/\/\s?/u, "").trim();
    const parameter = /^@param\s+([\p{L}_][\p{L}\p{Nd}_]*)\s*(.*)$/u.exec(text);
    if (parameter) {
      parameters.set(parameter[1], parameter[2]);
      continue;
    }
    const status = /^Real-time:\s*(safe|unsafe|yes|no)\.\s*Allocation(?: during delivery)?:\s*(none|possible)\.?$/u.exec(text);
    if (status) {
      realTimeSafe = status[1] === "safe" || status[1] === "yes";
      mayAllocate = status[2] === "possible";
      continue;
    }
    const writable = /^Writable:\s*(yes|no)\.?$/u.exec(text);
    if (writable) {
      isWritable = writable[1] === "yes";
      continue;
    }
    if (text) {
      summary.push(text);
    }
  }
  return { summary: summary.join(" "), parameters, realTimeSafe, mayAllocate, isWritable };
}

function createInterfaceIndex(files, fallbackLanguage = language) {
  const parsed = files
    .map((file) => parseInterface(file.source, file.path, file.priority ?? 0))
    .filter((file) => file.moduleName);
  const modulesByName = new Map();
  const filesByPath = new Map();
  for (const file of parsed) {
    filesByPath.set(file.path, file);
    const existing = modulesByName.get(file.moduleName);
    if (!existing || file.priority > existing.priority) {
      modulesByName.set(file.moduleName, file);
    }
  }

  const physicalFunctions = new Map();
  const physicalTypes = new Map();
  const physicalConstructors = new Map();
  const physicalMembers = new Map();
  const physicalEvents = new Map();
  for (const module of modulesByName.values()) {
    for (const symbol of module.functions) {
      physicalFunctions.set(`${module.moduleName}.${symbol.name}`, symbol);
    }
    for (const event of module.events ?? []) {
      physicalEvents.set(`${module.moduleName}.${event.eventName ?? event.name}`, event);
      // Keep a second key for callers that already include the module in the
      // declaration name (for example core.game.update).
      physicalEvents.set(event.eventName ?? event.name, event);
    }
    for (const type of module.types) {
      physicalTypes.set(type.name, type);
      if (type.constructor) physicalConstructors.set(type.name, type.constructor);
      for (const member of type.members) {
        physicalMembers.set(`${type.name}.${member.name}`, member);
      }
    }
  }

  const fallbackFunctions = new Map((fallbackLanguage.nativeSymbols ?? []).map((symbol) => [
    `${symbol.module}.${symbol.name}`,
    { ...symbol, physical: false }
  ]));
  const fallbackTypes = new Map((fallbackLanguage.types ?? []).map((type) => [
    type.name,
    { ...type, module: moduleForType(type.name, modulesByName), physical: false }
  ]));
  const fallbackMembers = new Map((fallbackLanguage.typeMembers ?? []).map((member) => {
    const parsedMember = descriptorFromMetadata(member, moduleForType(member.type, modulesByName));
    return [`${member.type}.${member.name}`, parsedMember];
  }));
  const fallbackEvents = new Map((fallbackLanguage.eventSymbols ?? []).map((event) => ({
    ...event,
    kind: "event",
    eventName: event.name,
    module: event.module ?? (event.name.startsWith("runtime.") ? "runtime" : "core"),
    parameters: parseSignatureParameters(event.signature),
    returnType: "Void",
    canEmit: false,
    physical: false
  })).map((event) => [`${event.module}.${event.eventName}`, event]));

  return {
    modulesByName,
    filesByPath,
    getFunction(moduleName, name) {
      return physicalFunctions.get(`${moduleName}.${name}`) ?? fallbackFunctions.get(`${moduleName}.${name}`);
    },
    getFunctionByName(name) {
      const matches = allFunctions().filter((symbol) => symbol.name === name);
      return matches.length === 1 ? matches[0] : undefined;
    },
    getEvent(moduleName, name) {
      const key = `${moduleName}.${name}`;
      return physicalEvents.get(key) ?? physicalEvents.get(name) ?? fallbackEvents.get(key) ??
        [...fallbackEvents.values()].find((event) => event.eventName === name || event.name === name);
    },
    getEventByName(name) {
      const matches = allEvents().filter((event) => event.eventName === name || event.name === name);
      return matches.length === 1 ? matches[0] : undefined;
    },
    getType(name) {
      const physical = physicalTypes.get(name);
      const fallback = fallbackTypes.get(name);
      return physical ? {
        ...fallback,
        ...physical,
        kind: fallback?.kind ?? "native",
        documentation: physical.documentation || fallback?.documentation
      } : fallback;
    },
    getConstructor(typeName) {
      const physical = physicalConstructors.get(typeName);
      if (physical) return physical;
      return physicalTypes.get(typeName)?.constructor;
    },
    getMember(typeName, name) {
      const physical = physicalMembers.get(`${typeName}.${name}`);
      const fallback = fallbackMembers.get(`${typeName}.${name}`);
      return physical ? {
        ...fallback,
        ...physical,
        documentation: physical.documentation || fallback?.documentation,
        isWritable: physical.isWritable ?? fallback?.isWritable ?? false
      } : fallback;
    },
    getMembers(typeName) {
      const names = new Set();
      const result = [];
      for (const member of physicalMembers.values()) {
        if (member.type === typeName && !names.has(member.name)) {
          names.add(member.name);
          const fallback = fallbackMembers.get(`${typeName}.${member.name}`);
          result.push({
            ...fallback,
            ...member,
            documentation: member.documentation || fallback?.documentation,
            isWritable: member.isWritable ?? fallback?.isWritable ?? false
          });
        }
      }
      for (const member of fallbackMembers.values()) {
        if (member.type === typeName && !names.has(member.name)) {
          names.add(member.name);
          result.push(member);
        }
      }
      return result;
    },
    allFunctions,
    allTypes,
    allEvents
  };

  function allFunctions() {
    const result = new Map(fallbackFunctions);
    for (const [qualifiedName, symbol] of physicalFunctions) {
      result.set(qualifiedName, symbol);
    }
    return [...result.values()];
  }

  function allTypes() {
    const names = new Set([...fallbackTypes.keys(), ...physicalTypes.keys()]);
    return [...names].map((name) => {
      const physical = physicalTypes.get(name);
      const fallback = fallbackTypes.get(name);
      return physical ? {
        ...fallback,
        ...physical,
        kind: fallback?.kind ?? "native",
        documentation: physical.documentation || fallback?.documentation
      } : fallback;
    });
  }

  function allEvents() {
    const result = new Map(fallbackEvents);
    for (const [qualifiedName, event] of physicalEvents) {
      result.set(qualifiedName, event);
    }
    return [...result.values()];
  }
}

function descriptorFromMetadata(member, moduleName) {
  const parameters = Array.isArray(member.parameters)
    ? member.parameters
    : parseSignatureParameters(member.signature);
  return {
    ...member,
    module: member.module ?? moduleName,
    parameters,
    isVariadic: member.isVariadic ?? parameters.some((parameter) => parameter.variadic),
    physical: false
  };
}

function parseSignatureParameters(signature) {
  const parameterText = /^\w+\((.*)\):/u.exec(signature)?.[1]?.trim();
  if (!parameterText) {
    return [];
  }
  return parameterText.split(",").map((entry) => {
    const match =
      /^(ref\s+)?([\p{L}_][\p{L}\p{Nd}_]*)(\?)?:\s*([\p{L}_][\p{L}\p{Nd}_]*)(\?)?(\.\.\.)?$/u
        .exec(entry.trim());
    return match ? {
      name: match[2],
      optional: Boolean(match[3]),
      type: `${match[4]}${match[5] ? "?" : ""}`,
      variadic: Boolean(match[6]),
      reference: Boolean(match[1]),
      isReference: Boolean(match[1])
    } : { name: entry.trim(), type: "Any" };
  });
}

function parseInterfaceParameters(state, documentationTokens) {
  const parameters = [];
  const docs = parseDocumentation(documentationTokens);
  while (state.cursor < state.tokens.length && current(state)?.text !== ")") {
    const reference = Boolean(take(state, "ref"));
    const parameterName = takeIdentifier(state);
    if (!parameterName) {
      advance(state);
      continue;
    }
    const optional = Boolean(take(state, "?"));
    const hasColon = Boolean(take(state, ":"));
    const typeToken = hasColon ? takeIdentifier(state) : undefined;
    let type = typeToken?.text ?? "Any";
    if (take(state, "?")) type += "?";
    const variadic = Boolean(take(state, "..."));
    parameters.push({
      name: parameterName.text,
      type,
      optional,
      variadic,
      reference,
      isReference: reference,
      missingType: !hasColon,
      description: docs.parameters.get(parameterName.text)
    });
    if (!take(state, ",")) {
      break;
    }
  }
  return parameters;
}

function resolveInterfaceSymbol(source, offset, interfaceIndex, symbols, importedSymbols = new Map()) {
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const tokenIndex = tokens.findIndex((token) =>
    token.kind === "identifier" && token.start <= offset && offset <= token.end
  );
  if (tokenIndex < 0) {
    return undefined;
  }
  const token = tokens[tokenIndex];
  let descriptor;
  if (tokens[tokenIndex - 1]?.text === ".") {
    const qualifiedParts = [token.text];
    let cursor = tokenIndex - 1;
    while (cursor >= 1 && tokens[cursor]?.text === "." && tokens[cursor - 1]?.kind === "identifier") {
      qualifiedParts.unshift(tokens[cursor - 1].text);
      cursor -= 2;
    }
    const qualified = qualifiedParts.join(".");
    const qualifiedImport = importedSymbols.get(qualified);
    if (qualifiedImport?.module) {
      descriptor = interfaceIndex.getFunction(qualifiedImport.module, token.text) ??
        interfaceIndex.getEvent(qualifiedImport.module, qualifiedImport.name ?? token.text) ??
        interfaceIndex.getEventByName(qualifiedImport.name ?? token.text);
      if (!descriptor && qualifiedImport.kind === "native-type") {
        const constructor = interfaceIndex.getConstructor(qualifiedImport.name ?? token.text);
        if (constructor) descriptor = { ...constructor, name: token.text, kind: "constructor" };
      }
    }
    if (descriptor) {
      return descriptor.physical ? interfaceTarget(descriptor) : undefined;
    }
    const receiverType = inferReceiverType(source, token.start, symbols);
    descriptor = interfaceIndex.getMember(receiverType, token.text);
  } else if (tokens[tokenIndex + 1]?.text === "(") {
    const imported = importedSymbols.get(token.text);
    descriptor = imported?.module
      ? interfaceIndex.getFunction(imported.module, token.text)
      : interfaceIndex.getFunctionByName(token.text) ?? interfaceIndex.getEventByName(token.text);
    if (!descriptor) {
      const constructor = interfaceIndex.getConstructor?.(token.text);
      if (constructor) {
        descriptor = { ...constructor, name: token.text, kind: "constructor" };
      }
    }
  } else if (tokens[tokenIndex - 1]?.text === "on" || tokens[tokenIndex - 1]?.text === "emit" ||
      tokens[tokenIndex - 1]?.text === ".") {
    const qualified = tokens[tokenIndex - 2]?.text === "."
      ? `${tokens[tokenIndex - 3]?.text ?? ""}.${token.text}` : token.text;
    descriptor = interfaceIndex.getEventByName(qualified) ?? interfaceIndex.getEventByName(token.text);
  } else {
    const imported = importedSymbols.get(token.text);
    descriptor = imported?.module
      ? interfaceIndex.getFunction(imported.module, token.text)
      : interfaceIndex.getType(token.text);
  }
  return descriptor?.physical ? interfaceTarget(descriptor) : undefined;
}

function interfaceTarget(descriptor) {
  return {
    kind: `native-${descriptor.kind}`,
    path: descriptor.path,
    name: descriptor.name,
    start: descriptor.start,
    end: descriptor.end,
    source: descriptor.source,
    native: true
  };
}

function tokenizeInterface(source) {
  const tokens = [];
  const pattern = /\/\/\/[^\r\n]*|\/\/(?!\/)[^\r\n]*|\/\*[\s\S]*?\*\/|\.\.\.|[\p{L}_][\p{L}\p{Nd}_]*|[{}():;,?.<>]/gu;
  for (const match of source.matchAll(pattern)) {
    const text = match[0];
    const kind = text.startsWith("///") ? "documentation"
      : text.startsWith("//") || text.startsWith("/*") ? "comment"
        : IDENTIFIER.test(text) ? "identifier" : "punctuation";
    tokens.push({ kind, text, start: match.index, end: match.index + text.length });
  }
  return tokens;
}

function collectDocumentation(state) {
  while (["documentation", "comment"].includes(current(state)?.kind)) {
    const token = advance(state);
    if (token.kind === "documentation") {
      state.pendingDocumentation.push(token);
    }
  }
}

function formatParameter(parameter) {
  const reference = parameter.reference ?? parameter.isReference ?? false;
  const optional = parameter.optional ? "?" : "";
  const type = parameter.type ?? parameter.typeName ?? "Any";
  const variadic = parameter.variadic ? "..." : "";
  return `${reference ? "ref " : ""}${parameter.name}${optional}: ${type}${variadic}`;
}

function moduleForType(typeName, modulesByName) {
  for (const module of modulesByName.values()) {
    if (module.types.some((type) => type.name === typeName)) {
      return module.moduleName;
    }
  }
  return typeName === "Sprite" ? "core" : ["String", "List", "Map", "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap",
    "SortedSet", "SortedMap", "SlotMap", "Optional"].includes(typeName)
    ? "std"
    : undefined;
}

function current(state) {
  return state.tokens[state.cursor];
}

function advance(state) {
  return state.tokens[state.cursor++];
}

function take(state, text) {
  if (current(state)?.text !== text) {
    return undefined;
  }
  return advance(state);
}

function takeIdentifier(state) {
  return current(state)?.kind === "identifier" ? advance(state) : undefined;
}

/** A type as a signature writes it: a name, optional type arguments and a nullable suffix (List<Int>, Any?). */
function takeTypeName(state) {
  const name = takeIdentifier(state);
  if (!name) {
    return undefined;
  }
  let text = name.text;
  if (take(state, "<")) {
    const typeArguments = [];
    while (state.cursor < state.tokens.length && current(state)?.text !== ">") {
      const typeArgument = takeTypeName(state);
      if (!typeArgument) {
        advance(state);
        continue;
      }
      typeArguments.push(typeArgument);
      if (!take(state, ",")) {
        break;
      }
    }
    take(state, ">");
    text += `<${typeArguments.join(", ")}>`;
  }
  if (take(state, "?")) {
    text += "?";
  }
  return text;
}

function skipTo(state, text) {
  while (state.cursor < state.tokens.length && current(state)?.text !== text) {
    advance(state);
  }
}

function normalizePath(filePath) {
  return path.resolve(filePath);
}

module.exports = {
  createInterfaceIndex,
  descriptorFromMetadata,
  parseInterface,
  parseSignatureParameters,
  resolveInterfaceSymbol,
  tokenizeInterface
};
