# Writing a page of froglet.run

A page is a Froglet program: a `.fletx` file whose text is markup. `SITEMAP.md` shows the whole site,
`coverage/README.md` says what each data file holds.

## Before you write

```bash
node Site/coverage/check.mjs web/state
```

prints what the page must cover: its title and level, the pages that link to it, then one row for each feature, with
its facts, its sources and an idea for an example. Start from the rows, and check them: many were written before the
pages, and today's `frog` does more than they say. So do several guides of the repository. Every fact comes from the
source as it is today, or from a run, never from memory.

There is one Froglet and one `frog`. A page says what it does today: no history of the project, no word of another
version or of another `frog`. C# is a language that Froglet calls, as Rust, Python and Java are. What is decided and not
there gets one line where the reader meets it: `<Note>Not in <code>frog</code> yet.</Note>`.

## Build one page, check it

```bash
node Site/tools/build.mjs --frog <frog> --out <folder> web/state             # one page, or several
node Site/tools/build.mjs --frog <frog> --out <folder> --check web/state     # the same, and runs its examples
node Site/coverage/check.mjs                                                 # rows, links, words
node Site/data/check.mjs --pages                                             # phrases that no page may hold
```

`<frog>` is the `frog` command (`Tools/FrogCliSelfHost/selfcompile.sh` makes one). The build needs Git and two
clones: Ribbit, whose tokenizer colours the code (the folder that `project.pad` names, or `--ribbit <folder>`), and
LilyFrame, which reads the texts of `locales/` (`--lilyframe <folder>`). `--check` compiles each example to a native
program: `frog doctor` must say `Status: OK`. Run one build at a time for a `<folder>`.

Two folders make the code of the pages live. One page builds without them, and its code is only read. The whole site asks for
both, so that a published site never loses its "Open in Ribbit" in silence (`--read-only` builds it without them):

- `--page <folder>`: the compiler, the runtime and the command line for a page (`design/page-compiler/build.sh` makes it);
- `--desk <folder>`: Ribbit in a window over a page (`design/ribbit-overlay/build.sh`).

Then look at the page in a browser, served over HTTP (from `file://` its scripts do not load), on a narrow window too.

## The file

`content/en/<id>.fletx`, where `<id>` is the page's line in `coverage/pages.tsv`:

```fletx
// covers: ui.fletx.state ui.fletx.store
include std.dom;
import site.{Page, Example, Code, Note, Warning, Term, Xref};

export fun App(): Node {
    return <Page needs={["web/components"]}>
        <p>Text of the page.</p>
        <Example id="web/state/counter"/>
        <h2>A section</h2>
    </Page>;
}
```

- `// covers:` names the rows whose home is this page.
- The title, the level and the place in the menu come from `pages.tsv`: write no `<h1>`.
- `needs` lists the pages to read first. Leave it out when there is none: an empty list does not compile there.
- An `import` list stays on one line.
- When the page is written, take its id out of `coverage/pending.txt`.

## The components

| Component (`shell/site.fletx`) | Use |
|---|---|
| `<Example id="page/name"/>` | a program from `examples/page/name/`, with its output |
| `<Code text={"frog run main.flet"}/>` | code that is not run: a command, a manifest, a fragment of Froglet or of another language. The site finds the language from the text (`tools/code-language.mjs`), and leaves a message, a table or a CSV without colours |
| `<Xref page="book/17-errors">text</Xref>` | a link to another page |
| `<Term id="closure">closure</Term>` | a word of the glossary |
| `<Nodes id="page/name"/>`, `<Dance id="page/name"/>` | an example that can also be seen and changed as nodes, for enums, values and `print`; the same, with the frog that dances each step it prints |
| `<Diag code="FLET1216"/>` | an error code, linked to its entry |
| `<Note>`, `<Warning>` | an aside; a trap or a limit |
| `<Upcoming branch="…">`, `<Planned>` | on a branch that is not merged; decided and not made |
| `<Lead>`, `<Margin kind="rust">`, `<Recap>`, `<Try>` | in a chapter of the course: its first paragraph; a note under the paragraph that it follows (`rust`, `python`, `js`, `csharp`, `cpp`, `kotlin`, `hood`, `careful`, `style`, `new`); the closing list, and its exercise |

`<Exercise id="page/try-name">` takes the place of `<Try>` when the program can check itself: the reader starts from that
example, and its `example.json` says what is added to it and what it must then print, last:
`"exercise": { "add": "print(label(Download.Paused));", "prints": "paused" }`. Chapter 9 has one.

The build refuses a page, an example, a word or a code that does not exist. A new word goes into
`coverage/glossary.tsv`; `node Site/tools/glossary.mjs` then writes the glossary page. The pages of
`reference/diagnostics/`, but for `reading`, are written by `Site/tools/diagnostics.mjs`: correct its data.

Markup drops a line break beside an element, and the space with it. This reads "run it withfrog run":

```fletx
run it with
<code>frog run</code>, the command you installed
```

Break the line between two words instead (the build refuses the first form):

```fletx
run it with <code>frog run</code>, the
command you installed
```

Braces and angle brackets are written `{"{"}`, `{"}"}`, `{"<"}`, or the whole goes in `<code>{"…"}</code>`. In a
string, `\$` is a dollar sign, for `${` starts a value.

## An example

A folder, `examples/<page id>/<name>/`:

- `main.flet`, and its other modules (`util/greet.flet` is `util.greet`);
- `expected.txt`, what it prints, copied from a run. For a program that is wrong on purpose it is the compiler's
  message: `--check` compares the exit code and the error codes, so copy the message yourself;
- `example.json`: `{ "id": "<page id>/<name>" }`, with what applies: `expectCodes` (`["FLET1004"]`) and `expectExit: 1`
  for a program that is wrong on purpose, `stdin`, and `run: false` with a `reason` for one that `--check` cannot run: run
  it yourself. The reader sees the reason under the example, so it says why this page cannot run it, in one short line.

A reader can change an example and run it in the page. Nobody says which ones: with `--page`, the build runs each example
as a page does (`tools/inpage.mjs`), by the compiler of the page first, by `frog run` over a disk in memory if that is not
enough. An example that prints there what its folder says is live. A program that is wrong on purpose shows what frog says
of it, under its code. The others are only read, with the `reason` of `example.json` when there is one. So a program that
reads a file, an argument or the environment is live too; one that calls C, starts a program or listens to a port is not.

Write the program at the top level of its file. `frog run` does not call `fun main()`: inside it, an example prints
nothing.

## How to write

- The first screen says what the page lets one do, with a small example that runs. The theory comes after.
- One page answers one question. What everybody needs comes first, then the limits and the rare cases, all of them.
- A title says the task when there is one: "Read a file".
- Plain words, short sentences, one idea in each. A word of Froglet's own is explained where it first appears.
- Readers are developers: explain a loop in the first chapters of the Book only, and sell nothing.
- A limit stands where the reader meets it, as plainly as the feature: "A web page cannot open a file."
- An error that is shown says how to repair it. A page ends with what to read next.
- Say how sure a sentence is: "measured on", "not tried on Windows".
- One name for one thing: a *screen* is a `.fletx` file that exports `App`, a *page* is what the browser opens.
- At the end, read the text aloud. Cut the sentence that announces the next one, the contrast that nobody asked for, and
  the third example that is there for the rhythm.

Chapter 9 of the course is the model of a chapter: `content/en/book/09-enums-and-match.fletx`, and its French.

- It starts from something everybody knows (a dance step, the weather), and the word of the language comes second.
- Five to seven sections. Each one says one thing, shows it in a program of ten lines or so, and says what to change in it.
- One program is wrong on purpose, where people go wrong, and the text says how to repair it.
- The rare cases stay in the reference, with a link. Before a fact leaves a chapter, check that the reference has it.
- The same frogs, pond and weather come back from one chapter to the next. The code is in English in every language.
- It ends with four sentences to keep, and an `<Exercise>` that checks itself.

A reference page has every form, option, code and limit, and little else. A chapter of the Book opens with `<Lead>` and
ends with `<Recap>`; the shell writes the chapters' numbers and the way to the next one.

## The page in French

`content/fr/<id>.fletx` is the same page, written in French from the English one. Its first line, `// from:`, holds the
hash of the English text it was written from: change the English page, then the French one, then say so.

```bash
node Site/tools/locales.mjs                               # what is out of date, page by page
node Site/tools/locales.mjs --done fr --page web/state    # this page translates the English of today
```

- The titles, the texts of the interface and the reasons under the examples are in `locales/fr.json`: `--fill` adds the
  keys of today, `--done fr` says that they are translated.
- Write ordinary spaces before `:`, `;`, `!`, `?` and inside « ». The site keeps them on the line of their word when it
  draws the page (`tools/french.mjs`), and leaves the code as it is.
- The code stays in English.

## Never on a page

- "memory safe", "null-safe", "as fast as C", and the other phrases of `Site/data/jamais.json`, which gives the reasons
  and what to write instead.
- A figure without its date, its machine and its frog.
- An install command, a download link, a release date, a price. One setting of the build will write the command
  everywhere on the day of the release.
- A person's name, an e-mail, a machine, an address of a home network, a local path. For a registry, "your registry's address", with the settings that choose it
  (`FROG_REGISTRY`, `--registry`).
- "This machine has no C compiler", or anything else about the computer where the page was written.
- An output typed by hand, or a code that today's sources never report.
- A page that was dropped: `coverage/redirects.tsv` says where its links go. The MOSS language and LilyFrame are
  documented on lilyframe.dev.

The documentation, its examples and the site are under MIT or Apache-2.0, as the reader prefers; `Site/tools/` is under
MPL-2.0 (`LICENSE`, at the root). Text copied from elsewhere must allow it.

## Before you say it is done

1. The page builds, its examples pass, you have seen it in a browser, and the two checks say nothing about it.
2. Somebody else compared the page before and after, sentence by sentence: no fact, figure or condition was lost, and
   none became stronger.
3. A reader who has only the site finds the answer to an everyday question on it.

## The look of the site

`shell/docs.moss` holds it, with one block of tokens for each theme. A breakpoint there covers its own range of widths, not
all the wider ones: write the wide form first, then what each narrower range changes. What MOSS cannot say is in
`shell/web/site.css` (an element inside a style, a drawing, the letters of other languages), and so is what today's frog
leaves out without a word: the `when in <style> { }` of a page rule, and the dark colour of a `::before`. A style's class is
`moss-<style>`. `shell/drawings/` has the logo, the frog at each of its eight ages and a few of its poses. A page asks for
nothing outside the site, but the number of stars, of GitHub, at most once a day (`shell/web/site.js`).

Before a change of the look is done, look at a chapter, a page of the reference, an error page and the search, in both themes,
at 390, 800, 1100 and 1360 px.

The home page is `content/<language>/index.fletx` for its text and `home/` for the rest: its style sheet, its drawings and its
small editors, which are scripts. What they say is in `locales/`, under `home.`.
