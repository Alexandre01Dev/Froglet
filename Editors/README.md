# Froglet Editor Tooling

Editor integrations share a reviewed language description in `Language/froglet-language.json`. Schema version 4
tracks implemented syntax, canonical and native types, native globals and members, real-time/allocation properties,
events, grouped and wildcard source-module imports, entry-module classes, snippets, and diagnostic codes. Design-only
syntax from `FROGLET_SPEC.md` is recorded separately and is not offered as working syntax.

Regenerate committed editor artifacts from the repository root:

```bash
node Editors/Language/generate.mjs
node Editors/Language/generate.mjs --check
node Editors/Language/test-metadata.mjs
```

The drift test reads the Froglet syntax and type facts, standard-library registrations, event names, compiler and VM
diagnostics, and Core native registrations. Update the implementation first, then update the metadata and regenerate
both editors when the language grows. Native import paths are generated from each symbol's module and name, so they
cannot drift from global native completion.
