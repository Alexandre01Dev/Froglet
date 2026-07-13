# Froglet Language for Visual Studio Code

This extension provides incremental editor support for FrogEngine's `.flet` scripts. Its grammar, language
configuration, snippets, keywords, native functions, and event names are generated from the shared metadata under
`Editors/Language`.

Features include:

- syntax highlighting for implemented keywords, `null`, literals, annotations, and canonical/native type names;
- comment toggling, automatic closing pairs, brace matching, and four-space block indentation;
- generated snippets for functions, conditionals, and loops;
- context-aware completion for implemented keywords, canonical types, `game.*` events, standard-library/Core globals,
  top-level functions, typed parameters, globals, and lexically visible local variables;
- exact `String` and `Sprite` member completion with signatures and real-time/allocation status;
- source/native import-path completion, exposing only explicitly exported source functions;
- grouped (`module.{one, two}`) and wildcard (`module.*`) import expansion and conflict diagnostics;
- imported function completion with signatures, cross-file definitions, references, and collision-checked rename;
- conservative module diagnostics for invalid/private imports, cycles, conflicts, invalid exports, and executable
  declarations in imported files;
- conservative quick fixes for adding unambiguous literal or `createSprite(...)` type annotations;
- entry-module class parsing, constructor/type completion, `this`, typed fields and methods, member completion,
  definitions, references, and rename;
- suppression of completion inside comments and strings.

## Source module root

Froglet resolves every source import from the entry file directory, including imports made transitively by another
module. Set `froglet.entryFile` to the entry script path relative to the workspace folder when the entry file is not
at the workspace root:

```json
{
  "froglet.entryFile": "Examples/Froglet/modules/main.flet"
}
```

When the setting is empty, the extension uses the workspace folder as the entry directory. For a loose file outside
a workspace, it falls back to that file's directory. Native paths from shared metadata take precedence over source
module paths with the same qualified name.

## Initial classes

Entry scripts can declare classes with literal `var`/`const` field defaults and instance methods. The extension adds
declared class names to type and constructor completion, resolves `this`, and offers class fields and methods for
annotated or constructed receivers. Constructor completion is marked as allocating and unsafe in real-time callbacks.
Fields are documented as mutable or read-only; object equality and hashing are identity-based and do not derive from
field values. Method real-time safety is shown as compiler-validated because it depends on the transitive call graph.

## Build and test

The extension has no runtime or test dependencies beyond Node.js and VS Code:

```bash
cd Editors/VSCode
npm run generate
npm test
npm run check
```

Package a VSIX with `npm run package`. That command downloads or uses `@vscode/vsce`; normal development and tests
do not require it. Press F5 from a VS Code workspace opened at `Editors/VSCode` to run an Extension Development Host.

## Install in Visual Studio Code

1. Open the Extensions view.
2. Select the **...** menu and **Install from VSIX...**.
3. Choose the `.vsix` file from `Editors/VSCode/`.
4. Reload VS Code if prompted, then open a `.flet` file.

The equivalent command-line installation is `code --install-extension path/to/froglet-language-0.3.0.vsix`.

## Current limits

Completion uses lightweight document and workspace scanners rather than compiler semantic data. They understand
annotations, lexical blocks, top-level functions, event/function parameters, simple initializer types, supported
member chains, grouped/wildcard imports, exported functions, and initial entry-module classes. Module navigation
indexes `.flet` files below the configured entry
directory and hides private functions from other files. Rename supports direct function calls, imports, exports, and
recursion; it does not rename files or module path segments. Module diagnostics are conservative editor-side checks,
not a replacement for compiler diagnostics. Third-party native modules require shared metadata before their paths are
recognized. Class support intentionally excludes imports/exports, custom constructor arguments, inheritance, static
members, and file/module rename. Untyped values remain `Any`, and member completion stays conservative. Casts, type
guards, generics, String interpolation, and native property assignment are intentionally excluded.
