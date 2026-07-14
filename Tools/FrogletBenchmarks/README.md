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

The typed IL backend also supports exact-width signed and unsigned integers plus `Float32`/`Float64`, but this first
kernel intentionally keeps the original `Int` workload for stable historical comparisons. Numeric-width and
floating-point kernels should be reported separately rather than merged into this baseline.
