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
| `elsewhere.jsonl` | feature that no page of this site covers | the fields of `features.jsonl`, `to` (the site that documents it; `nowhere yet` when `frog` does not have it, `nowhere` when no reader needs it) and `why`, in one line |
| `glossary.tsv` | word of the glossary | `id`, `term`, `definition` |
| `diagnostics-text.jsonl` | error code | why it is reported, and what to write instead; written by hand |
| `diagnostics-pages.jsonl` | page of the error codes | its first lines, its groups of codes; written by hand |
| `diagnostics.jsonl` | error code | all that is known of it; written by `tools/diagnostics.mjs` from the sources of `frog` and the two files above, never by hand |
| `search-words.tsv` | idea that a reader types in the search | `say` (the words), `to` (the pages that answer), `language` |
| `sources.md` | file that was read to build this | |

A row of `features.jsonl` has: `id`, `title`, `area`, `status`, `part` (the pass that found it), `sources` (files with
their lines, commits, or "run:" and what was run), `doc` (what the page must say), `example` (an idea of one), `caps` (the
capabilities the example needs), `page` (its home, the page that documents it) and `also` (the pages that mention it and
link there).

## Statuses

| Status | What it says | On the page |
|---|---|---|
| `main` | in `main` | documented |
| `main:csharp` | in the repository, and not in `frog` | one line where the reader meets it: `<Note>Not in <code>frog</code> yet.</Note>` |
| `partial:<limit>` | there, but for what the limit says | the limit is on the page |
| `branch:<name>` | on a branch that is not merged | `<Upcoming branch="<name>">` |
| `planned` | decided or designed, not made | `<Planned>` |
| `superseded:<id>` | replaced | says by what |
| `removed` | gone | nothing: the site does not tell the history of the project |

There is one Froglet and one `frog`, and the pages name no other. The rows are older than that rule: what one of them
gives to "the C# frog" alone is not in `frog`. The passes A to G are of 6 December, the pass H of 22 December, at
0e6089a8: when a row of A to G and a row of H disagree, believe H. The pages were written and tried on 23 December, after
the rows: when a page and a row disagree, believe the page, and put the row right. Check every row against the source
before writing.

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

It counts, without refusing them, the rows that a written page does not declare yet (`--owed` lists them);
`SiteCoverageTests` (`Tests/Froglet.Tests`) refuses them. The site is complete when `pending.txt` is empty and that count
is zero.

## To add something

- **A page**: a line in `pages.tsv` at its place, its id in `pending.txt`, the rows it covers. A chapter of the Book goes
  into `parts.tsv` too.
- **A feature**: a row in `features.jsonl`, with the page that documents it as its home, then `check.mjs --write`.
- **A page to drop**: take it out of `pages.tsv` and `pending.txt`, say in `redirects.tsv` where it leads, give its rows
  another home or move them to `elsewhere.jsonl`, change the links to it. Its id is not used again.
- **A feature that no page needs**: move its row to `elsewhere.jsonl`, with `to` and `why`.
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
| G | 6 Dec 2026 | the code of the compiler as it was then, component by component |
| H | 22 Dec 2026 | what changed since, at 0e6089a8, and what the other passes had missed: the compiler and the command, screens and pages, MOSS, DEW and WebGL2, native programs and their memory, Canon, other languages |

`sources.md` names the files. The 764 features that left the site on 10 December are in
`attic/coverage/features-removed.jsonl`.

## Counts (24 December 2026)

| Part | Pages | To write | Rows | main | not in frog | partial | branch | planned | gone |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Front pages | 7 | 4 | 4 | 1 | 0 | 0 | 0 | 3 | 0 |
| The Book | 35 | 0 | 10 | 10 | 0 | 0 | 0 | 0 | 0 |
| Field Notes | 65 | 0 | 24 | 24 | 0 | 0 | 0 | 0 | 0 |
| Reference | 74 | 0 | 249 | 229 | 2 | 15 | 0 | 3 | 0 |
| Error codes | 22 | 0 | 44 | 38 | 5 | 1 | 0 | 0 | 0 |
| The standard library | 30 | 0 | 105 | 84 | 8 | 9 | 0 | 4 | 0 |
| Canon | 21 | 0 | 22 | 6 | 0 | 16 | 0 | 0 | 0 |
| The frog tool | 64 | 0 | 462 | 325 | 90 | 28 | 0 | 15 | 4 |
| The web | 11 | 0 | 47 | 35 | 1 | 11 | 0 | 0 | 0 |
| Shaders | 9 | 0 | 46 | 38 | 0 | 8 | 0 | 0 | 0 |
| Other languages | 21 | 0 | 84 | 70 | 5 | 4 | 0 | 5 | 0 |
| Platforms | 6 | 0 | 34 | 23 | 0 | 6 | 0 | 5 | 0 |
| Security | 11 | 1 | 42 | 17 | 19 | 4 | 0 | 2 | 0 |
| Your own syntax | 7 | 0 | 52 | 10 | 22 | 13 | 0 | 7 | 0 |
| Speed and memory | 13 | 1 | 109 | 74 | 16 | 17 | 0 | 2 | 0 |
| Backends | 8 | 0 | 45 | 9 | 25 | 8 | 0 | 3 | 0 |
| How Froglet works | 19 | 0 | 102 | 86 | 11 | 5 | 0 | 0 | 0 |
| Contributing, and words | 4 | 1 | 10 | 5 | 0 | 2 | 0 | 2 | 1 |
| **all** | **427** | **7** | **1491** | 1084 | 204 | 147 | 0 | 51 | 5 |

"Not in frog" is `main:csharp`, and "gone" is `superseded` and `removed`. 180 more rows are in `elsewhere.jsonl`.
