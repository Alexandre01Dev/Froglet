# Froglet benchmark suite, 2026-11-21

Every kernel below is one Froglet program run on the three Froglet tiers — the bytecode VM, the typed IL tier and the native C backend — against a same-program C# counterpart and one or more hand-written C counterparts. Every column that has a figure returned the same checksum as C# on every run; a column that did not is shown without a figure, with the reason.

| | |
|---|---|
| Date | 2026-11-21 03:43 (UTC+01:00) |
| Machine | Apple M1 Pro, 8 logical cores, 16 GB |
| Operating system | macOS 27.0 (Darwin 27.0.0), arm64 |
| .NET | .NET 10.0.3, Release build, workstation GC (interactive latency mode) |
| C compiler | Apple clang version 21.0.0 (clang-2100.4.1.1), `-std=c11 -O2` |
| Commit | 8279230c |
| Settings | 3 runs × (3 warm-ups + 7 samples), iteration scale 1 |
| Duration | 3.7 min |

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
| C# | 31 of 31 | **1.00x** | **2.59x** |
| Froglet VM | 31 of 31 | **100x** | **264x** |
| Froglet IL | 31 of 31 | **2.50x** | **6.53x** |
| Froglet native C | 14 of 31 | **0.34x** | **0.96x** |
| C by hand, reference (optimised, else idiomatic) | 31 of 31 | **0.39x** | **1.00x** |
| C by hand, idiomatic | 24 of 31 | **0.52x** | **1.01x** |
| C by hand, runtime-shaped | 8 of 31 | **2.28x** | **10.3x** |

### The three tiers on the kernels all of them ran (14)

`integer`, `control`, `calls`, `widths`, `float`, `units`, `record`, `state`, `step`, `nested`, `allocation`, `list`, `particles`, `record-list`.

| Column | vs C# | vs C |
|---|---|---|
| C# | **1.00x** | **2.81x** |
| Froglet VM | **123x** | **351x** |
| Froglet IL | **1.18x** | **3.34x** |
| Froglet native C | **0.34x** | **0.96x** |
| C by hand, reference (optimised, else idiomatic) | **0.36x** | **1.00x** |
| C by hand, idiomatic | **0.45x** | **1.00x** |
| C by hand, runtime-shaped | **0.37x** | **1.87x** |

### Between the tiers

| Ratio | Kernels | Geometric mean | Range of kernels |
|---|---|---|---|
| VM ÷ IL | 31 | **39.9x** | 1.29x (`text`) to 926x (`refs`) |
| IL ÷ native C | 14 | **3.50x** | 0.76x (`state`) to 51.5x (`particles`) |
| VM ÷ native C | 14 | **370x** | 121x (`float`) to 1034x (`particles`) |

### By aspect, against C#

| Aspect | Kernels | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|
| Scalars and control flow | 5 | 216x | 2.06x | 0.72x | 0.69x |
| Functions | 3 | 273x | 3.65x | 1.79x (1) | 0.45x |
| Records | 5 | 79.0x | 0.35x | 0.15x | 0.18x |
| Collections | 7 | 57.2x | 6.10x | 0.21x (3) | 0.28x |
| Classes, interfaces and structs | 4 | 403x | 2.53x | — | 0.67x |
| Sum types and errors | 4 | 68.1x | 2.50x | — | 0.14x |
| Strings and text | 3 | 15.2x | 7.99x | — | 1.62x |

A cell is the geometric mean over the kernels that column ran, with their count when it is not all of them.

## Every kernel at a glance

Ratios against C#; C# itself in milliseconds. A code is a refusal, with its message under [Refusals](#refusals).

| Kernel | Aspect | C# | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|---|
| [`integer`](#integer) | Scalars and control flow | 0.867 ms | 182x | 1.44x | 0.91x | 0.91x |
| [`control`](#control) | Scalars and control flow | 0.118 ms | 332x | 1.02x | 0.33x | 0.35x |
| [`widths`](#widths) | Scalars and control flow | 2.07 ms | 179x | 1.15x | 0.52x | 0.41x |
| [`float`](#float) | Scalars and control flow | 3.39 ms | 127x | 1.04x | 1.18x | 1.09x |
| [`units`](#units) | Scalars and control flow | 0.897 ms | 339x | 21.2x | 1.05x | 1.09x |
| [`calls`](#calls) | Functions | 0.439 ms | 214x | 1.59x | 1.79x | 1.57x |
| [`closures`](#closures) | Functions | 0.829 ms | 99.5x | 30.0x | `FLETC1501` | 0.053x |
| [`refs`](#refs) | Functions | 0.182 ms | 960x | 1.02x | `FLETC1501` | 1.10x |
| [`record`](#record) | Records | 2.70 ms | 70.5x | 0.19x | 0.15x | 0.19x |
| [`state`](#state) | Records | 1.64 ms | 97.4x | 0.18x | 0.23x | 0.27x |
| [`step`](#step) | Records | 1.52 ms | 123x | 0.78x | 0.26x | 0.32x |
| [`nested`](#nested) | Records | 1.47 ms | 65.6x | 0.11x | 0.11x | 0.13x |
| [`allocation`](#allocation) | Records | 4.10 ms | 55.4x | 1.67x | 0.094x | 0.096x |
| [`list`](#list) | Collections | 1.56 ms | 102x | 3.94x | 0.33x | 0.42x |
| [`particles`](#particles) | Collections | 1.76 ms | 67.1x | 3.38x | 0.064x | 0.059x |
| [`record-list`](#record-list) | Collections | 1.28 ms | 83.2x | 2.75x | 0.41x | 0.45x |
| [`sort`](#sort) | Collections | 1.07 ms | 114x | 4.64x | `FLETC1501` | 0.84x |
| [`slices`](#slices) | Collections | 2.25 ms | 34.4x | 23.1x | `FLETC1501` | 0.041x |
| [`map-int`](#map-int) | Collections | 1.20 ms | 61.4x | 14.1x | `FLETC1502` | 0.20x |
| [`map-string`](#map-string) | Collections | 4.85 ms | 14.5x | 5.67x | `FLETC1502` | 1.90x |
| [`methods`](#methods) | Classes, interfaces and structs | 0.197 ms | 533x | 0.99x | `FLETC1501` | 0.95x |
| [`objects`](#objects) | Classes, interfaces and structs | 0.605 ms | 154x | 1.25x | `FLETC1501` | 0.19x |
| [`dispatch`](#dispatch) | Classes, interfaces and structs | 0.346 ms | 212x | 3.95x | `FLETC1501` | 1.09x |
| [`structs`](#structs) | Classes, interfaces and structs | 0.086 ms | 1511x | 8.36x | `FLETC1501` | 1.05x |
| [`enums`](#enums) | Sum types and errors | 0.883 ms | 117x | 2.42x | `FLETC1501` | 0.17x |
| [`optional`](#optional) | Sum types and errors | 0.419 ms | 283x | 4.20x | `FLETC1501` | 0.95x |
| [`result`](#result) | Sum types and errors | 0.828 ms | 139x | 3.00x | `FLETC1501` | 0.14x |
| [`exceptions`](#exceptions) | Sum types and errors | 25.34 ms | 4.64x | 1.29x | `FLETC1501` | 0.019x |
| [`strings`](#strings) | Strings and text | 6.36 ms | 16.1x | 9.29x | `FLETC1501` | 2.64x |
| [`string-build`](#string-build) | Strings and text | 6.25 ms | 19.2x | 6.17x | `FLETC1501` | 3.33x |
| [`text`](#text) | Strings and text | 13.77 ms | 11.4x | 8.90x | `FLETC1501` | 0.49x |

## Refusals

What each backend declined, in its own words. This list is the coverage gap of each tier, kernel by kernel; the VM and C# run everything.

| Kernel | Column | Code | Reason |
|---|---|---|---|
| `closures` | Froglet native C | `FLETC1501` | The C backend has no representation for 'fun(Int): Int' (parameter 0); scalars only for now. |
| `refs` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Ref<Int64>' (parameter 0); scalars only for now. |
| `sort` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Null' (stack slot 0); scalars only for now. |
| `slices` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Null' (stack slot 3); scalars only for now. |
| `map-int` | Froglet native C | `FLETC1502` | The C backend does not emit 'CreateMap' yet. |
| `map-string` | Froglet native C | `FLETC1502` | The C backend does not emit 'CreateMap' yet. |
| `methods` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Counter' (parameter 0); scalars only for now. |
| `objects` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Vector' (return type); scalars only for now. |
| `dispatch` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Square' (return type); scalars only for now. |
| `structs` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Vec2' (parameter 0); scalars only for now. |
| `enums` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Shape' (parameter 0); scalars only for now. |
| `optional` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Null' (stack slot 0); scalars only for now. |
| `result` | Froglet native C | `FLETC1501` | The C backend has no representation for 'Result<Int, String>' (return type); scalars only for now. |
| `exceptions` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (constant of kind String); scalars only for now. |
| `strings` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (constant of kind String); scalars only for now. |
| `string-build` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (constant of kind String); scalars only for now. |
| `text` | Froglet native C | `FLETC1501` | The C backend has no representation for 'String' (constant of kind String); scalars only for now. |

By code:

- Froglet native C: `FLETC1501` — 15: `closures`, `refs`, `sort`, `slices`, `methods`, `objects`, `dispatch`, `structs`, `enums`, `optional`, `result`, `exceptions`, `strings`, `string-build`, `text`
- Froglet native C: `FLETC1502` — 2: `map-int`, `map-string`

### Failures

None: every column that compiled ran, agreed with C# on every run, and the emitted C left no live cell.

## Kernels

### Scalars and control flow

#### integer

Checked integer arithmetic in a `while` loop. Allocates nothing; the control every other row is read against.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 1 000 000 iterations · checksum `143997165`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.867 (0.853–0.868) | 1.00x (1.00x–1.00x) | 1.10x (1.09x–1.14x) | 0 B | 0 |
| Froglet VM | 157.5 (144.1–166.2) | 182x (169x–192x) | 197x (192x–211x) | 0 B | 0 |
| Froglet IL | 1.24 (1.20–1.25) | 1.44x (1.38x–1.45x) | 1.56x (1.52x–1.65x) | 0 B | 0 |
| Froglet native C | 0.792 (0.764–0.810) | 0.91x (0.90x–0.93x) | 1.02x (1.00x–1.02x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.789 (0.750–0.798) | 0.91x (0.88x–0.92x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `for` loop over `long`.
- **C by hand** (idiomatic): The same loop with the runtime's checked helpers.
- **Froglet VM**: 17 000 020 bytecode instructions per pass, 9.26 ns each.
- **Between the tiers**: the VM takes 126x the IL tier's time; the IL tier 1.54x native C's.

#### control

`for` over an integer range with `continue`, an inner `for … step 3` with `break`, a literal `match` and an `if` expression.

[Froglet source](../Suite/Kernels/control.flet) · 32 000 iterations · checksum `218180`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.118 (0.118–0.122) | 1.00x (1.00x–1.00x) | 2.88x (2.88x–2.97x) | 0 B | 0 |
| Froglet VM | 39.24 (38.09–45.98) | 332x (323x–377x) | 957x (929x–1121x) | 0 B | 0 |
| Froglet IL | 0.120 (0.120–0.121) | 1.02x (0.98x–1.02x) | 2.93x (2.92x–2.94x) | 0 B | 0 |
| Froglet native C | 0.039 (0.038–0.041) | 0.33x (0.31x–0.35x) | 0.95x (0.93x–1.00x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.041 (0.041–0.041) | 0.35x (0.34x–0.35x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `for` loops, `continue`/`break`, a switch expression and the conditional operator.
- **C by hand** (idiomatic): `for` loops, a `switch` and the ternary operator.
- **Froglet VM**: 4 386 828 bytecode instructions per pass, 8.95 ns each.
- **Between the tiers**: the VM takes 325x the IL tier's time; the IL tier 3.09x native C's.

#### widths

`UInt8`, `UInt16`, `UInt32` and `Int32` locals updated with mixed-width arithmetic; every assignment back to a narrow type is range-checked.

[Froglet source](../Suite/Kernels/widths.flet) · 400 000 iterations · checksum `1193690481`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.07 (2.06–2.08) | 1.00x (1.00x–1.00x) | 2.43x (2.42x–2.44x) | 0 B | 0 |
| Froglet VM | 369.9 (289.3–623.0) | 179x (140x–300x) | 437x (338x–730x) | 0 B | 0 |
| Froglet IL | 2.36 (2.33–3.11) | 1.15x (1.12x–1.50x) | 2.79x (2.72x–3.64x) | 0 B | 0 |
| Froglet native C | 1.07 (1.07–1.18) | 0.52x (0.52x–0.57x) | 1.27x (1.25x–1.39x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.854 (0.847–0.856) | 0.41x (0.41x–0.41x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `byte`, `ushort`, `uint` and `int` with the explicit narrowing casts C# requires.
- **C by hand** (idiomatic): `uint8_t` … `int32_t`, with Froglet's narrowing range checks written out.
- **Froglet VM**: 19 610 596 bytecode instructions per pass, 18.86 ns each.
- **Between the tiers**: the VM takes 156x the IL tier's time; the IL tier 2.20x native C's.

#### float

A non-linear spring integrated with `Float`s: a division, multiplications and additions per step. Returns the `Float`, compared by bit pattern.

[Froglet source](../Suite/Kernels/float.flet) · 300 000 iterations · checksum `123453.0984183558 (bits 0x40FE23D1931F2038)`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 3.39 (3.38–3.39) | 1.00x (1.00x–1.00x) | 0.92x (0.85x–0.98x) | 0 B | 0 |
| Froglet VM | 430.0 (428.0–481.0) | 127x (127x–142x) | 116x (108x–139x) | 0 B | 0 |
| Froglet IL | 3.51 (3.49–21.11) | 1.04x (1.03x–6.23x) | 0.96x (0.87x–6.09x) | 0 B | 0 |
| Froglet native C | 3.99 (3.55–4.03) | 1.18x (1.05x–1.19x) | 1.10x (0.89x–1.15x) | 0 B | 0 |
| C by hand *(idiomatic)* | 3.67 (3.46–4.00) | 1.09x (1.02x–1.18x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `double` arithmetic in the same order (RyuJIT does not fuse multiply-adds).
- **C by hand** (idiomatic): The same `double`s with the division checked and `FP_CONTRACT OFF`, so no multiply-add is fused.
- **Froglet VM**: 13 200 031 bytecode instructions per pass, 32.58 ns each.
- **Between the tiers**: the VM takes 122x the IL tier's time; the IL tier 0.98x native C's.

#### units

`Duration` and `Angle` accumulators (`16ms`, `3deg`) compared against `1s` and `360deg`. Both are erased to `Float` at runtime.

[Froglet source](../Suite/Kernels/units.flet) · 800 000 iterations · checksum `12806666`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.897 (0.893–1.38) | 1.00x (1.00x–1.00x) | 0.92x (0.92x–1.51x) | 0 B | 0 |
| Froglet VM | 415.5 (304.4–429.4) | 339x (301x–481x) | 440x (311x–454x) | 0 B | 0 |
| Froglet IL | 21.44 (19.01–82.09) | 21.2x (15.5x–91.9x) | 23.4x (19.4x–84.2x) | 0 B | 0 |
| Froglet native C | 0.937 (0.936–0.938) | 1.05x (0.68x–1.05x) | 0.96x (0.96x–1.02x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.975 (0.915–0.978) | 1.09x (0.66x–1.09x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `double` seconds and radians, the literals normalised exactly as the lexer does.
- **C by hand** (idiomatic): `double` seconds and radians with the lexer's normalisation.
- **Froglet VM**: 20 155 764 bytecode instructions per pass, 20.62 ns each.
- **Between the tiers**: the VM takes 16.0x the IL tier's time; the IL tier 22.9x native C's.

### Functions

#### calls

Doubly recursive `fib(10 + i % 8)`: about 1 650 calls per iteration, nothing allocated. Function-call cost alone.

[Froglet source](../Suite/Kernels/calls.flet) · 300 iterations · checksum `151925`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.439 (0.439–0.441) | 1.00x (1.00x–1.00x) | 0.64x (0.63x–0.64x) | 0 B | 0 |
| Froglet VM | 94.06 (93.42–107.3) | 214x (212x–245x) | 136x (135x–153x) | 0 B | 0 |
| Froglet IL | 0.700 (0.691–0.709) | 1.59x (1.57x–1.62x) | 1.01x (1.00x–1.01x) | 0 B | 0 |
| Froglet native C | 0.787 (0.772–1.42) | 1.79x (1.75x–3.23x) | 1.12x (1.12x–2.05x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.691 (0.691–0.701) | 1.57x (1.57x–1.60x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same recursive static method.
- **C by hand** (idiomatic): The same recursion, with checked addition.
- **Froglet VM**: 4 917 620 bytecode instructions per pass, 19.13 ns each.
- **Between the tiers**: the VM takes 136x the IL tier's time; the IL tier 0.90x native C's.

#### closures

A higher-order `apply(f, x)` called with a non-capturing lambda, a lambda capturing a loop-local (a fresh closure every iteration) and one mutating a captured accumulator.

[Froglet source](../Suite/Kernels/closures.flet) · 40 000 iterations · checksum `5836706`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.829 (0.825–0.851) | 1.00x (1.00x–1.00x) | 18.8x (18.8x–19.3x) | 3 520 088 B | 88 |
| Froglet VM | 84.34 (40.36–84.68) | 99.5x (48.9x–102x) | 1917x (917x–1925x) | 22 080 384 B | 552 |
| Froglet IL | 24.76 (24.56–28.04) | 30.0x (28.9x–33.8x) | 563x (558x–637x) | 59 840 272 B | 1496 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'fun(Int): Int' (parameter 0); scalars only for now. | | | | |
| C by hand, heap environments *(runtime-shaped)* | 0.955 (0.923–0.958) | 1.15x (1.08x–1.16x) | 21.7x (21.0x–21.8x) | unmeasured | — |
| C by hand, optimised | 0.044 (0.044–0.044) | 0.053x (0.052x–0.053x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `Func<long, long>` lambdas: the loop-local capture allocates a closure and a delegate per iteration, as Froglet allocates a cell.
- **C by hand, heap environments** (runtime-shaped): Function pointer plus environment; every captured variable in its own heap cell.
- **C by hand, optimised**: The same closures with their environments on the stack, since none escapes.
- **Froglet VM**: 2 000 028 bytecode instructions per pass, 42.17 ns each.
- **Between the tiers**: the VM takes 3.01x the IL tier's time.

#### refs

`bump(ref total, x)`: a function mutating its caller's locals through `ref` parameters.

[Froglet source](../Suite/Kernels/refs.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.182 (0.182–0.182) | 1.00x (1.00x–1.00x) | 0.91x (0.89x–0.95x) | 0 B | 0 |
| Froglet VM | 174.3 (163.4–188.9) | 960x (898x–1040x) | 876x (801x–984x) | 0 B | 0 |
| Froglet IL | 0.185 (0.174–0.188) | 1.02x (0.96x–1.04x) | 0.91x (0.90x–0.95x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Ref<Int64>' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.199 (0.192–0.204) | 1.10x (1.06x–1.12x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `ref long` parameters.
- **C by hand** (idiomatic): Pointer parameters.
- **Froglet VM**: 7 000 025 bytecode instructions per pass, 24.89 ns each.
- **Between the tiers**: the VM takes 926x the IL tier's time.

### Records

#### record

A two-field record and a `with` copy built per iteration and dropped.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.70 (2.40–3.34) | 1.00x (1.00x–1.00x) | 5.18x (4.95x–6.95x) | 19 200 000 B | 64 |
| Froglet VM | 178.6 (173.8–190.4) | 70.5x (53.5x–72.5x) | 365x (359x–372x) | 62 400 000 B | 208 |
| Froglet IL | 0.483 (0.475–0.522) | 0.19x (0.14x–0.20x) | 1.00x (0.98x–1.01x) | 0 B | 0 |
| Froglet native C | 0.384 (0.382–0.392) | 0.15x (0.12x–0.16x) | 0.79x (0.75x–0.80x) | 0 B | 0 |
| C by hand, heap records *(runtime-shaped)* | 0.897 (0.897–0.996) | 0.37x (0.27x–0.37x) | 1.87x (1.85x–1.91x) | unmeasured | — |
| C by hand, optimised | 0.484 (0.480–0.521) | 0.19x (0.14x–0.20x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` and a `with` expression: two allocations per iteration.
- **C by hand, heap records** (runtime-shaped): Typed fields in reference-counted cells from a pool.
- **C by hand, optimised**: The records replaced by their fields, since they never escape.
- **Froglet VM**: 13 800 020 bytecode instructions per pass, 12.94 ns each.
- **Between the tiers**: the VM takes 366x the IL tier's time; the IL tier 1.26x native C's.

#### state

A record updated with `with` around a loop with branches: alive across the back edge and every join.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.64 (1.63–1.64) | 1.00x (1.00x–1.00x) | 3.75x (3.68x–3.84x) | 12 012 000 B | 40 |
| Froglet VM | 160.0 (159.2–160.0) | 97.4x (97.2x–98.1x) | 364x (361x–374x) | 76 838 400 B | 256 |
| Froglet IL | 0.289 (0.289–0.292) | 0.18x (0.18x–0.18x) | 0.67x (0.65x–0.67x) | 0 B | 0 |
| Froglet native C | 0.379 (0.374–0.383) | 0.23x (0.23x–0.23x) | 0.88x (0.84x–0.89x) | 0 B | 0 |
| C by hand, optimised | 0.437 (0.428–0.443) | 0.27x (0.26x–0.27x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` updated with `with`.
- **C by hand, optimised**: Three locals.
- **Froglet VM**: 12 002 878 bytecode instructions per pass, 13.33 ns each.
- **Between the tiers**: the VM takes 554x the IL tier's time; the IL tier 0.76x native C's.

#### step

`state = step(state)`: the same update done by a function, so the record crosses a call both ways every iteration.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.52 (1.51–1.63) | 1.00x (1.00x–1.00x) | 3.12x (3.11x–3.30x) | 12 012 000 B | 40 |
| Froglet VM | 187.5 (186.9–189.9) | 123x (117x–124x) | 385x (383x–388x) | 76 838 400 B | 256 |
| Froglet IL | 1.19 (1.16–1.20) | 0.78x (0.71x–0.79x) | 2.43x (2.36x–2.48x) | 0 B | 0 |
| Froglet native C | 0.396 (0.396–0.396) | 0.26x (0.24x–0.26x) | 0.81x (0.80x–0.82x) | 0 B | 0 |
| C by hand, optimised | 0.489 (0.482–0.493) | 0.32x (0.30x–0.32x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` passed to and returned from a static method.
- **C by hand, optimised**: A struct passed and returned by value.
- **Froglet VM**: 13 501 530 bytecode instructions per pass, 13.89 ns each.
- **Between the tiers**: the VM takes 158x the IL tier's time; the IL tier 3.00x native C's.

#### nested

A record holding two records, advanced by a function and bounced off four walls with `with` updates of the inner records.

[Froglet source](../Suite/Kernels/nested.flet) · 100 000 iterations · checksum `50407894`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.47 (1.41–1.54) | 1.00x (1.00x–1.00x) | 7.92x (7.35x–8.01x) | 7 235 888 B | 72 |
| Froglet VM | 96.83 (96.68–98.04) | 65.6x (63.8x–68.6x) | 511x (504x–520x) | 23 315 640 B | 233 |
| Froglet IL | 0.163 (0.163–0.163) | 0.11x (0.11x–0.12x) | 0.85x (0.85x–0.87x) | 0 B | 0 |
| Froglet native C | 0.160 (0.160–0.162) | 0.11x (0.11x–0.11x) | 0.84x (0.83x–0.86x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.192 (0.186–0.192) | 0.13x (0.12x–0.14x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Nested `sealed record`s with `with`.
- **C by hand** (idiomatic): Nested structs passed and returned by value.
- **Froglet VM**: 7 609 746 bytecode instructions per pass, 12.72 ns each.
- **Between the tiers**: the VM takes 596x the IL tier's time; the IL tier 1.02x native C's.

#### allocation

A record, a `with` copy and a list of three per iteration, then dropped: the shape of a frame that builds data.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.10 (3.84–4.65) | 1.00x (1.00x–1.00x) | 10.4x (9.89x–12.1x) | 33 600 000 B | 112 |
| Froglet VM | 217.5 (212.5–231.6) | 55.4x (46.8x–56.5x) | 565x (548x–589x) | 105 600 000 B | 352 |
| Froglet IL | 6.42 (6.41–48.89) | 1.67x (1.38x–11.9x) | 16.7x (16.5x–124x) | 28 800 000 B | 96 |
| Froglet native C | 0.384 (0.384–0.387) | 0.094x (0.083x–0.10x) | 1.00x (0.98x–1.00x) | 0 B | 0 |
| C by hand, optimised | 0.388 (0.385–0.393) | 0.096x (0.083x–0.10x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record`, its `with` copy and a `long[]` per iteration.
- **C by hand, optimised**: No records, and the list of three on the stack.
- **Froglet VM**: 17 100 020 bytecode instructions per pass, 12.72 ns each.
- **Between the tiers**: the VM takes 33.1x the IL tier's time; the IL tier 16.7x native C's.

### Collections

#### list

A `List<Int>` built with `add`, rewritten through its indices, then iterated.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `43197606`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.56 (1.55–1.68) | 1.00x (1.00x–1.00x) | 2.37x (2.35x–2.53x) | 8 389 040 B | 28 |
| Froglet VM | 160.3 (159.6–160.5) | 102x (95.8x–103x) | 242x (241x–244x) | 27 589 088 B | 92 |
| Froglet IL | 6.13 (5.96–6.40) | 3.94x (3.56x–4.09x) | 9.37x (8.99x–9.61x) | 8 389 088 B | 28 |
| Froglet native C | 0.534 (0.517–0.536) | 0.33x (0.32x–0.35x) | 0.81x (0.78x–0.82x) | 8 388 576 B | 28 |
| C by hand *(idiomatic)* | 0.663 (0.654–0.666) | 0.42x (0.40x–0.43x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List<long>`.
- **C by hand** (idiomatic): A growable `int64_t` array, doubled as it fills.
- **Froglet VM**: 16 200 044 bytecode instructions per pass, 9.90 ns each.
- **Between the tiers**: the VM takes 26.0x the IL tier's time; the IL tier 11.4x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### particles

1 000 records in a list, each replaced through its index by a `with` copy on every pass.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `498600`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.76 (1.63–1.78) | 1.00x (1.00x–1.00x) | 17.1x (16.8x–17.2x) | 9 648 600 B | 32 |
| Froglet VM | 117.9 (117.5–118.1) | 67.1x (66.4x–72.2x) | 1146x (1144x–1212x) | 50 553 416 B | 169 |
| Froglet IL | 5.87 (5.87–5.95) | 3.38x (3.31x–3.60x) | 57.7x (57.0x–60.5x) | 9 681 416 B | 32 |
| Froglet native C | 0.114 (0.110–0.117) | 0.064x (0.062x–0.072x) | 1.11x (1.07x–1.21x) | 32 704 B | 0.11 |
| C by hand, struct array *(idiomatic)* | 0.103 (0.097–0.103) | 0.059x (0.058x–0.060x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s, so every update allocates.
- **C by hand, struct array** (idiomatic): An array of structs updated in place.
- **Froglet VM**: 9 051 148 bytecode instructions per pass, 13.02 ns each.
- **Between the tiers**: the VM takes 20.0x the IL tier's time; the IL tier 51.5x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### record-list

A fresh list of 256 three-field records per pass, then scanned for a weighted total and a maximum.

[Froglet source](../Suite/Kernels/record-list.flet) · 150 000 iterations · checksum `14980227`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.28 (1.22–1.29) | 1.00x (1.00x–1.00x) | 2.24x (2.12x–2.36x) | 8 484 840 B | 57 |
| Froglet VM | 106.8 (106.8–107.1) | 83.2x (82.5x–87.5x) | 186x (185x–196x) | 26 479 440 B | 177 |
| Froglet IL | 3.47 (3.38–3.54) | 2.75x (2.61x–2.83x) | 6.01x (5.85x–6.50x) | 13 300 560 B | 89 |
| Froglet native C | 0.518 (0.514–0.536) | 0.41x (0.40x–0.42x) | 0.93x (0.89x–0.95x) | 7 132 320 B | 48 |
| C by hand *(idiomatic)* | 0.577 (0.544–0.577) | 0.45x (0.42x–0.47x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s per pass.
- **C by hand** (idiomatic): A growable array of structs per pass, doubled as `add` fills it.
- **Froglet VM**: 9 319 462 bytecode instructions per pass, 11.46 ns each.
- **Between the tiers**: the VM takes 30.9x the IL tier's time; the IL tier 6.75x native C's.
- **Froglet native C**: 585 cells reused from the pool per pass.

#### sort

A recursive Lomuto quicksort of a `List<Int>` filled by a linear congruential generator, then a position-weighted checksum.

[Froglet source](../Suite/Kernels/sort.flet) · 20 000 iterations · checksum `3990056178`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.07 (1.05–1.15) | 1.00x (1.00x–1.00x) | 1.19x (1.03x–1.30x) | 524 624 B | 26 |
| Froglet VM | 120.1 (119.6–121.7) | 114x (105x–114x) | 135x (117x–136x) | 27 090 848 B | 1355 |
| Froglet IL | 5.05 (4.97–5.12) | 4.64x (4.40x–4.87x) | 5.71x (4.77x–5.79x) | 524 672 B | 26 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Null' (stack slot 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.884 (0.883–1.04) | 0.84x (0.77x–0.97x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same quicksort on a `List<long>` — not `List.Sort`, which would be another algorithm.
- **C by hand** (idiomatic): The same quicksort on a growable `int64_t` array.
- **Froglet VM**: 10 816 431 bytecode instructions per pass, 11.10 ns each.
- **Between the tiers**: the VM takes 23.8x the IL tier's time.

#### slices

A 32-element slice `values[start:start + 32]` taken from a 64-element list on every pass, read at `[0]` and `[-1]`.

[Froglet source](../Suite/Kernels/slices.flet) · 70 000 iterations · checksum `3346875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.25 (2.05–2.26) | 1.00x (1.00x–1.00x) | 24.5x (23.5x–25.9x) | 21 841 144 B | 312 |
| Froglet VM | 75.98 (75.74–77.71) | 34.4x (33.7x–37.0x) | 871x (845x–873x) | 174 721 192 B | 2496 |
| Froglet IL | 51.99 (51.97–52.00) | 23.1x (23.0x–25.4x) | 597x (565x–598x) | 174 721 192 B | 2496 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Null' (stack slot 3); scalars only for now. | | | | |
| C by hand, copying slice *(runtime-shaped)* | 1.91 (1.87–1.92) | 0.85x (0.85x–0.91x) | 21.4x (20.8x–22.0x) | unmeasured | — |
| C by hand, optimised | 0.087 (0.087–0.092) | 0.041x (0.039x–0.043x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `List<long>` range slicing (`values[a..b]`), which copies into a new list as Froglet's does.
- **C by hand, copying slice** (runtime-shaped): Each slice copied into a fresh heap array.
- **C by hand, optimised**: A pointer and a length into the list: no copy.
- **Froglet VM**: 2 591 118 bytecode instructions per pass, 29.33 ns each.
- **Between the tiers**: the VM takes 1.46x the IL tier's time.

#### map-int

A `Map<Int, Int>` of 1 024 keys counted with `containsKey`, indexed reads and writes, then iterated.

[Froglet source](../Suite/Kernels/map-int.flet) · 200 000 iterations · checksum `102289824`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.20 (1.19–1.35) | 1.00x (1.00x–1.00x) | 5.00x (4.96x–5.83x) | 102 216 B | 0.51 |
| Froglet VM | 73.91 (73.47–76.48) | 61.4x (54.9x–64.0x) | 320x (305x–320x) | 13 075 336 B | 65 |
| Froglet IL | 16.87 (16.42–17.67) | 14.1x (12.2x–14.8x) | 71.1x (70.0x–73.9x) | 275 360 B | 1.38 |
| Froglet native C | absent — refused `FLETC1502`: The C backend does not emit 'CreateMap' yet. | | | | |
| C by hand, hash table *(idiomatic)* | 0.318 (0.306–0.325) | 0.27x (0.23x–0.27x) | 1.32x (1.32x–1.36x) | unmeasured | — |
| C by hand, optimised | 0.239 (0.231–0.241) | 0.20x (0.17x–0.20x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<long, long>` with `ContainsKey` and the indexer.
- **C by hand, hash table** (idiomatic): Open addressing with linear probing; one probe per update.
- **C by hand, optimised**: Every key is below 1 024, so the map becomes an array.
- **Froglet VM**: 6 019 495 bytecode instructions per pass, 12.28 ns each.
- **Between the tiers**: the VM takes 4.35x the IL tier's time.

#### map-string

A `Map<String, Int>` keyed by `"k" + str(i % 256)`: a string built, hashed and compared per update.

[Froglet source](../Suite/Kernels/map-string.flet) · 150 000 iterations · checksum `1606854`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.85 (4.74–4.93) | 1.00x (1.00x–1.00x) | 0.53x (0.50x–0.53x) | 4 822 312 B | 32 |
| Froglet VM | 71.22 (70.37–71.54) | 14.5x (14.4x–15.1x) | 7.65x (7.47x–7.66x) | 30 063 784 B | 200 |
| Froglet IL | 27.60 (27.46–27.90) | 5.67x (5.59x–5.88x) | 2.97x (2.91x–2.99x) | 45 663 808 B | 304 |
| Froglet native C | absent — refused `FLETC1502`: The C backend does not emit 'CreateMap' yet. | | | | |
| C by hand, hash table *(idiomatic)* | 9.30 (9.19–9.58) | 1.90x (1.89x–2.02x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<string, long>` keyed by concatenated strings.
- **C by hand, hash table** (idiomatic): FNV-1a open addressing; the key formatted on the stack, copied only when inserted.
- **Froglet VM**: 4 955 159 bytecode instructions per pass, 14.37 ns each.
- **Between the tiers**: the VM takes 2.56x the IL tier's time.

### Classes, interfaces and structs

#### methods

One long-lived class instance whose methods read and write its fields every iteration.

[Froglet source](../Suite/Kernels/methods.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.197 (0.190–0.209) | 1.00x (1.00x–1.00x) | 1.05x (1.02x–1.08x) | 0 B | 0 |
| Froglet VM | 101.6 (101.4–138.3) | 533x (517x–661x) | 543x (542x–717x) | 9 604 704 B | 48 |
| Froglet IL | 0.194 (0.194–0.200) | 0.99x (0.95x–1.02x) | 1.04x (1.03x–1.04x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Counter' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.187 (0.187–0.193) | 0.95x (0.92x–0.98x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed class` with auto-properties and instance methods.
- **C by hand** (idiomatic): A struct and functions taking a pointer to it.
- **Froglet VM**: 7 401 359 bytecode instructions per pass, 13.73 ns each.
- **Between the tiers**: the VM takes 525x the IL tier's time.

#### objects

Two class instances constructed with `init` per iteration and combined by a method.

[Froglet source](../Suite/Kernels/objects.flet) · 70 000 iterations · checksum `11336979`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.605 (0.567–0.687) | 1.00x (1.00x–1.00x) | 5.40x (5.09x–6.94x) | 4 480 000 B | 64 |
| Froglet VM | 92.97 (92.93–93.45) | 154x (135x–165x) | 890x (781x–939x) | 31 920 000 B | 456 |
| Froglet IL | 0.758 (0.753–0.828) | 1.25x (1.10x–1.46x) | 7.61x (6.37x–7.88x) | 5 600 000 B | 80 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Vector' (return type); scalars only for now. | | | | |
| C by hand, heap objects *(runtime-shaped)* | 3.02 (2.87–3.06) | 5.06x (4.18x–5.33x) | 28.8x (25.7x–29.0x) | unmeasured | — |
| C by hand *(idiomatic)* | 0.105 (0.099–0.119) | 0.19x (0.14x–0.20x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `sealed class` instances per iteration.
- **C by hand, heap objects** (runtime-shaped): Each object allocated by its constructor and freed.
- **C by hand** (idiomatic): The same objects as structs on the stack.
- **Froglet VM**: 4 550 020 bytecode instructions per pass, 20.43 ns each.
- **Between the tiers**: the VM takes 123x the IL tier's time.

#### dispatch

64 objects of two classes behind an `interface`, called through it on every pass: interface dispatch.

[Froglet source](../Suite/Kernels/dispatch.flet) · 200 000 iterations · checksum `6021875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.346 (0.326–0.349) | 1.00x (1.00x–1.00x) | 0.92x (0.89x–0.92x) | 2 936 B | 0.01 |
| Froglet VM | 73.12 (69.40–73.46) | 212x (209x–213x) | 193x (190x–195x) | 9 613 160 B | 48 |
| Froglet IL | 1.37 (1.32–1.37) | 3.95x (3.91x–4.06x) | 3.61x (3.60x–3.62x) | 5 480 B | 0.03 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Square' (return type); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.377 (0.366–0.379) | 1.09x (1.09x–1.12x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An interface and two `sealed class`es in a `List<IShape>`.
- **C by hand** (idiomatic): A table of function pointers per class, every call through it.
- **Froglet VM**: 5 470 897 bytecode instructions per pass, 13.36 ns each.
- **Between the tiers**: the VM takes 53.5x the IL tier's time.

#### structs

A `struct` with a mutating method, copied on assignment and on a by-value call and returned.

[Froglet source](../Suite/Kernels/structs.flet) · 70 000 iterations · checksum `699798729`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.086 (0.085–0.088) | 1.00x (1.00x–1.00x) | 0.95x (0.93x–0.98x) | 0 B | 0 |
| Froglet VM | 129.2 (129.0–131.6) | 1511x (1498x–1515x) | 1430x (1404x–1483x) | 45 360 264 B | 648 |
| Froglet IL | 0.715 (0.651–0.773) | 8.36x (7.64x–8.81x) | 7.77x (7.49x–8.41x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Vec2' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.092 (0.087–0.092) | 1.05x (1.02x–1.08x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A mutable C# `struct`, the same copies.
- **C by hand** (idiomatic): A C struct: C's own value semantics.
- **Froglet VM**: 5 810 156 bytecode instructions per pass, 22.24 ns each.
- **Between the tiers**: the VM takes 181x the IL tier's time.

### Sum types and errors

#### enums

A payload enum built from a literal `match` and destructured by another, plus a plain enum turned by an exhaustive `match`.

[Froglet source](../Suite/Kernels/enums.flet) · 80 000 iterations · checksum `4519767`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.883 (0.875–0.896) | 1.00x (1.00x–1.00x) | 5.77x (5.72x–5.86x) | 2 133 336 B | 27 |
| Froglet VM | 104.6 (103.8–104.7) | 117x (117x–120x) | 684x (678x–684x) | 12 160 088 B | 152 |
| Froglet IL | 2.15 (2.10–2.16) | 2.42x (2.38x–2.46x) | 14.1x (13.8x–14.1x) | 1 493 352 B | 19 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Shape' (parameter 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.153 (0.153–0.153) | 0.17x (0.17x–0.17x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract record with three sealed cases and switch expressions; a C# `enum` for the plain one.
- **C by hand** (idiomatic): A tagged union by value and `switch`.
- **Froglet VM**: 6 413 363 bytecode instructions per pass, 16.31 ns each.
- **Between the tiers**: the VM takes 48.6x the IL tier's time.

#### optional

A function returning `Int?`, consumed with `??` and a `!= null` test.

[Froglet source](../Suite/Kernels/optional.flet) · 300 000 iterations · checksum `10299461`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.419 (0.411–0.419) | 1.00x (1.00x–1.00x) | 1.05x (1.04x–1.09x) | 0 B | 0 |
| Froglet VM | 117.7 (117.5–118.3) | 283x (281x–287x) | 298x (297x–305x) | 0 B | 0 |
| Froglet IL | 1.76 (1.69–1.76) | 4.20x (4.03x–4.29x) | 4.43x (4.39x–4.44x) | 0 B | 0 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Null' (stack slot 0); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.397 (0.385–0.397) | 0.95x (0.92x–0.97x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `long?` (`Nullable<long>`).
- **C by hand** (idiomatic): A flag and a value returned together.
- **Froglet VM**: 11 500 020 bytecode instructions per pass, 10.24 ns each.
- **Between the tiers**: the VM takes 67.4x the IL tier's time.

#### result

`Result<Int, String>` built with `Ok`/`Err`, propagated by two `?`, and matched; one call in ten takes the error path.

[Froglet source](../Suite/Kernels/result.flet) · 60 000 iterations · checksum `9149048`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.828 (0.781–0.872) | 1.00x (1.00x–1.00x) | 6.96x (6.35x–7.03x) | 3 892 464 B | 65 |
| Froglet VM | 115.4 (114.7–119.9) | 139x (137x–147x) | 967x (932x–969x) | 115 412 496 B | 1924 |
| Froglet IL | 2.53 (2.44–2.61) | 3.00x (2.95x–3.25x) | 20.6x (20.5x–21.1x) | 6 952 560 B | 116 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'Result<Int, String>' (return type); scalars only for now. | | | | |
| C by hand *(idiomatic)* | 0.123 (0.119–0.124) | 0.14x (0.14x–0.16x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract `Result` record with `Ok` and `Err` cases and an early return for each `?`.
- **C by hand** (idiomatic): A struct with an ok flag returned by value.
- **Froglet VM**: 4 318 160 bytecode instructions per pass, 26.72 ns each.
- **Between the tiers**: the VM takes 45.9x the IL tier's time.

#### exceptions

`try`/`catch` around a call that throws an `Error` one time in fifty.

[Froglet source](../Suite/Kernels/exceptions.flet) · 400 000 iterations · checksum `392072000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 25.34 (25.34–25.36) | 1.00x (1.00x–1.00x) | 53.5x (49.5x–53.6x) | 1 602 080 B | 4.01 |
| Froglet VM | 117.7 (117.7–118.1) | 4.64x (4.64x–4.66x) | 248x (231x–249x) | 448 000 B | 1.12 |
| Froglet IL | 32.68 (32.66–33.28) | 1.29x (1.29x–1.31x) | 68.9x (65.0x–69.1x) | 4 736 000 B | 12 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (constant of kind String); scalars only for now. | | | | |
| C by hand, setjmp/longjmp *(runtime-shaped)* | 115.9 (114.6–115.9) | 4.57x (4.52x–4.57x) | 242x (226x–244x) | unmeasured | — |
| C by hand, error codes *(idiomatic)* | 0.474 (0.473–0.512) | 0.019x (0.019x–0.020x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A custom `Exception` thrown and caught.
- **C by hand, setjmp/longjmp** (runtime-shaped): The nearest C has to throwing: a jump buffer per `try`.
- **C by hand, error codes** (idiomatic): An error code the caller tests, which is how C writes this.
- **Froglet VM**: 11 704 020 bytecode instructions per pass, 10.05 ns each.
- **Between the tiers**: the VM takes 3.60x the IL tier's time.

### Strings and text

#### strings

`"frog" + str(i % 1000)`, then an interpolation `"${name}:${i % 7}"`, its `length` and a `contains`.

[Froglet source](../Suite/Kernels/strings.flet) · 200 000 iterations · checksum `1832200`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.36 (6.31–6.37) | 1.00x (1.00x–1.00x) | 0.38x (0.38x–0.39x) | 20 464 000 B | 102 |
| Froglet VM | 102.4 (102.0–103.0) | 16.1x (16.0x–16.3x) | 6.15x (6.07x–6.27x) | 90 864 000 B | 454 |
| Froglet IL | 58.64 (58.43–59.19) | 9.29x (9.18x–9.29x) | 3.50x (3.48x–3.62x) | 210 864 000 B | 1054 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (constant of kind String); scalars only for now. | | | | |
| C by hand, heap strings *(runtime-shaped)* | 38.74 (38.39–38.78) | 6.09x (6.03x–6.14x) | 2.31x (2.29x–2.37x) | unmeasured | — |
| C by hand *(idiomatic)* | 16.75 (16.33–16.79) | 2.64x (2.56x–2.65x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Concatenation, `ToString`, an interpolated string, `Length` and `Contains`.
- **C by hand, heap strings** (runtime-shaped): Every string an immutable heap copy, as in Froglet and C#.
- **C by hand** (idiomatic): `snprintf` into a stack buffer.
- **Froglet VM**: 7 616 820 bytecode instructions per pass, 13.44 ns each.
- **Between the tiers**: the VM takes 1.75x the IL tier's time.

#### string-build

`line = line + str(i % 10)` until the line reaches 64 characters, then `indexOf` and a reset: a string grown one character at a time.

[Froglet source](../Suite/Kernels/string-build.flet) · 500 000 iterations · checksum `539064`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.25 (6.21–6.36) | 1.00x (1.00x–1.00x) | 0.30x (0.30x–0.31x) | 44 811 464 B | 90 |
| Froglet VM | 120.1 (120.1–120.4) | 19.2x (18.9x–19.4x) | 5.77x (5.77x–5.78x) | 96 811 464 B | 194 |
| Froglet IL | 38.59 (38.48–38.61) | 6.17x (6.07x–6.20x) | 1.85x (1.85x–1.85x) | 181 748 904 B | 363 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (constant of kind String); scalars only for now. | | | | |
| C by hand, heap strings *(runtime-shaped)* | 49.25 (49.12–49.26) | 7.88x (7.75x–7.92x) | 2.36x (2.36x–2.36x) | unmeasured | — |
| C by hand *(idiomatic)* | 20.84 (20.82–20.84) | 3.33x (3.28x–3.35x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same concatenation — not a `StringBuilder`, which Froglet does not have.
- **C by hand, heap strings** (runtime-shaped): A new heap string per step, the old one copied and freed.
- **C by hand** (idiomatic): One buffer appended in place with `snprintf`.
- **Froglet VM**: 10 585 958 bytecode instructions per pass, 11.35 ns each.
- **Between the tiers**: the VM takes 3.12x the IL tier's time.

#### text

The String library on one sentence: `trim`, `substring`, `toUpper`, `replace`, `indexOf`, `startsWith`, `endsWith`.

[Froglet source](../Suite/Kernels/text.flet) · 200 000 iterations · checksum `3240000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 13.77 (13.25–13.99) | 1.00x (1.00x–1.00x) | 2.06x (1.95x–2.10x) | 54 400 000 B | 272 |
| Froglet VM | 158.2 (157.1–159.5) | 11.4x (11.3x–12.0x) | 23.5x (23.5x–23.7x) | 54 400 000 B | 272 |
| Froglet IL | 122.5 (121.9–123.7) | 8.90x (8.71x–9.34x) | 18.3x (18.2x–18.3x) | 222 400 000 B | 1112 |
| Froglet native C | absent — refused `FLETC1501`: The C backend has no representation for 'String' (constant of kind String); scalars only for now. | | | | |
| C by hand, heap strings *(runtime-shaped)* | 25.15 (24.54–25.33) | 1.84x (1.75x–1.90x) | 3.70x (3.68x–3.79x) | unmeasured | — |
| C by hand, optimised | 6.68 (6.67–6.79) | 0.49x (0.48x–0.51x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `string` methods, ordinal and invariant as Froglet's.
- **C by hand, heap strings** (runtime-shaped): Each method returns a fresh heap copy.
- **C by hand, optimised**: Views instead of copies; only the two rewritten strings are written, on the stack.
- **Froglet VM**: 10 480 023 bytecode instructions per pass, 15.10 ns each.
- **Between the tiers**: the VM takes 1.29x the IL tier's time.

