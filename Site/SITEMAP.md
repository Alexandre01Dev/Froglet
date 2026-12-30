# The map of froglet.run

2026-12-24. 427 pages: 420 are written, 7 are to write (`coverage/pending.txt`). The map is in two tables.
`coverage/pages.tsv` has the pages, in reading order, with their level, their title and their group.
`coverage/entries.tsv` has the entries of the menu and the parts under each. This page says what each part is for.

| Entry | Part | Pages | What a reader finds there |
|---|---|---:|---|
| The front | `index`, `install`, `compare/index`, `benchmarks`, `enterprise`, `search`, `404` | 7 | what Froglet is, beside the other languages, with its figures |
| **Learn** | The Book, `book/` | 35 | 27 chapters in 8 parts, read in order, and five appendices |
| | Field Notes, `notes/` | 65 | a short program for each subject or each task, for whoever already codes |
| **Language** | Reference, `reference/` | 74 | every rule of the language |
| | Error codes, `reference/diagnostics/` | 22 | how to read an error, and every code with its cause and its repair |
| **Library** | `std/` | 30 | the modules that come with frog |
| | Canon, `canon/` | 21 | a base library in packages |
| **Tools** | `tools/` | 64 | the frog command, project.pad, packages, frogpkg, the editors |
| **Guides** | The web, `web/` | 11 | screens, pages, styles, and what a browser runs |
| | Shaders, `shaders/` | 9 | the DEW language |
| | Other languages, `ffi/` | 21 | Froglet calls C, Rust, Python, Java and C#; they call Froglet |
| | Platforms, `platforms/` | 6 | one program for several systems |
| | Security, `security/` | 11 | what is guaranteed, what a project may allow, and what is not held |
| | Your own syntax, `workbench/` | 8 | grammars, words, modules and generated code of one's own |
| | Speed and memory, `perf/` | 13 | what is fast, how to measure, how to write fast code |
| **Inside Froglet** | `backends/`, `internals/`, `selfhost/`, `changelog/`, `contributing`, `ai`, `author`, `glossary` | 32 | how Froglet is made, and how to take part |

The build reads the two tables (`tools/pages.mjs`): the menu of a page has the pages of its part, by group. The
pages of a group stand together in `pages.tsv`. Not counted: `compare/<language>`, 20 pages to make from
`data/comparison.json`.

## Rules

- **An address does not change.** The id of a page is its path under `content/en/` and in the links. A page may get
  another title, another group or another place in the order. When one is dropped, `coverage/redirects.tsv` says where
  its links go: 19 pages are there.
- **One Froglet, one `frog`.** The pages say what it does today, without the history of the project. What is decided and
  not there has one line: "Not in frog yet."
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
