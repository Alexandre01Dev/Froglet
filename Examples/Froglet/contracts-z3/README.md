# Contracts settled by the Z3 solver

This example shows two contracts that `std.contracts` cannot settle on its own, and how the optional package
`contracts.z3` settles them with the Z3 SMT solver (`Docs/froglet/contracts-z3.md`):

- `square`: its `ensures result >= 0` is true. Z3 **proves** it.
- `pagesFor`: its `ensures result * perPage >= count` is false whenever `count` is not a multiple of `perPage`. Z3
  finds such inputs, which are a **counterexample**.

`main.flet` explains why `std.contracts`' own prover leaves both clauses open (DESIGN-CONTRACTS-LIB.md §10). That
prover is not built yet: what it would answer is read from its design, not run. Each clause has an obligation in
`obligations/`. An obligation holds what is known when the function returns (its `requires`, what it returned) and
the goal (the `ensures`).

## Files

| File | What it is |
|---|---|
| `main.flet` | the two functions, with their contracts, and a few calls |
| `project.pad` | turns the solver on: `contracts { solver = "z3"; solverTimeout = 5 }` |
| `obligations/*.obligation` | the obligations, in the Froglet form of the hand-off |
| `tools/fake-z3.sh` | **a fake z3**, so that the commands below can be run without Z3: it prints what Z3 prints for these two obligations, and reads no formula |
| `expected/` | the outputs below, checked by `Packages/contracts/z3/tests/run.sh` (with `ms=N` for the times) |

## Running it

Every output below is real. It was captured on the agents machine (Debian 13, glibc 2.41), with the native frog built
from `feat/p3-contracts`, in a throw-away HOME. That machine has no Z3, so each answer from a solver comes from
`tools/fake-z3.sh`, and is marked **(fake solver)**.

### 1. Put the package in the project

`frog add contracts.z3` would do this. The frog written in Froglet has no `frog add` yet, so copy the package from
this checkout instead (`.gitignore` keeps `.frog/` out of git):

```
$ mkdir -p .frog/packages && cp -R ../../../Packages/contracts/z3 .frog/packages/contracts.z3
```

### 2. Run the program

Every `requires` and `ensures` is checked as the program runs. These calls keep them all:

```
$ frog run main.flet
144
49
4
```

### 3. Where is the solver?

`status` says what the package found. This machine has no z3: none on PATH, none installed by the package, and no
`solverPath`. Its glibc (2.41) is also older than the one the pinned Linux archive needs (2.43):

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- status
contracts.z3 0.1.0
project   ./project.pad: solver = "z3", solverTimeout = 5 s
solver    none: no z3: solverPath is not set, this package installed none (its command: install), none is on PATH
release   Z3 5.5.0 for linux-x64: z3-5.5.0-x64-glibc-2.43.zip, 79.72 MB, sha256 fad139a681b8cbf5bb3a26e910238235b4a7a6e4dff592e76dc15321f128740e
```

### 4. Installing Z3 (a dry run)

`--dry-run` stops before downloading anything. On this machine, the install refuses even before the plan, because the
pinned archive would not start here. It says what works instead. No download was made for this README:

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- install --dry-run
contracts.z3: not installed. This machine's C library is glibc 2.41, and the Z3 5.5.0 archive for
linux-x64 (z3-5.5.0-x64-glibc-2.43.zip) is built for glibc 2.43 or newer: its z3 would not start here.
What works instead:
  - a z3 of your system's packages (on Debian or Ubuntu: apt install z3), found on PATH, or named in
    project.pad: contracts { solver = "z3"; solverPath = "/usr/bin/z3" };
  - an archive you choose and check yourself: frog run .frog/packages/contracts.z3/cli.flet --entry main -- install --archive <https address or file> --sha256 <its SHA-256>
```

Exit code 1.

### 5. The obligation Z3 receives

`translate` prints the SMT-LIB that a Froglet obligation becomes. Each Int is bounded to 64 bits; the goal is asserted
negated, so `unsat` means the goal holds:

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- translate obligations/square.ensures.1.obligation
; froglet-obligation 1
; id: square.ensures.1
; clause: ensures result >= 0
; at: main.flet:18
; show: x: Int
; show: result: Int
(set-option :produce-models true)
(declare-const |x| Int)
(assert (and (<= (- 9223372036854775808) |x|) (<= |x| 9223372036854775807)))
(declare-const |result| Int)
(assert (and (<= (- 9223372036854775808) |result|) (<= |result| 9223372036854775807)))
; fact x > -1000000 && x < 1000000
(assert (and (> |x| (- 1000000)) (< |x| 1000000)))
; fact result == x * x
(assert (= |result| (* |x| |x|)))
; goal result >= 0
(assert (not (>= |result| 0)))
(check-sat)
(get-model)
```

### 6. Without a solver

With no z3 anywhere, the answer is `unknown`, and nothing fails. The clause stays tested and checked at run time:

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- check obligations/square.ensures.1.obligation
solver-result id=square.ensures.1 verdict=unknown reason=solver-not-found solver=z3 ms=0
note: no z3: solverPath is not set, this package installed none (its command: install), none is on PATH
```

### 7. With a solver (fake solver)

`--solver` names the z3 to run, like `solverPath` in project.pad. Here it names `tools/fake-z3.sh`, a stand-in that
prints what Z3 prints for these two obligations. **Every answer below comes from that fake solver.**

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- status --solver tools/fake-z3.sh
contracts.z3 0.1.0
project   ./project.pad: solver = "z3", solverTimeout = 5 s
solver    tools/fake-z3.sh (set by solverPath)
version   Z3 version 4.99.0-fake - 64 bit (a stand-in, not Z3)
release   Z3 5.5.0 for linux-x64: z3-5.5.0-x64-glibc-2.43.zip, 79.72 MB, sha256 fad139a681b8cbf5bb3a26e910238235b4a7a6e4dff592e76dc15321f128740e
```

`square`: Z3's `unsat` means that no x in the `requires` makes `x * x` negative, so the clause is **proved**:

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- check obligations/square.ensures.1.obligation --solver tools/fake-z3.sh
solver-result id=square.ensures.1 verdict=proved solver=z3 ms=14
```

`pagesFor`: Z3's `sat` comes with a model, which becomes a **counterexample**: 1 item, 2 to a page, 0 pages. (A real
Z3 may pick other values that break the clause just as well.)

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- check obligations/pagesFor.ensures.1.obligation --solver tools/fake-z3.sh
solver-result id=pagesFor.ensures.1 verdict=counterexample solver=z3 ms=12
value count = 1
value perPage = 2
value result = 0
```

### 8. The hand-off: a whole folder at once (fake solver)

This is how `std.contracts` calls the package: one `solve` for the folder of obligations. Each answer goes to
`<name>.result` beside its obligation:

```
$ frog run .frog/packages/contracts.z3/cli.flet --entry main -- solve obligations --solver tools/fake-z3.sh
solver-result id=pagesFor.ensures.1 verdict=counterexample solver=z3 ms=10
value count = 1
value perPage = 2
value result = 0
solver-result id=square.ensures.1 verdict=proved solver=z3 ms=3
```

```
$ cat obligations/pagesFor.ensures.1.result
solver-result id=pagesFor.ensures.1 verdict=counterexample solver=z3 ms=10
value count = 1
value perPage = 2
value result = 0
```

### 9. Replaying the counterexample

A counterexample comes from the clause, not from a run. Replaying it confirms it: with `count = 1` and `perPage = 2`,
the ensures fails as the program runs:

```
$ frog run main.flet -- replay
144
49
4
FLET2017: pagesFor(count = 1, perPage = 2) breaks its ensures: result * perPage >= count (result = 0)
```

Exit code 2.

## With a real Z3

Install Z3, after the author's approval of the download, with `install`. Or put a z3 of the system's packages on
PATH, or name one with `solverPath`. Then run the same commands without `--solver tools/fake-z3.sh`.

- The verdicts are the same: `square` is proved, and `pagesFor` has a counterexample.
- The values of the counterexample may differ. Any `count` that is not a multiple of `perPage` breaks the clause.
- The times (`ms=`) are Z3's own.

## Checked by the tests

`Packages/contracts/z3/tests/run.sh` runs these commands again, in a copy of this folder. It compares their output
with `expected/`, with each time written `ms=N`. When a real z3 is on PATH, it also checks the two verdicts with it.
