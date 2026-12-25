# Modular Froglet

Run the examples from the repository root with a locally built frog on PATH.
For a source checkout, replace `frog` with `dotnet run --project Tools/FrogCli --`.

## A syntax package

```sh
frog run Examples/modular/counting/main.flet
```

The example prints 42. The package claims `repeat` only in modules where
`demo.loops` is active. Two active owners produce FLET1745. A denied owner
does not participate. The ordinary extension pattern delimits a statement.
A `grammar` declaration names a package-relative .fgram file with
`forms = embedded`. The grammar receives the complete construct. Set
`passthroughCapture` to a tokens capture to pass only the inside of its braces.
The same Workbench engine handles files, snippets and `frog lower --map`.
The compiler parses the result as plain Froglet. No executable lowering grant
is needed for a grammar. A `froglet` lowering still needs `lowering-code`.

Use `{local.left}` in a grammar template for a private temporary. Repeated
references on one rule node agree. Each expansion gets fresh identifiers,
including when a caller already uses the generated spelling. JSON name
templates and name expressions, and generated Froglet code, use the reserved
prefix `__local_` for temporaries. Keep public names literal or captured.
Public declaration collisions still report FLET1716.

## Files, aliases and embedded languages

```sh
frog run Examples/modular/polyglot/main.flet
frog run Examples/modular/polyglot/consumer.flet
frog lower Examples/modular/polyglot/library.sum --map
```

Both programs print 42. The first uses French spellings, an arithmetic declaration
and a small SELECT expression language. The second calls a .sum library using
ordinary Froglet. The .sum file and the inline sum use one arithmetic grammar.
There is no SQL connection. SELECT yields the expression and the caller prints it.

In `project.pad`, `languages { sum = "arithmetic.fgram" }` maps a suffix without
its dot to a grammar under the project root. The self-hosted compiler and its
language server use the same rules. `sum` and `"*.sum"` mean the same thing.
Several selectors separated by commas can share one reader:

```pad
project weather {
    include std
    languages {
        "*.temp", degrees   = "temperatures.fgram"
        "legacy/**/*.temp"  = "legacy.fgram"
        "legacy/*.temp"     = "current.fgram"
        "legacy/report.temp" = "report.fgram"
        "data/*.cfg"        = "interop.json"
        "data/defaults.cfg" = "interop.env"
    }
}
```

Paths start at the directory of `project.pad`. An exact file wins, followed
by the rule for its immediate directory (`dir/*.temp`), the closest recursive
rule (`dir/**/*.temp`), then the project-wide extension. Order does not matter.
Here `legacy/report.temp` uses `report.fgram`, `legacy/a.temp` uses
`current.fgram`, `legacy/sub/a.temp` uses `legacy.fgram` and `a.degrees`
uses `temperatures.fgram`. A recursive rule also covers its own directory.

Use `/` between literal path segments. Only the extension ignores case.
The only wildcards are the forms above; `**/*.temp` is another spelling of
`*.temp`. Repeating a selector, escaping the project with `..`, or claiming
`.flet`, `.fletx`, `.fleti`, `.fletproj` or `.pad` reports `FLET1763`.
`frog doc --json` lists distinct extensions and includes `selectors` when
any mapping for that grammar is path-specific. A data mapping chooses how
to read a file when included; it does not load data into the manifest.

Grammars can live in subfolders. In the [weather example](../Examples/modular/file-languages/),
`project.pad` maps `legacy/report.temp` to `grammars/reports/report.fgram`.
That grammar includes `../weather/pieces/numbers.fgram` relative to its own
folder. An include can reach a sibling folder inside the project boundary.

`rename { retourner = return }` adds a spelling in project code.
Strings, comments and qualified member names keep their spelling. A header such
as `disable async` rejects both async declarations and await expressions. Project `syntax.deny = [for, while]`
also rejects aliases. It checks user spellings in .flet files, leaving generated
loops and dependency implementations alone.

The compiler accepts embedded forms at the positions the package pattern
declares. A file mapping selects its expression grammar. All
generated declarations and calls are checked by Froglet.

## A C-like language

```sh
frog lower Examples/modular/mini-c/math.monc
frog run Examples/modular/mini-c/main.flet
```

Mini C accepts a sequence of one-argument int functions. The return expression
is a Froglet hole. The grammar exports normal typed functions and the caller
prints 42. Here int means Froglet Int. The example implements neither C pointer
semantics nor a C ABI.

## Replace a source module

```sh
frog run Examples/modular/providers/main.flet
```

This prints 11, 12, 13, 11, 13, 11 and 12 on separate lines. The allocator
is an example source module. These declarations select an implementation of
its API. They do not change the VM's memory allocator.

* `replace { allocator = pool }` in project.pad supplies the project default.
* `use allocator arena` in the header selects arena in one file.
* `import allocator.{cost} from fastmap` binds the unqualified name cost to
  fastmap. Other imports keep their own selection.
* `with allocator(pool) { ... }` changes qualified allocator calls in that
  block. Nested blocks restore the outer choice when they close.

The original source module declares the contract. Named imports compare just
their requested exports. Whole-module selections compare all public exports.
FLET1764 identifies a missing or incompatible signature. Parameter names, types,
defaults, modifiers, return types and overloads matter. Method bodies and
private fields may differ. Both providers must be readable Froglet source.
The project deny list outranks local selections.

### Replace a module in a test

```sh
frog test Examples/modular/test-double
```

`signup.flet` imports `mailer`. In `signup_test.flet`, the line

```text
replace { mailer = fake_mailer }
```

puts `fake_mailer.flet` in place of `mailer.flet` in the whole program of that test file: the file itself, `signup.flet`,
and every other file of the project it reaches. `mailer_test.flet` and `frog run` keep the real mailer. Several modules are
separated by commas or lines: `replace { mailer = fake_mailer, shop.clock = fixed_clock }`.

* The line stands at the head of a `*_test.flet` file, before its imports, with the file's `use` and `disable` lines.
  `frog check` checks that file with its replacements. `frog run` and `frog build` refuse the line even when the test
  file is the entry (FLET1763). In an imported file or a file that is no test it is FLET1763 too; after an import it
  is a syntax error, whose help says where it goes.
* The contract is the one of project.pad's `replace`: named imports check the signatures they request, and `include`
  or a wildcard import checks all public signatures (FLET1764 on a mismatch). The fake may export more, such as
  the `sent()` that the tests read.
* A test file's `replace` wins over project.pad's, and a file's own `use` over both. An import with `from` keeps its
  own provider. A fake that calls the real module writes `use mailer mailer;` at its head.
* A module that no file of the project reached by the tests includes is FLET1763: a misspelled name would otherwise leave the
  real module in the tests without a word.
* Both sides are Froglet source modules. A module such as `std.time` has no Froglet source to compare with (FLET1764): put
  it behind a module of the project (`clock.flet`) and replace that one. An installed package, a folder with its own
  project.pad and what the compiler includes by itself keep their own modules.

Why this form. The three that existed do not serve: project.pad's `replace` changes the program and every test file, and
`use` and `with` change only the file they are written in, not the code under test. `replace` already means "in the whole
program", so a test file takes the same block with the same meaning, for the program that `frog test` builds from it. Giving
that reach to `use` in a test file was the other way: the same line would then mean two things after the name of its file.

### Import and block restrictions

```sh
frog run Examples/modular/scopes/main.flet
frog check Examples/modular/mini-c/math.monc
frog build --bytecode Examples/modular/mini-c/math.monc -o build/math.fletbc
```

The program prints 40 and 1. Its local std/collections.flet declares a factory
named Map. The import selects an implementation written with a keyword alias.
Both factories return the same built-in Map type. The compiler checks the
exported signatures after translating the aliases.

An import or include ending in `without syntax` declines the library syntax in
that file, including recommended syntax. Its functions remain available.
`with disable(while) { ... }` restricts just the enclosed source, including
nested blocks. The outer while is legal again after the closing brace. A block
can also restrict an extension keyword, allocation or recursion. An inner
scope cannot lift an enclosing restriction.

## Styles and game rules

```sh
frog lower Examples/modular/moss/card.moss
frog run Examples/modular/moss/main.flet
frog lower Examples/modular/game/rewards.loot
frog run Examples/modular/game/main.flet
```

The styles project overrides .moss only in that project. Its grammar handles
style declarations and one optional boolean variant, including inline
`moss { ... }`. It returns declaration strings. Production MOSS uses LilyFrame
for token resolution, typed Style values and CSS emission. That provider remains
available in projects without an override.

The loot grammar turns each item into a typed predicate. The game supplies a
uniform roll from 0 to 99. For a 20% chance, 19 succeeds and 20 fails. A level
below the minimum always fails. The sample prints true, false and false.

## Compiled data

See [Data in Froglet](DATA.md) for ordinary data files, optional dataset aliases, runtime
readers and the commands to run the examples.

## Experimental interop.json

The interop.json example is an opt-in language experiment with no stability
guarantee. It is local to this example project. Only a project that explicitly
maps the suffix treats .json source modules as programs. Keep ordinary JSON
data in std.json. A project can use both at once.

```sh
frog run Examples/modular/interop.json/coexist.flet
```

This prints 13. At runtime, std.json parses the number 8. At compile time
the experimental grammar supplies the heal function from skills.json.

In `Examples/modular/interop.json/coexist.flet`, put the caret after `st` in
`include std.json as json;` and request completion. The Froglet server lists
include targets from the active host and named datasets from the project.
Selecting `std.json` replaces the whole path and keeps the alias. After
`std.` the list shows the remaining names, such as `json`.

### Compile a replacement

```sh
frog lower Examples/modular/interop.json/balance.json
frog run Examples/modular/interop.json/main.flet
frog lower Examples/modular/interop.json/skills.json
frog run Examples/modular/interop.json/program.flet
```

This project's .json grammar treats an object as a set of named Int functions.
`{ "damage": { "multiply": 3 } }` emits
`export fun damage(base: Int): Int { return (base * 3); }`.
The original combat module declares the contract. The project selects balance
for combat, so the caller still imports combat.damage and prints 30. Changing
the number and recompiling changes the implementation. No JSON reader is
needed at runtime. A .flet module takes precedence over mapped suffixes.
Two mapped files with the same module name are ambiguous. Use a path include
to select one explicitly.

In skills.json, each function takes one integer called base. Its body can use
integer literals, "base", multiply (base times the operand), add, lt and if.
Operands are recursive expressions. The compiler checks conditions and return
types. The sample prints 13, 20 and 22. This language is a subset of JSON,
with identifier keys and fixed operators. Use std.json for general data.

## A client without a JSON grammar

```sh
frog run Examples/modular/json-client/main.flet
```

The client imports the library's ordinary api.flet. Only the library maps JSON.
Its private path include uses its own project.pad, including when a package owns
the include. The client denies `return` in its own code. The library may still
use it. Both clients print 13, 20 and 22.

## Call the JSON program from Java

From the repository root in PowerShell with a JDK 22 or newer and frog on PATH, run the following commands.

```powershell
$javaOut = "build/modular-java"
frog build --java Examples/modular/interop.json/api.flet --java-package demo --class Skills --engine jvm -o $javaOut
$runtime = (Get-ChildItem Tools/FrogJava/runtime/src/main/java -Recurse -Filter *.java).FullName
javac -encoding UTF-8 -cp "$javaOut/classes" -d "$javaOut/classes" $runtime "$javaOut/src/demo/Skills.java" Examples/modular/interop.json/Main.java
java -Xverify:all -cp "$javaOut/classes" Main
```

The .flet entry exposes applyHeal and applyBonus with Froglet Int signatures.
These public names must differ from the generated heal and bonus functions
because this JVM engine puts them on the same implementation class.
Java calls the compiled program and prints 13, 20 and 22.

## Combining completion languages

A grammar can use another vocabulary for one token. The editor asks the outer
parser which terminals are legal at the start of the current declaration. A
`complete` option on a candidate token supplies extra suggestions. It has no
effect on matching, type checking or generated code. Only one provider is allowed
per regular token. Skipped tokens and keyword groups cannot declare a provider.

```sh
code Examples/modular
frog run Examples/modular/moss/main.flet
frog run Examples/modular/game/tooltip.flet
```

* Open `moss/card.moss`. In `moss/styles.fgram`, the property token ends in
  `as property complete css`. Type `disp` for `display`, then `display: ` for
  `flex`, `grid` and other values. Try the same in the `moss { ... }` block
  in `moss/main.flet`. The client uses the active syntax package's grammar for
  token captures inside the block. The built-in CSS vocabulary covers common
  properties and simple values, including MOSS shorthand. The owner still defines
  which declarations compile. This example does not validate full CSS.
* Open `game/reward.hint`. The token in `game/tooltip.fgram` declares
  `complete loot`. The editor reads the `loot` mapping from the nearest
  project.pad and offers `chance` after `drop ruby at level 5 `. The tooltip
  module exports the text as a string. The same words in `game/rewards.loot`
  generate a function. Delegation uses the current declaration prefix, respects
  project denials and stops after one level to avoid cycles.

## Editor support

Open the game example in VS Code with the Froglet extension installed.

```sh
code Examples/modular/game
frog run Examples/modular/game/main.flet
```

Open `drops.fgram` for declaration diagnostics, highlighting and suggestions after
`as ` or `@`. In a lowering template, complete Froglet keywords such as `export` and
`fun`. Inside a splice such as `{probability}`, completion uses captures from that rule. Open `rewards.loot` and press Ctrl+Space at the start of a line,
after `drop ruby ` or after `drop ruby at level 5 `. The grammar supplies
`drop`, `at` and `chance` respectively. The nearest saved project.pad supplies the
extension mapping, including for projects in subfolders. The client assigns the
Froglet Workbench mode to matching plain text files. Existing modes such as JSON
remain in place. Save the grammar and edit a source file to refresh its tokens.

In `Examples/modular/interop.json/main.flet`, completion inside `combat.{...}`
and in `print(damage(10))` uses the exported signature in `combat.flet`.
Run `frog run Examples/modular/interop.json/main.flet` to exercise the provider.

The editor indexes `include ... as alias` names as modules. For example, type `dis` in
`Examples/modular/data/main.flet` to complete `display`, then `display.window.` for `width`.
Engine functions from bundled `core` and `studio` contracts require an active module,
a Studio project or a generated engine contract. The data example needs only `std`.
Run `frog run Examples/modular/data/main.flet` to check the same source.

Open Examples/modular/interop.json as the workspace root with the Froglet language
server running. Restart the server after adding an extension to project.pad.
The `froglet/languages` response advertises `.json` for this workspace. The
nearest project.pad selects the grammar on each request. Unmapped projects
keep their existing file handlers. In skills.json the outline lists heal and
bonus, and semantic tokens come from interop.json.fgram. In program.flet, complete
`skills.` or go to the definition of `skills.heal` to navigate to its JSON key.
This navigation supports aliased path includes within the project. Completion
in .flet buffers also offers active extension keywords and project aliases,
omitting disabled core words. In Examples/modular/mini-c,
replace x in a return expression with an undefined name to see a diagnostic
on the original .monc expression. The server reads unsaved source buffers and
the saved project and grammar files.

```sh
dotnet test Tests/Froglet.LanguageServer.Tests --filter "FullyQualifiedName~WorkbenchLanguageTests|FullyQualifiedName~LanguageRegistryTests"
```

## Restricted scalar code

```sh
frog run Examples/modular/shader/main.flet
```

This command succeeds silently. `profile = shader` is a conservative bytecode
check after lowering on each target pass. It rejects allocation instructions,
string constants, call cycles and calls whose targets or effects the compiler
cannot prove (including native functions). It generates no GPU code.
The separate restrictions `syntax.deny = [allocation, recursion]` or
`disable recursion` use the same checks. This checks the compiler's instructions,
not physical runtime memory use or code linked later from precompiled binaries.

```sh
dotnet test Tests/Froglet.Tests --filter FullyQualifiedName~ModularTests
```

The test suite runs the examples and checks the negative projects in
Tests/Froglet.Conformance/modular. FLET1763 reports malformed selections,
FLET1764 a contract mismatch, FLET1765 an allocation restriction and FLET1766
a recursion restriction.

## Resource scopes

Run `frog run Examples/modular/resources/main.flet`. The example uses
`using (var source = Handle("source"); var copy = Handle(source.name + " copy")) { ... }`.
The copy closes before the source on return. A second example fails during acquisition
and closes only the first handle before entering the catch block.
The short form `using var source = Handle("source") { ... }` remains valid.
