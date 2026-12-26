# Translate a file between two Workbench languages

`frog translate <file> --to <target.fgram>` writes the translated text to standard output.
The self-hosted CLI finds the source language by extension, just as `frog lower` does:
use the project's `languages` table in `project.pad` or install a Workbench language.
The target is a grammar file. Its folder is the root for local includes.
`translate` passes no `lowering-code` grants to either grammar. A `kernel = "…"`
declaration fails with `FLET1750` even when `frog lower` has permission to use it.

Try the [two calculation languages](../../Examples/modular/translate/) from the repository root:

```sh
cd Examples/modular/translate
frog translate example.sums --to words.fgram > result.words
frog translate result.words --to sums.fgram
```

The first command translates `show 2 + 5 * 8` to `answer is 2 plus begin 5 times 8 end`.
In `words`, addition binds more tightly than multiplication. The group around `5 times 8`
keeps the answer at 42. The second command prints:

```text
show 2 + 5 * 8
show - 1 + 3 + 4
```

## Translate a loop with nested branches

From the repository root, translate the [countdown](../../Examples/modular/countdown/example.count)
into [March](../../Examples/modular/countdown/march.fgram) and back:

```sh
cd Examples/modular/countdown
frog translate example.count --to march.fgram > result.march
frog translate result.march --to count.fgram > back.count
frog lower example.count > original.txt
frog lower result.march > translated.txt
frog lower back.count > back.txt
cmp original.txt translated.txt
cmp original.txt back.txt
```

In [the translated program](../../Examples/modular/countdown/example.march), each loop
instruction begins with `do`. March puts the value before the destination in `put`,
and `equals` binds more tightly than `mod`. The parentheses preserve the parity test:

```text
repeat while n above 0
    do when ( n mod 2 ) equals 0 then
        increase even by n
    otherwise
        increase odd by n
    end
    do put n minus 1 into n
done
```

The last `when` has no `otherwise`. Both programs print `12`, `9` and `21`.

The [Steps grammar](../../Examples/modular/countdown/steps.fgram) inherits the same
operations from Count and uses indentation for its blocks. Try the following from
`Examples/modular/countdown`:

```sh
frog translate notes.count --to steps.fgram > notes.steps
frog translate notes.steps --to count.fgram
```

In an `indentation = spaces` target, pair `INDENT` and `DEDENT` in the same
sequence. Each level adds four spaces. These markers must be unlabelled and
have no lowering of their own. Comments before the first or next statement
follow that statement across changes of level.

The placement of a repetition determines which words are repeated:

| Target rule fragment | How the writer uses the argument |
| --- | --- |
| `"{" body:Step+ "}"` | Write one pair of braces around the ordered statements. |
| `("do" action:Command)+` | Write `do` for each statement. `+` requires at least one; `*` also accepts an empty list. |
| `("else" "{" no:Step+ "}")?` | Omit the entire group for an empty argument. Otherwise write one `else` block containing all its statements. |

## Pair statements from two branches

The [Pairs grammar](../../Examples/modular/countdown/pairs.fgram) writes the two
branches of `core.branch(test, yes, no)` side by side. From `Examples/modular/countdown`:

```sh
frog translate choices.count --to pairs.fgram > result.pairs
frog translate result.pairs --to count.fgram
```

In [the source](../../Examples/modular/countdown/choices.count), the true branch prints
`11` then `12`, and the false branch prints `21` then `22`. The target rule contains
`("pair" yes:Command "or" no:Command)+`. Each iteration takes the next statement
from each branch, in order:

```text
when 2 above 1
    // First choice
    pair say 11 or say 21
    pair say 12 or say 22
end
```

For this rule, each label must supply exactly one value per iteration. Removing
`show 22;` leaves `show 12;` without a partner. Frog reports `FLW1202` there and
prints nothing.

The first labelled position of a repeated group fixes the number of iterations.
Later positions can take a variable number of values if there is only one possible
split. For example, with `("pair" yes:Command "or" no:Command+)+`, one `yes`
takes the whole `no` list. Two `yes` and two `no` give one of each per pair.
Two `yes` and three `no` are ambiguous: either pair could take the extra statement.
With multiple pairs, `no:Command?` must be present in every pair or none, and
`no:Command*` must be empty. Frog checks the resulting text with the target grammar.

An optional group `("pair" yes:Command+ "or" no:Command+)?` works differently.
Frog omits it when both arguments are empty. Otherwise it writes the group once,
with all the `yes` statements followed by all the `no` statements. Each `+` still
requires at least one statement, but the two counts can differ.

Both kinds of group need at least one labelled position. Labels must be distinct
and each must correspond to an argument. Unlabelled elements must be literals
or tokens with fixed spellings.

### Nest a group inside each pair

To omit `or` together with the false branch, use
`("pair" yes:Command ("or" no:Command)?)+`. With two `yes` statements, zero or
two `no` statements work. One `no` would leave its owner unknown. For
`("pair" yes:Command ("or" no:Command)+)+`, a single pair can have several `or`
clauses. Multiple pairs require one `or` clause each. The same count checks
apply at every level.

An inner choice can select a spelling from the operation in a single position:

```text
("pair" yes:Command ("or" no:Say / "otherwise" no:When)?)+
```

With `otherwise` declared as a keyword, this writes `or` before a print and
`otherwise` before a nested branch. Each alternative must capture the same
label once, through a named rule with a known core pattern. Exactly one pattern
must match the value. If both rules lower to `core.print(value)`, Frog refuses
the choice even when the keywords differ.

## Keep comments with their statements

From `Examples/modular/countdown`, try `frog translate notes.count --to march.fgram`.
Count declares `skip NOTE = /#[^\r\n]*/ as comment`. March declares
`skip COMMENT = /\/\/[^\r\n]*/ as comment`. The last instruction in the loop
keeps its comment above the entire command, including March's `do`:

```text
    // Advance
    do put n minus 1 into n
```

Frog attaches consecutive comments to the following statement. Comments on separate
lines after the last token stay at the end of the file, in order. For example, try
this in `Examples/modular/countdown`:

```sh
printf 'show 42;\n# Answer checked\n# End' > final.count
frog translate final.count --to march.fgram
```

```text
say 42
// Answer checked
// End
```

The writer puts these comments at column one, after any closing keywords or braces.
In an indentation-based source, use column one when the file ends inside a block.
An indented comment there could belong to the block, since a comment alone does
not trigger a `DEDENT`.

Frog copies a comment verbatim when the target accepts that spelling. For line
comments with a literal `#`, `//`, `--` or `;` followed by `[^\r\n]*` or `[^\n]*`,
it can also change the marker. The source map links the new marker to the original
one and maps the copied body character by character. A generated line break before
a final comment maps to that comment. The writer uses the target indentation and
LF line breaks.
Re-reading must recover every comment at its expected span on the same operation
or at the end of the file, even if a competing skip rule would produce identical Froglet.

Use `as comment` on both skipped tokens. The target needs a comment token in its
default mode and must skip newlines. Frog refuses comments after code on the same
line, inside an expression, just before a closing brace or in a file with no code.
It also refuses skipped non-whitespace text without a comment declaration and
comments it cannot represent. Both text and `--map` remain empty on failure.

## Translate function definitions and calls

[Scale](../../Examples/modular/functions/scale.fgram) supplies an implicit integer
parameter named `n`. [Formula](../../Examples/modular/functions/formula/formula.fgram)
writes the parameter and the return expression explicitly. From the repository root:

```sh
cd Examples/modular/functions
frog translate example.scale --to formula/formula.fgram > formula/result.formula
frog translate formula/result.formula --to scale.fgram > back.scale
frog lower example.scale > original.txt
frog lower formula/result.formula > translated.txt
frog lower back.scale > back.txt
cmp original.txt translated.txt
cmp original.txt back.txt
```

The `formula` subdirectory has its own `project.pad`, so Frog can read the translated
file there. The first translation writes:

```text
define triple ( n ) = n * 3
define twice ( n ) = n * 2
apply 14 to triple
apply 9 to twice
```

Both programs print `42` and `18`. The function name, factor and argument keep their
source spans even though `apply` puts the argument first. The generated `n` tokens
map to the whole definition that supplied them.

Scale's start rule is `File = steps:Define+ steps:Show+ EOF`. Both repetitions
contribute to one ordered argument of `core.module`. On the way back, Frog checks
each element against the full operation pattern of each section. For example, a
`Define` must return `core.multiply("n", factor)` and have exactly the declared
parameter. A function that adds its factor, or consistently renames `n` to `x`,
cannot be expressed exactly in Scale.

This works for adjacent `+` and `*` repetitions of named rules sharing a label.
Each rule must have an identifiable operation pattern, and each element must match
exactly one pattern. Every `+` section must receive an element. A definition after
a call, a missing section, or overlapping matches cause `FLW1202`. Frog preserves
the original order and never drops an extra parameter or argument to fit the target.

### Separate list elements

From [the Formula folder](../../Examples/modular/functions/formula/), try:

```sh
frog translate sum.formula --to commas.fgram > sum.commas
frog translate sum.commas --to formula.fgram
```

The first command writes:

```text
define sum ( a , b , c ) = a + b + c
sum ( 10 , 12 , 20 )
```

In [Commas](../../Examples/modular/functions/formula/commas.fgram), `inputs:Parameter % ","`
requires at least one parameter. `(arguments:NUMBER % ",")?` also allows a call
with no arguments. Each `%` takes one ordered argument list. Its element must be
a labelled rule or token reference and its separator must have a fixed spelling.
The map points each generated separator to the next element. Inside a repeated
group, a list needs an earlier fixed position to determine the iteration count.
For example, `("pair" yes:Command "or" no:Command % ",")+` can write several
`no` statements for one pair, or exactly one per pair for multiple pairs.
`(arguments:NUMBER % ",")+` has no such position and is refused.

## Call the same local Froglet function

From [the division example](../../Examples/modular/division/):

```sh
frog translate symbolic/example.calc --to parts.fgram > result.parts
frog translate result.parts --to symbolic.fgram
```

The first command writes `out of 2 take 5`. The second prints `5 / 2`.
Both call `math.divide(5, 2)` to construct a fraction. The [symbolic grammar](../../Examples/modular/division/symbolic.fgram)
declares `from "fraction.flet"`. The [piece included by Parts](../../Examples/modular/division/symbolic/operations.fgram)
declares `from "../fraction.flet"`. Each path starts at the file that declares
the operation. Both resolve to the same [module](../../Examples/modular/division/fraction.flet).

Frog compares the full resolved path, the qualified operation name, the ordered
parameter names, kinds and cardinalities, and the result kind. A copy of the
module in another folder fails this check. So does `--to integer.fgram`, where
`math.divide` performs integer division.

`frog lower` on the two files can show different relative `include` paths and
module aliases. During translation Frog lowers both spellings relative to the
original file's folder and compares the complete generated text there. The
target grammar still resolves its own `from` declarations. Only direct `.flet`
modules are supported here: another file extension can select a different
language in another project.

## What makes a form translatable?

Both grammars describe their meaning in `lower` and `operators`. For instance, `Show`
uses `core.print(value)`. `Answer` uses `words.display(total)`, whose body is
`core.print(result)`. The rule names, labels and keywords can all differ. Frog follows
the calls to the same `core.print` and matches the argument by its parameter position.
Similarly, `core.add(left, right)` matches `core.add(right: right, left: left)`.

The Workbench keeps the operation tree, including nested calls, ordered lists, token
spellings and source spans. Starting at the target's start rule, it writes literals and
fills labelled positions with the corresponding arguments. A rule with one child can
pass it through. An exact splice such as `Together = "{expression}"` can put grouping
delimiters around it. The writer uses the target operator table for precedence and
associativity. Use `frog lower` on each file to inspect the generated Froglet.

Before printing, Frog parses, binds and lowers the candidate with the target grammar.
It checks both the operation tree and the exact generated Froglet. An earlier alternative
in the target grammar can read a plausible spelling as a different operation. That
translation fails even when both operations happen to emit identical Froglet.
This check does not compile or run the program.

## Diagnostics and limits

On failure the command exits nonzero and leaves standard output empty. Grammar errors
point into the grammar. Source errors keep their original diagnostics. Errors found
when reading the translation are mapped back to the source file. `FLW1202` reports
an unsupported form or a failed equivalence check. For example, removing the `times`
operator from `words.fgram` points to the `*` in `example.sums` at line 1, column 12.

`frog translate example.sums --to words.fgram --map` prints a JSON source map in place
of the text. Each segment has zero-based `generatedStart`, `generatedLength`,
`sourceStart`, `sourceLength` and `verbatim`. Offsets count UTF-16 code units.
The generated path is `<translated>`. An operator's target spelling maps to the
original operator; copied token text maps character by character.

Translation supports direct labels, labelled repetitions, the groups above, literal
punctuation, single-child alternatives, token arguments and operations defined through other calls.
It cannot infer an operation from an arbitrary quoted template, a `{runtime}` splice,
a transformed splice or embedded Froglet. It can refuse valid programs that need
more complex grammar choices, layout, grouping or recursion than the writer supports.
Original spacing is discarded. When the target skips spaces and
newlines, the writer indents repeated statement bodies in loops, branches and blocks.
Round trips preserve the verified operations and lowering; they may change the spelling
and layout. For instance, `back.count` has spaces before semicolons.

The Workbench entry point is `translateDocument(lowerDocument(sourceLanguage, source), targetLanguage)`
in `Workbench.Translate`. Inspect `diagnostics` on failure and `text` and `map` on success.
If you pass a custom `folder` to `lowerDocument`, pass it to `translateDocument` too.
Run `bash Tools/FrogCliSelfHost/tests/Translate.sh /absolute/path/to/frog` from the repository
root to check both directions, source maps and rejected translations.
