# Modular Froglet

Design analysis, 13 December 2026. Translated from the French analysis "Froglet modulaire"
(published artifact, read in `froglet-main` at d3482fc8). It is a design note, not a spec:
`project.pad` forms marked "exists" are verified in the code, every other form is proposed and
must be aligned with the `project.pad` reader. Codes written `FLET17xx` are still to be assigned.

## Summary

Everything rests on two rules.

1. **Every extension reduces to ordinary Froglet before type checking**, whether it is a keyword,
   an embedded `sql { }` block or a whole language.
2. **Every choice is set at four levels, and the most precise one wins** (syntax, allocator,
   `Map`, cycle collector), under a ceiling that only the host and `project.pad` can set.

Half of the pieces already exist. What is missing is mostly hygiene, one scope resolver, and the
contracts of the replaceable parts.

### Path of a modular program

```
 .flet + library syntaxes          ┐
   (pool for, repeat, query…)      │
 Embedded blocks                   │    Reduction to ordinary Froglet
   (sql { }, moss { }, regex { })  ├──► (compiler sandbox, bounded budget,
 Files in another language         │     hygiene, position map)
   (.dlg, .moss, .fletfr)          ┘            │
                                                ▼
                                   Slot resolution
                                   (allocator, Map, async…:
                                    block › import › file › project.pad › std)
                                                │
                                                ▼
                                   Typed Froglet, checked once
                                     → VM · FletVm and its JIT · native C · web
                                       (the frozen C# IL backend receives the same
                                        Froglet, with nothing new)
                                     → LSP, debugger, precompiled packages
```

**Ceiling:** what the host and the `deny` of `project.pad` refuse is never reopened at any level:
not by a file, not by an import, not by a block.

### The four levels (the most precise wins)

| Level | Scope |
|---|---|
| `project.pad` | the whole project |
| File header | this file |
| Import | one name, in this file |
| Block | a few lines |

### Three open decisions, with recommendations

1. **Scope of keyword conflicts.** Today two installed packages that want the same keyword are
   refused (FLET1745). *Recommended:* only look at the syntaxes the project activates itself,
   since those of dependencies already arrive reduced.
2. **Hygiene of declarations.** *Recommended:* full hygiene of local variables and free references
   from v1; a declaration is visible to the user only if the syntax declares it in `introduces`.
3. **One or two syntax machines.** JSON "features" and the `.fgram` workbench do the same thing
   twice. *Recommended:* one activation and hygiene model for both, with JSON manifests kept as the
   short form.

## What already exists

Read in `froglet-main` (d3482fc8) on 13 December. Each row is a piece the rest builds on, not an idea.

| Piece | Where | What it already gives | What is missing |
|---|---|---|---|
| Package syntaxes | `Froglet/Extensions`, manifest `kind: feature` | Leading-keyword constructs, 7 categories (declaration, member, modifier, statement, expression head…), activation by `use feature;` read before parsing | optional / recommended / required levels, `import … with syntax` |
| Lowering written in Froglet | `FletFrogletLowering.cs` | Runs on the VM with no capability: pure std and std.math, 200 M instructions, 512 MiB, 4 MiB of output; same text, same result | It receives and returns text: the origin of names is lost, so no hygiene |
| Limits and conflicts | `FletActiveSyntaxSet.cs`, `security.md` | FLET1744 (core keyword forbidden), FLET1745 (two installed packages, same word), FLET1707, FLET1716 (generated name collides), FLET1746 (budget), FLET1711 (depth 16) | Renaming a keyword at import |
| Removing syntax | `forbiddenSyntax`, `validationRules` | Closed list: class, inheritance, async, throw, try, lambda, cast, fat-arrow-lambda… and rules (explicit-types, no-any…) | Open the list to every construct (for, while…) and expose it to the project |
| Project settings | FROGLET_SPEC §15.1.1 | `allocator auto\|malloc\|mimalloc`, `edition`, `strict;` header, `capability net "…"` | File, import and block levels; one shared resolver |
| Language workbench | `Froglet.Workbench`, `froglet.workbench` | A language declared as data (`language.json` + `.fgram`) becomes a typed Froglet module; `frog lower x.dlg --map`; colors, errors, outline, rename in the LSP | Syntax embedded in a `.flet`, translators written in Froglet, the editor itself |
| File in another language | `include "app.moss" as s;` | MOSS compiles to a Froglet module (FLET1280 without LilyFrame's MOSS compiler) | Choosing the extension in `project.pad` |
| Precompiled packages | `frog build --package` | Public headers + `.fletbc` linked before any backend | Nothing for this topic: this is what stops a syntax from leaking |

> **Decided on 13/12 and in progress elsewhere:** the std `pool` syntax (pool for, pool together,
> pool(…)), active by default, and native workers, live in another thread; this analysis does not
> touch their files. A `feat/syntax-policy` branch existed, with no commit of its own at the time.
> (See "Decisions since" below: the syntax policy is now merged.)

## Syntax ships like a library, and never leaks

Any project can declare, in its `project.pad`, the syntaxes it offers. Each has a level, decided on 13/12:

- **optional** (default): nothing activates by itself;
- **recommended**: `frogpkg add` asks, and writes the line into `project.pad`;
- **required**: the library cannot be used without it, but it is active only in the files that import it.

The consuming project activates it for the whole project (`syntax = […]`) or for one file
(`import x with syntax;`). `syntax.deny` always wins.

**Why nothing leaks.** The syntax is reduced to ordinary Froglet while compiling the package that
writes it. What reaches others are the headers of `frog build --package` and bytecode: not a single
extension keyword is left in them. A library that uses `sqlish` internally therefore does not
impose it on its clients, and two libraries with rival syntaxes coexist without conflict.

**What the library must ship.** To *offer* a syntax, it ships its lowering (source or bytecode of
the lowering module). That is code running in the client's compiler: it keeps the `lowering-code`
permission the project grants, and `recommended` asks for it at the same moment as the syntax.

```
// library's project.pad (proposed form)
project sqlish {
    kind library
    syntax {
        provides query  level recommended  lowering "lower/query.flet"
        provides sql    level required     language "sql.fgram"
    }
}
```

```
// application's project.pad
project shop {
    syntax      = [std.pool, sqlish.query]   // whole project
    syntax.deny = [legacy.macros]            // no file reopens it
    features { sqlish = [lowering-code] }    // exists already
}
```

```
// one file: activate for this file only, or rename
import sqlish with syntax;
import fastpar with syntax { pool as ppool };
```

> **One machine.** `use feature;` (JSON manifests) and `use syntax x;` (`.fgram` workbench, planned)
> activate two distinct mechanisms. `import … with syntax` must be the single entry point for both,
> with the same scope resolver, the same hygiene and the same conflicts. `use` stays read as a synonym.

## Hygiene: names from an expansion never capture the user's

Today's problem: the lowering returns text, which the compiler re-reads as source. A name invented
by the lowering and a user's name become indistinguishable. In the best case it is a FLET1716
error. In the worst, the program compiles and does something else, silently.

```
use repeat;
var i = 10;
repeat 3 { print(i); }

// naive text lowering:
for (i in 0..3) { print(i); }
// prints 0 1 2 instead of 10 10 10
```

The reverse exists too: if the lowering writes `parallel.map(…)` and the user has a local variable
`parallel`, the expansion calls the wrong thing.

### Proposed model: two colors and holes

1. **The lowering returns a template with holes**, not copied text: `"for (i in 0..{count}) {body}"`.
   The compiler pastes the original tokens, with their positions, in place of `{count}` and
   `{body}`. The `.fgram` workbench already does this (`{label}`, `{each …}`): same discipline for both.
2. **Every token carries a mark.** Pasted tokens keep the user's mark. Template tokens get a fresh
   mark on each expansion. A name only binds to a declaration with the same mark: the `i` of
   `repeat` becomes `i#1` internally, the user's stays `i`.
3. **Free names of the template resolve in the package**, not in the user's file. The manifest
   declares what its expansions call (`expands-to: [std.parallel]`); the compiler imports it under a
   hidden alias. A local variable `parallel` can no longer capture anything.
4. **Exposing a name is a written choice.** A syntax that must create a visible declaration
   (`singleton class Foo`, a `FooBuilder`) lists it in `introduces`: that name takes the user's
   mark, and only its collisions remain FLET1716.
5. **Errors say whose they are.** An error in a hole points at the user's code. An error in the
   template is a package defect: the message names the package, its version and the template line,
   instead of blaming the user.

Tooling: `frog lower --hygiene` shows `i#1`, and LSP hover says where a name comes from. The model
is Racket's "sets of scopes", cut down to what Froglet needs: locals and free references right away,
declarations only on declaration, like Rust's compromise for `macro_rules!`. The current text API
stays accepted, marked `unhygienic` in the manifest and flagged by a warning.

## Keyword conflicts: never resolved silently, easy to resolve by hand

**Between two packages.** FLET1745 today refuses two *installed* packages that want the same
keyword, even if no file activates both: a line's meaning was not supposed to depend on distant
`use` lines. With libraries shipped already reduced, that rule becomes too strict: two distant
dependencies that each write `query` internally would block a project that uses neither.

Proposed: the conflict only concerns syntaxes the project activates itself (`project.pad`,
`with syntax` imports, accepted `recommended` ones). Since they are all declared in a file header or
in `project.pad`, a line's meaning is still read in one place, and the LSP shows it. To resolve it,
rename: `import fastpar with syntax { pool as ppool };`, or the same in `project.pad` for the whole
project. Without a rename it is an error naming both packages.

**With the language core.** FLET1744 stays absolute: a package adds words, it does not redefine
`for` or `match`. If a future Froglet edition takes a word already used by a package, the package
keeps it in files of older editions, and `frog fix --edition` renames.

**With user names.** A library keyword is contextual: it counts only when followed by a token that
cannot follow an identifier at that position (rule already written in the workbench design).
`pool for` passes the rule. `pool(limit: 4) for …` starts like a valid function call: the pattern
must look past the closing parenthesis (`for`, `together` or `{`). **Point to raise with the `pool`
thread:** a user function named `pool` followed by a block must keep its meaning.

**std has no privilege.** `pool` is a syntax of the `std.pool` package, active by default. It can
therefore be refused (`syntax.deny = [std.pool]`) or renamed like any other.

## Concrete examples: remove, add, translate, embed, restrict

### 1. Remove `for` and `while` from the project

```
// project.pad
project course {
    syntax.deny = [for, while]
}

// main.flet
for (n in grades) { … }
// FLET17xx: "for" is refused by project.pad:2
// (syntax.deny). Use grades.forEach(…) or
// a recursive function.
```

The refusal applies to code the project *writes*. Imported libraries keep their loops: they arrive
compiled. `pool for` stays allowed, because it is a different construct (from `std.pool`), unless
it is refused too.

To build: open the closed `forbiddenSyntax` list to a named catalogue of every core construct
(`for`, `while`, `class`, `async`, `throw`…), and expose it in `project.pad`, in the file header
(`disable async;`) and in blocks.

### 2. Add constructs

```
// lower/repeat.flet: runs in the sandbox
export fun lowerRepeat(text: String, file: String): String {
    // template with holes: hygienic by construction
    return "for (i in 0..{count}) {body}";
}

// usage
import loops with syntax;
repeat 3 { print("coa"); }
unless (ready) { wait(); }
```

`repeat`, `unless` and `pool for` are leading-keyword statements: the current machinery already
handles them, only hygiene is missing.

**A richer `match`** needs something else: `match` belongs to the core and cannot be redefined. It
needs a dedicated extension point, a `pattern` category, so a package can add patterns (ranges
`1..9 =>`, regular expressions `Regex("^[a-z]+$") =>`) that reduce to an ordinary guard. The core
opens the door; the package only walks through it.

### 3. Replace keywords: a French Froglet for teaching

```
// moyenne.fletfr
fonction moyenne(notes: List<Int>): Int {
    si (notes.length == 0) { retourne 0; }
    var total = 0;
    pour (n dans notes) { total = total + n; }
    retourne total / notes.length;
}

// frog lower moyenne.fletfr: ordinary English Froglet,
// understood by every backend and every reader
```

A dialect, `froglet.fr`, declares aliases (`si` → `if`, `pour` → `for`, `fonction` → `fun`…)
applied in the lexer, as `.fletx` markup already is. FLET1744 is untouched: only new words that lead
to core constructs are added.

The dialect chooses whether it refuses English words in its files (pure mode, for a class) or also
accepts them (mixed mode). In a `.fletfr` file, `si` becomes reserved: a variable named `si` must be
renamed. French error messages are a separate project, that of the diagnostics catalogue.

### 4. Mini-languages in a block

```
import sqlish with syntax;

List<Player> top = sql {
    select name, score from players
    where score > ${minimum}
    order by score desc
};

style card = moss {
    padding: 8px;
    &:hover { border-color: accent; }
};
```

The block is read by the guest language's lexer (`.fgram` modes already find the real closing brace
despite strings), then reduced to typed Froglet. `${…}` holes are ordinary Froglet expressions.

For `sql`, a hole always becomes a query parameter, never concatenated text: injection is impossible
by construction, and the return type comes from the schema. A `regex { }` is checked at compile time
instead of run time.

### 5. Restricted profiles

| Profile | Removes | Keeps | Checked |
|---|---|---|---|
| `shader` | Allocation (`new`, list and map literals, concatenation), recursion, classes, closures, exceptions | Structs, math, bounded loops | After lowering and typing: recursion shows in the call graph, allocation in typed code. Froglet.Gpu is the natural target. |
| `teaching` | Classes, inheritance, lambdas, `async` | Functions, records, loops | On the surface, plus the `explicit-types` rule that already exists |
| `game-mod` | `extern`, network, files, allocator change | The game's API | Capabilities, instruction budget |

A profile is a package grouping refusals, rules and syntaxes under one name: `profile = shader` in
`project.pad`, or `use profile shader;` at the head of a file. Style refusals are checked on the
written text; meaning refusals (recursion, allocation, capabilities) on the reduced, typed code.

## Disabling or replacing a part: named slots, four levels

A replaceable "part" is called a **slot** here: it has a name, a contract (a std interface), a
default implementation, a conformance suite, and the list of levels where it can change. Not
everything makes sense everywhere: one does not switch cycle collectors in the middle of a function.

```
// project.pad
allocator mimalloc                          // exists
replace std.collections.Map with fastmap.Map
disable async
deny extern

// file header
use allocator = arena;
disable async;

// import
import std.collections.{Map} from fastmap;

// block
with allocator(arena) {
    var grid = buildGrid(512);
    return grid.score();   // an Int leaves, the grid dies here
}
```

> **Spelling:** `use x;` already activates a syntax, and the `use` parser reads a dotted name.
> `use allocator arena;` would be read as the syntax "allocator". The form `use allocator = arena;`
> is told apart by the `=`; `disable` is a word only in the header.

| Slot | Levels | Changes meaning? |
|---|---|---|
| Syntax (std.pool, for, async…) | All four | Yes, on the surface |
| Allocator | Project (exists), file, `arena` block | No: cost only |
| Cycle collector | Project and host | No, except leaked cycles if turned off |
| `Map`, `List`, `Set` | Project (swap), import (rename) | No: the contract guarantees it |
| Rules (explicit-types…) | Project, file | No: extra checks |
| Capabilities (extern, net, fs) | Host, project | Refusal only |

### Resolution rule

1. The ceiling: what the host and the `deny` of `project.pad` allow.
2. The candidate: the most precise setting, block, then import, then file header, then
   `project.pad`, then the std default.
3. A candidate outside the ceiling is an error at the candidate's location, citing the ceiling's line.

`frog config explain main.flet:42` prints the value of every slot at that line and the line that set it.

### Replacing `Map`: two different operations

**The swap** (`replace … with …`, project only) keeps the type and changes the code behind it: the
whole program, precompiled libraries included, uses `fastmap`. It requires the same binary interface
as std's `Map` and proven conformance, since code compiled against std will call it.

**The rename** (`import std.collections.{Map} from fastmap;`) makes `Map` designate *another type*,
in this file only. A value crossing the boundary to code expecting std's `Map` must go through the
common interface or be converted: the compiler says so, it does not convert silently.

### The `arena` block and the spec

FROGLET_SPEC currently says no syntax expresses heap sharing (reference counts, frame arena, cycle
collector). A `with allocator(arena)` block adds an exception: it needs a dated line in the spec.
What makes it safe: a value leaving the block is copied (`deepClone` exists) or refused at compile
time, never left pointing into the arena. On the VM and the web the block is simply ignored: neither
meaning nor cost changes.

**Settings that cross a package.** Lexical slots (syntax, `arena` block, `async`) are frozen into
the library when it is compiled. Whole-program slots (global allocator, cycle collector) are decided
only by the application's `project.pad`; a library can only recommend them.

## Safeguards: contracts at the boundaries, a ceiling nothing pierces

### Contracts and conformance

Every replaceable slot has an interface in std and a conformance suite shipped with std.
`frog conform fastmap --slot std.collections.Map` plays randomly drawn operation sequences (fixed
seed) on the implementation and on std's, and compares everything observable: values, iteration
order, errors. The suite runs in the package's CI and at `frogpkg add`; the result is recorded by
hash in the lock file.

Principle held by these tests: **replacing changes the cost, never the meaning**. Only syntax and
refusals change what can be written.

### Boundaries

A renamed type (fastmap's `Map`) appears in a package's public API only through the common
interface. `frog api diff` flags it otherwise.

### The ceiling

- **disable** turns off by default; a more precise level can turn it back on.
- **deny** exists only in the host, `project.pad` and profiles. No file, import or block lifts it.
  This is what makes it possible to run mods or scripts from strangers.
- The host comes before the project: a host loading untrusted scripts refuses `extern` and
  `lowering-code` whatever their `project.pad` says. The precedent exists: a host that allows every
  feature never grants `lowering-code`.

### Two kinds of refusal

**Surface refusal** (`syntax.deny = [for]`): checked on the written text, before lowering, otherwise
refusing `for` would break every syntax that reduces to a loop. **Meaning refusal** (`deny extern`,
`deny net`, allocation in a shader): checked on the reduced code and on the bytecode. A syntax can
therefore never be used to bypass a refused capability.

The rest already exists: lowering in a capability-free sandbox, bounded budgets, reduced code
checked like any source.

## Beyond syntax: whole languages, chosen by extension

No `#lang` at the head of the file, as in Racket. A language is chosen in two ways, both visible to
tools before reading the file:

- **By extension**, in `project.pad`. The workbench already reads `match.extensions` in
  `language.json`; the project has the last word (choosing between two languages that want `.sql`,
  or refusing one).
- **By block** in a `.flet`: `moss { … }`, `sql { … }`. This is the embedded form of the workbench
  design (§5.2), not built yet.

Two kinds of languages. **Declared**: a `.fgram` grammar and templates, no code executed; they run
everywhere. **Provided**: a real compiler, like MOSS which computes the CSS cascade and atomic
classes, well beyond a template. Those require the `compiler` or `native` permission, which the host
can refuse.

```
// project.pad
languages {
    ".dlg"    = dialogue          // declared (.fgram)
    ".sql"    = sqlish.sql        // declared, from a package
    ".moss"   = moss              // provided: MOSS compiler
    ".fletfr" = froglet.fr        // dialect
}

// today, MOSS: an included file
include "app.moss" as s;
<div class={s.card}>…</div>

// tomorrow: the same style inline
style card = moss {
    padding: 12px;
    variant selected { border: 2px solid accent; }
};
```

## From dialect to new language: one path, a clear limit

Yes, with these pieces one can create languages from scratch or blends of Froglet. Everything that
reduces to Froglet inherits for free the types, the four live backends, FletVm's JIT, hot reload,
the LSP, the debugger, packages and the sandbox. The further from Froglet, the more work the
lowering has; the limit falls where the language needs a runtime of its own.

| Kind | Examples | Reduces to Froglet? |
|---|---|---|
| Added sugar | pool for, repeat | yes |
| Restricted Froglet | shader, course profiles | yes |
| Dialect | French keywords, aliases | yes |
| Embedded language | sql { }, moss { }, regex { } | yes |
| Complete reduced language | .dlg, a quest language, a Lisp | yes |
| Own runtime | continuations, laziness everywhere, eval | needs a runtime |

### What reduces well

Any language whose every construct becomes a bounded Froglet pattern: data (dialogues, quests,
levels), state machines, queries, styles, a Lua-like scripting language or a small Lisp. The
language's types are those of its translation; the workbench design explicitly excludes foreign
type systems.

### What needs a runtime

First-class continuations, lazy evaluation everywhere, run-time `eval` of code, Prolog-style
backtracking, preemptive green threads (already ruled out on 13/12), a pointer memory model. Three
ways out, in order of preference: encode (continuation-passing style, at a performance cost), ship
an interpreter written in Froglet (portable everywhere, slower), or a native runtime through
`extern` (fast, but `native` permission, outside the web and outside the sandbox).

## Cross-compatibility: the boundary is always Froglet

A library written in any workbench language is a Froglet library like any other, and the reverse.
It holds because lowering happens when the package is compiled: `frog build --package` produces the
same Froglet headers and the same `.fletbc`. The client does not install the author's language; it
does not even see it.

In the other direction, a language calls Froglet libraries through its holes (`${…}`) and through
the `import`s its lowering writes.

Rules that guarantee it:

- The public API exposes only Froglet types. Headers are Froglet, so `frog api diff` works with
  nothing more.
- Names: a language with different identifiers (`make-thing`, accents) declares its mapping to a
  Froglet name (`makeThing`), deterministic, visible in the header.
- Documentation and positions: the position map (`--map`) follows the package, so hover and errors
  point back to the source file.
- Same package format, same lock, same capabilities: a package's language has that package's
  capabilities, and no more (FLET1736, already in place).

## The language workbench: a first version with almost no new UI

The idea is not new: Racket, JetBrains MPS and Spoofax have done it for a long time. What can be new
is the combination: a language created in an afternoon that ships native through the C backend, on
the web, with the JIT, the LSP, packages and a security ceiling set by the project. The value is in
making it simple, not in inventing it.

The engine exists (`Froglet.Workbench`, `frog lower --map`, the LSP deriving colors and errors from
the grammar). What is missing is the place where one works.

### V1 in the VS Code extension

1. Command "Froglet: open the workbench": three editors side by side, the `.fgram` grammar, an
   example file, and the produced Froglet read-only, recomputed on every keystroke.
2. Grammar errors and example errors, in the right place, through the existing LSP.
3. The test corpus (§11 of the design: examples and `expect.json`) run from a button, green or red
   per example.
4. "Publish": `frog new language --workbench` in reverse, writing the package's `project.pad` and
   calling `frogpkg`.

### V2 and V3

**V2:** railroad diagrams of the grammar, hovering an example line highlights the matching rule and
Froglet, running the example in FletVm.

**V3, "modify Froglet":** start from Froglet itself, tick what to remove (the construct catalogue),
translate keywords in a table, add syntaxes from the registry, and get a publishable dialect or
profile. This is the UI of the Examples and Profiles sections.

> **Project rule:** the VS Code extension relies on FletVm, the IL or native output of self-compiled
> Froglet; the IL backend written in C# (`Froglet/Compilation/Il`) is frozen. The workbench does not
> touch it.

## Build order

| Step | Why at this rank | Done when |
|---|---|---|
| 1. One scope resolver (project, file, import, block) and the `deny` ceiling | Everything else plugs into it; today each setting has its own reader | `frog config explain` answers for syntax and allocator |
| 2. Library syntax levels and `import … with syntax` | Decided; the `feat/syntax-policy` branch was waiting for it | A `recommended` syntax installs, a `required` one stays in its file |
| 3. Hygiene v1: templates with holes, marks, free names resolved in the package | Before public packages exist, otherwise their text lowering becomes legacy | The `repeat` example prints 10 10 10 |
| 4. Construct catalogue, open `syntax.deny`, profiles | Small, and makes the "remove" and "restrict" examples real | `syntax.deny = [for]` refuses with the line cited |
| 5. Workbench embedded syntax, keyword aliases | `sql { }` blocks and the French dialect depend on it | `moyenne.fletfr` runs on the four live backends |
| 6. Slots: `arena` block, `Map` swap with conformance | Touches the memory spec: a dated line in SPEC first | `frog conform` rejects a Map that loses order |
| 7. Workbench V1 in VS Code | The engine is ready, the value shows immediately | A language created, tested and published without leaving the editor |

## Decisions since

Merged to `main` after this analysis was written; build on them rather than re-designing them.

- **Target axis** (merged, `feat/target-axis`): `@target` on declarations, `when target` blocks,
  a `target jvm` file header, and `abstract fun` with one implementation per target. A host module
  may name the target where it exists (e.g. `interop.jvm` exists only for `jvm`). `frog build/run
  --target jvm` produces a runnable jar.
- **Foreign-import layer** (merged, `feat/python-interop`): an `interop <lang>` file header, and
  foreign imports such as `import python "module"`, with the `froglet.python` bridge over CPython's
  stable ABI. FLET4130 stays off the code list until the foreign-import check emits it.
- **Library syntax policy** (merged, `feat/pool-syntax`): the optional / recommended / required
  levels described above, and `syntax.deny` in `project.pad`. Step 2 of the build order is
  therefore largely done (check the code for which `import … with syntax` forms exist); see the
  workers docs for examples and commands.
