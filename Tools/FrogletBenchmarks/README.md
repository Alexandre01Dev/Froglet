# Froglet Runtime Benchmarks

This console project compares one deterministic integer kernel across native C#, typed Froglet IL, the Froglet VM,
and Python. Compilation, IL emission, process startup, and Python startup are excluded from measured samples. Every
runtime performs warmup runs, reports the median and minimum duration, and must produce the same checksum.

Run a Release benchmark from the repository root:

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks/FrogletBenchmarks.csproj
```

Tune the workload or select a Python executable when needed:

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks/FrogletBenchmarks.csproj -- \
  --iterations 1000000 --warmups 5 --repeats 10 --python /usr/bin/python3
```

`FROGLET_PYTHON` can replace `--python`. The benchmark intentionally measures language/runtime loop overhead; it is
not a rendering, ECS, garbage-collection, or native-call benchmark. Add separate kernels for those workloads rather
than drawing general engine conclusions from this first arithmetic comparison. The initial IL tier does not yet
include instruction-budget polling; that cost must be measured when backedge polling is implemented.

## Kernels

`--kernel integer` (the default) runs integer arithmetic in a loop. `--kernel allocation` builds a record, a
copy-with update and a list per iteration and drops them, which is the shape of a frame that allocates. They
answer different questions and are never merged into one table; Python runs only for the integer kernel,
because its allocation behaviour is a separate question.

The C# side of the allocation kernel allocates on purpose — a record, its copy and an array per iteration.
Writing it with structs and no allocation would measure a different program and flatter C# for a choice
Froglet cannot make today.

## Recorded measurements

Kept here so a later change has something to be compared against, not as a claim about the engine. The kernel
is integer arithmetic only: it contains no unit literal, function value, record or enum, so it says nothing
about whether those constructs reach the IL tier — only how fast each runtime executes the same loop.

**2026-11-20**, macOS 27.0 arm64, .NET SDK 10.0.103, Release, `--iterations 2000000 --warmups 3 --repeats 7`,
on a developer machine running other work at the same time (so treat the absolute times as an order of
magnitude, and the comparison between columns as the result).

| Runtime | before `9f53081c` | after | ratio |
|---|---|---|---|
| Native C# | 2 193 ms | 2 199 ms | 1.00 |
| Froglet IL | 3 079 ms | 3 070 ms | 1.00 |
| **Froglet VM** | **751 519 ms** | **397 134 ms** | **1.89** |
| Python 3 | 119 082 ms | 120 212 ms | 1.00 |
| ns per bytecode instruction | 22.10 | 11.68 | 1.89 |

The VM nearly halved when `FletValue` went from 72 to 24 bytes, which is what a struct copied on every push,
argument pass and return would be expected to do. The three other columns moved by less than 1%, and none of
them touches that struct in its hot loop, so they act as controls: the change is not machine drift.

Read with one caution. The two trees compared were `32765a30` and `57221202`, which differ by more than the
value layout — they also differ by the IL lowering lots that followed. Those lots change *which* functions
reach the IL tier, not how the VM represents a value, and the IL column being identical is consistent with
that. A measurement isolating a single commit would need its own run.

What this benchmark does not measure, and what matters most for the native port: the gap between the two
Froglet columns is about 129x here. Every fallback closed in the IL backend moves a function from the slower
column to the faster one, which is the value of that work — not a speed-up of code that already compiled.

### The allocation kernel, 2026-11-20

Same machine and settings as above, `--kernel allocation --iterations 300000 --warmups 3 --repeats 7`.

| Runtime | Median | vs C# | Allocated | vs C# | Bytes per iteration |
|---|---|---|---|---|---|
| Native C# | 4.535 ms | 1.00 | 33 600 000 B | 1.00 | 112 |
| Froglet IL | 180.802 ms | **39.87** | 408 000 000 B | **12.14** | 1 360 |
| Froglet VM | 401.821 ms | 88.61 | 494 400 960 B | 14.71 | 1 648 |

For comparison the integer kernel allocates **nothing** at all: 0 B for native C# and for Froglet IL, 960 B
for the VM over two million iterations. It was therefore structurally unable to say anything about the cost
of the collector, and the 1.41x it reports for the IL tier must not be quoted as "Froglet's speed".

Three things this table says, which the first one could not:

1. **The IL tier is 40x native C# on work that builds data**, not 1.4x. The gap between the two figures is
   the whole difference between an allocation-free loop and a frame that allocates.
2. **The headroom is not in the interpreter.** Between IL and the VM there is 2.2x here, against roughly 130x
   on the integer kernel. Removing interpretation buys almost nothing on this workload; what costs is how
   much is allocated and how values are represented.
3. **Froglet allocates about 12x the bytes C# does for the same logical work** — 1 360 against 112 per
   iteration. That number, not a duration, is the target: escape analysis and a frame arena attack it
   directly, and so would native structs in a future backend.

What this does not establish: how much of the 40x is the collector and how much is the dynamic path through
the runtime helpers. Allocating 12x the bytes does not account for 40x the time on its own, so some of it is
dispatch and boxing. Separating the two needs a third measurement, not an argument.

### Where the allocation goes, and what came off it, 2026-11-20

The allocation kernel was taken apart one operation at a time, measuring bytes rather than time: allocation is
exact and reproducible, where the clock on this machine is not. Each variant adds one operation to the one
above it, 200 000 iterations, IL backend.

| Variant | Bytes per iteration | Added |
|---|---|---|
| empty loop | 0 | — |
| + a record of 2 fields | 104 | 104 |
| + a `with` update | 208 | 104 |
| + a list of 3 | 344 | 136 |

The empty loop allocating **nothing** is worth stating on its own: the typed IL tier has no per-iteration
overhead of its own. Everything measured here is the representation of the data.

Reading the numbers gave the shape of a record exactly: **56 + 24n bytes**, where 56 is the record object plus
an array header and 24 is one `FletValue`. A record of 0 fields costs 56, one field 80, two 104. Reading a
field costs nothing. So for a two-field record, 48 bytes are the data and 56 are overhead, against 32 bytes in
all for the equivalent C# record.

Two copies were removed on the strength of that:

1. **A record copied the field array it was handed.** Both backends had just built that array for the purpose,
   so every record allocated two arrays where one was needed, and an update allocated three — `WithField`
   cloned, then the rebuild copied the clone. Comparing, hashing or printing a record also built a second
   record value, array copy included.
2. **A list held two arrays of identical content.** The elements arrived as an array and were copied into a
   `List<FletValue>`, which cost its own object as well. A list of three went from 264 bytes to 136.

The same copy was then found on the enum path, which `Result` goes through, so it is paid by any program that
propagates an error. An enum value costs **64 + 24n bytes** — eight more than a record, because it holds two
strings where a record holds one definition reference — and the payload array was copied exactly as the record
fields were. Measured before and after, same probe:

| Variant | Before | After |
|---|---|---|
| a variant carrying nothing | 64 | 64 |
| a variant carrying one value | 136 | **88** |
| a variant carrying two | 184 | **112** |

A variant carrying nothing does not move, and that is not an oversight: the copy it avoided was already free,
since copying an empty array returns the shared empty one. The backend still builds a zero-length array to
make the call, which is what the 64 bytes are.

| Stage | IL median | VM median | Allocated by either | vs C# |
|---|---|---|---|---|
| start of 2026-11-20 | 180.8 ms | 401.8 ms | 408 000 000 B | 12.14 |
| after the type-name prefix fix | 143.6 ms | 351.0 ms | 216 000 000 B | 6.43 |
| after resolved type contracts | 114.7 ms | 295.2 ms | 216 000 000 B | 6.43 |
| after record array ownership | 79.3 ms | 221.3 ms | 141 600 000 B | 4.21 |
| after list array ownership | **72.4 ms** | **218.7 ms** | **103 200 000 B** | **3.07** |

The integer kernel is the control and did not move: 1.43x native C#, 0 bytes allocated by either backend, with
Python at 55x for scale.

What remains is no longer a copy; it is the representation. At 344 bytes per iteration against C#'s 112, the
residual is the uniform 24-byte `FletValue` and one object header per record and per list. Closing that gap
means typed field storage — a record of two `Int` fields holding two `long`s — which is a different
representation of a record, not a copy to delete, and the thing a native backend would get for free.

The typed IL backend also supports exact-width signed and unsigned integers plus `Float32`/`Float64`, but this first
kernel intentionally keeps the original `Int` workload for stable historical comparisons. Numeric-width and
floating-point kernels should be reported separately rather than merged into this baseline.
