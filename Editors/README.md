# Froglet Editor Tooling

> Configure the native frog executable for lsp, debug and run. The old managed server bundle lives at aa94f6bcfba4. See [native branch instructions](../HANDOVER-native.md) first.

## The language registry

Which files are which language, for the server and the three editors, is declared once in
`Languages/<id>/language.json` (schema `Languages/registry.schema.json`, version 1; LILYFRAME_FLETX_MOSS_PLAN.md §4).
A **language** has its own files and analyzer; a **variant** derives from a base, is recognised by an extension or a
file-name pattern, and adds options the analyzer receives.

| Entry | Kind | Files | Editor language | Analyzer, options |
|---|---|---|---|---|
| `froglet` | language | `*.flet` | `froglet` | Froglet |
| `froglet-interface` | variant of froglet | `*.fleti` | `froglet-interface` | Froglet, `contract` |
| `froglet-project` | language | `project.pad` | `froglet-project` | none (the extension's own checks) |
| `froglet-web`, `froglet-native` | variants | `*.web.flet(x)`, `*.native.flet(x)` | the base's | Froglet, `target` web or native |
| `froglet-mobile`, `-tablet`, `-desktop` | variants | `*.mobile.flet(x)`, ... | the base's | Froglet, `formFactor` |
| `fletx` | variant, reserved | `*.fletx` | `fletx` | Froglet, `markup` (not parsed yet: FROG2101) |
| `moss` | language | `*.moss` | `moss` | MOSS (LilyFrame's compiler) |

Options combine: `Card.web.fletx` is `fletx` with `markup` and `target=web`. A manifest is data only: its `analyzer`
names one of the server's (`froglet`, `moss`, `declarative`, `none`), never a file to load, and a workspace package
cannot replace a shipped language.

Workspace and `--languages` manifests are untrusted input (`LanguageRegistrySecurityTests`). Beyond the schema, the
server refuses: an id, extension, file name or pattern holding anything but letters, digits and `. _ + -` (no folder,
no `..`, no glob or Lua pattern character, no `:`); a token type that is a standard one; a package's variant of a
shipped language that names an analyzer (it may add options, not switch the analysis off). A file a shipped language
recognises stays that language's whatever a package's longer pattern says. Budgets refuse whole folders rather than
keep part of one: 256 KB per manifest, 64 manifests per folder, 256 sub-folders listed, 256 manifests and 4 MB per
load, 256 installed packages per workspace root; the initialize message read before the server starts is parsed only
when its headers end within 8 KB and its body is at most 16 MB.

**froglet-lsp** loads the registry shipped beside it (`languages/`), the folders given with `--languages <folder>` or
`FROGLET_LANGUAGES`, and the workspace's packages (`.froglet/languages/<id>/`, `.frog/packages/<name>/languages/<id>/`).
Each document goes to the analyzer its name says, with its options: a `.web.flet` is compiled for the web
(`std.platform` is the web one, `keys.web.flet` replaces `keys.flet`, and the web emitter's FLETJS diagnostics are
reported); `std.dom` and `std.json` are known to every file, as in `frog`. `froglet/languages` returns the registry,
the token legend and the refused manifests; the capability `experimental.frogletLanguages` announces it.

**MOSS** is analysed by LilyFrame's own compiler (`src/LilyFrame.Style`, referenced from the LilyFrame tree as
LilyFrame.FrogEngine does: `LILYFRAME_ROOT`, else a `LillyFrame` checkout beside this repository): its diagnostics
(LF codes, with their help), hover on tokens, styles and properties, completion of properties, states, breakpoints,
platforms and tokens, and semantic tokens (`styleName`, `designToken`). A server built without the LilyFrame tree says
so once per `.moss` file (FROG2102) and the grammars still colour it.

**Generated** by `Language/generate.mjs` from the registry, and checked by `--check`:

| Editor | Generated | Hand-written |
|---|---|---|
| VS Code | `package.json` languages, grammars (with `embeddedLanguages`), `semanticTokenTypes`, `onLanguage` events; `moss-language-configuration.json`; `syntaxes/moss.tmLanguage.json` (copied from `Languages/moss`); `syntaxes/fletx.tmLanguage.json`; `src/generated-registry.js` (the client's selector) | `src/froglet-languages.js` (the no-republish path), the Froglet grammars' generator (from `froglet-language.json`) |
| JetBrains | the `<fileType>` block of `plugin.xml` (between markers); `generated/FrogletGeneratedLanguages.java` (the files the LSP client hands the server and their language id) | file type classes, lexers, parsers |
| Neovim | `ftdetect/froglet.lua`, `lua/froglet/registry.lua` (LSP filetypes, token types), `syntax/fletx.vim` | `ftdetect/moss.lua` (moss or css), `syntax/froglet.vim`, `syntax/moss.vim`, `lua/froglet/languages.lua` |

`Language/froglet-language.json` stays the description of Froglet's syntax (keywords, types, natives) that the Froglet
grammars, snippets and documentation are generated from; the registry owns the identity, and the generation stops if
the two disagree on Froglet's extensions, comments or brackets.

**A language without republishing an extension.** A package in the workspace (`frog new language <id>` writes one in
`.froglet/languages/<id>/`: a manifest with the declarative analyzer and empty rules, and a corpus) is served as soon as
the folder is opened. The server reads the workspace folders from the client's first message, before it registers its
selectors and token legend. VS Code asks `froglet/languages`, caches basename rules and restarts
its client once when they change; Neovim adds their file names to `vim.filetype` and attaches the running
client; both show a package's own token types as the standard type each declares as its `superType`. JetBrains claims
only the generated list: a package's files are not handed to the server there.

**Installed workbench grammars.** In a `language.json` with `"analyzer": "workbench"`, use
`"match": { "patterns": ["data/current.calc", "archive/**/*.calc"] }` to select one file and a
directory tree. Paths start at the consuming project's `project.pad`. `current.calc` alone selects a
root file. `archive/*.calc` selects direct children. Only the final extension ignores case.
`*.calc`, `**/*.calc` and `"extensions": [".calc"]` each claim the entire suffix, even without a project.
The lists are alternatives. Leave `extensions` empty when only the named paths should match.

Project settings take precedence. Among installed grammars the server tries an exact path, a direct
child, the closest recursive directory and finally the suffix. Registry order breaks ties.
Use `/`, literal directory names and a final extension of 1–64 ASCII letters, digits or underscores
starting with a letter or underscore. `.flet`, `.fletx`, `.fleti`, `.fletproj` and `.pad` are reserved.
The editor registry rejects invalid selectors, patterns longer than 512 UTF-16 units and lists of more
than 64 patterns or extensions. The compiler skips invalid patterns and reads the first 64 entries
of each list. Other analyzers and variants keep the single-star basename syntax, e.g. `*.web.flet`.

**Corpus** (plan A16): `Languages/<id>/corpus/expect.json` says what each file beside it is and which diagnostic codes
it gets. `generate.mjs --check` resolves every file against the registry, the LSP tests (`LanguageCorpusTests`) open
each one in the server, and `Neovim/test/languages.lua` checks its filetype.

## MOSS and future languages

`.moss` is separate from `.flet`. LilyFrame defines two **explicit host-selected modes**: historical typed MOSS
(`tokens`, `style name extends`, nested states/breakpoints) and standard CSS web pass-through. Neither editors nor file
extensions choose the compiler mode. The same text can be valid in either mode: `style card { color:red }`, `tokens {}`
and `breakpoints {}` are also valid CSS selectors. Choose the **editor** language explicitly rather than infer the build
mode from highlighting. froglet-lsp analyses typed MOSS (see above); no MOSS editor formatter or `.moss`-to-Froglet
module provider exists here.

| Editor | Typed MOSS editing | Standard CSS editing |
|---|---|---|
| VS Code | Select `MOSS`; heuristic typed grammar with a CSS fallback. | Select built-in `CSS`; no MOSS grammar. |
| Neovim | Select `moss` (`moss_mode = 'typed'`, the default). | Select built-in `css` (`moss_mode = 'css'` before detection). |
| JetBrains | Experimental `MOSS` file type and shallow lexer. | When available, explicitly override the file type to the IDE's `CSS`; interactive integration is unverified. |

Editor settings affect highlighting and editor services only; the build/host still chooses the semantic mode explicitly.
MOSS highlighting can misclassify CSS and `//` in CSS values; use the pure CSS path for CSS. JetBrains' MOSS lexer does
not color typed `//` comments so it cannot consume a CSS custom-property value as a comment.

See each editor's README for setup and limitations. MOSS's grammar and editor configuration come from
`Languages/moss` (the registry), not from the Froglet-only metadata in `Language/froglet-language.json`. Language
packages are data read by the server's own analyzers, never a plugin-loading mechanism.

Editor integrations share a reviewed language description in `Language/froglet-language.json`. Schema version 14
tracks a curated set of implemented syntax, canonical/native types and interfaces, real-time/allocation properties,
both variable layouts, modules, classes, typed constructors, List/Map expressions, collection and integer-range loops,
`break`/`continue`, `project.pad` auto-includes, per-file `exclude`, snippets, and diagnostics. Native functions and
members carry structured signatures, ordered parameter documentation, variadic flags, safety metadata, and `.fleti`
discovery information. This metadata is not a complete compiler-syntax inventory or a promise of full grammar, semantic,
or LSP support in every editor. Current compiler features not fully described by it include interpolated strings, unit
literals, enums and `Result`, closures, contextual `match`, `if` expressions, and child-block builders; see the compiler
tests for their current behavior. Design-only syntax from `FROGLET_SPEC.md` is recorded separately and is not offered as
working syntax.

Regenerate committed editor artifacts from the repository root:

```bash
node Editors/Language/generate.mjs
node Editors/Language/generate.mjs --check
node Editors/Language/test-metadata.mjs
```

The drift test validates the metadata against its JSON Schema, then reads Froglet syntax/type facts, standard-library
and Core registrations, compiler/project/VM diagnostics, and the canonical `std.fleti`/`core.fleti` files.
Generation copies
those interfaces into both plugin packages and derives member signatures and parameter documentation from them.
Update the implementation first, then update the metadata and regenerate both editors when the language grows.
The shared class metadata also records the `Froglet.Sdk` `*Flet`/`Get*` naming contract and its current lack of
host-invoked real-time certification.

Both installable plugins also expose the standalone Core runner without adding language metadata. Their run actions
select VM or IL, support an optional named function with repeatable scalar arguments, and pass console output through
unchanged. VM function mode initializes the module, preserves globals, and gives initialization and invocation
independent instruction budgets. Whole-file non-Core scripts select a typed .NET IL module initializer; Core host
scripts use a visible VM fallback. Function mode rejects Core window projects in both backends. IL never claims to
have a budget unless one is selected: off is the recommended native-performance default, safe provides approximate
low-overhead loop/recursion protection, and exact provides deterministic VM-equivalent opcode accounting. All
Froglet bytecode opcodes, including dynamic values, classes, collections, native members, and references, are
IL-capable; remaining backend gaps are host integration, source-mapped diagnostics, caching, and AOT.
