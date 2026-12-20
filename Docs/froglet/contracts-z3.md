# The Z3 solver for contracts: `contracts.z3`

`std.contracts` proves the cheap clauses itself: it tries every input of a small domain, and it reasons over
intervals (`DESIGN-CONTRACTS-LIB.md` §10). Every other clause stays **tested** and **checked at run time**.

`contracts.z3` is an optional package. Once it is installed and turned on, `std.contracts` hands it the clauses its
own prover left open, one **obligation** each. The package asks the [Z3](https://github.com/Z3Prover/z3) SMT solver
about each one and reads back one of three answers:

- **proved**: the clause holds for every input the `requires` admit;
- **counterexample**: inputs that break the clause, as Froglet values;
- **unknown**, with a reason: a timeout, no solver, an obligation the package cannot write for Z3, and so on.

An unknown never fails a build. Neither does a missing solver or a crash. In every such case the clause stays as it
was: tested and checked at run time.

The package's code is in `Packages/contracts/z3/`; its tests are in `tests/run.sh` in that folder. A worked example,
with each command and its output, is `Examples/Froglet/contracts-z3/`.

## Turning it on

Add these lines to the project's `project.pad`, in the block that `std.contracts` reads:

```
contracts {
    solver = "z3"           // "z3" turns it on; "none", the default, turns it off
    solverTimeout = 5       // seconds per obligation, from 1 to 60 (default 5)
    solverPath = "/opt/z3/bin/z3"   // optional: run this z3
}
```

Entries are separated by line breaks or by `;`, so `contracts { solver = "z3"; solverTimeout = 5 }` also works.

The package reads these three entries itself (`z3/settings.flet`). It also checks them. A `solver` other than `"z3"`
or `"none"`, or a `solverTimeout` outside 1 to 60, is named on standard error, and the default is used instead.

If `solver = "z3"` is set but the package is not installed, `std.contracts` should print the message below, and then
go on without a solver. This wording has been proposed to `std.contracts` (Agent Mail thread `contracts-lib`), but it
is not built yet. The `contracts { }` block is still only a design on that library's branch, so no compiler reads it,
and today's frog ignores the block.

```
contracts: project.pad sets solver = "z3", but the package contracts.z3 is not installed in this project
(.frog/packages/contracts.z3/project.pad is missing). Add the package (frog add contracts.z3), then install the
solver: frog run .frog/packages/contracts.z3/cli.flet --entry main -- install
```

## Installing

### The package

`frog add contracts.z3` puts the package in `.frog/packages/contracts.z3/`.

The frog written in Froglet has no `frog add` yet. Until it has one, copy the package folder there yourself:

```sh
mkdir -p .frog/packages && cp -R <froglet checkout>/Packages/contracts/z3 .frog/packages/contracts.z3
```

The package's commands run with frog from the project folder. `--entry main` makes the exit code that of the
command:

```sh
frog run .frog/packages/contracts.z3/cli.flet --entry main -- status
```

### The solver

```sh
frog run .frog/packages/contracts.z3/cli.flet --entry main -- install
```

This downloads the official Z3 release archive for this platform from Z3's GitHub releases. Then it checks the
archive against the SHA-256 pinned in the package (`z3/release.flet`). Last, it unpacks **only** two files from the
archive into `<frog home>/tools/contracts.z3/z3-5.5.0/`: the `z3` program and its licence, `LICENSE.txt`. The frog
home is `FROG_HOME`, or else `~/.frog`. Nothing else is installed, and nothing goes anywhere else.

The pinned release is Z3 5.5.0 (tag `z3-5.5.0`, published 2026-12-05). The URLs are
`https://github.com/Z3Prover/z3/releases/download/z3-5.5.0/<archive>`.

| Platform | Archive | Size | SHA-256 |
|---|---|---|---|
| linux-x64 (glibc 2.43 or newer) | `z3-5.5.0-x64-glibc-2.43.zip` | 79.72 MB | `fad139a681b8cbf5bb3a26e910238235b4a7a6e4dff592e76dc15321f128740e` |
| windows-x64 | `z3-5.5.0-x64-win.zip` | 73.83 MB | `973a2821a7df4e4f2df78ca689f8380cad98a7a119f4449f80aa141d6001ee5a` |
| macos-x64 | `z3-5.5.0-x64-osx-13.3.zip` | 56.82 MB | `20039fc7c6d9298da5deca1bee8d2f38a5ab820080fbaa9b3df02875f2c286f1` |
| macos-arm64 | `z3-5.5.0-arm64-osx-13.3.zip` | 55.88 MB | `ee0afc8a316653cf3b81a6aeb715d69fe910b761465d2e9f0d8d42de2e6bc44b` |

The install runs its checks in this order, so nothing is downloaded that could not be used:

1. The platform must have a pinned archive. Linux arm64 has none.
2. On Linux, the machine's glibc must be at least the archive's (`getconf GNU_LIBC_VERSION`, or else `ldd --version`).
   On an older glibc the install stops before downloading anything. It says why, and says what works instead (see
   below).
3. The address must be `https://`. A mirror may also be a file, or `http://` on this machine itself (127.0.0.1,
   localhost, [::1]).
4. The SHA-256 of the download must match. If it does not, the download is removed and nothing is installed.
5. The archive must hold `<top>/bin/z3` (`bin/z3.exe` on Windows) and `<top>/LICENSE.txt`. Each one is unpacked with
   its folders dropped, so no member can land outside the folder.
6. The unpacked program must answer `--version` with `Z3 version`. If it does not, the folder is removed.
7. `installed.txt` is written, then `current`. Only after that does the package use the new folder.

The download, the checksum and the unpacking use the system's own programs:

- `curl`;
- `sha256sum`, `shasum` or `certutil`;
- `unzip` or `tar`.

Each one is started directly, with each argument passed whole, and each one has a time limit. Other options:

- `--dry-run` says what would be downloaded and where it would go, then stops.
- `--mirror <address>` takes the same archive from another base address, with the archive's name added to it. The
  pinned SHA-256 still has to match.
- `--archive <address or file> --sha256 <hex>` installs an archive you choose. The SHA-256 you give is the check; no
  pinned value applies.

**When the pinned archive cannot serve the machine** (Linux arm64, or a glibc older than 2.43, such as Debian 13's
2.41), there are two ways out:

- Install a z3 from the system's packages (`apt install z3` on Debian or Ubuntu). The package finds it on PATH, or
  through `solverPath`.
- Run `install --archive ... --sha256 ...` with an archive you checked yourself.

**Where the solver is looked for**, in this order:

1. `solverPath` (or `--solver`). A path you set that does not exist is an answer (`solver-not-found`); the package
   does not quietly fall back to another z3.
2. The z3 that the package installed.
3. `z3` on PATH.

### Z3's licence

Z3 is released under the MIT licence. The package does not ship Z3: it downloads the official archive when you ask
for it. It keeps the archive's `LICENSE.txt` next to the program, and `status` prints where it is. Anyone who copies
the installed program elsewhere must copy that notice with it.

## The hand-off

This is the format agreed between `std.contracts` and the package. The obligations are written by `std.contracts`;
the package answers them.

### Obligations

Write one file per obligation in a folder. Each file uses one of two forms.

The first form is **SMT-LIB 2** (`<name>.smt2`). The file is a script that Z3 reads as it is. Comment lines at the
start say what it is about:

```
; froglet-obligation 1
; id: clampPercent.ensures.1
; clause: ensures result >= 0 && result <= 100
; at: main.flet:12
; show: p: Int
; show: result: Int
(declare-const |p| Int)
(declare-const |result| Int)
(assert (> |p| (- 1000)))
(assert (= |result| (ite (< |p| 0) 0 (ite (> |p| 100) 100 |p|))))
(assert (not (and (>= |result| 0) (<= |result| 100))))
(check-sat)
(get-model)
```

- The facts are asserted.
- The goal is asserted negated, so `unsat` means the goal follows from the facts.
- Each `; show: name: Type` line names a value that a counterexample reports, with its Froglet type (`Int`, `Bool` or
  `Float`). With no `show` line, every constant of the model is reported.
- Names are written between bars (`|xs.length|`), so that no Froglet name can be read as an SMT-LIB word.

The second form is **Froglet** (`<name>.obligation`). It says the same thing in Froglet, and the package writes the
SMT-LIB:

```
; froglet-obligation 1
; id: square.ensures.1
var x: Int
var result: Int
fact x > -3037000499 && x < 3037000499
fact result == x * x
goal result >= 0
```

- `var name: Type` declares a value.
- `fact` adds what is known.
- `goal` is what must follow. There is exactly one.
- Lines that start with `;` are kept as comments in the SMT-LIB. Lines that start with `//` are dropped.

`frog run .frog/packages/contracts.z3/cli.flet --entry main -- translate <file>` prints the SMT-LIB that a Froglet
obligation becomes.

### The call

```sh
frog run <project>/.frog/packages/contracts.z3/cli.flet --entry main -- solve <folder> --timeout <s> [--solver <path>]
```

- Make one call per batch of obligations. `frog run` builds the package once per call, which takes about 4 s natively.
- Z3 then runs once per obligation, each with its own time limit.
- The exit code is 0 once every obligation has its answer, whatever the verdicts are. It is 2 for a wrong command
  line, such as a folder that does not exist.
- The SMT-LIB scripts given to z3 stay in `<folder>/.contracts-z3-work/`, where they can be read. The folder of
  obligations belongs to `std.contracts`, which removes it when it is done.

### Answers

For each obligation file, the answer goes to `<name>.result` beside it. The same lines also go to standard output.

```
solver-result id=square.ensures.1 verdict=proved solver=z3 ms=14
```

```
solver-result id=pagesFor.ensures.1 verdict=counterexample solver=z3 ms=21
value count = 1
value perPage = 2
value result = 0
```

```
solver-result id=f.ensures.1 verdict=unknown reason=timeout solver=z3 ms=5003
note: no answer within 5 s: the solver was stopped
```

The first line is always a `solver-result` line. `value` lines follow on a counterexample. `note:` lines, one line
each, can follow any verdict. Values are Froglet literals: `-3`, `true`, `0.5`. If the solver leaves a value free, it
is shown as the type's zero with a note: any value of it gives the counterexample.

| `reason` | When |
|---|---|
| `timeout` | Z3 gave up at its own limit (`-T`), or the watchdog stopped it one second later |
| `solver-not-found` | no z3 was found: `solverPath` names nothing, none is installed, and none is on PATH |
| `solver-crashed` | z3 could not be started, or it ended (by a signal, or with an error code) without a verdict |
| `unreadable-output` | z3 printed something that is not SMT-LIB |
| `solver-unknown` | Z3 answered `unknown` |
| `unsupported` | the Froglet obligation says something the package cannot write for Z3 (a call other than `abs`, `min`, `max`; a member other than `.length`) |
| `bad-obligation` | the obligation is malformed (no goal, no `(check-sat)`), or Z3 refused the script (`(error ...)`) |
| `float-as-real` | the goal holds over the real numbers, but a Float is involved: that is no proof, because rounding is not modelled |

## What a Froglet obligation may say

The package reads these forms:

- Int, Float and Bool literals;
- declared names, and `xs.length`;
- `+`, `-`, `*`, `/`, `%`;
- `<`, `<=`, `>`, `>=`, `==`, `!=`;
- `&&`, `||`, `!`;
- `implies`, as `std.contracts` spells it: `a implies b` is `!a || b`;
- `if (c) a else b`;
- `abs`, `min`, `max`.

Where Froglet and SMT-LIB disagree, the package keeps Froglet's meaning:

- **Int `/` and `%` truncate toward zero** in Froglet: `-7 / 2` is `-3`, and `-7 % 2` is `-1`. SMT-LIB's `div` and
  `mod` round down instead. The package defines `froglet.div` and `froglet.rem` in the script, and uses them.
- **An Int is 64 bits.** Every declared Int is bounded to `-9223372036854775808..9223372036854775807`, so a
  counterexample is always a value that an Int can hold. The arithmetic itself is the solver's, on whole numbers
  without bound. A Froglet run that overflows stops with FLET2003 before any clause is checked, so a proof says that
  the clause is never false. It does not say that nothing overflows: the run-time check still catches an overflow.
- **A Float is read as a Real**, with exact arithmetic. A counterexample found over the reals comes with a note, to be
  run and checked. An `unsat` gives `float-as-real`, never `proved`.
- **A String, List, Set or Map** is known only by its `.length`, an Int that is never negative.

A counterexample comes from the clause, not from a run. Before `std.contracts` reports a clause as failed, it should
**replay** the counterexample on the real function. Its `frog test --contracts` driver can do that.

## Time and safety

- Each obligation is a separate `z3 -smt2 -T:<s>` process. Z3 stops itself at `-T`. On Linux and macOS, a watchdog
  (a POSIX `sh` script) kills it one second later if it is still running.
- On Windows, a PowerShell script does the same, with `Process.WaitForExit` and `Kill`. It has not been run yet: no
  Windows machine was used for this package's tests.
- A solver that hangs, crashes or prints garbage costs at most `solverTimeout + 1` seconds, and its answer is
  `unknown`.
- No shell reads the arguments: each one reaches the program whole.
- The package declares `capabilities process, fs, env`:
  - `process` to start z3, and the install's curl, checksum and unzip programs;
  - `fs` for the obligations, the answers and its folder in frog's home;
  - `env` for HOME, FROG_HOME, PATH, OS and PROCESSOR_ARCHITECTURE.

## Commands

All of them are run as `frog run .frog/packages/contracts.z3/cli.flet --entry main -- <command>`.

| Command | Does |
|---|---|
| `status` | where the solver is and how it was found, its version, its licence file, the project's settings, the pinned archive for this platform |
| `install [--dry-run] [--mirror <address>] [--archive <address or file> --sha256 <hex>]` | installs Z3 as described above |
| `check <file>` | answers one obligation (`.smt2` or `.obligation`) on standard output |
| `solve <folder>` | answers every obligation of the folder, each in `<name>.result` (the hand-off) |
| `translate <file.obligation>` | prints the SMT-LIB that a Froglet obligation becomes |

`check` and `solve` take `--timeout <s>` and `--solver <path>`, and every command takes `--project <folder>`. These
options override what project.pad says.

## Not yet

- **The frog written in Froglet has no `frog add` and no `frog pkg`.** It also compiles programs without their
  installed packages (`FletInstalledPackageSet.empty()`). The package is therefore installed by copying its folder.
  `std.contracts` reaches it by process: it runs `solve` and reads the `.result` files. It does not import it.
- **`frog contracts z3 install|status`**, the short form of the commands above, is a hook in `std.contracts`'s
  command. It is proposed, not built.
- **FletVm does not run the package.** `std.env` and `std.process` are not natives of the virtual machine
  (FLETVM02).
- **Windows** has not been run (see above). **Linux arm64** has no pinned archive.
- **No real download has been made.** The SHA-256 values come from the release's list of assets. The install has
  been tested only offline, with fake archives.
