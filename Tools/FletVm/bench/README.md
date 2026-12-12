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

## Driver variables

| Variable | Effect |
|---|---|
| `FLETVM_FILE` | the `.fletbc` to run |
| `FLETVM_REPEAT` | runs in one process; each prints `#fletvm-time <ms>` |
| `FLETVM_OPSTATS=1` | after the run, `#fletvm-opstats <op> <count>`: the instructions the general loop ran, and how often it entered the superinstruction loop (`fast-entries`) |

## Profiling

perf is not available on the agents machine; gprof is. Build the C that `frog run --native` left in
`~/.frog/cache/native/<hash>/` again with `gcc -O2 -pg`, run one program, then `gprof -b -p`. gprof's attribution
across the 17 C units is approximate: check a surprising row against the call counts.

Run benches on an idle machine, and compare two builds by alternating them, not one after the other.
