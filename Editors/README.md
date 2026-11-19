# Froglet Editor Tooling

## MOSS and future languages

`.moss` is separate from `.flet`. LillyFrame defines two **explicit host-selected modes**: historical typed MOSS
(`tokens`, `style name extends`, nested states/breakpoints) and standard CSS web pass-through. Neither editors nor file
extensions choose the compiler mode. The same text can be valid in either mode: `style card { color:red }`, `tokens {}`
and `breakpoints {}` are also valid CSS selectors. Choose the **editor** language explicitly rather than infer the build
mode from highlighting. No MOSS semantic LSP, editor formatter, or `.moss`-to-Froglet module provider exists here.

| Editor | Typed MOSS editing | Standard CSS editing |
|---|---|---|
| VS Code | Select `MOSS`; heuristic typed grammar with a CSS fallback. | Select built-in `CSS`; no MOSS grammar. |
| Neovim | Select `moss` (`moss_mode = 'typed'`, the default). | Select built-in `css` (`moss_mode = 'css'` before detection). |
| JetBrains | Experimental `MOSS` file type and shallow lexer. | When available, explicitly override the file type to the IDE's `CSS`; interactive integration is unverified. |

Editor settings affect highlighting and editor services only; the build/host still chooses the semantic mode explicitly.
MOSS highlighting can misclassify CSS and `//` in CSS values; use the pure CSS path for CSS. JetBrains' MOSS lexer does
not color typed `//` comments so it cannot consume a CSS custom-property value as a comment.

See each editor's README for setup and limitations. MOSS editor files are independent of the Froglet-only generated
metadata in `Language/froglet-language.json`; they are not generated Froglet artifacts. User-defined language packages,
registration and a language-server protocol are future work, not an arbitrary plugin-loading mechanism.

Editor integrations share a reviewed language description in `Language/froglet-language.json`. Schema version 14
tracks a curated set of implemented syntax, canonical/native types and interfaces, real-time/allocation properties,
both variable layouts, modules, classes, typed constructors, List/Map expressions, collection and integer-range loops,
`break`/`continue`, `froglet.fletproj` auto-includes, per-file `exclude`, snippets, and diagnostics. Native functions and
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
