# Froglet benchmark suite, 2026-11-21

Every kernel below is one Froglet program run on the three Froglet tiers — the bytecode VM, the typed IL tier and the native C backend — against a same-program C# counterpart and one or more hand-written C counterparts. Every column that has a figure returned the same checksum as C# on every run; a column that did not is shown without a figure, with the reason.

| | |
|---|---|
| Date | 2026-11-21 09:40 (UTC+01:00) |
| Machine | Apple M1 Pro, 8 logical cores, 16 GB |
| Operating system | macOS 27.0 (Darwin 27.0.0), arm64 |
| .NET | .NET 10.0.3, Release build, workstation GC (interactive latency mode) |
| C compiler | Apple clang version 21.0.0 (clang-2100.4.1.1), `-std=c11 -O2` |
| Commit | 2ece7ae4 |
| Settings | 3 runs × (3 warm-ups + 7 samples), iteration scale 1 |
| Duration | 4.3 min |

Reproduce with:

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel all --report Tools/FrogletBenchmarks/Reports/suite-2026-11-21-il-typed.md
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
| C# | 31 of 31 | **1.00x** | **2.68x** |
| Froglet VM | 31 of 31 | **77.3x** | **197x** |
| Froglet IL | 31 of 31 | **2.23x** | **5.81x** |
| Froglet native C | 18 of 31 | **0.29x** | **0.98x** |
| C by hand, reference (optimised, else idiomatic) | 31 of 31 | **0.37x** | **1.00x** |
| C by hand, idiomatic | 24 of 31 | **0.47x** | **0.97x** |
| C by hand, runtime-shaped | 8 of 31 | **2.72x** | **11.1x** |

### The three tiers on the kernels all of them ran (18)

`integer`, `control`, `calls`, `widths`, `float`, `units`, `record`, `state`, `step`, `nested`, `allocation`, `list`, `particles`, `record-list`, `sort`, `enums`, `optional`, `exceptions`.

| Column | vs C# | vs C |
|---|---|---|
| C# | **1.00x** | **3.39x** |
| Froglet VM | **69.8x** | **222x** |
| Froglet IL | **1.22x** | **4.11x** |
| Froglet native C | **0.29x** | **0.98x** |
| C by hand, reference (optimised, else idiomatic) | **0.29x** | **1.00x** |
| C by hand, idiomatic | **0.33x** | **1.00x** |
| C by hand, runtime-shaped | **1.11x** | **33.6x** |

### Between the tiers

| Ratio | Kernels | Geometric mean | Range of kernels |
|---|---|---|---|
| VM ÷ IL | 31 | **34.1x** | 0.72x (`slices`) to 803x (`state`) |
| IL ÷ native C | 18 | **4.35x** | 0.75x (`state`) to 164x (`exceptions`) |
| VM ÷ native C | 18 | **234x** | 25.4x (`calls`) to 1586x (`particles`) |

### By aspect, against C#

| Aspect | Kernels | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|
| Scalars and control flow | 5 | 63.8x | 2.25x | 0.70x | 0.67x |
| Functions | 3 | 109x | 4.12x | 1.16x (1) | 0.48x |
| Records | 5 | 101x | 0.32x | 0.16x | 0.20x |
| Collections | 7 | 64.1x | 5.43x | 0.32x (4) | 0.31x |
| Classes, interfaces and structs | 4 | 342x | 1.69x | — | 0.53x |
| Sum types and errors | 4 | 49.3x | 2.23x | 0.098x (3) | 0.10x |
| Strings and text | 3 | 18.6x | 5.25x | — | 1.71x |

A cell is the geometric mean over the kernels that column ran, with their count when it is not all of them.

## Every kernel at a glance

Ratios against C#; C# itself in milliseconds. A code is a refusal, with its message under [Refusals](#refusals).

| Kernel | Aspect | C# | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|---|
| [`integer`](#integer) | Scalars and control flow | 0.876 ms | 69.1x | 1.45x | 0.94x | 0.91x |
| [`control`](#control) | Scalars and control flow | 0.123 ms | 99.5x | 0.98x | 0.33x | 0.34x |
| [`widths`](#widths) | Scalars and control flow | 2.08 ms | 50.8x | 1.14x | 0.52x | 0.41x |
| [`float`](#float) | Scalars and control flow | 3.38 ms | 31.3x | 1.13x | 1.03x | 1.03x |
| [`units`](#units) | Scalars and control flow | 0.942 ms | 96.8x | 31.0x | 1.02x | 1.04x |
| [`calls`](#calls) | Functions | 0.678 ms | 42.3x | 1.19x | 1.16x | 1.06x |
| [`closures`](#closures) | Functions | 0.854 ms | 62.9x | 60.3x | `FLETC1501` | 0.10x |
| [`refs`](#refs) | Functions | 0.190 ms | 492x | 0.97x | `FLETC1501` | 1.04x |
| [`record`](#record) | Records | 2.42 ms | 83.6x | 0.20x | 0.16x | 0.20x |
| [`state`](#state) | Records | 1.65 ms | 143x | 0.18x | 0.24x | 0.27x |
| [`step`](#step) | Records | 1.61 ms | 140x | 0.77x | 0.25x | 0.33x |
| [`nested`](#nested) | Records | 1.55 ms | 71.7x | 0.11x | 0.11x | 0.21x |
| [`allocation`](#allocation) | Records | 4.40 ms | 88.9x | 1.20x | 0.087x | 0.089x |
| [`list`](#list) | Collections | 1.78 ms | 110x | 3.22x | 0.29x | 0.38x |
| [`particles`](#particles) | Collections | 1.82 ms | 104x | 1.71x | 0.074x | 0.061x |
| [`record-list`](#record-list) | Collections | 1.40 ms | 74.8x | 1.91x | 0.38x | 0.42x |
| [`sort`](#sort) | Collections | 1.17 ms | 126x | 1.68x | 1.19x | 0.80x |
| [`slices`](#slices) | Collections | 2.37 ms | 27.1x | 44.9x | `FLETC1502` | 0.072x |
| [`map-int`](#map-int) | Collections | 1.39 ms | 69.3x | 31.5x | `FLETC1502` | 0.24x |
| [`map-string`](#map-string) | Collections | 5.07 ms | 21.8x | 5.62x | `FLETC1502` | 1.90x |
| [`methods`](#methods) | Classes, interfaces and structs | 0.202 ms | 488x | 1.02x | `FLETC1501` | 0.94x |
| [`objects`](#objects) | Classes, interfaces and structs | 0.676 ms | 154x | 1.41x | `FLETC1501` | 0.17x |
| [`dispatch`](#dispatch) | Classes, interfaces and structs | 0.322 ms | 271x | 1.76x | `FLETC1501` | 1.31x |
| [`structs`](#structs) | Classes, interfaces and structs | 0.254 ms | 672x | 3.26x | `FLETC1501` | 0.37x |
| [`enums`](#enums) | Sum types and errors | 1.07 ms | 96.5x | 2.03x | 0.12x | 0.15x |
| [`optional`](#optional) | Sum types and errors | 0.433 ms | 245x | 3.36x | 1.08x | 0.92x |
| [`result`](#result) | Sum types and errors | 0.890 ms | 197x | 2.86x | `FLETC1501` | 0.15x |
| [`exceptions`](#exceptions) | Sum types and errors | 82.94 ms | 1.26x | 1.28x | 0.007x | 0.006x |
| [`strings`](#strings) | Strings and text | 6.65 ms | 19.0x | 7.09x | `FLETC1502` | 5.38x |
| [`string-build`](#string-build) | Strings and text | 6.98 ms | 25.0x | 3.73x | `FLETC1501` | 3.16x |
| [`text`](#text) | Strings and text | 23.63 ms | 13.5x | 5.47x | `FLETC1501` | 0.29x |

## Refusals

What each backend declined, in its own words. This list is the coverage gap of each tier, kernel by kernel; the VM and C# run everything.

| Kernel | Column | Code | Reason |
|---|---|---|---|
| `closures` | Froglet native C | `FLETC1501` | The C backend has no representation for 'fun(Int): Int' (parameter 0); scalars only for now. |
| `refs` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Ref<Int64>' (parameter 0); scalars only for now. |
| `slices` | Froglet native C | `FLETC1502` | The C backend does not emit 'SliceList' yet. |
| `map-int` | Froglet native C | `FLETC1502` | The C backend does not emit 'CreateMap' yet. |
| `map-string` | Froglet native C | `FLETC1502` | The C backend does not emit 'CreateMap' yet. |
| `methods` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Counter' (parameter 0); scalars only for now. |
| `objects` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Vector' (return type); scalars only for now. |
| `dispatch` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Square' (return type); scalars only for now. |
| `structs` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Vec2' (parameter 0); scalars only for now. |
| `result` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (stack slot 0); scalars only for now. |
| `strings` | Froglet native C | `FLETC1502` | The C backend does not emit 'CallNative' yet. |
| `string-build` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (stack slot 0); scalars only for now. |
| `text` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (stack slot 0); scalars only for now. |

By code:

- Froglet native C: `FLETC1501` — 9: `closures`, `refs`, `methods`, `objects`, `dispatch`, `structs`, `result`, `string-build`, `text`
- Froglet native C: `FLETC1502` — 4: `slices`, `map-int`, `map-string`, `strings`

### Failures

None: every column that compiled ran, agreed with C# on every run, and the emitted C left no live cell.

## Kernels

### Scalars and control flow

#### integer

Checked integer arithmetic in a `while` loop. Allocates nothing; the control every other row is read against.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 1 000 000 iterations · checksum `143997165`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.876 (0.875–0.881) | 1.00x (1.00x–1.00x) | 1.09x (0.86x–1.09x) | 0 B | 0 |
| Froglet VM | 60.88 (37.01–106.0) | 69.1x (42.3x–121x) | 59.4x (46.3x–132x) | 0 B | 0 |
| Froglet IL | 1.28 (1.26–1.36) | 1.45x (1.43x–1.56x) | 1.57x (1.25x–1.70x) | 0 B | 0 |
| Froglet native C | 0.819 (0.810–1.05) | 0.94x (0.92x–1.19x) | 1.02x (1.01x–1.02x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.801 (0.800–1.02) | 0.91x (0.91x–1.16x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `for` loop over `long`.
- **C by hand** (idiomatic): The same loop with the runtime's checked helpers.
- **Froglet VM**: 17 000 020 bytecode instructions per pass, 3.58 ns each.
- **Between the tiers**: the VM takes 47.5x the IL tier's time; the IL tier 1.53x native C's.

#### control

`for` over an integer range with `continue`, an inner `for … step 3` with `break`, a literal `match` and an `if` expression.

[Froglet source](../Suite/Kernels/control.flet) · 32 000 iterations · checksum `218180`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.123 (0.122–0.127) | 1.00x (1.00x–1.00x) | 2.97x (1.12x–3.10x) | 0 B | 0 |
| Froglet VM | 12.12 (11.84–23.98) | 99.5x (93.0x–195x) | 289x (218x–296x) | 0 B | 0 |
| Froglet IL | 0.120 (0.118–0.128) | 0.98x (0.93x–1.05x) | 2.89x (1.09x–3.13x) | 0 B | 0 |
| Froglet native C | 0.040 (0.039–0.041) | 0.33x (0.31x–0.33x) | 0.95x (0.37x–0.98x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.041 (0.041–0.110) | 0.34x (0.32x–0.90x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `for` loops, `continue`/`break`, a switch expression and the conditional operator.
- **C by hand** (idiomatic): `for` loops, a `switch` and the ternary operator.
- **Froglet VM**: 4 386 828 bytecode instructions per pass, 2.76 ns each.
- **Between the tiers**: the VM takes 99.9x the IL tier's time; the IL tier 3.04x native C's.

#### widths

`UInt8`, `UInt16`, `UInt32` and `Int32` locals updated with mixed-width arithmetic; every assignment back to a narrow type is range-checked.

[Froglet source](../Suite/Kernels/widths.flet) · 400 000 iterations · checksum `1193690481`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.08 (2.07–2.10) | 1.00x (1.00x–1.00x) | 2.45x (2.44x–2.48x) | 0 B | 0 |
| Froglet VM | 105.5 (91.94–123.4) | 50.8x (43.8x–59.4x) | 125x (109x–145x) | 0 B | 0 |
| Froglet IL | 2.37 (2.36–2.39) | 1.14x (1.14x–1.14x) | 2.79x (2.78x–2.83x) | 0 B | 0 |
| Froglet native C | 1.07 (1.07–1.08) | 0.52x (0.51x–0.52x) | 1.27x (1.27x–1.27x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.846 (0.846–0.853) | 0.41x (0.40x–0.41x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `byte`, `ushort`, `uint` and `int` with the explicit narrowing casts C# requires.
- **C by hand** (idiomatic): `uint8_t` … `int32_t`, with Froglet's narrowing range checks written out.
- **Froglet VM**: 19 610 596 bytecode instructions per pass, 5.38 ns each.
- **Between the tiers**: the VM takes 44.7x the IL tier's time; the IL tier 2.20x native C's.

#### float

A non-linear spring integrated with `Float`s: a division, multiplications and additions per step. Returns the `Float`, compared by bit pattern.

[Froglet source](../Suite/Kernels/float.flet) · 300 000 iterations · checksum `123453.0984183558 (bits 0x40FE23D1931F2038)`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 3.38 (3.38–3.45) | 1.00x (1.00x–1.00x) | 0.97x (0.96x–0.98x) | 0 B | 0 |
| Froglet VM | 108.0 (92.77–110.7) | 31.3x (27.4x–32.7x) | 29.9x (26.7x–32.0x) | 0 B | 0 |
| Froglet IL | 3.83 (3.63–5.39) | 1.13x (1.07x–1.56x) | 1.11x (1.05x–1.50x) | 0 B | 0 |
| Froglet native C | 3.48 (3.48–3.49) | 1.03x (1.01x–1.03x) | 1.00x (0.97x–1.01x) | 0 B | 0 |
| C by hand *(idiomatic)* | 3.47 (3.46–3.60) | 1.03x (1.02x–1.05x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `double` arithmetic in the same order (RyuJIT does not fuse multiply-adds).
- **C by hand** (idiomatic): The same `double`s with the division checked and `FP_CONTRACT OFF`, so no multiply-add is fused.
- **Froglet VM**: 13 200 031 bytecode instructions per pass, 8.18 ns each.
- **Between the tiers**: the VM takes 25.5x the IL tier's time; the IL tier 1.10x native C's.

#### units

`Duration` and `Angle` accumulators (`16ms`, `3deg`) compared against `1s` and `360deg`. Both are erased to `Float` at runtime.

[Froglet source](../Suite/Kernels/units.flet) · 800 000 iterations · checksum `12806666`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.942 (0.925–1.11) | 1.00x (1.00x–1.00x) | 0.97x (0.94x–1.09x) | 0 B | 0 |
| Froglet VM | 89.49 (89.21–93.14) | 96.8x (80.6x–98.9x) | 91.0x (87.5x–95.4x) | 0 B | 0 |
| Froglet IL | 28.71 (19.34–68.94) | 31.0x (17.5x–73.2x) | 29.2x (19.0x–70.6x) | 0 B | 0 |
| Froglet native C | 0.941 (0.937–0.982) | 1.02x (0.85x–1.04x) | 0.96x (0.92x–1.01x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.983 (0.976–1.02) | 1.04x (0.92x–1.06x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `double` seconds and radians, the literals normalised exactly as the lexer does.
- **C by hand** (idiomatic): `double` seconds and radians with the lexer's normalisation.
- **Froglet VM**: 20 155 764 bytecode instructions per pass, 4.44 ns each.
- **Between the tiers**: the VM takes 3.12x the IL tier's time; the IL tier 30.5x native C's.

### Functions

#### calls

Doubly recursive `fib(10 + i % 8)`: about 1 650 calls per iteration, nothing allocated. Function-call cost alone.

[Froglet source](../Suite/Kernels/calls.flet) · 300 iterations · checksum `151925`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.678 (0.443–1.06) | 1.00x (1.00x–1.00x) | 0.94x (0.64x–1.50x) | 0 B | 0 |
| Froglet VM | 19.24 (18.74–86.44) | 42.3x (28.4x–81.7x) | 27.1x (26.8x–122x) | 0 B | 0 |
| Froglet IL | 0.693 (0.662–0.807) | 1.19x (0.63x–1.57x) | 1.00x (0.94x–1.12x) | 0 B | 0 |
| Froglet native C | 0.785 (0.739–0.794) | 1.16x (0.75x–1.67x) | 1.09x (1.07x–1.12x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.707 (0.691–0.719) | 1.06x (0.67x–1.56x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same recursive static method.
- **C by hand** (idiomatic): The same recursion, with checked addition.
- **Froglet VM**: 4 917 620 bytecode instructions per pass, 3.91 ns each.
- **Between the tiers**: the VM takes 27.0x the IL tier's time; the IL tier 0.94x native C's.

#### closures

A higher-order `apply(f, x)` called with a non-capturing lambda, a lambda capturing a loop-local (a fresh closure every iteration) and one mutating a captured accumulator.

[Froglet source](../Suite/Kernels/closures.flet) · 40 000 iterations · checksum `5836706`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.854 (0.834–1.27) | 1.00x (1.00x–1.00x) | 9.73x (6.47x–19.4x) | 3 520 088 B | 88 |
| Froglet VM | 79.62 (33.58–87.34) | 62.9x (40.3x–102x) | 612x (260x–1985x) | 22 080 384 B | 552 |
| Froglet IL | 76.29 (28.75–81.81) | 60.3x (34.5x–95.8x) | 587x (223x–1859x) | 59 840 272 B | 1496 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'fun(Int): Int' (parameter 0); scalars only for now. | | | | |
| C by hand, heap environments *(runtime-shaped)* | 0.964 (0.952–0.973) | 1.13x (0.75x–1.17x) | 7.54x (7.32x–21.9x) | unmeasured | — |
| C by hand, optimised | 0.129 (0.044–0.130) | 0.10x (0.052x–0.15x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `Func<long, long>` lambdas: the loop-local capture allocates a closure and a delegate per iteration, as Froglet allocates a cell.
- **C by hand, heap environments** (runtime-shaped): Function pointer plus environment; every captured variable in its own heap cell.
- **C by hand, optimised**: The same closures with their environments on the stack, since none escapes.
- **Froglet VM**: 2 000 028 bytecode instructions per pass, 39.81 ns each.
- **Between the tiers**: the VM takes 1.07x the IL tier's time.

#### refs

`bump(ref total, x)`: a function mutating its caller's locals through `ref` parameters.

[Froglet source](../Suite/Kernels/refs.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.190 (0.190–0.588) | 1.00x (1.00x–1.00x) | 0.96x (0.96x–1.25x) | 0 B | 0 |
| Froglet VM | 98.92 (93.29–116.9) | 492x (199x–522x) | 471x (249x–500x) | 0 B | 0 |
| Froglet IL | 0.185 (0.185–0.490) | 0.97x (0.83x–0.98x) | 0.93x (0.93x–1.04x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Ref<Int64>' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.198 (0.198–0.469) | 1.04x (0.80x–1.04x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `ref long` parameters.
- **C by hand** (idiomatic): Pointer parameters.
- **Froglet VM**: 7 000 025 bytecode instructions per pass, 14.13 ns each.
- **Between the tiers**: the VM takes 505x the IL tier's time.

### Records

#### record

A two-field record and a `with` copy built per iteration and dropped.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.42 (2.41–2.55) | 1.00x (1.00x–1.00x) | 4.90x (4.86x–5.14x) | 19 200 000 B | 64 |
| Froglet VM | 203.6 (202.5–260.5) | 83.6x (80.0x–108x) | 411x (410x–524x) | 62 400 000 B | 208 |
| Froglet IL | 0.485 (0.481–0.497) | 0.20x (0.20x–0.20x) | 0.98x (0.97x–1.00x) | 0 B | 0 |
| Froglet native C | 0.386 (0.385–1.15) | 0.16x (0.16x–0.45x) | 0.78x (0.77x–2.33x) | 0 B | 0 |
| C by hand, heap records *(runtime-shaped)* | 0.928 (0.926–0.938) | 0.38x (0.37x–0.38x) | 1.88x (1.86x–1.89x) | unmeasured | — |
| C by hand, optimised | 0.495 (0.494–0.497) | 0.20x (0.19x–0.21x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` and a `with` expression: two allocations per iteration.
- **C by hand, heap records** (runtime-shaped): Typed fields in reference-counted cells from a pool.
- **C by hand, optimised**: The records replaced by their fields, since they never escape.
- **Froglet VM**: 13 800 020 bytecode instructions per pass, 14.75 ns each.
- **Between the tiers**: the VM takes 421x the IL tier's time; the IL tier 1.25x native C's.

#### state

A record updated with `with` around a loop with branches: alive across the back edge and every join.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.65 (1.64–1.68) | 1.00x (1.00x–1.00x) | 3.75x (3.70x–3.80x) | 12 012 000 B | 40 |
| Froglet VM | 239.3 (230.6–314.2) | 143x (140x–192x) | 542x (523x–711x) | 76 838 400 B | 256 |
| Froglet IL | 0.298 (0.298–0.299) | 0.18x (0.18x–0.18x) | 0.68x (0.67x–0.68x) | 0 B | 0 |
| Froglet native C | 0.395 (0.395–0.396) | 0.24x (0.24x–0.24x) | 0.90x (0.89x–0.90x) | 0 B | 0 |
| C by hand, optimised | 0.442 (0.441–0.442) | 0.27x (0.26x–0.27x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` updated with `with`.
- **C by hand, optimised**: Three locals.
- **Froglet VM**: 12 002 878 bytecode instructions per pass, 19.94 ns each.
- **Between the tiers**: the VM takes 803x the IL tier's time; the IL tier 0.75x native C's.

#### step

`state = step(state)`: the same update done by a function, so the record crosses a call both ways every iteration.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.61 (1.58–1.77) | 1.00x (1.00x–1.00x) | 3.06x (2.20x–3.43x) | 12 012 000 B | 40 |
| Froglet VM | 220.7 (178.3–284.9) | 140x (101x–177x) | 390x (346x–428x) | 76 838 400 B | 256 |
| Froglet IL | 1.23 (1.19–1.67) | 0.77x (0.67x–1.06x) | 2.30x (1.69x–3.23x) | 0 B | 0 |
| Froglet native C | 0.413 (0.396–0.587) | 0.25x (0.23x–0.37x) | 0.80x (0.77x–0.80x) | 0 B | 0 |
| C by hand, optimised | 0.516 (0.516–0.730) | 0.33x (0.29x–0.45x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` passed to and returned from a static method.
- **C by hand, optimised**: A struct passed and returned by value.
- **Froglet VM**: 13 501 530 bytecode instructions per pass, 16.34 ns each.
- **Between the tiers**: the VM takes 150x the IL tier's time; the IL tier 2.87x native C's.

#### nested

A record holding two records, advanced by a function and bounced off four walls with `with` updates of the inner records.

[Froglet source](../Suite/Kernels/nested.flet) · 100 000 iterations · checksum `50407894`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.55 (1.51–1.64) | 1.00x (1.00x–1.00x) | 4.83x (4.44x–7.81x) | 7 235 888 B | 72 |
| Froglet VM | 110.8 (101.3–124.7) | 71.7x (67.3x–75.8x) | 367x (299x–560x) | 23 315 640 B | 233 |
| Froglet IL | 0.168 (0.168–0.173) | 0.11x (0.11x–0.11x) | 0.51x (0.50x–0.85x) | 0 B | 0 |
| Froglet native C | 0.165 (0.164–0.242) | 0.11x (0.11x–0.15x) | 0.71x (0.49x–0.83x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.339 (0.198–0.340) | 0.21x (0.13x–0.23x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Nested `sealed record`s with `with`.
- **C by hand** (idiomatic): Nested structs passed and returned by value.
- **Froglet VM**: 7 609 746 bytecode instructions per pass, 14.56 ns each.
- **Between the tiers**: the VM takes 660x the IL tier's time; the IL tier 1.02x native C's.

#### allocation

A record, a `with` copy and a list of three per iteration, then dropped: the shape of a frame that builds data.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.40 (4.14–4.50) | 1.00x (1.00x–1.00x) | 11.2x (10.2x–11.9x) | 33 600 000 B | 112 |
| Froglet VM | 368.3 (316.5–453.7) | 88.9x (70.4x–103x) | 905x (791x–1226x) | 105 600 000 B | 352 |
| Froglet IL | 5.28 (5.07–5.50) | 1.20x (1.13x–1.33x) | 13.5x (12.7x–14.3x) | 28 800 000 B | 96 |
| Froglet native C | 0.388 (0.383–0.388) | 0.087x (0.086x–0.094x) | 0.97x (0.95x–1.04x) | 0 B | 0 |
| C by hand, optimised | 0.400 (0.370–0.407) | 0.089x (0.084x–0.098x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record`, its `with` copy and a `long[]` per iteration.
- **C by hand, optimised**: No records, and the list of three on the stack.
- **Froglet VM**: 17 100 020 bytecode instructions per pass, 21.54 ns each.
- **Between the tiers**: the VM takes 66.9x the IL tier's time; the IL tier 13.8x native C's.

### Collections

#### list

A `List<Int>` built with `add`, rewritten through its indices, then iterated.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `43197606`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.78 (1.74–3.50) | 1.00x (1.00x–1.00x) | 2.66x (1.53x–3.81x) | 8 389 040 B | 28 |
| Froglet VM | 201.7 (196.8–223.7) | 110x (57.7x–128x) | 220x (169x–341x) | 8 389 056 B | 28 |
| Froglet IL | 5.62 (2.75–11.89) | 3.22x (1.54x–3.40x) | 8.56x (2.35x–13.0x) | 8 389 088 B | 28 |
| Froglet native C | 0.563 (0.511–1.27) | 0.29x (0.16x–0.71x) | 0.78x (0.61x–1.08x) | 8 388 576 B | 28 |
| C by hand *(idiomatic)* | 0.917 (0.656–1.17) | 0.38x (0.26x–0.65x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List<long>`.
- **C by hand** (idiomatic): A growable `int64_t` array, doubled as it fills.
- **Froglet VM**: 16 200 044 bytecode instructions per pass, 12.45 ns each.
- **Between the tiers**: the VM takes 39.8x the IL tier's time; the IL tier 11.0x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### particles

1 000 records in a list, each replaced through its index by a `with` copy on every pass.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `498600`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.82 (1.69–2.57) | 1.00x (1.00x–1.00x) | 16.4x (9.91x–17.7x) | 9 648 600 B | 32 |
| Froglet VM | 198.3 (188.7–198.3) | 104x (77.3x–117x) | 1832x (766x–1925x) | 31 353 320 B | 105 |
| Froglet IL | 4.36 (3.11–4.92) | 1.71x (1.70x–2.91x) | 30.2x (16.9x–47.8x) | 9 681 416 B | 32 |
| Froglet native C | 0.125 (0.117–0.222) | 0.074x (0.046x–0.12x) | 1.21x (0.45x–2.16x) | 32 704 B | 0.11 |
| C by hand, struct array *(idiomatic)* | 0.103 (0.103–0.259) | 0.061x (0.057x–0.10x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s, so every update allocates.
- **C by hand, struct array** (idiomatic): An array of structs updated in place.
- **Froglet VM**: 9 051 148 bytecode instructions per pass, 21.91 ns each.
- **Between the tiers**: the VM takes 45.4x the IL tier's time; the IL tier 37.3x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### record-list

A fresh list of 256 three-field records per pass, then scanned for a weighted total and a maximum.

[Froglet source](../Suite/Kernels/record-list.flet) · 150 000 iterations · checksum `14980227`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.40 (1.25–1.45) | 1.00x (1.00x–1.00x) | 2.41x (2.18x–2.45x) | 8 484 840 B | 57 |
| Froglet VM | 102.4 (101.1–104.5) | 74.8x (70.5x–80.6x) | 176x (170x–183x) | 26 427 960 B | 176 |
| Froglet IL | 2.68 (2.61–2.78) | 1.91x (1.80x–2.22x) | 4.69x (4.32x–4.84x) | 13 300 560 B | 89 |
| Froglet native C | 0.543 (0.537–0.558) | 0.38x (0.37x–0.45x) | 0.94x (0.90x–0.97x) | 7 132 320 B | 48 |
| C by hand *(idiomatic)* | 0.574 (0.570–0.604) | 0.42x (0.41x–0.46x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s per pass.
- **C by hand** (idiomatic): A growable array of structs per pass, doubled as `add` fills it.
- **Froglet VM**: 9 319 462 bytecode instructions per pass, 10.99 ns each.
- **Between the tiers**: the VM takes 39.1x the IL tier's time; the IL tier 4.98x native C's.
- **Froglet native C**: 585 cells reused from the pool per pass.

#### sort

A recursive Lomuto quicksort of a `List<Int>` filled by a linear congruential generator, then a position-weighted checksum.

[Froglet source](../Suite/Kernels/sort.flet) · 20 000 iterations · checksum `3990056178`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.17 (1.13–1.17) | 1.00x (1.00x–1.00x) | 1.25x (1.17x–1.28x) | 524 624 B | 26 |
| Froglet VM | 147.6 (116.0–153.0) | 126x (98.8x–136x) | 158x (126x–159x) | 524 640 B | 26 |
| Froglet IL | 1.90 (1.87–1.96) | 1.68x (1.59x–1.69x) | 2.03x (1.97x–2.10x) | 524 672 B | 26 |
| Froglet native C | 1.39 (1.33–1.39) | 1.19x (1.13x–1.23x) | 1.45x (1.44x–1.48x) | 524 256 B | 26 |
| C by hand *(idiomatic)* | 0.933 (0.919–0.962) | 0.80x (0.78x–0.85x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same quicksort on a `List<long>` — not `List.Sort`, which would be another algorithm.
- **C by hand** (idiomatic): The same quicksort on a growable `int64_t` array.
- **Froglet VM**: 10 816 431 bytecode instructions per pass, 13.65 ns each.
- **Between the tiers**: the VM takes 75.4x the IL tier's time; the IL tier 1.41x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### slices

A 32-element slice `values[start:start + 32]` taken from a 64-element list on every pass, read at `[0]` and `[-1]`.

[Froglet source](../Suite/Kernels/slices.flet) · 70 000 iterations · checksum `3346875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.37 (2.36–7.52) | 1.00x (1.00x–1.00x) | 13.9x (13.9x–81.7x) | 21 841 144 B | 312 |
| Froglet VM | 80.98 (64.18–82.77) | 27.1x (10.8x–35.1x) | 487x (378x–880x) | 58 801 160 B | 840 |
| Froglet IL | 106.3 (103.1–114.7) | 44.9x (13.7x–48.6x) | 675x (625x–1120x) | 174 721 192 B | 2496 |
| Froglet native C | absent — refused `FLETC1502`: The C backend does not emit 'SliceList' yet. | | | | |
| C by hand, copying slice *(runtime-shaped)* | 1.98 (1.97–2.07) | 0.83x (0.26x–0.88x) | 12.2x (11.6x–21.5x) | unmeasured | — |
| C by hand, optimised | 0.170 (0.092–0.170) | 0.072x (0.012x–0.072x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `List<long>` range slicing (`values[a..b]`), which copies into a new list as Froglet's does.
- **C by hand, copying slice** (runtime-shaped): Each slice copied into a fresh heap array.
- **C by hand, optimised**: A pointer and a length into the list: no copy.
- **Froglet VM**: 2 591 118 bytecode instructions per pass, 31.25 ns each.
- **Between the tiers**: the VM takes 0.72x the IL tier's time.

#### map-int

A `Map<Int, Int>` of 1 024 keys counted with `containsKey`, indexed reads and writes, then iterated.

[Froglet source](../Suite/Kernels/map-int.flet) · 200 000 iterations · checksum `102289824`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.39 (1.39–2.58) | 1.00x (1.00x–1.00x) | 4.17x (2.25x–5.81x) | 102 216 B | 0.51 |
| Froglet VM | 113.6 (96.12–124.9) | 69.3x (48.4x–81.8x) | 202x (156x–475x) | 135 560 B | 0.68 |
| Froglet IL | 43.67 (31.03–58.43) | 31.5x (12.0x–42.1x) | 70.9x (50.1x–244x) | 135 848 B | 0.68 |
| Froglet native C | absent — refused `FLETC1502`: The C backend does not emit 'CreateMap' yet. | | | | |
| C by hand, hash table *(idiomatic)* | 0.313 (0.304–0.337) | 0.22x (0.12x–0.24x) | 0.51x (0.49x–1.41x) | unmeasured | — |
| C by hand, optimised | 0.616 (0.239–0.619) | 0.24x (0.17x–0.44x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<long, long>` with `ContainsKey` and the indexer.
- **C by hand, hash table** (idiomatic): Open addressing with linear probing; one probe per update.
- **C by hand, optimised**: Every key is below 1 024, so the map becomes an array.
- **Froglet VM**: 6 019 495 bytecode instructions per pass, 18.87 ns each.
- **Between the tiers**: the VM takes 2.20x the IL tier's time.

#### map-string

A `Map<String, Int>` keyed by `"k" + str(i % 256)`: a string built, hashed and compared per update.

[Froglet source](../Suite/Kernels/map-string.flet) · 150 000 iterations · checksum `1606854`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 5.07 (4.75–5.65) | 1.00x (1.00x–1.00x) | 0.53x (0.51x–0.58x) | 4 822 312 B | 32 |
| Froglet VM | 103.9 (97.87–110.6) | 21.8x (17.3x–21.9x) | 11.2x (10.1x–11.5x) | 14 434 040 B | 96 |
| Froglet IL | 26.66 (25.50–34.60) | 5.62x (4.51x–6.83x) | 2.87x (2.64x–3.59x) | 4 834 344 B | 32 |
| Froglet native C | absent — refused `FLETC1502`: The C backend does not emit 'CreateMap' yet. | | | | |
| C by hand, hash table *(idiomatic)* | 9.64 (9.29–9.67) | 1.90x (1.71x–1.96x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<string, long>` keyed by concatenated strings.
- **C by hand, hash table** (idiomatic): FNV-1a open addressing; the key formatted on the stack, copied only when inserted.
- **Froglet VM**: 4 955 159 bytecode instructions per pass, 20.98 ns each.
- **Between the tiers**: the VM takes 3.84x the IL tier's time.

### Classes, interfaces and structs

#### methods

One long-lived class instance whose methods read and write its fields every iteration.

[Froglet source](../Suite/Kernels/methods.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.202 (0.200–0.211) | 1.00x (1.00x–1.00x) | 1.06x (1.00x–1.06x) | 0 B | 0 |
| Froglet VM | 102.7 (86.46–103.2) | 488x (427x–517x) | 516x (453x–519x) | 120 B | 0.00 |
| Froglet IL | 0.206 (0.198–0.215) | 1.02x (0.98x–1.03x) | 1.04x (1.04x–1.08x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Counter' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.199 (0.191–0.199) | 0.94x (0.94x–1.00x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed class` with auto-properties and instance methods.
- **C by hand** (idiomatic): A struct and functions taking a pointer to it.
- **Froglet VM**: 7 401 359 bytecode instructions per pass, 13.88 ns each.
- **Between the tiers**: the VM takes 478x the IL tier's time.

#### objects

Two class instances constructed with `init` per iteration and combined by a method.

[Froglet source](../Suite/Kernels/objects.flet) · 70 000 iterations · checksum `11336979`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.676 (0.622–0.715) | 1.00x (1.00x–1.00x) | 5.93x (2.13x–6.38x) | 4 480 000 B | 64 |
| Froglet VM | 107.2 (95.74–124.2) | 154x (150x–184x) | 912x (320x–1172x) | 16 800 000 B | 240 |
| Froglet IL | 0.875 (0.788–2.63) | 1.41x (1.10x–3.89x) | 8.33x (2.35x–24.8x) | 5 600 000 B | 80 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Vector' (return type); scalars only for now. | | | | |
| C by hand, heap objects *(runtime-shaped)* | 3.17 (3.05–3.21) | 4.69x (4.49x–4.91x) | 29.1x (9.59x–29.9x) | unmeasured | — |
| C by hand *(idiomatic)* | 0.106 (0.105–0.335) | 0.17x (0.16x–0.47x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `sealed class` instances per iteration.
- **C by hand, heap objects** (runtime-shaped): Each object allocated by its constructor and freed.
- **C by hand** (idiomatic): The same objects as structs on the stack.
- **Froglet VM**: 4 550 020 bytecode instructions per pass, 23.57 ns each.
- **Between the tiers**: the VM takes 109x the IL tier's time.

#### dispatch

64 objects of two classes behind an `interface`, called through it on every pass: interface dispatch.

[Froglet source](../Suite/Kernels/dispatch.flet) · 200 000 iterations · checksum `6021875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.322 (0.313–0.369) | 1.00x (1.00x–1.00x) | 0.76x (0.55x–0.98x) | 2 936 B | 0.01 |
| Froglet VM | 93.23 (71.62–99.75) | 271x (222x–298x) | 227x (123x–264x) | 10 056 B | 0.05 |
| Froglet IL | 0.567 (0.560–0.586) | 1.76x (1.59x–1.79x) | 1.37x (0.97x–1.55x) | 5 480 B | 0.03 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Square' (return type); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.410 (0.378–0.582) | 1.31x (1.03x–1.81x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An interface and two `sealed class`es in a `List<IShape>`.
- **C by hand** (idiomatic): A table of function pointers per class, every call through it.
- **Froglet VM**: 5 470 897 bytecode instructions per pass, 17.04 ns each.
- **Between the tiers**: the VM takes 167x the IL tier's time.

#### structs

A `struct` with a mutating method, copied on assignment and on a by-value call and returned.

[Froglet source](../Suite/Kernels/structs.flet) · 70 000 iterations · checksum `699798729`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.254 (0.092–0.255) | 1.00x (1.00x–1.00x) | 2.71x (1.04x–2.83x) | 0 B | 0 |
| Froglet VM | 170.9 (146.4–279.3) | 672x (575x–3019x) | 1818x (1626x–3138x) | 33 600 240 B | 480 |
| Froglet IL | 0.830 (0.741–1.01) | 3.26x (2.91x–10.9x) | 8.83x (8.23x–11.4x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Vec2' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.090 (0.089–0.094) | 0.37x (0.35x–0.96x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A mutable C# `struct`, the same copies.
- **C by hand** (idiomatic): A C struct: C's own value semantics.
- **Froglet VM**: 5 810 156 bytecode instructions per pass, 29.41 ns each.
- **Between the tiers**: the VM takes 206x the IL tier's time.

### Sum types and errors

#### enums

A payload enum built from a literal `match` and destructured by another, plus a plain enum turned by an exhaustive `match`.

[Froglet source](../Suite/Kernels/enums.flet) · 80 000 iterations · checksum `4519767`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.07 (0.826–1.19) | 1.00x (1.00x–1.00x) | 6.77x (5.43x–7.51x) | 2 133 336 B | 27 |
| Froglet VM | 107.7 (103.1–111.8) | 96.5x (90.7x–135x) | 682x (653x–736x) | 9 600 080 B | 120 |
| Froglet IL | 2.17 (2.16–2.22) | 2.03x (1.82x–2.68x) | 13.7x (13.7x–14.6x) | 1 493 352 B | 19 |
| Froglet native C | 0.124 (0.124–0.125) | 0.12x (0.10x–0.15x) | 0.78x (0.78x–0.82x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.158 (0.152–0.158) | 0.15x (0.13x–0.18x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract record with three sealed cases and switch expressions; a C# `enum` for the plain one.
- **C by hand** (idiomatic): A tagged union by value and `switch`.
- **Froglet VM**: 6 413 363 bytecode instructions per pass, 16.79 ns each.
- **Between the tiers**: the VM takes 49.8x the IL tier's time; the IL tier 17.5x native C's.

#### optional

A function returning `Int?`, consumed with `??` and a `!= null` test.

[Froglet source](../Suite/Kernels/optional.flet) · 300 000 iterations · checksum `10299461`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.433 (0.428–0.465) | 1.00x (1.00x–1.00x) | 1.09x (0.36x–1.17x) | 0 B | 0 |
| Froglet VM | 106.3 (91.00–118.1) | 245x (196x–276x) | 229x (99.7x–268x) | 0 B | 0 |
| Froglet IL | 1.46 (1.45–1.46) | 3.36x (3.14x–3.39x) | 3.67x (1.22x–3.67x) | 0 B | 0 |
| Froglet native C | 0.466 (0.465–0.466) | 1.08x (1.00x–1.09x) | 1.17x (0.39x–1.17x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.398 (0.397–1.19) | 0.92x (0.86x–2.77x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `long?` (`Nullable<long>`).
- **C by hand** (idiomatic): A flag and a value returned together.
- **Froglet VM**: 11 500 020 bytecode instructions per pass, 9.25 ns each.
- **Between the tiers**: the VM takes 72.9x the IL tier's time; the IL tier 3.13x native C's.

#### result

`Result<Int, String>` built with `Ok`/`Err`, propagated by two `?`, and matched; one call in ten takes the error path.

[Froglet source](../Suite/Kernels/result.flet) · 60 000 iterations · checksum `9149048`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.890 (0.868–0.911) | 1.00x (1.00x–1.00x) | 6.78x (2.06x–7.00x) | 3 892 464 B | 65 |
| Froglet VM | 179.2 (133.1–185.0) | 197x (150x–213x) | 1048x (405x–1445x) | 15 295 632 B | 255 |
| Froglet IL | 2.49 (2.32–4.24) | 2.86x (2.55x–4.76x) | 19.4x (5.25x–33.4x) | 6 952 560 B | 116 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (stack slot 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.128 (0.127–0.443) | 0.15x (0.14x–0.49x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract `Result` record with `Ok` and `Err` cases and an early return for each `?`.
- **C by hand** (idiomatic): A struct with an ok flag returned by value.
- **Froglet VM**: 4 318 160 bytecode instructions per pass, 41.51 ns each.
- **Between the tiers**: the VM takes 74.4x the IL tier's time.

#### exceptions

`try`/`catch` around a call that throws an `Error` one time in fifty.

[Froglet source](../Suite/Kernels/exceptions.flet) · 400 000 iterations · checksum `392072000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 82.94 (75.41–91.76) | 1.00x (1.00x–1.00x) | 170x (152x–188x) | 1 602 080 B | 4.01 |
| Froglet VM | 101.3 (95.35–110.4) | 1.26x (1.10x–1.33x) | 208x (193x–226x) | 448 000 B | 1.12 |
| Froglet IL | 101.4 (99.64–117.1) | 1.28x (1.22x–1.32x) | 208x (201x–240x) | 4 736 000 B | 12 |
| Froglet native C | 0.617 (0.617–0.617) | 0.007x (0.007x–0.008x) | 1.26x (1.25x–1.26x) | 0 B | 0 |
| C by hand, setjmp/longjmp *(runtime-shaped)* | 294.0 (202.5–327.5) | 3.20x (2.69x–3.95x) | 603x (409x–671x) | unmeasured | — |
| C by hand, error codes *(idiomatic)* | 0.488 (0.488–0.495) | 0.006x (0.005x–0.007x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A custom `Exception` thrown and caught.
- **C by hand, setjmp/longjmp** (runtime-shaped): The nearest C has to throwing: a jump buffer per `try`.
- **C by hand, error codes** (idiomatic): An error code the caller tests, which is how C writes this.
- **Froglet VM**: 11 704 020 bytecode instructions per pass, 8.65 ns each.
- **Between the tiers**: the VM takes 0.96x the IL tier's time; the IL tier 164x native C's.

### Strings and text

#### strings

`"frog" + str(i % 1000)`, then an interpolation `"${name}:${i % 7}"`, its `length` and a `contains`.

[Froglet source](../Suite/Kernels/strings.flet) · 200 000 iterations · checksum `1832200`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.65 (6.60–9.93) | 1.00x (1.00x–1.00x) | 0.19x (0.13x–0.57x) | 20 464 000 B | 102 |
| Froglet VM | 127.7 (126.3–179.5) | 19.0x (18.1x–19.3x) | 3.53x (2.61x–10.3x) | 28 464 000 B | 142 |
| Froglet IL | 70.45 (37.92–83.46) | 7.09x (5.70x–12.6x) | 1.70x (1.06x–4.05x) | 28 464 000 B | 142 |
| Froglet native C | absent — refused `FLETC1502`: The C backend does not emit 'CallNative' yet. | | | | |
| C by hand, heap strings *(runtime-shaped)* | 88.11 (83.52–91.80) | 13.3x (8.41x–13.8x) | 2.56x (1.80x–4.80x) | unmeasured | — |
| C by hand *(idiomatic)* | 35.80 (17.39–48.97) | 5.38x (1.75x–7.42x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Concatenation, `ToString`, an interpolated string, `Length` and `Contains`.
- **C by hand, heap strings** (runtime-shaped): Every string an immutable heap copy, as in Froglet and C#.
- **C by hand** (idiomatic): `snprintf` into a stack buffer.
- **Froglet VM**: 7 616 820 bytecode instructions per pass, 16.77 ns each.
- **Between the tiers**: the VM takes 2.55x the IL tier's time.

#### string-build

`line = line + str(i % 10)` until the line reaches 64 characters, then `indexOf` and a reset: a string grown one character at a time.

[Froglet source](../Suite/Kernels/string-build.flet) · 500 000 iterations · checksum `539064`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.98 (6.72–7.26) | 1.00x (1.00x–1.00x) | 0.32x (0.30x–0.32x) | 44 811 464 B | 90 |
| Froglet VM | 174.6 (138.5–198.1) | 25.0x (19.1x–29.5x) | 7.92x (6.14x–8.82x) | 44 811 464 B | 90 |
| Froglet IL | 25.82 (16.41–27.08) | 3.73x (2.35x–3.84x) | 1.15x (0.74x–1.20x) | 44 811 464 B | 90 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (stack slot 0); scalars only for now. | | | | |
| C by hand, heap strings *(runtime-shaped)* | 103.7 (68.82–117.1) | 15.4x (9.86x–16.1x) | 4.62x (3.12x–5.19x) | unmeasured | — |
| C by hand *(idiomatic)* | 22.45 (22.04–22.56) | 3.16x (3.11x–3.34x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same concatenation — not a `StringBuilder`, which Froglet does not have.
- **C by hand, heap strings** (runtime-shaped): A new heap string per step, the old one copied and freed.
- **C by hand** (idiomatic): One buffer appended in place with `snprintf`.
- **Froglet VM**: 10 585 958 bytecode instructions per pass, 16.49 ns each.
- **Between the tiers**: the VM takes 7.67x the IL tier's time.

#### text

The String library on one sentence: `trim`, `substring`, `toUpper`, `replace`, `indexOf`, `startsWith`, `endsWith`.

[Froglet source](../Suite/Kernels/text.flet) · 200 000 iterations · checksum `3240000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 23.63 (16.20–36.82) | 1.00x (1.00x–1.00x) | 3.43x (1.90x–5.29x) | 54 400 000 B | 272 |
| Froglet VM | 320.1 (226.7–331.2) | 13.5x (8.99x–14.0x) | 46.4x (26.6x–47.6x) | 54 400 000 B | 272 |
| Froglet IL | 111.2 (100.2–201.6) | 5.47x (4.24x–6.87x) | 14.5x (13.0x–29.0x) | 54 400 000 B | 272 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (stack slot 0); scalars only for now. | | | | |
| C by hand, heap strings *(runtime-shaped)* | 53.88 (29.42–98.59) | 2.68x (1.25x–3.33x) | 6.32x (4.27x–14.2x) | unmeasured | — |
| C by hand, optimised | 6.96 (6.89–8.53) | 0.29x (0.19x–0.53x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `string` methods, ordinal and invariant as Froglet's.
- **C by hand, heap strings** (runtime-shaped): Each method returns a fresh heap copy.
- **C by hand, optimised**: Views instead of copies; only the two rewritten strings are written, on the stack.
- **Froglet VM**: 10 480 023 bytecode instructions per pass, 30.54 ns each.
- **Between the tiers**: the VM takes 2.04x the IL tier's time.

