# Compile times: Froglet's three tiers against Rust, C#, Go and C

Work in progress: the scripts are written, but no measurement has been run with them yet.

| File | What it does |
|---|---|
| `CompileTimesCommand.cs` | `FrogletBenchmarks compile-times --entry f.flet [--iterations 10] [--c-out dir] [--phases-first]`: times the Froglet compiler inside one process and prints one JSON object per iteration. It gives the whole compile (`vmCompileMs`, which is `FletCompilation.Compile`) and a phase-by-phase replica of it: parse the entry, set up, lower the entry, read and parse the imports, type-check and emit bytecode (one fused pass), run the analyzers. It also gives the IL tier (`ilMs`: typed lowering and IL emission, without the JIT, which runs lazily) and the C backend (`cEmitMs`). Iteration 0 runs with the JIT cold; later iterations are warm, which is what the language server pays. The replica is skipped for projects with packages or several platforms. |
| `generate.py` | `generate.py out --modules N --functions K` writes the same program in Froglet, Rust (one crate), C# (one csproj), Go (one package per module) and C (one .c/.h per module, with a Makefile). `run-all.sh` uses three sizes: 5×10 (about 1k lines), 25×20 (about 10k) and 200×25 (about 100k). |
| `count_lines.py` | Counts lines the same way for every language: lines that are neither blank nor a comment alone. |
| `measure.py` | Times whole processes (wall time, and CPU time of the process and its children) and appends JSON rows to `results.jsonl`. Its modes: `gen`, `froglet`, `rustc`, `cc`, `go`, `startup`. It covers cold builds, a warm C# build server, and an incremental build: a one-line edit (`7 + 1)` ↔ `7 + 2)` in module 1's leaf function). |
| `run-all.sh` | Runs every stage: startup, the 13 suite kernels that have a Rust counterpart (from the unmerged `perf/bench-rust` branch), the real projects (hello, ecs, paged_list's tests with their dependencies through `Packages/run-tests.sh`), then the small, medium and large generated programs. |
| `summarize.py` | Turns `results.jsonl` into Markdown tables: medians with their ranges, the load, and the in-process phases. |
| `go-kernels/` | Go ports of `calls`, `sort` and `map-int`. They print the same checksums as the Froglet kernels at 1000 iterations. |

## Running (Linux, as written)

```bash
dotnet build -c Release Tools/FrogletBenchmarks/FrogletBenchmarks.csproj -o ~/build/compile-times/bench
dotnet publish Tools/FrogCli/FrogCli.csproj -c Release -r linux-x64 -p:SkipNativeEngineBuild=true -o ~/build/compile-times/frog-publish
Tools/FrogletBenchmarks/CompileTimes/run-all.sh            # STAGES="small medium" RUNS=5 LANGS=froglet,rust to narrow it
python3 Tools/FrogletBenchmarks/CompileTimes/summarize.py ~/build/compile-times/results.jsonl
```

## Linux-only parts to port for Windows

- `measure.py` gets CPU time and peak RSS from `os.wait4`, which Windows lacks; use `psutil`, or report wall time only. It reads the load from `/proc/loadavg`, which has no Windows equivalent.
- The default paths are Linux ones: `~/build/compile-times`, `~/opt/go1.27.4/bin/go`, `frog-publish/frog` and `bench/FrogletBenchmarks` (on Windows, `frog.exe` and `FrogletBenchmarks.exe`). The environment variables `FROG`, `BENCH`, `GO`, `CARGO`, `RUSTC`, `DOTNET`, `CC` and `COMPILE_TIMES_BUILD` override them.
- C defaults to `CC=clang`, which is frog's first choice. Without clang, set `CC` to gcc (MinGW). `FROGLET_CC` is set from `CC`, so frog and the C measurements use the same compiler. The C project builds with `make`, which on Windows means MinGW's `mingw32-make`. `-o /dev/null` becomes `os.devnull`, which is `nul` there.
- `run-all.sh` is bash, and it calls `~/src/frog-work/bin/work queue` only to log the load (that call fails silently elsewhere). `Packages/run-tests.sh` is bash too.
- The Rust kernels come from `git show perf/bench-rust:…`, a local branch on the VM. Set `RUST_KERNELS_REF`, or skip the `kernels` stage.
- The Go version in `go.mod` is `go 1.27`; with Go 1.26 it must say `go 1.26`, in `generate.py` and in `go-kernels/*/go.mod`.
- The C# warm scenario relies on dotnet's own build servers, which `dotnet build` keeps by default. Nothing shuts them down.
