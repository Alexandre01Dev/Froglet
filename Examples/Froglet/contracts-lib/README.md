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

## Without the syntax

    cd refused
    frog check main.flet

refuses the clause (FLET1709) and names both ways to turn contracts on: `syntax = [contracts]` in project.pad, or
`import std.contracts.* with syntax` in the file.

## Checked by

`Tools/FletSelfHost/tests/contracts_lib.sh` runs this example natively and on FletVm, and checks `refused/`.
