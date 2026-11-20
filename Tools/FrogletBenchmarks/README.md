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

The typed IL backend also supports exact-width signed and unsigned integers plus `Float32`/`Float64`, but this first
kernel intentionally keeps the original `Int` workload for stable historical comparisons. Numeric-width and
floating-point kernels should be reported separately rather than merged into this baseline.
