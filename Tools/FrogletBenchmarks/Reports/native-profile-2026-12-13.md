# Where the native C still spends on memory: a profile of the suite's kernels, 2026-12-13

Froglet `main` at `a7f469e7`, the native C column of `Tools/FrogletBenchmarks -- --kernel <batch> --columns c --runs 1
--warmups 2 --repeats 5`, on the Windows PC (clang 23.1.7 targeting MSVC, malloc), because the agents machine's disk
was full. Each row is one counted pass of the kernel at its suite iteration count, after the warm-up: reference
counts raised and dropped on counted cells (`froglet_retain` and `froglet_release` past their scalar and frame
tests), cells born (strings, records, lists, maps), cells the pool handed back, and blocks taken from the allocator.
The counters exist only in the counted build (`FROGLET_TRACK_ALLOCATIONS`), never in a timed one; the suite's
`.tsv` carries them as its last three columns.

The question was which of seven optimizations would pay: reference-count elision, escape analysis, records inline
in lists, generic specialization and inlining, string storage, in-place reuse of a uniquely held value, and
profile-guided compilation in the JIT.

## Rows with any traffic

29 of the 39 kernels do no reference counting and allocate nothing in a steady pass: escape analysis (frame
objects, closures and capture cells), virtual records, records held inline in typed lists and in records, stack
string buffers, views of literals and in-place reuse of persistent collections are already in the backend.

| kernel | iterations | ms | ns/iter | retains/iter | releases/iter | born/iter | reused/iter | blocks |
|---|---|---|---|---|---|---|---|---|
| record-list | 150000 | 1.174 | 7.8 | 0.000 | 0.004 | 0.004 | 0.004 | 4095 |
| map-string | 150000 | 5.913 | 39.4 | 1.003 | 2.003 | 1.000 | 1.000 | 8 |
| persistent-list | 100000 | 6.561 | 65.6 | 0.016 | 1.057 | 0.017 | 0.017 | 34737 |
| persistent-map | 100000 | 34.310 | 343.1 | 0.016 | 1.266 | 0.016 | 0.016 | 167091 |
| ecs | 40 | 0.292 | 7305.0 | 277.175 | 276.925 | 0.775 | 0.750 | 106 |
| dispatch | 200000 | 0.298 | 1.5 | 0.016 | 0.016 | 0.000 | 0.000 | 5 |
| result | 60000 | 0.221 | 3.7 | 0.194 | 0.194 | 0.000 | 0.000 | 0 |
| strings | 200000 | 10.078 | 50.4 | 1.000 | 2.000 | 1.000 | 1.000 | 0 |
| string-build | 500000 | 1.200 | 2.4 | 0.016 | 0.031 | 0.047 | 0.047 | 0 |
| text | 200000 | 15.032 | 75.2 | 0.000 | 4.000 | 0.000 | 0.000 | 0 |

The 29 others (integer, control, calls, widths, float, units, closures, refs, record, state, step, nested,
allocation, list, particles, sort, slices, map-int, deque, priority-queue, set-int, sorted-map, slot-map, methods,
objects, structs, enums, optional, exceptions) count zero on every column but blocks, which is the list or table
they build once.

## What it says about each optimization

- **Strings** (strings, map-string, text): the only kernels with a cell born per iteration and three or four count
  changes. strings and map-string build a string that escapes only through an interpolation's `str` or as a map key.
- **Reference-count elision**: ecs raises and drops about 277 counts per frame (about one per entity); text drops
  four counts per iteration on strings that live in stack buffers. Elsewhere the traffic is a few per thousand
  iterations.
- **Escape analysis of lists**: record-list builds a list per pass of 256 items and grows it 7 times (4 095 blocks).
- **Records inline in lists, in-place reuse**: present; particles, record-list's items and the persistent kernels'
  `current = current.set(...)` already hold or reuse their cells (the persistent kernels' blocks are the path copies
  that `saved` makes necessary).
- **Generic specialization and inlining**: no kernel shows a cost from it; clang inlines within the kernel's unit.
- **Profile-guided JIT**: outside the C backend (the FletVm JIT and tier).
