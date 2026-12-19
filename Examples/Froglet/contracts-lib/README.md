# Contracts as a library: `std.contracts`

Contracts say what a function needs (`requires`), what it gives back (`ensures`), and what an object keeps true
(`invariant`). They are an optional library syntax: this project turns them on in `project.pad`:

    syntax = [contracts]

One file can turn them on for itself with `import std.contracts.* with syntax;`. The guide is
`Docs/froglet/contracts.md`; the design, with the reason for each choice, is `DESIGN-CONTRACTS-LIB.md`.

## Files

| File | Shows |
|---|---|
| `main.flet` | `requires` and `ensures` with `result`; the standard set (`NonEmpty`); a broken `requires` caught |
| `shop.flet` | a named contract (`contract Percent`) and `implies` |
| `account.flet` | a class invariant, checked after the constructor and each method |
| `uses.flet` | `uses Within(result, low, high)`: a named contract's `requires` lines at the entry, its `ensures` lines at each return |
| `refused/` | a project without `syntax = [contracts]`: its clause is refused, with the line to add |

## Run it

    frog run main.flet

prints `expected.txt`:

    5
    7
    100
    70
    10
    15
    FLET2016: half(n = 7) breaks its requires: n % 2 == 0

## `uses`

A named contract may label its lines `requires` or `ensures` (an unlabelled line is a `requires`). `uses Name(args)`
on a function applies both: the `requires` lines when it is entered, the `ensures` lines at each of its returns.

    frog run uses.flet

prints:

    10
    0
    FLET2016: clamp(x = 5, low = 10, high = 0) breaks its requires: Within(result, low, high)

## How it runs

std.contracts rewrites every form into plain Froglet before the file is parsed, on the same lines (each `requires`
an `if` that throws, each `ensures` a local function every `return` goes through), so the core language knows
nothing of contracts and an error after a contract keeps its line. `Docs/froglet/contracts.md`, "How they run".

## Without the syntax

    cd refused
    frog check main.flet

refuses the clause (FLET1709) and names both ways to turn contracts on: `syntax = [contracts]` in project.pad, or
`import std.contracts.* with syntax` in the file.

## Checked by

`Tools/FletSelfHost/tests/contracts_lib.sh` runs this example natively and on FletVm, and checks `refused/`;
`Tools/FletSelfHost/tests/contracts_lowering.sh` checks `uses` and the rewrite on every backend.
