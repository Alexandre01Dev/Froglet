# Contracts: `requires` and `ensures`

A contract says what a function needs from its caller (`requires`) and what it promises in return (`ensures`). Each
clause is a Bool expression, checked when the program runs. The design, with the reasons for each choice, is
`DESIGN-CONTRACTS.md` at the repository root; a runnable example is `Examples/Froglet/contracts/`.

Contracts are a library, not part of the core language: `std.contracts` rewrites each form into plain Froglet before
the file is parsed (`Tools/FletSelfHost/Extensions/ContractsLowering.flet`), keeping every line where it was, and the
core parser and compiler know nothing of them. The native `frog` (the compiler written in Froglet) runs that rewrite;
the frozen C# frog does not.

## Turning them on

Contracts are the optional library syntax of `std.contracts` (design: `DESIGN-CONTRACTS-LIB.md`; example:
`Examples/Froglet/contracts-lib/`). They are off until a project or a file turns them on:

    // project.pad: the whole project
    syntax = [contracts]

    // one file
    import std.contracts.* with syntax;

Off, a clause is refused (FLET1709) with a message naming both lines. `syntax.deny = [contracts]` in project.pad
refuses them everywhere (FLET1759), and `import std.contracts.* without syntax;` declines them in one file of a project
that has them on. The words `requires`, `ensures`, `implies`, `contract` and `invariant` are the library's: off, they
are ordinary names.

The project chooses which checks run (`--no-contracts` still turns them all off):

    contracts {
        checks = all        // all (default), requires (only the entry checks), off
        inputs = 100        // inputs per function for frog test --contracts
    }

## `implies`

Inside a contract, `a implies b` says "when a holds, b must hold too". It is `!(a) || (b)`: `a` is evaluated first,
`b` only when `a` is true, and it binds looser than every other operator. Outside a contract it is refused (FLET1371)
with the form to write instead, `!(a) || (b)`.

    fun price(total: Int, discount: Int): Int
        ensures discount > 0 implies result < total
    { ... }

Contract clauses are plain Froglet expressions with full English words: no arrows, no symbols.

## Named contracts

A condition used by many clauses is written once:

    contract Percent(p: Int) {
        p >= 0
        p <= 100
    }

    fun discountOf(total: Int): Int
        ensures Percent(result)
    { ... }

Each line of the body is a condition; the contract holds when they all do. It is a function returning Bool, callable
anywhere. Inside it, `result` and `before(...)` mean nothing (FLET1373, FLET1374): pass them as arguments.

A line may start with `requires` or `ensures`; a line without a label is a `requires`. `uses Name(args)` on a function
applies both halves: the `requires` lines are checked at the entry, the `ensures` lines at each return. The arguments
may read `result` (in an `ensures` line only) and `before(...)`:

    contract Within(n: Int, low: Int, high: Int) {
        requires low <= high
        ensures low <= n && n <= high
    }

    fun clamp(x: Int, low: Int, high: Int): Int
        uses Within(result, low, high)
    { ... }

A broken half names the use as written: `clamp(x = 1, low = 4, high = 2) breaks its requires: Within(result, low,
high)`. `requires Name(args)` and `ensures Name(args)` still call the contract as one Bool function, every line
included. A used contract is one of the same file.

## Class invariants

    class Account {
        var balance: Int;
        invariant this.balance >= 0
        ...
    }

An invariant is checked at the end of each constructor and after each method (not static ones). A broken one stops
the program: `Account.withdraw(amount = 20) breaks the invariant of Account: this.balance >= 0` (FLET2017).

## The standard set

`import std.contracts.*` gives small conditions that come back in many contracts, usable in clauses and in plain code:
`NonEmpty(xs)`, `NotBlank(s)`, `InRange(x, low, high)`, `Positive(x)`, `NonNegative(x)`, `Sorted(xs)`,
`Distinct(xs)`, `SameLength(a, b)`, `SameElements(a, b)`, `OneOf(x, xs)` (Int lists). Each has a doc line in
`Tools/FletSelfHost/Bundled/std.contracts/contracts.flet`.

## Writing them

The clauses stand between the function's header and its body, in any number and order, on the header's line or on
their own lines:

```flet
fun clamp(x: Int, low: Int, high: Int): Int
    requires low <= high
    ensures result >= low && result <= high
{
    if (x < low) {
        return low;
    }
    if (x > high) {
        return high;
    }
    return x;
}

fun absolute(x: Int): Int ensures result >= 0 {
    return if (x < 0) -x else x;
}
```

- A `requires` sees the parameters (and `this` in a method).
- An `ensures` also sees `result`, the value being returned, and `before(e)`, the value of `e` when the function was
  entered (evaluated once, after the `requires`):

```flet
fun push(xs: List<Int>, x: Int): Void
    ensures xs.length == before(xs.length) + 1
{
    xs.add(x);
}
```

`before` keeps the value, not a copy: write `before(xs.length)`, not `before(xs).length`. `requires`, `ensures`,
`result` and `before` are contextual words: a variable may still be called `result` outside a contract.

## Where they may stand

| Declaration | Contracts |
|---|---|
| a module function, a local function, a method | yes |
| an override | `ensures` yes; a `requires` is refused (FLET1372); the base method's contracts are not inherited |
| an interface method, an abstract or extern function | refused (FLET1371): no body to check |
| a lambda, a constructor, an async function | refused in this version (FLET1371) |

## When they fail

A broken `requires` throws FLET2016, a broken `ensures` FLET2017. The message names the function, its arguments, the
clause as written and, for an `ensures`, the value returned; Strings are shown in quotes:

```
FLET2016: divide(a = 7, b = 0) breaks its requires: b != 0
FLET2017: absolute(x = -3) breaks its ensures: result >= 0 (result = -3)
```

It is an ordinary error: `catch (e: Error)` sees `e.code == "FLET2017"`; uncaught, it ends the program with exit status
2, with the same text on the native backend, on FletVm and on the web. The `ensures` are checked at each `return` of
the function itself (not those of a local function or lambda inside it), after the value is computed and before
`defer` and `finally` run; at each `return;` and at the end of a function that returns nothing; and when `?` returns
an `Err` (the body then runs as a local function, so its `defer` runs before the check).

## How they run

Each form becomes plain Froglet on the lines where it was written, so every later diagnostic keeps its line:

- the function's `{` moves to the end of its header; each `requires` becomes `if (!(cond)) { throw Error("FLET2016",
  ...); }` on its own line;
- each `ensures` becomes a local function, defined on its own line, that checks the value and gives it back; every own
  `return e` becomes `return check(e, parameters)`; a `before(e)` is a local variable read at the entry;
- `a implies b` becomes `!(a) || (b)`; `contract Name(...)` a function returning Bool; `invariant` a check after each
  method and at the end of each constructor;
- `checks = requires` or `off`, and `--no-contracts`, keep the checks in the text under `if (false)`, so the
  diagnostics stay the same.

The names the rewrite adds start with `_contracts` (more underscores when the file already uses that name).

## Diagnostics

| Code | When |
|---|---|
| FLET1370 | a clause is not a Bool |
| FLET1371 | contracts where they cannot be checked (see the table above) |
| FLET1372 | an override adds a `requires` |
| FLET1373 | `result` in a function that returns nothing, a parameter named `result`, or `result` read by a used contract's `requires` line |
| FLET1374 | `old(e)` (Froglet writes `before(e)`), or `before` without exactly one expression |
| FLET1375 | a `return` inside a `try` with a `catch`, in a function with `ensures` (the catch would hide the failure) |

`frog explain FLET1370` (and the others) says more.

## Turning them off

`frog run --no-contracts`, `frog build --no-contracts` and `frog test --no-contracts` leave the checks out of what
runs. The clauses are still compiled and checked, so a program has the same diagnostics either way.

## Tests drawn from the contracts

```bash
frog test --contracts main.flet [--runs 100] [--seed 1] [--filter name]
```

Each function of the file with contracts and parameters of type `Int`, `Float`, `Bool`, `String` or a `List` of them
is called on `--runs` inputs that its `requires` accepts. The inputs are drawn by a fixed generator (the same seed gives
the same inputs), small and edge values first. Any error is a failure; a failing input is shrunk (an Int toward 0, a
String or List shorter, its elements smaller) to the smallest that still fails:

```
FAIL largest(xs = [-1]): FLET2017: largest(xs = [-1]) breaks its ensures: xs.contains(result) (result = 0)
     shrunk from largest(xs = [-12, -480]) in 5 steps
ok   middle: 100 inputs
Contracts: 1 passed, 1 failed, 0 skipped
```

A function whose parameters frog cannot draw is listed as `skip` with the reason. The exit status is 1 when one fails.
frog writes the driver program and its build in its cache, never beside the file.

## Two engines compared

```bash
frog run --compare main.flet [--fletvm <path>]
```

compiles the program once, runs its native build and its bytecode on FletVm, and compares the lines printed, the error
that ended each run and the exit status. It prints one line per engine, then `same on native and fletvm` (exit 0) or the
first difference (exit 1). FletVm is found with `--fletvm`, else `FROG_FLETVM`, else `fletvm` on the PATH; with none,
the exit status is 2.

## Not yet

Designed, not built yet (`DESIGN-CONTRACTS-LIB.md` §9, §10): `frog contracts status`, `audit` and `suggest`, the MCP
tool, `frog test --contracts --save`; the prover (proved / unknown / counterexample), `@neverFails`, asserts proved at
compile time, and the optional external solver. Contracts inherited by overrides, `@terminates` and loop invariants
are left for later.
