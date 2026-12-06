# Compile times: Froglet's three tiers against Rust, C#, Go and C

First run: on Windows, `Tools/FrogletBenchmarks/Reports/compile-times-2026-12-05-windows.md`. The Linux path below
is as written and still unrun.

| File | What it does |
|---|---|
| `CompileTimesCommand.cs` | `FrogletBenchmarks compile-times --entry f.flet [--iterations 10] [--c-out dir] [--phases-first]`: times the Froglet compiler inside one process and prints one JSON object per iteration. It gives the whole compile (`vmCompileMs`, which is `FletCompilation.Compile`) and a phase-by-phase replica of it: parse the entry, set up, lower the entry, read and parse the imports, type-check and emit bytecode (one fused pass), run the analyzers. It also gives the IL tier (`ilMs`: typed lowering and IL emission, without the JIT, which runs lazily) and the C backend (`cEmitMs`). Iteration 0 runs with the JIT cold; later iterations are warm, which is what the language server pays. The replica is skipped for projects with packages or several platforms. |
| `generate.py` | `generate.py out --modules N --functions K` writes the same program in Froglet, Rust (one crate), C# (one csproj), Go (one package per module) and C (one .c/.h per module, with a Makefile). `run-all.sh` uses three sizes: 5×10 (about 1k lines), 25×20 (about 10k) and 200×25 (about 100k). |
| `count_lines.py` | Counts lines the same way for every language: lines that are neither blank nor a comment alone. |
| `measure.py` | Times whole processes (wall time, and CPU time of the process and its children) and appends JSON rows to `results.jsonl`. Its modes: `gen`, `froglet`, `rustc`, `cc`, `go`, `startup`. It covers cold builds, a warm C# build server, and an incremental build: a one-line edit in module 1's leaf function (`7 + 1)`, then `7 + 2)`, `7 + 3)`…, never a text seen before, so no content-addressed cache can answer it). |
| `run-all.sh` | Runs every stage: startup, the 13 suite kernels that have a Rust counterpart (from the unmerged `perf/bench-rust` branch), the real projects (hello, ecs, paged_list's tests with their dependencies through `Packages/run-tests.sh`), then the small, medium and large generated programs. |
| `profile.sh` | The report's second pass, after run-all.sh: the in-process phases with the runtime's counters (JIT time, allocations, collections), the C compiler on the emitted C (with a main), and frog check with a ReadyToRun frog. |
| `measure.py variants` | Several frog builds (or one under other `DOTNET_*` settings: `name=path\|VAR=value`) on the same inputs, interleaved round by round so a passing load falls on all of them. |
| `summarize.py` | Turns `results.jsonl` into Markdown tables: medians with their ranges, the load, and the in-process phases. |
| `go-kernels/` | Go ports of `calls`, `sort` and `map-int`. They print the same checksums as the Froglet kernels at 1000 iterations. |
| `SelfHostPhasesCommand.cs` | `FrogletBenchmarks selfhost-phases --list files.txt --phase lex\|parse\|compile [--warmups 2] [--runs 5]`: the C# compiler's side of the self-hosted compiler's timing, in this process, on the work the parity tests compare (Tools/FletSelfHost/COMPARISON.md). One JSON line per round. Also `--write-surface`, `--write-literals`, `--sample` (a seeded draw of a list's lines), `--describe` and `--summarize`, which selfhost-times.sh calls. |
| `selfhost-times.sh` | The C# compiler against the self-hosted one (Tools/FletSelfHost, which times itself in Bench.flet under `frog run`), phase by phase (lex, parse, compile), on the repository's .flet files and the C# tests' string literals; medians of the timed rounds, warm-up apart, machine, load and commit recorded. One command, on Linux or Git Bash: `Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh` stays under 5 minutes, builds included (a seeded sample of 40 files and 300 literals, 1 + 3 rounds, the VM tier, a hard 300-second limit after which it summarizes what it has, marked partial; 2 minutes on the reference PC). `--full` takes the whole corpora and every tier, about an hour: only when asked. Results in `$OUT` (default `~/build/selfhost-times`); `PHASES`, `TIERS`, `CORPORA`, `WARMUPS`, `RUNS`, `SAMPLE_REPO`, `SAMPLE_LITERALS`, `SEED`, `BUDGET` adjust it. |

## Running (Linux, as written)

```bash
dotnet build -c Release Tools/FrogletBenchmarks/FrogletBenchmarks.csproj -o ~/build/compile-times/bench
dotnet publish Tools/FrogCli/FrogCli.csproj -c Release -r linux-x64 -p:SkipNativeEngineBuild=true -o ~/build/compile-times/frog-publish
Tools/FrogletBenchmarks/CompileTimes/run-all.sh            # STAGES="small medium" RUNS=5 LANGS=froglet,rust to narrow it
python3 Tools/FrogletBenchmarks/CompileTimes/summarize.py ~/build/compile-times/results.jsonl
```

## Running on Windows

Under Git Bash, with the tools of the reference PC (MinGW gcc 13.1 from CLion, Go 1.26, Rust 1.99, .NET 10, Python 3.14
through `py -3`). Everything runs hidden: measure.py starts every process with `CREATE_NO_WINDOW`.

```bash
B=C:/lf-build/compile-times-out
dotnet build -c Release Tools/FrogletBenchmarks/FrogletBenchmarks.csproj -o $B/bench
dotnet publish Tools/FrogCli/FrogCli.csproj -c Release -r win-x64 -p:SkipNativeEngineBuild=true -o $B/frog-publish
# optional, for the start-up comparison: the same with -p:PublishReadyToRun=true -o $B/frog-r2r
export COMPILE_TIMES_BUILD=$B CC=C:/Users/Alexandre/AppData/Local/Programs/CLion/bin/mingw/bin/gcc.exe
export PATH="/c/Users/Alexandre/AppData/Local/Programs/CLion/bin/mingw/bin:$PATH"   # mingw32-make, gcc's helpers
export GO="C:/Program Files/Go/bin/go.exe"
Tools/FrogletBenchmarks/CompileTimes/run-all.sh
py -3 Tools/FrogletBenchmarks/CompileTimes/summarize.py $B/results.jsonl > tables.md
```

What differs from Linux, all in the scripts:

- measure.py runs each command in a Win32 job object: CPU time is the job's user + kernel time (the whole process
  tree), memory is the largest peak *committed* private memory of one process of the tree (not RSS), and the load is
  the number of cores the rest of the machine kept busy during the sample (`GetSystemTimes` minus the job's own time).
- run-all.sh gives `python3` a shim to `py -3` (the Store stub answers `python3` otherwise; Packages/run-tests.sh
  needs it), defaults FROG and BENCH to the `.exe` files and MAKE to `mingw32-make`. The C project's clean step is
  done in Python (the Makefile's `rm` needs a POSIX shell).
- generate.py writes LF line endings, and the edit keeps them.
- The Rust kernels (`perf/bench-rust`) are not on the forge: the kernels stage skips Rust silently.
- `COMPILE_TIMES_ITERATIONS` sets the compilations per in-process run (10); run-all.sh uses 5 for the large program
  (`LARGE_ITERATIONS`).
- The in-process command also prints, per phase, the JIT time (`System.Runtime.JitInfo`), the bytes allocated and the
  collections (`…JitMs`, `…AllocMB`, `…Gcs`), and `processStartToMainMs` (runtime start-up before Main).

## Linux-only parts that were ported for Windows (history)

- `measure.py` gets CPU time and peak RSS from `os.wait4`, which Windows lacks; use `psutil`, or report wall time only. It reads the load from `/proc/loadavg`, which has no Windows equivalent.
- The default paths are Linux ones: `~/build/compile-times`, `~/opt/go1.27.4/bin/go`, `frog-publish/frog` and `bench/FrogletBenchmarks` (on Windows, `frog.exe` and `FrogletBenchmarks.exe`). The environment variables `FROG`, `BENCH`, `GO`, `CARGO`, `RUSTC`, `DOTNET`, `CC` and `COMPILE_TIMES_BUILD` override them.
- C defaults to `CC=clang`, which is frog's first choice. Without clang, set `CC` to gcc (MinGW). `FROGLET_CC` is set from `CC`, so frog and the C measurements use the same compiler. The C project builds with `make`, which on Windows means MinGW's `mingw32-make`. `-o /dev/null` becomes `os.devnull`, which is `nul` there.
- `run-all.sh` is bash, and it calls `~/src/frog-work/bin/work queue` only to log the load (that call fails silently elsewhere). `Packages/run-tests.sh` is bash too.
- The Rust kernels come from `git show perf/bench-rust:…`, a local branch on the VM. Set `RUST_KERNELS_REF`, or skip the `kernels` stage.
- The Go version in `go.mod` is `go 1.27`; with Go 1.26 it must say `go 1.26`, in `generate.py` and in `go-kernels/*/go.mod`.
- The C# warm scenario relies on dotnet's own build servers, which `dotnet build` keeps by default. Nothing shuts them down.
