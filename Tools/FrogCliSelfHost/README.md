# FrogCliSelfHost: `frog` written in Froglet

`src/Cli/` is the command line (`main.flet`, `Commands.flet`); `assemble.sh` (or `assemble.ps1`) lays out the tree
that compiles into `frog`: FletSelfHost's compiler, Ccmel's bytecode writer, FletLlvm's IR emitter under `Llvm/`, and
`Cli/`. Tests: `tests/*.sh`.

## Native builds while working: `--dev`

`frog build --native --dev` is the build to use while working, on a program or on the language itself (`frog run`
builds that way unless given `--release`). Without `--dev` it is a release build: every unit at `-O2`, clang's
default linker; the program behaves the same either way.

What `--dev` changes:

- The program's own LLVM units are compiled at `-O1` (`FROG_DEV_OPT=0|1|2` to choose another level).
- The runtime objects are the release ones (`-O2`): compiled once per machine, kept in the cache under a name made
  from their sources, flags and clang, shared by `--dev` and release builds and by every frog with the same runtime;
  compiled again by themselves when a runtime source changes.
- The link uses lld when it is installed beside clang (`lld-link.exe` on Windows, `ld.lld` elsewhere), else clang's
  default linker.
- The build cache knows the compiler by a stamp of its sources (`Cli/BuildStamp.flet`, written by `assemble.sh`)
  instead of a SHA-256 of the executable.

What every native build does, `--dev` or not:

- The module the front end compiled goes to the LLVM back end in memory (`Cli/NativeModule.flet`); the bytecode file
  is written only by `build --bytecode`, or beside the units with `FROG_KEEP_BYTECODE=1`.
- A large program (more than 128 functions) is cut into LLVM units by a hash of each function's name (about 16
  functions a unit, `--chunks`), each unit reading the module's tables through its own table of indices: adding,
  removing or changing a function recompiles its own unit and the initialization unit only.
- A unit whose key (what its IR is written from, and the emitter's identity) is unchanged is reused without writing
  its IR; its object is checked against the SHA-256 recorded when it was compiled.
- On Windows the units compile `FROG_JOBS` at a time (default: one a processor; `FROG_STEP_JOBS` makes groups, each
  its own process), with the environment of `vcvars64.bat` captured once in the cache.

## Rebuilding the frog while working on the language

```sh
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev          # rebuild $OUT/frog-next with $OUT/frog
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev --fixed-point
```

`FROG` names another compiler; `--bootstrap` makes the first one from the C# frog. A release frog: the same without
`--dev`.
