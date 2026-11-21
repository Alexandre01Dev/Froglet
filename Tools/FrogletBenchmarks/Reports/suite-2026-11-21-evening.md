# Froglet benchmark suite, 2026-11-21

Every kernel below is one Froglet program run on the three Froglet tiers — the bytecode VM, the typed IL tier and the native C backend — against a same-program C# counterpart and one or more hand-written C counterparts. Every column that has a figure returned the same checksum as C# on every run; a column that did not is shown without a figure, with the reason.

| | |
|---|---|
| Date | 2026-11-21 18:16 (UTC+01:00) |
| Machine | Apple M1 Pro, 8 logical cores, 16 GB |
| Operating system | macOS 27.0 (Darwin 27.0.0), arm64 |
| .NET | .NET 10.0.3, Release build, workstation GC (interactive latency mode) |
| C compiler | Apple clang version 21.0.0 (clang-2100.4.1.1), `-std=c11 -O2` |
| Commit | 48b6db1e, with uncommitted changes |
| Settings | 3 runs × (3 warm-ups + 7 samples), iteration scale 1 |
| Duration | 2.6 min |

Reproduce with:

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel all --report Tools/FrogletBenchmarks/Reports/suite-2026-11-21.md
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
| Froglet VM | 31 of 31 | **36.3x** | **95.2x** |
| Froglet IL | 31 of 31 | **1.93x** | **5.04x** |
| Froglet native C | 31 of 31 | **0.33x** | **0.85x** |
| C by hand, reference (optimised, else idiomatic) | 31 of 31 | **0.39x** | **1.00x** |
| C by hand, idiomatic | 24 of 31 | **0.51x** | **1.01x** |
| C by hand, runtime-shaped | 8 of 31 | **1.73x** | **7.99x** |

### The three tiers on the kernels all of them ran (31)

`integer`, `control`, `calls`, `widths`, `float`, `units`, `closures`, `refs`, `record`, `state`, `step`, `nested`, `allocation`, `list`, `particles`, `record-list`, `sort`, `slices`, `map-int`, `map-string`, `methods`, `objects`, `dispatch`, `structs`, `enums`, `optional`, `result`, `exceptions`, `strings`, `string-build`, `text`.

| Column | vs C# | vs C |
|---|---|---|
| C# | **1.00x** | **2.59x** |
| Froglet VM | **36.3x** | **95.2x** |
| Froglet IL | **1.93x** | **5.04x** |
| Froglet native C | **0.33x** | **0.85x** |
| C by hand, reference (optimised, else idiomatic) | **0.39x** | **1.00x** |
| C by hand, idiomatic | **0.51x** | **1.01x** |
| C by hand, runtime-shaped | **1.73x** | **7.99x** |

### Between the tiers

| Ratio | Kernels | Geometric mean | Range of kernels |
|---|---|---|---|
| VM ÷ IL | 31 | **18.7x** | 0.60x (`slices`) to 355x (`nested`) |
| IL ÷ native C | 31 | **5.96x** | 0.73x (`state`) to 605x (`closures`) |
| VM ÷ native C | 31 | **111x** | 12.1x (`text`) to 664x (`particles`) |

### By aspect, against C#

| Aspect | Kernels | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|
| Scalars and control flow | 5 | 32.1x | 2.00x | 0.71x | 0.66x |
| Functions | 3 | 57.2x | 3.60x | 0.41x | 0.44x |
| Records | 5 | 44.3x | 0.32x | 0.15x | 0.18x |
| Collections | 7 | 29.5x | 3.99x | 0.28x | 0.29x |
| Classes, interfaces and structs | 4 | 152x | 2.04x | 0.72x | 0.68x |
| Sum types and errors | 4 | 23.8x | 2.42x | 0.14x | 0.15x |
| Strings and text | 3 | 8.50x | 2.44x | 0.43x | 1.57x |

A cell is the geometric mean over the kernels that column ran, with their count when it is not all of them.

## Every kernel at a glance

Ratios against C#; C# itself in milliseconds. A code is a refusal, with its message under [Refusals](#refusals).

| Kernel | Aspect | C# | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |
|---|---|---|---|---|---|---|
| [`integer`](#integer) | Scalars and control flow | 0.843 ms | 36.4x | 1.41x | 0.85x | 0.91x |
| [`control`](#control) | Scalars and control flow | 0.129 ms | 82.6x | 0.92x | 0.30x | 0.30x |
| [`widths`](#widths) | Scalars and control flow | 1.96 ms | 22.2x | 1.16x | 0.66x | 0.41x |
| [`float`](#float) | Scalars and control flow | 3.30 ms | 14.8x | 1.01x | 1.00x | 1.00x |
| [`units`](#units) | Scalars and control flow | 0.846 ms | 34.5x | 21.1x | 1.05x | 1.10x |
| [`calls`](#calls) | Functions | 0.425 ms | 40.3x | 1.56x | 1.71x | 1.53x |
| [`closures`](#closures) | Functions | 0.788 ms | 24.0x | 30.6x | 0.050x | 0.052x |
| [`refs`](#refs) | Functions | 0.177 ms | 193x | 0.98x | 0.80x | 1.05x |
| [`record`](#record) | Records | 2.23 ms | 37.5x | 0.21x | 0.16x | 0.21x |
| [`state`](#state) | Records | 1.65 ms | 58.6x | 0.18x | 0.24x | 0.26x |
| [`step`](#step) | Records | 1.64 ms | 70.4x | 0.73x | 0.25x | 0.30x |
| [`nested`](#nested) | Records | 1.62 ms | 39.2x | 0.10x | 0.10x | 0.13x |
| [`allocation`](#allocation) | Records | 4.08 ms | 28.2x | 1.21x | 0.090x | 0.096x |
| [`list`](#list) | Collections | 1.71 ms | 48.6x | 1.49x | 0.56x | 0.52x |
| [`particles`](#particles) | Collections | 1.66 ms | 47.5x | 1.78x | 0.073x | 0.064x |
| [`record-list`](#record-list) | Collections | 1.28 ms | 35.0x | 1.94x | 0.45x | 0.45x |
| [`sort`](#sort) | Collections | 1.13 ms | 41.8x | 1.62x | 0.94x | 0.80x |
| [`slices`](#slices) | Collections | 2.35 ms | 13.6x | 22.4x | 0.042x | 0.040x |
| [`map-int`](#map-int) | Collections | 1.25 ms | 38.7x | 16.9x | 0.22x | 0.19x |
| [`map-string`](#map-string) | Collections | 4.85 ms | 10.9x | 5.14x | 0.78x | 1.89x |
| [`methods`](#methods) | Classes, interfaces and structs | 0.202 ms | 175x | 1.01x | 0.80x | 0.99x |
| [`objects`](#objects) | Classes, interfaces and structs | 0.597 ms | 55.6x | 1.28x | 0.18x | 0.18x |
| [`dispatch`](#dispatch) | Classes, interfaces and structs | 0.311 ms | 92.6x | 1.71x | 1.40x | 1.18x |
| [`structs`](#structs) | Classes, interfaces and structs | 0.085 ms | 594x | 7.83x | 1.40x | 1.02x |
| [`enums`](#enums) | Sum types and errors | 0.774 ms | 47.7x | 2.62x | 0.15x | 0.21x |
| [`optional`](#optional) | Sum types and errors | 0.406 ms | 82.8x | 3.46x | 0.99x | 0.98x |
| [`result`](#result) | Sum types and errors | 0.789 ms | 51.5x | 2.84x | 0.21x | 0.16x |
| [`exceptions`](#exceptions) | Sum types and errors | 28.98 ms | 1.58x | 1.33x | 0.011x | 0.016x |
| [`strings`](#strings) | Strings and text | 6.79 ms | 9.08x | 2.63x | 0.65x | 2.49x |
| [`string-build`](#string-build) | Strings and text | 6.79 ms | 9.20x | 2.00x | 0.21x | 3.15x |
| [`text`](#text) | Strings and text | 13.77 ms | 7.35x | 2.76x | 0.61x | 0.49x |

## Refusals

What each backend declined, in its own words. This list is the coverage gap of each tier, kernel by kernel; the VM and C# run everything.

Nothing was refused.

### Failures

None: every column that compiled ran, agreed with C# on every run, and the emitted C left no live cell.

## Kernels

### Scalars and control flow

#### integer

Checked integer arithmetic in a `while` loop. Allocates nothing; the control every other row is read against.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 1 000 000 iterations · checksum `143997165`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.843 (0.823–0.907) | 1.00x (1.00x–1.00x) | 1.09x (0.91x–1.21x) | 0 B | 0 |
| Froglet VM | 30.72 (30.65–30.74) | 36.4x (33.9x–37.4x) | 39.8x (34.0x–41.0x) | 0 B | 0 |
| Froglet IL | 1.19 (1.16–1.19) | 1.41x (1.31x–1.41x) | 1.54x (1.29x–1.59x) | 0 B | 0 |
| Froglet native C | 0.724 (0.715–0.863) | 0.85x (0.80x–1.05x) | 0.95x (0.93x–0.97x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.770 (0.750–0.904) | 0.91x (0.83x–1.10x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `for` loop over `long`.
- **C by hand** (idiomatic): The same loop with the runtime's checked helpers.
- **Froglet VM**: 17 000 020 bytecode instructions per pass, 1.81 ns each.
- **Between the tiers**: the VM takes 25.8x the IL tier's time; the IL tier 1.64x native C's.

#### control

`for` over an integer range with `continue`, an inner `for … step 3` with `break`, a literal `match` and an `if` expression.

[Froglet source](../Suite/Kernels/control.flet) · 32 000 iterations · checksum `218180`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.129 (0.126–0.166) | 1.00x (1.00x–1.00x) | 3.32x (2.46x–4.24x) | 0 B | 0 |
| Froglet VM | 10.69 (10.63–11.35) | 82.6x (64.2x–90.4x) | 272x (223x–274x) | 0 B | 0 |
| Froglet IL | 0.118 (0.116–0.119) | 0.92x (0.72x–0.93x) | 3.04x (2.28x–3.04x) | 0 B | 0 |
| Froglet native C | 0.039 (0.039–0.046) | 0.30x (0.24x–0.37x) | 1.00x (0.90x–1.00x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.039 (0.039–0.051) | 0.30x (0.24x–0.41x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `for` loops, `continue`/`break`, a switch expression and the conditional operator.
- **C by hand** (idiomatic): `for` loops, a `switch` and the ternary operator.
- **Froglet VM**: 4 386 828 bytecode instructions per pass, 2.44 ns each.
- **Between the tiers**: the VM takes 90.2x the IL tier's time; the IL tier 3.04x native C's.

#### widths

`UInt8`, `UInt16`, `UInt32` and `Int32` locals updated with mixed-width arithmetic; every assignment back to a narrow type is range-checked.

[Froglet source](../Suite/Kernels/widths.flet) · 400 000 iterations · checksum `1193690481`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.96 (1.94–1.96) | 1.00x (1.00x–1.00x) | 2.45x (2.19x–2.46x) | 0 B | 0 |
| Froglet VM | 43.29 (42.95–44.89) | 22.2x (22.0x–23.0x) | 54.3x (48.5x–56.2x) | 0 B | 0 |
| Froglet IL | 2.28 (2.27–2.28) | 1.16x (1.16x–1.18x) | 2.84x (2.58x–2.87x) | 0 B | 0 |
| Froglet native C | 1.29 (1.27–1.43) | 0.66x (0.65x–0.74x) | 1.61x (1.60x–1.62x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.798 (0.797–0.885) | 0.41x (0.41x–0.46x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `byte`, `ushort`, `uint` and `int` with the explicit narrowing casts C# requires.
- **C by hand** (idiomatic): `uint8_t` … `int32_t`, with Froglet's narrowing range checks written out.
- **Froglet VM**: 19 610 596 bytecode instructions per pass, 2.21 ns each.
- **Between the tiers**: the VM takes 19.0x the IL tier's time; the IL tier 1.75x native C's.

#### float

A non-linear spring integrated with `Float`s: a division, multiplications and additions per step. Returns the `Float`, compared by bit pattern.

[Froglet source](../Suite/Kernels/float.flet) · 300 000 iterations · checksum `123453.0984183558 (bits 0x40FE23D1931F2038)`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 3.30 (3.20–3.30) | 1.00x (1.00x–1.00x) | 1.00x (0.97x–1.01x) | 0 B | 0 |
| Froglet VM | 48.70 (48.39–48.74) | 14.8x (14.7x–15.2x) | 14.8x (14.7x–14.9x) | 0 B | 0 |
| Froglet IL | 3.32 (3.28–3.34) | 1.01x (0.99x–1.04x) | 1.01x (1.00x–1.01x) | 0 B | 0 |
| Froglet native C | 3.30 (3.29–3.30) | 1.00x (1.00x–1.03x) | 1.00x (1.00x–1.01x) | 0 B | 0 |
| C by hand *(idiomatic)* | 3.29 (3.26–3.30) | 1.00x (0.99x–1.03x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `double` arithmetic in the same order (RyuJIT does not fuse multiply-adds).
- **C by hand** (idiomatic): The same `double`s with the division checked and `FP_CONTRACT OFF`, so no multiply-add is fused.
- **Froglet VM**: 13 200 031 bytecode instructions per pass, 3.69 ns each.
- **Between the tiers**: the VM takes 14.7x the IL tier's time; the IL tier 1.01x native C's.

#### units

`Duration` and `Angle` accumulators (`16ms`, `3deg`) compared against `1s` and `360deg`. Both are erased to `Float` at runtime.

[Froglet source](../Suite/Kernels/units.flet) · 800 000 iterations · checksum `12806666`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.846 (0.845–0.847) | 1.00x (1.00x–1.00x) | 0.91x (0.82x–0.91x) | 0 B | 0 |
| Froglet VM | 29.14 (29.14–29.21) | 34.5x (34.4x–34.5x) | 31.4x (28.3x–31.5x) | 0 B | 0 |
| Froglet IL | 17.83 (17.79–17.86) | 21.1x (21.0x–21.1x) | 19.2x (17.3x–19.2x) | 0 B | 0 |
| Froglet native C | 0.885 (0.882–0.920) | 1.05x (1.04x–1.09x) | 0.95x (0.89x–0.95x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.929 (0.928–1.03) | 1.10x (1.10x–1.22x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `double` seconds and radians, the literals normalised exactly as the lexer does.
- **C by hand** (idiomatic): `double` seconds and radians with the lexer's normalisation.
- **Froglet VM**: 20 155 764 bytecode instructions per pass, 1.45 ns each.
- **Between the tiers**: the VM takes 1.64x the IL tier's time; the IL tier 20.1x native C's.

### Functions

#### calls

Doubly recursive `fib(10 + i % 8)`: about 1 650 calls per iteration, nothing allocated. Function-call cost alone.

[Froglet source](../Suite/Kernels/calls.flet) · 300 iterations · checksum `151925`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.425 (0.420–0.459) | 1.00x (1.00x–1.00x) | 0.65x (0.63x–0.71x) | 0 B | 0 |
| Froglet VM | 17.07 (17.07–17.13) | 40.3x (37.2x–40.6x) | 26.3x (25.5x–26.4x) | 0 B | 0 |
| Froglet IL | 0.655 (0.649–0.662) | 1.56x (1.41x–1.56x) | 1.00x (0.98x–1.02x) | 0 B | 0 |
| Froglet native C | 0.726 (0.725–0.875) | 1.71x (1.58x–2.08x) | 1.12x (1.12x–1.31x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.650 (0.650–0.670) | 1.53x (1.41x–1.59x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same recursive static method.
- **C by hand** (idiomatic): The same recursion, with checked addition.
- **Froglet VM**: 4 917 620 bytecode instructions per pass, 3.47 ns each.
- **Between the tiers**: the VM takes 26.1x the IL tier's time; the IL tier 0.90x native C's.

#### closures

A higher-order `apply(f, x)` called with a non-capturing lambda, a lambda capturing a loop-local (a fresh closure every iteration) and one mutating a captured accumulator.

[Froglet source](../Suite/Kernels/closures.flet) · 40 000 iterations · checksum `5836706`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.788 (0.783–1.66) | 1.00x (1.00x–1.00x) | 19.2x (5.97x–39.5x) | 3 520 024 B | 88 |
| Froglet VM | 18.91 (18.84–19.85) | 24.0x (12.0x–24.1x) | 461x (144x–473x) | 22 080 384 B | 552 |
| Froglet IL | 24.37 (24.09–24.82) | 30.6x (15.0x–31.1x) | 588x (186x–591x) | 59 840 272 B | 1496 |
| Froglet native C | 0.041 (0.039–0.117) | 0.050x (0.025x–0.15x) | 0.95x (0.89x–0.98x) | 0 B | 0 |
| C by hand, heap environments *(runtime-shaped)* | 0.473 (0.456–1.45) | 0.60x (0.27x–1.85x) | 11.1x (10.9x–11.5x) | unmeasured | — |
| C by hand, optimised | 0.042 (0.041–0.131) | 0.052x (0.025x–0.17x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `Func<long, long>` lambdas: the loop-local capture allocates a closure and a delegate per iteration, as Froglet allocates a cell.
- **C by hand, heap environments** (runtime-shaped): Function pointer plus environment; every captured variable in its own heap cell.
- **C by hand, optimised**: The same closures with their environments on the stack, since none escapes.
- **Froglet VM**: 2 000 028 bytecode instructions per pass, 9.45 ns each.
- **Between the tiers**: the VM takes 0.78x the IL tier's time; the IL tier 605x native C's.

#### refs

`bump(ref total, x)`: a function mutating its caller's locals through `ref` parameters.

[Froglet source](../Suite/Kernels/refs.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.177 (0.172–0.562) | 1.00x (1.00x–1.00x) | 0.95x (0.35x–2.93x) | 0 B | 0 |
| Froglet VM | 35.01 (34.25–35.05) | 193x (62.3x–203x) | 183x (71.3x–184x) | 0 B | 0 |
| Froglet IL | 0.174 (0.174–0.174) | 0.98x (0.31x–1.01x) | 0.91x (0.35x–0.93x) | 0 B | 0 |
| Froglet native C | 0.154 (0.142–0.382) | 0.80x (0.27x–2.22x) | 0.78x (0.76x–0.80x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.192 (0.186–0.491) | 1.05x (0.34x–2.85x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `ref long` parameters.
- **C by hand** (idiomatic): Pointer parameters.
- **Froglet VM**: 7 000 025 bytecode instructions per pass, 5.00 ns each.
- **Between the tiers**: the VM takes 201x the IL tier's time; the IL tier 1.13x native C's.

### Records

#### record

A two-field record and a `with` copy built per iteration and dropped.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.23 (2.17–3.01) | 1.00x (1.00x–1.00x) | 4.68x (1.56x–6.48x) | 19 200 000 B | 64 |
| Froglet VM | 82.47 (81.60–85.34) | 37.5x (27.4x–38.3x) | 175x (59.7x–177x) | 62 400 000 B | 208 |
| Froglet IL | 0.461 (0.457–0.464) | 0.21x (0.15x–0.21x) | 0.98x (0.32x–1.00x) | 0 B | 0 |
| Froglet native C | 0.346 (0.345–1.41) | 0.16x (0.11x–0.63x) | 0.74x (0.74x–0.98x) | 0 B | 0 |
| C by hand, heap records *(runtime-shaped)* | 0.886 (0.880–0.990) | 0.41x (0.29x–0.44x) | 1.89x (0.69x–1.91x) | unmeasured | — |
| C by hand, optimised | 0.465 (0.465–1.43) | 0.21x (0.15x–0.64x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` and a `with` expression: two allocations per iteration.
- **C by hand, heap records** (runtime-shaped): Typed fields in reference-counted cells from a pool.
- **C by hand, optimised**: The records replaced by their fields, since they never escape.
- **Froglet VM**: 13 800 020 bytecode instructions per pass, 5.98 ns each.
- **Between the tiers**: the VM takes 180x the IL tier's time; the IL tier 1.32x native C's.

#### state

A record updated with `with` around a loop with branches: alive across the back edge and every join.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.65 (1.55–1.69) | 1.00x (1.00x–1.00x) | 3.79x (2.37x–4.02x) | 12 012 000 B | 40 |
| Froglet VM | 95.35 (90.85–104.3) | 58.6x (56.3x–63.1x) | 226x (139x–239x) | 76 838 400 B | 256 |
| Froglet IL | 0.298 (0.296–0.298) | 0.18x (0.17x–0.19x) | 0.68x (0.46x–0.70x) | 0 B | 0 |
| Froglet native C | 0.403 (0.403–0.811) | 0.24x (0.24x–0.52x) | 0.96x (0.92x–1.24x) | 0 B | 0 |
| C by hand, optimised | 0.436 (0.421–0.654) | 0.26x (0.25x–0.42x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` updated with `with`.
- **C by hand, optimised**: Three locals.
- **Froglet VM**: 12 002 878 bytecode instructions per pass, 7.94 ns each.
- **Between the tiers**: the VM takes 322x the IL tier's time; the IL tier 0.73x native C's.

#### step

`state = step(state)`: the same update done by a function, so the record crosses a call both ways every iteration.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `598300000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.64 (1.56–1.69) | 1.00x (1.00x–1.00x) | 3.28x (1.70x–3.52x) | 12 012 000 B | 40 |
| Froglet VM | 115.0 (109.9–123.0) | 70.4x (70.2x–72.7x) | 231x (120x–256x) | 76 838 400 B | 256 |
| Froglet IL | 1.19 (1.18–1.20) | 0.73x (0.70x–0.76x) | 2.40x (1.29x–2.46x) | 0 B | 0 |
| Froglet native C | 0.404 (0.403–0.628) | 0.25x (0.24x–0.40x) | 0.81x (0.68x–0.84x) | 0 B | 0 |
| C by hand, optimised | 0.499 (0.481–0.918) | 0.30x (0.28x–0.59x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record` passed to and returned from a static method.
- **C by hand, optimised**: A struct passed and returned by value.
- **Froglet VM**: 13 501 530 bytecode instructions per pass, 8.52 ns each.
- **Between the tiers**: the VM takes 96.2x the IL tier's time; the IL tier 2.93x native C's.

#### nested

A record holding two records, advanced by a function and bounced off four walls with `with` updates of the inner records.

[Froglet source](../Suite/Kernels/nested.flet) · 100 000 iterations · checksum `50407894`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.62 (1.51–1.80) | 1.00x (1.00x–1.00x) | 7.91x (5.15x–8.18x) | 7 235 888 B | 72 |
| Froglet VM | 59.84 (58.49–70.46) | 39.2x (36.1x–39.7x) | 295x (204x–310x) | 23 315 640 B | 233 |
| Froglet IL | 0.168 (0.168–0.169) | 0.10x (0.093x–0.11x) | 0.74x (0.58x–0.85x) | 0 B | 0 |
| Froglet native C | 0.171 (0.166–0.276) | 0.10x (0.095x–0.18x) | 0.84x (0.75x–0.94x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.227 (0.198–0.293) | 0.13x (0.12x–0.19x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Nested `sealed record`s with `with`.
- **C by hand** (idiomatic): Nested structs passed and returned by value.
- **Froglet VM**: 7 609 746 bytecode instructions per pass, 7.86 ns each.
- **Between the tiers**: the VM takes 355x the IL tier's time; the IL tier 0.98x native C's.

#### allocation

A record, a `with` copy and a list of three per iteration, then dropped: the shape of a frame that builds data.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `29998401`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.08 (3.98–5.14) | 1.00x (1.00x–1.00x) | 10.5x (4.47x–10.5x) | 33 600 000 B | 112 |
| Froglet VM | 119.0 (115.1–142.6) | 28.2x (27.7x–29.9x) | 295x (124x–312x) | 105 600 000 B | 352 |
| Froglet IL | 5.98 (4.93–6.01) | 1.21x (1.16x–1.51x) | 12.6x (5.20x–15.8x) | 28 800 000 B | 96 |
| Froglet native C | 0.367 (0.367–0.367) | 0.090x (0.071x–0.092x) | 0.94x (0.32x–0.96x) | 0 B | 0 |
| C by hand, optimised | 0.390 (0.381–1.15) | 0.096x (0.096x–0.22x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed record`, its `with` copy and a `long[]` per iteration.
- **C by hand, optimised**: No records, and the list of three on the stack.
- **Froglet VM**: 17 100 020 bytecode instructions per pass, 6.96 ns each.
- **Between the tiers**: the VM takes 23.3x the IL tier's time; the IL tier 16.3x native C's.

### Collections

#### list

A `List<Int>` built with `add`, rewritten through its indices, then iterated.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `43197606`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.71 (1.23–2.08) | 1.00x (1.00x–1.00x) | 1.94x (0.99x–3.16x) | 8 389 040 B | 28 |
| Froglet VM | 81.46 (78.92–83.26) | 48.6x (39.2x–64.0x) | 124x (48.3x–124x) | 8 389 056 B | 28 |
| Froglet IL | 2.61 (2.55–2.86) | 1.49x (1.38x–2.12x) | 4.10x (1.48x–4.36x) | 8 389 088 B | 28 |
| Froglet native C | 0.695 (0.690–1.48) | 0.56x (0.33x–0.86x) | 1.05x (0.86x–1.09x) | 8 388 576 B | 28 |
| C by hand *(idiomatic)* | 0.657 (0.636–1.72) | 0.52x (0.32x–1.01x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List<long>`.
- **C by hand** (idiomatic): A growable `int64_t` array, doubled as it fills.
- **Froglet VM**: 16 200 044 bytecode instructions per pass, 5.03 ns each.
- **Between the tiers**: the VM takes 30.2x the IL tier's time; the IL tier 3.75x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### particles

1 000 records in a list, each replaced through its index by a `with` copy on every pass.

[Froglet source](../RuntimeComparisonBenchmark.cs) · 300 000 iterations · checksum `498600`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.66 (1.62–1.74) | 1.00x (1.00x–1.00x) | 15.7x (5.60x–17.1x) | 9 648 600 B | 32 |
| Froglet VM | 78.97 (78.93–79.05) | 47.5x (45.4x–48.8x) | 766x (266x–775x) | 31 353 320 B | 105 |
| Froglet IL | 3.00 (2.96–3.19) | 1.78x (1.72x–1.97x) | 29.4x (9.98x–31.0x) | 9 681 416 B | 32 |
| Froglet native C | 0.119 (0.118–0.341) | 0.073x (0.068x–0.21x) | 1.15x (1.15x–1.17x) | 32 704 B | 0.11 |
| C by hand, struct array *(idiomatic)* | 0.103 (0.102–0.297) | 0.064x (0.059x–0.18x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s, so every update allocates.
- **C by hand, struct array** (idiomatic): An array of structs updated in place.
- **Froglet VM**: 9 051 148 bytecode instructions per pass, 8.73 ns each.
- **Between the tiers**: the VM takes 26.4x the IL tier's time; the IL tier 25.2x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### record-list

A fresh list of 256 three-field records per pass, then scanned for a weighted total and a maximum.

[Froglet source](../Suite/Kernels/record-list.flet) · 150 000 iterations · checksum `14980227`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.28 (1.28–1.34) | 1.00x (1.00x–1.00x) | 2.23x (0.81x–2.30x) | 8 484 840 B | 57 |
| Froglet VM | 45.41 (44.84–45.50) | 35.0x (34.0x–35.4x) | 79.1x (27.5x–80.4x) | 26 427 960 B | 176 |
| Froglet IL | 2.51 (2.48–2.56) | 1.94x (1.88x–2.00x) | 4.32x (1.52x–4.59x) | 13 300 560 B | 89 |
| Froglet native C | 0.574 (0.557–1.73) | 0.45x (0.43x–1.29x) | 1.00x (1.00x–1.04x) | 7 132 320 B | 48 |
| C by hand *(idiomatic)* | 0.574 (0.558–1.65) | 0.45x (0.44x–1.24x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `List` of `sealed record`s per pass.
- **C by hand** (idiomatic): A growable array of structs per pass, doubled as `add` fills it.
- **Froglet VM**: 9 319 462 bytecode instructions per pass, 4.87 ns each.
- **Between the tiers**: the VM takes 18.1x the IL tier's time; the IL tier 4.32x native C's.
- **Froglet native C**: 585 cells reused from the pool per pass.

#### sort

A recursive Lomuto quicksort of a `List<Int>` filled by a linear congruential generator, then a position-weighted checksum.

[Froglet source](../Suite/Kernels/sort.flet) · 20 000 iterations · checksum `3990056178`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.13 (1.10–1.21) | 1.00x (1.00x–1.00x) | 1.24x (0.85x–1.33x) | 524 624 B | 26 |
| Froglet VM | 47.69 (47.26–49.51) | 41.8x (40.8x–43.2x) | 53.7x (35.6x–54.2x) | 524 640 B | 26 |
| Froglet IL | 1.83 (1.81–1.85) | 1.62x (1.49x–1.67x) | 1.98x (1.38x–2.08x) | 524 672 B | 26 |
| Froglet native C | 1.05 (1.04–1.07) | 0.94x (0.86x–0.95x) | 1.14x (0.80x–1.18x) | 524 256 B | 26 |
| C by hand *(idiomatic)* | 0.914 (0.888–1.33) | 0.80x (0.75x–1.17x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same quicksort on a `List<long>` — not `List.Sort`, which would be another algorithm.
- **C by hand** (idiomatic): The same quicksort on a growable `int64_t` array.
- **Froglet VM**: 10 816 431 bytecode instructions per pass, 4.41 ns each.
- **Between the tiers**: the VM takes 25.8x the IL tier's time; the IL tier 1.74x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### slices

A 32-element slice `values[start:start + 32]` taken from a 64-element list on every pass, read at `[0]` and `[-1]`.

[Froglet source](../Suite/Kernels/slices.flet) · 70 000 iterations · checksum `3346875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 2.35 (2.22–2.49) | 1.00x (1.00x–1.00x) | 24.9x (7.73x–25.5x) | 21 841 144 B | 312 |
| Froglet VM | 31.39 (31.14–33.96) | 13.6x (13.4x–14.0x) | 341x (105x–350x) | 58 801 160 B | 840 |
| Froglet IL | 53.05 (52.46–54.20) | 22.4x (21.3x–24.4x) | 570x (165x–609x) | 174 721 192 B | 2496 |
| Froglet native C | 0.094 (0.090–0.211) | 0.042x (0.038x–0.085x) | 0.98x (0.66x–1.06x) | 992 B | 0.01 |
| C by hand, copying slice *(runtime-shaped)* | 1.28 (1.28–1.28) | 0.55x (0.52x–0.58x) | 13.9x (3.99x–14.4x) | unmeasured | — |
| C by hand, optimised | 0.092 (0.089–0.322) | 0.040x (0.039x–0.13x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `List<long>` range slicing (`values[a..b]`), which copies into a new list as Froglet's does.
- **C by hand, copying slice** (runtime-shaped): Each slice copied into a fresh heap array.
- **C by hand, optimised**: A pointer and a length into the list: no copy.
- **Froglet VM**: 2 591 118 bytecode instructions per pass, 12.11 ns each.
- **Between the tiers**: the VM takes 0.60x the IL tier's time; the IL tier 577x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### map-int

A `Map<Int, Int>` of 1 024 keys counted with `containsKey`, indexed reads and writes, then iterated.

[Froglet source](../Suite/Kernels/map-int.flet) · 200 000 iterations · checksum `102289824`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 1.25 (1.23–1.41) | 1.00x (1.00x–1.00x) | 5.31x (1.93x–5.33x) | 102 216 B | 0.51 |
| Froglet VM | 48.39 (47.31–49.16) | 38.7x (33.5x–39.9x) | 206x (64.7x–213x) | 135 560 B | 0.68 |
| Froglet IL | 21.38 (21.12–21.65) | 16.9x (15.3x–17.4x) | 89.9x (29.6x–92.6x) | 135 848 B | 0.68 |
| Froglet native C | 0.275 (0.266–1.65) | 0.22x (0.21x–1.17x) | 1.19x (1.13x–2.25x) | 65 280 B | 0.33 |
| C by hand, hash table *(idiomatic)* | 0.303 (0.303–0.998) | 0.25x (0.24x–0.71x) | 1.31x (1.29x–1.37x) | unmeasured | — |
| C by hand, optimised | 0.235 (0.231–0.731) | 0.19x (0.19x–0.52x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<long, long>` with `ContainsKey` and the indexer.
- **C by hand, hash table** (idiomatic): Open addressing with linear probing; one probe per update.
- **C by hand, optimised**: Every key is below 1 024, so the map becomes an array.
- **Froglet VM**: 6 019 495 bytecode instructions per pass, 8.04 ns each.
- **Between the tiers**: the VM takes 2.29x the IL tier's time; the IL tier 77.7x native C's.
- **Froglet native C**: 1 cell reused from the pool per pass.

#### map-string

A `Map<String, Int>` keyed by `"k" + str(i % 256)`: a string built, hashed and compared per update.

[Froglet source](../Suite/Kernels/map-string.flet) · 150 000 iterations · checksum `1606854`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 4.85 (4.75–4.88) | 1.00x (1.00x–1.00x) | 0.53x (0.51x–0.53x) | 4 822 312 B | 32 |
| Froglet VM | 51.72 (51.46–53.31) | 10.9x (10.6x–10.9x) | 5.62x (5.59x–5.84x) | 14 434 040 B | 96 |
| Froglet IL | 24.58 (24.53–25.07) | 5.14x (5.07x–5.17x) | 2.68x (2.65x–2.75x) | 4 834 344 B | 32 |
| Froglet native C | 3.71 (3.69–3.84) | 0.78x (0.76x–0.79x) | 0.41x (0.40x–0.42x) | 20 256 B | 0.14 |
| C by hand, hash table *(idiomatic)* | 9.16 (9.12–9.26) | 1.89x (1.87x–1.95x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `Dictionary<string, long>` keyed by concatenated strings.
- **C by hand, hash table** (idiomatic): FNV-1a open addressing; the key formatted on the stack, copied only when inserted.
- **Froglet VM**: 4 955 159 bytecode instructions per pass, 10.44 ns each.
- **Between the tiers**: the VM takes 2.11x the IL tier's time; the IL tier 6.64x native C's.
- **Froglet native C**: 149 999 cells reused from the pool per pass.

### Classes, interfaces and structs

#### methods

One long-lived class instance whose methods read and write its fields every iteration.

[Froglet source](../Suite/Kernels/methods.flet) · 200 000 iterations · checksum `9799419`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.202 (0.194–0.654) | 1.00x (1.00x–1.00x) | 1.01x (0.36x–3.39x) | 0 B | 0 |
| Froglet VM | 35.43 (35.29–35.54) | 175x (54.2x–183x) | 184x (63.2x–184x) | 120 B | 0.00 |
| Froglet IL | 0.201 (0.197–0.204) | 1.01x (0.30x–1.04x) | 1.02x (0.37x–1.04x) | 0 B | 0 |
| Froglet native C | 0.156 (0.155–0.521) | 0.80x (0.24x–2.59x) | 0.81x (0.80x–0.93x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.193 (0.193–0.558) | 0.99x (0.30x–2.77x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A `sealed class` with auto-properties and instance methods.
- **C by hand** (idiomatic): A struct and functions taking a pointer to it.
- **Froglet VM**: 7 401 359 bytecode instructions per pass, 4.79 ns each.
- **Between the tiers**: the VM takes 177x the IL tier's time; the IL tier 1.26x native C's.

#### objects

Two class instances constructed with `init` per iteration and combined by a method.

[Froglet source](../Suite/Kernels/objects.flet) · 70 000 iterations · checksum `11336979`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.597 (0.576–1.97) | 1.00x (1.00x–1.00x) | 5.64x (1.47x–19.9x) | 4 480 000 B | 64 |
| Froglet VM | 33.18 (32.97–33.20) | 55.6x (16.8x–57.3x) | 323x (82.0x–335x) | 16 800 000 B | 240 |
| Froglet IL | 0.764 (0.735–0.783) | 1.28x (0.40x–1.28x) | 7.21x (1.89x–7.91x) | 5 600 000 B | 80 |
| Froglet native C | 0.101 (0.101–0.507) | 0.18x (0.051x–0.85x) | 1.02x (0.99x–1.25x) | 0 B | 0 |
| C by hand, heap objects *(runtime-shaped)* | 1.59 (1.59–1.60) | 2.68x (0.80x–2.76x) | 15.6x (3.96x–16.0x) | unmeasured | — |
| C by hand *(idiomatic)* | 0.102 (0.099–0.405) | 0.18x (0.050x–0.68x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Two `sealed class` instances per iteration.
- **C by hand, heap objects** (runtime-shaped): Each object allocated by its constructor and freed.
- **C by hand** (idiomatic): The same objects as structs on the stack.
- **Froglet VM**: 4 550 020 bytecode instructions per pass, 7.29 ns each.
- **Between the tiers**: the VM takes 43.5x the IL tier's time; the IL tier 7.28x native C's.

#### dispatch

64 objects of two classes behind an `interface`, called through it on every pass: interface dispatch.

[Froglet source](../Suite/Kernels/dispatch.flet) · 200 000 iterations · checksum `6021875`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.311 (0.308–0.794) | 1.00x (1.00x–1.00x) | 0.85x (0.30x–2.24x) | 2 936 B | 0.01 |
| Froglet VM | 28.81 (28.51–28.89) | 92.6x (35.9x–93.8x) | 78.7x (27.7x–80.3x) | 10 056 B | 0.05 |
| Froglet IL | 0.537 (0.531–0.549) | 1.71x (0.69x–1.74x) | 1.45x (0.51x–1.55x) | 5 480 B | 0.03 |
| Froglet native C | 0.436 (0.436–1.37) | 1.40x (0.55x–4.44x) | 1.23x (1.19x–1.31x) | 1 984 B | 0.01 |
| C by hand *(idiomatic)* | 0.366 (0.355–1.04) | 1.18x (0.45x–3.38x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An interface and two `sealed class`es in a `List<IShape>`.
- **C by hand** (idiomatic): A table of function pointers per class, every call through it.
- **Froglet VM**: 5 470 897 bytecode instructions per pass, 5.27 ns each.
- **Between the tiers**: the VM takes 53.8x the IL tier's time; the IL tier 1.22x native C's.
- **Froglet native C**: 65 cells reused from the pool per pass.

#### structs

A `struct` with a mutating method, copied on assignment and on a by-value call and returned.

[Froglet source](../Suite/Kernels/structs.flet) · 70 000 iterations · checksum `699798729`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.085 (0.084–0.395) | 1.00x (1.00x–1.00x) | 0.98x (0.17x–4.54x) | 0 B | 0 |
| Froglet VM | 50.63 (50.20–50.85) | 594x (129x–596x) | 582x (99.4x–585x) | 33 600 240 B | 480 |
| Froglet IL | 0.708 (0.660–0.719) | 7.83x (1.82x–8.31x) | 8.14x (1.31x–8.27x) | 0 B | 0 |
| Froglet native C | 0.127 (0.119–0.512) | 1.40x (0.32x–6.08x) | 1.37x (1.01x–1.46x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.087 (0.087–0.505) | 1.02x (0.22x–6.00x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A mutable C# `struct`, the same copies.
- **C by hand** (idiomatic): A C struct: C's own value semantics.
- **Froglet VM**: 5 810 156 bytecode instructions per pass, 8.71 ns each.
- **Between the tiers**: the VM takes 71.5x the IL tier's time; the IL tier 5.66x native C's.

### Sum types and errors

#### enums

A payload enum built from a literal `match` and destructured by another, plus a plain enum turned by an exhaustive `match`.

[Froglet source](../Suite/Kernels/enums.flet) · 80 000 iterations · checksum `4519767`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.774 (0.760–0.786) | 1.00x (1.00x–1.00x) | 4.87x (1.59x–5.14x) | 2 133 336 B | 27 |
| Froglet VM | 36.91 (36.28–37.66) | 47.7x (46.1x–49.5x) | 237x (76.0x–241x) | 9 600 080 B | 120 |
| Froglet IL | 2.02 (2.00–2.03) | 2.62x (2.57x–2.63x) | 12.8x (4.18x–13.2x) | 1 493 352 B | 19 |
| Froglet native C | 0.114 (0.111–0.723) | 0.15x (0.14x–0.93x) | 0.73x (0.73x–1.49x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.156 (0.153–0.486) | 0.21x (0.19x–0.63x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract record with three sealed cases and switch expressions; a C# `enum` for the plain one.
- **C by hand** (idiomatic): A tagged union by value and `switch`.
- **Froglet VM**: 6 413 363 bytecode instructions per pass, 5.76 ns each.
- **Between the tiers**: the VM takes 18.2x the IL tier's time; the IL tier 17.5x native C's.

#### optional

A function returning `Int?`, consumed with `??` and a `!= null` test.

[Froglet source](../Suite/Kernels/optional.flet) · 300 000 iterations · checksum `10299461`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.406 (0.394–0.519) | 1.00x (1.00x–1.00x) | 1.02x (0.28x–1.39x) | 0 B | 0 |
| Froglet VM | 33.68 (33.60–33.83) | 82.8x (65.2x–85.5x) | 87.5x (23.3x–90.7x) | 0 B | 0 |
| Froglet IL | 1.41 (1.40–1.41) | 3.46x (2.71x–3.57x) | 3.65x (0.98x–3.77x) | 0 B | 0 |
| Froglet native C | 0.388 (0.388–1.32) | 0.99x (0.75x–3.26x) | 1.01x (0.92x–1.04x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.385 (0.373–1.44) | 0.98x (0.72x–3.55x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: `long?` (`Nullable<long>`).
- **C by hand** (idiomatic): A flag and a value returned together.
- **Froglet VM**: 11 500 020 bytecode instructions per pass, 2.93 ns each.
- **Between the tiers**: the VM takes 24.0x the IL tier's time; the IL tier 3.62x native C's.

#### result

`Result<Int, String>` built with `Ok`/`Err`, propagated by two `?`, and matched; one call in ten takes the error path.

[Froglet source](../Suite/Kernels/result.flet) · 60 000 iterations · checksum `9149048`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 0.789 (0.781–0.797) | 1.00x (1.00x–1.00x) | 6.25x (1.48x–6.52x) | 3 892 464 B | 65 |
| Froglet VM | 40.81 (40.66–41.19) | 51.5x (51.2x–52.7x) | 329x (75.6x–336x) | 15 295 632 B | 255 |
| Froglet IL | 2.27 (2.24–2.36) | 2.84x (2.84x–3.02x) | 18.5x (4.20x–18.9x) | 6 952 560 B | 116 |
| Froglet native C | 0.169 (0.167–0.555) | 0.21x (0.21x–0.70x) | 1.34x (1.03x–1.40x) | 0 B | 0 |
| C by hand *(idiomatic)* | 0.125 (0.121–0.540) | 0.16x (0.15x–0.68x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: An abstract `Result` record with `Ok` and `Err` cases and an early return for each `?`.
- **C by hand** (idiomatic): A struct with an ok flag returned by value.
- **Froglet VM**: 4 318 160 bytecode instructions per pass, 9.45 ns each.
- **Between the tiers**: the VM takes 18.0x the IL tier's time; the IL tier 13.2x native C's.

#### exceptions

`try`/`catch` around a call that throws an `Error` one time in fifty.

[Froglet source](../Suite/Kernels/exceptions.flet) · 400 000 iterations · checksum `392072000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 28.98 (25.45–29.19) | 1.00x (1.00x–1.00x) | 61.7x (46.1x–62.9x) | 1 602 080 B | 4.01 |
| Froglet VM | 46.02 (32.93–177.9) | 1.58x (1.29x–6.14x) | 99.2x (59.7x–378x) | 448 000 B | 1.12 |
| Froglet IL | 35.19 (33.88–72.35) | 1.33x (1.21x–2.50x) | 75.8x (61.4x–154x) | 5 568 000 B | 14 |
| Froglet native C | 0.328 (0.319–1.30) | 0.011x (0.011x–0.051x) | 0.70x (0.69x–2.35x) | 0 B | 0 |
| C by hand, setjmp/longjmp *(runtime-shaped)* | 167.4 (118.8–197.7) | 5.74x (4.10x–7.77x) | 358x (253x–361x) | unmeasured | — |
| C by hand, error codes *(idiomatic)* | 0.470 (0.464–0.552) | 0.016x (0.016x–0.022x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: A custom `Exception` thrown and caught.
- **C by hand, setjmp/longjmp** (runtime-shaped): The nearest C has to throwing: a jump buffer per `try`.
- **C by hand, error codes** (idiomatic): An error code the caller tests, which is how C writes this.
- **Froglet VM**: 11 704 020 bytecode instructions per pass, 3.93 ns each.
- **Between the tiers**: the VM takes 1.31x the IL tier's time; the IL tier 110x native C's.

### Strings and text

#### strings

`"frog" + str(i % 1000)`, then an interpolation `"${name}:${i % 7}"`, its `length` and a `contains`.

[Froglet source](../Suite/Kernels/strings.flet) · 200 000 iterations · checksum `1832200`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.79 (6.30–7.60) | 1.00x (1.00x–1.00x) | 0.40x (0.37x–0.45x) | 20 464 000 B | 102 |
| Froglet VM | 58.18 (57.25–77.30) | 9.08x (8.57x–10.2x) | 3.43x (3.38x–4.59x) | 28 464 000 B | 142 |
| Froglet IL | 17.41 (17.25–19.98) | 2.63x (2.56x–2.74x) | 1.03x (1.02x–1.19x) | 28 464 000 B | 142 |
| Froglet native C | 4.54 (4.41–4.60) | 0.65x (0.60x–0.73x) | 0.27x (0.26x–0.27x) | 0 B | 0 |
| C by hand, heap strings *(runtime-shaped)* | 32.62 (32.10–35.33) | 4.81x (4.22x–5.61x) | 1.93x (1.91x–2.09x) | unmeasured | — |
| C by hand *(idiomatic)* | 16.92 (16.83–16.94) | 2.49x (2.21x–2.69x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: Concatenation, `ToString`, an interpolated string, `Length` and `Contains`.
- **C by hand, heap strings** (runtime-shaped): Every string an immutable heap copy, as in Froglet and C#.
- **C by hand** (idiomatic): `snprintf` into a stack buffer.
- **Froglet VM**: 7 616 820 bytecode instructions per pass, 7.64 ns each.
- **Between the tiers**: the VM takes 3.34x the IL tier's time; the IL tier 3.95x native C's.
- **Froglet native C**: 200 000 cells reused from the pool per pass.

#### string-build

`line = line + str(i % 10)` until the line reaches 64 characters, then `indexOf` and a reset: a string grown one character at a time.

[Froglet source](../Suite/Kernels/string-build.flet) · 500 000 iterations · checksum `539064`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 6.79 (6.67–9.11) | 1.00x (1.00x–1.00x) | 0.32x (0.31x–0.42x) | 44 811 464 B | 90 |
| Froglet VM | 62.45 (61.92–76.93) | 9.20x (8.44x–9.28x) | 2.92x (2.89x–3.57x) | 44 811 464 B | 90 |
| Froglet IL | 13.60 (13.50–14.37) | 2.00x (1.58x–2.02x) | 0.64x (0.63x–0.67x) | 44 811 464 B | 90 |
| Froglet native C | 1.42 (1.38–1.47) | 0.21x (0.16x–0.21x) | 0.067x (0.064x–0.068x) | 0 B | 0 |
| C by hand, heap strings *(runtime-shaped)* | 42.71 (42.70–42.92) | 6.29x (4.71x–6.40x) | 1.99x (1.99x–2.00x) | unmeasured | — |
| C by hand *(idiomatic)* | 21.46 (21.36–21.54) | 3.15x (2.36x–3.22x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same concatenation — not a `StringBuilder`, which Froglet does not have.
- **C by hand, heap strings** (runtime-shaped): A new heap string per step, the old one copied and freed.
- **C by hand** (idiomatic): One buffer appended in place with `snprintf`.
- **Froglet VM**: 10 585 958 bytecode instructions per pass, 5.90 ns each.
- **Between the tiers**: the VM takes 4.59x the IL tier's time; the IL tier 9.76x native C's.
- **Froglet native C**: 23 438 cells reused from the pool per pass.

#### text

The String library on one sentence: `trim`, `substring`, `toUpper`, `replace`, `indexOf`, `startsWith`, `endsWith`.

[Froglet source](../Suite/Kernels/text.flet) · 200 000 iterations · checksum `3240000`

| Column | Time, ms (3 runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |
|---|---|---|---|---|---|
| C# | 13.77 (13.42–13.93) | 1.00x (1.00x–1.00x) | 2.04x (2.02x–2.08x) | 54 400 000 B | 272 |
| Froglet VM | 101.3 (101.2–101.3) | 7.35x (7.27x–7.55x) | 15.1x (14.8x–15.4x) | 54 400 000 B | 272 |
| Froglet IL | 37.43 (36.91–38.00) | 2.76x (2.65x–2.79x) | 5.56x (5.52x–5.70x) | 54 400 000 B | 272 |
| Froglet native C | 8.38 (8.34–8.43) | 0.61x (0.60x–0.62x) | 1.26x (1.23x–1.27x) | 0 B | 0 |
| C by hand, heap strings *(runtime-shaped)* | 17.77 (17.75–17.82) | 1.29x (1.27x–1.32x) | 2.65x (2.61x–2.70x) | unmeasured | — |
| C by hand, optimised | 6.69 (6.57–6.83) | 0.49x (0.48x–0.50x) | 1.00x (1.00x–1.00x) | unmeasured | — |

- **C#**: The same `string` methods, ordinal and invariant as Froglet's.
- **C by hand, heap strings** (runtime-shaped): Each method returns a fresh heap copy.
- **C by hand, optimised**: Views instead of copies; only the two rewritten strings are written, on the stack.
- **Froglet VM**: 10 480 023 bytecode instructions per pass, 9.66 ns each.
- **Between the tiers**: the VM takes 2.71x the IL tier's time; the IL tier 4.49x native C's.

