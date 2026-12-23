# What the site covers

The site documents everything that Froglet has. This folder says what that is, which page covers it, and proves it.

```bash
node Site/coverage/check.mjs                 # every file here against the others and against the pages
node Site/coverage/check.mjs --write         # the same, and writes covers.tsv again
node Site/coverage/check.mjs --owed          # the same, and the rows that written pages do not declare yet
node Site/coverage/check.mjs web/state       # what one page must cover, for whoever writes it
```

## The files

| File | One line for each | Columns or fields |
|---|---|---|
| `pages.tsv` | page of the site, in reading order | `page` (its path under `content/en/`, which never changes), `level` (beginner, intermediate, advanced, reference, internals, all), `title`, `group` (the heading it is under in the menu of its part; empty in a part without groups) |
| `entries.tsv` | part of the site | `entry` (of the menu), `part` (a short name), `title`, `pages` (ids, and folders that end with `/`; the longest match wins) |
| `parts.tsv` | part of the Book | its numeral, title, blurb and chapters |
| `pending.txt` | page that is not written | its id |
| `redirects.tsv` | page that was dropped | `from`, `to`, `why` |
| `features.jsonl` | feature | below |
| `covers.tsv` | page | `rows` (the features whose home it is), `also` (those it mentions); written by `check.mjs --write`, never by hand |
| `elsewhere.jsonl` | feature that no page of this site covers | the fields of `features.jsonl`, and `to` and `why`: where it is documented instead |
| `glossary.tsv` | word of the glossary | `id`, `term`, `definition` |
| `diagnostics-extra.jsonl` | error code to correct or to complete on the pages of codes | read by `tools/diagnostics.mjs` |
| `sources.md` | file that was read to build this | |

A row of `features.jsonl` has: `id`, `title`, `area`, `status`, `part` (the pass that found it), `sources` (files with
their lines, commits, or "run:" and what was run), `doc` (what the page must say), `example` (an idea of one), `caps` (the
capabilities the example needs), `page` (its home, the page that documents it) and `also` (the pages that mention it and
link there).

## Statuses

| Status | What it says | On the page |
|---|---|---|
| `main` | in `main` | documented |
| `main:csharp` | in `main`, in the C# code only: the C# frog, or a .NET program that hosts Froglet | documented, and the first line says which frog has it |
| `partial:<limit>` | there, but for what the limit says | the limit is on the page |
| `branch:<name>` | on a branch that is not merged | `<Upcoming branch="<name>">` |
| `planned` | decided or designed, not made | `<Planned>` |
| `superseded:<id>` | replaced | says by what |
| `removed` | gone | the history says when and why |

The passes A to G are of 6 December: their rows describe the C# compiler and its virtual machine unless they say
otherwise. The pass H is of 22 December, and describes the frog written in Froglet at 0e6089a8. When a row of A to G and
a row of H disagree, believe H. Check every row against the source before writing.

## What is checked

`check.mjs` ends with exit code 1 when one of these is false:

1. each page is once in `pages.tsv`, in one part, and the pages of a group are together;
2. the chapters of `parts.tsv` are those of `pages.tsv`, in the same order;
3. `pending.txt` lists the pages that are not written, and no other;
4. each dropped page leads to a page that exists, and no page links to a dropped one;
5. a row has a title, a text, a source, a known status, and pages that exist; no `branch:` status names a merged branch;
6. a written page declares, on its `// covers:` lines, only rows that exist;
7. each `<Term>` has its word;
8. `covers.tsv` says what `features.jsonl` says.

It counts, without refusing them, the rows that a written page does not declare yet. `SiteCoverageTests`
(`Tests/Froglet.Tests`, with .NET) does refuse them: it passes again when each page that was written before a row has been
corrected. The site is complete when `pending.txt` is empty and that count is zero.

## To add something

- **A page**: a line in `pages.tsv` at its place, its id in `pending.txt`, the rows it covers. A chapter of the Book goes
  into `parts.tsv` too.
- **A feature**: a row in `features.jsonl`, with the page that documents it as its home, then `check.mjs --write`.
- **A page to drop**: take it out of `pages.tsv` and `pending.txt`, say in `redirects.tsv` where it leads, give its rows
  another home, change the links to it. Its id is not used again.
- **A branch that is merged**: `check.mjs` names the rows whose status has to change.

## The passes

| Pass | Date | What was read |
|---|---|---|
| A | 6 Dec 2026 | the specification, sections 1 to 13, the interfaces and the code of std, the examples |
| B | 6 Dec 2026 | the rest of the specification, C, the web, the GPU, the platforms, the workbench, the backends |
| C | 6 Dec 2026 | the frog command, the packages, frogpkg, the installers, the editors, the error codes |
| D | 6 Dec 2026 | the subjects of the 1,001 commits of 52 branches |
| E | 6 Dec 2026 | LilyFrame, where it speaks of Froglet |
| F | 6 Dec 2026 | the tools and libraries that were beside Froglet, and the log of decisions |
| G | 6 Dec 2026 | the code of the C# compiler, component by component |
| H | 22 Dec 2026 | what changed since, at 0e6089a8, and what the other passes had missed: the compiler and the command written in Froglet, screens and pages, MOSS, DEW and WebGL2, native programs and their memory, Canon, other languages |

`sources.md` names the files. The 764 features that left the site on 10 December are in
`attic/coverage/features-removed.jsonl`.

## Counts (22 December 2026)

| Part | Pages | To write | Rows | main | C# only | partial | branch | planned | gone |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Front pages | 7 | 6 | 4 | 1 | 0 | 0 | 0 | 3 | 0 |
| The Book | 35 | 0 | 10 | 10 | 0 | 0 | 0 | 0 | 0 |
| Field Notes | 64 | 1 | 24 | 24 | 0 | 0 | 0 | 0 | 0 |
| Reference | 76 | 6 | 257 | 226 | 7 | 21 | 0 | 3 | 0 |
| Error codes | 24 | 4 | 46 | 38 | 7 | 1 | 0 | 0 | 0 |
| The standard library | 32 | 9 | 111 | 72 | 14 | 21 | 0 | 4 | 0 |
| Canon | 21 | 21 | 22 | 6 | 0 | 16 | 0 | 0 | 0 |
| The frog tool | 64 | 8 | 470 | 317 | 93 | 40 | 0 | 15 | 5 |
| The web | 11 | 11 | 53 | 33 | 8 | 12 | 0 | 0 | 0 |
| Shaders | 9 | 9 | 46 | 37 | 0 | 9 | 0 | 0 | 0 |
| Other languages | 19 | 4 | 75 | 54 | 7 | 8 | 1 | 5 | 0 |
| Platforms | 6 | 6 | 34 | 23 | 0 | 6 | 0 | 5 | 0 |
| Security | 11 | 11 | 42 | 16 | 19 | 5 | 0 | 2 | 0 |
| Your own syntax | 7 | 7 | 53 | 8 | 23 | 15 | 0 | 7 | 0 |
| Speed and memory | 13 | 10 | 109 | 74 | 16 | 17 | 0 | 2 | 0 |
| Backends | 8 | 8 | 44 | 7 | 26 | 7 | 1 | 3 | 0 |
| How Froglet works | 18 | 18 | 142 | 113 | 19 | 8 | 1 | 1 | 0 |
| How Froglet was made | 6 | 6 | 29 | 19 | 0 | 4 | 0 | 2 | 4 |
| Contributing, and words | 2 | 1 | 17 | 13 | 0 | 1 | 0 | 2 | 1 |
| **all** | **433** | **146** | **1588** | 1091 | 239 | 191 | 3 | 54 | 10 |

"C# only" is `main:csharp`, and "gone" is `superseded` and `removed`. 69 more rows are in `elsewhere.jsonl`.
