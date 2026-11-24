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
