# Froglet documentation site: map of the parts

2026-12-10. The site is a book with three doors. Page ids are the paths under `Site/content/en/` without the
extension; the coverage matrix (`Site/coverage/`) points every feature at one of them. Only the language and its tools
are documented here: the engine, the UI host and their tools (LilyFrame, FrogLight, Scalpel, Tadpole, the inspector)
have left the site, their pages kept in `Site/attic/` (below).

Every page states its level and its prerequisites. Every code block runs: on the page through the code runner's
markup (`data-coderun="2"`), and in the site's build (`node Site/tools/build.mjs --check`), so a broken example fails
the build.

## The three doors

| Door | Path | Content |
|---|---|---|
| The Book | `book/` | 27 chapters in 8 parts, read in order (`coverage/parts.tsv`): I First hops (1–5), II Shapes of data (6–10), III Many things at once (11–13), IV Sharing and changing (14–16), V When things go wrong (17–18), VI Bigger programs (19–21), VII At the same time (22–23), VIII Out of the pond (24–27); a foreword, an introduction and appendices A–E. Beginners start at chapter 1: "New to programming" margin notes replace the old Learn part, and "Coming from …" margin notes the old Coming from part |
| Field Notes | `notes/` | Short programs that do one thing, one topic or one task a page: what By example and the Cookbook were, and the two build-it-yourself projects (a command-line tool, a published library) |
| Reference | `reference/`, `std/`, `tools/`, and `ffi/`, `backends/`, `web/`, `security/`, `platforms/`, `workbench/`, `perf/`, `internals/`, `selfhost/`, `history/`, `changelog/`, `contributing/`, `glossary`, `search` | Every rule of the language (with the `.fletx` markup expressions), the diagnostics index (`reference/diagnostics/`, generated), the standard library (`std/`, its own tab), the frog tool (`tools/`, its own tab), and the deeper parts |

A chapter whose subject waits on a branch carries the Upcoming badge with the branch's name (`parts.tsv`:
`book/13-iterators@feat/iterator-chains`), and its examples are marked not run (`"run": false` and a reason) until
main compiles them; they were checked with that branch's compiler when written.

## The attic

`Site/attic/` keeps, with their history, what left the site on 2026-12-10: `pages/` (LilyFrame, UI, FrogLight,
Scalpel, Tadpole, the inspector, benchmarks, the game and desktop-app projects, Learn and Coming from, the sources of
phase 2's margin notes), `merged/` (the old Book pages merged into a chapter, as they were), `examples/` and
`coverage/features-removed.jsonl` (the features those pages documented).
