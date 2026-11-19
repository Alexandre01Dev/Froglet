# Froglet Editor Tooling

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
