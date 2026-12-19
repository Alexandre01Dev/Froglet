# Forms the bytecode backend refuses

Three forms compile for every backend and run with the LLVM backend and the web, but fail whenever they run on the
bytecode backend (FletVm), the one `frog build --bytecode` and the graders use:

- `s[i]` on a String: FletVm has no index on a String (`FLET2503`); `s.substring(i, 1)` gives the character on every
  backend.
- a lambda without types returned where a typed function is expected, `return () -> { ... }` for `fun(): Int`:
  FletVm checks the signature of a returned function (`FLET2006`).
- the same lambda passed to a parameter typed `fun(Int): Int`, `twice(x -> x * 3, 2)` (`FLET2005`).

`frog check --bytecode`, `frog fix --bytecode` and `frog build --bytecode` refuse them when compiling, with the form
that runs everywhere; `frog check` without `--bytecode` still accepts them, since a program that reaches them runs on
the two other backends. `main.flet` holds the forms that work; `refused/main.flet` the three that are refused. From the
repository root on Linux, with a native frog built by `OUT=<folder> FROG=<a native frog> bash
Tools/FrogCliSelfHost/selfcompile.sh` (`<folder>/frog-next`):

```bash
export FROG=<folder>/frog-next FROG_REPO_ROOT=$PWD
cd Examples/Froglet/bytecode-gaps
$FROG run main.flet
```

It prints `expected.txt`, as `frog build --bytecode` on FletVm and `frog build --target web` do:

```
f
7
18
```

## The refused forms

```bash
cd refused && $FROG check --no-fix --bytecode main.flet
```

gives one error per form, each with its `write:` line. `$FROG fix --bytecode main.flet`, on a copy, writes the three:
`name.substring(0, 1)`, `return fun(): Int {` and `twice(fun(x: Int): Int => x * 3, 2)`. A lambda whose body is a
block that ends without a written `return` and whose type is not `Void` gets the header to check, not applied: its
value may come from the block's last expression.

## The check

```bash
Tools/FletSelfHost/tests/bytecode_gaps.sh <folder>/frog-next /tmp/bytecode-gaps-check <FletVm binary>
```

It runs `main.flet` on the three backends, checks that `refused/` compiles without `--bytecode` and gets the three
errors with it, runs `frog fix --bytecode` on a copy and the result on FletVm, and checks that typed lambdas, a lambda
given to a library function or to `Any`, and a List's index still compile with `--bytecode`.
