# Froglet Editor Tooling

Editor integrations share a reviewed language description in `Language/froglet-language.json`. Schema version 6
tracks implemented syntax, canonical/native types and interfaces, real-time/allocation properties, both variable
layouts, modules, classes, typed constructors, List/Map expressions, collection and integer-range loops,
`break`/`continue`, `froglet.fletproj` auto-includes, per-file `exclude`, snippets, and diagnostics. Native functions
and members carry structured signatures, ordered
parameter documentation, variadic flags, safety metadata, and `.fleti` discovery information. Design-only syntax
from `FROGLET_SPEC.md` is recorded separately and is not offered as working syntax.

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
select VM or IL, support optional strict-function/repeatable arguments and window/instruction options, and pass
console output through unchanged. Whole-file IL-preferred execution visibly falls back to VM until IL module
initializers exist; strict function IL never falls back and still rejects Core/native/event code.
