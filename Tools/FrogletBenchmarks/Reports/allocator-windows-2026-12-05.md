# The native runtime's allocator on Windows: malloc, Segment Heap, mimalloc (2026-12-05)

`Docs/froglet/memory.md` chose the C library's `malloc` as the native runtime's default from Linux measurements
only ("Windows is still to be measured"). This report measures Windows, with the user's three candidates
(DECISIONS.md, 05/12: *malloc, Windows' Segment Heap, mimalloc*).

**Answer: keep `malloc` on Windows. No per-platform default is needed: `malloc` stays the default everywhere.**

- **mimalloc is faster on Windows**, unlike on Linux: ×0.947 over 39 kernels; ×0.44 to ×0.85 on the six kernels that
  allocate most; ×0.81 with 1 to 16 threads; 1.6 to 1.7× faster per call on the library that builds 200 000 strings.
- **It also costs more memory**, as on Linux. At rest after a burst and a trim, it holds 1.4 to 1.9 MB more private
  bytes, and its options bring that down to +0.9 MB at best. Its peak is ×1.25 (+0.9 MB per process), and each
  worker thread adds about 1 MB more.
- **The rule of `QUESTIONS-froglet-memory.md` Q2 fails.** It switches Windows to mimalloc only if mimalloc's private
  bytes at rest are lower by at least 1 MB, and they are higher. The speed is the trade-off to put to the user (see
  *Recommendation*).
- **The Segment Heap is out.** It is no faster (×1.009 in one thread, ×1.018 under threads). After the burst it keeps
  13 MB private, which `_heapmin` does not give back, against 1.3 MB on `malloc`. Only an executable's manifest can
  enable it, so a library cannot choose it.

## Machine and method

| | |
|---|---|
| Machine | AMD Ryzen 7 5700X3D, 8 cores / 16 threads, 32 GB |
| System | Windows 11 Pro 10.0.26300, x64 |
| .NET | 10.0.2, Release |
| C compiler | MinGW-w64 gcc 13.1.0 (CLion's), `-std=c11 -O2`; its C library is `msvcrt.dll`, whose `malloc` is a heap of its own made by `HeapCreate` (the NT heap with its low-fragmentation front end) |
| Commit | `ffe6f48` (origin/main) plus this branch's benchmark changes; the runtime itself is unchanged |
| Running beside | the user's desktop: a browser (Floorp), Spotify, WaveLink, Voicemod, Docker Desktop's backend, several Claude sessions (`processes-at-start.txt`) |

**Compilers.** The native backend builds with clang, gcc or cc only (`NativeCRunner.FindCompiler`, `frog build --lib`,
`frog run --native`). MSVC is not supported, and `VERIF-WINDOWS-froglet-memory.md` says so too. No clang is installed
on this PC, so gcc is the only compiler measured. A UCRT toolchain (llvm-mingw, clang-cl) would use `ucrtbase.dll`'s
`malloc`, which also allocates through `HeapAlloc`. It was not measured.

**The Segment Heap** is opted into by an executable's manifest (`heapType` = `SegmentHeap`, Windows 10 2004 and
later). The benchmarks link that manifest in as a resource (`windres`). With it, both the process heap and
`msvcrt.dll`'s own heap become segment heaps: their signature at offset 0x10 reads `ddeeddee` instead of `ffeeffee`.
This was checked with a probe before measuring. The choice is per process: a Froglet library (`frog build --lib`, FrogLight's `scalpel.dll`) runs on whatever heap its host's manifest asks for, and cannot pick one itself.

**Ordering.** Every comparison alternates its builds: the suite's rounds alternate malloc and mimalloc, and the threads
and at-rest benchmarks rotate the build order from run to run. The exception is the Segment Heap's three suite rounds,
which ran after the six malloc/mimalloc ones.

**The noise floor.** In the malloc/mimalloc comparison, the suite's hand-written C does not call the runtime's
allocator, so its malloc/mimalloc ratio measures the machine alone. That ratio came out at ×1.000.

Everything is in [`allocator-windows-2026-12-05/`](allocator-windows-2026-12-05/): the nine suite reports, their peak
working-set logs, both comparisons, the threads report and the at-rest runs.

## 1. The benchmark suite, native column

`dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel all --cc gcc --runs 3`. Each round was run once
per allocator (`FROGLET_BENCH_MALLOC=malloc|mimalloc|segment`), three rounds in all (`scripts/froglet-allocator-windows/suite.ps1`). Each figure
is the median of the three runs of a round. The ratio is taken round by round, and the table gives its median with the
lowest and highest round. All 39 kernels ran natively and agreed with C#; there were no refusals and no failures.

### mimalloc against malloc

| | geometric mean over 39 kernels |
|---|---:|
| native, mimalloc / malloc | **0.947** |
| hand-written C, same ratio (the noise floor) | 1.000 |
| native, each run against its own hand-written C | 0.939 |
| peak working set | 1.248 |

| Kernel | malloc (ms) | mimalloc (ms) | mimalloc / malloc | Allocated / pass | Peak WS, KiB (malloc · mimalloc) |
|---|---:|---:|---:|---:|---:|
| `persistent-list` | 38.9 | 17.0 | **0.442** (0.438–0.448) | 79.9 MB | 3 948 · 4 960 |
| `list` | 1.66 | 0.794 | **0.493** (0.337–0.498) | 8.4 MB | 8 972 · 11 844 |
| `record-list` | 0.718 | 0.527 | **0.728** (0.614–0.831) | 7.1 MB | 4 008 · 4 960 |
| `persistent-map` | 59.5 | 47.4 | **0.783** (0.768–0.818) | 80.8 MB | 4 088 · 5 052 |
| `slot-map` | 2.13 | 1.78 | **0.854** (0.739–0.860) | 4.3 MB | 7 004 · 9 056 |
| `sort` | 1.05 | 1.01 | 0.947 (0.947–1.000) | 524 KB | 4 252 · 5 568 |
| `map-string` | 3.76 | 3.65 | 0.978 (0.958–1.011) | 20 KB | 3 928 · 4 960 |
| `strings` | 6.56 | 6.39 | 0.989 (0.854–1.024) | — | 3 884 · 4 896 |
| `set-int` | 1.64 | 1.69 | 1.030 (0.945–1.195) | 393 KB | 4 264 · 5 444 |
| `ecs` | 0.193 | 0.192 | 0.990 (0.912–1.342) | 62 KB | 4 060 · 5 136 |
| `integer` (allocates nothing) | 0.988 | 1.04 | 1.047 (0.966–1.131) | 0 | 3 820 · 4 696 |

No kernel's median is slower by more than 5 % on mimalloc. The full table is in
[`suite-mimalloc-vs-malloc.md`](allocator-windows-2026-12-05/suite-mimalloc-vs-malloc.md). The kernels that allocate
nothing stay within the noise. A process that allocates nothing has a peak 0.9 MB higher on mimalloc: 3.8 MB against
4.7 MB, the cost of mimalloc's code and its first arena.

### Segment Heap against malloc

| | geometric mean over 39 kernels |
|---|---:|
| native, segment / malloc | **1.009** |
| hand-written C, same ratio (not a noise floor here: its `malloc` is on the Segment Heap too) | 0.976 |
| peak working set | 1.001 |

- **Faster by more than 5 %:** `persistent-list` ×0.808 and `record` ×0.941.
- **Slower by more than 5 %:** `set-int` ×1.140, `slot-map` ×1.115, `map-int` ×1.090, `dispatch` ×1.085,
  `record-list` ×1.072 and `priority-queue` ×1.053.

The full table is in [`suite-segment-vs-malloc.md`](allocator-windows-2026-12-05/suite-segment-vs-malloc.md).

## 2. Threads

`dotnet run -c Release --project Tools/FrogletBenchmarks -- native-threads --threads 1,4,8,16 --runs 5 --repeats 40`
is a new command of this branch. It emits eight allocating suite kernels as C, built with `-DFROGLET_RT_WORKERS`: a
world per thread, with its own pool, collector and, on mimalloc, heap. It runs them on N threads at once, each thread
doing 40 passes, and times the process from the first thread's start to the last one's end, worlds opened and closed
included. Each run is a fresh process per build, and the order of the three builds rotates from run to run.

| | geometric mean over 32 rows (8 kernels × 4 thread counts) |
|---|---:|
| mimalloc / malloc | **0.814** |
| segment heap / malloc | 1.018 |

| Kernel | Threads | malloc (ms) | mimalloc / malloc | segment / malloc | Peak private, KiB (malloc · segment · mimalloc) |
|---|---:|---:|---:|---:|---:|
| `list` | 1 | 67.3 | 0.510 | 1.104 | 8 000 · 7 060 · 13 060 |
| `list` | 16 | 439.0 | 0.417 | 0.704 | 76 208 · 99 748 · 166 960 |
| `strings` | 1 | 645.0 | 0.972 | 1.002 | 760 · 784 · 2 484 |
| `strings` | 16 | 1 934.6 | **0.668** | 0.893 | 2 584 · 2 248 · 8 292 |
| `persistent-map` | 1 | 3 025.6 | 0.760 | 1.013 | 956 · 1 092 · 3 252 |
| `persistent-map` | 16 | 6 055.4 | 0.718 | 1.013 | 5 460 · 46 132 · 20 852 |
| `map-string` | 16 | 774.2 | 0.920 | 1.174 | 3 388 · 2 732 · 15 440 |
| `closures` | 16 | 9.1 | 1.100 | 1.045 | 1 220 · 1 272 · 1 672 |

The full table is in [`threads.md`](allocator-windows-2026-12-05/threads.md).

- **mimalloc scales better as threads are added.** `strings` goes from ×0.97 on one thread to ×0.67 on sixteen,
  which suggests the NT heap's shared buckets contending.
- **It pays for that in memory.** Each thread's heap adds about 1 MB of private bytes at the peak: `strings` reaches
  8.3 MB on 16 threads, against 2.6 MB on malloc.
- **The Segment Heap gains nothing and blows up the peak:** `persistent-map` on 16 threads reaches 46 MB private,
  against 5.5 MB on malloc.

## 3. Memory at rest

`scripts/froglet-allocator-windows/rest.ps1` uses the libraries and host of `scripts/froglet-memory-rest`. The host now
also takes `-DCALLS=N` and prints its peak and the time of its calls. The runs are medians of 7, in KiB, working set /
private bytes. "rest" is 300 ms after the last call; "trimmed" is after `<lib>_memory_trim(runtime, 0)`, which is
`_heapmin` on malloc and the Segment Heap and `mi_heap_collect(heap, true)` (purges forced) on mimalloc.

| Library | Allocator | after create | rest | trimmed | peak | ms per call |
|---|---|---:|---:|---:|---:|---:|
| `small` (the runtime alone) | malloc | 3 740 / 644 | 3 756 / **644** | 3 768 / 644 | 3 768 / 644 | — |
| | Segment Heap | 3 760 / 680 | 3 776 / 680 | 3 788 / 680 | 3 788 / 680 | — |
| | mimalloc | 4 800 / 2 064 | 4 808 / **2 064** | 4 836 / 2 128 | 4 836 / 2 128 | — |
| `page` (200 000 strings, one call) | malloc | 3 744 / 644 | 4 448 / **1 336** | 4 424 / 1 336 | 20 136 / 18 620 | 35.4 |
| | Segment Heap | 3 764 / 676 | 16 420 / **13 332** | 16 364 / 13 272 | 23 540 / 21 436 | 36.0 |
| | mimalloc | 4 844 / 2 320 | 5 384 / **3 232** | 5 256 / 3 100 | 20 864 / 19 764 | **22.3** |
| `page` called 20 times (a long-running host) | malloc | 3 744 / 644 | 7 252 / 4 276 | 4 464 / **1 360** | 20 120 / 19 104 | 32.3 |
| | Segment Heap | 3 764 / 672 | 16 776 / 13 688 | 16 716 / **13 624** | 23 536 / 21 432 | 33.7 |
| | mimalloc | 4 840 / 2 320 | 20 912 / 19 764 | 5 296 / **3 096** | 21 288 / 19 764 | **18.7** |

At rest, mimalloc holds 1.4 MB (`small`) to 1.9 MB (`page`) more private bytes than malloc, and 1 MB more working
set. A host that does not trim keeps more still. After 20 quick calls neither allocator is trimmed automatically:
the automatic trim runs at most once per 100 ms, as `memory.md` documents. mimalloc then keeps the whole burst,
19.8 MB, where malloc keeps 4.3 MB. The Segment Heap keeps 13 MB that `_heapmin` does not return.

These figures repeat the ones `QUESTIONS-froglet-memory.md` Q2 recorded on 2026-12-03 at `5be10fb` (`small` 656 against
2 092, `page` 1 348 against 3 260 private).

**Can mimalloc be tuned down?** These are single runs on `small` and `page`, through mimalloc's environment options:

| Options | `small` private at rest | `page` private at rest / trimmed |
|---|---:|---:|
| as built (`arena_eager_commit=0`, set by the runtime) | 2 036 | 3 240 / 3 108 |
| `MIMALLOC_PURGE_DELAY=0` | 2 044 | 3 232 / 3 100 |
| `MIMALLOC_ARENA_RESERVE=8MiB` | 1 936 | 3 480 / 3 352 |
| `MIMALLOC_PAGE_COMMIT_ON_DEMAND=1` | 1 988 | 2 552 / 2 420 |
| both of the last two | 1 812 | 2 320 / 2 192 |
| malloc, for comparison | 648 | 1 344 / 1 344 |

The best setting is still 1.2 MB above malloc on `small` and 0.85 MB above it on `page` after a trim. What remains is
fixed: about 0.5 MB before any world opens, from mimalloc's static state and its code, and about 1 MB when the first
heap is created. A purge cannot remove it.

## Why Windows differs from Linux

On Linux mimalloc was no faster (×0.996 over 39 kernels, `memory.md`). On Windows the difference is concentrated in
the kernels that allocate tens of megabytes per pass. Two causes are consistent with the figures; neither was profiled:

- **Large blocks.** The NT heap hands every block above about 508 KiB (its VirtualAlloc threshold on x64) straight to
  `VirtualAlloc`, and gives it back with `VirtualFree` when it is freed. A list that doubles past that size therefore
  takes fresh, zero-filled pages from the system on every pass. This fits `list` ×0.49, `slot-map` and the
  thread-count rows of `list`. glibc's dynamic mmap threshold keeps those blocks after the first free; mimalloc keeps
  them for its purge delay. That retention is also what raises mimalloc's peak on `list` (9.0 → 11.8 MB).
- **Small blocks.** `persistent-list`, `persistent-map` and `record-list` allocate 7 to 80 MB per pass in small cells,
  beyond what the runtime's cell pool keeps. The NT heap's low-fragmentation front end uses interlocked operations on
  shared buckets; mimalloc's heap uses thread-local free lists without atomics. The cost grows with threads (`strings`
  ×0.67 on 16 threads).

The speed and the memory at rest come from the same choice: mimalloc keeps what malloc gives back.

## Recommendation

1. **Windows keeps `malloc` as the native runtime's default**, per the Q2 rule. With malloc the default on Linux too,
   no per-platform default is implemented on this branch. Nothing in the runtime changes.
2. **mimalloc stays an option**, and on Windows it is worth taking for compute-heavy native programs. It is up to 2.3×
   faster on growing lists and persistent structures, and 1.6× faster per call on a library that builds strings. Its
   cost is +1 to +2 MB per process and about +1 MB per worker thread. `memory.md` now says so.
3. **A question for the user, the speed against the 1 MB rule:** should `frog run --native` and native executables
   (not libraries, which FrogLight loads and budgets) default to mimalloc on Windows? Default answer: no, `malloc`
   everywhere, as today. Added to `QUESTIONS-froglet-memory.md` Q2.
4. **A follow-up that could bring malloc close to mimalloc's speed without its resting cost:** a per-world cache of the
   last few large blocks (≥ 512 KiB), given back at the trim. It would serve the "large blocks" cause above. It needs
   its own measurement on both platforms.
5. **The Segment Heap is rejected.** It brings no speed, keeps 13 MB after a burst that `_heapmin` does not return,
   and cannot be chosen by a library.

## What this branch changes (benchmarks and scripts only)

- **`NativeCRunner`:**
  - the suite's native harness reports its peak working set on Windows too (`K32GetProcessMemoryInfo`, no `-lpsapi`);
    before, the peak was measured on Linux and macOS only;
  - `FROGLET_BENCH_MALLOC=segment` links the Segment Heap manifest;
  - `FROGLET_BENCH_MALLOC=mimalloc` stops with an error when mimalloc does not build or is not found. Before, the
    benchmark quietly measured malloc under mimalloc's name;
  - the peak log no longer keeps Windows' `\r`.
- **`native-threads`:** a new command (`Workers/NativeThreadsBenchmark.cs`), on Windows and Linux (pthreads).
- **`scripts/froglet-memory-rest/host.c`:** `-DCALLS=N`, the call time and the peak (Windows: peak working set and
  peak private bytes; Linux: VmHWM).
- **`scripts/froglet-allocator-windows/`:**
  - `suite.ps1`, the alternating rounds;
  - `rest.ps1`, the three allocators at rest;
  - `analyse.mjs`, which builds the comparison tables from the suite reports.

## Reproduce

From the repository root on Windows, with MinGW's `bin` (gcc, windres) on the PATH:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator-windows\suite.ps1 -Out C:\lf-build\alloc-out -Allocators malloc,mimalloc
powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator-windows\suite.ps1 -Out C:\lf-build\alloc-out -Allocators malloc,segment
node scripts\froglet-allocator-windows\analyse.mjs C:\lf-build\alloc-out mimalloc
node scripts\froglet-allocator-windows\analyse.mjs C:\lf-build\alloc-out segment
dotnet run -c Release --project Tools/FrogletBenchmarks -- native-threads --threads 1,4,8,16 --runs 5 --repeats 40 --cc gcc --report C:\lf-build\alloc-out\threads.md
powershell -ExecutionPolicy Bypass -File scripts\froglet-allocator-windows\rest.ps1 -Out C:\lf-build\alloc-out\rest
```

On Linux, `native-threads` runs as it is: it compares malloc and mimalloc, and `--allocators` chooses among them.
