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
 * @returns {{ id: string, displayName: string, patterns: string[] }[]}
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
    for (const extension of match.extensions ?? []) record.patterns.push(`**/*${extension}`);
    for (const filename of match.filenames ?? []) record.patterns.push(`**/${filename}`);
    for (const pattern of match.patterns ?? []) record.patterns.push(`**/${pattern}`);
  }
  return [...byId.values()]
    .map((record) => ({ ...record, patterns: [...new Set(record.patterns)].filter(isSafeGlob).sort(byCodeUnit) }))
    .filter((record) => record.patterns.length > 0)
    .sort((left, right) => (left.id < right.id ? -1 : left.id > right.id ? 1 : 0));
}

/** A pattern the server accepted names a file, never a folder: refuse anything else that might reach the selector. */
function isSafeGlob(pattern) {
  return /^\*\*\/[^/\\]+$/u.test(pattern) && !pattern.includes("..");
}

/** The selector entries for languages the server brought. */
function selectorFor(extras) {
  return extras.flatMap((extra) => extra.patterns.map((pattern) => ({ scheme: "file", pattern })));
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
