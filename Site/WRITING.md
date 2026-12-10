# Writing a page of the Froglet documentation

The site is written in Froglet: each page is a `.fletx` component, styled with MOSS, built by `frog`. This guide is
what a writer needs; `SITEMAP.md` says what each part is for, `coverage/README.md` how completeness is checked.

## Build and check

```bash
# frog built with LilyFrame's MOSS compiler (LILYFRAME_ROOT set when frog was built), else includes of .moss fail (FLET1280);
# a LilyFrame from ca9c76a0 on, whose MOSS knows text-decoration, which Ribbit's styles use (LF1101 otherwise)
node Site/tools/build.mjs --frog <frog> --out <folder> --check book/15-ref             # one page
node Site/tools/build.mjs --frog <frog> --out <folder> --check                          # every written page
dotnet test Tests/Froglet.Tests -c Release --filter "FullyQualifiedName~SiteCoverageTests" -p:SkipNativeEngineBuild=true
```

The build writes `<folder>/en/<page>.html` (with its script and `docs.css`) and `<folder>/coderun-examples.json`. It
fails on a page that does not compile, a link to a page that is not in `coverage/pages.tsv`, an example folder that is
missing or wrong, and the lost spaces described below. `--check` also runs every example and compares what it prints,
its exit code and its diagnostic codes with what its folder expects. Serve the folder over HTTP to look at it (the
pages are ES modules, which browsers do not load from `file://`). Examples run under the code runner's default budget
(10 million VM instructions, `budget` in `example.json` to change it) and a one-minute bound.

**Run in the page.** `--runner <folder>` (or `FROGLET_RUNNER`) copies the browser playground's published `wwwroot`
(`froglet-*.js` and `_framework`, from `dotnet publish Web/Froglet.Playground.Wasm -c Release`) into
`<folder>/en/runner/`, and `shell/web/coderun.js` beside the pages. That script answers Ribbit's `coderun` channel: it
loads the runner at a block's warm-up message (editing, or pointing at Run) or at the first Run, then runs the files and
stdin of the block. Without `--runner`, Run says after 15 s that no runner answered. The build decides which examples
the page cannot run and shows their checked output with the reason instead of Run (`browserReason` in
`tools/build.mjs`): modules in folders, capabilities, packages, `std.json` (a bundled package the runner does not carry
yet), workers, C. The build itself still runs all of them with frog. The site is served compressed by its host; the
runner's `.wasm` needs the `application/wasm` type.

**Generated pages.** The diagnostics reference (`reference/diagnostics/*`, except `reading`, `web`, `workbench`, `docs`
and `mods`) is generated from the compiler's catalogue, never written by hand:

```bash
node Site/tools/diagnostics.mjs --frog <frog of main> --branch-frog <frog of a branch> --branch feat/fletx-moss
```

It writes one page per family of codes, with each code's reason and fix, and the catalogue's wrong and fixed programs
as examples (`examples/reference/diagnostics/<code>/`). Codes reported outside `frog explain` are in
`coverage/diagnostics-extra.jsonl`; codes that only the branch knows are marked upcoming, and a code the branch gives a
second meaning is shown twice.

## A page

A page is `content/en/<id>.fletx`, where `<id>` is its line in `coverage/pages.tsv`. When it is written, remove the id
from `coverage/pending.txt`.

```fletx
// covers: feature-id another-id
include std.dom;
import site.{Page, Example, Code, Note, Warning, Upcoming, Planned, Term, Xref};

export fun App(): Node {
    return <Page needs={["book/01-hello"]}>
        <p>Text of the page.</p>
        <Example id="book/01-hello/hello"/>
    </Page>;
}
```

- **`// covers:`** lists every feature of `coverage/features.jsonl` whose `page` is this page (several lines are
  fine). `SiteCoverageTests` fails if one is missing or unknown. A feature's `doc` field says what the page must
  say about it; its `example` field is an idea for its example; `also` lists the pages that should link to it.
- **Title and level** come from `pages.tsv`: never write the `<h1>`. `needs` lists the pages a reader must have read
  first (leave it out when none: `needs={[]}` does not compile, `[]` being a `List<Any>`); the shell links them.
- Import only the components the page uses (an unused import is fine but noisy).

### Components (`shell/site.fletx`)

| Component | Use |
|---|---|
| `<Page needs={[…]}>…</Page>` | the whole page (`<Page>` without prerequisites) |
| `<Page upcoming="feat/x">…</Page>` | a chapter about a branch not in `main`: the badge under the title names it |
| `<Lead>…</Lead>` | the opening paragraph of a chapter, set larger with a drop cap |
| `<Margin kind="rust">…</Margin>` | a margin note beside the text on a wide screen, under it on a narrow one; `kind` is `rust`, `python`, `js`, `csharp`, `cpp`, `kotlin` (Coming from…), `hood` (Under the hood), `careful`, `style`, `new` |
| `<Recap>…</Recap>` | the closing box "What you now know", one `<li>` per point; put a `<Try>` inside it |
| `<Try>…</Try>` | the "Try it" exercise at the end of a chapter |
| `<Cover …/>`, `<BookContents/>` | the home page and the book's contents (used once each) |
| `<Example id="part/page/name"/>` | a runnable example, from `examples/part/page/name/` (below), shown as Ribbit's `<CodeBlock>`: read-only and coloured, edited on a click, reset, run through the page's code runner |
| `<Code text={"frog run main.flet"}/>` | code that is shown and not run: a command, a manifest, a fragment (a `<CodeBlock>` without Run; a text that starts with `frog `, `$ `, `> `, `dotnet ` or `git ` is plain text, anything else is coloured as Froglet) |
| `<Note>…</Note>`, `<Warning>…</Warning>` | an aside; a trap |
| `<Upcoming branch="feat/x">…</Upcoming>` | a feature whose status is `branch:feat/x` |
| `<Planned>…</Planned>` | a feature whose status is `planned` |
| `<Term id="string">string</Term>` | a word defined in the glossary (`glossary#string`): its id must be in `coverage/glossary.tsv`, which `node Site/tools/glossary.mjs --add <file of "id — definition" lines>` extends; that command also writes the glossary page |
| `<Xref page="book/17-errors">text</Xref>` | a link to another page, checked by the build |
| `<Diag code="FLET1216"/>` | a diagnostic code, linked to its entry in the diagnostics reference; the build fails on a code the index does not have |

A feature whose status is `partial:<what>` is documented as available, with its limit written in the text.
`superseded` and `removed` features say what replaced them, and when.

### Markup traps

- **Lost spaces.** Markup trims text as JSX does: a line break and the blanks around it vanish, and two lines of
  text are joined by one space. `named\n<code>main.flet</code>` reads "namedmain.flet". Never start or end a line of
  running text with an inline element (`code`, `strong`, `em`, `a`, `Term`, `Xref`…): break the line between two
  words, or after text that follows the element on its line (`</code>, the` then a break is fine: the text after
  the element starts a text node, whose lines are joined by a space). The build refuses a page that loses a space:

  ```fletx
  run it with                         run it with <code>frog run</code>, the
  <code>frog run</code>, the          command you installed
  command you installed               (good: "frog run, the command")
  (bad: "withfrog run")
  ```
- **Braces and angle brackets in text** are written `{"{"}`, `{"}"}`, `{"<"}`; or put the code in `<code>{"…"}</code>`.
- **Strings** (in `Code text={"…"}` and `{"…"}`) take `\n`, `\t`, `\"`, `\\`, and `\$` for a dollar sign (`${…}`
  interpolates).
- **Elements** are closed (`<br/>`); there are no fragments; attributes are lower case (`class`, not `className`).
- **An `import` list** stays on one line: split a long one into two imports.

### A chapter of the book

Parts and chapters are in `coverage/parts.tsv` (numeral, title, blurb, chapter ids, `@branch` after a chapter that is
not in `main`); the rail, "Chapter 12", the reading time, previous and next come from it and from `pages.tsv`. A
chapter opens with `<Lead>`, names its sections with `<h2>` (the build gives them ids; "On this page" lists them), puts
"Coming from…", "Under the hood", "Careful" and style advice in `<Margin>` notes, and ends with `<Recap>` and its
`<Try>`. Never write "Next: …": the shell turns the page.

### What MOSS cannot say (2026-12-10)

The code blocks are Ribbit's (`frogengine.ribbit` in `project.pad`, a Git dependency pinned to one commit in
`frog.lock`; `docs/INTEGRATION.md` § 11 of the ribbit repository). frog writes `ribbit.css` beside each page.

`shell/docs.moss` holds the whole theme. Three things are outside MOSS today and live in `shell/fonts/fonts.css`, the
only hand-written CSS: `@font-face`, the drop cap (`::first-letter` with `float`), `text-decoration` (links of the top
bar, the rail and the footer are not underlined). `fonts.css` also holds two rules for Ribbit's blocks: the dark colours (the block sets the "doc" colours inline,
which MOSS cannot reach) and the undoing of LilyFrame's page reset that `ribbit.css` starts with, outside the blocks
(hence the order of the style sheets in `page.html`: `ribbit.css`, `fonts.css`, `docs.css`). List bullets are removed with `display: block` on
`li` under `when in`. Each one belongs in MOSS; when MOSS gains it, move the rule and delete it from `fonts.css`.

The fonts are files of `shell/fonts/` with their OFL licences beside them, the latin subset of @fontsource 5.3:
Newsreader (text), Fraunces (titles) and JetBrains Mono (code). A page makes no request outside the site.

## An example

An example is a folder `examples/<page id>/<name>/`:

- `main.flet`, the program; other `.flet` files beside it or in subfolders if it has several modules (a file
  `util/greet.flet` is the module `util.greet`, and the page shows it under that path);
- `expected.txt`, what it prints (or `"expected"` in `example.json`);
- `example.json`: `{ "id": "<page id>/<name>" }`, plus as needed `expectExit` (default 0), `expectCodes` (the
  diagnostic codes a wrong program must report, for example `["FLET1004"]`), `stdin`, `caps` (`["fs"]`…), `tiers`
  (`["vm", "il", "native"]`), `packages`, `budget`, and `run: false` with a `reason` for a program that cannot run
  in a page (a window, the network, a native library). This is the code runner's format (`frogengine.coderun`).

A wrong program is still an example: give its `expectCodes` and `expectExit: 1`, and its `expected.txt` holds the
compiler's message with the file written `main.flet`. Every example is run when the site is built: a page cannot
show code that does not do what the page says.

## Writing

- English, plain and exact: short sentences, one idea each, every term either common English or in the glossary.
  Say what the compiler and the tools do today; where `FROGLET_SPEC.md` says otherwise, add the difference to
  `reference/spec-differences` and follow the compiler.
- A beginner page (level `beginner`) assumes nothing but its `needs`; it explains every word the first time and ends
  with what was learned. A reference page is complete and terse: every form, every flag, every code, every limit per
  tier (VM, IL, native C, web, WASM).
- Never write a machine's address of the home network (the registry, the forge, an SSH host): write "your registry's
  address" and show the settings that choose it (`FROG_REGISTRY`, `--registry`, the `registry` line of
  `project.pad`). No e-mail address, no personal path. Froglet's creator is named, "Alexandre Taillet", only in the
  history part.
- The site states no licence until one is chosen (`QUESTIONS.md`, S8).
