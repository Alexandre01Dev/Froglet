# Foreign forms

`foreign-forms.tsv` lists the forms other languages write where Froglet writes another form: the names and shapes a
model brings from the languages it was trained on (`s.toUpperCase()`, `c ? a : b`, `KeyboardEvent`, `border-radius`
in a `.moss` file). Each row gives the foreign form, the Froglet form, whether the two mean the same thing, the level a
repair rule should have, and what the compiler written in Froglet does with the foreign form today. The table feeds the
hint rules of `Diagnostics/Hints.flet` and `Diagnostics/MossHints.flet`; it is not read by the compiler.

Every row is proved by `Tools/FletSelfHost/tests/foreign_forms.sh` against the real compiler.

## Columns

The file is tab-separated, with a header. In a cell, `\n` is a line break, `\t` a tab and `\\` a backslash.

| Column | What |
|---|---|
| `kind` | member, function, type, keyword, operator, statement, literal, markup-attribute, markup-event, markup-form, moss-property, moss-value, moss-selector |
| `on` | the Froglet type a member is used on (String, List, Map, Set, Int, Float, Optional, Event); empty otherwise |
| `foreign` | the form as another language writes it, with the placeholder names below |
| `from` | the languages or frameworks that write it so, comma-separated |
| `froglet` | the Froglet form with the same names; empty when Froglet has no equivalent |
| `same` | `always`: the Froglet form means exactly what the foreign form means in every language of `from`; `mostly`: it differs on an edge, named in `note`; `differs`: two languages of `from` mean different things by the same spelling, or Froglet has no equivalent |
| `level` | the proposed level of a repair: `certain` (same is always and the rewrite is mechanical), `to check`, or `never` (only an explanation) |
| `today` | what the Froglet-written compiler does with the foreign form now: `accepted` (it compiles), or the first error's code and `write-certain`, `write-to-check`, `help-only` (a help or message that names every word the Froglet form adds), `nothing-useful` |
| `note` | one sentence, when needed; a row that is not `always` says why. A note that starts with "Accepted with another meaning" marks a silent trap: the foreign form compiles and does something else |
| `probe` | the template of the probe programs (below) |
| `expect` | what the Froglet probe prints, as the foreign program prints it in its language; empty for probes that are only compiled |
| `agree-when` | for a row that is not `always`: the shapes for which every reading gives the same Froglet code, each `shape :: Froglet example => expected output`, separated by ` \|\| ` |
| `intent-when` | for a row that is not `always`: the shapes that reveal which reading the writer meant, each `shape :: foreign example => Froglet example => expected output`, separated by ` \|\| ` |

## Silent traps

A silent trap is a foreign form the compiler accepts with another meaning than it has in at least one language of
`from`: `today` is `accepted` and `same` is `mostly` or `differs`, and the note starts with "Accepted with another
meaning" and gives the value each language prints. The probe prints the Froglet result, so the proof pins what Froglet
does. These rows are the list from which linter warnings can be chosen; `HANDOVER-box-names.md` lists them.

## The columns agree-when and intent-when

A row whose `same` is `mostly` or `differs` may say when a rewrite is safe anyway and how to tell what the writer meant:

- `agree-when`: argument shapes for which every reading gives the same Froglet code, so a rule may write it as
  certain there. Each item is `shape :: Froglet example => expected output`.
- `intent-when`: syntactic shapes that reveal which reading was meant, with the Froglet form for each. Each item is
  `shape :: foreign example => Froglet example => expected output`.

Items are separated by ` || `. The proof writes one probe per item (folders `a<i>` and `i<i>` beside the row's
probes), compiles it and, for a runnable template, checks its output.


## Placeholders and probe templates

A `.flet` probe starts with `include std.math as math;` and these names, which the forms use as placeholders:
`s = "Hello, World"`, `t = "World"`, `xs = [3, 1, 2]`, `ys = [4, 5]`, `ws = [10, 9, 1]`, `m = {"a": 1, "b": 2}`,
`st` (a `Set<Int>` holding 1 and 2), `n = 7`, `x = 2.5`, `c = true`, `k = "a"`, `o: String? = null`, `p: String? = "hi"`.

| `probe` | The program |
|---|---|
| `print` | the names, then `print(<form>);` |
| `stmt` | the names, then the form as statements |
| `stmt:<expression>` | the same, then `print(<expression>);` |
| `check` | the names, then the form; compiled, never run |
| `bare`, `bare:<expression>` | the form alone at the top of the file (an import), then the print |
| `fletx` | `app.fletx`: a component `App` whose `return` is the form, with `count` (a state), `items`, `shown`, `name` and a listener `f` in scope, and a component `Badge(label: String)` |
| `fletx-body` | `app.fletx`: the form as the first statements of `App`, after `state count = 0;` |
| `fletx-top` | `app.fletx`: the form as the file's declarations |
| `moss` | `app.moss` holds `style card { <form> }`; `main.flet` includes it and prints `className(s.card)` |
| `moss-top` | `app.moss` is the form; `main.flet` as for `moss` |

The `.fletx` and `.moss` probes are compiled, not run.

## What the proof checks

For each row: the Froglet probe compiles; `today` is what the compiler does with the foreign probe; a `certain` row has
`same` = `always` and no existing rule writes another line for it; a `never` row has `same` = `differs` or no Froglet
form; a row that is not `always` has a note; the Froglet probe of a row whose `same` is `always` or `mostly`, and every
example of `agree-when` and `intent-when`, compiles and prints its expected output on the C# engine's VM.

## Adding a row

1. Write the foreign form with the placeholder names, in the template that fits (`print` for an expression).
2. Write the Froglet form, `same`, `level`, `note`, and in `expect` what the foreign program prints in its own
   language (in Froglet's display: `true`, `[1, 2]`).
3. Put `?` in `today` and run the proof on that row with `--discover`: the line `row N` says what the compiler does;
   copy it into `today` once read.

## Running the proof

On a machine with a C# `frog` built with MOSS (`dotnet build Tools/FrogCli -c Debug -p:LilyFrameRoot=<LilyFrame>`):

```
bash Tools/FletSelfHost/tests/foreign_forms.sh <C# frog> /tmp/ff --rows 2-260
bash Tools/FletSelfHost/tests/foreign_forms.sh <C# frog> /tmp/ff --rows 261-520
bash Tools/FletSelfHost/tests/foreign_forms.sh <C# frog> /tmp/ff --rows 521-640
bash Tools/FletSelfHost/tests/foreign_forms.sh <C# frog> /tmp/ff --rows 641-767
```

`--rows` takes line numbers of the file (the header is line 1); each part runs in four to ten
minutes. Without `--rows` the whole table is checked in one go (longer than ten minutes). Each run prints one `FAIL`
line per failing row and ends with `N of M rows proved`; it exits 0 when every row is proved.

## In `frog fix`

`frog fix` (Tools/FrogCliSelfHost/src/Cli/Fix.flet) repairs with this table, through
Tools/FletSelfHost/Diagnostics/FixTable.flet. The table reaches the compiler as data: `bash generate.sh` writes
Tools/FletSelfHost/Diagnostics/ForeignFormsData.flet from this file and from every `Bundled/<package>/foreign-forms.tsv`;
run it after each change to a table (`generate.sh --check` exits 1 when the module is out of date, and FixTable.sh
checks it). `frog check` prints the same messages as before; the table writes only in `frog fix`.

Each row becomes one rule, named and filed in a category:

| kind and on | category | rule name | matched at |
|---|---|---|---|
| member on String | strings | `string.<member>` or `string.<member>()` | FLET1213/1218/1205/1403 whose receiver the compiler typed as `on` |
| member on List | lists | `list.<member>()` | idem |
| member on Map | maps | `map.<member>()` | idem |
| member on Set | sets | `set.<member>()` | idem |
| member on Int, Float | numbers | `int.<member>()` | idem |
| member on Optional | optionals | `optional.<member>()` | idem |
| kind markup…, or on Event | markup | as above, by its kind | as above |
| kind moss… | moss | as above | as above |
| kind type | types | as above | as above |
| function | the category of its `on`, else syntax | `<head>()`, e.g. `len()` | a call at the error's span with the same number of arguments |
| anything else (statements, operators, keywords) | syntax | the foreign tokens it replaces, e.g. `===` | the error's line, as tokens |

The hand-written hints keep their categories (FLET1202/1204: names; FLET1214–1217: types; FLET19xx: markup; LF:
moss; parse errors: syntax; FLET1213/1218 by the receiver's type) and their names, `hint.<code>.<words of the
message>`. When a hint writes a certain line, it wins over the table; the table repairs only where no hint writes.

A row's level decides what `frog fix` does: `certain`, the repair is applied; `to check`, applied only where one of
the shapes of `agree-when` or `intent-when` that FixTable.flet recognises holds at that place (a string literal
receiver or argument, an ASCII-only receiver, a first argument that is the literal 0, a literal index, a comparator
given), else proposed (`to check ...`) and not applied; `never`, only its note is printed under the error (`table:`).
A rule never rewrites a member of a class of the user's: it matches by the type the compiler checked.

Every applied repair is checked: the file is compiled again, and the repair is kept only if its error is gone and no
new error appears; else it is undone and printed as `undone`. Rounds go on while one keeps a repair, at most 21 (20
repairs per file is the most `frog fix` applies). When a row's form, or several rows, give more than one Froglet
line, each is compiled in memory and only those that compile are proposed, never applied.

### A library's table

A library ships its own `foreign-forms.tsv` beside its `project.pad`, with the same columns and an optional
`category` column (its sub-category: `geometry.vectors`). A bundled package's table lives at
`Bundled/<package>/foreign-forms.tsv` and is compiled into the generated module; a project's library (a dependency
with `path = "..."`, or a folder `.frog/packages/<name>`) is read when `frog fix` runs. Its rows may only reach the
library: a member row's `on` must be a type the library declares, a function row's Froglet form must call one of its
functions or modules, and a file is repaired by it only when it includes or imports the library. Other rows are
refused, and `frog fix --list` prints them. Examples/Froglet/fix_table_library is a complete example.

`frog fix --skip <category>` and `--only <category>` (both repeatable, a library's name takes all its sub-categories)
choose the categories; a project turns some off in its project.pad with `fix { skip = [lists, std.http] }`, read by
the Froglet frog only (the C# frog's manifest loader refuses the setting). `--list` prints each category, its number
of rules, its origin and whether it is on; `--report <file>` writes every applied, undone, proposed and refused repair
as JSON (file, line, code, rule, category, library).
