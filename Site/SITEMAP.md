# The map of froglet.run

2026-12-22. 433 pages: 287 are written, 146 are to write (`coverage/pending.txt`). The map is in two tables.
`coverage/pages.tsv` has the pages, in reading order, with their level, their title and their group.
`coverage/entries.tsv` has the entries of the menu and the parts under each. This page says what each part is for.

| Entry | Part | Pages | What a reader finds there |
|---|---|---:|---|
| The front | `index`, `install`, `compare/index`, `benchmarks`, `enterprise`, `search`, `404` | 7 | what Froglet is, beside the other languages, with its figures |
| **Learn** | The Book, `book/` | 35 | 27 chapters in 8 parts, read in order, and five appendices |
| | Field Notes, `notes/` | 64 | a short program for each subject or each task, for whoever already codes |
| **Language** | Reference, `reference/` | 76 | every rule of the language |
| | Error codes, `reference/diagnostics/` | 24 | how to read an error, and every code with its cause and its repair |
| **Library** | `std/` | 32 | the modules that come with frog |
| | Canon, `canon/` | 21 | a base library in packages |
| **Tools** | `tools/` | 64 | the frog command, project.pad, packages, frogpkg, the editors |
| **Guides** | The web, `web/` | 11 | screens, pages, styles, and what a browser runs |
| | Shaders, `shaders/` | 9 | the DEW language |
| | Other languages, `ffi/` | 19 | Froglet calls C, Rust, Python, Java; they call Froglet; .NET |
| | Platforms, `platforms/` | 6 | one program for several systems |
| | Security, `security/` | 11 | what is guaranteed, what a project may allow, and what is not held |
| | Your own syntax, `workbench/` | 7 | grammars, words and modules of one's own |
| | Speed and memory, `perf/` | 13 | what is fast, how to measure, how to write fast code |
| **Inside Froglet** | `backends/`, `internals/`, `selfhost/`, `history/`, `changelog/`, `contributing`, `glossary` | 34 | how Froglet is made, and how it was made |

The interface that is being made shows the five entries in bold at the top of every page, with the search, the language
and the theme. Each one opens a page that shows its pages by group, so that any subject is two clicks away from the
home page; "Inside Froglet" and the glossary are in the footer and at the end of the guides. The build does not read
`entries.tsv` nor the groups yet: today's pages have the old menu. Not counted either: `compare/<language>`, 20 pages to
make from `data/comparison.json`.

## Rules

- **An address does not change.** The id of a page is its path under `content/en/` and in the links. A page may get
  another title, another group or another place in the order. When one is dropped, `coverage/redirects.tsv` says where
  its links go: eight pages that were planned and never written are there.
- **One home for each subject.** `coverage/features.jsonl` gives each feature one page, the one that documents it, and
  the others that mention it and link there.
- **One folder for each language**, with the same ids: `content/en/` is the source, and a page without a translation
  shows the English one and says so.
- **What belongs to LilyFrame goes to lilyframe.dev**: the MOSS language, FrogLight and its grants, the reports of its
  host, Scalpel, Unbound. `coverage/elsewhere.jsonl` keeps the rows that left for that reason. Two pages stay here,
  because frog itself reads MOSS: `web/moss`, how a screen uses a style sheet, and `reference/diagnostics/moss`, the
  codes that frog prints, until lilyframe.dev has them.
- pond and Ribbit Language Studio get one sentence each, and no page.

## The attic

`attic/` keeps, with their history, what left the site on 2026-12-10: the pages on LilyFrame, FrogLight, Scalpel and the
other tools of the engine, the old pages of the Book that were merged into a chapter, their examples, and
`attic/coverage/features-removed.jsonl`, the features they documented. It is where lilyframe.dev can start from.
