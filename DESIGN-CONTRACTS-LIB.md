# Contracts as a library: `std.contracts`

Contracts (`requires`, `ensures`, `result`, `before(e)`; `DESIGN-CONTRACTS.md`, step P3.9) become an optional library
syntax that a project turns on, like std.parallel's `pool` (FROGLET_SPEC.md §15.1). The library adds what a project
needs to say its own contracts (named contracts, predicate helpers, class invariants, a standard set) and the tools
that tell how far each contract is trusted (`frog contracts status`, `audit`, `suggest`, saved counterexamples, an MCP
tool, proofs where they are cheap).

The author's decision, 2026-12-19: contracts are optional, a module beside the language that a project turns on; a
project says itself what its contracts are; the tools aim at programs written and checked by AI agents; examples in the
code, generously commented. This is his yes under R1 for what this document describes; what goes beyond it is listed in
§13 as a question.

Everything is in the compiler written in Froglet (`Tools/FletSelfHost`) and the Froglet-written `frog`
(`Tools/FrogCliSelfHost`). No C# file, C# test or registry entry changes; every diagnostic code is one that exists.

## 1. What changes from P3.9

| | P3.9 (`feat/p3-contracts`) | Now |
|---|---|---|
| `requires`, `ensures`, `result`, `before(e)` | always on | on where the syntax `contracts` is on; same spelling, same meaning, same messages |
| Turning them on | nothing to do | `syntax = [contracts]` in `project.pad`, or `import std.contracts.* with syntax` in a file |
| Turning them off | `--no-contracts` (no check runs) | also `syntax.deny = [contracts]` (refused), `import std.contracts.* without syntax` (one file), `contracts { checks = requires / off }` (fewer checks run) |
| A clause where the syntax is off | n/a | FLET1709 naming the two lines that turn it on; under a deny FLET1759 naming the deny line |
| Named contracts | none | `contract Percent(p: Int) { p >= 0; p <= 100 }`, applied as `requires Percent(level)` |
| Helpers in clauses | any call | checked to change nothing: no assignment outside the helper, no input or output (FLET1370) |
| Class invariants | later (§9 of P3.9) | `invariant this.balance >= 0` in a class body |
| A standard set | none | `NonEmpty`, `NotBlank`, `InRange`, `Positive`, `NonNegative`, `Sorted`, `Distinct`, `SameLength`, `SameElements`, `OneOf` |
| Tools | `frog test --contracts`, `frog run --compare` | also `frog contracts status / audit / suggest`, `--save`, `--format agent`, MCP tool `frog_contracts` |
| Proofs | none | proved where cheap: every input of a small domain, or interval reasoning; `prove ensures` makes it a build failure not to prove |

P3.9's spelling stays: the library mechanism does not force any change (§4 says why the clauses keep their parser).

## 2. The library

| | |
|---|---|
| Package and library | `std.contracts` (module `std.contracts`, the standard set and helpers, plain Froglet) |
| Feature | `std.contracts.clauses` |
| Syntax name | `contracts` |
| Keywords | `requires`, `ensures`, `contract`, `invariant` (contextual: see §5) |
| Level | `optional`: off until the project or a file turns it on |
| Where | `Tools/FletSelfHost/Bundled/std.contracts/` (`froglet-package.json`, `contracts.flet`, `README.md`) |

A name of `syntax` or `syntax.deny` means this library when it is `contracts`, `std.contracts`,
`std.contracts.clauses` or one of its keywords.

The package does not sit in the repository's `Bundled/` folder: every folder there is embedded in the frozen C#
compiler, whose catalog test pins the list of shipped packages, and the C# compiler does not know contracts. It ships
with the Froglet-written toolchain: its module is a generated source of the host surface the native `frog` embeds
(`Tools/FrogCliSelfHost/surface/cli-host-surface.txt`, a `generatedSourceFile` row read by `generate.flet`), so
`import std.contracts.*` resolves on every backend, like `std.parallel`.

The module is plain Froglet: under `syntax.deny = [contracts]` it still compiles, so a project that refuses the syntax
can call `Sorted(xs)` in an `assert`.

## 3. Turning it on and off

```
project shop {
    syntax = [contracts]            // on in every file of the project
}
```

```flet
import std.contracts.* with syntax  // on in this file only (and its helpers imported)
import std.contracts.* without syntax // off in this file, whatever project.pad says; the helpers stay available
```

`syntax.deny = [contracts]` always wins: a clause, a `contract` or an `invariant` written anywhere is FLET1759 naming the
deny line, and `import std.contracts.* with syntax` is FLET1760. Writing a form where the syntax is off is FLET1709:

```
FLET1709: Syntax 'requires' is provided by the library 'std.contracts' and is not enabled here (it is optional).
Enable it with 'syntax = [contracts]' in project.pad (the whole project), or 'import std.contracts.* with syntax'
(this file).
```

C#'s third way, `use std.contracts.clauses;`, is not offered: the Froglet-written compiler has no feature registry for
a `use` to name (SourceModuleGraph.flet, FLETSH01). `without syntax` is new to the Froglet-written parser (C# reads it);
it declines `std.contracts` here; std.parallel's `pool` keeps its behaviour (on as `recommended`), as before.

The refused form's text is blanked (its line breaks kept), so nothing else is reported about it and the lines after it
keep their numbers.

## 4. How it is compiled

A pre-pass on each module's text, `Extensions/ContractsSyntax.flet`, runs where std.parallel's lowering runs (the entry
in `CompileDriver.flet`, every other module in the pipeline's `parseAndLower`), before the module is parsed:

1. It decides whether the syntax is on in the module (§3), from the project's lists and the module's own imports.
2. Off: every form is refused (FLET1709 or FLET1759) and blanked.
3. On: `contract` declarations are lowered to predicate functions (§6) and class invariants to clauses (§8);
   `requires` and `ensures` are left to the parser.

The clauses keep P3.9's parser and checks. Lowering them in text, as `pool` is, would mean rewriting every `return`
(and every `?` that returns an `Err`) into a check, before `defer` and `finally`, and building the failure message with
each argument shown by its declared type: what the bytecode compiler's return-site machinery does already, with the
function's types and scopes in hand. A text rewrite would copy that logic and lose the clause as written. So the core
parser still reads a clause, but only text the pre-pass let through ever reaches it: the gate is the pre-pass, which is
the same thing as gating the parser on the active syntax set, without a parser flag that every caller of
`SyntaxTree.parse` would have to set. No backend changes: the checks are existing bytecode, as in P3.9.

The parser gains one clause word, `invariant`, which only the pre-pass writes (§8); a user's `invariant` between a
signature and a body is refused by the pre-pass (FLET1371: write `ensures` there).

## 5. The forms

All words are contextual: a program that names a variable `contract`, `invariant`, `requires` or `result` keeps
compiling. `contract` starts a declaration only as `[export] contract Name(` at the start of a statement at module
level; `invariant` only at the start of a member of a class body.

### 5.1 `requires`, `ensures`, `result`, `before(e)` (P3.9, unchanged)

```flet
fun divide(a: Int, b: Int): Int
    requires b != 0                       // checked at the entry: FLET2016 when false
    ensures result * b + a % b == a       // checked at each return: FLET2017 when false
{
    return a / b;
}

fun push(xs: List<Int>, x: Int)
    ensures xs.length == before(xs.length) + 1   // before(e): e as it was at the entry
{
    xs.add(x);
}
```

### 5.2 Named contracts

```flet
/// A percentage: a whole number from 0 to 100.
export contract Percent(p: Int) {
    p >= 0
    p <= 100
}

fun setVolume(level: Int): Int
    requires Percent(level)
    ensures Percent(result)
{
    return level;
}
```

A contract is a named, reusable condition written in plain Froglet: parameters, then one Bool condition per line (or
separated by `;`). It holds when every condition holds. It is applied where any Bool goes: in a `requires`, an
`ensures` (`Percent(result)`), an `invariant`, an `assert`, a test. It is exported and imported like a function
(`import audio.contracts.{Percent}`), and generic like one (`contract Both<T>(xs: List<T>, ys: List<T>) { ... }`).

Considered and left: a contract that groups `requires` and `ensures` and is applied with `uses Percent(v)`. A
predicate is simpler (two clause words, not three), composes (`requires Percent(a) && Percent(b)`), says at the use
site whether it constrains the arguments or the result, and needs no expansion: what runs is what is read. A grouped
form can come later if the author wants it (§13).

The pre-pass lowers it to `fun Percent(p: Int): Bool { return (p >= 0) && (p <= 100); }`, line for line. Inside a
contract, `result` and `before` mean nothing (FLET1373 and FLET1374: pass the value as an argument).

When it fails, the message names the contract and its arguments as the clause was written:
`FLET2016: setVolume(level = 150) breaks its requires: Percent(level)`. `--format agent` (§9.4) adds the contract's
definition, found in the sources.

### 5.3 Predicate helpers, checked to change nothing

Any function can be called in a clause (`ensures isSorted(result)`). The compiler checks the clause and every function
of the program it calls, through their bodies: none may assign a variable or a field it did not declare itself, change
a collection it did not create (`add`, `insert`, `removeAt`, `remove`, `clear`, `set`, `sort`, `reverse`, `addAll`,
`put`, `delete` on a parameter or an outside value), or call input or output (`print`, `eprint`, `readLine`,
`readAll`, `sleep`, and anything of `std.fs`, `std.http`, `std.process`, `std.env`, `std.cli`, `std.dom`, `std.store`,
`std.system`). A clause that would is FLET1370:

```
FLET1370: A contract must change nothing, but 'isSorted' calls 'print' (main.flet:12). Keep a condition free of
effects: no assignment outside it, no input or output.
```

A local the helper declares may change (a loop counter, a list it builds). A function of another library is trusted.

### 5.4 Class invariants

```flet
class Account {
    var balance: Int = 0
    invariant this.balance >= 0           // true after init, after every method

    init(opening: Int) { this.balance = opening; }
    fun withdraw(amount: Int) { this.balance -= amount; }
}
```

An invariant is checked at the end of each `init` and at every return of every non-static method (Froglet's methods are
all public), after the method's own `ensures`. Async methods are not checked in this version (P3.9 refuses clauses on
them). A broken invariant is FLET2017: `Account.withdraw(amount = 50) breaks the invariant of Account:
this.balance >= 0`. Fields are read through `this`, as in any method.

### 5.5 The standard set (`import std.contracts.*`)

| Contract | Holds when |
|---|---|
| `NonEmpty(xs)` | the list has at least one element |
| `NotBlank(s)` | the String has a character other than a space |
| `InRange(x, low, high)` | `low <= x <= high` (an Int); `frog test --contracts` draws `x` in that range |
| `Positive(x)`, `NonNegative(x)` | `x > 0`, `x >= 0` (an Int) |
| `Sorted(xs)` | each Int element is at most the next |
| `Distinct(xs)` | no element twice |
| `SameLength(xs, ys)` | the two lists have as many elements |
| `SameElements(xs, ys)` | the same elements, each as many times, in any order (a sort keeps every element) |
| `OneOf(x, xs)` | `x` is an element of `xs` (a result taken from the arguments) |

Each has a doc line with an example in the module. They are plain functions, usable without the syntax.

## 6. Project options

```
project shop {
    syntax = [contracts]
    contracts {
        checks = all     // all (default) | requires (only the entry checks run) | off (none run)
        inputs = 200     // frog test --contracts: inputs per function (default 100; --runs wins)
        prove  = [clampPercent]   // §10: these functions' `ensures` must be proved, or the build fails
    }
}
```

Read by `ProjectSystem/FletSyntaxSettings.flet`, like `features { }`. A bad value is FLET1756 (a malformed entry of the
manifest's syntax settings). `--no-contracts` on the command line still wins (no check runs). Whatever `checks` says,
every clause is compiled for its diagnostics. `checks = requires` is the release setting that keeps the cheap entry
checks: an invariant counts as an `ensures`.

## 7. Codes, all existing

| Code | Used for |
|---|---|
| FLET1709 | a form of the library written where its syntax is off (§15.1's code for an off library syntax) |
| FLET1759 | a form written under `syntax.deny = [contracts]` |
| FLET1760 | `with syntax` on std.contracts under the deny |
| FLET1761 | `with syntax` on a module that brings no syntax (unchanged) |
| FLET1756 | a malformed `contracts { }` value in project.pad |
| FLET1757, FLET1758, FLET1762 | as for any library syntax (contracts is now a known name) |
| FLET1370 | a clause that is not a Bool (P3.9), and now a clause or helper that changes something (§5.3); an unproved `prove ensures` (§10) |
| FLET1371 | a form where none may go (P3.9), and now `invariant` outside a class body or in a header, `contract` inside a function |
| FLET1373, FLET1374 | `result` (`before`) misused (P3.9), and now inside a `contract` |
| FLET2016, FLET2017 | a broken `requires`; a broken `ensures` or invariant |

No new code: the impure helper and the unproved clause reuse FLET1370 ("a clause must be a Bool expression that the
compiler accepts"), the nearest meaning.

## 8. Lowerings, precisely

- `[export] contract N[<T>](params) { c1 NEWLINE c2 ... }` → `[export] fun N[<T>](params): Bool { return (c1) &&
  (c2) ...; }` with every line break kept. A line ending with a binary operator, or the next one starting with one,
  continues the condition. An empty body is `return true;`.
- `invariant C` as a member of `class K { ... }`: the member is blanked; ` invariant C` is written before the body of
  every non-static, non-async method with a body (after its clauses; the parser reads it as an `ensures` whose message
  says "breaks the invariant of K"); at the end of each `init` body, before its closing brace, on the same line:
  `if (!(C)) { throw Error("FLET2017", "K(a = " + str(a) + ...) breaks the invariant of K: C"); }`, left out when the
  run-time `ensures` checks are off (`checks = requires / off`, `--no-contracts`).

## 9. Tools

### 9.1 `frog contracts status [path] [--format agent]`

For each function of a file (or of every `.flet` under a folder) that carries a clause, each clause and how far it is
trusted, the strongest first:

```
main.flet
  clampPercent(p: Int): Int
    requires p > -1000                          tested (100 inputs, seed 1)
    ensures result >= 0 && result <= 100         proved (interval)    checked at run time
  setVolume(level: Int): Int
    requires Percent(level)                      tested (100 inputs, seed 1)   checked at run time
contract Percent(p: Int)                          2 conditions
```

- **proved**: §10 showed it for every input (`proved (every input, 202)` or `proved (interval)`);
- **tested (N inputs, seed S)**: the last `frog test --contracts` of this file ran it on N inputs with no failure and
  the function has not changed since (its text's hash is kept with the result in frog's cache, never in the project);
- **checked at run time**: the project's `checks` runs it (`requires only` / `not checked at run time` otherwise);
- **failed (input)**: the last test found a counterexample.

`--format agent` prints one line per clause: `contract-status file=main.flet function=clampPercent clause=ensures
text="result >= 0 && result <= 100" proved=interval tested=100 seed=1 runtime=yes`.

### 9.2 `frog contracts audit <file> [--format agent]`: weak contracts

A contract written together with the code can be true and still prove nothing (`ensures result >= 0` on a sort). The
audit mutates each contracted function's body, one change at a time: a comparison flipped (`<` and `<=`, `==` and
`!=`), a constant off by one, `+` and `-` swapped, `&&` and `||` swapped, a `return` of a constant of the return type,
an expression statement dropped. Every mutant runs on the inputs `frog test --contracts` draws (one driver, one native
build). A mutant that changes the result (or a list argument) on some input while every contract still holds survives:
the contract does not notice that change, so it is too weak:

```
WEAK sortDescending: a mutant passes every contract but returns another result
     mutant: line 14, 'a > b' became 'a >= b'
     input:  sortDescending(xs = [1, 1, 0])   original: [1, 1, 0]   mutant: [1, 1, 0] ...
     strengthen: ensures (only says result.length == xs.length); add what the result must be, e.g. Sorted(...)
Audit: 3 functions, 41 mutants, 38 caught by a contract, 2 equal to the original on every input, 1 survived
```

A mutant equal to the original on every input proves nothing either way and is counted apart. Exit status 1 when a
mutant survives. Mutants that do not compile are dropped, counted.

### 9.3 `frog test --contracts --save`

Each shrunk counterexample is written as a normal test, `<file>_<function>_contract_test.flet` beside the file, that
imports the function and calls it with the input: it fails until the function or the contract is fixed, then guards
against the bug coming back (`frog test` runs it). Only with `--save`: without it `test` writes nothing in the project
(R2). An existing file of that name is not overwritten (the line says so).

### 9.4 `--format agent` for failures

`frog test --contracts --format agent` gives each failure as lines an agent reads without parsing prose:

```
contract-failure function=average kind=ensures code=FLET2017
clause: result * xs.length == sum(xs)
arguments: xs = [1, 2]
result: 1
smallest: average(xs = [1, 2]) (shrunk from average(xs = [7, -3, 12, 5]) in 6 steps)
contract: (none named)
fix: the body breaks the ensures on this input; fix the body, or the ensures if it says more than intended.
```

The `fix:` line depends on the kind: a broken `requires` inside the call (a callee's) names the callee; a broken
`ensures` names the body; an error that is no contract (a division by zero) says to add the `requires` that excludes
the input.

### 9.5 `frog contracts suggest <file>`

Candidate `ensures`, from observed calls: the file's own top-level statements (its examples) run with each contracted
or uncontracted function wrapped to record its arguments and result, plus the inputs `frog test --contracts` draws. A
candidate is kept when it held on every observed call (at least 10): `result >= 0`, `result > 0`, `result` between two
Int arguments, `result == x` for an argument, `result.length == xs.length` (or `<=`, `>=`), `Sorted(result)`,
`SameElements(result, xs)`, `OneOf(result, xs)`, `result.length == s.length` for Strings. Printed as text, with the
number of calls behind each; the file is never written (R2):

```
sortedCopy(xs: List<Int>): List<Int>    (112 calls)
    ensures result.length == xs.length
    ensures Sorted(result)
    ensures SameElements(result, xs)
```

### 9.6 MCP tool `frog_contracts`

In `frog mcp`, beside `frog_check`: `{"path": "...", "action": "status" | "test" | "audit" | "suggest"}`, returning
the `--format agent` lines of that command and `ok`.

## 10. Proved where cheap (gradual, never all-or-nothing)

A clause is proved, and marked so by `frog contracts status`, in two cheap cases; every other clause stays tested and
checked at run time, and the build never waits for a proof unless asked.

1. **Every input**: when every parameter has a small finite domain (`Bool`; an enum without payload; an `Int` bounded
   by the `requires`: `InRange(x, a, b)` or `x >= a && x <= b` with literal bounds) and the domain has at most 4096
   inputs, `frog test --contracts` tries all of them instead of drawing. No failure on all of them is a proof (the
   function is deterministic: it reads only its parameters).
2. **Intervals**: the `requires` give each `Int` parameter an interval; each `return` expression is evaluated over
   intervals (literals, parameters, `+`, `-`, `*`, unary `-`, `min`, `max`, `clamp`, `abs`, `%` by a positive literal,
   `if` as a value); an `ensures` made of comparisons of `result` with literals, joined by `&&`, is proved when the
   union of the returns' intervals satisfies it. A bound past 2^53 gives up (no overflow is assumed away).

`prove ensures <Bool>` asks for a proof: the compiler runs the interval reasoning (2) on that clause, and a clause it
cannot prove is FLET1370 (`... cannot be proved by intervals: ...`), so the build fails. `contracts { prove = [f] }`
asks it for every `ensures` of `f`. A proved clause is still checked at run time unless `checks` says otherwise.

### 10.1 Spelling (the author's decision of 2026-12-19)

- The clause words stay the full English words `requires` and `ensures`, with `result` and `before(e)`: full words are
  what models and people read and write correctly the first time; an abbreviation is one more thing to learn.
- No symbolic notation: no arrows, no mathematical symbols. A clause is a plain Froglet expression.
- Implication is the word `implies`, read only inside a contract (a `requires`, `ensures` or `invariant` clause, or the
  body of a `contract`), part of the library's syntax. `a implies b` is `!(a) || (b)`: `a` is evaluated first and `b`
  only when `a` is true; it binds looser than every other operator and to the right. The parser reads it in a clause
  (Parser.parseImplies); the pre-pass lowers it in a contract's body and in an invariant's check after `init`
  (ContractsSyntax.lowerImplies). Elsewhere it is FLET1371: "'implies' is read only in a contract ... Here write
  '!(a) || (b)' for 'a implies b'." Example: `ensures discount > 0 implies result < total`.

### 10.2 The prover (required; the author's decision of 2026-12-19)

The prover is written in Froglet, with no dependency (`Tools/FletSelfHost/Compilation/ContractProver.flet`). It
answers each *obligation* (an `ensures`, an invariant, an `implies`, an `assert`, a possible failure inside a
`@neverFails` function) with one of three answers:

| Answer | Meaning | What follows |
|---|---|---|
| proved | holds for every input the `requires` admit | `status` says `proved`; the check may stay at run time |
| unknown | the prover cannot decide | tested by `frog test --contracts` and checked at run time, as today |
| counterexample | an input that satisfies the `requires` and breaks it | a build error naming the input, when a proof was asked; else a warning |

Facts, gathered along each path of the body: the `requires`; the conditions of the enclosing `if`, `else` (negated),
`while` and `match` arms; earlier `assert`s (proved or not: after a checked assert the condition holds); `x != null`
tests; the length of a List or String (`>= 0`; exact for a literal). Reasoning: linear Int arithmetic over intervals
and differences of two variables (`x - y <= c`), enough for `0 <= i && i < xs.length`; constants folded; `min`, `max`,
`abs`, `clamp`, `%` by a positive literal. Small finite domains (Bool, enums without payload, Int within `InRange` or
literal bounds, at most 4096 inputs) are checked exhaustively by running the function (§10, case 1). A bound past
2^53 gives up (no overflow is assumed away). An obligation outside this fragment is `unknown`, never `proved`.

### 10.3 `@neverFails` (the author's decision of 2026-12-19)

Written as an annotation, the mechanism `@allow(...)` already uses before a declaration (FROGLET_SPEC.md §14):

    @neverFails
    fun average(xs: List<Int>): Int
        requires xs.length > 0
    {
        return xs.sum() / xs.length;
    }

It is part of the library's syntax (refused as FLET1709 when the syntax is off). It means the function can never end
in a run-time error. Each operation that can fail is an obligation for the prover: a division or `%` by a value that
may be 0; a List or String index; a Map lookup that can miss; unwrapping a null; a cast; `throw` and `panic`; an
`assert`; a call to a function that is not itself `@neverFails` (standard functions included, from a list of those
that cannot fail: `length`, `abs`, `min`/`max` of two values, `str`...). An obligation that is not `proved` is
FLET1370 naming the fact to add: "average is marked @neverFails, but xs.length can be 0 here: the division can fail.
Add 'requires xs.length > 0'." Project default in project.pad: `contracts { neverFails = all | public | off }`
(`off` by default). `frog test --contracts` also reports any run-time error in a `@neverFails` function, with its
shrunk input.

### 10.4 `assert` with the library

`assert(condition, message)` is unchanged without the library (FLET2011, always checked when the program runs). With
the library active, the prover tries each assert: a proved one is `proved` in `frog contracts status`, and its
condition is a fact for the code after it (as is an unproved one, since it was checked); a counterexample is a
warning naming the input; `frog test --contracts` reports a failing assert with the shrunk input. No new keyword.

### 10.5 An external solver (interface only)

The prover may hand an obligation it answers `unknown` to an SMT solver already on the machine, when the project asks
for it: `contracts { solver = "z3" }` (the command, found on PATH; nothing is downloaded or installed). The obligation
is written as SMT-LIB 2 text on the solver's standard input: the parameters as `(declare-const x Int)`, the facts as
`(assert ...)`, the negated goal as `(assert (not ...))`, then `(check-sat)` and `(get-model)`. The answer is read
back: `unsat` → proved; `sat` with a model → counterexample (the model's values are the input); anything else, a
time-out (`contracts { solverSeconds = 5 }`) or a missing command → unknown, with one warning. The interface is tested
with a fake solver script answering fixed text. A dated line in SPEC.md records the optional external tool.

### 10.6 Future work (not now)

`@terminates` (a proof that a function returns) and loop invariants (`while (...) invariant <Bool> { ... }`) are left
for later, by the author's decision of 2026-12-19.

## 10.7 Route (a): contracts out of the core language (the author's decision of 2026-12-19)

The author decided that contracts are not part of the language at all: « il n'y a pas dans le langage, c'est un
module ». What this branch delivers first is an interim: P3.9's `requires`/`ensures` stay in the core parser and
compiler, behind the gate of §4 (`Extensions/ContractsSyntax.flet`). The next step replaces that with a general
mechanism any package can use, and moves every contract-specific piece into `std.contracts`.

**1. The mechanism** (Froglet-written compiler only; the C# compiler is frozen and will not honour it).

- Two new manifest categories beside `statement`/`expression` and annotations:
  - `function-clause`: a keyword between a function's (or method's) header and its body, followed by an expression,
    ending at the next clause keyword, a line break at depth 0, or the body.
  - `module-declaration`: a keyword-led declaration at module scope, `kw Name[<T>](params) { ... }`.
- Generic syntax nodes, with their SyntaxKinds, `getChildren` regenerated by `tests/syntax_children.py`, and a sheet in
  `SkillSheets.flet` for Skills.sh: `FunctionClauseSyntax` (keyword token, expression, owning package) on
  `FunctionDeclarationSyntax` and methods, and `ModuleDeclarationSyntax` (keyword, name, type parameters, parameters,
  body tokens).
- The parser takes the clause keywords from the active syntax set (`FletSyntaxPolicy`), never from a fixed list.
  Off, denied or declined, a form gets the usual FLET1709 or FLET1759 at its keyword, naming the line to add.
- The package's lowering is Froglet, compiled in as `ParallelLowering.flet` is, and a test checks that the copy
  matches. Its entry point receives a whole function (its header, clauses and body as text with their spans) or a
  module declaration, plus the project's options. It returns plain Froglet with the same number of lines.
- `pool` could later become a `statement` form of the same mechanism. It stays as it is until every pool test passes
  on the new route.

*As built (2026-12-19).* The mechanism is a text pass, not syntax nodes: `Extensions/LibrarySlotsPass.flet` finds the
forms on the token stream before parsing, as std.parallel's lowering does, so no SyntaxKind, no sheet and no parser
change were needed. It has a third category, `class-member` (`invariant`), whose lowering may give clauses that the
pass adds to every method and `init` of the class. The shared types are `Extensions/LibrarySlots.flet`; the
lowerings are registered by feature name in `Extensions/LibrarySlotsRegistry.flet`; std.contracts' keywords come from
`Tools/FletSelfHost/Bundled/std.contracts/froglet-package.json` (`requires`, `ensures`, `uses`, `contract`,
`invariant`). Until `ContractsLowering.lowerFunction`/`lowerForm` replace it, the temporary
`Extensions/ContractsSlotAdapter.flet` leaves `requires`/`ensures` to P3.9's parser and lowers `contract` and
`invariant` as `ContractsSyntax.flet` did. A test package, `demo.trace` (`tests/library_slots.sh`), proves the pass
general. FROGLET_SPEC.md §15.1, "Library syntax slots", states the lowering contract.

**2. std.contracts on the mechanism.** For `fun f(a: Int): T requires R ensures E { body }`, the lowering writes:

    fun f(a: Int): T {
        if (!(R)) { throw Error("FLET2016", "f(a = " + str(a) + ") breaks its requires: R"); }
        var _contracts_before0 = e;                // one per before(e) of an ensures
        ...body, each `return x;` turned into
        { var _contracts_result = x; if (!(E')) { throw Error("FLET2017", "... breaks its ensures: E (result = " +
          str(_contracts_result) + ")"); } return _contracts_result; }
    }

Here `E'` is `E` with `result` and each `before(e)` renamed, and `implies` turned into `!(a) || (b)` (§10.1). A
function returning nothing is checked at its end and before each `return;`. An expression body `=> x` is handled
like a `return x;`. Nested `fun`s and lambdas keep their own returns. `throw Error(code, message)` already prints
`FLET2017: message` on every backend: the init check of an invariant in this branch does exactly that, and
contracts_lib.sh checks it natively. So no new run-time function is needed.

Invariants are checked after `init` and after each non-static method. `contract Name(params) { ... }` becomes a
module declaration. `uses Name(args)` applies both the named contract's requires and its ensures (decided): a
contract body then holds `requires ...` and `ensures ...` lines, lowered to two predicates. `--no-contracts` and
`contracts { checks }` are options passed to the lowering. FLET1370 to FLET1375 become the lowering's own
diagnostics.

**3. What leaves the core**:
- Parser: the section "Contracts", `parseImplies`, the `without syntax` suffix stays.
- `ContractClauseSyntax`.
- BytecodeCompiler's section "Contracts": `contractChecks`, `ensuresChecks`, `emitContractEntry`,
  `emitEnsuresChecks` and `emitContractCheck`, plus FunctionBuilder's contract fields.
- `CompileDriver.setContractChecks`, which becomes a lowering option.
- Check: `frog check --no-fix` over every tracked .flet file gives the same results as main, except files that use
  contracts, which must declare the syntax.

`feat/contracts-lib` replaces `feat/p3-contracts`, which is not to be merged on its own.

## 11. Getting reliable contracts

What each level guarantees, and how far:

| Level | Guarantees | Does not guarantee |
|---|---|---|
| checked at run time | a run that breaks a clause stops at once, at the function that broke it, with the arguments, the clause and the result | anything about inputs no run met |
| tested (N inputs, seed S) | N inputs that satisfy the `requires`, edge values first (0, 1, -1, the bounds the `requires` name, empty String and List), shrunk when one fails | inputs not drawn |
| audited | each kind of small change to the body breaks a contract, or changes nothing | changes larger than one mutation |
| proved (every input) | the clause holds for every input of the domain | other domains (the function is called only within its `requires`) |
| proved (intervals) | the clause holds for every input the `requires` admit | anything beyond Int intervals |

The levels add up, from the cheapest: a clause is always checked when the program runs; `frog test --contracts` tries
it; `frog contracts audit` checks that the contracts say enough; `prove ensures` and `prove = [...]` require a proof
where one is cheap. Nothing is all-or-nothing: a clause that cannot be proved is still tested and checked, and a
failure always comes with the smallest input found, ready to become a regression test (`--save`).

Why this order matters for code written by an agent: the agent can write a contract that is true and says nothing. The
audit answers that one directly (a surviving mutant with its input), `suggest` proposes stronger clauses from what the
code was seen to do, and `status --format agent` tells the agent which clauses no test has reached.

## 12. Tests and examples

`Tools/FletSelfHost/tests/contracts_lib.sh` (native, FletVm, web) checks every form and command;
`Tools/FletSelfHost/tests/contracts.sh` keeps P3.9's checks, its probe projects now turning the syntax on.
`Examples/Froglet/contracts-lib/`: a project with `syntax = [contracts]`, one file per form, a buggy file that
`frog test --contracts` catches, a weak contract `frog contracts audit` flags, and `refused/`, a project without the
syntax showing FLET1709. The guide is `Docs/froglet/contracts.md`.

## 13. Not built, and questions for the author

- A contract that groups `requires` and `ensures`, applied with `uses Name(args)` (§5.2 says why predicates first).
- Invariants checked after async methods; contracts inherited by overrides; contracts on interface methods.
- `use std.contracts.clauses;` (C#'s long form; no feature registry here).
- Proofs beyond the prover's fragment (§10.2): no solver is added as a dependency; one already on the machine may be
  used through the interface of §10.5.
- Whether `pool` should also honour `import std.parallel without syntax` (the C# compiler does; left as it was).
