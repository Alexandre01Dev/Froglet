# Calling Froglet from C, Python and Rust

`scoring.flet` is a small Froglet library — a scoring function over a record, an enum, a String function, a class
(`Scorecard`: a constructor, a method and fields), a throw and a division — that `frog build --lib` turns into a C
library. `main.c`, `scoring.py` and `rust/` call it and print the same eight lines. The ABI is [Docs/froglet/c-abi.md](../../../Docs/froglet/c-abi.md).

```bash
frog build --lib scoring.flet -o build
```

That writes `build/scoring.h`, `build/libscoring.a`, `build/libscoring.dylib` (`.so` on Linux, `scoring.dll` and
`scoring_static.lib` on Windows) and the C sources in `build/src/`.

## C

```bash
cc -std=c11 -I build main.c build/libscoring.a -lm -o scores
./scores
```

## Python (ctypes, nothing to install)

```bash
python3 scoring.py build/libscoring.dylib
```

## Rust (no crate; cargo builds offline)

```bash
cd rust
cargo run --offline
```

`build.rs` links `../build/libscoring.a`, or the folder `SCORING_LIB_DIR` names.

## With the Froglet-written frog

The frog written in Froglet (`Tools/FrogCliSelfHost`, a native executable built by
`Tools/FrogCliSelfHost/selfcompile.sh`) builds the same library through its LLVM backend: the same header, the same
functions, the same answers. The callers above are unchanged. It finds the runtime sources through `FROG_REPO_ROOT`
(the repository) and needs clang, since the module is compiled from LLVM IR.

```bash
export FROG_REPO_ROOT=/path/to/the/repository
frog build --lib scoring.flet -o build             # build/scoring.h, build/libscoring.a, build/libscoring.so
cc -std=c11 -I build main.c build/libscoring.a -lm -o scores
./scores
python3 scoring.py build/libscoring.so
(cd rust && cargo run --offline)
```

`build/src/` then holds the module as LLVM IR (`scoring.ll`), the exported functions (`scoring_lib.c`) and the runtime
unit (`fletllvm-lib.c` with the runtime files it includes), instead of the C backend's one C file.

PowerShell, not run (the library has only been built and called on Linux):

```powershell
$env:FROG_REPO_ROOT = "C:\path\to\the\repository"
frog build --lib scoring.flet -o build             # build\scoring.h, build\scoring_static.lib, build\scoring.dll
clang -std=c11 -I build main.c build\scoring_static.lib -o scores.exe
.\scores.exe
```

`Tools/FrogCliSelfHost/tests/CLibrary.sh` checks all of this against the C# frog's library.

## What it prints

```text
first jump: 360 points
best jump: 150 cm, 10 cm high
medal: gold
FROGGY: 360 points
speed: 3 m/s
card of froggy: 2 jumps, best 360 points
score of a foul failed (status 2): JUMP_FOUL A jump cannot go backwards.
average of no jumps failed (status 2): FLET2002 Division by zero.
```

The card is a class instance held through an opaque handle: `scoring_Scorecard_new` makes it,
`scoring_Scorecard_add` and the `scoring_Scorecard_get_*` getters use it, `scoring_Scorecard_release` lets it go.
The last two lines are failures read back as a status, an error code and a message: a `throw Error(...)` in Froglet,
then a runtime error with the VM's own code.

## Sizes

On macOS arm64 with Apple clang 21 (2026-11-21): `libscoring.a` 45 176 bytes (43 200 stripped), `libscoring.dylib`
67 584 bytes (stripped as built), and the C caller linked statically 83 888 bytes stripped, against 16 816 for an
empty C program.
