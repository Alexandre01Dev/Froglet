# FrogCliSelfHost: `frog` written in Froglet

`src/Cli/` is the command line (`main.flet`, `Commands.flet`); `assemble.sh` (or `assemble.ps1`) lays out the tree
that compiles into `frog`: FletSelfHost's compiler, Ccmel's bytecode writer, FletLlvm's IR emitter under `Llvm/`, and
`Cli/`. Tests: `tests/*.sh`.

## Native builds while working: `--dev`

`frog build --native --dev` is the build to use while working, on a program or on the language itself (`frog run`
builds that way unless given `--release`). On x86-64 Windows the program itself is the same without `--dev`; elsewhere
that is a release build, every unit at `-O2`. The program behaves the same either way.

What `--dev` changes:

- Where clang makes the program (not on x86-64 Windows, see below), its units are compiled at `-O1`
  (`FROG_DEV_OPT=0|1|2` to choose another level). `-O0` halves clang's time on a cold build of the frog (47 s against 91
  s on the author's PC) but makes slower programs (the frog built so took 94 s to compile its own tree, the `-O1` ones
  77 to 84 s): rebuilding the frog, where the front end runs every time and two units compile, costs more than it saves.
- The build cache knows the compiler by a stamp of its sources (`Cli/BuildStamp.flet`, written by `assemble.sh`)
  instead of a SHA-256 of the executable.

What every native build does, `--dev` or not:

- On x86-64 Windows the program is written and linked without clang: `fletobj` (`Tools/FletLlvm/runtime/fletobj.c`,
  shipped compiled in `runtime/prebuilt/`, else compiled once per machine into the cache) makes the objects from the IR,
  all of them in one process (the frog's 258 units: 1.3 s against 266 s), and the `.exe`. The programs are as fast as
  clang `-O2`'s. A unit it refuses goes to clang (`--verbose` says which and why); `--clang` or `FROG_DEV_OPT` gives
  every unit to clang. On Linux, x86-64 and ARM64, `FROG_FLETOBJ=1` asks for its objects, not yet tried on a real
  machine (`HANDOVER-fast-native.md`).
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
- Where fletobj does not link, the link uses lld when it is installed beside clang (`lld-link.exe` on Windows, `ld.lld`
  elsewhere), else clang's default linker; on Windows with `/Brepro`, so that the same objects give the same program,
  byte for byte.

## Compact C libraries

Set `FROG_LIB_OPT=z` for a `build --lib` invocation to favor a smaller library. For example, on macOS or Linux run

```sh
FROG_LIB_OPT=z frog build --lib --shared scoring.flet -o build
```

The compiler passes `-Oz` to clang for the LLVM module, C wrappers and library runtime. The option applies to both
shared and static libraries and takes precedence over `--dev`. Other values leave the usual `-O2` or `--dev`'s `-O1` in
place. In every profile, the linker of macOS removes unreachable code from the shared library (`-Wl,-dead_strip`).
Native programs keep their own optimization settings.

The compact runtime has its own cache entry. Switching profiles in one output folder recompiles the LLVM module
with the requested flags. Repeating a compact build with the same inputs can reuse that module and runtime.
Check the size and speed of the resulting library on your own workload.

## Rebuilding the frog while working on the language

```sh
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev          # rebuild $OUT/frog-next with $OUT/frog
OUT=~/build/frog-selfhost Tools/FrogCliSelfHost/selfcompile.sh --dev --fixed-point
```

`FROG` names another compiler; `--bootstrap` makes the first one from the C# frog. A release frog: the same without
`--dev`.

## Checking a native release

From the repository root, use a working self-hosted compiler and a dedicated output folder:

```sh
FROG=/path/to/frog OUT="$HOME/build/frog-release" Tools/FrogCliSelfHost/selfcompile.sh --verify-release
```

This command rebuilds `frog-next` without the build cache. Both compilers must produce the same bytecode for the
assembled compiler sources. The new executable then runs the tests for counted calls, list transfers, paired matrix
products, record ownership, checked vector additions, integer loops, native module emission and the two build caches.
Each suite has a fresh directory under `OUT/release-check.*`. A failed comparison or suite stops the command with a
nonzero status. The command does not publish artifacts.

Run this check on the target machine before distributing the native compiler. It needs Bash, Python 3, the native
toolchain and GNU coreutils on `PATH`. `--dev` is incompatible with `--verify-release`. The optimization tests check
the emitted code and observable behavior; timing measurements are separate.
