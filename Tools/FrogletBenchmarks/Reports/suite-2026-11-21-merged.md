# Froglet benchmark suite, 2026-11-21

Every kernel below is one Froglet program run on the three Froglet tiers — the bytecode VM, the typed IL tier and the native C backend — against a same-program C# counterpart and one or more hand-written C counterparts. Every column that has a figure returned the same checksum as C# on every run; a column that did not is shown without a figure, with the reason.

| | |
|---|---|
| Date | 2026-11-21 14:05 (UTC+01:00) |
| Machine | Apple M1 Pro, 8 logical cores, 16 GB |
| Operating system | macOS 27.0 (Darwin 27.0.0), arm64 |
| .NET | .NET 10.0.3, Release build, workstation GC (interactive latency mode) |
| C compiler | Apple clang version 21.0.0 (clang-2100.4.1.1), `-std=c11 -O2` |
| Commit | 51b7d64f |
| Settings | 3 runs × (3 warm-ups + 7 samples), iteration scale 1 |
| Duration | 3.1 min |

Reproduce with:

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel all --report /private/tmp/claude-501/-Users-alexandre-RiderProjects-FrogEngine-Csharp/0fdf46ed-e2e0-4550-afb7-e342ad048c4d/scratchpad/suite-latest.md
```

## How to read it

- **Time** is the median of the run medians; the range in parentheses is the lowest and highest run median. Each run measures every column once in the same order, after its own warm-ups, so the spread is what one figure would hide.
- **vs C#** divides a column by C# run by run — both saw the same machine at the same moment — and gives the median of those ratios with their range. **vs C** does the same against the kernel's reference hand-written C: its optimised counterpart when it has one, otherwise its idiomatic one.
- **Allocated** is what one pass took from the heap, measured once because it is exact: `GC.GetAllocatedBytesForCurrentThread` for the .NET columns, the runtime's own counters in a separately built binary for the emitted C (so the timed binary carries no counters). Hand-written C allocates with `malloc`, which those counters never see, so it is *unmeasured*, not zero.
- A native figure is refused outright if the counted binary ended with a live cell.
- The .NET columns run in one process. On the first run each one keeps warming up for at least 250 ms, so tiered compilation has promoted the C# kernel and the runtime's own helpers to optimised code before the first sample; a fixed handful of sub-millisecond warm-ups would end before that and measure tier-0 code. The C binaries need no such warm-up beyond their own.
- **Absent** columns say why: *refused* is a backend declining the kernel at compile time with its stable code (`FLETIL…`, `FLETC…`); *failed* is a column that ran but cannot be believed.
- Hand-written C is labelled by how it was written. *Runtime-shaped* keeps the representation the Froglet program implies — heap records, heap strings, heap environments. *Idiomatic* is what a C programmer writes for this program. *Optimised* is the same program after a C programmer removed something it does not need, and is the floor. All of them use the runtime's checked arithmetic, so overflow is reported as Froglet reports it rather than wrapped.
- The C# counterparts allocate where Froglet allocates — a record, a class instance, an enum value, a string — because a struct-only C# version would be a different program. They are otherwise idiomatic and untuned.
- The machine was a developer machine with other work running: read the absolute times as an order of magnitude and the ratios, with their ranges, as the result.

## Summary

Geometric means of the per-kernel ratios. Each row covers only the kernels that column ran, so rows with different counts cover different programs; the second table compares the tiers on common ground.

| Column | Kernels | vs C# | vs C |
|---|---|---|---|
| C# | 31 of 31 | **1.00x** | **2.57x** |
| Froglet VM | 31 of 31 | **43.3x** | **112x** |
| Froglet IL | 31 of 31 | **2.04x** | **5.19x** |
| Froglet native C | 25 of 31 | **0.32x** | **0.89x** |
| C by hand, reference (optimised, else idiomatic) | 31 of 31 | **0.39x** | **1.00x** |
| C by hand, idiomatic | 24 of 31 | **0.52x** | **1.01x** |
| C by hand, runtime-shaped | 8 of 31 | **2.32x** | **10.3x** |

### The three tiers on the kernels all of them ran (25)

`integer`, `control`, `calls`, `widths`, `float`, `units`, `record`, `state`, `step`, `nested`, `allocation`, `list`, `particles`, `record-list`, `sort`, `slices`, `map-int`, `map-string`, `enums`, `optional`, `result`, `exceptions`, `strings`, `string-build`, `text`.

| Column | vs C# | vs C |
|---|---|---|
| C# | **1.00x** | **2.71x** |
| Froglet VM | **32.2x** | **88.1x** |
| Froglet IL | **1.87x** | **5.02x** |
| Froglet native C | **0.32x** | **0.89x** |
| C by hand, reference (optimised, else idiomatic) | **0.37x** | **1.00x** |
| C by hand, idiomatic | **0.47x** | **1.01x** |
| C by hand, runtime-shaped | **2.29x** | **7.68x** |

### Between the tiers

| Ratio | Kernels | Geometric mean | Range of kernels |
|---|---|---|---|
| VM ÷ IL | 31 | **21.4x** | 0.56x (`slices`) to 390x (`nested`) |
| IL ÷ native C | 25 | **5.67x** | 0.76x (`state`) to 551x (`slices`) |
| VM ÷ native C | 25 | **101x** | 12.5x (`strings`) to 832x (`particles`) |

### By aspect, against C#

| Aspect | Kernels | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|
| Scalars and control flow | 5 | 33.1x | 2.04x | 0.70x | 0.68x |
| Functions | 3 | 62.9x | 3.65x | 1.76x (1) | 0.45x |
| Records | 5 | 54.3x | 0.33x | 0.16x | 0.19x |
| Collections | 7 | 40.7x | 4.44x | 0.28x | 0.28x |
| Classes, interfaces and structs | 4 | 206x | 2.12x | — | 0.70x |
| Sum types and errors | 4 | 26.6x | 2.34x | 0.20x | 0.15x |
| Strings and text | 3 | 8.79x | 2.95x | 0.44x | 1.64x |

A cell is the geometric mean over the kernels that column ran, with their count when it is not all of them.

## Every kernel at a glance

Ratios against C#; C# itself in milliseconds. A code is a refusal, with its message under [Refusals](#refusals).

| Kernel | Aspect | C# | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|---|
| [`integer`](#integer) | Scalars and control flow | 1.09 ms | 36.7x | 1.42x | 0.93x | 0.92x |
| [`control`](#control) | Scalars and control flow | 0.151 ms | 94.1x | 1.02x | 0.33x | 0.34x |
| [`widths`](#widths) | Scalars and control flow | 2.57 ms | 23.0x | 1.14x | 0.52x | 0.41x |
| [`float`](#float) | Scalars and control flow | 4.21 ms | 14.7x | 1.03x | 1.03x | 1.02x |
| [`units`](#units) | Scalars and control flow | 1.11 ms | 33.8x | 20.8x | 1.05x | 1.09x |
| [`calls`](#calls) | Functions | 0.545 ms | 43.0x | 1.57x | 1.76x | 1.57x |
| [`closures`](#closures) | Functions | 1.02 ms | 23.8x | 30.3x | `FLETC1501` | 0.053x |
| [`refs`](#refs) | Functions | 0.226 ms | 244x | 1.02x | `FLETC1501` | 1.09x |
| [`record`](#record) | Records | 2.92 ms | 47.6x | 0.21x | 0.16x | 0.21x |
| [`state`](#state) | Records | 2.01 ms | 64.3x | 0.18x | 0.24x | 0.26x |
| [`step`](#step) | Records | 1.94 ms | 74.6x | 0.76x | 0.25x | 0.32x |
| [`nested`](#nested) | Records | 1.84 ms | 44.2x | 0.11x | 0.11x | 0.13x |
| [`allocation`](#allocation) | Records | 4.96 ms | 46.8x | 1.28x | 0.096x | 0.097x |
| [`list`](#list) | Collections | 1.87 ms | 62.5x | 2.10x | 0.36x | 0.43x |
| [`particles`](#particles) | Collections | 2.13 ms | 57.5x | 1.79x | 0.069x | 0.060x |
| [`record-list`](#record-list) | Collections | 1.58 ms | 51.1x | 1.97x | 0.43x | 0.45x |
| [`sort`](#sort) | Collections | 1.38 ms | 56.9x | 1.95x | 1.22x | 0.82x |
| [`slices`](#slices) | Collections | 2.93 ms | 13.2x | 23.9x | 0.043x | 0.039x |
| [`map-int`](#map-int) | Collections | 1.60 ms | 99.4x | 19.4x | 0.31x | 0.19x |
| [`map-string`](#map-string) | Collections | 6.25 ms | 13.5x | 5.12x | 0.76x | 1.85x |
| [`methods`](#methods) | Classes, interfaces and structs | 0.252 ms | 279x | 1.02x | `FLETC1501` | 0.98x |
| [`objects`](#objects) | Classes, interfaces and structs | 0.762 ms | 83.0x | 1.29x | `FLETC1501` | 0.17x |
| [`dispatch`](#dispatch) | Classes, interfaces and structs | 0.346 ms | 107x | 1.98x | `FLETC1501` | 1.35x |
| [`structs`](#structs) | Classes, interfaces and structs | 0.109 ms | 720x | 7.76x | `FLETC1501` | 1.05x |
| [`enums`](#enums) | Sum types and errors | 1.04 ms | 85.9x | 2.45x | 0.30x | 0.19x |
| [`optional`](#optional) | Sum types and errors | 0.522 ms | 81.9x | 3.45x | 1.11x | 0.94x |
| [`result`](#result) | Sum types and errors | 1.06 ms | 54.3x | 2.72x | 0.19x | 0.15x |
| [`exceptions`](#exceptions) | Sum types and errors | 31.62 ms | 1.32x | 1.31x | 0.024x | 0.019x |
| [`strings`](#strings) | Strings and text | 7.97 ms | 8.57x | 2.86x | 0.68x | 2.70x |
| [`string-build`](#string-build) | Strings and text | 8.42 ms | 9.87x | 2.22x | 0.21x | 3.28x |
| [`text`](#text) | Strings and text | 17.08 ms | 8.03x | 4.02x | 0.62x | 0.50x |

## Refusals

What each backend declined, in its own words. This list is the coverage gap of each tier, kernel by kernel; the VM and C# run everything.

| Kernel | Column | Code | Reason |
|---|---|---|---|
| `closures` | Froglet native C | `FLETC1501` | The C backend has no representation for 'fun(Int): Int' (parameter 0); scalars only for now. |
| `refs` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Ref<Int64>' (parameter 0); scalars only for now. |
| `methods` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Counter' (parameter 0); scalars only for now. |
| `objects` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Vector' (return type); scalars only for now. |
| `dispatch` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Square' (return type); scalars only for now. |
| `structs` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Vec2' (parameter 0); scalars only for now. |

By code:

- Froglet native C: `FLETC1501` — 6: `closures`, `refs`, `methods`, `objects`, `dispatch`, `structs`

### Failures

None: every column that compiled ran, agreed with C# on every run, and the emitted C left no live cell.

## Kernels

### Scalars and control flow

#### integer

Checked integer arithmetic in a `while` loop. Allocates nothing; the control every other row is read against.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 1 000 000 iterations · checksum `143997165`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.09 (1.08–1.09) | 1.00x (1.00x–1.00x) | 1.09x (1.07x–1.09x) | 0 B | 0 |
| Froglet VM | 39.92 (39.70–40.13) | 36.7x (36.6x–36.8x) | 39.9x (39.3x–40.2x) | 0 B | 0 |
| Froglet IL | 1.54 (1.54–1.54) | 1.42x (1.41x–1.42x) | 1.55x (1.51x–1.55x) | 0 B | 0 |
| Froglet native C | 1.01 (1.00–1.01) | 0.93x (0.92x–0.93x) | 1.01x (0.98x–1.02x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.995 (0.993–1.02) | 0.92x (0.91x–0.93x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `for` loop over `long`.
- **C by hand** (idiomatic): The same loop with the runtime's checked helpers.
- **Froglet VM**: 17 000 020 bytecode instructions per pass, 2.35 ns each.
- **Between the tiers**: the VM takes 25.9x the IL tier's time; the IL tier 1.53x native C's.

#### control

`for` over an integer range with `continue`, an inner `for … step 3` with `break`, a literal `match` and an `if` expression.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/control.flet) · 32 000 iterations · checksum `218180`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.151 (0.151–0.151) | 1.00x (1.00x–1.00x) | 2.96x (2.91x–2.97x) | 0 B | 0 |
| Froglet VM | 14.25 (14.18–14.54) | 94.1x (93.9x–96.2x) | 279x (278x–280x) | 0 B | 0 |
| Froglet IL | 0.153 (0.153–0.154) | 1.02x (1.01x–1.02x) | 3.01x (2.97x–3.01x) | 0 B | 0 |
| Froglet native C | 0.050 (0.050–0.050) | 0.33x (0.33x–0.33x) | 0.98x (0.96x–0.98x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.051 (0.051–0.052) | 0.34x (0.34x–0.34x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `for` loops, `continue`/`break`, a switch expression and the conditional operator.
- **C by hand** (idiomatic): `for` loops, a `switch` and the ternary operator.
- **Froglet VM**: 4 386 828 bytecode instructions per pass, 3.25 ns each.
- **Between the tiers**: the VM takes 92.9x the IL tier's time; the IL tier 3.07x native C's.

#### widths

`UInt8`, `UInt16`, `UInt32` and `Int32` locals updated with mixed-width arithmetic; every assignment back to a narrow type is range-checked.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/widths.flet) · 400 000 iterations · checksum `1193690481`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.57 (2.55–2.60) | 1.00x (1.00x–1.00x) | 2.45x (2.43x–2.48x) | 0 B | 0 |
| Froglet VM | 58.97 (58.81–71.51) | 23.0x (22.7x–27.9x) | 56.2x (56.1x–68.2x) | 0 B | 0 |
| Froglet IL | 2.93 (2.93–2.94) | 1.14x (1.13x–1.15x) | 2.79x (2.79x–2.80x) | 0 B | 0 |
| Froglet native C | 1.34 (1.33–1.34) | 0.52x (0.51x–0.52x) | 1.27x (1.27x–1.28x) | 0 B | 0 |
| C by hand *(idiomatic)* | 1.05 (1.05–1.05) | 0.41x (0.40x–0.41x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `byte`, `ushort`, `uint` and `int` with the explicit narrowing casts C# requires.
- **C by hand** (idiomatic): `uint8_t` … `int32_t`, with Froglet's narrowing range checks written out.
- **Froglet VM**: 19 610 596 bytecode instructions per pass, 3.01 ns each.
- **Between the tiers**: the VM takes 20.2x the IL tier's time; the IL tier 2.20x native C's.

#### float

A non-linear spring integrated with `Float`s: a division, multiplications and additions per step. Returns the `Float`, compared by bit pattern.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/float.flet) · 300 000 iterations · checksum `123453.0984183558 (bits 0x40FE23D1931F2038)`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.21 (4.19–4.22) | 1.00x (1.00x–1.00x) | 0.98x (0.98x–0.98x) | 0 B | 0 |
| Froglet VM | 61.82 (61.48–61.96) | 14.7x (14.7x–14.7x) | 14.4x (14.3x–14.4x) | 0 B | 0 |
| Froglet IL | 4.33 (4.32–4.33) | 1.03x (1.02x–1.03x) | 1.01x (1.01x–1.01x) | 0 B | 0 |
| Froglet native C | 4.32 (4.31–4.33) | 1.03x (1.02x–1.03x) | 1.01x (1.00x–1.01x) | 0 B | 0 |
| C by hand *(idiomatic)* | 4.30 (4.29–4.30) | 1.02x (1.02x–1.02x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `double` arithmetic in the same order (RyuJIT does not fuse multiply-adds).
- **C by hand** (idiomatic): The same `double`s with the division checked and `FP_CONTRACT OFF`, so no multiply-add is fused.
- **Froglet VM**: 13 200 031 bytecode instructions per pass, 4.68 ns each.
- **Between the tiers**: the VM takes 14.3x the IL tier's time; the IL tier 1.00x native C's.

#### units

`Duration` and `Angle` accumulators (`16ms`, `3deg`) compared against `1s` and `360deg`. Both are erased to `Float` at runtime.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/units.flet) · 800 000 iterations · checksum `12806666`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.11 (1.11–1.13) | 1.00x (1.00x–1.00x) | 0.92x (0.92x–0.93x) | 0 B | 0 |
| Froglet VM | 37.62 (37.55–37.73) | 33.8x (33.4x–34.0x) | 30.9x (30.9x–31.1x) | 0 B | 0 |
| Froglet IL | 23.17 (23.09–23.19) | 20.8x (20.5x–20.9x) | 19.0x (19.0x–19.2x) | 0 B | 0 |
| Froglet native C | 1.17 (1.16–1.18) | 1.05x (1.03x–1.06x) | 0.96x (0.95x–0.97x) | 0 B | 0 |
| C by hand *(idiomatic)* | 1.21 (1.21–1.22) | 1.09x (1.08x–1.09x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `double` seconds and radians, the literals normalised exactly as the lexer does.
- **C by hand** (idiomatic): `double` seconds and radians with the lexer's normalisation.
- **Froglet VM**: 20 155 764 bytecode instructions per pass, 1.87 ns each.
- **Between the tiers**: the VM takes 1.63x the IL tier's time; the IL tier 19.9x native C's.

### Functions

#### calls

Doubly recursive `fib(10 + i % 8)`: about 1 650 calls per iteration, nothing allocated. Function-call cost alone.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/calls.flet) · 300 iterations · checksum `151925`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.545 (0.544–0.551) | 1.00x (1.00x–1.00x) | 0.64x (0.63x–0.64x) | 0 B | 0 |
| Froglet VM | 23.67 (22.62–23.76) | 43.0x (41.5x–43.6x) | 27.5x (26.2x–27.7x) | 0 B | 0 |
| Froglet IL | 0.857 (0.856–0.858) | 1.57x (1.55x–1.58x) | 1.00x (1.00x–1.00x) | 0 B | 0 |
| Froglet native C | 0.958 (0.956–0.961) | 1.76x (1.74x–1.76x) | 1.11x (1.11x–1.12x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.860 (0.857–0.862) | 1.57x (1.56x–1.58x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same recursive static method.
- **C by hand** (idiomatic): The same recursion, with checked addition.
- **Froglet VM**: 4 917 620 bytecode instructions per pass, 4.81 ns each.
- **Between the tiers**: the VM takes 27.6x the IL tier's time; the IL tier 0.89x native C's.

#### closures

A higher-order `apply(f, x)` called with a non-capturing lambda, a lambda capturing a loop-local (a fresh closure every iteration) and one mutating a captured accumulator.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/closures.flet) · 40 000 iterations · checksum `5836706`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.02 (1.02–1.04) | 1.00x (1.00x–1.00x) | 19.0x (18.6x–19.3x) | 3 520 024 B | 88 |
| Froglet VM | 24.34 (24.24–24.34) | 23.8x (23.3x–23.8x) | 449x (443x–451x) | 22 080 384 B | 552 |
| Froglet IL | 30.98 (30.87–31.02) | 30.3x (29.7x–30.4x) | 572x (564x–574x) | 59 840 272 B | 1496 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'fun(Int): Int' (parameter 0); scalars only for now. | | | | |
| C by hand, heap environments *(runtime-shaped)* | 1.20 (1.19–1.20) | 1.17x (1.14x–1.18x) | 21.9x (21.8x–22.2x) | unmeasured | — |
| C by hand, optimised | 0.054 (0.054–0.055) | 0.053x (0.052x–0.054x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `Func<long, long>` lambdas: the loop-local capture allocates a closure and a delegate per iteration, as Froglet allocates a cell.
- **C by hand, heap environments** (runtime-shaped): Function pointer plus environment; every captured variable in its own heap cell.
- **C by hand, optimised**: The same closures with their environments on the stack, since none escapes.
- **Froglet VM**: 2 000 028 bytecode instructions per pass, 12.17 ns each.
- **Between the tiers**: the VM takes 0.79x the IL tier's time.

#### refs

`bump(ref total, x)`: a function mutating its caller's locals through `ref` parameters.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/refs.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.226 (0.226–0.226) | 1.00x (1.00x–1.00x) | 0.92x (0.91x–0.92x) | 0 B | 0 |
| Froglet VM | 55.19 (54.69–55.30) | 244x (242x–245x) | 223x (223x–225x) | 0 B | 0 |
| Froglet IL | 0.231 (0.229–0.234) | 1.02x (1.01x–1.03x) | 0.94x (0.93x–0.95x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Ref<Int64>' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.246 (0.245–0.248) | 1.09x (1.08x–1.10x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `ref long` parameters.
- **C by hand** (idiomatic): Pointer parameters.
- **Froglet VM**: 7 000 025 bytecode instructions per pass, 7.88 ns each.
- **Between the tiers**: the VM takes 238x the IL tier's time.

### Records

#### record

A two-field record and a `with` copy built per iteration and dropped.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.92 (2.81–2.94) | 1.00x (1.00x–1.00x) | 4.77x (4.56x–4.80x) | 19 200 000 B | 64 |
| Froglet VM | 139.2 (139.0–139.4) | 47.6x (47.4x–49.6x) | 227x (226x–227x) | 62 400 000 B | 208 |
| Froglet IL | 0.599 (0.597–0.607) | 0.21x (0.20x–0.21x) | 0.97x (0.97x–0.99x) | 0 B | 0 |
| Froglet native C | 0.476 (0.476–0.478) | 0.16x (0.16x–0.17x) | 0.78x (0.77x–0.78x) | 0 B | 0 |
| C by hand, heap records *(runtime-shaped)* | 1.15 (1.15–1.15) | 0.39x (0.39x–0.41x) | 1.87x (1.86x–1.88x) | unmeasured | — |
| C by hand, optimised | 0.613 (0.613–0.616) | 0.21x (0.21x–0.22x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` and a `with` expression: two allocations per iteration.
- **C by hand, heap records** (runtime-shaped): Typed fields in reference-counted cells from a pool.
- **C by hand, optimised**: The records replaced by their fields, since they never escape.
- **Froglet VM**: 13 800 020 bytecode instructions per pass, 10.09 ns each.
- **Between the tiers**: the VM takes 233x the IL tier's time; the IL tier 1.26x native C's.

#### state

A record updated with `with` around a loop with branches: alive across the back edge and every join.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.01 (2.00–2.01) | 1.00x (1.00x–1.00x) | 3.80x (3.66x–3.83x) | 12 012 000 B | 40 |
| Froglet VM | 129.2 (129.2–129.3) | 64.3x (64.3x–64.5x) | 244x (236x–246x) | 76 838 400 B | 256 |
| Froglet IL | 0.370 (0.370–0.372) | 0.18x (0.18x–0.19x) | 0.70x (0.68x–0.70x) | 0 B | 0 |
| Froglet native C | 0.490 (0.490–0.491) | 0.24x (0.24x–0.25x) | 0.93x (0.90x–0.93x) | 0 B | 0 |
| C by hand, optimised | 0.529 (0.525–0.548) | 0.26x (0.26x–0.27x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` updated with `with`.
- **C by hand, optimised**: Three locals.
- **Froglet VM**: 12 002 878 bytecode instructions per pass, 10.77 ns each.
- **Between the tiers**: the VM takes 349x the IL tier's time; the IL tier 0.76x native C's.

#### step

`state = step(state)`: the same update done by a function, so the record crosses a call both ways every iteration.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.94 (1.93–1.97) | 1.00x (1.00x–1.00x) | 3.14x (3.14x–3.20x) | 12 012 000 B | 40 |
| Froglet VM | 144.9 (144.9–145.0) | 74.6x (73.7x–75.1x) | 236x (234x–236x) | 76 838 400 B | 256 |
| Froglet IL | 1.48 (1.48–1.49) | 0.76x (0.76x–0.77x) | 2.41x (2.39x–2.43x) | 0 B | 0 |
| Froglet native C | 0.492 (0.490–0.493) | 0.25x (0.25x–0.26x) | 0.80x (0.80x–0.80x) | 0 B | 0 |
| C by hand, optimised | 0.615 (0.615–0.619) | 0.32x (0.31x–0.32x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` passed to and returned from a static method.
- **C by hand, optimised**: A struct passed and returned by value.
- **Froglet VM**: 13 501 530 bytecode instructions per pass, 10.74 ns each.
- **Between the tiers**: the VM takes 97.9x the IL tier's time; the IL tier 3.01x native C's.

#### nested

A record holding two records, advanced by a function and bounced off four walls with `with` updates of the inner records.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/nested.flet) · 100 000 iterations · checksum `50407894`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.84 (1.84–1.85) | 1.00x (1.00x–1.00x) | 7.52x (7.41x–7.53x) | 7 235 888 B | 72 |
| Froglet VM | 81.53 (81.18–81.94) | 44.2x (43.8x–44.6x) | 330x (330x–333x) | 23 315 640 B | 233 |
| Froglet IL | 0.209 (0.208–0.210) | 0.11x (0.11x–0.11x) | 0.85x (0.84x–0.85x) | 0 B | 0 |
| Froglet native C | 0.205 (0.205–0.206) | 0.11x (0.11x–0.11x) | 0.84x (0.83x–0.84x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.246 (0.245–0.248) | 0.13x (0.13x–0.13x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Nested `sealed record`s with `with`.
- **C by hand** (idiomatic): Nested structs passed and returned by value.
- **Froglet VM**: 7 609 746 bytecode instructions per pass, 10.71 ns each.
- **Between the tiers**: the VM takes 390x the IL tier's time; the IL tier 1.02x native C's.

#### allocation

A record, a `with` copy and a list of three per iteration, then dropped: the shape of a frame that builds data.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.96 (4.90–13.01) | 1.00x (1.00x–1.00x) | 10.4x (10.2x–27.1x) | 33 600 000 B | 112 |
| Froglet VM | 229.4 (182.2–298.9) | 46.8x (14.0x–60.2x) | 479x (380x–624x) | 105 600 000 B | 352 |
| Froglet IL | 6.27 (6.12–6.64) | 1.28x (0.47x–1.34x) | 13.1x (12.7x–13.9x) | 28 800 000 B | 96 |
| Froglet native C | 0.476 (0.476–0.476) | 0.096x (0.037x–0.097x) | 0.99x (0.99x–0.99x) | 0 B | 0 |
| C by hand, optimised | 0.479 (0.479–0.480) | 0.097x (0.037x–0.098x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record`, its `with` copy and a `long[]` per iteration.
- **C by hand, optimised**: No records, and the list of three on the stack.
- **Froglet VM**: 17 100 020 bytecode instructions per pass, 13.42 ns each.
- **Between the tiers**: the VM takes 36.6x the IL tier's time; the IL tier 13.2x native C's.

### Collections

#### list

A `List<Int>` built with `add`, rewritten through its indices, then iterated.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `43197606`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.87 (1.49–3.61) | 1.00x (1.00x–1.00x) | 2.31x (1.85x–4.46x) | 8 389 040 B | 28 |
| Froglet VM | 114.6 (114.2–117.0) | 62.5x (31.6x–76.7x) | 142x (141x–144x) | 8 389 056 B | 28 |
| Froglet IL | 3.14 (3.14–4.56) | 2.10x (0.87x–2.44x) | 3.88x (3.87x–5.62x) | 8 389 088 B | 28 |
| Froglet native C | 0.666 (0.660–0.670) | 0.36x (0.18x–0.45x) | 0.82x (0.81x–0.83x) | 8 388 576 B | 28 |
| C by hand *(idiomatic)* | 0.810 (0.809–0.811) | 0.43x (0.22x–0.54x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List<long>`.
- **C by hand** (idiomatic): A growable `int64_t` array, doubled as it fills.
- **Froglet VM**: 16 200 044 bytecode instructions per pass, 7.08 ns each.
- **Between the tiers**: the VM takes 36.4x the IL tier's time; the IL tier 4.75x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### particles

1 000 records in a list, each replaced through its index by a `with` copy on every pass.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `498600`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.13 (2.10–2.15) | 1.00x (1.00x–1.00x) | 16.8x (16.5x–16.9x) | 9 648 600 B | 32 |
| Froglet VM | 121.4 (120.5–142.3) | 57.5x (57.0x–66.2x) | 956x (949x–1121x) | 31 353 320 B | 105 |
| Froglet IL | 3.85 (3.79–3.95) | 1.79x (1.78x–1.89x) | 30.3x (29.8x–31.1x) | 9 681 416 B | 32 |
| Froglet native C | 0.146 (0.145–0.149) | 0.069x (0.068x–0.069x) | 1.15x (1.14x–1.17x) | 32 704 B | 0.11 |
| C by hand, struct array *(idiomatic)* | 0.127 (0.127–0.127) | 0.060x (0.059x–0.061x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s, so every update allocates.
- **C by hand, struct array** (idiomatic): An array of structs updated in place.
- **Froglet VM**: 9 051 148 bytecode instructions per pass, 13.42 ns each.
- **Between the tiers**: the VM takes 32.0x the IL tier's time; the IL tier 26.0x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### record-list

A fresh list of 256 three-field records per pass, then scanned for a weighted total and a maximum.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/record-list.flet) · 150 000 iterations · checksum `14980227`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.58 (1.55–1.63) | 1.00x (1.00x–1.00x) | 2.21x (2.19x–2.24x) | 8 484 840 B | 57 |
| Froglet VM | 79.19 (73.76–84.76) | 51.1x (45.3x–53.7x) | 112x (101x–119x) | 26 427 960 B | 176 |
| Froglet IL | 3.16 (3.10–3.30) | 1.97x (1.94x–2.13x) | 4.34x (4.34x–4.67x) | 13 300 560 B | 89 |
| Froglet native C | 0.687 (0.685–0.693) | 0.43x (0.42x–0.45x) | 0.96x (0.94x–0.98x) | 7 132 320 B | 48 |
| C by hand *(idiomatic)* | 0.715 (0.707–0.727) | 0.45x (0.45x–0.46x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s per pass.
- **C by hand** (idiomatic): A growable array of structs per pass, doubled as `add` fills it.
- **Froglet VM**: 9 319 462 bytecode instructions per pass, 8.50 ns each.
- **Between the tiers**: the VM takes 24.0x the IL tier's time; the IL tier 4.60x native C's.
- **Froglet native C**: 585 cells reused from the pool per pass.

#### sort

A recursive Lomuto quicksort of a `List<Int>` filled by a linear congruential generator, then a position-weighted checksum.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/sort.flet) · 20 000 iterations · checksum `3990056178`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.38 (1.36–1.75) | 1.00x (1.00x–1.00x) | 1.22x (1.16x–1.55x) | 524 624 B | 26 |
| Froglet VM | 96.83 (78.47–170.1) | 56.9x (55.4x–125x) | 85.7x (69.2x–145x) | 524 640 B | 26 |
| Froglet IL | 2.68 (2.29–2.68) | 1.95x (1.31x–1.97x) | 2.29x (2.03x–2.37x) | 524 672 B | 26 |
| Froglet native C | 1.70 (1.68–1.73) | 1.22x (0.98x–1.27x) | 1.48x (1.48x–1.51x) | 524 256 B | 26 |
| C by hand *(idiomatic)* | 1.13 (1.13–1.17) | 0.82x (0.65x–0.86x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same quicksort on a `List<long>` — not `List.Sort`, which would be another algorithm.
- **C by hand** (idiomatic): The same quicksort on a growable `int64_t` array.
- **Froglet VM**: 10 816 431 bytecode instructions per pass, 8.95 ns each.
- **Between the tiers**: the VM takes 42.3x the IL tier's time; the IL tier 1.55x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### slices

A 32-element slice `values[start:start + 32]` taken from a 64-element list on every pass, read at `[0]` and `[-1]`.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/slices.flet) · 70 000 iterations · checksum `3346875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.93 (2.75–2.98) | 1.00x (1.00x–1.00x) | 25.7x (23.7x–25.9x) | 21 841 144 B | 312 |
| Froglet VM | 38.56 (38.22–38.88) | 13.2x (13.1x–13.9x) | 338x (329x–338x) | 58 801 160 B | 840 |
| Froglet IL | 69.94 (65.97–70.00) | 23.9x (23.5x–24.0x) | 609x (569x–614x) | 174 721 192 B | 2496 |
| Froglet native C | 0.127 (0.126–0.127) | 0.043x (0.042x–0.046x) | 1.10x (1.09x–1.11x) | 992 B | 0.01 |
| C by hand, copying slice *(runtime-shaped)* | 2.44 (2.44–2.44) | 0.83x (0.82x–0.89x) | 21.3x (21.1x–21.4x) | unmeasured | — |
| C by hand, optimised | 0.115 (0.114–0.116) | 0.039x (0.039x–0.042x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `List<long>` range slicing (`values[a..b]`), which copies into a new list as Froglet's does.
- **C by hand, copying slice** (runtime-shaped): Each slice copied into a fresh heap array.
- **C by hand, optimised**: A pointer and a length into the list: no copy.
- **Froglet VM**: 2 591 118 bytecode instructions per pass, 14.88 ns each.
- **Between the tiers**: the VM takes 0.56x the IL tier's time; the IL tier 551x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### map-int

A `Map<Int, Int>` of 1 024 keys counted with `containsKey`, indexed reads and writes, then iterated.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/map-int.flet) · 200 000 iterations · checksum `102289824`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.60 (1.58–1.72) | 1.00x (1.00x–1.00x) | 5.40x (2.43x–5.72x) | 102 216 B | 0.51 |
| Froglet VM | 170.5 (109.3–211.6) | 99.4x (69.1x–132x) | 568x (168x–715x) | 135 560 B | 0.68 |
| Froglet IL | 32.25 (30.66–47.52) | 19.4x (18.8x–29.7x) | 107x (47.2x–161x) | 135 848 B | 0.68 |
| Froglet native C | 0.509 (0.502–0.607) | 0.31x (0.30x–0.38x) | 1.70x (0.93x–1.70x) | 65 280 B | 0.33 |
| C by hand, hash table *(idiomatic)* | 0.389 (0.388–0.394) | 0.24x (0.23x–0.25x) | 1.31x (0.60x–1.31x) | unmeasured | — |
| C by hand, optimised | 0.300 (0.296–0.650) | 0.19x (0.17x–0.41x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<long, long>` with `ContainsKey` and the indexer.
- **C by hand, hash table** (idiomatic): Open addressing with linear probing; one probe per update.
- **C by hand, optimised**: Every key is below 1 024, so the map becomes an array.
- **Froglet VM**: 6 019 495 bytecode instructions per pass, 28.33 ns each.
- **Between the tiers**: the VM takes 4.45x the IL tier's time; the IL tier 63.4x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### map-string

A `Map<String, Int>` keyed by `"k" + str(i % 256)`: a string built, hashed and compared per update.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/map-string.flet) · 150 000 iterations · checksum `1606854`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.25 (6.22–6.25) | 1.00x (1.00x–1.00x) | 0.54x (0.54x–0.54x) | 4 822 312 B | 32 |
| Froglet VM | 84.11 (78.97–96.19) | 13.5x (12.6x–15.4x) | 7.29x (6.83x–8.31x) | 14 434 040 B | 96 |
| Froglet IL | 31.87 (30.73–38.48) | 5.12x (4.91x–6.16x) | 2.76x (2.66x–3.32x) | 4 834 344 B | 32 |
| Froglet native C | 4.73 (4.71–4.77) | 0.76x (0.75x–0.76x) | 0.41x (0.41x–0.41x) | 20 256 B | 0.14 |
| C by hand, hash table *(idiomatic)* | 11.56 (11.54–11.58) | 1.85x (1.85x–1.86x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<string, long>` keyed by concatenated strings.
- **C by hand, hash table** (idiomatic): FNV-1a open addressing; the key formatted on the stack, copied only when inserted.
- **Froglet VM**: 4 955 159 bytecode instructions per pass, 16.97 ns each.
- **Between the tiers**: the VM takes 2.57x the IL tier's time; the IL tier 6.73x native C's.
- **Froglet native C**: 149 999 cells reused from the pool per pass.

### Classes, interfaces and structs

#### methods

One long-lived class instance whose methods read and write its fields every iteration.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/methods.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.252 (0.251–0.254) | 1.00x (1.00x–1.00x) | 1.02x (1.01x–1.02x) | 0 B | 0 |
| Froglet VM | 70.05 (69.48–72.17) | 279x (276x–284x) | 284x (278x–289x) | 120 B | 0.00 |
| Froglet IL | 0.256 (0.256–0.256) | 1.02x (1.01x–1.02x) | 1.03x (1.02x–1.04x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Counter' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.250 (0.247–0.250) | 0.98x (0.98x–0.99x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed class` with auto-properties and instance methods.
- **C by hand** (idiomatic): A struct and functions taking a pointer to it.
- **Froglet VM**: 7 401 359 bytecode instructions per pass, 9.46 ns each.
- **Between the tiers**: the VM takes 274x the IL tier's time.

#### objects

Two class instances constructed with `init` per iteration and combined by a method.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/objects.flet) · 70 000 iterations · checksum `11336979`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.762 (0.748–0.812) | 1.00x (1.00x–1.00x) | 5.81x (5.71x–6.20x) | 4 480 000 B | 64 |
| Froglet VM | 63.58 (63.22–63.87) | 83.0x (78.3x–85.4x) | 485x (483x–488x) | 16 800 000 B | 240 |
| Froglet IL | 0.968 (0.964–0.991) | 1.29x (1.19x–1.30x) | 7.39x (7.36x–7.56x) | 5 600 000 B | 80 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Vector' (return type); scalars only for now. | | | | |
| C by hand, heap objects *(runtime-shaped)* | 3.80 (3.78–3.82) | 4.99x (4.66x–5.10x) | 29.0x (28.9x–29.1x) | unmeasured | — |
| C by hand *(idiomatic)* | 0.131 (0.131–0.131) | 0.17x (0.16x–0.18x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `sealed class` instances per iteration.
- **C by hand, heap objects** (runtime-shaped): Each object allocated by its constructor and freed.
- **C by hand** (idiomatic): The same objects as structs on the stack.
- **Froglet VM**: 4 550 020 bytecode instructions per pass, 13.97 ns each.
- **Between the tiers**: the VM takes 66.0x the IL tier's time.

#### dispatch

64 objects of two classes behind an `interface`, called through it on every pass: interface dispatch.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/dispatch.flet) · 200 000 iterations · checksum `6021875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.346 (0.345–0.349) | 1.00x (1.00x–1.00x) | 0.74x (0.74x–0.74x) | 2 936 B | 0.01 |
| Froglet VM | 37.41 (36.71–39.01) | 107x (106x–113x) | 79.8x (78.4x–83.2x) | 10 056 B | 0.05 |
| Froglet IL | 0.687 (0.686–0.694) | 1.98x (1.97x–2.01x) | 1.47x (1.46x–1.48x) | 5 480 B | 0.03 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Square' (return type); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.469 (0.468–0.469) | 1.35x (1.34x–1.36x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An interface and two `sealed class`es in a `List<IShape>`.
- **C by hand** (idiomatic): A table of function pointers per class, every call through it.
- **Froglet VM**: 5 470 897 bytecode instructions per pass, 6.84 ns each.
- **Between the tiers**: the VM takes 54.5x the IL tier's time.

#### structs

A `struct` with a mutating method, copied on assignment and on a by-value call and returned.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/structs.flet) · 70 000 iterations · checksum `699798729`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.109 (0.109–0.110) | 1.00x (1.00x–1.00x) | 0.95x (0.95x–0.96x) | 0 B | 0 |
| Froglet VM | 78.99 (78.67–80.33) | 720x (718x–736x) | 693x (684x–699x) | 33 600 240 B | 480 |
| Froglet IL | 0.848 (0.838–0.859) | 7.76x (7.68x–7.81x) | 7.37x (7.29x–7.54x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Vec2' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.115 (0.114–0.115) | 1.05x (1.04x–1.05x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A mutable C# `struct`, the same copies.
- **C by hand** (idiomatic): A C struct: C's own value semantics.
- **Froglet VM**: 5 810 156 bytecode instructions per pass, 13.60 ns each.
- **Between the tiers**: the VM takes 92.8x the IL tier's time.

### Sum types and errors

#### enums

A payload enum built from a literal `match` and destructured by another, plus a plain enum turned by an exhaustive `match`.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/enums.flet) · 80 000 iterations · checksum `4519767`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.04 (1.00–1.24) | 1.00x (1.00x–1.00x) | 5.30x (5.13x–6.34x) | 2 133 336 B | 27 |
| Froglet VM | 86.29 (51.20–115.1) | 85.9x (49.2x–92.6x) | 440x (261x–587x) | 9 600 080 B | 120 |
| Froglet IL | 2.55 (2.55–2.56) | 2.45x (2.05x–2.55x) | 13.0x (13.0x–13.0x) | 1 493 352 B | 19 |
| Froglet native C | 0.379 (0.155–0.380) | 0.30x (0.15x–0.38x) | 1.93x (0.79x–1.94x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.196 (0.196–0.196) | 0.19x (0.16x–0.20x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract record with three sealed cases and switch expressions; a C# `enum` for the plain one.
- **C by hand** (idiomatic): A tagged union by value and `switch`.
- **Froglet VM**: 6 413 363 bytecode instructions per pass, 13.45 ns each.
- **Between the tiers**: the VM takes 33.7x the IL tier's time; the IL tier 6.74x native C's.

#### optional

A function returning `Int?`, consumed with `??` and a `!= null` test.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/optional.flet) · 300 000 iterations · checksum `10299461`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.522 (0.522–0.537) | 1.00x (1.00x–1.00x) | 1.06x (1.06x–1.09x) | 0 B | 0 |
| Froglet VM | 42.97 (42.79–42.97) | 81.9x (80.0x–82.3x) | 87.0x (86.8x–87.3x) | 0 B | 0 |
| Froglet IL | 1.80 (1.80–1.82) | 3.45x (3.35x–3.48x) | 3.66x (3.64x–3.70x) | 0 B | 0 |
| Froglet native C | 0.578 (0.578–0.579) | 1.11x (1.08x–1.11x) | 1.17x (1.17x–1.18x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.492 (0.492–0.495) | 0.94x (0.92x–0.94x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `long?` (`Nullable<long>`).
- **C by hand** (idiomatic): A flag and a value returned together.
- **Froglet VM**: 11 500 020 bytecode instructions per pass, 3.74 ns each.
- **Between the tiers**: the VM takes 23.8x the IL tier's time; the IL tier 3.12x native C's.

#### result

`Result<Int, String>` built with `Ok`/`Err`, propagated by two `?`, and matched; one call in ten takes the error path.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/result.flet) · 60 000 iterations · checksum `9149048`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.06 (1.06–1.06) | 1.00x (1.00x–1.00x) | 6.75x (6.72x–6.76x) | 3 892 464 B | 65 |
| Froglet VM | 57.62 (57.58–57.72) | 54.3x (54.3x–54.4x) | 367x (365x–368x) | 15 295 632 B | 255 |
| Froglet IL | 2.88 (2.85–2.92) | 2.72x (2.69x–2.75x) | 18.4x (18.1x–18.6x) | 6 952 560 B | 116 |
| Froglet native C | 0.202 (0.202–0.202) | 0.19x (0.19x–0.19x) | 1.29x (1.28x–1.29x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.157 (0.157–0.158) | 0.15x (0.15x–0.15x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract `Result` record with `Ok` and `Err` cases and an early return for each `?`.
- **C by hand** (idiomatic): A struct with an ok flag returned by value.
- **Froglet VM**: 4 318 160 bytecode instructions per pass, 13.34 ns each.
- **Between the tiers**: the VM takes 20.0x the IL tier's time; the IL tier 14.3x native C's.

#### exceptions

`try`/`catch` around a call that throws an `Error` one time in fifty.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/exceptions.flet) · 400 000 iterations · checksum `392072000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 31.62 (31.60–31.74) | 1.00x (1.00x–1.00x) | 52.2x (51.9x–52.2x) | 1 602 080 B | 4.01 |
| Froglet VM | 41.66 (41.61–41.84) | 1.32x (1.31x–1.32x) | 68.9x (68.1x–69.0x) | 448 000 B | 1.12 |
| Froglet IL | 41.38 (41.29–41.47) | 1.31x (1.30x–1.31x) | 68.4x (67.6x–68.4x) | 5 568 000 B | 14 |
| Froglet native C | 0.765 (0.764–0.768) | 0.024x (0.024x–0.024x) | 1.26x (1.25x–1.27x) | 0 B | 0 |
| C by hand, setjmp/longjmp *(runtime-shaped)* | 148.6 (148.6–148.6) | 4.70x (4.68x–4.70x) | 245x (243x–246x) | unmeasured | — |
| C by hand, error codes *(idiomatic)* | 0.606 (0.605–0.611) | 0.019x (0.019x–0.019x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A custom `Exception` thrown and caught.
- **C by hand, setjmp/longjmp** (runtime-shaped): The nearest C has to throwing: a jump buffer per `try`.
- **C by hand, error codes** (idiomatic): An error code the caller tests, which is how C writes this.
- **Froglet VM**: 11 704 020 bytecode instructions per pass, 3.56 ns each.
- **Between the tiers**: the VM takes 1.01x the IL tier's time; the IL tier 54.0x native C's.

### Strings and text

#### strings

`"frog" + str(i % 1000)`, then an interpolation `"${name}:${i % 7}"`, its `length` and a `contains`.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/strings.flet) · 200 000 iterations · checksum `1832200`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 7.97 (7.97–8.00) | 1.00x (1.00x–1.00x) | 0.37x (0.37x–0.37x) | 20 464 000 B | 102 |
| Froglet VM | 68.31 (68.19–68.63) | 8.57x (8.52x–8.61x) | 3.17x (3.16x–3.18x) | 28 464 000 B | 142 |
| Froglet IL | 22.92 (22.83–22.98) | 2.86x (2.86x–2.88x) | 1.06x (1.05x–1.07x) | 28 464 000 B | 142 |
| Froglet native C | 5.45 (5.42–5.46) | 0.68x (0.68x–0.68x) | 0.25x (0.25x–0.25x) | 0 B | 0 |
| C by hand, heap strings *(runtime-shaped)* | 49.80 (49.66–49.82) | 6.25x (6.20x–6.25x) | 2.30x (2.30x–2.32x) | unmeasured | — |
| C by hand *(idiomatic)* | 21.58 (21.51–21.66) | 2.70x (2.70x–2.72x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Concatenation, `ToString`, an interpolated string, `Length` and `Contains`.
- **C by hand, heap strings** (runtime-shaped): Every string an immutable heap copy, as in Froglet and C#.
- **C by hand** (idiomatic): `snprintf` into a stack buffer.
- **Froglet VM**: 7 616 820 bytecode instructions per pass, 8.97 ns each.
- **Between the tiers**: the VM takes 2.97x the IL tier's time; the IL tier 4.21x native C's.
- **Froglet native C**: 200 000 cells reused from the pool per pass.

#### string-build

`line = line + str(i % 10)` until the line reaches 64 characters, then `indexOf` and a reset: a string grown one character at a time.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/string-build.flet) · 500 000 iterations · checksum `539064`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 8.42 (8.42–8.71) | 1.00x (1.00x–1.00x) | 0.30x (0.30x–0.31x) | 44 811 464 B | 90 |
| Froglet VM | 83.09 (75.92–96.35) | 9.87x (8.71x–11.4x) | 3.01x (2.72x–3.48x) | 44 811 464 B | 90 |
| Froglet IL | 18.70 (18.11–20.02) | 2.22x (2.08x–2.38x) | 0.68x (0.65x–0.72x) | 44 811 464 B | 90 |
| Froglet native C | 1.74 (1.73–1.79) | 0.21x (0.20x–0.21x) | 0.063x (0.062x–0.065x) | 0 B | 0 |
| C by hand, heap strings *(runtime-shaped)* | 69.23 (65.13–75.44) | 8.22x (7.48x–8.96x) | 2.50x (2.33x–2.73x) | unmeasured | — |
| C by hand *(idiomatic)* | 27.68 (27.65–27.94) | 3.28x (3.21x–3.29x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same concatenation — not a `StringBuilder`, which Froglet does not have.
- **C by hand, heap strings** (runtime-shaped): A new heap string per step, the old one copied and freed.
- **C by hand** (idiomatic): One buffer appended in place with `snprintf`.
- **Froglet VM**: 10 585 958 bytecode instructions per pass, 7.85 ns each.
- **Between the tiers**: the VM takes 4.19x the IL tier's time; the IL tier 10.5x native C's.
- **Froglet native C**: 23 438 cells reused from the pool per pass.

#### text

The String library on one sentence: `trim`, `substring`, `toUpper`, `replace`, `indexOf`, `startsWith`, `endsWith`.

[Froglet source](../../../../../../Users/alexandre/RiderProjects/lf-wt/integration/Tools/FrogletBenchmarks/Suite/Kernels/text.flet) · 200 000 iterations · checksum `3240000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 17.08 (16.94–17.40) | 1.00x (1.00x–1.00x) | 1.99x (1.98x–2.03x) | 54 400 000 B | 272 |
| Froglet VM | 137.3 (116.0–142.2) | 8.03x (6.85x–8.17x) | 16.0x (13.5x–16.6x) | 54 400 000 B | 272 |
| Froglet IL | 70.00 (57.00–70.65) | 4.02x (3.37x–4.14x) | 8.16x (6.65x–8.23x) | 54 400 000 B | 272 |
| Froglet native C | 10.52 (10.49–10.58) | 0.62x (0.60x–0.62x) | 1.23x (1.22x–1.23x) | 0 B | 0 |
| C by hand, heap strings *(runtime-shaped)* | 31.49 (30.76–31.63) | 1.84x (1.77x–1.87x) | 3.67x (3.59x–3.69x) | unmeasured | — |
| C by hand, optimised | 8.57 (8.57–8.58) | 0.50x (0.49x–0.51x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `string` methods, ordinal and invariant as Froglet's.
- **C by hand, heap strings** (runtime-shaped): Each method returns a fresh heap copy.
- **C by hand, optimised**: Views instead of copies; only the two rewritten strings are written, on the stack.
- **Froglet VM**: 10 480 023 bytecode instructions per pass, 13.10 ns each.
- **Between the tiers**: the VM takes 2.03x the IL tier's time; the IL tier 6.67x native C's.

