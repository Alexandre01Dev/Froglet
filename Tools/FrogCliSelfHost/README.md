# FrogCliSelfHost: `frog` written in Froglet

`src/Cli/` is the command line (`main.flet`, `Commands.flet`); `assemble.sh` (or `assemble.ps1`) lays out the tree
that compiles into `frog`: FletSelfHost's compiler, Ccmel's bytecode writer, FletLlvm's IR emitter under `Llvm/`, and
`Cli/`. Tests: `tests/*.sh`.

## Native builds while working: `--dev`

`frog build --native --dev` is the build to use while working, on a program or on the language itself (`frog run`
builds that way unless given `--release`). Without `--dev` it is a release build: every unit at `-O2`; the
program behaves the same either way.

What `--dev` changes:

- On x86-64 Windows, clang does not compile the program's own LLVM units: `fletobj`
  (`Tools/FletLlvm/runtime/fletobj.c`, compiled once per machine into the cache) writes their objects from the IR, all
  of them in one process (the frog's 258 units: 1 s against 266 s). The programs are 5 to 10 % slower than `-O1`
  ones. A unit it refuses goes to clang (`--verbose` says which and why). `FROG_DEV_OPT` set gives every unit to
  clang.
- Elsewhere they are compiled at `-O1` (`FROG_DEV_OPT=0|1|2` to choose another level). `-O0` halves
  clang's time on a cold build of the frog (47 s against 91 s on the author's PC) but makes slower programs (the frog
  built so took 94 s to compile its own tree, the `-O1` ones 77 to 84 s): rebuilding the frog, where the front end
  runs every time and two units compile, costs more than it saves.
- The build cache knows the compiler by a stamp of its sources (`Cli/BuildStamp.flet`, written by `assemble.sh`)
  instead of a SHA-256 of the executable.

What every native build does, `--dev` or not:

- The module the front end compiled goes to the LLVM back end in memory (`Cli/NativeModule.flet`); the bytecode file
  is written only by `build --bytecode`, or beside the units with `FROG_KEEP_BYTECODE=1`.
- A large program (more than 128 functions) is cut into LLVM units by a hash of each function's name (about 16
  functions a unit, `--chunks`), each unit reading the module's tables through its own table of indices: adding,
  removing or changing a function recompiles its own unit and the initialization unit only.
- The IR of a large program (8,000 instructions to write or more) is written on several threads, `FROG_JOBS` of them,
  16 at most (`writeIr` in `NativeToolchain.flet`, `Tools/FletLlvm/Ir/UnitShares.flet`); the same text as on one.
- A unit whose key (what its IR is written from, and the emitter's identity) is unchanged is reused without writing
  its IR; its object is checked against the SHA-256 recorded when it was compiled.
- The runtime objects (`-O2`) are compiled once per machine, kept in the cache under a name made from their sources,
  flags and clang, shared by `--dev` and release builds and by every frog with the same runtime; compiled again by
  themselves when a runtime source changes.
- The units compile at once, the largest first, as many as the machine has processors and free memory for (each
  compile's memory estimated from the length of its IR, 512 MB kept free); `FROG_JOBS` sets the number instead.
  On Windows `FROG_STEP_JOBS` makes groups, each its own process, and the environment of `vcvars64.bat` is captured
  once in the cache.
- On Windows, `-o <path>` without an extension writes `<path>.exe` (the output line says so): Windows starts a
  program only by its extension.
- The link uses lld when it is installed beside clang (`lld-link.exe` on Windows, `ld.lld` elsewhere), else clang's
  default linker; on Windows with `/Brepro`, so that the same objects give the same program, byte for byte.

## Rebuilding the frog while working on the language

```sh
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev          # rebuild $OUT/frog-next with $OUT/frog
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev --fixed-point
```

`FROG` names another compiler; `--bootstrap` makes the first one from the C# frog. A release frog: the same without
`--dev`.
