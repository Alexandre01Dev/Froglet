// The language registry (Editors/Languages/<id>/language.json, LILYFRAME_FLETX_MOSS_PLAN.md §4.1) as the editors see it:
// loaded and checked the way froglet-lsp checks it (Tools/FrogletLanguageServer/Registry), resolved the same way, and
// turned into what each editor needs (VS Code contributions and client selector, JetBrains file types and served-file
// list, Neovim filetype detection and LSP filetypes). generate.mjs writes these outputs and `--check` compares them.

import { readdir, readFile } from "node:fs/promises";
import path from "node:path";

export const SCHEMA_VERSION = 1;
export const KNOWN_ANALYZERS = ["froglet", "froglet-project", "moss", "declarative", "workbench", "fgram", "none"];
export const KNOWN_OPTIONS = {
  target: ["web", "native"],
  formFactor: ["mobile", "tablet", "desktop"],
  markup: [true, false],
  contract: [true, false]
};
export const STANDARD_TOKEN_TYPES = [
  "namespace", "class", "enum", "interface", "struct", "typeParameter", "type", "parameter", "variable", "property",
  "enumMember", "decorator", "event", "function", "method", "macro", "label", "comment", "string", "keyword",
  "number", "regexp", "operator"
];

const ID = /^[a-z][a-z0-9]*(-[a-z0-9]+)*$/u;
const EXTENSION = /^\.[A-Za-z0-9][A-Za-z0-9_-]*$/u;
// As froglet-lsp (FileNamePattern): letters, digits, . _ + - and never "..", so nothing a glob or a Lua pattern reads.
const FILENAME = /^(?!.*\.\.)(?!\.$)[A-Za-z0-9._+-]{1,128}$/u;
const PATTERN = /^(?!.*\.\.)(?=.{2,128}$)[A-Za-z0-9._+-]*\*[A-Za-z0-9._+-]*$/u;
const TOKEN_TYPE = /^[a-z][A-Za-z0-9]*$/u;
const WORKBENCH_GRAMMAR = /^[A-Za-z0-9._-]+\.fgram$/u;
const schema = JSON.parse(await readFile(new URL("../Languages/registry.schema.json", import.meta.url), "utf8"));
const workbenchPatterns = schema.$defs.workbenchPatterns;
const WORKBENCH_PATTERN = new RegExp(workbenchPatterns.items.pattern, "u");

// Host.LanguagePatterns.languageSelector folds only the extension and treats **/*.ext as *.ext.
function canonicalPattern(pattern) {
  const dot = pattern.lastIndexOf(".");
  const stem = pattern.slice(0, dot);
  return (stem === "**/*" ? "*" : stem) + pattern.slice(dot).toLowerCase();
}

/**
 * Loads every <folder>/<id>/language.json. Throws on the first problem: the shipped registry must be clean (froglet-lsp
 * skips a bad workspace manifest; a bad shipped one is a build error here).
 */
export async function loadRegistry(languagesDirectory) {
  const entries = [];
  const folders = (await readdir(languagesDirectory, { withFileTypes: true }))
    .filter((entry) => entry.isDirectory())
    .map((entry) => entry.name)
    .sort();
  for (const folder of folders) {
    const manifestPath = path.join(languagesDirectory, folder, "language.json");
    let text;
    try {
      text = await readFile(manifestPath, "utf8");
    } catch {
      continue;
    }
    const manifest = validateManifest(JSON.parse(text), manifestPath);
    if (manifest.id !== folder) {
      throw new Error(`${manifestPath}: the folder must be named ${manifest.id}`);
    }
    entries.push(manifest);
  }
  return createRegistry(entries);
}

/** Check shipped entries strictly, including selectors the compiler would skip in an installed manifest. */
export function validateManifest(value, where = "manifest") {
  const fail = (message) => {
    throw new Error(`${where}: ${message}`);
  };
  if (value === null || typeof value !== "object" || Array.isArray(value)) fail("not an object");
  if (value.schemaVersion !== SCHEMA_VERSION) fail(`schemaVersion must be ${SCHEMA_VERSION}`);
  if (typeof value.id !== "string" || !ID.test(value.id)) fail(`id '${value.id}' is not a lower-case id`);
  if (value.kind !== "language" && value.kind !== "variant") fail("kind must be language or variant");
  if (value.kind === "variant" && (typeof value.base !== "string" || !ID.test(value.base))) fail("a variant names its base");
  if (value.kind === "language" && value.base !== undefined) fail("a language has no base");
  if (typeof value.displayName !== "string" || value.displayName.length === 0) fail("displayName is required");

  const match = value.match ?? {};
  const extensions = match.extensions ?? [];
  const filenames = match.filenames ?? [];
  let patterns = match.patterns === undefined ? [] : match.patterns;
  if (!Array.isArray(patterns)) fail("match.patterns must be an array");
  for (const extension of extensions) if (!EXTENSION.test(extension)) fail(`extension '${extension}' is not .name`);
  for (const filename of filenames) if (!FILENAME.test(filename)) fail(`filename '${filename}' is not a plain name (letters, digits, . _ + -)`);
  if (value.analyzer === "workbench") {
    if (patterns.length > workbenchPatterns.maxItems || extensions.length > 64) {
      fail("workbench accepts at most 64 patterns and 64 extensions");
    }
    for (const pattern of patterns) {
      if (typeof pattern !== "string" || pattern.length > workbenchPatterns.items.maxLength || !WORKBENCH_PATTERN.test(pattern)) {
        fail(`invalid workbench pattern '${pattern}': expected a project path, dir/*.ext, dir/**/*.ext or *.ext`);
      }
    }
    patterns = [...new Set(patterns.map(canonicalPattern))];
  } else {
    for (const pattern of patterns) {
      if (typeof pattern !== "string" || !PATTERN.test(pattern)) fail(`pattern '${pattern}' needs exactly one * and no folder`);
    }
  }
  if (extensions.length + filenames.length + patterns.length === 0) fail("match recognises no file");
  const namedFiles = value.namedFiles ?? [];
  for (const extension of namedFiles) if (!EXTENSION.test(extension)) fail(`named file '${extension}' is not .name`);

  const editorIdentity = value.editorIdentity
    ?? (value.kind === "variant" && extensions.length === 0 && filenames.length === 0 ? "base" : "own");
  if (editorIdentity !== "own" && editorIdentity !== "base") fail("editorIdentity is neither own nor base");

  if (value.analyzer !== undefined && !KNOWN_ANALYZERS.includes(value.analyzer)) {
    fail(`analyzer '${value.analyzer}' is not one of ${KNOWN_ANALYZERS.join(", ")} (a manifest cannot bring code)`);
  }
  // As LanguageManifest.ReadWorkbench: the declaration is a plain .fgram name beside the manifest, and only the
  // workbench analyzer reads one.
  if (value.workbench !== undefined) {
    if (value.analyzer !== "workbench") fail("workbench belongs to the workbench analyzer");
    if (typeof value.workbench?.grammar !== "string" || !WORKBENCH_GRAMMAR.test(value.workbench.grammar)) {
      fail("workbench.grammar must name a .fgram file beside the manifest");
    }
  } else if (value.analyzer === "workbench") {
    fail("the workbench analyzer needs workbench.grammar");
  }
  const options = {};
  for (const [name, option] of Object.entries(value.options ?? {})) {
    if (!(name in KNOWN_OPTIONS)) fail(`option '${name}' is unknown (${Object.keys(KNOWN_OPTIONS).join(", ")})`);
    if (!KNOWN_OPTIONS[name].includes(option)) fail(`option ${name} = '${option}' is not accepted`);
    options[name] = String(option);
  }
  for (const type of value.semanticTokenTypes ?? []) {
    if (!TOKEN_TYPE.test(type.id)) fail(`token type '${type.id}' is not a camelCase name`);
    if (STANDARD_TOKEN_TYPES.includes(type.id)) fail(`token type '${type.id}' is standard already`);
    if (!STANDARD_TOKEN_TYPES.includes(type.superType)) fail(`token type '${type.id}' needs a standard superType`);
  }

  return {
    ...value,
    match: { extensions, filenames, patterns },
    namedFiles,
    editorIdentity,
    options,
    semanticTokenTypes: value.semanticTokenTypes ?? [],
    editors: value.editors ?? {}
  };
}

/** The registry: entries whose base exists, in id order, with the resolution froglet-lsp uses. */
export function createRegistry(entries) {
  const byId = new Map();
  for (const entry of entries) {
    if (byId.has(entry.id)) throw new Error(`language '${entry.id}' is declared twice`);
    byId.set(entry.id, entry);
  }
  for (const entry of entries) {
    const seen = new Set();
    for (let link = entry; link.kind === "variant"; link = byId.get(link.base)) {
      if (!byId.has(link.base)) throw new Error(`${entry.id}: base '${link.base}' is not registered`);
      if (seen.has(link.id)) throw new Error(`${entry.id}: its bases form a cycle`);
      seen.add(link.id);
    }
  }

  const sorted = [...entries].sort((left, right) => (left.id < right.id ? -1 : left.id > right.id ? 1 : 0));
  const chain = (entry) => {
    const links = [entry];
    while (links.at(-1).kind === "variant") links.push(byId.get(links.at(-1).base));
    return links;
  };
  const rootOf = (entry) => chain(entry).at(-1);
  const analyzerOf = (entry) => chain(entry).map((link) => link.analyzer).find((id) => id !== undefined) ?? "none";
  /** The language id an editor gives the entry's files: its own, or the nearest own one up its chain. */
  const editorLanguageOf = (entry) => (chain(entry).find((link) => link.editorIdentity === "own") ?? rootOf(entry)).id;

  return {
    entries: sorted,
    find: (id) => byId.get(id),
    chain,
    rootOf,
    analyzerOf,
    editorLanguageOf,
    // Pass the consuming project's absolute root for scoped rules: resolve("/game/data/a.t", null, "/game").
    resolve: (fileName, clientLanguageId, projectRoot) =>
      resolve(sorted, byId, chain, rootOf, analyzerOf, fileName, clientLanguageId, projectRoot),
    /** Entries an editor gives a language id of their own. */
    editorLanguages: () => sorted.filter((entry) => entry.editorIdentity === "own"),
    /** Whether froglet-lsp serves the entry's files (an analyzer other than none). */
    isServed: (entry) => analyzerOf(entry) !== "none",
    tokenTypes: () => sorted.flatMap((entry) => entry.semanticTokenTypes),
    /** The extensions of the files of other languages that a program can name, in order. */
    namedFiles: () => [...new Set(sorted.flatMap((entry) => entry.namedFiles))].sort()
  };
}

/** How specifically an entry names a file name (LanguageRegistry.Specificity), or -1. */
export function specificity(entry, fileName, relative) {
  const lower = fileName.toLowerCase();
  let best = -1;
  for (const filename of entry.match.filenames) {
    if (filename.toLowerCase() === lower) best = Math.max(best, 1000 + filename.length);
  }
  for (const extension of entry.match.extensions) {
    if (lower.length > extension.length && lower.endsWith(extension.toLowerCase())) best = Math.max(best, extension.length);
  }
  for (const pattern of entry.match.patterns) {
    if (entry.analyzer === "workbench") {
      best = Math.max(best, workbenchSpecificity(pattern, lower, relative));
    } else if (patternMatches(pattern, fileName)) best = Math.max(best, pattern.length - 1);
  }
  return best;
}

function workbenchSpecificity(pattern, lower, relative) {
  const extension = pattern.slice(pattern.lastIndexOf("."));
  if (!lower.endsWith(extension)) return -1;
  if (pattern.startsWith("*.")) return extension.length;
  if (!relative) return -1;
  const star = pattern.indexOf("*");
  if (star === -1) return relative === pattern ? 1000 + pattern.length : -1;
  if (!relative.startsWith(pattern.slice(0, star))) return -1;
  // A recursive prefix is at most 512 characters; longer prefixes win within that tier.
  if (pattern.startsWith("**/", star)) return 128 + star;
  return relative.lastIndexOf("/") === star - 1 ? 1000 : -1;
}

// Static editor registrations have no project context. Never turn a scoped path into a basename rule.
function globalPatterns(entry) {
  return entry.analyzer === "workbench"
    ? entry.match.patterns.filter((pattern) => pattern.startsWith("*."))
    : entry.match.patterns;
}

export function patternMatches(pattern, fileName) {
  const star = pattern.indexOf("*");
  const prefix = pattern.slice(0, star).toLowerCase();
  const suffix = pattern.slice(star + 1).toLowerCase();
  const lower = fileName.toLowerCase();
  return lower.length >= prefix.length + suffix.length && lower.startsWith(prefix) && lower.endsWith(suffix);
}

function resolve(entries, byId, chain, rootOf, analyzerOf, fileName, clientLanguageId, projectRoot) {
  const name = fileName.split(/[\\/]/u).at(-1);
  let relative;
  if (projectRoot && path.isAbsolute(projectRoot) && path.isAbsolute(fileName)) {
    const normalize = (value) => path.posix.normalize(value.replaceAll("\\", "/"));
    const root = normalize(projectRoot).replace(/\/?$/u, "/");
    const file = normalize(fileName);
    if (file.startsWith(root) && name.includes(".")) relative = canonicalPattern(file.slice(root.length));
  }
  const matches = entries
    .map((entry) => ({ entry, specificity: specificity(entry, name, relative) }))
    .filter((match) => match.specificity >= 0);
  const bySpecificity = (left, right) => right.specificity - left.specificity;

  let primary = matches.filter((match) => match.entry.editorIdentity === "own").sort(bySpecificity)[0]?.entry;
  if (!primary && clientLanguageId && byId.has(clientLanguageId)) {
    const hint = byId.get(clientLanguageId);
    if (hint.analyzer !== "workbench" || !hint.match.patterns.length) primary = hint;
  }
  if (!primary && matches.length > 0) {
    const first = [...matches].sort(bySpecificity)[0].entry;
    primary = chain(first).find((link) => link.editorIdentity === "own") ?? rootOf(first);
  }
  if (!primary) return null;

  const primaryChain = chain(primary);
  const root = primaryChain.at(-1);
  const options = {};
  const variants = [];
  for (const link of [...primaryChain].reverse()) {
    Object.assign(options, link.options);
    if (link.kind === "variant") variants.push(link.id);
  }
  for (const { entry } of [...matches].sort((left, right) => left.specificity - right.specificity)) {
    if (variants.includes(entry.id) || entry.kind !== "variant" || entry.editorIdentity === "own") continue;
    if (rootOf(entry) !== root) continue;
    for (const link of [...chain(entry)].reverse()) {
      if (link.kind === "variant" && !variants.includes(link.id)) {
        Object.assign(options, link.options);
        variants.push(link.id);
      }
    }
  }
  return { entry: primary, root, analyzer: analyzerOf(primary), options, variants };
}

// ---------------------------------------------------------------------------------------------------------------------
// VS Code

const ICON = { light: "./icons/frog_normal.png", dark: "./icons/frog_normal.png" };

/** contributes.languages: one per entry with its own editor identity; its patterns join its files as filenamePatterns. */
export function vscodeLanguages(registry) {
  return registry.editorLanguages().map((entry) => {
    const language = { id: entry.id, aliases: entry.aliases ?? [entry.displayName, entry.id] };
    if (entry.match.extensions.length > 0) language.extensions = entry.match.extensions;
    if (entry.match.filenames.length > 0) language.filenames = entry.match.filenames;
    const patterns = globalPatterns(entry);
    if (patterns.length > 0) language.filenamePatterns = patterns;
    if (entry.icon === "frog") language.icon = ICON;
    const configuration = entry.editors.vscode?.configuration;
    if (configuration) language.configuration = `./${configuration}`;
    return language;
  });
}

/** contributes.grammars, with the embedded languages a grammar declares. */
export function vscodeGrammars(registry) {
  return registry.editorLanguages()
    .filter((entry) => entry.grammar && entry.grammar.kind !== "none" && entry.editors.vscode?.grammarPath)
    .map((entry) => {
      const grammar = {
        language: entry.id,
        scopeName: entry.grammar.scopeName,
        path: `./syntaxes/${entry.editors.vscode.grammarPath}`
      };
      if (entry.embeddedLanguages) grammar.embeddedLanguages = entry.embeddedLanguages;
      return grammar;
    });
}

/** contributes.semanticTokenTypes: each declared type falls back to its standard superType in every theme. */
export function vscodeSemanticTokenTypes(registry) {
  return registry.tokenTypes().map((type) => ({
    id: type.id,
    superType: type.superType,
    description: type.description ?? type.id
  }));
}

/** A grammar for a `base` entry: the base language's grammar under the entry's own scope name. */
export function baseGrammar(registry, entry) {
  const base = registry.chain(entry).slice(1).find((link) => link.grammar?.scopeName);
  return {
    $schema: "https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json",
    name: entry.displayName,
    scopeName: entry.grammar.scopeName,
    comment: `Generated by Editors/Language/generate.mjs from Editors/Languages/${entry.id}/language.json. `
      + `For now ${entry.displayName} reads as ${base.displayName}; its own rules come with the language.`,
    patterns: [{ include: base.grammar.scopeName }]
  };
}

/** A VS Code language-configuration.json from an entry's comments, brackets, quotes and indentation. */
export function vscodeLanguageConfiguration(entry) {
  const quotes = entry.quotes ?? ["\""];
  const brackets = entry.brackets ?? [];
  const comments = {};
  if (entry.comments?.line) comments.lineComment = entry.comments.line;
  if (entry.comments?.block) comments.blockComment = entry.comments.block;
  const configuration = {
    comments,
    brackets,
    autoClosingPairs: [
      ...brackets.map(([open, close]) => ({ open, close })),
      ...quotes.map((quote) => ({ open: quote, close: quote, notIn: ["string", "comment"] }))
    ],
    surroundingPairs: [...brackets, ...quotes.map((quote) => [quote, quote])]
  };
  if (entry.indentation) {
    configuration.indentationRules = {
      increaseIndentPattern: entry.indentation.increase,
      decreaseIndentPattern: entry.indentation.decrease
    };
  }
  return configuration;
}

/** What the VS Code client needs at run time (src/generated-registry.js). */
export function vscodeClientRegistry(registry) {
  const served = registry.editorLanguages().filter((entry) => registry.isServed(entry));
  return {
    schemaVersion: SCHEMA_VERSION,
    // Every editor language id this extension contributes, served or not: a language outside it is one the server
    // brought (froglet/languages) and the client adds by pattern.
    knownLanguages: registry.editorLanguages().map((entry) => entry.id),
    servedLanguages: served.map((entry) => entry.id),
    documentSelector: served.map((entry) => ({ scheme: "file", language: entry.id })),
    // Files of other languages that a program names (physics.h, words.rs, page.html): watched on the disk.
    namedFiles: registry.namedFiles(),
    tokenTypes: registry.tokenTypes().map((type) => ({ id: type.id, superType: type.superType }))
  };
}

// ---------------------------------------------------------------------------------------------------------------------
// JetBrains

/** The <fileType> elements: one per JetBrains file type; entries without one join their base's file type. */
export function jetbrainsFileTypes(registry) {
  const fileTypes = new Map();
  for (const entry of registry.entries) {
    if (entry.editorIdentity !== "own") continue;
    const owner = registry.chain(entry).find((link) => link.editors.jetbrains);
    if (!owner) continue;
    const key = owner.editors.jetbrains.fileType;
    if (!fileTypes.has(key)) fileTypes.set(key, { ...owner.editors.jetbrains, extensions: [], fileNames: [], ids: [] });
    const fileType = fileTypes.get(key);
    // The file type's own entry first (flet;fletx), then the entries that join it.
    const add = entry === owner ? "unshift" : "push";
    fileType.extensions[add](...entry.match.extensions.map((extension) => extension.slice(1)));
    fileType.fileNames[add](...entry.match.filenames);
    fileType.ids[add](entry.id);
  }
  return [...fileTypes.values()];
}

export function jetbrainsPluginXmlBlock(registry, indent = "        ", newline = "\n") {
  const lines = [`${indent}<!-- Generated by Editors/Language/generate.mjs from Editors/Languages: file types. -->`];
  for (const fileType of jetbrainsFileTypes(registry)) {
    lines.push(`${indent}<fileType`);
    lines.push(`${indent}    name="${xml(fileType.fileType)}"`);
    lines.push(`${indent}    language="${xml(fileType.language)}"`);
    lines.push(`${indent}    implementationClass="${xml(fileType.implementationClass)}"`);
    lines.push(`${indent}    fieldName="INSTANCE"`);
    const last = [];
    if (fileType.extensions.length > 0) last.push(`extensions="${xml(fileType.extensions.join(";"))}"`);
    if (fileType.fileNames.length > 0) last.push(`fileNames="${xml(fileType.fileNames.join(";"))}"`);
    lines.push(`${indent}    ${last.join(" ")}/>`);
  }
  return lines.join(newline);
}

export function jetbrainsGeneratedLanguages(registry) {
  const served = registry.entries.filter((entry) => registry.isServed(entry));
  const rules = [];
  for (const entry of served) {
    const languageId = registry.editorLanguageOf(entry);
    const own = entry.editorIdentity === "own";
    for (const extension of entry.match.extensions) rules.push(["SUFFIX", extension, languageId, own]);
    for (const filename of entry.match.filenames) rules.push(["NAME", filename, languageId, own]);
    for (const pattern of globalPatterns(entry)) rules.push(["PATTERN", pattern, languageId, own]);
  }
  const ruleLines = rules.map(([kind, text, id, own]) =>
    `        new Rule(Kind.${kind}, ${javaString(text)}, ${javaString(id)}, ${own})`);
  return `// Generated by Editors/Language/generate.mjs from Editors/Languages. Do not edit manually.
package com.frogengine.froglet.generated;

import java.util.List;
import java.util.Locale;

/**
 * The files froglet-lsp serves, from the language registry (LILYFRAME_FLETX_MOSS_PLAN.md §4.1), and the LSP language
 * id each one is opened with, chosen as froglet-lsp chooses it: the most specific rule of an entry with its own editor
 * language (Card.web.fletx is fletx, not the web variant's froglet), else the most specific rule of any entry. Variants
 * that only add options (*.web.flet) are served under their base's id: the server reads the options from the name.
 */
public final class FrogletGeneratedLanguages {
    private FrogletGeneratedLanguages() {
    }

    public enum Kind { SUFFIX, NAME, PATTERN }

    public record Rule(Kind kind, String text, String languageId, boolean ownLanguage) {
        public int specificity(String fileName) {
            String lower = fileName.toLowerCase(Locale.ROOT);
            String rule = text.toLowerCase(Locale.ROOT);
            switch (kind) {
                case NAME:
                    return lower.equals(rule) ? 1000 + rule.length() : -1;
                case SUFFIX:
                    return lower.length() > rule.length() && lower.endsWith(rule) ? rule.length() : -1;
                default:
                    int star = rule.indexOf('*');
                    String prefix = rule.substring(0, star);
                    String suffix = rule.substring(star + 1);
                    return lower.length() >= prefix.length() + suffix.length()
                        && lower.startsWith(prefix) && lower.endsWith(suffix) ? rule.length() - 1 : -1;
            }
        }
    }

    public static final List<Rule> SERVED = List.of(
${ruleLines.join(",\n")}
    );

    /** The LSP language id of a served file name, or null when froglet-lsp does not serve it. */
    public static String languageId(String fileName) {
        Rule best = null;
        int bestSpecificity = -1;
        for (int pass = 0; pass < 2 && best == null; pass++) {
            for (Rule rule : SERVED) {
                if (pass == 0 && !rule.ownLanguage()) {
                    continue;
                }
                int specificity = rule.specificity(fileName);
                if (specificity > bestSpecificity) {
                    best = rule;
                    bestSpecificity = specificity;
                }
            }
        }
        return best == null ? null : best.languageId();
    }

    public static boolean isServed(String fileName) {
        return languageId(fileName) != null;
    }
}
`;
}

function javaString(value) {
  return JSON.stringify(value);
}

function xml(value) {
  return value.replace(/&/gu, "&amp;").replace(/"/gu, "&quot;").replace(/</gu, "&lt;");
}

// ---------------------------------------------------------------------------------------------------------------------
// Neovim

/** The Neovim filetype of an entry: its editors.neovim.filetype, else its editor language id. */
export function neovimFiletype(registry, entry) {
  const own = registry.chain(entry).find((link) => link.editorIdentity === "own") ?? registry.rootOf(entry);
  return own.editors.neovim?.filetype ?? own.id;
}

export function neovimFtdetect(registry, extra) {
  const extension = [];
  const filename = [];
  const pattern = [];
  for (const entry of registry.editorLanguages()) {
    if (entry.editors.neovim?.detect === "provided") continue;
    const filetype = neovimFiletype(registry, entry);
    for (const value of entry.match.extensions) extension.push([value.slice(1), filetype]);
    for (const value of entry.match.filenames) filename.push([value, filetype]);
  }
  for (const [luaPattern, filetype] of extra.patterns) pattern.push([luaPattern, filetype]);
  const block = (rows, key) => rows.map(([name, filetype]) => `    ${key(name)} = ${luaString(filetype)},`).join("\n");
  return `-- Generated by Editors/Language/generate.mjs from Editors/Languages. Do not edit manually.
-- Froglet sources, interfaces, components and project files. MOSS has its own ftdetect/moss.lua (moss or css).
vim.filetype.add({
  extension = {
${block(extension, (name) => (/^[a-z_][a-z0-9_]*$/u.test(name) ? name : `[${luaString(name)}]`))}
  },
  filename = {
${block(filename, (name) => `[${luaString(name)}]`)}
  },
  pattern = {
${block(pattern, (name) => `[${luaString(name)}]`)}
  },
})
`;
}

/** lua/froglet/registry.lua: the filetypes froglet-lsp serves and the token types it may send. */
export function neovimRegistry(registry) {
  const filetypes = [...new Set(registry.editorLanguages()
    .filter((entry) => registry.isServed(entry))
    .map((entry) => neovimFiletype(registry, entry)))];
  const known = [...new Set(registry.editorLanguages().map((entry) => neovimFiletype(registry, entry)))];
  const tokenTypes = registry.tokenTypes()
    .map((type) => `    { id = ${luaString(type.id)}, super_type = ${luaString(type.superType)} },`).join("\n");
  return `-- Generated by Editors/Language/generate.mjs from Editors/Languages. Do not edit manually.
return {
  schema_version = ${SCHEMA_VERSION},
  -- The filetypes froglet-lsp attaches to.
  lsp_filetypes = { ${filetypes.map(luaString).join(", ")} },
  -- Every filetype the plugin knows; a language froglet/languages reports outside it is one a package brought.
  known_filetypes = { ${known.map(luaString).join(", ")} },
  -- The files of other languages that a program can name (physics.h, words.rs, page.html).
  named_files = { ${registry.namedFiles().map((extension) => luaString(extension.slice(1))).join(", ")} },
  token_types = {
${tokenTypes}
  },
}
`;
}

export function neovimBaseSyntax(registry, entry) {
  const base = registry.chain(entry).slice(1).find((link) => link.editors.neovim?.syntax === "provided")
    ?? registry.rootOf(entry);
  const own = neovimFiletype(registry, entry);
  return `" Generated by Editors/Language/generate.mjs from Editors/Languages/${entry.id}/language.json.
" ${entry.displayName} reads as ${base.displayName} until its own syntax exists.
if exists("b:current_syntax")
  finish
endif
runtime! syntax/${neovimFiletype(registry, base)}.vim
unlet! b:current_syntax
let b:current_syntax = "${own}"
`;
}

function luaString(value) {
  return JSON.stringify(value);
}
