# Memory in native Froglet: worlds, the collector, leaks, and the simulated machine

The native runtime (CCMEL, `Froglet/Native/`) counts references, collects cycles by trial deletion (Bacon and
Rajan), and keeps a pool of small cells. This page says where its memory comes from, what a host can read and set,
how to find a leak, and how to make a fast machine behave like a small one. The header is
`Froglet/Native/froglet-rt-mem.h`; the library exports are in [c-abi.md](c-abi.md#memory-additive-still-abi-2).

## Worlds

A **world** is one running program, one library runtime (from `<lib>_runtime_create` to `_destroy`), or one worker
thread. Every allocation the runtime makes for Froglet values — cells, strings, the storage of lists and maps — is
charged to the current world:

| | with the C library's `malloc` (a library; a program outside Windows) | with mimalloc (a program built for Windows; `allocator = mimalloc`; `-DFROGLET_MIMALLOC`) |
|---|---|---|
| heap | the process heap | a mimalloc heap of its own (v3.7.2, `ThirdParty/mimalloc`) |
| closing the world | each block was freed by its owner; a leak stays leaked (and is reported) | the heap is destroyed whole: every block, a leak's included, goes back at once |
| quota ≥ 32 MiB | the counter alone | the heap lives in an exclusive arena of that size, reserved, not committed: a hard ceiling |
| at rest | `malloc_trim` (glibc) or `_heapmin` (Windows) after a burst: see *Giving memory back* | `mi_heap_collect`, which does not return pages mimalloc has scheduled for a delayed purge |

What crosses to the host stays on `malloc` whatever the allocator: a library's runtime struct, its handles, error
messages, the UTF-8 strings it returns (`<lib>_string_free`), and the C strings an `extern` function receives. The host
frees those, possibly after the world is gone.

**Which allocator a build uses.** `allocator = auto | malloc | mimalloc` in `project.pad` (line format
`allocator mimalloc`; [MANIFEST.md](../MANIFEST.md) §3), `auto` without a line. `auto` gives:

| build | allocator |
|---|---|
| a program (`frog run --native`) built for Windows | mimalloc (`malloc` under `--tracy`, whose memory view sees `malloc` only) |
| a program built for Linux, macOS or any other system | `malloc` |
| a library (`frog build --lib`, `--static` or `--shared`), on every system | `malloc` |

Whether a program is built for Windows is the C compiler's own answer (`-dumpmachine`: `…-mingw32`,
`…-windows-gnu`, `…-windows-msvc`). The first that speaks wins: `--malloc malloc|mimalloc` on the command line
(`frog run --native` and `frog build --lib`; `system` is `malloc`'s old name), then `FROGLET_MIMALLOC` (`1`
mimalloc, `0` malloc), then the manifest's line, then `auto`. Any other value in the manifest is `FLET1530`; on the
command line, a usage error. mimalloc asked for when its sources are missing is an error; chosen by `auto`, it falls
back to `malloc`. The code is `FletCMimalloc.Choose`.

The `frog` written in Froglet reads the same options in the same order for `frog run`, `frog build` and `frog build --lib`
(`Tools/FrogCliSelfHost/src/Cli/Allocator.flet`). Its `auto` is `malloc` on Windows too, whose small blocks its runtime
serves itself; `mimalloc` there has clang make the program, as `--clang` does.

**Why libraries keep `malloc`.** A library lives in a host that loads it and budgets it (FrogLight), so what counts is
its memory at rest. mimalloc was the plan; the measurements decided against it on Linux: no faster (×0.996 over 39
kernels), a larger peak (×1.26, +350 KiB per process), and at rest it keeps what a burst used (a library that built and
dropped 200 000 strings: 9.1 MB resident after the call, 7.0 MB after a trim, against 2.0 MB on `malloc` with the
automatic trim). Its delayed purge is the cause, and `MIMALLOC_PURGE_DELAY=0` fixes the memory (2.7 MB) at four times
the time on a kernel that grows a list. On Windows a library on mimalloc still holds 1.4 to 1.9 MB more private bytes at
rest after a trim (0.9 MB at best with its options), and about 1 MB more per worker thread at the peak, which fails the
rule of `QUESTIONS-froglet-memory.md` Q2 (mimalloc only if at least 1 MB lower at rest). `allocator = mimalloc`
remains for what only a heap per world gives: destroying a world in one piece, and an arena as a hard ceiling under a
large quota.

**Why programs on Windows take mimalloc** (measured 2026-12-05, MinGW gcc 13.1, Ryzen 7 5700X3D:
[the report](../../Tools/FrogletBenchmarks/Reports/allocator-windows-2026-12-05.md); decided by the user, Q22). There
mimalloc is faster — ×0.947 over 39 kernels, ×0.44 to ×0.85 on the six that allocate most, ×0.81 on 1 to 16 threads —
because the Windows heap returns every block above about 508 KiB to the system at once and its small-block front end
shares buckets between threads. A program pays for it about 1 to 2 MB per process and 1 MB per worker thread, which
`allocator = malloc` or `--malloc malloc` gives back. Linux and macOS programs keep `malloc` until a measurement says
otherwise. Windows' Segment Heap (an executable's manifest, not a library's choice) was measured as well: no faster,
and 13 MB kept after a burst that `_heapmin` does not return.

mimalloc is compiled from its single-file build next to the runtime (`src/static.c`, about 3.5 s with gcc, once per
cached program); its sources are found beside the tool, in `FROGLET_MIMALLOC_DIR`, or in the repository. Compiling the
runtime by hand, `-DFROGLET_MIMALLOC` asks for it. A static library carries mimalloc as its own object, so a program
linking two Froglet libraries pulls it once. Why v3: its heaps can be allocated from on any thread, which a library
called from several host threads (one at a time) needs.

**Checking mode.** Built on `malloc` under AddressSanitizer, or with `-DFROGLET_MEM_CHECK`, every runtime block has a
16-byte tag: a block freed by the wrong allocator (the runtime's `froglet_mem_free` given a `malloc` block, or
`free` given a runtime block) stops the program at once instead of corrupting a heap. The native test suites run in
this mode.

## Reading a world

```c
FrogletMemoryStats stats;
stats.size = sizeof stats;                              /* fields are only ever added at the end */
froglet_world_stats(froglet_world_current(), &stats);   /* a library: <lib>_memory_stats(runtime, &stats) */
```

| field | |
|---|---|
| `allocator` | 0 `malloc`, 1 mimalloc |
| `bytes`, `peak_bytes` | the usable size of every live block, pooled cells included; its highest value |
| `allocations`, `live_blocks` | blocks taken since the world opened; alive now |
| `failed_allocations` | refused: over the quota, injected, or by the system |
| `quota_bytes`, `pressure_events` | the quota (0: none); crossings of the pressure mark |
| `collector_bytes` | the collector's own memory (outside the quota) |
| `collections`, `cycle_cells_freed`, `candidates_dropped` | runs of the cycle collector; cells it freed; candidates it could not remember |
| `pooled_cells` | cells waiting in the pool for reuse |
| `heap_committed_bytes` | with mimalloc, the bytes of the pages the world's heap holds (live blocks plus the free space in those pages), walked when read; 0 on `malloc` |
| `trims`, `freed_since_trim` | memory given back to the system (automatic or asked for), and the bytes freed since the last time |
| `fuel_per_tick`, `fuel_spent`, `fuel_exhausted` | the budget, spent in the last tick, ticks interrupted |

The counters are kept on every build: an addition and a comparison per allocation, beside an allocator call that costs
far more. They are what FrogLight's memory budget and the engine's black box read.

A Froglet program reads its own through `std.memory`:

```haxe
include std.memory as memory;
memory.collect();          // collect unreachable cycles now; returns the cells freed
memory.collectFor(500);    // for about 500 µs; returns the candidates still waiting
memory.bytes();            // bytes held in the measured domain, or -1 if unavailable
memory.underPressure();    // true once after each crossing of the pressure mark
```

Dropping a nullable reference with `x = null` leaves any other references
to the same object valid. `collect()` cannot destroy a reachable value.
Use `using` or an explicit `dispose()` to release a resource whose type
supports that operation. Reclaimed storage can remain in the allocator.

| Execution environment | `collect()` / `collectFor(us)` | `bytes()` | `underPressure()` |
|---|---|---|---|
| Native program | Freed cells / candidates still waiting | World bytes | Reads and clears the pending pressure event |
| Native standalone FletVm | Same operations on the interpreter's own world | Includes the interpreter and the program | Same event for that world |
| Embedded FletVm with the default host, including the debugger and example checker | `0` / `0` | `-1` | `false` |
| Web | `0` / `0` | `-1` | `false` |
| .NET VM | `0` / `0` | Managed heap | `false` |

The standalone VM can use more than one cell to represent a guest object.
Even the loader can leave candidates. Compare memory on the same backend;
a count of freed cells is not a count of instances in the source program.
An embedder can supply `FletMemoryHost` for a dedicated memory domain.
The default host never forwards guest collection requests to a shared world.

`std.memory` is the first part of the `Memory` namespace FROGLET_SPEC.md §2.7 plans; its final shape is a question
for the user (QUESTIONS-froglet-memory.md).

### What the counters do not see

`bytes` is what the world's live blocks occupy, the pool included. What the process holds is more: the allocator's
free memory it has not returned to the system yet, and fragmentation. On `malloc` that slack belongs to the process,
not to a world, and no per-world figure exists (`mallinfo2` is process-wide); on mimalloc, `heap_committed_bytes` adds
the fragmentation inside the heap's pages, but not the pages it gave back to the process's arena and mimalloc has not
purged. The gap is what the automatic trim closes: measured on a library at rest after a burst, resident memory was
0.5 MB above the empty process on `malloc` (from 12.7 MB before this work), 7 MB above on mimalloc.

For a host's memory governor (frog-memory's `docs/FROGLET-CONTRACT.md`), the recommended account of a world is
`bytes + collector_bytes`, set at each safe point on the world's thread: the collector's memory is outside the quota (so
that a quota cannot stop it) but it is the world's all the same, and one account per world is simpler for the
governor than a second one for a few dozen KiB (28 KiB initially with the default 64-bit runtime settings). The
releaser is `froglet_world_trim` (`<lib>_memory_trim`).

## Giving memory back

A world that freed at least `trim_threshold_bytes` (1 MiB by default) since the last time gives the free memory back to
the system at the next safe point — an entry point's return, a library call's return — since that call may be the last
before the program goes idle: `malloc_trim(0)` on glibc, `_heapmin()` on Windows, `mi_heap_collect(heap, true)` on
mimalloc. `froglet_world_trim(world, max_bytes)` (`<lib>_memory_trim(runtime, max_bytes)`) does more, cheapest first:
the pool's cells, then a full collection, then the same release; it returns the bytes the world holds less. Both run on
the world's thread, between calls. `FROGLET_TRIM_THRESHOLD=0` turns the automatic one off.

The automatic trim runs at most once per 100 ms (`-DFROGLET_TRIM_INTERVAL_NS`): calls that follow each other would
otherwise give memory back and fault it in again at every return (measured: `list` ×2.66, `slot-map` ×1.44 without the
limit; ×1.03 and ×0.96 with it, the ten kernels that free most ×1.000). The price is that the last call of a quick
series may keep its memory: a host that knows it is idle (FrogLight between frames with nothing to do) calls
`<lib>_memory_trim(runtime, 0)` then.

| a library at rest (Linux, resident / private KiB) | before this work | this runtime on `malloc` | on mimalloc | mimalloc after `<lib>_memory_trim` |
|---|---|---|---|---|
| empty process | 1 500 / 130 | 1 500 / 150 | 2 080 / 460 | — |
| `small` (one Int function), after one call | 1 710 / 136 | 1 720 / 160 | 2 230 / 516 | 2 240 / 532 |
| `page` (200 000 strings built and 1 000 kept), after the call and 300 ms idle | 14 440 / 12 820 | 2 090 / 510 | 9 050 / 7 340 | 7 000 / 5 300 |

## Settings

Every setting is off (or at its default) unless set; **0 or unset means off**. From strongest to weakest: what the host
passes (`froglet_world_open(&config)`, `<lib>_runtime_create_with`, `<lib>_memory_configure`), the environment, the
device profile, the default.

| config field | environment | default | |
|---|---|---|---|
| `quota_bytes` | `FROGLET_MEMORY_QUOTA` (`64M`, `512K`, `1G`, bytes) | off | bytes the world may hold; past it an allocation fails with `FLET9030` |
| `pressure_percent` | `FROGLET_MEMORY_PRESSURE` | 80 | the mark, in percent of the quota, that raises the pressure event |
| `gc_threshold` | `FROGLET_GC_THRESHOLD` | 4096 (`-DFROGLET_CYCLE_THRESHOLD`) | candidates buffered before the collector runs |
| `gc_budget_ns` | `FROGLET_GC_BUDGET_NS` | off: all | how long the collection a call's return triggers may take; the rest waits |
| `gc_idle_only` | `FROGLET_GC_IDLE_ONLY` | off | no collection at a call's return: only at the threshold and when the host collects |
| `pool_capacity` | `FROGLET_POOL_CAPACITY` | 256 (`-DFROGLET_POOL_CAPACITY`) | cells each size class of the pool keeps |
| `fail_at` | `FROGLET_FAIL_ALLOC_AT` | off | the N-th allocation fails (1 is the first) |
| `fail_one_in`, `fail_seed` | `FROGLET_FAIL_ALLOC_ONE_IN`, `FROGLET_FAIL_ALLOC_SEED` | off, 1 | one allocation in N fails, drawn from the seed (the same on every platform) |
| `fuel_per_tick` | `FROGLET_FUEL` | off | fuel per tick, with `-DFROGLET_FUEL` |
| `slowdown_percent` | `FROGLET_SLOWDOWN` | off | each tick lasts this many percent longer |
| `profile` | `FROGLET_DEVICE_PROFILE` | none | see below |
| `trim_threshold_bytes` | `FROGLET_TRIM_THRESHOLD` (0: off) | 1 MiB | bytes freed after which the next safe point gives memory back |

`<lib>_memory_configure` changes a live world: a field at 0 is kept, `UINT64_MAX` turns one off.

## The collector

Reference counting frees what is not on a cycle, the moment it is garbage. A cell whose count drops without reaching
zero, of a type that can be on a cycle, is a *candidate*. Candidates are collected:

- when the buffer reaches the threshold (anywhere outside a release);
- when a candidate comes while the world holds 8 MiB (`-DFROGLET_GC_BYTES_FLOOR`) and twice what the last collection left,
  or three times when that one gave back less than a quarter: a few candidates can hold much memory. Not with a threshold
  the host or `FROGLET_GC_THRESHOLD` sets, nor with `gc_idle_only`;
- when an entry point returns (`froglet_gc_at_return`): all of them, or for `gc_budget_ns` at most, or not at all with
  `gc_idle_only`;
- after an exported call of a library, by the same settings, when it is worth the walk (`froglet_gc_after_call`): the
  last collection walked at most 4096 cells, or the world grew since by a quarter and 1 MiB (or by half of the room left
  to its quota);
- when the program asks (`memory.collect()`, `memory.collectFor(us)`) or the host does (`froglet_gc_collect`,
  `froglet_gc_step(budget_ns)`, `<lib>_memory_collect(runtime, budget_ns)`) — an idle moment, a frame's end;
- under pressure (below), before the handler runs.

A bounded collection takes the candidates in slices of 256 (`-DFROGLET_GC_SLICE`): trial deletion is sound on any
subset, since it frees only what is held from inside what it traced; a waiting candidate the slice found to be garbage
is freed with it.

A collection lists the cells it reaches from its candidates, once each, and takes away the counts they give each other;
what still has a count is held from outside and gets the counts of all it reaches back; the rest of the list is garbage.
The list is the only memory it needs, 8 bytes a cell, and three walks of it are all its work.

**A library driven by events** (`frog build --lib`, LilyFrame's `scalpel.dll`): its top-level code returns from
`create`, and every event is an exported call (`<lib>_dom_dispatch`, `_dom_message`, a handle's release). While the
library keeps little, the collector runs as each event returns, not only at 4096 candidates. A page whose live graph is
large and whose events each leave a candidate in it would pay a walk of that graph per event, so there it waits for the
threshold as inside a call (two cells walked for each candidate at most), and the garbage that waits is at most a
quarter of what the world holds and 1 MiB (with a quota, half of the room left). What the last events left goes back
when the host calls `<lib>_memory_collect(runtime, 0)` once the page rests. Froglet has no finalizer and frees no native
handle, so nothing but memory waits. `gc_budget_ns` bounds the time of one collection, and `gc_idle_only` moves them all
out of the events.

Measured on 23 December 2026 (Apple M1 Pro, macOS 27.0, the host of `Tools/FrogCliSelfHost/tests/LibraryMemory.sh`): a
library that keeps 200,000 things is called 20,001 times, and each call leaves twenty cycles of two things, or one of
5,000. Before: 20,001 collections, 1,569 thousand million instructions, 102 s. Now: 94 collections, 9.0 thousand
million instructions, 0.55 s. It held 13.8 MB before the calls and 18.3 MB at most; with a quota that left it 0.4 MB,
14.0 MB at most. The garbage does not add up over a long life: 200,000 calls that each leave one cycle of two things
hold 18.3 MB at most too (4 collections), and 528 bytes at most in a library that keeps nothing (one at each return).

### Native collector buffers and warnings

The root buffer, spare root buffer, marking stack, garbage list and dying queue normally start with
1024, 1024, 1024, 256 and 256 entries. At 8 bytes per entry this is 28 KiB (28,672 bytes). A lower
collection threshold can reduce the first two buffers. The buffers use the system allocator outside
the program's quota and injected failures. `collector_bytes` counts this storage separately.

For a C library built with `--gc auto`, the self-hosted compiler can prove that every list
contains only numbers, booleans, text or null and that the module cannot build a cycle.
In this case the adapter reserves one queue for [deferred list storage](c-abi.md#memory-additive-still-abi-2).
It starts with 8 KiB at the default threshold, or 8 bytes per entry up to 1024 entries
at a lower threshold. The queue is included in `collector_bytes`.

The self-hosted CLI accepts two independent optional settings in `project.pad`. For example:

```text
project demo {
    include std
    gc-warning = off
    gc-preallocate = on
}
```

* `gc-warning` defaults to `on`: a build says, in one line, when objects of the program may point at each other in a loop, which
  the collector then looks for. The program is right as it is. Nothing is said when nothing that runs can close such a loop: no
  object is made that could be in one, and nothing is written into a collection that could hold anything. `off` hides only that note;
  `--verbose` adds where the analysis stopped. Analysis still
  runs. A cached build can show the warning again, and `--gc static` still rejects unsupported programs.
* `gc-preallocate` defaults to `auto`. For a standalone native clang build with the audited runtime
  on a non-Windows host, `auto` can start these buffers at zero when the entire ordinary path passes
  the graph check. They can still grow on demand. A quota (including a device profile that sets one)
  or allocation failure injection restores the usual reserve at startup. Other builds, including
  `--gc reference`, retain their usual settings. `on` requests the usual reserve even after a successful check.

Override either setting for one command with `frog run --gc-warning on --gc-preallocate auto` or
`frog build --native --gc-warning off --gc-preallocate on`. These options change neither the GC threshold
nor the availability of explicit collection. A bytecode build does not carry them into FletVm. The
interpreter owns its memory domain; its own objects count towards its memory statistics.

Past the reserve the buffers grow. If the system itself refuses:

- a candidate that does not fit is not remembered (safe: it is only not traced; counted in `candidates_dropped`, and
  its next decrement proposes it again);
- a cell that does not fit on the marking stack is marked at once by recursion instead (the same result, a deeper C
  stack);
- a collection whose list cannot grow ends its walk by recursion and is given up before anything is freed: every count it
  took comes back, and the roots are dropped;
- a dead cell that does not fit in the dying queue is released at once, by recursion.

Outside a collection, what dies with a cell is released by a call of its own 32 levels deep (`-DFROGLET_RELEASE_DEPTH`),
then through that queue: a chain of a million objects, or maps in maps as deep, take no more of the C stack.

A collection is whole before anything it held is released: `clear`, `remove` and a value stored over another take out what
goes, close the gap, move the version, and release last. The end of an object of another language can call the program back,
and that code can read, fill or empty the same collection (`tests/foreign/rust-let-go-changes`).

The tests force each of these with `-DFROGLET_GC_NO_GROWTH -DFROGLET_GC_RESERVE_ENTRIES=4`.

## Leaks

Build with `-DFROGLET_TRACK_ALLOCATIONS` (the counted build of the tests and the benchmarks) and the world keeps a
registry of its live cells, by type:

- **"This block does not leak"**: `uint64_t mark = froglet_leak_mark();` … the block … then
  `froglet_leak_check(mark, line, context)` collects the cycles and reports each type of the cells born since the mark
  and still alive, as `"<count> <type>"` lines (`"3 Node"`, `"1 List<Node>"`, `"1 String"`), most numerous first (equal
  counts in the order their first cell was born, so the same program prints the same lines on every build), and
  returns their number. 0: the block left nothing.
- **Closing a world** (`froglet_world_close`, a library's `destroy`) reports what is still alive then as a leak, by
  type — with `FROGLET_LEAK_REPORT=1`, on stderr, or to the callback given.

The leak tests (`Tests/Froglet.Tests/CMemoryTests.cs`) cover simple and crossed cycles, closures capturing themselves,
closures stored in what they capture, mutable lists holding each other and themselves, a long-running program whose
peak must level off, and a page script's listeners (`FROGLET_DOM_MAX_LISTENERS`).

## The simulated machine

Off unless asked for. It exists to run a desktop build as a smaller device would, and to test what a program does when
it runs out.

**Quota.** Past `quota_bytes` an allocation fails with `FLET9030`. In a world with a quota (or injected failures),
`FLET9030` **can be caught** — running out is what is being simulated and the program is meant to recover; without one
it cannot, as on the virtual machine, where it is a .NET `OutOfMemoryException`. The pressure event comes before: when
the world crosses `pressure_percent` of its quota, at the next safe point (a library call's return, an entry point's
return, `memory.collect()`), the collector runs, then the host's handler (`froglet_world_set_pressure_handler`,
`<lib>_memory_on_pressure`), and `memory.underPressure()` answers true once. It is armed again once the world is a tenth
below the mark.

**Injected failures.** `FROGLET_FAIL_ALLOC_AT=N` fails the N-th allocation; `FROGLET_FAIL_ALLOC_ONE_IN=N` with a seed
fails one in N at random, the same sequence on every platform. The test `NoPathCrashesWhenAnAllocationFails` runs every
example program and every benchmark kernel with each of its first 64 allocations failing, a sample of the later ones,
and five seeds, under ASan and UBSan: no run may crash, and none may leave a cell alive.

**Fuel.** Built with `-DFROGLET_FUEL`, the emitted code charges each function's entry 1 and each taken back edge the
length of its loop in bytecode instructions — exactly what the IL tier's `FletIlBudgetMode.Safe` charges, at the same
places, so the two run out at the same back edge with the same count (`NativeFuelRunsOutWhereTheIlTiersSafeBudgetDoes`).
A tick is a library's exported call or a program's entry point. Past the budget the code fails with `FLET5001`
("Instruction budget of N was exceeded."), which no handler catches (as on the IL tier); the world is ready for the
next tick, which starts with its whole budget. The virtual machine counts every instruction instead (its
`InstructionBudget`), so a budget that is enough for a program on the VM is not always enough under Safe counting:
compare natively with the IL tier, and with the VM only "runs out or not" on programs well away from the limit.
Without `-DFROGLET_FUEL` every charge is the constant 0 and compiles to nothing; with it, the cost is in
[the measurements](#measurements).

**Slowdown.** `slowdown_percent` makes each tick last that many percent longer, by a busy wait after it (a slower
processor is busy too; a sleep would hand the time to the host's other threads).

### Device profiles

`FROGLET_DEVICE_PROFILE=<name>`, or `config.profile`. A profile sets what is not set otherwise. They are a simulation,
chosen by hand, not a measurement of a device:

| profile | quota | fuel per tick | slowdown |
|---|---|---|---|
| `phone-low` | 16 MiB | 2 000 000 | 300 % (4× slower) |
| `phone` | 64 MiB | 10 000 000 | 100 % (2×) |
| `tablet` | 128 MiB | 20 000 000 | 50 % |
| `desktop` | off | off | off |

The fuel of a profile only applies to a build with `-DFROGLET_FUEL`.

## Platforms

Linux, macOS, iOS and Android (clang, gcc), Windows (MinGW gcc, clang; the runtime's C is also MSVC-clean C11) and
WebAssembly (Emscripten, WASI). mimalloc supports all of them; on WebAssembly and 32-bit targets a quota is never an
arena (reserving there is committing). The usable size of a `malloc` block comes from `malloc_usable_size` (glibc,
bionic, Emscripten), `_msize` (Windows), `malloc_size` (Apple), and from a header of the runtime's own elsewhere.
Worker threads close the world they opened when they end (a pthread key, or a fiber-local slot on Windows).

## Measurements

Linux x86-64, gcc 14, `Tools/FrogletBenchmarks --kernel all --runs 3` (39 kernels, medians, geometric means of the
native column's ratio; the IL column is the control for machine drift), 2026-12-02:

| build | time | peak resident memory |
|---|---|---|
| this runtime on `malloc`, against the runtime before | ×1.018 (IL ×0.981) | ×1.009 |
| the same with the automatic trim (once per 100 ms at most), 2026-12-03 | ×1.022 (IL ×0.991); ×1.015 on the 13 kernels of 1 ms or more | ×1.007 |
| this runtime on mimalloc, against the runtime before | ×0.996 (IL ×0.983) | ×1.26: +350 KiB fixed per process; `list` 4.2 → 9.0 MB, `slot-map` 3.5 → 6.1 MB (large arrays that grow by `realloc`: glibc remaps them in place, mimalloc copies) |
| mimalloc with `-DFROGLET_FUEL` (no budget), against mimalloc | ×1.36; ×8.5 at worst (`structs`: a tight loop the fuel's global counter keeps the compiler from optimising), ×2–3.5 on other small loops | ×1.01 |
| the cell pool off (`FROGLET_POOL_CAPACITY=0`), 12 allocating kernels | ×1.026 (mimalloc), ×1.036 (`malloc`); `map-string` ×1.39, `strings` ×1.13–1.16 | ×1.00 |

The kernels under 0.3 ms (`structs`, `nested`, `step`, `control`) move by 20–40 % from one run to the next, a few
microseconds: their ratios are noise. So: the counters cost nothing measurable; mimalloc buys no speed on Linux and costs memory on growing collections
(on Windows mimalloc is faster and a program built there takes it: *Which allocator a build uses*); the cell pool still pays
for itself in front of either allocator and is kept; fuel is for simulation and untrusted runs, not for shipping builds.
`MIMALLOC_PURGE_DELAY=0` brings `list` back to 6.9 MB but is four times slower there, so it is not set; mimalloc's
`arena_eager_commit` is turned off by the runtime (it alone took `list` from 2.6 to 6.3 MB at a small scale).
