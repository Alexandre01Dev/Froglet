# Compile times: Froglet (VM, IL, native C) against Rust, C#, Go and C — Windows, 2026-12-05

All figures here are **Windows figures**, taken on the user's PC while they worked on it. They are not comparable with
the Linux VM's figures (another OS, another CPU, gcc instead of clang, a different memory measure). Every number is the
median of 5 runs (3 processes for the in-process breakdown), with the range (min–max) beside it.

## In short

For the same generated program (one module per file, an import chain, ~92 000 code lines in every language):

| | from scratch | after a one-line edit |
|---|---|---|
| **Froglet `frog check`** (the VM tier's whole compile) | **5.6 s** | **5.4 s** (no incremental compilation) |
| Froglet `frog run --il` (compile + IL + .NET JIT) | 18.4 s | — |
| Froglet `frog run --native` (compile + C + gcc -O2) | **267 s** | **269 s** (whole program again) |
| Rust `cargo build` (debug) | 7.9 s | 2.75 s |
| Rust `cargo build --release` | 16.6 s | 16.0 s |
| C# `dotnet build -c Release` | 5.6 s | 3.1 s |
| Go `go build` | 9.3 s | 1.2 s |
| C `make -j16` -O0 / -O2 (gcc 13.1) | 4.4 s / 6.0 s | 0.55 s |

- **Small and medium programs: Froglet's VM tier is as fast as the fastest, C apart.** At ~1 000 lines `frog check`
  answers in 0.48 s (Go 0.48 s, Rust debug 0.58 s, C# 3.3 s, C -O0 0.30 s); at ~9 000 lines in 0.96 s (Rust debug
  1.27 s, Go 1.42 s, C# 3.6 s, C 0.71 s at -O0 and 0.93 s at -O2 with 16 jobs). Real projects check in 0.4–0.8 s (hello 0.40 s, ecs 0.59 s, paged_list with its four dependencies, the
  largest Froglet project in the repository at ~2 700 lines, 0.79 s).
- **What stops it scaling is that nothing is incremental.** After a one-line edit, Rust, C#, Go and C rebuild in
  0.5–3 s at 92k lines; Froglet does the whole program again (5.4 s), and the time grows faster than the code
  (type-check 131 ms → 2.44 s, ×18.6 for ×10 lines, warm).
- **The native tier is the outlier**: 4.2 s / 24.5 s / 267 s for 1k / 9k / 92k lines. ~90 % of it is gcc -O2 on one
  translation unit 7.8 times longer than the Froglet source (715 635 lines of C at 92k), on one core. Even a cache hit
  costs 13 s at 92k lines, because the cache key is a hash of the emitted C, which has to be produced first.
- **A fresh process pays 2–4× the warm compile** (JIT of the compiler, unoptimised tier-0 code): 709 ms instead of
  176 ms at 9k lines. frog has no resident mode; the language server is the only warm user, and it recompiles the whole
  program on every edit too. Publishing frog ReadyToRun *and uncompressed* (measured, not adopted) divides `frog check`
  by 2–2.5 on small projects (paged_list 867 → 356 ms) for a 114 MB binary instead of 42 MB.

## Conditions

- PC: AMD Ryzen 7 5700X3D (8 cores, 16 threads), 32 GB, NVMe SSD (WD_BLACK SN850X), Windows 11 Pro build 26300,
  Microsoft Defender real-time protection on (it scans every file a compiler writes; not changed).
- Tools: frog from froglet `bench/compile-times` (base 85159c8, main ffe6f48), published `win-x64` single-file as
  publish.sh does (`-p:SkipNativeEngineBuild=true`: self-contained, compressed, no ReadyToRun); .NET SDK 10.0.102;
  cargo/rustc 1.99.1; Go 1.26.0; MinGW gcc 13.1.0 (the one bundled with CLion; no clang on this PC), used by frog
  through `FROGLET_CC` and by the C builds; mingw32-make; Python 3.14.
- **The machine was busy**: the user worked on it throughout the measurements (18:58–22:40), and from 21:29 to
  22:29 another program of theirs kept up to all 16 threads busy (the large program's gcc -O2 runs and the variants
  table fell partly in it; both say so). measure.py records for every sample how
  many cores the rest of the machine kept busy during it: median 1.8–3.3 cores of 16 per input, peaks 9.4–12.8
  (single samples, visible in the ranges). The heavy runs ran one at a time, at normal priority, with no window.
- Line counts: `count_lines.py`, the same rule for every language (non-blank lines that are not a comment alone).

| input | Froglet | Rust | C# | Go | C |
|---|---|---|---|---|---|
| gen-small (5 modules × 10 functions) | 953 | 969 | 1 234 | 977 | 1 006 |
| gen-medium (25 × 20) | 9 253 | 9 329 | 11 884 | 9 357 | 9 506 |
| gen-large (200 × 25) | 92 003 | 92 604 | 118 009 | 92 807 | 94 006 |
| hello / ecs / paged_list_test + 4 packages | 15 / 440 / ~2 700 | | | | |

## Method

`Tools/FrogletBenchmarks/CompileTimes/` (README). One stage at a time, `RUNS=5`:

- **Cold** = a fresh process and no build output: `frog check main.flet`; `frog run main.flet --vm|--il|--native`
  (the native cache under `FROG_HOME/cache/native` deleted first); `cargo build [--release]` with its target folder
  deleted; `dotnet build -c Release -nodeReuse:false -p:UseSharedCompilation=false` with bin/obj deleted; `go build`
  with a Go cache holding only the standard library (as Rust's and C#'s are pre-built); `mingw32-make -j16` after a
  clean.
- **Warm** = a resident compiler. Froglet: none in frog; the in-process figures (iterations 2 and later of one
  process) are what the language server pays. C#: the MSBuild nodes and the VBCSCompiler server dotnet keeps, bin/obj
  deleted. Rust, Go, C: none.
- **Incremental** = one line of module 1 changed (`7 + N)` → `7 + N+1)` in its leaf function, a constant never seen
  before), then the same build command.
- **Native split**: gcc alone on what the C backend emits, `program.c` (with a `main` like frog's) and the runtime
  `froglet-rt.c`, at -O0 and -O2 (`-c`, no link); the Froglet part is the in-process C emission.
- **In-process breakdown**: `FrogletBenchmarks compile-times`, a phase-by-phase replica of `FletCompilation.Compile`
  checked to produce the same bytecode, plus the IL tier and the C backend, with the runtime's own counters per
  phase: JIT time (`System.Runtime.JitInfo`), bytes allocated, collections. No external profiler was available
  (dotnet-trace absent, WPR needs administrator rights); the counters need none.
- Windows specifics (all in the harness): each sample runs in a Win32 job object, which gives the CPU time of the whole
  process tree; memory is the largest peak *committed private memory* of one process of the tree (not RSS); the load
  is `GetSystemTimes` over the sample minus the job's own CPU time.

## Results

### Start-up alone

| command | wall |
|---|---|
| `frog --version` (single-file, compressed, JIT) | 134 ms (129–142) |
| `frog check empty.flet` | 280 ms (272–295) |
| `dotnet --version` | 140 ms |
| `rustc --version` / `go version` | 54 ms / 54 ms |
| .NET runtime start before `Main` (FrogletBenchmarks, framework-dependent) | 57 ms |

So `frog check` on any project starts at ~0.28 s: runtime start, decompressing the single file, JIT of the compiler
and the host setup for an empty program.

How the published binary is built changes that a lot. Seven variants of `frog check`, interleaved (each round runs
every variant once on each input, so they share the load: here 5–7 other cores busy, peaks 15, hence the default's
figures 10–15 % above the main run's):

| frog build | empty file | paged_list (~2.7k) | gen-small (1k) | gen-medium (9k) | gen-large (92k) | size |
|---|---|---|---|---|---|---|
| as published today (single file, compressed, JIT) | 328 ms (302–409) | 867 ms (828–1077) | 526 ms (506–653) | 1.11 s (0.99–1.66) | 6.23 s (5.58–9.45) | 42 MB |
| ReadyToRun, compressed | 341 ms (333–384) | 582 ms (531–821) | 401 ms (386–568) | 794 ms (768–879) | 5.70 s (5.33–7.03) | 55 MB |
| uncompressed | 258 ms (249–367) | 794 ms (757–908) | 496 ms (452–629) | 999 ms (928–1243) | 6.24 s (5.41–9.66) | 84 MB |
| **ReadyToRun, uncompressed** | **160 ms (145–454)** | **356 ms (334–415)** | **208 ms (196–279)** | **661 ms (622–808)** | **5.25 s (5.05–6.62)** | 114 MB |
| as published, `DOTNET_gcServer=1` | 326 ms | 875 ms | 538 ms | 1.18 s | 5.57 s (5.22–7.70) | |
| as published, `DOTNET_GCgen0size=256 MB` | 324 ms | 865 ms | 513 ms | 1.17 s | 6.39 s | |
| as published, `DOTNET_TieredCompilation=0` | 553 ms | 1.73 s | 1.13 s | 1.43 s | 6.74 s | |

ReadyToRun (the compiler's code precompiled in the binary) removes most of the JIT, but only pays off uncompressed:
compressed, the bigger file costs more to inflate than the JIT it saves on an empty program. ReadyToRun and
uncompressed together divide `frog check` by 2–2.5 on real projects and small programs, cut it by 40 % at 9k lines and
16 % at 92k, for a binary 2.7× larger.

### Generated programs, whole processes

| | gen-small (953 lines) | gen-medium (9 253) | gen-large (92 003) |
|---|---|---|---|
| Froglet `frog check`, cold | 475 ms (464–493) | 963 ms (960–1491) | 5.60 s (5.41–6.22) |
| Froglet `frog check`, after one edit | 500 ms (484–509) | 979 ms (964–989) | 5.42 s (5.22–5.71) |
| Froglet `frog run --vm` | 530 ms | 1.07 s | 5.96 s |
| Froglet `frog run --il` | 717 ms | 2.16 s | 18.40 s (17.10–19.11) |
| Froglet `frog run --native`, cold | 4.21 s (4.17–4.26) | 24.50 s (23.17–25.29) | 266.7 s (255.0–298.2) |
| Froglet `frog run --native`, cache hit | 827 ms | 2.41 s | 13.14 s (12.95–14.34) |
| Froglet `frog run --native`, after one edit | 4.24 s | 24.76 s | 269.4 s (239.4–280.2) |
| Rust cargo debug, cold | 580 ms | 1.27 s | 7.94 s (7.82–9.88) |
| Rust cargo debug, after one edit | 523 ms | 719 ms | 2.75 s (2.67–2.79) |
| Rust cargo release, cold | 728 ms | 2.08 s | 16.60 s (16.42–16.83) |
| Rust cargo release, after one edit | 568 ms | 1.91 s | 16.02 s (15.95–16.23) |
| C# dotnet build, cold | 3.27 s | 3.60 s | 5.55 s (5.39–5.59) |
| C# dotnet build, warm build server | 1.42 s | 1.64 s | 3.33 s |
| C# dotnet build, after one edit | 1.26 s | 1.49 s | 3.08 s (3.06–3.21) |
| Go go build, cold | 484 ms | 1.42 s | 9.29 s (9.11–13.94) |
| Go go build, after one edit | 681 ms | 732 ms | 1.18 s (1.13–1.26) |
| C make -j16 -O0, cold | 304 ms | 710 ms | 4.38 s (4.34–4.89) |
| C make -j16 -O2, cold | 316 ms | 932 ms | 6.04 s (5.67–6.32) |
| C make, after one edit (-O0 / -O2) | 158 / 154 ms | 198 / 208 ms | 548 / 541 ms |

CPU time tells how much of the machine each build uses: at 92k lines Rust release spends 128 s of CPU in 16.6 s of wall
time, C -O2 47 s in 6.0 s, C# 24.5 s in 5.6 s, Go 14.8 s in 9.3 s; Froglet's check is single-threaded (6.7 s CPU in
5.6 s) and its native build too (262 s CPU in 267 s). Peak memory (largest process): `frog check` 209 MB, `frog run
--native` 4.25 GB (gcc -O2's cc1 on the 715k-line unit), rustc 590 MB, C# 540 MB.

### Real Froglet projects

| project | `frog check` | `run --vm` | `run --il` | `run --native` cold |
|---|---|---|---|---|
| Examples/Froglet/hello.flet (15 lines) | 403 ms (390–423) | 425 ms | 487 ms | refused: FLETC1511 (a `ref` to a global) |
| Examples/Froglet/ecs (440 lines) | 594 ms (589–602) | — | — | — |
| Packages/paged_list test + byte_buffer, lz4_block, block_storage, append_log (~2 700 lines, installed from a private folder registry by Packages/run-tests.sh) | 787 ms (776–798) | — | — | — |

No larger Froglet project exists in the repository (the other packages are 220–1 600 lines). The 13 suite kernels
(30–100 lines each) check in 360–451 ms, the same as an empty file plus 80–170 ms.

### Native tier: Froglet part against gcc

| | gen-small | gen-medium | gen-large |
|---|---|---|---|
| emitted C, program.c | 7 425 lines | 71 985 lines | 715 635 lines |
| C emission, in process (cold / warm) | 184 / 105 ms | 1.30 s / 602 ms | 7.40 / 5.99 s |
| gcc -O0 program.c | 1.18 s (1.16–1.20) | 8.74 s (8.59–8.86) | 122 s (112–146) |
| gcc -O2 program.c | 2.13 s (2.05–2.20) | 19.3 s (18.6–20.3) | 313 s (287–460)* |
| gcc -O0 / -O2 froglet-rt.c (2 036 lines + 9 435 header lines) | 0.90 / 1.20 s | 0.89 / 1.18 s | 0.92 / 1.30 s |
| `frog run --native` cold | 4.21 s | 24.50 s | 266.7 s |

\* The five gcc -O2 runs on gen-large's program.c ran while another program of the user's took the rest of the
machine (5.9, 7.3, 7.7, 8.9 and 15.2 other cores busy in turn; 287, 297, 313, 359, 460 s): the least loaded run,
287 s, is the one to compare with `run --native`'s 267 s, measured at ~2.8 other cores. gcc's peak commit: 3.8 GB at
-O0, 4.2 GB at -O2.

frog builds the program and the runtime in one gcc call at -O2 and links. The C is a stack-machine translation of the
bytecode: one statement per bytecode operation, a status check after every checked arithmetic operation, a fuel
check per call (the 16-line function `f1_3` of the generated program becomes 138 lines of C). Hence 7.8 C lines per Froglet line, which gcc then
optimises as one unit. For comparison, hand-written C for the suite kernels compiles at -O2 in 0.16–0.27 s, and the
generated C project (94k lines in 401 files) in 6.0 s with 16 jobs.

### Where the Froglet compiler spends its time

In one process, by phase (warm = iterations 2 and later; "JIT" is the runtime's JIT time, all threads, during the
cold phase; "allocated" is per compilation, warm):

| phase | gen-medium cold | warm | JIT | allocated | gen-large cold | warm | JIT | allocated |
|---|---|---|---|---|---|---|---|---|
| whole compile (VM tier) | 709 ms | 176 ms | 177 ms | 126 MB | 5.08 s | 2.86 s | 1.19 s | 1 249 MB |
| ├ parse entry + manifest + lowering | 52 ms | 0.6 ms | 36 ms | 0 | 47 ms | 0.8 ms | 37 ms | 1 MB |
| ├ read + parse imports | 128 ms | 38 ms | 33 ms | 20 MB | 1.13 s | 446 ms | 154 ms | 197 MB |
| ├ type-check + emit bytecode (one pass) | 513 ms | 131 ms | 97 ms | 106 MB | 3.87 s | 2.44 s | 1.00 s | 1 052 MB |
| └ analyzers | 1.3 ms | 0 | 1.1 ms | 0 | 1.7 ms | 0 | 1.1 ms | 0 |
| IL tier (typed lowering + IL emission) | 331 ms | 118 ms | 81 ms | 68 MB | 3.49 s | 2.00 s | 1.01 s | 674 MB |
| C backend (typed lowering + C emission) | 1.30 s | 602 ms | 461 ms | 471 MB | 7.40 s | 5.99 s | 1.10 s | 4 704 MB |

Collections per warm compilation of gen-large: VM compile ~25 gen0 / 10 gen1 / 0–3 gen2, IL ~17/15/3, C backend
~100/72/4. A whole iteration (VM + replica + IL + C) allocates 7.9 GB.

The costly phases, in order:

1. **gcc on the emitted C** (native only): 90 % of `run --native`, single-threaded, superlinear in the unit's size
   (-O2: 2.1 s → 19.3 s → ~290–310 s for 7k → 72k → 716k lines).
2. **Type-check + bytecode emission**: 74 % of the warm VM compile at 9k lines, 85 % at 92k, and superlinear
   (×18.6 for ×10 lines while its allocations grow ×9.9, so the growth is not in what it allocates; GC of a 1 GB+ heap
   and some lookup that grows with the program are the candidates; not isolated here).
3. **The .NET JIT and tier-0 code in a fresh process**: the cold compile is 4× the warm one on small programs
   (252 vs 56 ms at 1k lines) and still 1.8× at 92k. Of `frog check`'s 475 ms on the 1k-line program, the warm
   compile is 56 ms: ~88 % is process start-up, JIT and tier-0 code.
4. **The IL tier's .NET JIT of the generated program**: `run --il` minus `run --vm` minus the IL emission is ~9 s at
   92k lines (5 401 dynamic methods JIT-compiled by .NET), ~0.8 s at 9k (inferred from those differences, not timed
   apart).
5. **C emission**: 6 s warm at 92k lines and 4.7 GB allocated for 30 MB of text, a sign of string building by
   concatenation.

Two settings tested on the published frog (table in "Start-up alone"): Server GC (parallel collections) saves 11 %
on gen-large (6.23 → 5.57 s) and nothing below; a 256 MB gen0 changes nothing. So collections are a part of the large
program's cost but not most of it, and not what makes the type-check superlinear. Tiered compilation off (everything
JIT-compiled fully optimised at once) is worse everywhere: tier-0 code is the cheaper trade.

### What the code confirms

- **No incremental compilation.** `FletCompilation.Compile` builds the module graph, re-reads and re-parses every
  imported file and type-checks the whole program on every call; its only caches (`_texts`, `_constantModulesByPath`)
  live for one compilation. `frog check` and `frog run` call it once per process.
- **The language server recompiles the whole program on every edit**: `FrogletAnalyzer` calls `FletCompilation...
  .Compile(host)` after a 150 ms debounce (`AnalysisScheduler`); only the host (and its standard library index) is
  cached per project. So an edit in a 92k-line project costs the warm 2.9 s, in a 9k-line one 0.18 s.
- **Native rebuilds everything under one whole-program key**: `Cli.Run.cs` `NativeCacheKey` hashes frog's version,
  the compiler, the flags, the runtime header and source and the whole emitted `program.c`; on a miss `BuildNative`
  writes program.c, froglet-rt.c and froglet-rt.h to a fresh folder and runs one `gcc -std=c11 -O2 program.c
  froglet-rt.c -o program.exe`. Nothing is kept between two different programs, not even the runtime's object file
  (~12k lines with its header). And the key needs the emitted C, so even a hit pays the front-end and the C emission.

## Proposals (none implemented; estimates from the figures above)

| # | change | where it pays | estimate |
|---|---|---|---|
| 1 | Key the native cache on the inputs (frog version, flags, compiler, the source files' contents and the package set) instead of the emitted C; check that key before compiling | `run --native` with nothing changed | 13.1 s → ~0.3–0.5 s at 92k; 2.4 s → ~0.3 s at 9k |
| 2 | Compile the runtime once per (compiler, flags, frog version) and cache `froglet-rt.o` | every native build | −1.2 s per build (4.2 → ~3 s on a small program, −30 %) |
| 3 | Emit one C file per Froglet module (non-static cross-module functions, one shared header) and run gcc on them in parallel; cache each module's object by the hash of its C | cold native and one-line edits | cold: gcc's ~250–290 s on one core → ~25–40 s on 16 threads (the units are 3.5k lines each; ×7–10); after a one-line edit: one module and the link, ~2–4 s instead of 269 s (the front-end's 5–7 s still apply until #6) |
| 4 | `run --native` at -O1 (or -Og) by default, -O2 for `build --native`/release | dev native runs | -O0 already halves gcc (19 → 8.7 s at 9k); -O1 expected in between; measure before choosing |
| 5 | Make the emitted C smaller: keep values in C locals across operations, check status once per block or call rather than after each arithmetic operation | every native build | the unit is 7.8× the source; halving it should roughly halve gcc's time (gcc time grows faster than linearly with unit size) |
| 6 | Incremental front-end: cache per module (keyed by its text and its imports' interfaces) the parsed tree and the checked module; re-check only a changed module and the modules whose imported interface changed | `frog check`, the LSP, every tier | one edit in gen-large: 2.9 s warm → tens of ms for that module (~15 ms of the 2.44 s check per module on average); needs the bytecode of a module to be linkable on its own |
| 7 | A resident compiler: `frog check --watch` / a compile server that the CLI talks to, like dotnet's build server | repeated CLI builds | gen-medium 963 ms → ~180 ms; gen-large 5.6 s → ~2.9 s; small projects 0.4–0.8 s → < 0.1 s (start-up and JIT gone) |
| 8 | Publish frog ReadyToRun and uncompressed (`-p:PublishReadyToRun=true -p:EnableCompressionInSingleFile=false` in publish.sh); compressed ReadyToRun is no gain | every `frog` call, every tier | measured: `frog check` 867 → 356 ms on paged_list, 526 → 208 ms at 1k lines, −40 % at 9k, −16 % at 92k; binary 42 → 114 MB (a download size question for the user) |
| 9 | Find the superlinear part of the type-check pass (a profiler run on gen-large; the allocations are linear, the time is not) and cut the C emitter's allocations (4.7 GB → a single StringBuilder / TextWriter) | big programs | type-check 2.44 s → ~1.3 s at 92k if made linear like at 9k; C emission 6 s → ~2–3 s |

The order to do them in, by gain for the effort: 8 (two publish flags, if the binary size is acceptable), 1 and 2
(small, local to `Cli.Run.cs`), then 7 or 6 (the edit loop), then 3 and 5 (the native tier's structure).

## Problems found in the harness (fixed in this branch)

- **The one-line edit flipped between two texts** (`7 + 1)` ↔ `7 + 2)`), so a content-addressed cache answered every
  other "incremental" build: frog's native cache (the incremental figure equalled the cache hit in a first trial) and
  Go's build cache. Each edit now writes a constant never seen before.
- **The emitted program.c had no `main`**, so gcc -O2 deleted every unreachable static function and timed little more
  than the parse (gen-medium: 0.43 s instead of 19.1 s). The bench now appends a `main` like frog's; the earlier rows
  were dropped from the data.
- A program the C backend refuses (hello, FLETC1511) stopped the whole run; its native tier is now skipped with the
  refusal kept. `CompileTimesCommand.cs` had never compiled (two missing usings).

## Not covered

- The Rust kernels (from the VM-only branch `perf/bench-rust`, absent from the forge): skipped. The Go kernels and the
  hand-written C kernels were measured; they are 30–100-line programs whose compile is start-up.
- `frog build --native` (the release build) was not timed separately; it calls the same backend and gcc.
- clang (frog's first choice) is not on this PC; gcc 13.1 only.
- Linux: the same harness is ready but has not run there.

## Reproduce

```bash
# Git Bash, from the froglet checkout; see Tools/FrogletBenchmarks/CompileTimes/README.md for the tool paths
Tools/FrogletBenchmarks/CompileTimes/run-all.sh                         # ~1 h 45 on this PC
BENCH=…/FrogletBenchmarks.exe Tools/FrogletBenchmarks/CompileTimes/profile.sh   # counters, gcc on C with main, R2R
# the frog builds compared, interleaved (each build published with the flags in the table):
py -3 -I Tools/FrogletBenchmarks/CompileTimes/measure.py variants gen-medium=…/main.flet … \
    --frog default=…/frog-publish/frog.exe --frog r2r-uncompressed=…/frog-r2r-nocomp/frog.exe \
    --frog "server-gc=…/frog-publish/frog.exe|DOTNET_gcServer=1"
py -3 Tools/FrogletBenchmarks/CompileTimes/summarize.py $COMPILE_TIMES_BUILD/results.jsonl
```

Raw data of this run, beside this report in `compile-times-2026-12-05-windows/`: `results.jsonl` (every process
sample; the r2r-* rows taken under full load and the program.c rows of the first harness are left out, as said
above), `profile.jsonl` (in-process iterations with the counters), `tables.md` (summarize.py's output) and the logs.
The profile.sh pass also wrote r2r-* rows (frog-r2r compressed, under 15 busy cores): replaced by the interleaved
table, not kept.
