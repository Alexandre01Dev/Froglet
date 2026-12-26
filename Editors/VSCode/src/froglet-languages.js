"use strict";

// The languages froglet-lsp serves, as the client sees them (LILYFRAME_FLETX_MOSS_PLAN.md §4.4).
//
// Two sources:
//   - generated-registry.js, written by Editors/Language/generate.mjs from Editors/Languages: the languages this
//     extension contributes (grammar, configuration, icon) and the selector that hands them to the server;
//   - the server's own answer to `froglet/languages`, which also lists the languages a workspace or a frog package
//     brought (.froglet/languages, .frog/packages/<name>/languages). Those have no grammar here and no language id: the
//     client claims their files by pattern, and colours them from the server's semantic tokens, each custom token type
//     shown as the standard type it declares as its superType. No new extension has to be published for them.
//
// This file does not require `vscode`: everything here is tested with node --test.

const generated = require("./generated-registry");

// Patterns are ordered by UTF-16 code unit, as sort() with no compare function orders strings, and alike everywhere.
const byCodeUnit = (left, right) => Number(left > right) - Number(left < right);

/** The token types every VS Code theme knows. */
const STANDARD_TOKEN_TYPES = new Set([
  "namespace", "class", "enum", "interface", "struct", "typeParameter", "type", "parameter", "variable", "property",
  "enumMember", "decorator", "event", "function", "method", "macro", "label", "comment", "string", "keyword",
  "number", "regexp", "operator", "modifier",
]);

/**
 * The files whose changes on the disk the server is told of: Froglet's own (another program may write them, a checkout
 * replaces them), the scenes and the manifests, and every file of another language that a program can name.
 */
function watchedFiles(registry = generated) {
  const own = ["flet", "fletx", "fleti", "pad", "fletproj", "frogproj", "frogscene", "frogview"];
  return `**/*.{${[...own, ...registry.namedFiles.map((extension) => extension.slice(1))].join(",")}}`;
}

/** The selector for the languages this extension contributes and the server serves. */
function staticSelector(registry = generated) {
  return registry.documentSelector.map((filter) => ({ ...filter }));
}

/**
 * The languages of a `froglet/languages` answer that this extension does not contribute and the server analyses:
 * one record per editor language, with the glob patterns of its files.
 * @returns {{ id: string, displayName: string, patterns: string[], projectPatterns?: string[] }[]}
 */
function extraLanguages(result, registry = generated) {
  if (!result || !Array.isArray(result.languages)) return [];
  const known = new Set(registry.knownLanguages);
  const byId = new Map();
  for (const entry of result.languages) {
    if (!entry || entry.analyzer === "none" || typeof entry.editorLanguage !== "string") continue;
    if (known.has(entry.editorLanguage)) continue;
    if (!byId.has(entry.editorLanguage)) {
      byId.set(entry.editorLanguage, { id: entry.editorLanguage, displayName: entry.displayName ?? entry.id, patterns: [] });
    }
    const record = byId.get(entry.editorLanguage);
    const match = entry.match ?? {};
    const project = entry.analyzer === "workbench";
    function addProject(pattern) {
      if (isProjectPattern(pattern)) (record.projectPatterns ??= []).push(pattern);
    }
    for (const extension of strings(match.extensions)) {
      if (!extension.startsWith(".")) continue;
      if (project) addProject(`*${extension}`);
      else if (isLiteral(extension)) record.patterns.push(`**/*${extension}`);
    }
    for (const filename of strings(match.filenames)) {
      if (isLiteral(filename)) record.patterns.push(`**/${filename}`);
    }
    for (const pattern of strings(match.patterns)) {
      // Older registries also have single-star basename patterns such as "*.toy.txt".
      if (!project && !pattern.includes("/") && pattern.split("*").length === 2 && isLiteral(pattern.replace("*", ""))) {
        record.patterns.push(`**/${pattern}`);
      } else if (project && pattern.length <= 512) {
        addProject(pattern.replace(/^\*\*\/(?=\*\.)/u, ""));
      }
    }
  }
  for (const record of byId.values()) {
    record.patterns = [...new Set(record.patterns)].sort(byCodeUnit);
    if (record.projectPatterns) record.projectPatterns = [...new Set(record.projectPatterns)].sort(byCodeUnit);
  }
  return [...byId.values()]
    .filter((record) => record.patterns.length > 0 || record.projectPatterns)
    .sort((left, right) => (left.id < right.id ? -1 : left.id > right.id ? 1 : 0));
}

function strings(values) {
  return Array.isArray(values) ? values.filter(value => typeof value === "string") : [];
}

function isLiteral(part) {
  return part !== "" && part !== "." && part !== ".." && !/[/\\:*?[\]{}\x00-\x1f]/u.test(part);
}

// Host.LanguagePatterns.languageSelector: only the last segment and its optional ** parent may be wildcards.
function isProjectPattern(pattern) {
  if (typeof pattern !== "string" || pattern.length > 512) return false;
  const parts = pattern.split("/");
  const leaf = parts.pop();
  if (!/\.[A-Za-z_]\w{0,63}$/u.test(leaf) || /\.(flet|fletx|fleti|fletproj|pad)$/iu.test(leaf)) return false;
  if (leaf.startsWith("*.")) {
    if (leaf.indexOf(".") !== leaf.lastIndexOf(".") || pattern.startsWith("**/")) return false;
    if (parts.at(-1) === "**") parts.pop();
  } else if (!isLiteral(leaf)) return false;
  return parts.every(isLiteral);
}

function priority(pattern) {
  if (!pattern.includes("*")) return 0;
  if (pattern.startsWith("*.")) return 3;
  return pattern.includes("/**/") ? 2 : 1;
}

// Only extensions ignore case. VS Code's glob matcher is case-sensitive on Linux.
function projectGlob(pattern) {
  const dot = pattern.lastIndexOf(".");
  const extension = pattern.slice(dot).replace(/[a-z]/giu, c => `[${c.toLowerCase()}${c.toUpperCase()}]`);
  return (pattern.startsWith("*.") ? "**/" : "") + pattern.slice(0, dot) + extension;
}

/** Fallback for servers without documentLanguage. The language list merges roots without
 * identifying the owner of each pattern, so it cannot supply filters in a multi-root window. */
function selectorFor(extras, vscode) {
  const scoped = [...new Set(extras.flatMap(extra => extra.projectPatterns ?? []))].filter(isProjectPattern);
  scoped.sort((a, b) => priority(a) - priority(b) || b.split("/").length - a.split("/").length || byCodeUnit(a, b));
  const filters = [];
  const folders = vscode?.workspace.workspaceFolders ?? [];
  if (folders.length === 1 && folders[0].uri.scheme === "file") {
    for (const pattern of scoped) {
      filters.push({ scheme: "file", pattern: new vscode.RelativePattern(folders[0], projectGlob(pattern)) });
    }
  }
  return filters.concat(extras.flatMap(extra => extra.patterns.map(pattern => ({ scheme: "file", pattern }))));
}

function sameExtras(left, right) {
  return JSON.stringify(left ?? []) === JSON.stringify(right ?? []);
}

/**
 * For each index of the server's token legend, the index the client should show: itself for a standard type or one
 * this extension declares (package.json semanticTokenTypes), else the index of the superType the language declares.
 * Returns null when nothing changes.
 */
function tokenTypeMap(legend, result, registry = generated) {
  if (!Array.isArray(legend)) return null;
  const declared = new Set(registry.tokenTypes.map((type) => type.id));
  const superTypes = new Map();
  for (const entry of result?.languages ?? []) {
    for (const type of entry.semanticTokenTypes ?? []) superTypes.set(type.id, type.superType);
  }
  let changed = false;
  const map = legend.map((type, index) => {
    if (STANDARD_TOKEN_TYPES.has(type) || declared.has(type)) return index;
    const superIndex = legend.indexOf(superTypes.get(type));
    if (superIndex < 0) return index;
    changed = true;
    return superIndex;
  });
  return changed ? map : null;
}

/** Semantic token data (groups of five integers, the fourth the type) with its types mapped. */
function remapTokenData(data, map) {
  if (!map || !data) return data;
  const copy = Uint32Array.from(data);
  for (let index = 3; index < copy.length; index += 5) {
    const mapped = map[copy[index]];
    if (mapped !== undefined) copy[index] = mapped;
  }
  return copy;
}

module.exports = {
  watchedFiles,
  STANDARD_TOKEN_TYPES,
  staticSelector,
  extraLanguages,
  selectorFor,
  sameExtras,
  tokenTypeMap,
  remapTokenData,
};
