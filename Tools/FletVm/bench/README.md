# FletVm speed bench

Times FletVm, compiled natively (`frog run --native`), against the C# virtual machine on the same `.fletbc` bytes.
Only the execution is timed: each side loads the program once, runs it `repeats` times in one process and drops the
first two runs as warm-ups. Medians are compared.

## Programs

`prepare.sh <folder>` writes one program per kernel of `Tools/FrogletBenchmarks/Suite/Kernels`, at the suite's
iteration count (`KernelCatalog.cs`), plus `mixed.flet` (fib, sieve, Map updates, objects, closures).

## Steps

```bash
bash Tools/FletVm/bench/prepare.sh ~/fvm/programs
# Compiles each program to .fletbc, writes .expected (the C# machine's output) and .csvm.txt (its times):
FLETVM_BENCH_DIR=~/fvm/programs dotnet test Tests/Froglet.Tests -c Release \
    --filter "FullyQualifiedName~TimesTheCSharpMachine"
# Builds FletVm natively; the binary path is printed by frog:
cd Tools/FletVm && frog run --native main.flet
bash Tools/FletVm/bench/run.sh <fletvm binary> ~/fvm/programs 7
```

`run.sh` prints one row a program (medians in ms, then FletVm/C#: below 1 is faster) and the geometric mean.
`FLETVM_BENCH_ONLY` and `FLETVM_BENCH_SKIP` take a regex of program names.

`parity.sh <fletvm binary> <corpus folder>` runs the corpus natively and compares each output with the C# machine's.

The native binary loads `libfletvm_tier` (`Host/native/fletvm_tier.c`) from `Tools/FletVm/.frog/native/_project/fletvm_tier`:
on Linux the binary carries that folder as its run path; on Windows a binary started by hand needs it on `PATH`.
Run the bench with `FLETVM_TIER=off`, then `eager` twice: the first builds every program's tier, the second
measures with the cache warm.

`calls.sh <frog> <work folder> <runners>` times what a host written in C pays: one call into bytecode and one into a
native library, and a loop in each ([embed-machine.md](../../../Docs/froglet/embed-machine.md)).

## Driver variables

| Variable | Effect |
|---|---|
| `FLETVM_FILE` | the `.fletbc` to run |
| `FLETVM_REPEAT` | runs in one process; each prints `#fletvm-time <ms>` |
| `FLETVM_OPSTATS=1` | after the run, `#fletvm-opstats <op> <count>`: the instructions the general loop ran, and how often it entered the superinstruction loop (`fast-entries`) |
| `FLETVM_TYPED` | the register code of `Runtime/TypedProgram.flet`: `1` (default) where it beats `executeFast`, `0` off, `2` every function it can translate; `FLETVM_OPSTATS` adds `typed-entries` and how many functions it translated |
| `FLETVM_TIER` | the native tier (Docs/froglet/tiered-loading.md): `auto` (default) builds it in the background and switches when it is ready, `eager` waits for it before running, `off` runs everything on the machine |
| `FLETVM_FROG` | the command that runs frog for `frog tier` (default `frog`; on the agents machine `dotnet <path>/frog.dll`) |
| `FLETVM_TIER_CACHE` | where built tiers are kept, one folder a module (default `~/.frog/cache/native-tier`) |
| `FLETVM_TIER_VERBOSE=1` | writes `#fletvm-tier ...` to the standard error: what was built, what was refused and why, when the switch happened and how long the build took, a stale build stopped |

## Profiling

perf is not available on the agents machine; gprof is. Build the C that `frog run --native` left in
`~/.frog/cache/native/<hash>/` again with `gcc -O2 -pg`, run one program, then `gprof -b -p`. gprof's attribution
across the 17 C units is approximate: check a surprising row against the call counts.

Run benches on an idle machine, and compare two builds by alternating them, not one after the other.
