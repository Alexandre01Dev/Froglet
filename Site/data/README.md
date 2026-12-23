# Froglet beside 20 languages: the data

| File | What it holds |
|---|---|
| `comparison.json` | one row for each sentence that was checked |
| `programs/<folder>/` | the programs that were run, on both sides, and what each printed |
| `jamais.json` | the phrases that the site may not use, each with its reason and what to say instead |
| `check.mjs` | the check of all three |

```bash
node Site/data/check.mjs                    # the counts, the programs, the rules
node Site/data/check.mjs --lists <folder>   # and each sentence, word for word, in the lists of 22 December 2026
node Site/data/check.mjs --pages --look     # the forbidden phrases in the pages (--why: the reasons)
node Site/data/check.mjs --run <frog>       # the Froglet side of the programs, run again
```

235 rows come from three lists of checked claims (22 December 2026). A row whose `list` is `site` was added since.

## What a row says

| Field | Meaning |
|---|---|
| `id` | the list, the entry, and the language when the entry has a row for each |
| `languages` | the pages it stands on. `alsoFor`: languages that the lists forgot, with `alsoWhy` |
| `verdict` | `ahead`, `shared` (one part each), `equal`, `behind` or `unmeasured`, seen from Froglet |
| `listed` | the verdict of the list it comes from. It never changes |
| `say` | the sentence, word for word. `sayOne` adds what concerns this language, `sayEach` does so by language |
| `correction` | print its `say` in place of the row's: the reason is beside it |
| `limits` | what the sentence does not cover. `@key` is a text of the table `limits` at the top of the file |
| `evidence` | for each side: whether it was run (`ran`), what was seen, the command, the other language's own pages |
| `ran` | `both`, `froglet`, `rival` or `neither` |
| `versions`, `date` | what was run or read, and when |
| `programs` | the folder and the files to show side by side |
| `again` | the last second look: the commit of Froglet, and what was seen |
| `change` | when `verdict` is no longer `listed`: `date`, `why`, `proof` |

In the texts, backquotes hold code and `[words](address)` is a link.

## What `about.json` says of a program

| Field | Meaning |
|---|---|
| `file`, `language` | the program. A file may come twice, the second time `with` a change that the field describes |
| `command`, `version`, `date` | how it was run. `zig cc` is clang 22.1.8, with the headers that a Mac without Apple's tools lacks |
| `from` | `list`: given in full in a list of 22 December. `again`: written for a later look |
| `prints`, `exit` | what the terminal showed, paths cut down to the file's name, and the exit code |
| `shows` | what to know when reading it: a number that changes from run to run, for example |
| `after` | the file as `frog check` left it |
| `mostMemory` | the most memory held, in bytes |

## What a page must respect

- The five groups in this order, in the same size, each with its count. The counts come from the file, never from memory.
- The limits stand beside the sentence, in the same size.
- `evidence.froglet.read` names files of the repository, for whoever keeps the row. Do not print it and do not link it.
- Links that carry `for` belong to those languages only.
- A row without `say` has a `note`: it says why there is nothing to say.

## Adding a row

1. Try to prove the sentence wrong. Write the smallest program that shows the fact, in Froglet and in the other language, and run both with the versions of the day. What cannot be run rests on the other project's own documentation, read the same day.
2. Ask what somebody who knows the other language well would answer. If the answer is good, the verdict is not `ahead`.
3. Put the programs in `programs/<id>/`, with an `about.json`: for each file, its language, the command, the version, the date, `"from": "again"`, and what it printed, without a path of your machine. A number that changes from run to run says so in `shows`.
4. Write the sentence. It says what each side does, on that program, today. No "better", no "safe", no figure that was not measured.
5. Write the limit. A row that is `ahead` has one, always.
6. Add the row at the end of `rows`: copy `site-syntax-behind` and change it. It has `"list": "site"`, an id that begins with `site-`, and no `claim`, `entry` or `listed`.
7. Run `check.mjs`. It refuses a row that puts Froglet ahead without a limit or without proof, a program that is not there, and a sentence that `jamais.json` forbids.

"We found nothing" is a verdict on our search: the limit says that it proves nothing.

## When Froglet or the other language moves

Run the programs again: `check.mjs --run <frog>` does it for Froglet's side, and names those that answer otherwise. Then:

- the row still holds: write a new `again`;
- only the words are out of date: add a `correction`, and leave `say` as it is;
- the row no longer holds: change `verdict`, leave `listed`, and write `change` with its proof.

The rows that are `ahead` come first: a page that boasts of something false costs more than one that is too modest.

## A phrase the site may not use

A rule of `jamais.json` has `phrases` (what may not be written), `pattern` (a regular expression that catches them, any case), `fr` for French, `unless` (words of the same sentence that make it right), `why` and `instead`. `level` is `refuse`, which stops the build, or `look`, which asks for a person. The check refuses a rule that misses its own phrases, and an advice that another rule would catch.

The patterns know English and a little French. The other languages are translated from English pages that have passed the check.

A build can use the same check on the text of a page:

```js
import { forbidden } from "../data/check.mjs";

for (const hit of forbidden(text)) problems.push(`${page}: "${hit.words}". ${hit.rule.why} Say: ${hit.rule.instead}`);
```

## The second look of 22 December 2026

The 50 rows that put Froglet ahead were looked at again on `main`, commit 0e6089a8. No frog had been built from that commit. The programs were run with two others: the one that builds the site (54a3429e, with the runtime of `main`) and a newer one that holds `main` and a branch on other languages. Both gave the same answers. The functions of the compiler that refuse these programs are the same, line for line, in 54a3429e and in 0e6089a8.

The programs marked `"from": "list"` are those that the lists give in full, without the comment that named their entry. The others were written for this second look, and run the same evening.
