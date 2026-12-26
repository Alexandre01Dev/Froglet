# Translate a file between two Workbench languages

`frog translate <file> --to <target.fgram>` writes the translated text to standard output.
The self-hosted CLI finds the source language by extension, just as `frog lower` does:
use the project's `languages` table in `project.pad` or install a Workbench language.
The target is a grammar file. Its folder is the root for local includes.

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

Translation supports direct labels, simple labelled repetitions, literal punctuation,
single-child alternatives, token arguments and operations defined through other calls.
It cannot infer an operation from an arbitrary quoted template, a runtime module,
a transformed splice or embedded Froglet. It can refuse valid programs that need
more complex grammar choices, layout, grouping or recursion than the writer supports.
Skipped comments and original spacing are discarded. Round trips preserve the verified
operations and lowering; they may change the spelling and layout.

The Workbench entry point is `translateDocument(lowerDocument(sourceLanguage, source), targetLanguage)`
in `Workbench.Translate`. Inspect `diagnostics` on failure and `text` and `map` on success.
Run `bash Tools/FrogCliSelfHost/tests/Translate.sh /absolute/path/to/frog` from the repository
root to check both directions, source maps and rejected translations.
