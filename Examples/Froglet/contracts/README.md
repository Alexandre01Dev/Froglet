# Contracts: requires and ensures

A function says what it needs and what it promises, and the program checks both when it runs (step P3.9 of the
AI-first plan; the design is `DESIGN-CONTRACTS.md` at the repository root, the guide `Docs/froglet/contracts.md`):

```flet
fun divide(a: Int, b: Int): Int
    requires b != 0
    ensures result * b + a % b == a
{
    return a / b;
}
```

`requires` is checked when the function is entered, `ensures` when it returns; `result` is the value returned and
`before(e)` is `e` as it was at the entry. Only the compiler written in Froglet (`Tools/FletSelfHost`) knows them: the
frozen C# frog refuses the file. The commands run from the repository root on Linux, with a native frog built by
`OUT=<folder> FROG=<a native frog> bash Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`):

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD
cd Examples/Froglet/contracts
$FROG run main.flet
```

It prints `expected.txt`, as `frog build --bytecode` on FletVm does; the last line is the broken `requires` of
`divide(7, 0)`, caught. (`frog build --target web` prints the first three lines, then `null: null`: the web runtime
reads a caught Error's code and message as null, for any error, a gap found here and left to its owner; uncaught, the
web prints the same message as the other backends.)

```
3
10
[1, 2, 3]
FLET2016: divide(a = 7, b = 0) breaks its requires: b != 0
```

Uncaught, the same message ends the program with exit status 2. `$FROG run --no-contracts main.flet` leaves the
clauses out of what runs (the compiler still checks them).

## Tests drawn from the contracts

```bash
$FROG test --contracts main.flet
```
```
ok   divide: 100 inputs
ok   clamp: 100 inputs
ok   push: 100 inputs
Contracts: 3 passed, 0 failed, 0 skipped
```

Each function with contracts whose parameters are `Int`, `Float`, `Bool`, `String` or a `List` of them is called on
inputs drawn by frog (a fixed seed, so the same run twice), keeping those its `requires` accepts. `buggy/main.flet`
has two functions whose bodies break their `ensures`; frog finds an input and shrinks it:

```bash
cd buggy && $FROG test --contracts main.flet
```
```
FAIL absolute(x = -1): FLET2017: absolute(x = -1) breaks its ensures: result >= 0 (result = -1)
FAIL largest(xs = [-1]): FLET2017: largest(xs = [-1]) breaks its ensures: xs.contains(result) (result = 0)
     shrunk from largest(xs = [-44]) in 5 steps
ok   middle: 100 inputs
Contracts: 1 passed, 2 failed, 0 skipped
```

(The input first caught depends on the seed, 1 unless given; `--seed S` changes it, `--runs N` sets the number of
inputs, `--filter name` keeps the functions whose name contains `name`.) Exit status 1 when one fails.

## Two engines compared

```bash
$FROG run --compare main.flet --fletvm <FletVm binary>
```
```
native: 4 lines, exit 0
fletvm: 4 lines, exit 0
same on native and fletvm
```

The program is compiled once; its bytecode runs on FletVm and its native build runs beside it; frog compares the
lines printed, the error that ended the run and the exit status, and prints the first difference (exit status 1).
FletVm is found with `--fletvm`, else `FROG_FLETVM`, else `fletvm` on the PATH.

Checked by `Tools/FletSelfHost/tests/contracts.sh <native frog> <work folder> [<FletVm binary>]`.
