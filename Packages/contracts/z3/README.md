# contracts.z3

This optional package hands the contract clauses that `std.contracts` could not prove to the
[Z3](https://github.com/Z3Prover/z3) SMT solver. Z3 answers each one in one of three ways:

- **proved**;
- **counterexample**, with the breaking inputs given as Froglet values;
- **unknown**, with a reason.

A missing solver, a timeout, a crash or unreadable output gives `unknown`. None of them fails a build or makes it
hang.

The guide is `Docs/froglet/contracts-z3.md`. A worked example is `Examples/Froglet/contracts-z3/`.

## Use

1. Put the package in the project, at `.frog/packages/contracts.z3/`. Use `frog add contracts.z3`; with the frog
   written in Froglet, which has no `frog add` yet, copy this folder there.
2. Install the solver:

   ```
   frog run .frog/packages/contracts.z3/cli.flet --entry main -- install
   ```

   This downloads the official Z3 5.5.0 archive for this platform and checks it against a pinned SHA-256. It then
   unpacks only `z3` and its `LICENSE.txt` into `<frog home>/tools/contracts.z3/`. A z3 on PATH, or one named by
   `solverPath`, works as well.
3. Turn the solver on in `project.pad`:

   ```
   contracts { solver = "z3"; solverTimeout = 5 }
   ```

## Commands

Each command runs as `frog run .frog/packages/contracts.z3/cli.flet --entry main -- <command>`.

| Command | Does |
|---|---|
| `status` | the solver found, its version and licence, the project's settings, the pinned archive |
| `install [--dry-run] [--mirror <address>] [--archive <address or file> --sha256 <hex>]` | installs Z3 |
| `check <file.smt2 \| file.obligation>` | answers one obligation |
| `solve <folder>` | answers every obligation of a folder, each into `<name>.result`: the hand-off with `std.contracts` |
| `translate <file.obligation>` | prints the SMT-LIB that a Froglet obligation becomes |

## Files

| File | Holds |
|---|---|
| `z3.flet` | the API: `locateSolver`, `solvePrepared`, `solveText`, `solverVersion` |
| `cli.flet` | the commands |
| `z3/expr.flet` | Froglet expressions to SMT-LIB terms: truncating `/` and `%`, Float as Real, `.length` |
| `z3/sexpr.flet` | an S-expression reader for the solver's output |
| `z3/answer.flet` | the solver's output turned into an answer (verdict, reason, values, notes) |
| `z3/obligation.flet` | the two forms of an obligation, `.smt2` and `.obligation` |
| `z3/settings.flet` | the `contracts { solver, solverTimeout, solverPath }` entries of project.pad |
| `z3/system.flet` | the platform, frog's home, PATH, and running a program with a time limit (the watchdog) |
| `z3/release.flet` | the pinned Z3 release: archive names, sizes, SHA-256 values |
| `z3/install.flet` | the install step |
| `tests/run.sh` | the tests, which use a fake z3 (`tests/fake-z3.sh`) and fake archives, with nothing downloaded |

To run the tests:

```
Packages/contracts/z3/tests/run.sh <native frog> <work folder> [<fletvm>]
```

## Capabilities

The package declares `process`, `fs` and `env`:

- `process` runs z3, and the install's `curl`, checksum and unzip programs;
- `fs` reads the obligations, writes the answers, and uses its folder in frog's home;
- `env` reads HOME, FROG_HOME, PATH, OS and PROCESSOR_ARCHITECTURE.

## Licence

The package itself is licensed MIT OR Apache-2.0.

Z3 is MIT-licensed and is not part of this package. The install step keeps the archive's `LICENSE.txt` next to the
program, and `status` prints where it is.
