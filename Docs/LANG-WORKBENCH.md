# The language workbench: reference

Status: prototype on main since 1faa9c3 (2026-12-06). The design, with what is planned and not yet built, is
[`DESIGN-LANG-WORKBENCH.md`](DESIGN-LANG-WORKBENCH.md); this page describes **what the current code accepts and
does**, nothing more. The user guide is *Writing a language with the workbench* in frog-docs.

A workbench language is declared as data: a `language.json` manifest and a `.fgram` file beside it. From those two
files alone:

- `frog` compiles a `.flet` file that `include`s a file of the language (the file is *lowered* to a typed Froglet
  module), and `frog lower` prints that module;
- the language server (`froglet-lsp`) colours the language's files and offers diagnostics, outline, folding,
  completion, go to definition, references, rename and hover.

A language brings no code: nothing in a manifest or a `.fgram` file is executed. The lowered module and the
language's runtime are ordinary Froglet, compiled and checked like the project's own files, but they are the
language's code, not the project's: they are held to the capabilities of the package that ships the language, and
a language that no installed package ships gets none (§4).

The example language is `Editors/Languages/dialogue/` (shipped beside frog and the server); the runnable example is
`Examples/Froglet/dialogue/`.

## 1. Where languages are found

frog and the server look, most specific first, in:

1. the project's `.froglet/languages/<id>/`;
2. each installed package's `languages/<id>/` (`.frog/packages/<package>/languages/<id>/`);
3. the folders listed in `FROGLET_LANGUAGES` (absolute paths, separated by `;` on Windows and `:` elsewhere);
4. the `languages/` folder beside the tool (where `dialogue` ships).

When two folders hold the same id, the first wins. A manifest that does not read is skipped; a `.fgram` file that
the reader refuses is reported (`FLW1000`) on the files of that language, and the other languages still work.

## 2. The manifest

`<id>/language.json` is a registry manifest (`Editors/Languages/registry.schema.json`, schema version 1) whose
analyzer is `workbench`:

```json
{
  "$schema": "../registry.schema.json",
  "schemaVersion": 1,
  "id": "dialogue",
  "kind": "language",
  "displayName": "Dialogue",
  "match": { "extensions": [".dlg"] },
  "comments": { "line": "#" },
  "analyzer": "workbench",
  "workbench": { "grammar": "dialogue.fgram" }
}
```

- `workbench.grammar` is a plain file name ending in `.fgram` (`^[A-Za-z0-9._-]+\.fgram$`), read from the
  manifest's folder. A path, `..`, a drive (`C:x.fgram`), a stream (`a.txt:b.fgram`) or another extension is
  refused.
- `id` is lower-case letters and digits in words joined by `-` (`^[a-z][a-z0-9]*(-[a-z0-9]+)*$`), at most 64
  characters. Each extension is `.` then letters, digits, `_` or `-` (at most 32 characters); one that is not is
  dropped.
- A manifest is at most 256 KiB; a larger one is skipped unread.
- `workbench` is refused under any other analyzer, and the `workbench` analyzer without `workbench.grammar` is
  refused.
- `match.extensions` claims a suffix. Use `match.patterns` to restrict an installed grammar to specific
  paths for `frog lower`, path includes and the language server. For example,
  `"match": { "patterns": ["data/current.calc", "archive/**/*.calc"] }` leaves other `.calc` files alone.
  The two lists are alternatives. Adding `.calc` to `extensions` would claim every `.calc` file.
- Patterns use the same syntax as quoted `languages` keys in `project.pad`. Paths start at the consuming
  project's root, not the package folder. Without a project only extension-wide selectors apply.
  The first 64 entries of each list are considered. Invalid patterns and patterns longer than 512
  characters are ignored. Project settings take priority over installed languages. Among installed
  languages an exact path wins, then `dir/*.calc`, then the nearest `dir/**/*.calc`, then an extension.
  Registry order breaks ties. The grammar's own includes remain confined to the installed language folder.

## 3. The `.fgram` file

A `.fgram` file is UTF-8, at most 512 KiB, made of blocks. `//` starts a comment to the end of the line.

```text
language <id> { … }      required, once
tokens { … }             required, once: the default lexer mode
mode <name> { … }        any number: other lexer modes
rules { … }              required: the grammar
operators <Name> …       any number: a table of operators, read as the rule Name (§3.9)
lower { … }              the lowering templates
operations <name> { … }  any number: operations that templates cite (§3.10)
checks { … }             any number: Flint rules on the source tree (§3.11)
include "<file>" …       any number: a piece of grammar, read here (§3.6)
extends "<file>" …       optional, once, right after language: the grammar this one changes (§3.8)
```

`layout { … }` is reserved. The self-hosted compiler accepts `kernel = "extend.flet"` in the
`language` block with an explicit project grant for restricted bytecode. A module such as
`extend.policy` uses the project's `languages` selector and a self-contained `.fgram`.
`kernelApi = "1"` pins the extension interface. Omitting it selects version 1;
unsupported versions are rejected before the host reads the extension. The language
version passed to `extend` is independent. A language may also [read its own
extension](../Examples/modular/kernel-self/README.md) with its declarative rules.
`extend(language: String, version: String): String` returns one `alias=operation`
or [up to 16 pairs separated by LF](../Examples/modular/kernel-many/README.md).
The same answer can define [verified operations](../Examples/modular/kernel-builder/README.md)
using `name=builder1 Int input int:1 add return`. All targets must resolve within
the language's own library, including verified definitions in this answer.
See [the kernel contract](../Examples/modular/kernel-extension/README.md) for the limits.

Use `frog doc calc.fgram --declarations` to inspect a grammar without loading
its kernel. The page lists the extension file, its API version and the lowerings
that refer to the local operation namespace. Their calls are kept as written.
An unresolved alias has no inferred signature. `--json` adds `declarationsOnly`
and, for a grammar with an extension, `kernel.file`, `kernel.api`,
`kernel.executed` (false) and `kernel.uncheckedLowerings`. Examples are
skipped; `--check` requires the ordinary, fully checked mode.

Any other block or key is refused. Every problem is reported with its line and column, all at once (code
`FLW1000` in a source file that uses the language).

Caps: 256 tokens, 256 rules, 64 modes, 256 characters per pattern; in a rule, groups, labels and lookaheads nest at
most 64 deep and an element takes at most 2 suffixes (`A*?`); an annotation takes at most 16 arguments. A refused
declaration lists at most 100 problems. A file far larger than 512 KiB is refused before it is read. These caps are per
file; a grammar and the files it reads hold together at most 2,048 tokens, 2,048 rules, 256 files and 4 MiB, 32 includes
deep.

### 3.1 `language`

```text
language dialogue {
    version = "0.1.0"          optional, default "0.0.0"
    froglet = "0.1"            optional: the Froglet version the lowering targets
    forms   = module           optional: only module is implemented (embedded is refused)
    start   = Script           required: the start rule
    runtime = "runtime/dialogue.flet"   optional: a .flet file inside the language's folder
    layout  = source           optional, default tokens: what has no template keeps its text (§3.7)
}
```

The id is the manifest's (§2). `runtime` must stay inside the language's folder and exist; `{runtime}`
in a template is the include path of that file.

### 3.2 Tokens

In `tokens { … }` and `mode <name> { … }`, one declaration per line:

```text
skip  <NAME> = <pattern> [before /…/ | not before /[…]/] [not after <token-or-text>, …] [as <type>]
token <NAME> = <pattern> [before /…/ | not before /[…]/] [not after <token-or-text>, …] [finite | numeric] [as <type>] [push <mode> [until "<text>"] | pop | push froglet.<entry> until "<c>"] [named "<words>"]
keywords "<word>" "<word>" … [as <type>] [named "<words>"]
words "<word>" "<word>" … [as <type>] [named "<words>"]
```

- `<NAME>` starts with a letter; rule names start with an upper-case letter. By convention tokens are all
  upper-case (`NEWLINE`) and rules are not (`Scene`). `EOF` is predefined: the end of the file.
- `<pattern>` is a literal `"…"` (backslash escapes) or a regular expression `/…/`. Patterns run with .NET's
  non-backtracking engine, anchored at the current position: a pattern that would need backtracking
  (backreferences, lookarounds, atomic groups) is refused. A literal is not empty.
- At each position the lexer tries the current mode's declarations and takes the **longest** match. On a tie a
  literal (a keyword or a `"…"` token) wins over a pattern; between two of the same kind, the first declared.
- `keywords` reserves its words: no token of names reads them any more. `words "match" "async"` does not: `match` is the word
  where a rule asks for `"match"`, and a name where it asks for `NAME`, so `match match { }` can be read. The editor colours
  it as what it was read as. Such a word is read by the token of names, which has to accept it whole; when another piece
  reserves it with `keywords`, it is reserved. An include replaces it like any other word.
- `finite` checks the winning pattern token against the finite `Float` range. For example,
  `token LENGTH = /[0-9]+(px|em)/ finite as number` rejects a length of 310 nines with `FLW1001`.
  The value is a decimal with optional sign and fractional part (`.5` is valid), optionally followed
  by ASCII letters or `%`. The pattern selects the units. Exponent notation is unsupported. A separate
  adjacent sign coloured `number` is included in the error span.
- `numeric` uses the same decimal syntax and suffixes as `finite`. Without a decimal point the value must
  fit a signed 64-bit `Int` (−9223372036854775808 through 9223372036854775807). With a point it must fit
  a finite `Float`. For example, `token AMOUNT = /[+-]?[0-9]+(\.[0-9]+)?(cm|%)?/ numeric as number`
  accepts `-9223372036854775808cm` and `9223372036854775808.0%` but reports `FLW1001` on `9223372036854775808cm`.
  Only a sign matched by the pattern counts toward the value. Choose at most one check per pattern token.
  See [the tally example](../Examples/modular/grammar-doc/arithmetic.fgram).
- `before /…/` requires a nonempty match immediately after the token, without consuming it.
  The pattern must not match empty text. The guard stops at the first successful prefix and
  fails if none fits within 4,096 UTF-16 code units. For example, `token TAG = /<[a-z]+/ before /\s*\/?>|\s+[a-z]/`
  recognizes `<p` in `<p class="note">` and `<p/>`, leaving the spaces and closing punctuation for the next token.
  It does not recognize `<limit` in `f(x)<limit + 1` or at the end of the file.
- `not before /[…]/` looks at the one character after the match, without reading it: with
  `token UNIT = /[0-9]+(px|%)/ not before /[\p{L}\p{Nd}_(]/`, `10%` is a unit and `10%3` starts with a number.
- `not after NAME, NUMBER, "]"` checks the previous token, even across mode changes. Skipped tokens such as spaces
  and comments do not count. A name matches the token's kind; a quoted text matches its exact spelling. At the start
  of a file there is no previous token. For example, `token TAG = /<[a-z]+/ not after NAME` can read `<p` in
  `return <p/>` when `return` is a keyword, but leaves `<` to the comparison operator in `n <limit`.
  The two conditions can appear in either order. If a condition fails, the other tokens still compete as usual.
  Try `frog run Examples/modular/temperatures/main.temp`: `-5-3` subtracts three, `-5--3` subtracts negative three.
- `skip` tokens (white space, comments) are dropped from the grammar but kept for colouring and for hover's
  "comment above". A skipped token cannot change the mode.
- `as <type>` is the LSP semantic token type used to colour it (`keyword`, `type`, `variable`, `string`,
  `comment`, `operator`, `regexp`, `number`, `function`, …: the standard LSP 3.17 types).
- `named "a type"` is what a message says it expects in place of the token's name or word: `token T_INT =
  "Int" as type named "a type"` gives `expected a type`, once for all the tokens that say the same.
- `push <mode>` enters a declared mode after the token, `pop` returns to the previous one. Modes nest 64 levels
  at most: a push past that is a lexical error (`FLW1001`), the lexer stays in the mode it is in and ignores the
  pop that answers the refused push, and the rest of the file is still read.
- `push <mode> until "<text>"` enters a mode that ends at a token of its own: `token HOLE = "${" push default until "}"` reads
  the language inside a text, up to the hole's `}`. With `}`, `)` or `]`, the tokens that open the same bracket (`{`, or a
  quoted text that ends with it) are counted, and only the one left over ends the mode: `{` and `}` stay plain tokens, which
  other rules and other pieces use. The token that ends the mode is read by the grammar like any other.
- `push froglet.<entry> until "<c>"` hands the text after the token to Froglet's own lexer until the character
  `<c>` at nesting depth zero (brackets and strings counted). `<entry>` is what that text is: `expression`,
  `type`, `parameters`, `statements` or `block`. The Froglet text becomes one token whose content the lowering
  copies as written, and that the server analyses as Froglet (colours, completion, hover inside it). Froglet text
  that is never closed, or an empty `froglet.expression`, is a lexical error.

A character no declaration matches is a lexical error (`FLW1001`); the lexer skips it and goes on.

### 3.3 Rules

```text
rules {
    Script = NEWLINE* header:Header (NEWLINE / scenes:Scene)* EOF
             @scope(file)
    …
    recover Line until NEWLINE
}
```

A rule is a parsing expression (PEG), parsed with memoisation (packrat):

| Form | Meaning |
|---|---|
| `A B` | sequence |
| `A / B` | ordered choice: the first that matches |
| `A*` `A+` `A?` | zero or more, one or more, optional (greedy) |
| `A % S` | a list: one A or more, S between them, as `A (S A)*`; `args:Argument % ","` labels each argument |
| `(…)` | group |
| `&A` `!A` | lookahead: A must / must not match here; consumes nothing |
| `"text"` | a token whose text is exactly this (a keyword or a literal token) |
| `NAME` | a token by name |
| `Rule` | another rule |
| `froglet.<entry>` | the Froglet token a `push froglet.<entry>` produced |
| `label:A` | names what A matched, for annotations and templates |
| `A ^ B` | a cut: after A, the form is chosen, and B must follow |

A list may be empty in an optional group, and a last separator is read after it: `"(" (args:Argument % Comma Comma?)? ")"`,
with `Comma = NEWLINE* "," NEWLINE*`. `Cell % "," % ";"` is a list of lists.

Refused: left recursion (direct or indirect), a repetition of something that can match nothing, a name that no
token or rule declares, a rule declared twice. Whether something can match nothing is decided over all the rules
together, so `(B B)*` is refused when `B` can match nothing. A text that nests deeper than 512 rules, or that has
the parser matching more than 2048 expressions at once, is a syntax error.

When the text does not match, the error is reported where the parse got farthest, with the tokens expected there
(`FLW1002`).

`Newtype = "type" name:NAME "=" ^ of:NAME`: once what stands before the `^` has matched, `type id = 3` is a wrong `Newtype`,
and not a text to try otherwise. When what follows the `^` in its sequence fails, the other alternatives are not tried:
those of the rule, and those of the rules that tried it. It stops there:

- at a repetition or an optional part (`A*`, `A+`, `A?`) that holds it, in its rule or around it: it ends as it does when its
  content does not match, and what stands after it is tried. So a wrong statement ends the list of statements, and the
  error is the one found inside the statement;
- at a lookahead (`&A`, `!A`): it only says whether A matches;
- at the end of its own sequence: `("type" ^ NAME) "="` cuts nothing after the `)`.

The error is the one found after the `^`, even when an alternative tried before went further. One `^` in a sequence, with
something on each side of it.

`Value named "a value" = NUMBER / "(" Sum ")"`: where nothing of a `Value` can be read, the message says `expected a value`
and not all that a value may start with. Past its first token, the message is about what is missing inside. A table of
operators takes a name too: `operators Sum named "a sum" over Value { … }`.

`recover Rule until TOKEN`: inside a repetition, when an item that starts with `Rule` fails, the parser reports the
error, skips to `TOKEN` (included) and goes on with the next item, so one bad line does not hide the rest of the
file. Without a `recover` line the first error ends the parse. A recovery is reported only when its error node is
part of the final tree: a recovery tried inside an alternative that failed later says nothing about the file. A
labelled repetition (`lines:Line*`) recovers as an unlabelled one does. The items are over when what stands after them
in the rule is there; when they end their rule, as in `Room = "room" name:NAME NEWLINE lines:Line*`, when what may follow
the rule is: another `Room`, or the end of the file.

### 3.4 Annotations

Annotations follow a rule's expression:

| Annotation | Meaning |
|---|---|
| `@scope(name)` | the node opens a scope: names defined below it are visible only inside it |
| `@define(kind, label[, unique][, export][, in: scope])` | the text under `label` defines a name of `kind` in the enclosing scope; `unique`: a second definition of the same name is an error (`FLW1102`) |
| `@ref(kind, label)` | the text under `label` uses a name of `kind`; it must be visible from here (`FLW1101`, with the closest name as a suggestion) |
| `@node(outline: label, symbol: kind, detail: label, fold)` | an outline entry named by `label`, with an LSP symbol kind (`function`, `namespace`, `class`, `string`, …) and a detail; `fold` makes the node foldable |
| `@highlight(Rule, label)` | after a failed parse, try this pattern where `Rule` failed and underline the elements under `label` |

A reference may come before what it names. Names are looked up in the reference's scope, then in its parents.

In the [palette example](../Examples/modular/moss-grammar/palette.fgram), `EmptyEntry` matches a declaration
without a value. It has `@highlight(MossDeclaration, entry)`, so `ink: ;` is underlined from `ink` through `;`.
Keep diagnostic patterns separate from the start rule's alternatives. The parser tries each pattern once, at
the last failed attempt of its target at or before the reported token. The pattern must cover that token or reach
the end of the file for an EOF error. The closest matching start wins. The span runs from the first labelled
element through the last; a pattern matching just `EOF` gives a zero-width span there. The syntax error keeps
its code and message. Lexical errors and errors recovered inside a repetition keep their usual spans.

### 3.5 Lowering

```text
lower {
    Say    = """__dlg.say("{speaker}", {text: String})"""
    TEXT   = "\"{escape(text)}\""
    Hole   = "str({value})"
}
```

`lower` maps a rule or a token name to a template, written `"…"` or `"""…"""` (multi-line; the common indentation
is removed). The start rule's template is the module. A node with no template is the concatenation of its
children's lowerings; a token with no template is its text.

Splices, between braces:

| Splice | Writes |
|---|---|
| `{label}` | the lowering of what `label` matched |
| `{Rule.label.label}` | starts from the nearest enclosing node of `Rule` (the node itself included), then follows labels |
| `{label:pascal}` `{label:camel}` | the text of the first token under `label`, its first letter upper-cased (`pascal`) or lower-cased (`camel`); the rest is unchanged |
| `{label: Type}` | the lowering of `label`, checked to be of the Froglet type `Type` (a type error points at that text in the source) |
| `{each path sep "…" or "…"}` | every element `path` matched, lowered, joined by the separator; the `or` text when there are none |
| `{path before "…" after "…" or "…"}` | the same with a text before it and one after it when it wrote something, else the `or` text; each of the three may be left out, and they go after an `each` too |
| `{text}` | in a token's template: the token's text |
| `{escape(x)}` `{unescape(x)}` | `escape`: the text as the inside of a Froglet string literal (it can never become code or interpolation); `unescape`: backslash escapes decoded; `{unquote(x)}`: the text between its quotes, its escapes decoded |
| `{file.name}` | the source file's name without its extension (`tavern` for `tavern.dlg`) |
| `{runtime}` | the include path of the language's runtime |

A splice path must name a label of the rule, a rule, `text`, `file.name` or `runtime`; anything else is refused when
the declaration is read. A `{` not followed by a letter is literal text.

What the lowering writes where an identifier goes is checked: a name Froglet reserves (a keyword, or a name
starting with `__`) is an error at the source name (`FLW1103`).

Froglet text is copied as written; when its last line holds a `//` comment, a line break follows it so that the
comment does not swallow the template text after the hole.

A lowering is bounded, and stops with `FLW1201` (and no module) when it goes past a bound:

- the output: 16 times the source size, at least 1 MiB;
- the work: 64 elements lowered per token of the file, at least 65,536 (a template that splices a label twice, at
  every level of a nested structure, doubles its work at each level);
- a template that splices a node it is inside of (`Item = "{File}"` where the `File` holds the `Item`) would lower
  itself forever: it is reported at once, naming the template and the rule it splices.

### 3.6 Pieces: `include`, `needs`, `/=`

A piece is a `.fgram` file without a `language` block, read only through another grammar. Several languages may read the
same one, each with its own words.

```text
// flet-if.fgram
needs Condition, Block

tokens { keywords "if" "else" as keyword }
rules {
    Statement /= If
    If = "if" test:Condition then:Block other:Else?
    Else = "else" then:(If / Block)
}
```

```text
include "flet-if.fgram"
include "flet-if.fgram" { Condition = Calc   Block = Body   "if" = "when"   "else" = "otherwise" }
include "statements.fgram" without "flet-while.fgram", "flet-for.fgram"
```

- `needs A, B` names the rules or tokens that the grammar must declare. A missing one is a problem at the include of the
  grammar.
- `Rule /= A / B` adds alternatives to a rule that another file may declare. They are tried before those of the rule's own
  `=`, in the order they are read: a general fallback stays last. With no `=` anywhere, the additions are the rule.
  Annotations go with the `=`.
- `open Suffix`, in `rules`, says that other files add to `Suffix`: until one does, the rule is there and matches nothing, so
  `Value = NAME Suffix*` is read alone. Several files may say it, and a `Suffix = …` closes it. These are the places where a
  language is made to be extended.
- The path is relative to the including file, written with `/`, and stays inside the project's folder (the language's own
  folder for a language with a manifest). When no such file exists, a plain file name is that of a piece shipped with
  frog (`Tools/FletSelfHost/Bundled/froglet.grammar/`); a shipped piece includes only shipped ones.
  The folder holds `core.fgram`, `froglet.fgram`, `fletx.fgram` and `moss.fgram` at its root. The other files are
  grouped by language and family. Inside that tree, use relative paths so the grammar also reads directly from disk.
  Keep each file name unique: both assemblers publish `froglet/statements/flet-if.fgram` as `flet-if.fgram` for
  `include` and `without`, and keep the path for Go to Definition.
- Between braces, `Name = Name` replaces the name of a rule or a token, and `"word" = "word"` the text that a token
  reads, in that file and in all it includes. Labels are not replaced. A word replaced this way is written, where no
  template says otherwise, as the piece's own: `when` lowers to `if`. It is no name of the author's, so `FLW1103` does
  not look at it. The `until` character of a `push froglet.<entry>` follows the word too. The name of a token made by
  `keywords` is its word, and changes with it: one piece may be read twice, as two forms with their own words.
- `without` leaves out includes found below, by path or file name.
- A replaced name, a word or a `without` that serves for nothing is a problem.
- The same file with the same replacements is read once, whatever the ways to it. Files that include each other are a
  problem that lists them.
- Several files may declare one mode: its tokens follow the reading order. A token declared alike by two files is one
  token; declared differently, it is a problem, and so is a rule or a template that two files declare.
- When two files give two names to one text (`OPEN = "("`, `LEFT = "("`), a rule may use either name. This is refused when
  the two tokens do not do the same (`push`, `pop`, a template).

A problem found in an included file says so: `flet-if.fgram:3:5: …`. A grammar is read again when one of its files changes.

### 3.7 `layout = source`

By default (`layout = tokens`) a node with no template is its tokens, one after the other. With `layout = source` it is
written as it was, with what stood between its tokens: spaces, line breaks, comments. A file whose grammar has no
template and no replaced word is then lowered to itself, to the character, and every part of it is mapped as written.
This is for a language that is Froglet with other words or a few more forms: `if` + condition + block needs no template.

- A template still writes what it says; the text between tokens is kept inside what has none.
- A comment is Froglet's to read again. One that Froglet cannot read gets a template on its skipped token:
  `lower { comment = "// {text}" }`.
- A replaced word is set apart by a space where it would join its neighbour.
- A word of the grammar (a literal token) is not checked as a name (`FLW1103`); a name still is.
- `flet-string.fgram` copies the text between interpolations verbatim, including `is` in `"is${name}"`.
- `flet-name.fgram` reads `Name` as `IDENT` or `GENERATED_NAME` (a name starting with `__`). A language that
  includes this piece still reserves `__` for the lowering. `froglet.fgram` and languages that extend it
  preserve those names with `lower { GENERATED_NAME = "{text}" }` so they can read generated Froglet.

#### Testing the embedded Froglet grammar

`FROG_FGRAM_PARSER=1 frog check --no-cache main.flet` opts into an experimental reader for
ordinary `.flet` entries and imports. It assembles `froglet.fgram` from the pieces embedded in
the self-hosted compiler, builds parsing tables once per compilation pipeline and constructs
compiler nodes from the flat tree. The embedded reader stores token ranges and omits the
individual token leaves and most wrappers that have no compiler action. It retains a wrapper
when a cached subtree needs a root. These tables are separate from the complete trees used
for source maps, editing and lowering. Local files cannot replace these pieces. Installed syntax
providers and `.fletx` keep their readers. A rejected input or unsupported node goes back to
the default parser for diagnostics. The option is off by default while startup cost, memory
and diagnostic parity are measured. `Tools/FrogCliSelfHost/tests/FrogletGrammar.sh` compares
bytecode and errors; `Tools/FletSelfHost/tests/fast_parser.sh` also checks the trees directly.

The number, unit and percentage pieces use `numeric`. Froglet reads a leading minus as a separate
operator, so even `-9223372036854775808` contains an out-of-range token. Unit conversion still belongs
to the compiler. A literal or normalized value outside its range keeps the compiler's `FLET1002`.

`FROG_FGRAM_FLETX=1` tries the embedded `fletx.fgram` for ordinary screen entries
and imports. The host checks elements, attributes, addresses and state assignments on
the complete tree. Other languages can reuse the pieces without adopting these checks.
The experimental reader uses the tree to locate component functions, `state`,
`derived`, `store` and `effect`. It converts their bodies and initializers from
grammar tokens and shares the compiler's code generation for these forms. The
markup expander must consume exactly the tag span in the tree. The ordinary parser
still reads the generated Froglet. Errors and unsupported forms go back to the
default reader. `Tools/FletSelfHost/tests/fletx_reader.sh`
compares tokens and compiler trees directly, without fallback.

`FROG_FGRAM_TABLES=1` separately opts workbench source files into the table reader for
`frog lower`, compilation and the language server. Each process reuses tables for the two
most recently used declarations. Editing the grammar or an included piece produces a new
declaration with its own tables. On a complete match the reader rebuilds
the labelled nodes, tokens, comments and contextual colours used by the binder and lowering
passes. On deferral or failure the ordinary reader handles recovery and errors. The experiment
does not apply to data formats. `Tools/FrogCliSelfHost/tests/GrammarTables.sh` compares the
generated text, source maps, bytecode and diagnostics with the default reader.

`FROG_FGRAM_MOSS=1` tries the embedded `moss.fgram` for style modules and web pages,
including style modules inspected by the language server. It builds the same `MossFile`
objects that the resolver uses for checking properties and generating CSS. A syntax error
or an unsupported tree goes through the default Moss parser for diagnostics and recovery.
The option is independent of the two readers above. `Tools/FrogCliSelfHost/tests/MossReader.sh`
compares module bytecode, page assets and diagnostics with and without it.

### 3.8 `extends`

```text
language mylang { }
extends "froglet.fgram" without "flet-while.fgram" { "if" = "when" }
```

A grammar may start from another one, whole language or piece, and say only what differs. `without` and the braces are
those of an include. The base's `start`, `forms`, `runtime` and `layout` are kept unless the file's own `language` block
gives them.

- What the file declares, or a piece that it includes, replaces what the base declares under the same name: a token, a
  template, a rule with `=` (the alternatives that the base adds to that rule go too).
- `Rule /= …` adds in front of the base's alternatives.
- The file's own tokens win over the base's when both read the same length.

There is one `extends` at most, before every other block than `language`. A base may extend another grammar; a piece may not.

### 3.9 Tables of operators

A rule may not start with itself, so `10 - 3 - 2` cannot be written as a rule that nests to the left. A table can, and it
gives each operator its priority:

```text
operators Expression over Atom {
    right  "?" then:Expression ":"
    prefix "not" = "!{value}"
    none   "==" = "{left} == {right}" / "!=" = "{left} != {right}"
    left   "+" NEWLINE* = "({left} + {right})" / "-" NEWLINE* = "({left} - {right})"
    left   "*" = "({left} * {right})" / suffix "as" type:Type = "({value} as {type})"
    prefix "-" = "(-{value})"
    right  "^" = "power({left}, {right})"
}
```

- `Expression` is then a rule like another; `Atom`, a rule or a token, is what stands between the operators. The first line
  is read last (`1 + 2 == 3` is `(1 + 2) == 3`), the last one first.
- `left`: `a - b - c` is `(a - b) - c`. `right`: `a ^ b ^ c` is `a ^ (b ^ c)`. `none`: `a == b == c` is refused, by that name.
  `prefix` stands before its operand, `suffix` after it. A word goes for the operators after it too, up to the next one.
- A `/` stands between two operators of a line; they have the same priority, and go the same way. Two that start alike
  (`"is" "not" Type`, `"is" Type`) are tried in the order they are written.
- An operator is any expression of a rule (§3.3), labels included, that starts with something. What it reads is no operand.
- A prefix may stand wherever an operand does. It takes all that binds tighter than its own line: with `prefix "throw"` on the
  first line, `a ?? throw b || c` is `a ?? (throw (b || c))`.
- After `=`, the template of the operator: `{left}` and `{right}`, or `{value}` for a prefix and a suffix, are its operands,
  beside its own labels. Without a template it is written as a node without one is. Annotations go before the `=`.
- Each operator read is one node, from its first operand to its last. An expression of any length is read in one pass.
- One table may be read over two operands: `operators Expression over Atom, Header over HeaderAtom { … }`, for a language
  where `if ready { … }` cannot take a brace for its condition.

**Adding to a table**, from the same file or from a piece, says where:

```text
operators Expression /= {
    like "=="         suffix "is" type:Type name:Name?
    tighter than "*"  right "**"
    looser than "?"   left "|>"
    tightest          prefix "~"
    loosest           prefix "throw"
}
```

The operator is named by the word it starts with, or by its rule (`tighter than Cast`), `prefix "-"` when the word is also
an infix. Those of `like` are tried before those already there. Of two lines placed beside the same operator, the one read last
is the closer. A grammar that `extends` another replaces an operator of one word by declaring it again, and the whole table with
`operators Expression over …`.

### 3.10 Operations

A template may cite an operation in place of Froglet text, so that a grammar holds words and shapes only:

```text
lower {
    While = core.loop(test, steps)
    If    = core.branch(test, then, other)
    Let   = core.variable(name, value: value)
    TEXT  = core.text("{unquote(text)}")
}
operators Sum over Atom {
    left "+" = core.add(left, right) / "-" = core.subtract(left, right)
}
```

`core` is what the kernel of Froglet does: functions, variables, branches, loops, `match`, records, enums, classes, errors,
`async`, types. A grammar cites it without including anything. Each operation, with its parameters and what it does, is a
line of `Tools/FletSelfHost/Bundled/froglet.grammar/core.fgram`; `core.function(name: Name, parameters: Element*, result:
Type?, body: Statements)` reads so:

- a parameter has a kind: `Expression`, `Statements`, `Type`, `Name`, `Text` (the text itself, as `escape` makes it safe) or
  `Element` (a part that only another operation takes: a parameter, a field, an arm of a `match`);
- one with `?` may be left out, or be given a label that matched nothing; one with `*` takes any number of things. `Statements`
  takes any number of them too;
- an argument is a label or a path (`test`, `Rule.label`), a quoted template (`"{unquote(text)}"`), a number, or another
  operation (`core.nullable(core.Int)`; without parentheses when it takes nothing). It goes to the parameter at its place, or
  to the one it names, `value: total`; those come last. What is left goes to the last parameter, when that one is a list.

A label given to an operation of `core` as an `Expression` keeps its own value beside an operator, a member or a call:
`core.multiply(value, 2)` over a Froglet hole that holds `1 + 2` writes `((1 + 2) * 2)`. Parentheses are only written where
they may be needed. A text that you write, quoted or in an operation of your own, stays as it is: put them there,
`"(({value}) / 2)"`. Of a path that names several things in a document, a parameter that takes one gets the first.

A call is checked when the grammar is read: the name of the operation, how many arguments it has, their kinds, the labels
they name, and whether a label that may be missing, or be several, is given to a parameter that takes exactly one.

A piece declares operations of its own, which the grammars that read it cite, and the other operations too:

```text
operations robot {
    /// Goes forward.
    go(far: Expression, note: Text?): Statements = """robot.go({far}{note before ", \"" after "\""});"""
    back(far: Expression): Statements = robot.go(core.negate(far))
}
```

- In the text of an operation, a path names a parameter. `{body}` writes all of a list: a line each for `Statements`, commas
  between the others; `{each body sep "…"}` writes something else between them.
- The kind after the `)` is what the operation makes; it may be left out, and nothing is then checked about it.
- `{local.i}` is another name each time the operation is cited.
- `core` cannot be added to, nor changed. Operations that are made of each other are refused.

What Froglet, or another language of the project, already does is called with `from`:

```text
operations robot {
    raise(base: Expression, exponent: Expression): Expression = from "runtime/robot.flet"
    say(what: Text, times: Expression?): Statements = from "runtime/robot.flet"
    double(value: Expression): Expression = from "runtime/double.calc"
}
```

- The operation is a call to the function of the same name that the module exports. The path goes from the folder of the file
  that holds the line, and stays inside the project, or the folder of an installed language. The include is written once in
  each lowered file, as `include "…" as __from_…`, wherever that file is.
- The arguments are checked by the types of the function, and what is wrong is shown on the text the user wrote.
- A parameter is an `Expression`, a `Name`, or a `Text`, which arrives as a String; `Expression*` arrives as a List. From the first one with
  `?`, the arguments are passed by name, so the names must be those of the function; one that is not there is not passed, and
  the function gives it a default value.
- What a platform cannot run is refused as in any program: a module that includes C has no web page.

`Examples/modular/language-logic/` is a language whose operations are written in Froglet, in C and in another language.

In a lowering, type `robot.` to complete operation names. Hover shows the grammar
signature and its `///` comment. For a `from` binding to a `.flet` module it also
shows the matching exported signatures and comments. Go to Definition on the call
opens the grammar declaration; on the quoted path it selects the exported function
or opens the file at the top if no declaration can be read. The server uses unsaved
editor text, inspects up to 524,288 UTF-16 units per library and follows no imports.

In [the division example](../Examples/modular/division/), three grammars share the same rule for `5 / 2`.
Each defines `math.divide` independently. The result is `2`, `2.5` or a `Fraction(5, 2)` record.

#### Experimental direct construction of compiler nodes

With the self-hosted CLI, `FROG_CORE_TREE=1` tries to build the entry's syntax tree from its core
operations. The option is off by default. Try the [countdown example](../Examples/modular/countdown/example.count):

```sh
frog lower --no-cache Examples/modular/countdown/example.count
FROG_CORE_TREE=1 frog run --no-cache Examples/modular/countdown/example.count
```

The loop counts down from six, adding each number to the even or odd sum. It prints `12`, `9`
and, because the even sum is larger, `21`. Its [grammar](../Examples/modular/countdown/count.fgram)
uses several of the supported operations. The experiment accepts the following subset of `core`
and operations defined in terms of it:

- `module`, `statements`, `block` and `print`; `variable` and `constant` with a supported or
  inferred type. Only a typed variable can omit its initializer.
- `Int`, `Bool`, `Float`, `String`, `Any`, `Void` and `typeNamed` with a simple or qualified
  name such as `api.Item`. `List`, `Set`, `Map`, `Future`, `Result` and `Function` take
  supported types as arguments. In `fun(): Int?` the suffix belongs to the result:
  use `core.Function(result: core.nullable(core.Int))`. Support for a type does not imply
  support for its literals. `isType`, `asType` and `asTypeOrNull` accept the same target types.
- `record` with `field`, `enum` with `variant`, `new` and `makeVariant`. Read a field with
  `member` or `memberOrNull`, use `orElse` for a fallback, and copy a record with `copyWith`
  and `fieldValue`. `null` is a supported literal.
- `function`, `asyncFunction`, `parameter` (including defaults), `return`, `await`, `call` on a
  plain name or an anonymous function, `named` arguments and `evaluate` on a call. The [scaling example](../Examples/modular/functions/example.scale)
  defines `triple` and `twice` and prints `42` and `18`.
- `lambda` takes a single expression and `closure` takes a block of statements. Both accept
  `parameter` entries and an optional result type. For example, `core.call(core.lambda(value: 42))`
  produces `(fun() => 42)()`. The tree keeps the parentheses around the function.
- `class` and `abstractClass` with an optional base type and a list of interfaces. Use `property`,
  `constructor`, `method`, `overrideMethod` and `staticMethod` for members, `abstractMethod` in
  an abstract class, and `signature` in an `interface`. `makeBase` can be the first statement
  of a constructor. For example, `core.constructor(body: core.makeBase())` emits `init() { super(); }`.
  A misplaced member or base call leaves the whole file to the parser, even inside `core.statements`.
- Plain ASCII identifiers (excluding Froglet keywords), unsigned decimal integers of up to 18 digits,
  `number`, `true`, `false`, `negate`, `add`, `subtract`, `multiply`, `divide` and `remainder`.
- `equal`, `different`, `less`, `lessOrEqual`, `greater`, `greaterOrEqual`, `and`, `or` and `not`.
- `branch` with or without an alternative, `choose` for conditional values, `loop` (while),
  `forEach`, `forEntry`, `forRange` (with or without a step), `breakLoop` and `continueLoop`.
- `list`, `map` with `entry`, `emptyList`, `emptyMap`, `index` and `slice` with either or both
  bounds omitted. `assign`, `addTo`, `subtractFrom`, `multiplyBy` and `divideBy` accept a name,
  `member` or `index` as their target. `callMethod` and `callBase` accept named arguments and
  can stand in `evaluate`. `self` denotes `this`.
- `match` with `arm` blocks and `matchValue` with `armValue` expressions. Patterns include
  `anyPattern`, `textPattern`, `valuePattern` for unsigned integers, booleans and `null`, and
  `variantPattern` with nested patterns. Use `namePattern` for a binding inside a variant.
  `typePattern` accepts a non-nullable type and a binding name or `_` to discard the value.
- `text` for a literal or captured token, `textOf`, `join`, `error`, `throw`, `tryCatch`, `tryFinally`,
  `defer`, `succeed`, `fail` and `propagate`. The [handler example](../Tools/FletSelfHost/tests/grammar_pieces/handlers/example.guard)
  prints `0`, `2`, `4`, catches `incomplete` and prints `done` on exit.

The [shapes test grammar](../Tools/FletSelfHost/tests/grammar_pieces/types/shapes.fgram) builds a
`Point` with named fields, wraps it in `Shape.At(p)` and prints its coordinates. As in the parser,
`core.makeVariant("Shape", "Empty")` produces a member access (`Shape.Empty`), while a variant
with values produces a call. `core.new(core.typeNamed("Point"), ...)` also produces a call;
`core.new(core.typeNamed("api.Point"), ...)` calls a member of `api`, and
`core.new(core.List(core.Int))` produces a generic construction.

Lowering still supplies the generated source, diagnostics and source map. The entire tree must match
the generated spelling, including separators. An empty `match` and ambiguous uses of `propagate`
fall back to the parser: for example, `core.index(core.propagate("r"), 0)` spells `r?[0]`,
which the lexer reads as optional indexing. Unsupported operations, function or
nullable constructor targets, a nullable suffix on a whole function type, long integers,
preserved layout and installed syntax extensions leave the whole entry to the parser.
The compiler still checks field names, constructor arguments and payload types.
`PIECES_ONLY=direct` selects the strict tree comparisons and fallback checks in
`Tools/FletSelfHost/tests/grammar_pieces.sh`. `Tools/FrogCliSelfHost/tests/CoreSyntax.sh` compares
bytecode and diagnostics with the switch off and on, and checks the example's output with Node.js.

### 3.11 `checks`: shape and type rules

Flint checks the parsed source before lowering, so it can distinguish two forms even when both become the same
Froglet type. A grammar selects the checks for its own files. They need no project profile and run no user code.

```text
checks {
    count Scene.lines at least 1
    count Scene.lines at most 200
    require Scene starts with Greeting
    require Scene ends with Choice "End the scene with a choice."
    forbid Choice.debug
    forbid Jump
}
```

- `count` counts the direct children with the given label, tokens included. `require Rule.label` means at least
  one. `forbid Rule.label` forbids any; `forbid Rule` forbids the node itself. Counts range from 0 to 1,000,000.
- `starts with` and `ends with` inspect the first or last direct **rule** child, ignoring punctuation and other
  tokens. Both checks fail if there are no rule children. A missing child is reported on its parent, an excess child on
  the first one over the limit.

In [the units example](../Examples/modular/units/), `walk 2m + 3s` fails at `3s`. The same sum in metres passes.

```text
checks {
    type Metres = Length
    type Seconds = Time
    type Quantity = same(value)
    type Sum "+" = same(left, right)
    require Walk.total is Length "Walk expects a distance in metres."
}
```

- `type Rule = Name` gives each node of that rule a type local to the grammar. Names are case-sensitive.
  `require Rule.label is Name` requires at least one match and checks every match against a declared type.
- `type Rule = same(label, …)` gives the node the type of the first matching child in source order and requires
  all other matches to have that type. A repeated label works too. At least one child must match across the
  labels. A token or a node with no declared type fails where its type is needed. An error already reported
  in a child's type is not repeated at the parent.
- `type Sum "+"` names the first non-prefix operator of §3.9 starting with that literal. The table passes through the
  result type, including when there was just one operand. For a check against a Froglet type after lowering,
  use a typed splice (§3.5).

A final quoted message replaces a failed check's default text. Checks from pieces and bases accumulate;
include replacements apply to rule names and operator words. Unknown rules, labels and required types, and
giving a rule two types, are errors in the grammar. A grammar including all its pieces takes up to 256 checks;
`same` takes up to 16 different labels. Source checks run only after successful lexing and parsing, children
before parents, and report at most 100 errors per file.

## 4. Using a language from Froglet

```froglet
include "tavern.dlg" as tavern;

tavern.Tavern("Ada", 7).run(TavernScene.intro, [0, 0]);
```

A path include of a file the language claims compiles the lowered module in its place: the alias names its
exports, and its exported enums are also known under their own names. The include is resolved relative to the
including file, like any path include. Errors in the language file — the language's own (`FLW…`) and Froglet's in
the holes and typed splices — are reported at the place in the `.dlg` file they come from, through the source map.

The lowered module and the runtime are the language's code, whoever includes them:

- they may include only files inside the language's folder (`FLET1738` otherwise), like the code of a package;
- a language shipped by an installed package (`.frog/packages/<package>/languages/<id>/`) gets that package's
  capabilities, and no more;
- any other language — in the project's `.froglet/languages`, in `FROGLET_LANGUAGES`, beside the tool — gets no
  capability: its runtime may use the standard library's pure parts, but a module that needs one (`net`, files,
  processes, …) is refused (`FLET1736`), even when the project itself may use it. Do that work in a `.flet` file of
  the project and pass the result to the language's code, or ship the language in a package that is granted it.

## 5. `frog lower`

```text
frog lower <file> [--map]
```

Prints the Froglet module a file of a workbench language becomes, as frog compiles it. With `--map`, prints the
source map instead, as JSON: `source` (the file's path), `generated` (the path the module is compiled under), and
`segments`, each with `generatedStart`,
`generatedLength`, `sourceStart`, `sourceLength` (UTF-16 offsets) and `verbatim` (true when the text is copied as
written — a Froglet hole or a token — false for template glue, mapped to the node it was written for). Exit code 1
when the file has errors, which are printed with `file:line:column`.

## 6. Editor features

For a file of a workbench language the server offers:

| Feature | From |
|---|---|
| Diagnostics | the lexer, parser and binding (`FLW…`), and `checks` (`FLINT…`); on a clean file, Froglet's diagnostics on the lowered module, mapped back |
| Semantic tokens | each token's `as` type; inside Froglet text, Froglet's own colours; definitions marked as declarations |
| Document symbols | `@node(outline:)`, nested as the nodes are |
| Folding | `@node(fold)` nodes and runs of comment lines |
| Completion | the literal tokens the grammar accepts at the cursor and the names a `@ref` may take there; inside Froglet text, Froglet's completion (names starting with `__` hidden) |
| Definition, references | `@define` / `@ref` |
| Rename | a defined name and its uses; refused when the lexer would not read the new name as the same token (it does not match the pattern, or a keyword wins: `end` is not an `IDENT` when `end` is a keyword), when it is a Froglet keyword or starts with `__`, or when it is already defined in the same scope |
| Hover | the definition's kind and name, the comment above it and its number of uses; inside Froglet text, Froglet's hover |

## 7. Diagnostic codes

| Code | Meaning |
|---|---|
| FLW1000 | the language's declaration is refused (the problems are listed) |
| FLW1001 | a character no token matches |
| FLW1002 | syntax error: the tokens expected where the parse stopped |
| FLW1101 | a reference to a name that is not defined (with a suggestion) |
| FLW1102 | a `unique` name defined twice |
| FLW1103 | a name the lowering cannot write (a Froglet keyword, or `__…`) |
| FLW1201 | the lowering went past a bound: its output, its work, or a template splicing a node it is inside of (§3.5) |
| FLINT1008 | a node fails a shape check (§3.11) |
| FLINT1009 | a node has no type where one is needed, or its type differs from the one required (§3.11) |
| FLET1736 | (Froglet) the language's code uses a module that needs a capability its package is not granted (§4) |
| FLET1738 | (Froglet) the language's code includes a file outside the language's folder (§4) |

## 8. Not implemented

The embedded form (a language inside a `.flet` file), `use syntax`, `layout`, translators written in
Froglet or compiled to WASM, `std.lang`, `frog lang eject`, TextMate grammar generation, incremental lexing, and
error recovery by inserting an expected token. See the design for what each is meant to be.
