# Contracts: `requires` and `ensures` (step P3.9)

Step P3.9 of the AI-first plan (`Tools/FrogletEvals/DESIGN-AI-FIRST.md` on `feat/evals`, §5): checks beyond tests,
aimed at measure S4 (first answers that run and give a wrong result), which no repair can reach. Three parts:
`requires` and `ensures` on functions, checked when the program runs; tests generated from them; the same program run
on two engines and compared. The author's yes: 2026-12-19 (R1: a new feature no log can ask for needs his yes alone).

Froglet checks contracts when the program runs and tries them with generated inputs. It proves nothing: no solver, no
ghost state, no proof obligations. A contract is a Bool expression that the program evaluates.

All of it lives in the compiler written in Froglet (`Tools/FletSelfHost`) and the Froglet-written `frog`
(`Tools/FrogCliSelfHost`). The frozen C# compiler does not know contracts and refuses them (FLET1103).

## 1. Syntax

Clauses come after the parameter list and the return type, before the body. Each starts with `requires` or `ensures`
and holds one Bool expression. A clause may share the signature's line or take its own; any number, in any order.

```flet
fun divide(a: Int, b: Int): Int
    requires b != 0
    ensures result * b + a % b == a
{
    return a / b;
}

fun push(xs: List<Int>, x: Int)
    ensures xs.length == before(xs.length) + 1
{
    xs.add(x);
}

fun clampPercent(p: Int): Int requires p > -1000 ensures result >= 0 && result <= 100 {
    return clamp(p, 0, 100);
}
```

Names (R1: Froglet's naming, plain English words, not another language's spelling):

| Name | Where | Means | Considered and left |
|---|---|---|---|
| `requires` | after the signature | what the caller must give | given by the plan's text |
| `ensures` | after the signature | what the function promises at each return | given by the plan's text |
| `result` | inside `ensures` only | the value being returned | Rust-verifier and Spec# spell it so too; it is also the plain word, and `Result<T, E>` keeps its capital |
| `before(e)` | inside `ensures` only | `e` evaluated when the function was entered | `old(e)` (Eiffel, Dafny, JML), `self.old` (Rattle): borrowed spellings. `before` says the moment in Froglet's plain words |

The mutated argument itself needs no "new" view (Rattle's `self.new`): in `ensures`, a parameter name reads the
argument as it is at the return, `before(...)` as it was at the entry.

All four are contextual: `requires` and `ensures` are clauses only between a signature and its body, `result` and
`before` are special only inside an `ensures` clause. A program that already names a variable `requires`, `result` or
`before` keeps compiling. `old(e)` inside `ensures` is refused with FLET1374, naming `before(e)`.

`before(e)` holds the value of `e`, not a copy: `before(xs.length)` is the length at entry, `before(xs)` the same list
as `xs`. Write the part you want to compare.

## 2. Meaning

- **`requires`** clauses are checked at the entry, after the arguments are bound (defaults included), in the order
  written. The first false one stops the call with run-time error **FLET2016**.
- **`ensures`** clauses are checked at every `return` (and at the end of a function that returns nothing, and at a
  `?` that returns an `Err`), after the returned value is computed and before `defer` actions and `finally` blocks
  run, in the order written. The first false one stops the call with **FLET2017**. `result` is the returned value, of
  the function's return type; a function that returns nothing has no `result` (FLET1373 when an `ensures` uses it).
  One exception to the order: when a function that returns nothing reaches the end of its body, the body's `defer`
  actions have already run (they belong to the block), so its `ensures` see their effect.
- **`before(e)`**: each one is evaluated at the entry, after the `requires` checks, in the order written, and kept in a
  hidden local.
- A clause is an ordinary expression: it may call functions, read fields, use `this` in a method. It should not change
  anything; the compiler does not check that (a clause is a Bool expression, like an `assert` condition).
- A recursive call checks the contracts again: they belong to the function, not to the first call.

## 3. When a contract fails

A failed contract is a run-time error, raised as `throw Error(code, message)`, like `assert` (FROGLET_SPEC.md §13.5):
`defer` and `finally` run on the way out, a `catch` can intercept it (`error.code` is `FLET2016` or `FLET2017`), and
an uncaught one ends the program with that code, the same way on every engine. The message names the function, the
clause as written, and the values, so that a reader (or a model) sees the counterexample at once:

```
FLET2016: divide(a = 7, b = 0) breaks its requires: b != 0
FLET2017: abs(x = -3) breaks its ensures: result >= 0 (result = -3)
```

Arguments are shown as `str` shows them, at the moment of the failure (an `ensures` shows them at the return); a
parameter or result declared `String` is shown in quotes, so that an empty String is seen.

A function with `ensures` cannot `return` from inside a `try` that has a `catch` in the same function (FLET1375): the
`catch` would intercept the failed `ensures` and turn a broken promise into a handled error. Keep the value in a
variable and return after the `try`.

## 4. Turning checks off

Contracts are on by default, in `frog run`, `frog build` (every target) and `frog test`. `--no-contracts` on those
commands compiles the clauses (every diagnostic stays the same) but emits no check: the program runs as if they were
not written. There is no `project.pad` key: a release that drops the checks says so on its build line, and the frozen
C# manifest reader would refuse an unknown key. `frog check` always checks the clauses.

The clauses are compiled once in a region the function jumps over; with checks on, the checks themselves are emitted
at the entry and at each return. So on and off give the same diagnostics, and off costs one jump per function.

## 5. Where contracts may go

| Declaration | Contracts |
|---|---|
| A function at module level, exported or not | yes |
| A local named function (`fun` inside a function) | yes |
| A method, static or not (`this` may be used in the clauses) | yes |
| An `override` method | `ensures` yes; `requires` no (FLET1372): callers of the base method do not know a condition the override adds. The base method's contracts are not inherited in this version |
| An interface method, an `abstract fun`, an `extern` declaration (no body) | no (FLET1371) |
| A lambda (`fun(x) { }`, `x => e`) | no (FLET1371): name it as a local function |
| A constructor (`init`) | no (FLET1371), in this version |
| An `async fun` | no (FLET1371), in this version |

## 6. Diagnostics

Compile-time codes, in the Froglet-written compiler (`BytecodeCompiler.flet`, section "Contracts") and in
`frog explain` (`Tools/FrogCliSelfHost/src/Cli/Diagnostics.flet`). The frozen registry `FrogDiagnosticCodes.cs` does
not list them (C# is frozen; the Froglet-written frog's table is the one that knows them).

| Code | When |
|---|---|
| FLET1370 | A clause's expression is not a Bool |
| FLET1371 | A clause where none may go (§5), or a clause with no expression |
| FLET1372 | `requires` on an `override` method |
| FLET1373 | `result` in an `ensures` of a function that returns nothing, or a parameter named `result` in a function with `ensures` |
| FLET1374 | `old(...)` in an `ensures` (write `before(...)`), or `before` with other than one argument |
| FLET1375 | `return` inside a `try` with a `catch`, in a function with `ensures` |

Run-time codes, beside `panic` (FLET2010) and `assert` (FLET2011):

| Code | When |
|---|---|
| FLET2016 | A `requires` was false at the entry |
| FLET2017 | An `ensures` was false at a return |

## 7. Tests generated from contracts: `frog test --contracts`

```
frog test --contracts main.flet [--runs 100] [--seed 1] [--filter name]
```

For each function of the file, at module level, with at least one clause and parameters of types it can generate
(`Int`, `Float`, `Bool`, `String`, and `List<T>` of those), `frog` writes a driver program, builds it natively and runs
it:

1. Draws inputs with a fixed generator (Park-Miller, seed `--seed`, the same draws on every engine): small values and
   edge values first (`0`, `1`, `-1`, the empty String and List), then wider ones.
2. Keeps the inputs that satisfy every `requires` (the driver evaluates the clauses itself, on the drawn values), up to
   `--runs` per function (default 100), in at most 50 times as many draws.
3. Calls the function with contracts on. Any error out of the call is a failure: a false `ensures` (FLET2017), and also
   a division by zero, an index out of range, a failed `requires` of a function it calls.
4. On a failure, shrinks the input: tries smaller values (an Int towards 0, a String or a List shorter, its elements
   smaller), keeps any that still satisfies `requires` and still fails, until none does; prints the smallest one.

```
ok   divide: 100 inputs
FAIL average(xs = [1, 2]): FLET2017: average(xs = [1, 2]) breaks its ensures: result * xs.length == sum(xs) (result = 1)
     shrunk from average(xs = [7, -3, 12, 5]) in 6 steps
skip parse: parameter text of type Token: no generator
Contracts: 1 passed, 1 failed, 1 skipped
```

Exit status 1 when a function fails. The file's own top-level statements do not run: the driver keeps its
declarations only. Methods, generic functions and functions with other parameter types are listed as skipped, with the
reason. The driver is written to `frog`'s cache, not beside the file (R2: `test` writes nothing in the project).

## 8. Two engines compared: `frog run --compare`

```
frog run --compare main.flet [--fletvm <path>]
```

Builds the program once to bytecode, runs it natively (FletLlvm, as `frog run`) and on FletVm (the virtual machine
written in Froglet), and compares what each printed, the error code and message of a failure, and the exit status.
Prints one line per engine (`native: N lines, exit S[, FLETnnnn: message]`), then `same on native and fletvm`, or the
first differing line of each, and exits with 1 when they differ. FletVm is found at `--fletvm`, else `FROG_FLETVM`,
else a `fletvm` on the PATH; when there is none, the command says so and exits with 2. Each engine's output is captured
through files in `frog`'s cache, written by `sh` (or `cmd` on Windows) redirections, since `std.process` gives either
the exit status or the output of a run that succeeded, not both. A contract failure is compared like any run-time error, so a program whose
contracts hold on one engine and fail on the other is reported.

## 9. Later, not built

- Class invariants: `invariant <Bool>` in a class body, checked at the end of each constructor and of each public
  method's returns (a run-time code next to FLET2017). The return-site machinery of `ensures` already does the work;
  it waits for the author's yes on the name and on what counts as public.
- Contracts inherited by overrides (a base `requires` checked on the override's entry, the base `ensures` at its
  returns), and contracts on interface methods.
- Levels of functions such as Rattle's (a function with no contract does no IO; `never panics`; `total`): only a
  possible later step, after S4 is measured with these checks.
- Generators for records, enums and classes; generating inputs that reach every `requires` boundary.
