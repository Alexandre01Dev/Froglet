# Documenting a grammar

`frog doc tally.fgram` writes a Markdown reference to standard output. Give it the file with the `language` block.
It follows `include`, `extends`, bindings, `without` and added alternatives through the same reader as `frog lower`.
It can read a stand-alone grammar, a project language or a language beside its `language.json`. Include paths stay
within the language folder, or within the project for a grammar mapped in `project.pad`. Shipped pieces are available
by name. Project `syntax.deny` entries still apply.

| Command | Result |
|---|---|
| `frog doc tally.fgram --check` | Check examples and list every rule or operator missing `///`; exit 1 if any are missing. |
| `frog doc tally.fgram -o tally.md` | Write the page to a new file. |
| `frog doc tally.fgram --json` | Print the `frog-grammar-doc/1` model. Add `-o tally.json` to write it to a new file. |
| `frog doc tally.fgram --output book` | Write `book/index.md` and `book/grammar.json`. Choose a folder where neither file exists. |

With `--check`, missing text prevents output. Without it, undocumented forms still appear. A bad grammar or a failed
example prevents output in every mode. Try [Tally](../../../Examples/modular/grammar-doc/).

## Writing the text once

Put consecutive `///` lines immediately above `language`, a token, a rule, an operator table, an operator or an
operation. One space after the slashes is optional. `///` by itself keeps a blank line. A blank source line or an
ordinary `//` ends the block. The text travels with the declaration in its piece, including a declaration read under
another name. Write the prose so it makes sense with either spelling. An overriding declaration has its own text.

````text
rules {
    /// A single calculation.
    ///
    /// ```tally
    /// total 2 + 5 times 8
    /// ```
    /// ```output
    /// 42
    /// ```
    File = item:Total EOF
}
````

Each checked block is a complete input file. Its lines are joined with `\n`. A plain language id such as `tally`
requests compilation. An optional `output` block immediately after it gives the expected lines, including a final
newline per line. The matching `fletx syntax` and `moss syntax` tags request syntax checks only. Blocks for other
languages are illustrations. A form that occurs in either kind of checked example can show the fragment the parser
read for it (up to 160 characters). A form without a matching example still shows its shape.

## What is checked

No example runs. The two kinds share a limit of 64 examples per reference and 4096 UTF-16 code units per example.

### Compiled examples

With the language id alone, the workbench lexes, parses, binds and lowers the input. The Froglet parser and bytecode compiler check the result
in memory as one self-contained module in the gradual edition. There is no resolution of imports, package code,
project extensions or `extern` declarations. A dependency such as a `from` operation that emits an include makes
an example ineligible. The lowered text also has a limit of 4096 UTF-16 code units.

To check `output`, frog must be able to derive every line statically: the entire module must
consist of `print` calls, each with one string literal or one integer expression (`+`, `-`, `*`, parentheses,
unary minus; each value between −1,000,000 and 1,000,000). It rejects a mismatch and any output it cannot verify.
Omit the output block to check compilation alone. Project policies beyond the grammar gate, platform availability,
runtime errors and termination need separate checks on trusted programs.

### Syntax-only examples

The [Fletx](../../FletSelfHost/Bundled/froglet.grammar/fletx.fgram) and
[Moss](../../FletSelfHost/Bundled/froglet.grammar/moss.fgram) references use these fences:

````text
/// ```fletx syntax
/// state count = 2;
/// var badge = <p>Items: {count}</p>;
/// ```

/// ```moss syntax
/// tokens { space.m: 12px }
/// style card { padding: space.m }
/// ```
````

The documented grammar must parse the whole block. The screen parser also checks the original Fletx text,
including matching tag names. The Moss parser reads the original sheet. Neither check loads dependencies,
compiles bytecode, checks types or resolves styles. An `output` block is an error here. A plain `fletx` or
`moss` tag still requests compilation in a grammar with that id, including a custom grammar.

## Reading the result

Markdown and the `--check` summary give separate counts. In `frog-grammar-doc/1`, `examplesSyntaxChecked`
counts only the syntax-only blocks, `examplesCompiled` counts only successful compilations, and `outputsChecked`
counts the compiled examples whose output was verified statically.

The model groups `words` by `use` on the page and keeps `mode` in JSON. It lists `forms`, `operators` (highest
priority first in each table, equal numbers bind equally), `operations`, `types`, `imports`, `checks` and
`undocumented`. Names in `calls` refer to operation signatures in `operations`, including nested calls and only
the `core` operations cited. `origins` give the declaring files and lines. `lowering` is the call or the original
quoted template. Types come from tokens marked `as type` and operations returning `Type`; imports come from the
runtime, `from` and the import operations. `compilerTargets` lists the compiler's target names. A grammar has
no declarations for per-target refusals or kernel replacements yet. The reference does not infer those from
arbitrary templates or compile external implementations.

Editor clients can read `source.docAbove(at)` on a `FgramSource`, `ruleDoc(rule)`, `grammarShape(rule.body)`,
`tokenShape(token)` and `templateText(template)` in `Workbench.FgramDocs`. Pass a fresh `FgramDetails` as the
last argument to `readFgram` to keep the calls before expansion, then use `GrammarPage(reading, details)` after
a successful read. These APIs inspect declarations only. The command performs the example checks separately.
