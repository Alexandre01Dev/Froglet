# Documenting a grammar

`frog doc tally.fgram` writes a Markdown reference to standard output. Give it the file with the `language` block.
It follows `include`, `extends`, bindings, `without` and added alternatives through the same reader as `frog lower`.
It can read a stand-alone grammar, a project language or a language beside its `language.json`. Include paths stay
within the language folder, or within the project for a grammar mapped in `project.pad`. Shipped pieces are available
by name. Project `syntax.deny` entries still apply.

| Command | Result |
|---|---|
| `frog doc tally.fgram --check` | Check examples and list every rule or operator missing `///`; exit 1 if any are missing. |
| `frog doc tally.fgram --run-outputs` | Run examples that have `output` blocks in a restricted VM and compare their output before writing the reference. |
| `frog doc tally.fgram -o tally.md` | Write the page to a new file. |
| `frog doc tally.fgram --json` | Print the `frog-grammar-doc/1` model. Add `-o tally.json` to write it to a new file. |
| `frog doc tally.fgram --output book` | Write `book/index.md` and `book/grammar.json`. Choose a folder where neither file exists. |
| `frog doc tally.fgram --examples` | Generate a separate catalogue of complete examples grouped by task. |
| `frog doc tally.fgram --examples --filter core.multiply --json` | Return the examples that use multiplication. |

With `--check`, missing text prevents output. Without it, undocumented forms still appear. A bad grammar or a failed
example prevents reference output. Try [Tally](../../../Examples/modular/grammar-doc/).

## Generating a catalogue

Run these commands from the repository root:

```sh
frog doc Tools/FletSelfHost/Bundled/froglet.grammar/froglet.fgram --examples --filter "accumulate"
frog doc Tools/FletSelfHost/Bundled/froglet.grammar/fletx.fgram --examples --filter MarkupFor
frog doc Tools/FletSelfHost/Bundled/froglet.grammar/moss.fgram --examples --filter MossAttribute --json
frog doc Examples/modular/grammar-doc/tally.fgram --examples -o tally-book
```

`--examples` uses the same output paths as the reference. It runs separately from `--check` and `--declarations`.
The optional `--filter` matches a substring of a task, title, form or operation, ignoring case. An empty
catalogue is a successful result. Omit the filter to see all tasks found for the grammar.

The generator starts with fenced inputs from `///` comments. It derives more files by following the start
rule through choices, optional parts, repetitions, token patterns and operator tables. A parsed example
can also supply a token spelling or a surrounding file into which the generator inserts an alternative.
The generator uses operation names to combine steps such as declaring, updating and displaying a variable.
For example, Tally
uses the name `Total` and the word `times` from its include bindings. For larger grammars, task templates
combine expressions with loops, variables and functions, markup with component arguments, or style declarations
with selectors. Only inputs accepted by the assembled grammar survive. Changing a piece on disk changes the
next catalogue. A grammar that accepts just one command may yield only one example. The search is bounded
and cannot guarantee coverage of every form, lexer mode or context-sensitive constraint. For count checks,
it tries bounds of up to 16 repeated items. A smaller vocabulary can also produce a smaller catalogue.

`--json` writes `frog-grammar-examples/1`. The root contains `language`, `version`, `executed: false`, `limited`,
`count` and an `examples` array. The array groups entries by `need`:

```json
{
  "need": "Apply an operator",
  "title": "Use times in Calculation",
  "code": "total 6 times 3",
  "forms": ["File", "Total", "Calculation", "Calculation \"times\"", "Number"],
  "operations": ["core.module", "arithmetic.answer", "core.multiply", "core.number", "core.print"],
  "origin": "generated",
  "validation": "compiled"
}
```

For localization, translate `need` and `title`. Preserve code, identifiers and enum values. `forms` lists
rules and operator nodes in the accepted tree. `operations` follows their declared calls, including calls
inside other operations. A call in a kernel grammar may be unresolved. The list describes declarations;
it cannot tell which calls would execute.

Every entry passed whole-file lexing and parsing without recovery diagnostics, plus any declared grammar checks.
`validation` records the rest:

| Value | Checks |
|---|---|
| `compiled` | Binding, lowering and isolated bytecode compilation as described below. A failure drops the candidate. |
| `screen` | The Fletx screen parser also accepted the original text. |
| `sheet` | The Moss parser also accepted the original sheet. |
| `syntax` | Grammar checks only, including languages with kernel extensions, external dependencies or no lowering. |

Generation uses the declaration-only grammar reader. It never loads an extension kernel, resolves example
imports, runs an example or checks expected output. The reader still checks `from` names against local files.
`origin: "documented"` means a comment supplied the input. Stale inputs are skipped during generation;
use the ordinary reference command to check the author's examples and expected outputs.

The search considers up to 64 documented inputs, 1,536 distinct candidates, 200,000 generation steps and
512 accepted files before filtering. The time budget is 20 seconds, checked between candidates and during
generation. `limited` reports when a search budget stops the generator. Each candidate is at most 1,024
UTF-16 code units, with at most 4,096 after lowering. The generator ignores changes to integer magnitude
alone when removing duplicates.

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

No example runs by default. The two kinds share a limit of 64 examples per reference and 4096 UTF-16 code units per example.

### Compiled examples

With the language id alone, the workbench lexes, parses, binds and lowers the input. The Froglet parser and bytecode compiler check the result
in memory as one self-contained module in the gradual edition. There is no resolution of imports, package code,
project extensions or `extern` declarations. A dependency such as a `from` operation that emits an include makes
an example ineligible. The lowered text also has a limit of 4096 UTF-16 code units.

By default, to check `output`, frog must be able to derive every line statically: the entire module must
consist of `print` calls with one argument each. A string literal, a small integer expression or a Boolean
expression is allowed. Integer expressions support `+`, `-`, `*`, `/`, `%`, parentheses and unary minus.
Every integer, including intermediate results, must be between −1,000,000 and 1,000,000. Divisors must be nonzero.
Boolean expressions support literals, comparisons of small integers, `!`, `&&` and `||`. Both sides must be
verifiable even with short-circuit evaluation. Frog rejects a mismatch and any output it cannot verify.
Omit the output block to check compilation alone. Project policies beyond the grammar gate, platform availability,
runtime errors and termination need separate checks on trusted programs.

### Running examples with expected output

Put these lines immediately above `language` in a copy of [count.fgram](../../../Examples/modular/countdown/count.fgram):

````text
/// ```count
/// let n = 3;
/// while n > 0 { show n; set n = n - 1; }
/// ```
/// ```output
/// 3
/// 2
/// 1
/// ```
````

Run `frog doc count.fgram --run-outputs -o book`. This mode accepts only `--json` and `--output` (`-o`).
Plain `doc` and `--check` reject this output because it needs execution. `--declarations` skips examples.
Catalogues, packages and site generation never opt in.

Each matching example with an `output` block starts a fresh VM. An empty block expects silence.
Without that block the example only compiles. The VM captures `print(value)` in memory, including each
final newline. A mismatch, refusal, VM error or exhausted budget stops the command before any reference
is printed or written. There is no fallback to another runner.

The grammar may use pieces and `core` operations. Kernels, runtime modules and operations `from` a file
are refused. Scalar calculations, variables, comparisons, branches, loops and single-argument
`print` are supported. A program may call up to eight local functions directly. Parameters must be
`Int`, `Bool` or `String` values. A function may return one of those types or `Void`.
All bodies share 16 local slots, including parameters. The verifier rejects recursion, even in unused
functions, as well as closures, references and indirect calls. For example, a rule can lower to
`fun twice(x: Int): Int { return x + x; } print(twice(21));` with an `output` block containing `42`.
Constants are integers, booleans, strings or null. An example with addition can only
use string literals directly in `print`, so no loop can grow a string. There are no collections,
native members, clock, files, network or other host services. Each example is limited to 16 globals,
64 constants, 256 bytecode instructions and 4096 executed instructions. The string constants together,
the expected output and the captured output each have a limit of 4096 UTF-16 code units.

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
counts the compiled examples whose output was verified, statically by default or in the VM with `--run-outputs`.

The model groups `words` by `use` on the page and keeps `mode` in JSON. It lists `forms`, `operators` (highest
priority first in each table, equal numbers bind equally), `operations`, `libraries`, `types`, `imports`, `checks` and
`undocumented`. Names in `calls` refer to operation signatures in `operations`, including nested calls and only
the `core` operations cited. `origins` give the declaring files and lines. `lowering` is the call or the original
quoted template. The top-level `types` include type checks, tokens marked `as type` and operations returning
`Type`. The `imports` list keeps the runtime, `from` clauses as written and import operations.

### Following an operation to its kernel

Run `frog doc Examples/modular/kernels/minigo.fgram --json` from the repository root. In
[the slice piece](../../../Examples/modular/kernels/froglet.kernel/slice.fgram), `kernel.slice` takes
`items: Expression*` and returns `Expression`. Its `library` is the operation namespace `kernel`.
Each parameter records its `name`, `kind`, `optional` and `many` flags. The `lowering` says `from "slice.flet"`,
relative to the piece. The operation's `from` object gives the path relative to the **root grammar** and the
requested function name:

```json
{ "file": "froglet.kernel/slice.flet", "name": "slice" }
```

In Markdown, **Kernel libraries** groups the same dependencies by file. In JSON, find that `file` in
`libraries`. Its `names` list contains `slice`, `window`, `load` and `store`, each once. Its `types` include
`record Slice<T>`. The `functions` list shows matching top-level exports, including
`slice<T>(items: List<T>): Slice<T>`. Each entry gives a `signature`, `parameters` with names and types, and
a `result`. An omitted type is `null`. These are the library's declared types. The grammar's operation kinds
describe the fragments passed to the lowering. An operation composed from other operations, such as Mini-Go's
`kernel.add`, has `calls` and no direct `from`.

The inventory covers declarations, including operations that a particular input might never use. A requested
name can have several declarations or none. `inspected` means the built-in parser could read the `.flet` text
already consulted by the grammar reader. The reader retains up to 524,288 UTF-16 code units in total for this
purpose. Files beyond that budget, other languages and files with syntax errors keep their requested names
with `inspected: false`. Documentation never follows library imports, loads project syntax for libraries,
compiles or runs library code, or checks that a signature matches a call.

### Availability

`compilerTargets` lists the compiler's target names. For an inspected library, `declaredAvailability` records
the target/platform pairs allowed by explicit `target` and `platform` file headers. A function's list also
accounts for `@target` and `@platform` on that declaration. For example, `target native, jvm` with
`@platform(linux)` and `@target(jvm)` gives `["jvm:linux"]`. Native platforms use bare names such as `linux`;
the web target uses `web`. Absent, unknown or conflicting selectors give `null` (Markdown: `unknown`).
These declarations alone cannot establish that a project, its imports or the lowered program build on a target.

### Editor API

Editor clients can read `source.docAbove(at)` on a `FgramSource`, `ruleDoc(rule)`, `grammarShape(rule.body)`,
`tokenShape(token)` and `templateText(template)` in `Workbench.FgramDocs`. Pass a fresh `FgramDetails` as the
last argument to `readFgram` to keep the calls before expansion, then use `GrammarPage(reading, details)` after
a successful read. These APIs inspect declarations only. The command performs the example checks separately.
