# Froglet documentation

> Historical descriptions of the managed implementation refer to aa94f6bcfba4. See [native branch instructions](../HANDOVER-native.md) first.

To build Froglet from its sources, or to find your way in the folders, read [`BUILDING.md`](BUILDING.md).

The site offers two entry points, in English:

- [`index.html`](index.html) — **generated reference index**: keywords, operators, API signatures, members, events, snippets and diagnostics present in the selected metadata.
- [`guide/index.html`](guide/index.html) — **hand-written explanatory guide**: how the language works, examples, host integration and an honest state of the features.

The guide uses only semantic HTML, local CSS and a small local JavaScript script. It opens from `file://`, works offline and loads no CDN, font or UI kit. To publish both pages, copy the whole `Docs/` folder, not just its HTML files: the guide's styles and script are in `guide/`.

## Generated reference

Do not edit `Docs/index.html` directly. It is produced by:

```bash
node Editors/Language/generate.mjs
```

The reference consumes `Editors/Language/froglet-language.json` and the selected `.fleti` files. This metadata serves as an index for the tools; it is neither the compiler's complete inventory nor a proof that each contract honors every runtime semantic or every backend. At the snapshot described here, the counters show 25 types and 138 listed diagnostics, but they leave out, among others, the unit types and the `FLET27xx` and `FLET1801` diagnostics.

The check command:

```bash
node Editors/Language/generate.mjs --check
```

compares the generated artifacts with the metadata and interface inputs. It detects generation drift; **it does not test the Froglet compiler and does not certify completeness or semantic conformance**. `npm test` in `Editors/VSCode` runs this same generation check.

## Explanatory guide

The guide is maintained by hand in `Docs/guide/index.html`, `styles.css` and `guide.js`. It must keep the integrated implementation apart from design proposals:

1. `FROGLET_DELIVERED_FEATURES.md`, with the corresponding tests and code, is the positive reference for delivered behavior.
2. `FROGLET_SPEC.md` also describes targets and may include future items.
3. The roadmap contains historical or contradictory sections; do not use it on its own as the state of the features.

At this development snapshot, the inventory reports 693 passing Froglet tests at audit point A4/A5/A6. This number does not announce a stable 0.2 release. A2 closures, `async/await`, `Result`/`match`, the Froglet JS/WASM backends, `.fbc` loading and persistent AOT must not be presented as available until they are integrated and verified on the current branch.

The guide links to the [generated reference](index.html), the [delivered inventory](../FROGLET_DELIVERED_FEATURES.md), the [specification](../FROGLET_SPEC.md) and the [roadmap](../FROGLET_IMPLEMENTATION_ROADMAP.md). The repository links work from the local tree and the repository views; a publication that contains only `Docs/` cannot provide the Markdown files at the root.

## Local benchmarks

[`frog bench`](froglet/bench.md) compares trusted local programs, checks
their outputs and reports build time, execution time and optional peak RSS.

## Language workbench

[`LANG-WORKBENCH.md`](LANG-WORKBENCH.md) is the reference of the language workbench: the `language.json` manifest,
the `.fgram` file, `frog lower`, the editor features and the `FLW` codes, as the current code accepts and does them.
[`DESIGN-LANG-WORKBENCH.md`](DESIGN-LANG-WORKBENCH.md) is its design, with what is planned and not built.

## Froglet in an application of any language

[`froglet/embed.md`](froglet/embed.md): `frog embed` makes a page or a script that a program in C, C++, C#, Rust, Python
or a game engine opens, with its values, its functions and its styles.

## What Froglet guarantees

[`froglet/guarantees.md`](froglet/guarantees.md) says, per backend, what a program that compiles is guaranteed, what
still fails when it runs, what is trusted without being checked, and the known gaps; each line names the test or the
handover that shows it. `frog audit` lists a project's own trusted places (`../Examples/Froglet/audit/README.md`).
