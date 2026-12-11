# CCMEL bench, sampled run of 2026-12-10

Branch feat/ccmel-next at b1ea607b (main 4ea26970 merged). Machine: the owner's Windows PC, shared with other agents.

## Conditions — read every figure with these in mind

- CPU at 100 % for the whole run (load.csv: 226 samples every 30 s, mean 99.99 %), free RAM between 98 MB and 4 GB.
  Other agents were building and testing at the same time. Ranges (min–max) are wide; ratios hold to about ±30 %,
  single figures less.
- A Kassina bench (Edge headless, 6 passes) ran at the same time, between 16:00 and 16:30, the time zone not known.
  If local (UTC+1): the slices started 16:19 (integer, control, calls, widths, float) and 16:25 (units, closures,
  refs, record, state). If UTC (17:00–17:30 local): the slices started 17:00 (optional, result, exceptions,
  strings) and 17:07 (string-build, text), and the FletVm runs of section 2 (17:20–17:37). Those figures are the
  least reliable; the owner's full run is the reference. Rerun on a quiet machine with `bash Tools/Ccmel/bench/bench.sh` before quoting a number.
- Native C: `clang -std=c11 -O2` in the MSVC environment (vcvars64 of VS 2022 Community, loaded from PowerShell),
  no `-lm` on Windows, the performance counter as clock. FletVm: `frog run --native` release profile, the same
  `-std=c11 -O2`, built from this branch.
- Suite (Tools/FrogletBenchmarks, slice.ps1): 9 slices, 3 runs of 1 warm-up and 1 sample, every column once per run
  in the same order. Median of the runs. 39 kernels.
- FletVm (run.ps1): 5 runs, the program at its iteration count and at zero alternately; a pass is
  median(count) − median(zero), wall time of the whole process (FletVm has no clock a program may read).

## 1. The suite: every backend against C# (geometric mean over 39 kernels)

| Backend | time / C# |
|---|---|
| Froglet compiled to C by the C# compiler | 0.31× |
| Froglet IL (.NET) | 2.71× |
| Froglet VM (C# VM, the C# compiler's bytecode) | 41.8× |

The C# VM takes 136× the native C's time.

Native C is slower than C# only on units, refs and structs. The IL tier matches C# on scalar code but not on
collections: deque 271 ms (C# 3.1), priority-queue 210 (19), set-int 120 (2.8), slot-map 194 (5.2), map-int 57 (3.8).
There the IL is barely faster than the VM (VM/IL 1.1–1.3×): its collections go through the VM's runtime.
The VM's worst kernels against C#: structs 1 138×, refs 440×, methods 275×, control 176×.

## 2. CCMEL's bytecode: identity and FletVm

CCMEL (stage2 of the bootstrap, run on native FletVm) compiled 10 kernels at their count and at zero.

- **Bytes**: all 20 files byte for byte identical to the C# compiler's (CcmelBenchBytecodeTests). The checksums
  are therefore the suite's. CCMEL takes 2.6–5.8 s a program on FletVm (most of it loading its own 4.2 MB bytecode).
- **Run time** of those bytes:

| kernel | FletVm native | C# VM (suite) | FletVm / C# VM | native C |
|---|---|---|---|---|
| integer | 851 ms | 125 ms | 6.8× | 1.27 ms |
| control | 601 | 39 | 15.6× | 0.056 |
| closures | 1 156 | 52 | 22.2× | 0.083 |
| sort | 1 776 | 248 | 7.2× | 1.36 |
| map-int | 2 460 | 186 | 13.2× | 1.19 |
| map-string | 1 163 | 202 | 5.7× | 5.41 |
| deque | 3 199 | 303 | 10.5× | 1.72 |
| methods | 1 200 | 122 | 9.8× | 0.38 |
| structs | 2 895 | 183 | 15.8× | 0.20 |
| strings | 692 | 308 | 2.2× | 11.9 |

Geometric mean FletVm / C# VM: **9.3×** (the bootstrap measured 6.7× on CCMEL compiling itself: 2 561 s against
384 s). FletVm is closest on strings and maps of strings (its runtime's text is native C), furthest on closures,
structs and control (the dispatch loop and frames). A FletVm process takes 0.13–0.74 s to start on a 1 KB program.

The C# VM's figure has warm-ups and a JIT behind it; FletVm's has neither, so part of the gap is not FletVm's.

## 3. Leads (before Tracy)

1. FletVm's dispatch and call path: control, closures, structs and methods are 10–22× the C# VM.
2. FletVm's start-up: 0.13–0.74 s before the first instruction of a tiny program.
3. The IL tier's collections: 40–90× C# on deque, priority-queue, set-int, slot-map.
4. The VM's structs: 33.6 MB allocated where C#, IL and native C allocate nothing.
