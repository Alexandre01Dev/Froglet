"use strict";

const path = require("node:path");
const language = require("./generated-language");
const { tokenize } = require("./froglet-symbols");

const IDENTIFIER = /^[\p{L}_][\p{L}\p{Nd}_]*$/u;
const KEYWORDS = new Set([...Object.values(language.keywords).flat(), "class", "this"]);

function createModuleIndex(
  files,
  rootPath,
  nativeSymbols = language.nativeSymbols,
  projectManifest = undefined,
  featureManifests = projectManifest?.featureManifests ?? [],
  interfaceIndex = undefined
) {
  const normalizedRoot = normalizePath(rootPath);
  const manifestRegistry = new Map((featureManifests ?? [])
    .filter((manifest) => manifest && manifest.authorized !== false && typeof manifest.feature === "string")
    .map((manifest) => [manifest.feature, manifest]));
  const modules = files.map((file) => parseModule(file.source, file.path, normalizedRoot, manifestRegistry, projectManifest));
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
    projectManifest, interfaceIndex };
  for (const module of modules) {
    resolveTypeHierarchies(module, index);
  }
  // Resolve once more so a module parsed before its imported base/interface
  // observes the imported declaration's completed field and method hierarchy.
  for (const module of modules) {
    resolveTypeHierarchies(module, index);
  }
  index.diagnostics = [...collectModuleDiagnostics(index), ...(projectManifest?.diagnostics ?? [])];
  return index;
}

function parseModule(source, filePath, rootPath, manifestRegistry = new Map(), projectManifest = undefined) {
  const normalizedPath = normalizePath(filePath);
  const tokens = tokenize(source).filter((token) => token.kind !== "comment");
  const functions = [];
  const events = [];
  const eventHandlers = [];
  const emits = [];
  const imports = [];
  const includes = [];
  const uses = [];
  const annotations = [];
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
    if (token.text === "include") {
      const parsed = parseExtensionDeclaration(tokens, index, "include");
      includes.push(parsed.value);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "use") {
      const parsed = parseExtensionDeclaration(tokens, index, "use");
      uses.push(parsed.value);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "@") {
      const annotation = tokens[index + 1];
      if (annotation?.kind === "identifier") {
        annotations.push({ name: annotation.text, start: token.start, end: annotation.end });
        index += 2;
        if (tokens[index]?.text === "(") {
          const close = matchingCloseParenthesis(tokens, index);
          index = close >= 0 ? close + 1 : index + 1;
        }
        continue;
      }
    }
    if (token.text === "exclude") {
      const parsed = parseModulePathDeclaration(tokens, index);
      exclusions.push(parsed.value);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "event") {
      const parsed = parseEventContract(tokens, index, false, token.start);
      if (parsed.value) events.push(parsed.value);
      syntaxIssues.push(...parsed.issues);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "on") {
      const parsed = parseEventHandler(tokens, index);
      if (parsed.value) eventHandlers.push(parsed.value);
      syntaxIssues.push(...parsed.issues);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "emit") {
      const parsed = parseEmit(tokens, index);
      if (parsed.value) emits.push(parsed.value);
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
      if (tokens[index + 1]?.text === "event") {
        const parsed = parseEventContract(tokens, index + 1, true, token.start);
        if (parsed.value) events.push(parsed.value);
        syntaxIssues.push(...parsed.issues);
        index = parsed.nextIndex;
        continue;
      }
      if (["class", "struct", "interface"].includes(tokens[index + 1]?.text) ||
          tokens[index + 1]?.text === "abstract" && ["class", "struct"].includes(tokens[index + 2]?.text)) {
        if (tokens[index + 1].text === "interface") {
          const parsed = parseInterface(tokens, index + 1, true);
          if (parsed.value) classes.push(parsed.value);
          syntaxIssues.push(...parsed.issues);
          index = parsed.nextIndex;
          continue;
        }
        const classIndex = tokens[index + 1].text === "abstract" ? index + 2 : index + 1;
        const parsed = parseClass(tokens, classIndex, true, tokens[index + 1].text === "abstract",
          tokens[classIndex].text === "struct");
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
    if (token.text === "abstract" && ["class", "struct"].includes(tokens[index + 1]?.text)) {
      const parsed = parseClass(tokens, index + 1, false, true, tokens[index + 1].text === "struct");
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
      index = parsed.nextIndex;
      continue;
    }
    if (["class", "struct"].includes(token.text)) {
      const parsed = parseClass(tokens, index, false, false, token.text === "struct");
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
      index = parsed.nextIndex;
      continue;
    }
    if (token.text === "interface") {
      const parsed = parseInterface(tokens, index, false);
      if (parsed.value) {
        classes.push(parsed.value);
      }
      syntaxIssues.push(...parsed.issues);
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
  for (const event of events) {
    event.path = normalizedPath;
    event.source = source;
    event.moduleName = moduleName;
  }
  const featureIssues = validateFeatureUses(uses, manifestRegistry, projectManifest, moduleName, filePath, source);
  const activeManifests = uses.map((use) => manifestRegistry.get(use.moduleName))
    .filter((manifest) => manifest && !featureIssues.some((entry) => entry.feature === manifest.feature));
  const activeAnnotationNames = new Set(activeManifests.flatMap((manifest) =>
    (manifest.annotations ?? []).map((annotation) => typeof annotation === "string" ? annotation : annotation.name)
  ).filter(Boolean));
  const inactiveAnnotations = annotations.filter((annotation) => !activeAnnotationNames.has(annotation.name));
  return {
    path: normalizedPath,
    moduleName,
    source,
    tokens,
    functions,
    imports,
    events,
    eventHandlers,
    emits,
    classes,
    globals,
    syntaxIssues,
    executableTokens,
    exclusions,
    includes,
    uses,
    annotations,
    includeAliases: new Map(includes.filter((include) => include.alias)
      .map((include) => [include.alias, include.moduleName])),
    activeManifests,
    inactiveAnnotations,
    featureIssues
  };
}

function parseFeatureManifest(value) {
  if (!value || typeof value !== "object" || typeof value.feature !== "string") return undefined;
  return {
    feature: value.feature,
    authorized: value.authorized !== false,
    version: typeof value.version === "string" ? value.version : "",
    apiVersion: typeof value.apiVersion === "string" ? value.apiVersion : "",
    permissions: Array.isArray(value.permissions) ? value.permissions : [],
    requiredIncludes: Array.isArray(value.requiredIncludes)
      ? value.requiredIncludes : Array.isArray(value.requiredIncludeModules) ? value.requiredIncludeModules : [],
    incompatibleFeatures: Array.isArray(value.incompatibleFeatures) ? value.incompatibleFeatures : [],
    documentation: typeof value.documentation === "string" ? value.documentation : "",
    annotations: Array.isArray(value.annotations) ? value.annotations : [],
    syntaxExtensions: Array.isArray(value.syntaxExtensions) ? value.syntaxExtensions : [],
    diagnostics: Array.isArray(value.diagnostics) ? value.diagnostics : [],
    generators: Array.isArray(value.generators) ? value.generators : [],
    editorMetadata: value.editorMetadata ?? {},
    registrations: Array.isArray(value.registrations) ? value.registrations : []
  };
}

function validateFeatureUses(uses, registry, projectManifest, moduleName, filePath, source) {
  const issues = [];
  const authorizations = new Map((projectManifest?.featureAuthorizations ?? [])
    .map((entry) => [entry.feature, entry]));
  const seen = new Set();
  const active = [];
  for (const use of uses) {
    if (seen.has(use.moduleName)) {
      issues.push({ ...diagnostic(filePath, "FLET1606", use.start, use.end,
        "Feature '" + use.moduleName + "' is used more than once in this source module."), feature: use.moduleName });
      continue;
    }
    seen.add(use.moduleName);
    const manifest = registry.get(use.moduleName);
    if (!manifest) {
      issues.push({ ...diagnostic(filePath, "FLET1601", use.start, use.end,
        "Feature '" + use.moduleName + "' is not installed."), feature: use.moduleName });
      continue;
    }
    const authorization = authorizations.get(use.moduleName);
    if (!authorization) {
      issues.push({ ...diagnostic(filePath, "FLET1602", use.start, use.end,
        "Feature '" + use.moduleName + "' is not authorized by froglet.fletproj."), feature: use.moduleName });
      continue;
    }
    const requested = new Set(authorization.permissions ?? ["declarative"]);
    const required = (manifest.permissions ?? []).filter((permission) => permission !== "declarative");
    const missingPermission = required.find((permission) => !requested.has(permission));
    if (missingPermission) {
      issues.push({ ...diagnostic(filePath, "FLET1603", use.start, use.end,
        "Feature '" + use.moduleName + "' requires permission '" + missingPermission + "'."), feature: use.moduleName });
      continue;
    }
    const includes = new Set(projectManifest?.autoIncludes ?? []);
    const missingInclude = (manifest.requiredIncludes ?? []).find((include) =>
      !includes.has(include) && !source.includes("include " + include));
    if (missingInclude) {
      issues.push({ ...diagnostic(filePath, "FLET1604", use.start, use.end,
        "Feature '" + use.moduleName + "' requires include '" + missingInclude + "'."), feature: use.moduleName });
      continue;
    }
    const incompatible = active.find((other) =>
      (manifest.incompatibleFeatures ?? []).includes(other.feature) ||
      (other.incompatibleFeatures ?? []).includes(manifest.feature));
    if (incompatible) {
      issues.push({ ...diagnostic(filePath, "FLET1605", use.start, use.end,
        "Feature '" + use.moduleName + "' is incompatible with '" + incompatible.feature + "'."), feature: use.moduleName });
      continue;
    }
    active.push(manifest);
  }
  return issues;
}

function parseExtensionDeclaration(tokens, startIndex, kind) {
  const keyword = tokens[startIndex];
  const segments = [];
  let cursor = startIndex + 1;
  while (tokens[cursor]?.kind === "identifier") {
    segments.push(tokens[cursor++]);
    if (tokens[cursor]?.text !== ".") break;
    cursor++;
  }
  let alias;
  if (kind === "include" && tokens[cursor]?.text === "as" && tokens[cursor + 1]?.kind === "identifier") {
    alias = tokens[cursor + 1].text;
    cursor += 2;
  }
  if (tokens[cursor]?.text === ";") cursor++;
  return {
    value: {
      kind,
      moduleName: segments.map((segment) => segment.text).join("."),
      segments,
      alias,
      start: keyword.start,
      end: (alias ? tokens[cursor - 1] : segments.at(-1))?.end ?? keyword.end
    },
    nextIndex: Math.max(cursor, startIndex + 1)
  };
}

// Includes are deliberately kept separate from imports: a direct include makes
// every exported symbol available in the module, while an aliased include
// creates a qualified namespace-like receiver (for example `math.add()`).
function includedModuleSymbols(index, moduleName) {
  const symbols = [];
  for (const [qualifiedName, symbol] of index.nativeByPath ?? []) {
    if (symbol.module !== moduleName) continue;
    symbols.push({
      name: symbol.name,
      symbol,
      kind: "native",
      module: moduleName,
      qualifiedName
    });
  }
  for (const event of index.interfaceIndex?.allEvents?.() ?? []) {
    if (event.module !== moduleName) continue;
    const name = event.eventName ?? event.name;
    symbols.push({
      name,
      symbol: { ...event, importedEvent: true },
      kind: "native-event",
      module: moduleName,
      qualifiedName: `${moduleName}.${name}`
    });
  }
  // Physical .fleti native types are part of an included module too. Keep
  // their constructor descriptor attached so direct and aliased includes can
  // offer the same callable signature as a source class.
  for (const type of index.interfaceIndex?.allTypes?.() ?? []) {
    if (type.module !== moduleName || !type.name) continue;
    const constructor = type.constructor;
    const signature = constructor?.signature ?? `${type.name}(): ${type.name}`;
    symbols.push({
      name: type.name,
      symbol: {
        ...type,
        kind: "native-type",
        returnType: type.name,
        signature,
        constructor
      },
      kind: "native-type",
      module: moduleName,
      qualifiedName: `${moduleName}.${type.name}`
    });
  }
  const sourceModule = index.modulesByName.get(moduleName);
  if (sourceModule) {
    for (const fn of sourceModule.functions.filter((candidate) => candidate.exported)) {
      symbols.push({ name: fn.name, symbol: fn, kind: "source", module: moduleName,
        qualifiedName: `${moduleName}.${fn.name}`, sourceModule });
    }
    for (const event of (sourceModule.events ?? []).filter((candidate) => candidate.exported)) {
      symbols.push({ name: event.name, symbol: event, kind: "source-event", module: moduleName,
        qualifiedName: `${moduleName}.${event.name}`, sourceModule });
    }
    for (const type of (sourceModule.classes ?? []).filter((candidate) => candidate.exported)) {
      const parameters = type.constructor?.parameters ?? [];
      symbols.push({ name: type.name, symbol: {
        ...type,
        returnType: type.name,
        signature: `${type.name}(${parameters.map((parameter) => `${parameter.name}: ${parameter.typeName}`).join(", ")}): ${type.name}`
      }, kind: type.kind ?? "class", module: moduleName,
        qualifiedName: `${moduleName}.${type.name}`, sourceModule });
    }
  }
  const unique = new Map();
  for (const entry of symbols) {
    // Native interfaces can be present both physically and in fallback
    // metadata. Keep one descriptor per exported name.
    if (!unique.has(entry.name)) unique.set(entry.name, entry);
  }
  return [...unique.values()];
}

function expandInclude(index, include) {
  const symbols = includedModuleSymbols(index, include.moduleName);
  const nativeModules = index.interfaceIndex?.modulesByName;
  const hasNativeModule = nativeModules instanceof Map && nativeModules.has(include.moduleName);
  if (!symbols.length && !index.modulesByName.has(include.moduleName) && !hasNativeModule) {
    return { kind: "missingModule", moduleName: include.moduleName, symbols: [] };
  }
  return { kind: index.modulesByName.has(include.moduleName) ? "source" : "native", symbols };
}

function includedSymbolsForModule(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const direct = [];
  const aliases = [];
  for (const include of module?.includes ?? []) {
    const expanded = expandInclude(index, include);
    for (const entry of expanded.symbols ?? []) {
      if (include.alias) {
        aliases.push({ ...entry, alias: include.alias,
          qualifiedName: `${include.alias}.${entry.name}` });
      } else {
        direct.push(entry);
      }
    }
  }
  return { direct, aliases };
}

function getIncludedSymbols(index, modulePath) {
  return includedSymbolsForModule(index, modulePath);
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

function parseProjectManifest(source, filePath, registeredModules = new Set(), startupTargets = undefined) {
  const autoIncludes = [];
  const featureAuthorizations = [];
  const diagnostics = [];
  const seen = new Set();
  const seenFeatures = new Set();
  let startup;
  let offset = 0;
  for (const rawLine of source.split(/(?<=\n)/u)) {
    const line = rawLine.replace(/\r?\n$/u, "");
    const code = line.split("#", 1)[0].trim();
    if (code) {
      const match = /^include\s+([\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)*)\s*;?$/u.exec(code);
      const startupMatch = /^startup\s+([^\s;]+)\s+(root|function|event)(?:\s+([^\s;]+))?\s*;?$/u.exec(code);
      const featureMatch = /^feature\s+([\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)*)(?:\s+([\p{L}_][\p{L}\p{Nd}_]*(?:\s+[\p{L}_][\p{L}\p{Nd}_]*)*))?\s*;?$/u.exec(code);
      if (match) {
        if (seen.has(match[1])) {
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
      } else if (featureMatch || /^feature\b/u.test(code)) {
        const permissions = featureMatch ? (featureMatch[2] ?? "").split(/\s+/u).filter(Boolean) : [];
        const allowed = new Set(["declarative", "runtime", "compiler", "native"]);
        if (!featureMatch || permissions.some((permission) => !allowed.has(permission)) ||
            new Set(permissions).size !== permissions.length) {
          diagnostics.push(manifestDiagnostic(filePath, source, "FLET1507", offset, line.length,
            "Invalid project feature authorization declaration."));
        } else if (seenFeatures.has(featureMatch[1])) {
          diagnostics.push(manifestDiagnostic(filePath, source, "FLET1508", offset, line.length,
            "Duplicate project feature authorization '" + featureMatch[1] + "'."));
        } else {
          seenFeatures.add(featureMatch[1]);
          featureAuthorizations.push({ feature: featureMatch[1], permissions: ["declarative", ...permissions] });
        }
      } else if (startupMatch || /^startup\b/u.test(code)) {
        const startupValue = startupMatch
          ? parseStartupDeclaration(startupMatch, filePath, source, offset, line.length)
          : undefined;
        if (!startupValue) {
          diagnostics.push(manifestDiagnostic(filePath, source, "FLET1505", offset, line.length,
            "Invalid project startup declaration or unsafe startup file path."));
        } else if (startup) {
          diagnostics.push(manifestDiagnostic(filePath, source, "FLET1506", offset, line.length,
            "Only one project startup declaration is allowed."));
        } else {
          startup = startupValue;
        }
      } else {
        diagnostics.push(manifestDiagnostic(filePath, source, "FLET1501", offset, line.length,
          "Invalid project manifest declaration or module name."));
      }
    }
    offset += rawLine.length;
  }
  const manifest = { path: normalizePath(filePath), source, autoIncludes, featureAuthorizations, startup, diagnostics };
  if (startupTargets) {
    diagnostics.push(...validateStartupTarget(manifest, startupTargets));
  }
  return manifest;
}

function parseStartupDeclaration(match, filePath, source, start, length) {
  const relativePath = match[1].replaceAll("\\", "/");
  const segments = relativePath.split("/");
  if (!relativePath.toLowerCase().endsWith(".flet") || path.isAbsolute(relativePath) || /^[A-Za-z]:[\\/]/u.test(relativePath) ||
      segments.some((segment) => !segment || segment === "." || segment === "..")) {
    return undefined;
  }
  const kind = match[2];
  const targetName = match[3];
  if (kind === "root" && targetName) return undefined;
  if (kind === "function" && !targetName?.match(/^[\p{L}_][\p{L}\p{Nd}_]*$/u)) return undefined;
  if (kind === "event" && !targetName?.match(/^[\p{L}_][\p{L}\p{Nd}_]*(?:\.[\p{L}_][\p{L}\p{Nd}_]*)+$/u)) {
    return undefined;
  }
  return {
    path: relativePath,
    targetKind: kind,
    targetName: targetName ?? "",
    start,
    end: start + Math.max(1, length),
    manifestPath: normalizePath(filePath)
  };
}

/**
 * Validate a parsed startup target against files and interface declarations when available.
 * This remains optional so manifest parsing can be used by lightweight language-service tests.
 */
function validateStartupTarget(manifest, targets) {
  const startup = manifest?.startup;
  if (!startup || !targets) return [];
  const root = path.dirname(manifest.path);
  const targetPath = normalizePath(path.join(root, startup.path));
  const files = targets.files ?? [];
  const sourceFile = files.find((file) => normalizePath(file.path) === targetPath);
  if (!sourceFile) {
    return [manifestDiagnostic(manifest.path, manifest.source, "FLET1505", startup.start,
      startup.end - startup.start, `Startup file '${startup.path}' could not be found inside the project.`)];
  }
  if (startup.targetKind === "root") return [];
  const parsed = sourceFile.module ?? parseModule(sourceFile.source ?? "", sourceFile.path, root);
  if (startup.targetKind === "function") {
    if (!parsed.functions.some((entry) => entry.name === startup.targetName)) {
      return [manifestDiagnostic(manifest.path, manifest.source, "FLET1505", startup.start,
        startup.end - startup.start, `Startup function '${startup.targetName}' was not found in '${startup.path}'.`)];
    }
    return [];
  }
  const sourceEvents = (parsed.events ?? []).map((entry) => `${parsed.moduleName}.${entry.eventName ?? entry.name}`);
  const nativeEvents = targets.interfaceIndex?.allEvents?.().map((entry) =>
    entry.eventName ?? `${entry.module}.${entry.name}`) ?? [];
  if (!sourceEvents.includes(startup.targetName) && !nativeEvents.includes(startup.targetName)) {
    return [manifestDiagnostic(manifest.path, manifest.source, "FLET1505", startup.start,
      startup.end - startup.start, `Startup event '${startup.targetName}' was not found.`)];
  }
  return [];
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
  let isStatic = false;
  let overrideToken;
  while (["abstract", "override", "static"].includes(tokens[cursor]?.text)) {
    if (tokens[cursor].text === "abstract") {
      isAbstract = true;
    } else if (tokens[cursor].text === "override") {
      isOverride = true;
      overrideToken ??= tokens[cursor];
    } else {
      isStatic = true;
    }
    cursor++;
  }
  return tokens[cursor]?.text === "fun"
    ? { funIndex: cursor, isAbstract, isOverride, isStatic, overrideToken }
    : undefined;
}

function parseFunction(tokens, funIndex, exported, declarationStart, isAbstract = false, isOverride = false,
  overrideToken = undefined, isStatic = false) {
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
      isStatic,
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

function parseEventContract(tokens, eventIndex, exported, declarationStart) {
  const eventToken = tokens[eventIndex];
  const nameTokens = [];
  let cursor = eventIndex + 1;
  const firstName = tokens[cursor];
  if (firstName?.kind !== "identifier") {
    return { value: undefined, issues: [issue("FLET1262", eventToken, "An event name is required.")],
      nextIndex: skipTopLevelStatement(tokens, eventIndex + 1) };
  }
  nameTokens.push(firstName);
  cursor++;
  // Source contracts are local identifiers. Qualified names are reserved for
  // native .fleti declarations and for handler/emission sites.
  if (tokens[cursor]?.text !== "(") {
    return { value: undefined, issues: [issue("FLET1262", firstName, "An event contract requires parameters in parentheses.")],
      nextIndex: skipTopLevelStatement(tokens, cursor) };
  }
  const params = parseEventParameters(tokens, cursor);
  cursor = params.nextIndex;
  if (tokens[cursor]?.text === ")") cursor++;
  const endToken = tokens[cursor]?.text === ";" ? tokens[cursor] : nameTokens.at(-1);
  if (tokens[cursor]?.text === ";") cursor++;
  const name = nameTokens.map((part) => part.text).join(".");
  return {
    value: {
      name,
      eventName: name,
      shortName: nameTokens.at(-1).text,
      nameStart: nameTokens[0].start,
      nameEnd: nameTokens.at(-1).end,
      declarationStart,
      exported,
      isNative: false,
      canEmit: true,
      parameters: params.parameters,
      signature: `${name}(${params.parameters.map((parameter) => `${parameter.name}: ${parameter.typeName}`).join(", ")})`,
      start: eventToken.start,
      end: endToken?.end ?? nameTokens.at(-1).end
    },
    issues: params.issues,
    nextIndex: Math.max(cursor, eventIndex + 1)
  };
}

function parseEventParameters(tokens, openIndex) {
  const parameters = [];
  const issues = [];
  let cursor = openIndex + 1;
  while (cursor < tokens.length && tokens[cursor].text !== ")") {
    const nameToken = tokens[cursor];
    if (nameToken?.kind !== "identifier") {
      cursor++;
      continue;
    }
    cursor++;
    let typeName = "Any";
    let hasType = false;
    if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
      const parsedType = parseTypeName(tokens, cursor + 1);
      typeName = parsedType.name;
      cursor = parsedType.nextIndex;
      hasType = true;
    }
    if (!hasType) {
      issues.push(issue("FLET1261", nameToken, `Event parameter '${nameToken.text}' requires a type.`));
    }
    parameters.push({ name: nameToken.text, typeName, declaredType: hasType });
    if (tokens[cursor]?.text === ",") cursor++;
    else if (tokens[cursor]?.text !== ")") {
      while (cursor < tokens.length && ![",", ")"].includes(tokens[cursor].text)) cursor++;
      if (tokens[cursor]?.text === ",") cursor++;
    }
  }
  return { parameters, issues, nextIndex: cursor };
}

function parseEventHandler(tokens, onIndex) {
  const onToken = tokens[onIndex];
  let cursor = onIndex + 1;
  const nameTokens = [];
  while (tokens[cursor]?.kind === "identifier") {
    nameTokens.push(tokens[cursor]);
    cursor++;
    if (tokens[cursor]?.text !== ".") break;
    cursor++;
  }
  if (!nameTokens.length || tokens[cursor]?.text !== "(") {
    return { value: undefined, issues: [issue("FLET1262", onToken, "An event handler requires an event name and parameter list.")],
      nextIndex: skipTopLevelStatement(tokens, onIndex + 1) };
  }
  const params = parseHandlerParameters(tokens, cursor);
  cursor = params.nextIndex;
  if (tokens[cursor]?.text === ")") cursor++;
  const openBraceIndex = tokens[cursor]?.text === "{" ? cursor : -1;
  const closeBraceIndex = openBraceIndex >= 0 ? matchingCloseBrace(tokens, openBraceIndex) : -1;
  const name = nameTokens.map((part) => part.text).join(".");
  return {
    value: {
      name,
      eventName: name,
      shortName: nameTokens.at(-1).text,
      nameStart: nameTokens[0].start,
      nameEnd: nameTokens.at(-1).end,
      start: onToken.start,
      end: closeBraceIndex >= 0 ? tokens[closeBraceIndex].end : nameTokens.at(-1).end,
      parameters: params.parameters,
      bodyStart: openBraceIndex >= 0 ? tokens[openBraceIndex].end : nameTokens.at(-1).end,
      bodyEnd: closeBraceIndex >= 0 ? tokens[closeBraceIndex].start : nameTokens.at(-1).end,
      hasBody: openBraceIndex >= 0
    },
    issues: [],
    nextIndex: closeBraceIndex >= 0 ? closeBraceIndex + 1 : Math.max(cursor, onIndex + 1)
  };
}

function parseHandlerParameters(tokens, openIndex) {
  const parameters = [];
  let cursor = openIndex + 1;
  while (cursor < tokens.length && tokens[cursor].text !== ")") {
    const nameToken = tokens[cursor];
    if (nameToken?.kind !== "identifier") {
      cursor++;
      continue;
    }
    cursor++;
    let typeName;
    let explicitType = false;
    if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
      const parsedType = parseTypeName(tokens, cursor + 1);
      typeName = parsedType.name;
      cursor = parsedType.nextIndex;
      explicitType = true;
    }
    parameters.push({ name: nameToken.text, typeName: typeName ?? "Any", explicitType });
    if (tokens[cursor]?.text === ",") cursor++;
    else if (tokens[cursor]?.text !== ")") {
      while (cursor < tokens.length && ![",", ")"].includes(tokens[cursor].text)) cursor++;
      if (tokens[cursor]?.text === ",") cursor++;
    }
  }
  return { parameters, nextIndex: cursor };
}

function parseEmit(tokens, emitIndex) {
  const emitToken = tokens[emitIndex];
  let cursor = emitIndex + 1;
  const nameTokens = [];
  while (tokens[cursor]?.kind === "identifier") {
    nameTokens.push(tokens[cursor++]);
    if (tokens[cursor]?.text !== ".") break;
    cursor++;
  }
  const openIndex = cursor;
  const closeIndex = openIndex >= 0 && tokens[openIndex]?.text === "(" ? matchingCloseParenthesis(tokens, openIndex) : -1;
  const end = closeIndex >= 0 ? tokens[closeIndex] : nameTokens.at(-1) ?? emitToken;
  if (closeIndex >= 0 && tokens[closeIndex + 1]?.text === ";") cursor = closeIndex + 2;
  else cursor = closeIndex >= 0 ? closeIndex + 1 : skipTopLevelStatement(tokens, emitIndex + 1);
  return {
    value: {
      name: nameTokens.map((part) => part.text).join("."),
      eventName: nameTokens.map((part) => part.text).join("."),
      nameStart: nameTokens[0]?.start ?? emitToken.start,
      nameEnd: nameTokens.at(-1)?.end ?? emitToken.end,
      start: emitToken.start,
      end: end.end,
      argumentTokens: closeIndex >= 0 ? tokens.slice(openIndex + 1, closeIndex) : []
    },
    nextIndex: Math.max(cursor, emitIndex + 1)
  };
}

function parseClass(tokens, classIndex, exported, isAbstract = false, isStruct = false) {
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
    const parsedBase = parseTypeName(tokens, cursor + 1);
    if (parsedBase.nextIndex > cursor + 1) {
      baseType = parsedBase.name;
      cursor = parsedBase.nextIndex;
    }
  }
  if (tokens[cursor]?.text === ":") {
    cursor++;
    while (tokens[cursor]?.kind === "identifier") {
      const parsedInterface = parseTypeName(tokens, cursor);
      interfaceTypes.push(parsedInterface.name);
      interfaceTypeTokens.push(tokens[cursor]);
      cursor = parsedInterface.nextIndex;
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
  if (isStruct && (isAbstract || baseType)) {
    issues.push(issue("FLET1436", baseTypeToken ?? keyword,
      "A struct cannot be abstract or extend a base class."));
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
    if ((["var", "const", "private", "readonly", "static"].includes(token.text) &&
        !(token.text === "static" && ["fun", "abstract", "override"].includes(tokens[cursor + 1]?.text))) ||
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
        methodDeclaration.isAbstract, methodDeclaration.isOverride, methodDeclaration.overrideToken,
        methodDeclaration.isStatic);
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
  if (baseType === "Error" && constructors.length === 0) {
    const parameters = fields.map((field) => ({ name: field.name, typeName: field.typeName, isReference: false }));
    constructors.push({
      name: nameToken.text,
      keywordStart: nameToken.start,
      keywordEnd: nameToken.end,
      parameters,
      signature: `${nameToken.text}(${parameters.map((parameter) =>
        `${parameter.name}: ${parameter.typeName}`).join(", ")}): ${nameToken.text}`,
      bodyStart: nameToken.end,
      bodyEnd: nameToken.end,
      implicit: true
    });
  }
  return {
    value: {
      name: nameToken.text,
      kind: isStruct ? "struct" : "class",
      isStruct,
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

function parseInterface(tokens, interfaceIndex, exported = false) {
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
      exported,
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
  const firstType = parseTypeName(tokens, cursor);
  if (firstType.nextIndex > cursor && tokens[firstType.nextIndex]?.kind === "identifier" &&
      declarationBoundary(tokens[firstType.nextIndex + 1])) {
    typeName = firstType.name;
    nameToken = tokens[firstType.nextIndex];
    cursor = firstType.nextIndex + 1;
  } else {
    cursor++;
    if (tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
      const typeReference = parseTypeName(tokens, cursor + 1);
      typeName = typeReference.name;
      cursor = typeReference.nextIndex;
    }
  }
  if (typeName === "Any") {
    issues.push(issue("FLET1305", nameToken, "Exported globals must have an explicit type."));
  }
  const nextIndex = tokens[cursor]?.text === "=" ? skipTopLevelStatement(tokens, cursor) : cursor;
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
  while (tokens[cursor]?.text === "." && tokens[cursor + 1]?.kind === "identifier") {
    name += `.${tokens[cursor + 1].text}`;
    cursor += 2;
  }
  if (tokens[cursor]?.text === "<") {
    name += "<";
    cursor++;
    let firstArgument = true;
    while (cursor < tokens.length && tokens[cursor].text !== ">") {
      const argument = parseTypeName(tokens, cursor);
      if (argument.nextIndex <= cursor) break;
      if (!firstArgument) name += ", ";
      name += argument.name;
      firstArgument = false;
      cursor = argument.nextIndex;
      if (tokens[cursor]?.text === ",") {
        cursor++;
      } else {
        break;
      }
    }
    if (tokens[cursor]?.text === ">") {
      name += ">";
      cursor++;
    }
  }
  if (tokens[cursor]?.text === "?") {
    name += "?";
    cursor++;
  }
  return { name, nextIndex: cursor };
}

function parseClassField(tokens, startIndex, classEndIndex) {
  const issues = [];
  const firstToken = tokens[startIndex];
  let cursor = startIndex;
  let privateToken;
  let readonlyToken;
  let staticToken;
  while (["private", "readonly", "static"].includes(tokens[cursor]?.text)) {
    if (tokens[cursor].text === "private") privateToken ??= tokens[cursor];
    if (tokens[cursor].text === "readonly") readonlyToken ??= tokens[cursor];
    if (tokens[cursor].text === "static") staticToken ??= tokens[cursor];
    cursor++;
  }
  const modifier = ["var", "const"].includes(tokens[cursor]?.text) ? tokens[cursor++] : undefined;
  const firstIdentifier = tokens[cursor];
  const firstType = parseTypeName(tokens, cursor);
  const typeFirst = firstType.nextIndex > cursor && tokens[firstType.nextIndex]?.kind === "identifier" &&
    fieldDeclarationBoundary(tokens[firstType.nextIndex + 1]);
  const nameToken = typeFirst ? tokens[firstType.nextIndex] : firstIdentifier;
  if (nameToken?.kind !== "identifier") {
    return {
      value: undefined,
      issues: [issue("FLET1401", firstToken, "Invalid class field declaration.")],
      nextIndex: skipClassMember(tokens, startIndex + 1, classEndIndex)
    };
  }
  cursor = typeFirst ? firstType.nextIndex + 1 : cursor + 1;
  let typeName = typeFirst ? firstType.name : "Any";
  let annotatedNameFirst = false;
  if (!typeFirst && tokens[cursor]?.text === ":" && tokens[cursor + 1]?.kind === "identifier") {
    const typeReference = parseTypeName(tokens, cursor + 1);
    typeName = typeReference.name;
    annotatedNameFirst = true;
    cursor = typeReference.nextIndex;
  }
  const equalsToken = tokens[cursor];
  const hasInitializer = equalsToken?.text === "=";
  if (hasInitializer) {
    cursor++;
  }
  const initializerStart = cursor;
  while (cursor < classEndIndex && tokens[cursor].text !== ";") {
    if (cursor > initializerStart &&
        (["var", "const", "private", "readonly", "static", "fun", "init"].includes(tokens[cursor].text) ||
        isTypeFirstFieldStart(tokens, cursor))) {
      break;
    }
    cursor++;
  }
  const initializerTokens = hasInitializer ? tokens.slice(initializerStart, cursor) : [];
  if (hasInitializer && (initializerTokens.length !== 1 || !isLiteralToken(initializerTokens[0]))) {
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
  const isStatic = Boolean(staticToken);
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
      isStatic,
      readOnly: isConstant || isReadonly,
      declarationLayout: typeFirst
        ? modifier ? `${modifier.text}-type-first` : "type-first"
        : annotatedNameFirst ? "name-first-annotated" : "name-first",
      signature: `${isStatic ? "static " : ""}${signatureModifiers ? `${signatureModifiers} ` : ""}${nameToken.text}: ${typeName}`,
      initializerStart: initializerTokens[0]?.start,
      initializerEnd: initializerTokens.at(-1)?.end
    },
    issues,
    nextIndex: Math.max(cursor, startIndex + 2)
  };
}

function isTypeFirstFieldStart(tokens, index) {
  const type = parseTypeName(tokens, index);
  return type.nextIndex > index && tokens[type.nextIndex]?.kind === "identifier" &&
    fieldDeclarationBoundary(tokens[type.nextIndex + 1]);
}

function fieldDeclarationBoundary(token) {
  return !token || token.text === "=" || token.text === ";" || token.text === "}" ||
    token.kind === "identifier" && /^[A-Z]/u.test(token.text);
}

function isDeclarationIdentifier(tokens, index) {
  const previous = tokens[index - 1]?.text;
  const next = tokens[index + 1]?.text;
  if (["var", "const", "ref", "private", "readonly", "static"].includes(previous)) return true;
  if (previous === "in" && tokens[index - 2]?.text === "(") return true;
  if (["=", ";", ",", ")"].includes(next) && tokens[index - 1]?.kind === "identifier" &&
      !["as", "return", "new"].includes(previous)) {
    return true;
  }
  if (previous === "(" || previous === "," || next === ":") {
    let cursor = index - 1;
    let depth = 0;
    while (cursor >= 0) {
      const text = tokens[cursor]?.text;
      if (text === ")") depth++;
      if (text === "(") {
        if (depth === 0) {
          const owner = tokens[cursor - 1]?.text;
          const keyword = tokens[cursor - 2]?.text;
          return ["fun", "on", "init", "catch", "event", "for"].includes(owner) ||
            ["fun", "on", "init", "catch", "event", "for"].includes(keyword);
        }
        depth--;
      }
      cursor--;
    }
  }
  return false;
}

function declarationBoundary(token) {
  return !token || token.text === "=" || token.text === ";" || token.text === "}" ||
    token.kind === "identifier" && (/^[A-Z]/u.test(token.text) ||
      ["fun", "on", "var", "const", "class", "abstract", "interface", "export", "import", "include", "use", "exclude"]
        .includes(token.text));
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
    } else if (scopes.length > 1 && ["import", "include", "use", "exclude", "export"].includes(token.text)) {
      issues.push(issue("FLET1309", token, "Import, include, use, exclude, and export declarations must be at module scope."));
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

function isSourceTypeSymbol(symbol) {
  return Boolean(symbol && ["class", "struct", "interface"].includes(symbol.kind));
}

function isNativeTypeSymbol(symbol) {
  return Boolean(symbol && (symbol.kind === "native-type" ||
    symbol.kind === "type" && symbol.physical === true));
}

function typeConstructorSignature(symbol, name = symbol?.name) {
  return symbol?.constructor?.signature ?? `${name}(): ${name}`;
}

function resolveTypeDefinition(index, module, typeName) {
  if (!typeName || !module) return undefined;
  const local = module.classes.find((candidate) => candidate.name === typeName);
  if (local) return { module, definition: local };
  const importedSymbols = getImportedSymbols(index, module.path);
  const imported = importedSymbols.get(typeName) ?? [...importedSymbols.values()].find((candidate) =>
    isSourceTypeSymbol(candidate) && `${candidate.module}.${candidate.name}` === typeName);
  if (imported && isSourceTypeSymbol(imported)) {
    const owner = index.modulesByPath.get(normalizePath(imported.sourcePath ?? ""));
    const importedLeaf = imported.name?.split(".").at(-1) ?? imported.name;
    const definition = owner?.classes.find((candidate) => candidate.name === importedLeaf);
    if (definition) return { module: owner, definition };
  }
  const alias = getIncludedSymbols(index, module.path).aliases.find((entry) =>
    entry.qualifiedName === typeName && isSourceTypeSymbol(entry.symbol));
  if (alias) {
    const owner = alias.sourceModule ?? index.modulesByPath.get(normalizePath(alias.symbol.sourcePath ?? ""));
    const definition = owner?.classes.find((candidate) => candidate.name === alias.name);
    if (definition) return { module: owner, definition };
  }
  return undefined;
}

function resolveTypeHierarchies(module, index) {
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
    if (!definition.declaredFields) {
      definition.declaredFields = definition.fields ?? [];
      definition.declaredMethods = definition.methods ?? [];
      definition.hierarchyIssues = [];
      definition.hierarchyResolved = false;
    }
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
      const resolvedReference = resolveTypeDefinition(index, module, definition.baseType);
      const resolved = resolvedReference?.definition ?? types.get(definition.baseType);
      if (definition.baseType === "Error") {
        // Error is a compiler-provided extensible base class, not a source declaration.
      } else if (!resolved) {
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
    for (let interfaceIndex = 0; interfaceIndex < definition.interfaceTypes.length; interfaceIndex++) {
      const name = definition.interfaceTypes[interfaceIndex];
      const token = definition.interfaceTypeTokens[interfaceIndex];
      const resolvedReference = resolveTypeDefinition(index, module, name);
      const resolved = resolvedReference?.definition ?? types.get(name);
      if (name === "Disposable") {
        // Disposable is a compiler-provided contract rather than a source interface declaration.
      } else if (!resolved) {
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
    collectRequiredFieldInitializationDiagnostics(module, classDefinition, diagnostics);
    if (!classDefinition.isInterface) {
      collectClassValueMethodDiagnostics(module, classDefinition, diagnostics);
    }
    for (const method of classDefinition.declaredMethods) {
      if (method.isStatic && (method.isAbstract || method.isOverride)) {
        diagnostics.push(diagnostic(module.path, "FLET1437", method.declarationStart, method.nameEnd,
          "A static method cannot be abstract or override an instance method."));
      }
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

function collectRequiredFieldInitializationDiagnostics(module, classDefinition, diagnostics) {
  if (classDefinition.isInterface) return;
  if (classDefinition.baseType === "Error" && classDefinition.constructor?.implicit) return;
  const constructor = classDefinition.constructor;
  for (const field of classDefinition.fields) {
    if (field.initializerStart !== undefined || isDefaultableFieldType(field.typeName, module, new Set())) {
      continue;
    }
    if (constructor && constructorAssignsField(module.source, constructor, field.name)) {
      continue;
    }
    diagnostics.push(diagnostic(module.path, "FLET1234", field.nameStart, field.nameEnd,
      `Field '${classDefinition.name}.${field.name}' requires an initializer or assignment through this.${field.name} in init().`));
  }
}

function isDefaultableFieldType(typeName, module, visiting) {
  if (!typeName || typeName.endsWith("?")) return true;
  const base = typeName.replace(/<.*>$/u, "");
  if (["Bool", "List", "Map", "Set", "Deque", "PriorityQueue", "PersistentList", "PersistentMap", "SortedSet",
    "SortedMap", "SlotMap"].includes(base) ||
    isNumericTypeName(base)) {
    return true;
  }
  const target = module.classes.find((candidate) => candidate.name === base);
  if (!target || target.isInterface || target.isAbstract || visiting.has(base)) return false;
  if (target.constructor?.parameters.length) return false;
  const next = new Set(visiting);
  next.add(base);
  return target.fields.every((field) => field.initializerStart !== undefined ||
    constructorAssignsField(module.source, target.constructor, field.name) ||
    isDefaultableFieldType(field.typeName, module, next));
}

function isNumericTypeName(typeName) {
  return language.types.some((type) => type.name === typeName && type.category === "numeric");
}

function constructorAssignsField(source, constructor, fieldName) {
  if (!constructor) return false;
  const body = source.slice(constructor.bodyStart, constructor.bodyEnd);
  return new RegExp(`\\bthis\\s*\\.\\s*${escapeRegularExpression(fieldName)}\\s*=`, "u").test(body);
}

function escapeRegularExpression(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/gu, "\\$&");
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
  if (!actual) return false;
  if (expectedType === "Error") {
    const visited = new Set();
    let current = actual;
    while (current && !visited.has(current)) {
      if (current.baseType === "Error") return true;
      visited.add(current);
      current = current.baseClass;
    }
    return false;
  }
  if (!expected) return false;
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

function collectStaticMemberDiagnostics(module, diagnostics) {
  const types = new Map(module.classes.map((definition) => [definition.name, definition]));
  for (let index = 0; index + 2 < module.tokens.length; index++) {
    const receiver = module.tokens[index];
    if (receiver.kind !== "identifier" || module.tokens[index + 1].text !== "." ||
        module.tokens[index + 2].kind !== "identifier") continue;
    const definition = types.get(receiver.text) ?? inferReceiverClass(module, index);
    if (!definition) continue;
    const memberToken = module.tokens[index + 2];
    const member = [...definition.resolvedFields, ...definition.resolvedMethods]
      .find((candidate) => candidate.name === memberToken.text);
    const typeQualified = types.has(receiver.text);
    if (typeQualified && (!member || !member.isStatic) || !typeQualified && member?.isStatic) {
      diagnostics.push(diagnostic(module.path, "FLET1438", memberToken.start, memberToken.end,
        `Type '${definition.name}' does not expose static member '${memberToken.text}'.`));
    }
  }
}

function collectModuleDiagnostics(index) {
  const diagnostics = [];
  const importedModulePaths = new Set();

  for (const module of index.modules) {
    diagnostics.push(...module.syntaxIssues.map((entry) => ({ ...entry, path: module.path })));
    diagnostics.push(...(module.featureIssues ?? []));
    diagnostics.push(...module.inactiveAnnotations.map((annotation) => diagnostic(
      module.path,
      "EXTENSION_ANNOTATION_INACTIVE",
      annotation.start,
      annotation.end,
      `Annotation '@${annotation.name}' is not declared by an active authorized feature manifest.`
    )));
    for (const classDefinition of module.classes) {
      if (classDefinition.isAbstract || !classDefinition.interfaceTypes.includes("Disposable")) continue;
      const dispose = classDefinition.resolvedMethods.find((method) => method.name === "dispose");
      if (!dispose || dispose.parameters.length !== 0) {
        diagnostics.push(diagnostic(module.path, "FLET1435", classDefinition.nameStart, classDefinition.nameEnd,
          `Disposable class '${classDefinition.name}' must implement dispose() with no parameters.`));
      }
    }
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
      ...(module.events ?? []).filter((candidate) => candidate.exported),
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
      ...(module.events ?? []).map((event) => event.name),
      ...module.globals.map((global) => global.name)
    ]);
    for (const classDefinition of module.classes) {
      localNames.add(classDefinition.name);
    }
    const importedNames = new Set();
    const includeAliases = new Set();
    const sourceTypesByName = new Map();
    const reportedSourceTypeCollisions = new Set();
    const recordSourceTypes = (entries, sourceModule, declaration) => {
      for (const entry of entries ?? []) {
        const symbol = entry.symbol ?? entry;
        if (!isSourceTypeSymbol(symbol)) continue;
        const name = symbol.name ?? entry.name;
        const owner = sourceModule ?? entry.sourceModule;
        const identity = `${owner?.path ?? owner?.moduleName ?? ""}:${name}`;
        const existing = sourceTypesByName.get(name);
        if (existing && existing.identity !== identity) {
          const collisionKey = `${name}:${identity}`;
          if (!reportedSourceTypeCollisions.has(collisionKey)) {
            diagnostics.push(diagnostic(module.path, "FLET1310", declaration.start, declaration.end,
              `Source type '${name}' conflicts with another imported source type of the same declared name.`));
            reportedSourceTypeCollisions.add(collisionKey);
          }
        } else if (!existing) {
          sourceTypesByName.set(name, { identity });
        }
      }
    };
    for (const include of module.includes ?? []) {
      const resolution = expandInclude(index, include);
      if (resolution.kind === "missingModule") {
        diagnostics.push(diagnostic(module.path, "FLET1302", include.start, include.end,
          `Module '${include.moduleName}' could not be found.`));
        continue;
      }
      if (include.alias) {
        if (includeAliases.has(include.alias) || localNames.has(include.alias) || importedNames.has(include.alias)) {
          diagnostics.push(diagnostic(module.path, "FLET1308", include.start, include.end,
            `Include alias '${include.alias}' conflicts with another module-scope name.`));
        }
        includeAliases.add(include.alias);
        importedNames.add(include.alias);
        if (resolution.kind === "source") {
          recordSourceTypes(resolution.symbols, resolution.module, include);
        }
        continue;
      }
      if (resolution.kind === "source") {
        recordSourceTypes(resolution.symbols, resolution.module, include);
      }
      for (const imported of resolution.symbols ?? []) {
        if (importedNames.has(imported.name) || localNames.has(imported.name)) {
          diagnostics.push(diagnostic(module.path, "FLET1308", include.start, include.end,
            `Included name '${imported.name}' conflicts with another module-scope name.`));
        }
        importedNames.add(imported.name);
      }
    }
    // An include alias is a module-wide namespace, not a value that can be
    // shadowed by a local/ref variable or parameter.
    for (const include of module.includes ?? []) {
      if (!include.alias) continue;
      const reported = new Set();
      for (let tokenIndex = 0; tokenIndex < module.tokens.length; tokenIndex++) {
        const token = module.tokens[tokenIndex];
        if (token.text !== include.alias ||
            token.start >= include.start && token.end <= include.end ||
            !isDeclarationIdentifier(module.tokens, tokenIndex)) continue;
        if (reported.has(token.start)) continue;
        reported.add(token.start);
        diagnostics.push(diagnostic(module.path, "FLET1308", token.start, token.end,
          `Declaration '${include.alias}' conflicts with include alias '${include.alias}'.`));
      }
    }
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
        if (resolution.kind === "source") {
          recordSourceTypes([imported], resolution.module, importDeclaration);
        }
        const isSourceType = resolution.kind === "source" && isSourceTypeSymbol(imported.symbol);
        if (localNames.has(imported.name) || importedNames.has(imported.name) && !isSourceType) {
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
    collectStaticMemberDiagnostics(module, diagnostics);
    collectEventDiagnostics(index, module, diagnostics);
    collectUndefinedCallDiagnostics(index, module, diagnostics);
  }

  for (const modulePath of importedModulePaths) {
    const module = index.modulesByPath.get(modulePath);
    for (const declaration of [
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
    if (module?.executableTokens.length || module?.eventHandlers?.length || module?.emits?.length) {
      const token = module.executableTokens[0];
      const fallbackToken = token ?? module.eventHandlers[0] ?? module.emits[0];
      diagnostics.push(diagnostic(module.path, "FLET1307", fallbackToken.start, fallbackToken.end,
        "Imported modules may contain only imports, exclusions, event contracts, and function declarations."));
    }
  }
  diagnostics.push(...findCycleDiagnostics(index));
  return diagnostics;
}

function collectEventDiagnostics(index, module, diagnostics) {
  const seen = new Map();
  for (const event of module.events ?? []) {
    const previous = seen.get(event.name);
    if (previous) {
      diagnostics.push(diagnostic(module.path, "FLET1260", event.nameStart, event.nameEnd,
        `Event contract '${event.name}' is declared more than once.`));
    } else {
      seen.set(event.name, event);
    }
  }

  const available = getAvailableEvents(index, module.path);
  for (const handler of module.eventHandlers ?? []) {
    const event = available.get(handler.name) ?? available.get(handler.shortName);
    if (!event) {
      diagnostics.push(diagnostic(module.path, "FLET1262", handler.nameStart, handler.nameEnd,
        `Event '${handler.name}' is not available in this module.`));
      continue;
    }
    const expected = event.parameters ?? [];
    if (handler.parameters.length !== expected.length) {
      diagnostics.push(diagnostic(module.path, "FLET1263", handler.nameStart, handler.nameEnd,
        `Event '${handler.name}' expects ${expected.length} parameter${expected.length === 1 ? "" : "s"}, ` +
        `but the handler declares ${handler.parameters.length}.`));
    }
    for (let parameterIndex = 0; parameterIndex < Math.min(handler.parameters.length, expected.length); parameterIndex++) {
      const actual = handler.parameters[parameterIndex];
      const expectedType = expected[parameterIndex].typeName ?? expected[parameterIndex].type ?? "Any";
      if (actual.explicitType && !isEventTypeCompatible(actual.typeName, expectedType, module)) {
        diagnostics.push(diagnostic(module.path, "FLET1264", handler.nameStart, handler.nameEnd,
          `Event handler parameter '${actual.name}' must have type ${expectedType}.`));
      }
    }
    if (handler.hasBody && handlerReturnsValue(module, handler)) {
      diagnostics.push(diagnostic(module.path, "FLET1266", handler.nameStart, handler.nameEnd,
        `Event handler '${handler.name}' cannot return a value.`));
    }
  }
  for (const emission of module.emits ?? []) {
    const event = available.get(emission.name) ?? available.get(emission.eventName);
    if (!event) {
      diagnostics.push(diagnostic(module.path, "FLET1262", emission.nameStart, emission.nameEnd,
        `Event '${emission.name}' is not available in this module.`));
      continue;
    }
    if (event.isNative || event.native || event.canEmit === false) {
      diagnostics.push(diagnostic(module.path, "FLET1265", emission.nameStart, emission.nameEnd,
        `Native event '${emission.name}' cannot be emitted by Froglet code.`));
    } else if (event.declaringModule && event.declaringModule !== module.moduleName) {
      diagnostics.push(diagnostic(module.path, "FLET1267", emission.nameStart, emission.nameEnd,
        `Event '${emission.name}' can only be emitted by its declaring module.`));
    }
    const argumentCount = splitEventArguments(emission.argumentTokens ?? []).length;
    const expectedCount = (event.parameters ?? []).length;
    if (argumentCount !== expectedCount) {
      diagnostics.push(diagnostic(module.path, "FLET1263", emission.nameStart, emission.nameEnd,
        `Event '${emission.name}' expects ${expectedCount} argument${expectedCount === 1 ? "" : "s"}, ` +
        `but ${argumentCount} were provided.`));
    }
    const argumentsList = splitEventArguments(emission.argumentTokens ?? []);
    for (let argumentIndex = 0; argumentIndex < Math.min(argumentsList.length, expectedCount); argumentIndex++) {
      const actualType = inferStaticArgumentType(argumentsList[argumentIndex], module);
      const expectedType = event.parameters[argumentIndex].typeName ?? event.parameters[argumentIndex].type ?? "Any";
      if (actualType !== "Any" && !isEventTypeCompatible(actualType, expectedType, module)) {
        diagnostics.push(diagnostic(module.path, "FLET1216", emission.nameStart, emission.nameEnd,
          `Event '${emission.name}' argument ${argumentIndex + 1} expects ${expectedType}, found ${actualType}.`));
      }
    }
  }
}

function getAvailableEvents(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const events = new Map();
  const add = (event, name = event.eventName ?? event.name) => {
    if (!name || events.has(name)) return;
    events.set(name, event);
  };
  for (const event of module?.events ?? []) {
    add({ ...event, declaringModule: module.moduleName }, event.name);
  }
  for (const importDeclaration of module?.imports ?? []) {
    const resolution = expandImport(index, importDeclaration);
    for (const imported of resolution.symbols ?? []) {
      const symbol = imported.symbol;
      if (symbol?.kind === "event" || symbol?.eventName) {
        add({ ...symbol, importedEvent: true,
          declaringModule: resolution.module?.moduleName ?? symbol.declaringModule }, imported.name);
      }
    }
  }
  const included = includedSymbolsForModule(index, module?.path);
  for (const entry of included.direct) {
    if (entry.kind !== "native-event" && entry.kind !== "source-event") continue;
    const symbol = entry.symbol;
    add({ ...symbol, importedEvent: true,
      declaringModule: entry.sourceModule?.moduleName ?? entry.module }, entry.name);
  }
  for (const entry of included.aliases) {
    if (entry.kind !== "native-event" && entry.kind !== "source-event") continue;
    const symbol = entry.symbol;
    const canonicalName = symbol.eventName ?? symbol.name ?? entry.name;
    add({ ...symbol, eventName: `${entry.alias}.${canonicalName}`, name: `${entry.alias}.${canonicalName}`, importedEvent: true,
      declaringModule: entry.sourceModule?.moduleName ?? entry.module,
      alias: entry.alias }, `${entry.alias}.${canonicalName}`);
  }
  const excluded = new Set((module?.exclusions ?? []).map((entry) => entry.moduleName));
  const enabledModules = new Set([
    ...(index.autoIncludes ?? []),
    ...(module?.includes ?? []).filter((entry) => !entry.alias).map((entry) => entry.moduleName)
  ]);
  for (const declaration of module?.imports ?? []) {
    enabledModules.add(declaration.moduleName);
  }
  for (const event of index.interfaceIndex?.allEvents?.() ?? []) {
    if (event.eventName === "runtime.error" || event.name === "runtime.error") {
      add({ ...event, intrinsic: true, canEmit: false }, "runtime.error");
      continue;
    }
    if (excluded.has(event.module) || !enabledModules.has(event.module)) continue;
    add({ ...event, isNative: true, canEmit: false }, event.eventName ?? event.name);
  }
  return events;
}

function isEventTypeCompatible(actual, expected, module) {
  if (!actual || actual === "Any" || expected === "Any") return true;
  return actual === expected || isTypeCompatible(actual, expected, module);
}

function handlerReturnsValue(module, handler) {
  const tokens = module.tokens;
  const bodyTokens = tokens.filter((token) => handler.bodyStart <= token.start && token.end <= handler.bodyEnd);
  for (let index = 0; index < bodyTokens.length; index++) {
    if (bodyTokens[index].text !== "return") continue;
    const next = bodyTokens[index + 1];
    if (next && ![";", "}"].includes(next.text)) return true;
  }
  return false;
}

function splitEventArguments(tokens) {
  if (!tokens.length) return [];
  const result = [];
  let depth = 0;
  let current = [];
  for (const token of tokens) {
    if (["(", "[", "{"].includes(token.text)) depth++;
    if ([")", "]", "}"].includes(token.text)) depth--;
    if (token.text === "," && depth === 0) {
      result.push(current);
      current = [];
    } else {
      current.push(token);
    }
  }
  if (current.length) result.push(current);
  return result;
}

function collectUndefinedCallDiagnostics(index, module, diagnostics) {
  const visible = new Set([
    ...module.functions.map((fn) => fn.name),
    ...(module.events ?? []).map((event) => event.name),
    ...module.classes.map((classDefinition) => classDefinition.name),
    ...module.globals.map((global) => global.name),
    ...getImportedSymbols(index, module.path).keys()
  ]);
  for (const event of getAvailableEvents(index, module.path).values()) {
    visible.add(event.name ?? event.eventName);
    visible.add(event.eventName ?? event.name);
  }
  const declarations = new Set([
    ...module.functions.map((fn) => fn.nameStart),
    ...(module.events ?? []).map((event) => event.nameStart),
    ...module.classes.flatMap((classDefinition) => classDefinition.methods.map((method) => method.nameStart))
  ]);
  const keywords = new Set(Object.values(language.keywords).flat());
  const includedAliases = getIncludedSymbols(index, module.path).aliases;
  for (let tokenIndex = 0; tokenIndex + 3 < module.tokens.length; tokenIndex++) {
    const alias = module.tokens[tokenIndex];
    const member = module.tokens[tokenIndex + 2];
    if (alias.kind !== "identifier" || module.tokens[tokenIndex + 1]?.text !== "." ||
        member.kind !== "identifier" || module.tokens[tokenIndex + 3]?.text !== "(" ||
        ["on", "emit"].includes(module.tokens[tokenIndex - 1]?.text)) continue;
    if (includedAliases.some((entry) => entry.alias === alias.text) &&
        !includedAliases.some((entry) => entry.alias === alias.text && entry.name === member.text)) {
      diagnostics.push(diagnostic(module.path, "FLET1204", member.start, member.end,
        `Undefined function '${alias.text}.${member.text}'.`));
    }
  }
  for (let tokenIndex = 0; tokenIndex + 1 < module.tokens.length; tokenIndex++) {
    const token = module.tokens[tokenIndex];
    if (token.kind !== "identifier" || module.tokens[tokenIndex + 1].text !== "(" ||
        module.tokens[tokenIndex - 1]?.text === "." || declarations.has(token.start) ||
        module.tokens[tokenIndex - 1]?.text === "fun" ||
        ["on", "emit", "event"].includes(module.tokens[tokenIndex - 1]?.text) ||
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
  const directNativeEvent = (index.interfaceIndex?.allEvents?.() ?? [])
    .find((event) => `${event.module}.${event.eventName ?? event.name}` === importDeclaration.qualifiedName ||
      event.eventName === importDeclaration.qualifiedName);
  if (directNativeEvent && !importDeclaration.isGrouped && !importDeclaration.isWildcard) {
    return { kind: "native", symbols: [{ name: directNativeEvent.eventName ?? directNativeEvent.name,
      symbol: { ...directNativeEvent, importedEvent: true }, token: importDeclaration.selections[0] }], missing: [] };
  }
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
  const nativeEvents = (index.interfaceIndex?.allEvents?.() ?? [])
    .filter((event) => event.module === importDeclaration.moduleName ||
      event.module === importDeclaration.moduleName && event.eventName?.includes("."));
  if ((importDeclaration.isGrouped || importDeclaration.isWildcard) && nativeEvents.length) {
    const requested = importDeclaration.isWildcard
      ? nativeEvents.map((event) => event.eventName ?? event.name)
      : importDeclaration.selections.map((selection) => selection.text);
    const symbols = [];
    const missing = [];
    for (const name of requested) {
      const match = nativeEvents.find((event) => (event.eventName ?? event.name) === name ||
        event.shortName === name);
      if (match) {
        symbols.push({ name: match.eventName ?? match.name, symbol: { ...match, importedEvent: true },
          token: importDeclaration.selections.find((token) => token.text === name) });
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
    ? [...module.functions.filter((fn) => fn.exported).map((fn) => fn.name),
      ...(module.events ?? []).filter((event) => event.exported).map((event) => event.name),
      ...module.classes.filter((type) => type.exported).map((type) => type.name)]
    : importDeclaration.selections.map((selection) => selection.text);
  const symbols = [];
  const missing = [];
  for (const name of requested) {
    const symbol = module.functions.find((fn) => fn.exported && fn.name === name) ??
      (module.events ?? []).find((event) => event.exported && event.name === name) ??
      module.classes.find((type) => type.exported && type.name === name);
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
  for (const event of index.interfaceIndex?.allEvents?.() ?? []) {
    candidates.push({
      ...event,
      qualifiedName: `${event.module}.${event.eventName ?? event.name}`,
      kind: "native-event"
    });
  }
  for (const module of index.modules) {
    for (const fn of module.functions.filter((candidate) => candidate.exported)) {
      candidates.push({
        qualifiedName: `${module.moduleName}.${fn.name}`,
        kind: "source",
        signature: fn.signature
      });
    }
    for (const event of (module.events ?? []).filter((candidate) => candidate.exported)) {
      candidates.push({
        ...event,
        qualifiedName: `${module.moduleName}.${event.name}`,
        kind: "source-event",
        signature: event.signature
      });
    }
    for (const type of (module.classes ?? []).filter((candidate) => candidate.exported)) {
      candidates.push({
        ...type,
        name: type.name,
        qualifiedName: `${module.moduleName}.${type.name}`,
        kind: type.kind ?? "class",
        signature: `${type.name}(...): ${type.name}`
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
  const events = (index.interfaceIndex?.allEvents?.() ?? [])
    .filter((event) => event.module === moduleName)
    .map((event) => ({ name: event.eventName ?? event.name, kind: "native-event", signature: event.signature,
      documentation: event.documentation }));
  if (events.length) return events;
  return (index.modulesByName.get(moduleName)?.functions ?? [])
    .filter((fn) => fn.exported)
    .map((fn) => ({ name: fn.name, kind: "source", signature: fn.signature }))
    .concat((index.modulesByName.get(moduleName)?.classes ?? [])
      .filter((type) => type.exported)
      .map((type) => ({ ...type, name: type.name, kind: type.kind ?? "class",
        signature: `${type.name}(...): ${type.name}` })));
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
  for (const entry of includedSymbolsForModule(index, modulePath).direct) {
    if (localNames.has(entry.name) || symbols.has(entry.name)) continue;
    symbols.set(entry.name, {
      ...entry.symbol,
      module: entry.module,
      sourcePath: entry.sourceModule?.path,
      returnType: isSourceTypeSymbol(entry.symbol) || isNativeTypeSymbol(entry.symbol)
        ? entry.name : entry.symbol.returnType,
      signature: isSourceTypeSymbol(entry.symbol) || isNativeTypeSymbol(entry.symbol)
        ? `${entry.name}(${(entry.symbol.constructor?.parameters ?? []).map((parameter) =>
          `${parameter.name}: ${parameter.typeName ?? parameter.type ?? "Any"}`).join(", ")}): ${entry.name}`
        : entry.symbol.signature ?? typeConstructorSignature(entry.symbol, entry.name),
      included: true,
      qualifiedName: entry.qualifiedName
    });
  }
  for (const importDeclaration of module?.imports ?? []) {
    const resolution = expandImport(index, importDeclaration);
    for (const imported of resolution.symbols ?? []) {
      if (resolution.kind === "source") {
        symbols.set(imported.name, {
          ...imported.symbol,
          module: resolution.module.moduleName,
          sourcePath: resolution.module.path,
          returnType: isSourceTypeSymbol(imported.symbol) || isNativeTypeSymbol(imported.symbol)
            ? imported.name : imported.symbol.returnType,
          signature: isSourceTypeSymbol(imported.symbol) || isNativeTypeSymbol(imported.symbol)
            ? `${imported.name}(${(imported.symbol.constructor?.parameters ?? []).map((parameter) =>
              `${parameter.name}: ${parameter.typeName ?? parameter.type ?? "Any"}`).join(", ")}): ${imported.name}`
            : imported.symbol.signature ?? typeConstructorSignature(imported.symbol, imported.name)
        });
      } else if (resolution.kind === "native") {
        symbols.set(imported.name, imported.symbol);
      }
    }
  }
  return symbols;
}

/**
 * Return source type declarations visible to a module. Keys are the spelling
 * accepted in type references: local/imported names are simple names, while
 * aliased includes retain their qualified alias (for example `models.Player`).
 */
function getVisibleTypeSymbols(index, modulePath) {
  const module = index.modulesByPath.get(normalizePath(modulePath));
  const symbols = new Map();
  for (const definition of module?.classes ?? []) {
    symbols.set(definition.name, {
      ...definition,
      name: definition.name,
      typeName: definition.name,
      sourcePath: module.path,
      sourceModule: module,
      kind: definition.kind ?? (definition.isInterface ? "interface" : "class")
    });
  }
  const imported = getImportedSymbols(index, modulePath);
  for (const [name, symbol] of imported) {
    if (!(isSourceTypeSymbol(symbol) || isNativeTypeSymbol(symbol)) || symbols.has(name)) continue;
    const owner = index.modulesByPath.get(normalizePath(symbol.sourcePath ?? ""));
    const descriptor = {
      ...symbol,
      name,
      typeName: name,
      sourceModule: owner,
      kind: symbol.kind ?? "class",
      constructor: symbol.constructor
    };
    symbols.set(name, descriptor);
    if (symbol.module) {
      symbols.set(`${symbol.module}.${name}`, { ...descriptor,
        name: `${symbol.module}.${name}`, typeName: `${symbol.module}.${name}` });
    }
  }
  for (const entry of includedSymbolsForModule(index, modulePath).aliases) {
    if (!(isSourceTypeSymbol(entry.symbol) || isNativeTypeSymbol(entry.symbol))) continue;
    symbols.set(entry.qualifiedName, {
      ...entry.symbol,
      name: entry.qualifiedName,
      typeName: entry.qualifiedName,
      sourceModule: entry.sourceModule,
      sourcePath: entry.sourceModule?.path,
      kind: entry.kind ?? entry.symbol.kind ?? "class",
      constructor: entry.symbol.constructor,
      alias: entry.alias
    });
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
    for (const event of (sourceModule.events ?? []).filter((candidate) => candidate.exported)) {
      if (!visibleNames.has(event.name)) {
        candidates.push({
          ...event,
          module: sourceModule.moduleName,
          qualifiedName: `${sourceModule.moduleName}.${event.name}`,
          kind: "source-event"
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
  const declaredEvent = (module.events ?? []).find((event) => event.nameStart === token.start ||
    event.name === token.text && token.start >= event.nameStart && token.end <= event.nameEnd);
  if (declaredEvent) {
    return eventTarget(module, declaredEvent);
  }
  const tokenIndex = module.tokens.indexOf(token);
  const eventName = eventNameAt(module.tokens, tokenIndex);
  if (eventName) {
    const event = getAvailableEvents(index, module.path).get(eventName) ??
      getAvailableEvents(index, module.path).get(token.text);
    if (event?.physical && event.path) {
      return {
        kind: "native-event",
        path: event.path,
        name: event.eventName ?? event.name,
        start: event.start,
        end: event.end,
        source: event.source,
        native: true
      };
    }
    if (event?.sourcePath || event?.path && !event.physical) {
      return eventTarget(index.modulesByPath.get(event.sourcePath ?? event.path), event);
    }
  }
  if (module.tokens[tokenIndex - 1]?.text === ".") {
    const qualified = collectQualifiedName(module.tokens, tokenIndex);
    const included = resolveIncludedQualifiedSymbol(index, module, qualified);
    if (included) {
      if (included.kind === "source" || included.kind === "source-event") {
        return included.sourceModule
          ? target(included.sourceModule, included.symbol)
          : target(index.modulesByName.get(included.module), included.symbol);
      }
      if (included.kind === "native-event") {
        const event = included.symbol;
        return event.physical && event.path ? {
          kind: "native-event", path: event.path,
          name: event.eventName ?? event.name, start: event.start, end: event.end,
          source: event.source, native: true
        } : undefined;
      }
      const native = index.interfaceIndex?.getFunction?.(included.module, included.name);
      if (native?.physical) {
        return { kind: "native-function", path: native.path, name: native.name,
          start: native.start, end: native.end, source: native.source, native: true };
      }
    }
  }
  const classDefinition = module.classes.find((candidate) => candidate.nameStart === token.start) ??
    module.classes.find((candidate) => candidate.name === token.text && isClassReference(module.tokens, token));
  if (classDefinition) {
    return classTarget(module, classDefinition);
  }
  const qualifiedType = collectQualifiedName(module.tokens, tokenIndex);
  const visibleTypes = getVisibleTypeSymbols(index, module.path);
  const importedType = visibleTypes.get(qualifiedType) ?? visibleTypes.get(token.text);
  if (importedType?.sourceModule && isClassReference(module.tokens, token) ||
      importedType?.sourceModule && module.tokens[tokenIndex - 1]?.text === ".") {
    const owner = importedType.sourceModule;
    const definition = owner.classes.find((candidate) => candidate.name === (importedType.name?.split(".").at(-1) ?? token.text));
    if (definition) return classTarget(owner, definition);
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
  if (module.tokens[tokenIndex - 1]?.text === ".") {
    const receiverToken = module.tokens[tokenIndex - 2];
    const qualifiedReceiver = receiverToken ? collectQualifiedName(module.tokens, tokenIndex - 2) : "";
    const qualifiedType = getVisibleTypeSymbols(index, module.path).get(qualifiedReceiver);
    if (qualifiedType?.sourceModule) {
      const member = getClassMembers(index, module.path, qualifiedReceiver, token.start, true)
        .find((candidate) => candidate.name === token.text);
      if (member) {
        const owner = qualifiedType.sourceModule;
        const definition = owner.classes.find((candidate) => candidate.name === (qualifiedType.name?.split(".").at(-1) ?? receiverToken.text));
        const declaration = definition && [...definition.resolvedFields, ...definition.resolvedMethods]
          .find((candidate) => candidate.name === token.text);
        if (definition && declaration) return memberTarget(owner, definition, declaration);
      }
    }
    const receiverClass = inferReceiverClass(module, tokenIndex - 2);
    const typeQualified = Boolean(receiverToken && module.classes.some((candidate) =>
      candidate.name === receiverToken.text));
    const member = receiverClass && [...receiverClass.resolvedFields, ...receiverClass.resolvedMethods]
      .find((candidate) => candidate.name === token.text && Boolean(candidate.isStatic) === typeQualified);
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
  const include = module.includes.find((declaration) => declaration.alias === token.text);
  if (include) {
    const moduleName = include.moduleName.split(".", 1)[0];
    const nativeModule = index.interfaceIndex?.modulesByName?.get(moduleName);
    if (nativeModule) {
      return {
        kind: "module",
        name: include.moduleName,
        path: nativeModule.path,
        start: 0,
        end: 0,
        source: nativeModule.source
      };
    }
  }
  for (const importDeclaration of module.imports) {
    const resolution = expandImport(index, importDeclaration);
    const imported = resolution.symbols?.find((entry) =>
      entry.token?.start === token.start || entry.name === token.text &&
        (isDirectCall(module.tokens, token) || isClassReference(module.tokens, token))
    );
    if (resolution.kind === "source" && imported) {
      return target(resolution.module, imported.symbol);
    }
  }
  const included = includedSymbolsForModule(index, module.path);
  for (const entry of [...included.direct, ...included.aliases]) {
    const matches = entry.alias
      ? entry.qualifiedName === collectQualifiedName(module.tokens, tokenIndex)
      : entry.name === token.text && isDirectCall(module.tokens, token);
    if (!matches) continue;
    if (entry.kind === "source" || entry.kind === "source-event") {
      const sourceModule = entry.sourceModule ?? index.modulesByName.get(entry.module);
      if (sourceModule) return target(sourceModule, entry.symbol);
    }
    if (entry.kind === "native-event" && entry.symbol.physical) {
      return { kind: "native-event", path: entry.symbol.path, name: entry.symbol.eventName ?? entry.symbol.name,
        start: entry.symbol.start, end: entry.symbol.end, source: entry.symbol.source, native: true };
    }
  }
  return undefined;
}

function resolveIncludedQualifiedSymbol(index, module, qualifiedName) {
  const [alias, ...rest] = qualifiedName.split(".");
  if (!alias || !rest.length) return undefined;
  const entry = includedSymbolsForModule(index, module.path).aliases
    .find((candidate) => candidate.alias === alias && candidate.name === rest.join("."));
  return entry;
}

function eventNameAt(tokens, tokenIndex) {
  const previous = tokens[tokenIndex - 1]?.text;
  if (!["on", "emit", "."].includes(previous)) return undefined;
  if (previous !== ".") return tokenIndex >= 0 ? collectQualifiedName(tokens, tokenIndex) : undefined;
  const left = tokens[tokenIndex - 2];
  if (left?.kind === "identifier" && tokens[tokenIndex - 3]?.text === "on" ||
      left?.kind === "identifier" && tokens[tokenIndex - 3]?.text === "emit") {
    return `${left.text}.${tokens[tokenIndex].text}`;
  }
  return collectQualifiedName(tokens, tokenIndex);
}

function collectQualifiedName(tokens, tokenIndex) {
  const parts = [tokens[tokenIndex]?.text];
  let cursor = tokenIndex - 1;
  while (cursor >= 0 && tokens[cursor].text === "." && tokens[cursor - 1]?.kind === "identifier") {
    parts.unshift(tokens[cursor - 1].text);
    cursor -= 2;
  }
  return parts.filter(Boolean).join(".");
}

function eventTarget(module, event) {
  if (!module || !event) return undefined;
  return {
    kind: "event",
    path: event.path ?? module.path,
    name: event.name ?? event.eventName,
    start: event.nameStart ?? event.start,
    end: event.nameEnd ?? event.end,
    source: event.source ?? module.source
  };
}

function findReferences(index, symbolTarget, includeDeclaration = true) {
  const definitionModule = index.modulesByPath.get(normalizePath(symbolTarget.path));
  if (["class", "interface"].includes(symbolTarget.kind)) {
    return findClassReferences(index, definitionModule, symbolTarget, includeDeclaration);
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
    for (const include of module.includes ?? []) {
      if (!includeResolvesSymbol(index, include, definitionModule.path, definition.name)) continue;
      const included = includedSymbolsForModule(index, module.path);
      const entry = (include.alias ? included.aliases : included.direct)
        .find((candidate) => candidate.symbol?.name === definition.name &&
          (!include.alias || candidate.alias === include.alias));
      if (entry?.alias) {
        addQualifiedCallReferences(references, module, entry.alias, definition.name);
      } else {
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

function findClassReferences(index, module, symbolTarget, includeDeclaration) {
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
  if (classDefinition.exported) {
    for (const consumer of index.modules) {
      if (consumer.path === module.path) continue;
      const visibleTypes = getVisibleTypeSymbols(index, consumer.path);
      for (const token of consumer.tokens) {
        if (token.text !== classDefinition.name || token.start === classDefinition.nameStart ||
            !isClassReference(consumer.tokens, token)) continue;
        const tokenIndex = consumer.tokens.indexOf(token);
        const qualified = collectQualifiedName(consumer.tokens, tokenIndex);
        const visible = visibleTypes.get(qualified) ?? visibleTypes.get(token.text);
        if (visible?.sourcePath === module.path) {
          references.push(reference(consumer.path, token.start, token.end));
        }
      }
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
    const receiverToken = module.tokens[index - 2];
    const typeQualified = Boolean(receiverToken && module.classes.some((candidate) =>
      candidate.name === receiverToken.text));
    const resolvedMember = receiverClass && [...receiverClass.resolvedFields, ...receiverClass.resolvedMethods]
      .find((candidate) => candidate.name === member.name && Boolean(candidate.isStatic) === typeQualified);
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

function includeResolvesSymbol(index, include, modulePath, symbolName) {
  const resolution = expandInclude(index, include);
  return resolution.kind === "source" && resolution.symbols.some((entry) =>
    entry.symbol?.name === symbolName && entry.sourceModule?.path === normalizePath(modulePath));
}

function addCallReferences(references, module, name) {
  for (const token of module.tokens) {
    if (token.text === name && isDirectCall(module.tokens, token)) {
      references.push(reference(module.path, token.start, token.end));
    }
  }
}

function addQualifiedCallReferences(references, module, alias, name) {
  for (let index = 0; index + 3 < module.tokens.length; index++) {
    if (module.tokens[index].text === alias && module.tokens[index + 1].text === "." &&
        module.tokens[index + 2].text === name && module.tokens[index + 3].text === "(") {
      references.push(reference(module.path, module.tokens[index + 2].start, module.tokens[index + 2].end));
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
      isStruct: Boolean(classDefinition.isStruct),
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
      documentation: classDefinition.isStruct
        ? `Struct ${classDefinition.name} uses value-copy semantics in Froglet and is exported to C# as a handle proxy; ` +
          "static members are not emitted in the instance wrapper."
        : classDefinition.isInterface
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
  const resolvedType = resolveTypeDefinition(index, module, className);
  const ownerModule = resolvedType?.module ?? module;
  const classDefinition = resolvedType?.definition;
  if (!classDefinition || !ownerModule) {
    return [];
  }
  const inheritedErrorMembers = inheritsError(classDefinition)
    ? language.typeMembers.filter((member) => member.type === "Error")
    : [];
  const staticAccess = arguments.length > 4 && arguments[4] === true;
  return [
    ...inheritedErrorMembers,
    ...classDefinition.resolvedFields.filter((field) => Boolean(field.isStatic) === staticAccess).filter((field) => {
      const declaringClass = ownerModule.classes.find((candidate) => candidate.name === field.declaringClass);
      const insideFieldClass = Number.isInteger(offset) && declaringClass?.bodyStart <= offset &&
        offset <= declaringClass?.bodyEnd;
      return !field.isPrivate || insideFieldClass;
    }).map((field) => ({
      type: className,
      name: field.name,
      kind: "property",
      signature: field.signature,
      returnType: field.typeName,
      readOnly: field.isConstant || field.isReadonly && !isOffsetInsideType(ownerModule, field.declaringClass, offset),
      isPrivate: field.isPrivate,
      isReadonly: field.isReadonly,
      isConstant: field.isConstant,
      realTimeSafe: true,
      mayAllocate: false,
      documentation: classFieldDocumentation(className, field, isOffsetInsideType(ownerModule, field.declaringClass, offset))
    })),
    ...classDefinition.resolvedMethods.filter((method) => Boolean(method.isStatic) === staticAccess).map((method) => ({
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
      isStatic: method.isStatic,
      isInherited: method.declaringClass !== className,
      documentation: classMethodDocumentation(className, method.name, method.declaringClass)
    }))
  ];
}

function inheritsError(classDefinition) {
  const visited = new Set();
  let current = classDefinition;
  while (current && !visited.has(current)) {
    if (current.baseType === "Error") return true;
    visited.add(current);
    current = current.baseClass;
  }
  return false;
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
  const namedType = module.classes.find((candidate) => candidate.name === token.text);
  if (namedType) return namedType;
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
    tokens[index + 1]?.kind === "identifier" && ["=", ";"].includes(tokens[index + 2]?.text);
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
  getVisibleTypeSymbols,
  getExportedGlobals,
  getAutoImportCandidates,
  getAvailableEvents,
  getIncludedSymbols,
  getImportCompletions,
  getImportedSymbols,
  parseProjectManifest,
  validateStartupTarget,
  parseFeatureManifest,
  parseModule,
  renameSymbol,
  resolveImport,
  resolveSymbolAt
};
