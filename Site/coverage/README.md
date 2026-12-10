# Coverage matrix of the Froglet documentation site

The site must document every feature of the Froglet language and of what a Froglet user meets (toolchain, packages,
frogpkg, editors, FFI, backends, security, platforms, self-hosting, performance). This folder proves it.

Since 2026-12-10 the site is a book: The Book (8 parts, 27 chapters, `parts.tsv`), Field Notes (`notes/`) and the
Reference (`reference/`, `std/`, `tools/`, diagnostics). What is not the language (the UI toolkit, the engine, the
desktop apps and their tools) left the site: its pages, examples and merged sources are under `Site/attic/`, and its
764 features under `Site/attic/coverage/features-removed.jsonl`. The fletx and MOSS expressions stay in the Reference.

## Files

- `features.jsonl` — one feature a line: `id`, `title`, `area`, `status`, `part` (the reading pass that found it),
  `sources` (files with sections or lines, commit shas), `doc` (what the page must say: syntax, flags, codes, limits
  per tier), `example` (an idea for a runnable example and its output), `caps` (capabilities the example needs),
  `page` (the page that documents it), `also` (pages that mention it and link to the home page).
- `parts.tsv` — the parts of the book: numeral, title, blurb, and its chapters in order; `@feat/x` after a chapter
  that documents a branch not merged into `main`.
- `pages.tsv` — every page of the site: id (its path under `Site/content/en/`, the English source; translations live under `Site/content/<language>/`), level (beginner, intermediate,
  advanced, reference, internals, all) and title.
- `sources.md` — every source that was read to build the matrix (plans, design documents, handovers, Docs pages,
  READMEs, QUESTIONS files, logs and benchmark reports, and the commit subjects of every branch of froglet,
  lilyframe and the satellite repositories), with the reading pass that read it.

## Status values

| Status | Meaning on the page |
|---|---|
| `main` | In Froglet's `main`: documented as available |
| `branch:<name>` | Pushed on a branch not merged yet: documented with an "upcoming" badge naming the branch |
| `partial:<what>` | Available with the limit named: the limit is written on the page |
| `planned` | Decided or designed, no code yet: documented in the page's "planned" section |
| `superseded:<id>` | Replaced: the page says by what |
| `removed` | Gone: the changelog and the history say when and why |

## The check

The site's build fails when:

1. a feature has no `page`, or its page is not in `pages.tsv`;
2. a page of `pages.tsv` does not exist as `Site/content/en/<page>.fletx` and is not listed in `pending.txt`, or a
   page listed in `pending.txt` exists (the list must stay honest);
3. a written page does not declare, in its `// covers:` lines, every feature whose home it is;
4. a page declares a feature that is not in `features.jsonl`;
5. an example of a page does not run with its expected result (through the runnable-code component's runner core).

Checks 1 to 4 are `SiteCoverageTests` in `Tests/Froglet.Tests`; check 5 comes with the examples. The site is
complete when `pending.txt` is empty.

## How the matrix was built (2026-12-06)

Seven reading passes, each writing its rows in the same format:

| Pass | Sources |
|---|---|
| A | `FROGLET_SPEC.md` §1–13, the standard library interfaces and implementations, `Docs/froglet` (json, memory, reference safety, overloads), `Docs/collections.md`, every example under `Examples/Froglet` |
| B | `FROGLET_SPEC.md` §14 to the end, `FROGLET_DELIVERED_FEATURES.md`, the roadmap and the next-implementations plan, `Docs/froglet` (C ABI, FFI ownership and mutants, DOM, web, embedding protocol, GPU, platforms, security, WASM playground), `Docs/platforms`, `Docs/PLATFORMS-DESIGN.md`, `Docs/DESIGN-LANG-WORKBENCH.md`, `EngineContracts`, the FFI, JS, mobile and platform examples, the backends' code |
| C | The `frog` CLI's code (every command and flag), every other tool under `Tools/`, `Docs/MANIFEST.md`, `PACKAGES.md`, `FROGPKG.md`, `PUBLISHING.md`, `froglet-packaging.md`, `DESIGN-FROGPKG.md`, the guide, `Examples/FrogPackages`, every package under `Packages/`, `deploy/`, `installer/`, the registry and the package client, the editors and their handoffs, the debug adapter, root HANDOVER, QUESTIONS and VERIF files, benchmark reports, the diagnostic catalogue |
| D | All 1,001 commit subjects of froglet's 52 branches (bodies where the subject was vague), the 19 branches not merged into `main`, versions |
| E | LilyFrame: every document about Froglet, fletx, MOSS, FrogLight, the Froglet DOM, site mode, the web target and the C APIs; the branches `feat/fletx-moss` and `feat/moss-frogpkg`; every matching commit subject of its 2,474 commits |
| F | frog-docs, frog-site, frog-graph (Tadpole), frog-gpu, frog-memory, frog-work, and FrogEngine-CPP, FrogEngine-Csharp and EcoleAce where they touch Froglet: documents and commit subjects; the coordination notes and the decision log |
| G | The implementation, component by component, for "How Froglet works" |

The diagnostic codes were extracted by script from the code (`codes-main.txt`: 469 codes in `main`); the
diagnostics index is generated from `frog explain --json`, so no code is written by hand.

## Summary (2026-12-06, froglet main 1faa9c3)

| Part | Pages | Features homed | main | branch | partial | planned | superseded/removed |
|---|---|---|---|---|---|---|---|
| index | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| learn | 16 | 0 | 0 | 0 | 0 | 0 | 0 |
| from | 6 | 0 | 0 | 0 | 0 | 0 | 0 |
| book | 47 | 10 | 10 | 0 | 0 | 0 | 0 |
| by-example | 41 | 12 | 10 | 2 | 0 | 0 | 0 |
| cookbook | 21 | 7 | 7 | 0 | 0 | 0 | 0 |
| build | 5 | 5 | 5 | 0 | 0 | 0 | 0 |
| reference | 91 | 254 | 233 | 9 | 9 | 3 | 0 |
| std | 23 | 75 | 57 | 9 | 5 | 4 | 0 |
| tools | 61 | 566 | 496 | 14 | 27 | 24 | 5 |
| ffi | 15 | 62 | 51 | 2 | 4 | 5 | 0 |
| backends | 8 | 34 | 24 | 3 | 4 | 3 | 0 |
| ui | 11 | 105 | 42 | 54 | 3 | 6 | 0 |
| web | 6 | 34 | 28 | 2 | 3 | 1 | 0 |
| security | 10 | 65 | 53 | 9 | 2 | 1 | 0 |
| platforms | 8 | 43 | 31 | 0 | 5 | 7 | 0 |
| workbench | 7 | 44 | 28 | 0 | 9 | 7 | 0 |
| perf | 12 | 86 | 72 | 5 | 5 | 4 | 0 |
| lilyframe | 15 | 479 | 364 | 0 | 83 | 20 | 12 |
| internals | 19 | 147 | 131 | 11 | 4 | 1 | 0 |
| selfhost | 1 | 3 | 1 | 0 | 1 | 1 | 0 |
| history | 4 | 22 | 10 | 1 | 2 | 4 | 5 |
| changelog | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| glossary | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| search | 1 | 0 | 0 | 0 | 0 | 0 | 0 |
| contributing | 1 | 16 | 13 | 1 | 0 | 2 | 0 |
| **all** | **432** | **2069** | 1666 | 122 | 166 | 93 | 22 |

Features only on branches not merged into main, by branch:

- `feat/fletx-moss`: 84
- `feat/caps-fletmod`: 6
- `feat/frogpkg-ui`: 5
- `feat/caps-grants`: 4
- `claude/frog-bind-96f1ad`: 3
- `feat/caps-forbid`: 3
- `feat/project-creator`: 3
- `feat/owner-names`: 2
- `perf/vm-il-memory`: 2
- `perf/native-compile-speed`: 2
- `feat/froglet-tracy`: 2
- `perf/native-c`: 1
- `feat/std-packages`: 1
- `feat/packs`: 1
- `feat/tool-commands`: 1
- `perf/native-alloc`: 1
- `feat/moss-frogpkg`: 1
