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

## Serialization: Binary against Json

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks -- serialization \
  --report Tools/FrogletBenchmarks/Reports/serialization-$(date +%F).md
```

Measures the Binary codec (Apache Fory XLang, `Froglet.Fory`) against the Json codec for one record, a list of
1000 records and a list of 100 000 floats. The values are built by a Froglet program on the VM. The codecs run on
them in this process, so the table shows the codecs' cost and not a tier's. Bytes allocated are exact. Times are
medians of nine batches of about 100 ms each.

The run of 2026-11-21 is in `Reports/serialization-2026-11-21.md`, with the analysis in `Froglet.Fory/README.md`.
It found two costs, both fixed and both visible in the bytes column:

- Encoding a list copied its elements out first. That was 24 bytes per element per encode: 24.3 kB for 1000
  records, down to 288 B.
- Named types re-decoded the same meta strings in every message. A cache cut a named record's decode from about
  1000 ns to about 265 ns, and from 792 B to 544 B.

## The suite: the whole language, every tier

```bash
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel all \
  --report Tools/FrogletBenchmarks/Reports/suite-$(date +%F).md
```

`--kernel all` runs 32 kernels — the seven above and 25 more, one per part of the language — on C#, on the
three Froglet tiers (the VM, the typed IL tier, the native C backend) and on every hand-written C counterpart,
then writes one Markdown report: a summary of geometric means against C# and against C, a table of every
kernel at a glance, the list of refusals, and one table per kernel. `--kernel calls,strings` runs a list, and
any kernel that exists only in the suite (`--kernel sort`) goes through it too. The seven kernels above keep
their own single-kernel table when named alone, so the commands and figures recorded below still mean what
they meant. The latest committed report is [`Reports/suite-2026-11-20.md`](Reports/suite-2026-11-20.md).

| Option | Default | Meaning |
|---|---|---|
| `--runs N` | 3 | How many times the whole comparison is repeated. The report gives the median of the run medians and their range. |
| `--warmups N`, `--repeats N` | 3, 7 | Per run, per column. |
| `--scale X` | 1 | Multiplies every kernel's own iteration count; `--scale 0.05` is a quick smoke run. |
| `--iterations N` | the kernel's own | Overrides every selected kernel's count. |
| `--report PATH` | `froglet-suite-<date>.md` | Where the report goes. |
| `--rustc PATH` | `FROGLET_RUSTC`, else `rustc` on the path or in `~/.cargo/bin` | The Rust compiler for the Rust columns. |
| `--cxx PATH` | `FROGLET_CXX`, else `clang++`, `g++`, `c++` | The C++ compiler for the C++ (STL) column. |
| `--columns LIST` | all | The columns to run beside C#: `vm`, `il`, `c`, `hand`, `rust`, `cpp`. `--columns il` compares the IL tier with C# alone and writes only the `.tsv` beside the report's path. |

What it covers, by aspect: scalars and control flow (`integer`, `control`, `widths`, `float`, `units`),
functions (`calls`, `closures`, `refs`), records (`record`, `state`, `step`, `nested`, `allocation`), collections
(`list`, `particles`, `record-list`, `sort`, `slices`, `map-int`, `map-string`, `ecs` — the pure-Froglet
`core.ecs` of `Examples/Froglet/ecs`), classes, interfaces and structs
(`methods`, `objects`, `dispatch`, `structs`), sum types and errors (`enums`, `optional`, `result`,
`exceptions`), and strings (`strings`, `string-build`, `text`).

Every kernel also has a Rust counterpart (`Suite/Kernels/<kernel>.rs`), though the catalog does not read it yet for
the seven built from `RuntimeComparisonBenchmark` (`integer`, `record`, `state`, `step`, `allocation`, `list`,
`particles`), so those have no Rust column. Each is built twice with rustc (`--edition 2021 -C opt-level=3 -C codegen-units=1`), once with
`-C overflow-checks=on` — every `+`, `-` and `*` checked, as Froglet's are — and once with `=off`, so the report
shows native Froglet beside a language that pays the same price for checked arithmetic, and what that price is in
Rust. They are idiomatic Rust: `Vec`, `HashMap`/`HashSet` with the default hasher, `Box<dyn Trait>`, and `Rc` for the
nodes the persistent structures share (a small persistent trie and HAMT written for the kernels, as the hand-written
C does; the `im` crate cannot be fetched by an offline build). Six of them also have a C++ counterpart on the
standard library's containers (`<kernel>.cpp`: `set-int`, `map-int`, `map-string`, `sort`, `objects`, `dispatch`),
built with `-std=c++20 -O2`, the arithmetic checked through `__builtin_*_overflow`. Both time themselves with the C
binaries' protocol, must return C#'s checksum like every other column, and show as *unavailable*, with the reason,
when the machine has no compiler that can build and run a probe program — rustc without a linker on Windows, say.
The report's section "Against Rust and C++" puts them beside native Froglet and the hand-written C.

The methodology is the one this README arrived at, applied to every kernel:

- **Same program everywhere.** Every column must return C#'s checksum on every run, or its figure is withdrawn
  and the disagreement printed in its place. A `Float` kernel returns its value and is compared by bit pattern,
  so agreement means every operation rounded the same way; the hand-written C turns contraction off so that
  no multiply-add is fused. The C# counterparts allocate where Froglet allocates — a record, a class instance,
  an enum value, a string — and use a C# value type only where Froglet has one (a struct, `Int?`).
- **Bytes as well as time.** Allocation is measured once per column, since it is exact; time on every run.
  The emitted C is built twice, with and without the runtime's counters, and a native figure is refused if the
  counted build ends with a live cell. Hand-written C allocates with `malloc`, so its allocation is
  *unmeasured*, never a zero.
- **Ranges, not one figure.** Each run measures every column once, in the same order, so a column's ratio to
  C# is taken run by run against a baseline that saw the same machine.
- **Hand-written C says how it was written**: *runtime-shaped* (the representation the Froglet program
  implies: heap records, heap strings, heap environments), *idiomatic* (what a C programmer writes), or
  *optimised* (the same program after a C programmer removed something it does not need). "vs C" is taken
  against the optimised counterpart when there is one, else the idiomatic one. All of them use the runtime's
  checked arithmetic, as the earlier counterparts do.
- **A refusal is a result.** A tier that declines a kernel shows the column as absent with its code
  (`FLETIL…`, `FLETC…`) and message; nothing is skipped silently and nothing crashes the run. A column that
  compiled but threw, disagreed or leaked is *failed*, and the suite exits with code 4.
- **Tiered compilation is let finish.** A C# pass is often under a millisecond, so a fixed handful of warm-ups
  ends before .NET's tiering delay and measures tier-0 code — which once made C# look five times slower than
  the IL tier on integer arithmetic. On its first run each in-process column warms up for at least 250 ms.

The kernels live in [`Suite/Kernels`](Suite/Kernels) as real files — `name.flet` and one `name*.c` per
hand-written variant — embedded into the tool; the C# counterparts are in
[`Suite/CSharpCounterparts.cs`](Suite/CSharpCounterparts.cs) and the catalog that ties them together, with
each kernel's iteration count, in [`Suite/KernelCatalog.cs`](Suite/KernelCatalog.cs). To add one: write the
`.flet` (it reads `iterationCount`, defines `fun kernel(iterations: Int): Int` and stores `checksum`), its C#
counterpart and at least one C file defining `hand_written_kernel`, then add a catalog entry. Its counts are
chosen so the VM spends roughly 0.05–0.3 s a pass.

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

### The same kernel after one fix, 2026-11-20

This table is what made the one above worth writing. `TryGetGenericArguments` was building a prefix string on
every call, before the test that fails for every ordinary type name — and that test runs once per field of
every record construction. Removing the concatenation changed nothing about what the check decides:

| Runtime | Median | vs C# | Allocated | vs C# |
|---|---|---|---|---|
| Native C# | 4.679 ms | 1.00 | 33 600 000 B | 1.00 |
| Froglet IL | 143.554 ms | 30.68 | 216 000 000 B | **6.43** |
| Froglet VM | 350.997 ms | 75.02 | 206 400 000 B | **6.14** |

The IL tier allocates half of what it did, the VM 2.4x less, and the native column is unchanged as it must
be. The allocation ratio of the whole kernel went from 12.14x to 6.43x on one line.

**And the time barely moved**, which is the more useful half of the result. Per-operation probing puts record
construction at about 1 microsecond for two fields, roughly 3000 cycles, after its allocation was halved: so
building a record is not allocation-bound. A record with a single `Any` field costs about 470 ns, which
suggests 250-500 ns *per field* for what should be a type test. Reading the code points at the string-keyed
definition lookup and the name comparisons that follow, but that does not account for 3000 cycles, so the
cause is not established. That question was then answered, and the either/or in it was wrong.

### Where the construction cost sits, 2026-11-20

Each backend measured against its own baseline, so interpretation overhead is subtracted from the VM column.
20 000 iterations, Release.

| Operation | IL, cost above baseline | VM, cost above baseline |
|---|---|---|
| record, 2 `Int` fields | 1 004 ns | 2 038 ns |
| record, 1 `Any` field | 611 ns | 687 ns |
| class instance, 2 fields | 902 ns | 2 791 ns |

Three things follow, none of which was visible from the kernel table alone.

1. **It is not purely a shared cost.** The VM pays about twice the IL tier for the same record, so part of it is
   interpretation and part is the runtime path both share. Not one or the other.
2. **It is not record-specific.** A class instance costs about the same as a record on the IL tier, so this is
   the price of constructing anything through the runtime, not something records introduced.
3. **Its shape is a fixed cost plus a per-field cost.** One `Any` field costs 611 ns and two `Int` fields
   1 004 ns, so roughly 600 ns is paid per construction whatever it holds, and roughly 200 ns per field whose
   type is actually checked.

That "600 ns fixed cost" was wrong too, and bisecting by field count said so.

### What the construction cost actually is, 2026-11-20

| Operation | ns above baseline | bytes |
|---|---|---|
| list literal of 3 | 153 | 265 |
| record, 0 fields | **130** | 57 |
| record, 1 `Any` field | 589 | 161 |
| record, 1 `Int` field | 622 | 161 |
| record, 2 `Int` fields | 1 114 | 241 |
| record, 4 `Int` fields | 2 031 | 401 |

There is no fixed cost to speak of: a record with no fields costs about what a list literal costs, and the
rest is **linear in the field count, roughly 470 ns a field**. A field typed `Any` cost the same as one typed
`Int`, so the price was paid per field whatever its declared type — which is what identified it as the
per-field runtime contract check rather than anything about allocation or the helper-call path.

Resolving that contract once per type name instead of re-reading its name on every check gives:

| Runtime | before | after | allocation |
|---|---|---|---|
| Froglet IL | 143.6 ms | **114.7 ms** | unchanged, 6.43x C# |
| Froglet VM | 351.0 ms | **295.2 ms** | unchanged, 6.14x C# |
| ns per bytecode instruction | 20.53 | **17.26** | |

Allocation is unchanged on purpose: that change removes work, not objects. Taken with the prefix fix earlier
the same day, the IL tier went from 180.8 ms to 114.7 ms on this kernel and the VM from 401.8 ms to 295.2 ms,
while what the IL tier allocates fell from 12.14x the native column to 6.43x.

Method note, since it cost three wrong diagnoses to learn: the arena was the assumed target and was not the
right one, the cost was assumed to be either shared or in the IL tier and was both, and the fixed cost
assumed from one table did not exist. Each was corrected by a measurement rather than by more reading.

### A negative result worth keeping, 2026-11-20

The next candidate was the array the emitter builds per construction purely to carry the field values into
the runtime helper. Overloads taking the values as individual parameters, with the ids last so the stack
order falls out, were written and measured: **allocation came back byte-identical at 216 000 000 B**, and the
ratios did not move (24.88x to 24.75x for the IL tier, 64.17x to 63.27x for the VM). The absolute times fell
in that run, but the native C# column fell by as much, so that was the machine and not the change.

The reason is simple once measured: the helper then builds the same array itself to give the record its field
storage. The allocation was relocated, not removed. Removing it for real means a record that does not need a
separate `FletValue[]` at all — that is, type-specialised storage, not a calling-convention change.

The change was reverted rather than kept: complexity for no measured gain. It is recorded here because the
next person to look at that array deserves to know it was tried, and because it is the measurement that
narrows what is left to the representation of a value itself.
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

### The native C backend's first figure, 2026-11-20

The integer kernel above, verbatim, compiled to C by the native backend and built by clang with `-O2`.
2 000 000 iterations, 7 repeats, and the whole comparison run four times — one run of it says less than the
spread does.

| Runtime | Median across four runs | vs C# |
|---|---|---|
| Native C# | 2.180 – 2.311 ms | 1.00 |
| Froglet IL | 3.090 – 3.099 ms | 1.34 – 1.42 |
| **Froglet native C** | **2.019 – 2.251 ms** | **0.89 – 1.03** |

A range rather than a figure, deliberately: the native binary's own times barely move (2.019, 2.022, 2.048,
2.251) while the C# baseline wanders by 6%, so a single ratio would be an artefact of whichever run was
quoted. What the spread does support is the plain statement — **Froglet compiled to C matches hand-written C#
on allocation-free integer work**, where the typed IL tier is about 40% behind it.

Worth drawing out, because it was not obvious beforehand: the native binary carries a checked-arithmetic
helper on *every* operation, with an overflow test and a status check after it, and still lands here. The
`checked` semantics the virtual machine pays so dearly for are nearly free once compiled.

What this does **not** say: anything about allocation. This kernel allocates zero bytes on every runtime, and
the native backend's scope today is scalars, so the measurement that actually decides the native port — a
record at 24 bytes with a reference count against the 104-byte floor on .NET — cannot be taken yet.

### Closing the list gap with hand-written C, 2026-11-20

The three list kernels were behind the hand-written C on all three — `allocation` 4x, `list` 1.75x,
`particles` 3.4x. Before changing the emitter, each candidate fix was applied by hand to the emitted C, one at
a time, and timed in one harness against the hand-written kernel (best of 15, 300 000 iterations). What each
was worth:

| Fix, applied by hand to the emitted C | Kernel | Before | After |
|---|---|---|---|
| Lend the list to the index reference instead of retaining it per element | `particles` | 0.35 ms | 0.16 ms |
| Skip the second bounds check, then the first | `particles` | 0.16 ms | 0.17 ms — nothing |
| Read the length once, bump the version once on leaving the loop | `particles` | 0.16 ms | 0.10–0.12 ms |
| The bounds checks again, once the version bumps are folded | `particles` | 0.19 ms | 0.13 ms |
| `realloc` for every growth after the first | `list` | 1.03 ms | 0.99 ms |
| Count and capacity in registers in the append loop | `list` | 1.01 ms | 0.49 ms |
| The list of three on the stack instead of the pool | `allocation` | 1.50 ms | 0.86 ms |
| The list of three as three scalars, like a virtual record | `allocation` | 1.50 ms | 0.36–0.40 ms |

The bounds checks were worth nothing on their own and everything once the version bumps were gone: a
dependency through memory hides whatever runs beside it. The real cost in all three kernels was memory, not
checks. A store into the element array may alias the list's header as far as C knows — `count` is an
`int64_t` like the elements — so every append, every length read and every version bump went through memory,
from one iteration to the next.

Implemented, after the measurements:

- **Loans, and a use-after-free found on the way.** An index reference keeps a lent list lent. That is only
  sound if a local's loans outlive what the local does next, and they did not: in
  `pick(a, same(a.length, a = b))` the second read took the list, the call's result landed in the same owning
  slot and freed it, and the pool handed its cell to the next list of that size while the first loan was still
  waiting to be passed on. The address sanitizer cannot see a pooled cell; the live-cell count reaching -1
  did. Loans now remember their local and get a count of their own just before it lets go.
- **Calm loops** (`CLoopFacts`): no call, no iteration, no structural change to any list. There, a *steady*
  list — read from a local the loop never writes or gives away — has its count read once, before the
  outermost calm loop of a nest. That register answers its length reads and its bounds checks
  (`froglet_list_slot_counted`). Its element writes set a flag, and the version is bumped once on every way
  out: each jump leaving the loop, and the epilogue for a failure or a return inside it.
- **Append loops**: a loop whose only use of any list is `add` on one steady local keeps that list's count,
  capacity and element pointer in registers, writes the header only to grow, and writes it back on every way
  out.

Measured with this tool afterwards (`--iterations 300000 --repeats 9`), on a machine loaded by other
sessions; the ratios against hand-written C come from the same run:

| Kernel | Native C# | **Froglet native C** | C by hand | Native C against C by hand |
|---|---|---|---|---|
| `allocation` | 4.90 ms | **1.95 ms (0.40x)** | 0.48 ms | 4.06x — unchanged, next |
| `list` | 1.98 ms | **0.68 ms (0.34x)** | 0.82 ms | **0.83x — faster than it** |
| `particles` | 2.08 ms | **0.146 ms (0.07x)** | 0.129 ms | **1.13x** (was 3.4x) |

`allocation` is what is left: its list of three never escapes and never changes length, so it can be three
scalars, exactly as a record that never escapes is. Measured by hand, that is level with the hand-written C.
It is the harder change — a list, unlike a record, is mutable and has an identity, so every local holding the
same virtual list must see the same cell the moment one of them makes it real.

### Native lists, stored by element type, 2026-11-20

Lists of `Int`, `Float`, `Bool` and of scalar records, with their elements laid out by type in one
contiguous array — `int64_t[]` for a `List<Int>`, an array of the record's value struct for a `List<Particle>`.
No element is boxed and none holds a reference, so a list cannot reach itself and its count stays exact.
Literal, index read and write, `length`, `add`, `removeAt`, `clear`, `contains`/`indexOf` on scalars, and
`for … in` with the interpreter's modification check.

| Kernel | Native C# | **Froglet native C** | C by hand | Froglet IL | Froglet VM |
|---|---|---|---|---|---|
| `allocation` — record, `with`, list of 3 | 3.62 ms | **1.61 ms (0.44x)** | 0.40 ms | 70.9 ms | 212.9 ms |
| `list` — 300 000 `add`, rewrite by index, iterate | 1.60 ms | **1.20 ms (0.75x)** | 0.68 ms | 56.1 ms | 157.1 ms |
| `particles` — 1 000 records updated in place 300 times | 1.54 ms | **0.36 ms (0.24x)** | 0.10 ms | 66.0 ms | 110.9 ms |

Bytes taken from the system: `allocation` 0 natively against 33.6 MB for C#; `list` 8.39 MB natively and
8.39 MB for C# — both grow an array of `long` by doubling, so they agree to within a few hundred bytes;
`particles` 33 KB natively against 9.6 MB for C#, whose records are classes and allocate on every update.
The hand-written C rows do not go through the runtime's counters, so their allocation is reported as
unmeasured rather than as a zero.

`allocation` is the kernel this whole investigation started from, and the first time the native backend could
run it at all. Faster than C# on all three; behind hand-written C on all three, and the gaps are understood:

- **`allocation`, 4x.** Each iteration's list of three comes from the pool and goes back to it. The C version
  keeps its three integers in an array on the stack. A list that never escapes and never grows does not
  need the heap — the next lever for lists.
- **`particles`, 3.7x.** Every `particles[i] = …` goes through an index reference that retains the list and
  releases it, and checks the index a second time after the read did. Borrowing the list when nothing can
  replace it between the reference and the store, and checking the index once, are both measurable next.
- **`list`, 1.75x.** Bounds checks on every access in a loop already bounded by `length`.

Every rule the interpreter applies to a list is reproduced and pinned by a test compiled by a real C compiler
under ASan and UBSan with the live-cell check: a negative index counts from the end, one past either end is
FLET2501, a list changed while it is iterated is FLET2504 — including through `values[i] = …`, which moves the
version too — `removeAt` out of bounds is FLET3002, and `clear` moves the version only when there was
something to clear. A list element whose kind is known only at runtime is refused rather than stored: the
interpreter keeps whatever it is given, and a typed array that failed where it succeeds would be a
divergence.

One accounting error was caught before it was published: a growing list's array was allocated without being
counted, and a 300 000-element list reported zero bytes. It is counted now.

### Records through loops and calls: the game-loop shape, 2026-11-20

Two kernels added to isolate the cases the virtual records did not yet reach, each with a C# counterpart and
a hand-optimised C one:

- `--kernel state` — a record updated with `with` around a loop, with branches. It is alive across the
  back edge and across the join after each `if`.
- `--kernel step` — `state = step(state)`: the same update done by a function, so the record also crosses a
  call, both ways, every iteration. This is the shape of a game loop.

| Kernel | Before | After | vs C# | C by hand, optimised |
|---|---|---|---|---|
| `state` | 6.51 ms | **0.414 ms** | **0.27** | 0.428 ms |
| `step` | 6.82 ms | **0.414 ms** | **0.30** | 0.542 ms |

Zero cells on both, level with hand-optimised C on both. C# allocates 12 MB on each.

1. **Join variables.** A virtual alive across a jump used to be materialised there — the state kernel built
   two cells an iteration, one at the back edge and one at each join. Where every path into a label brings
   the same local as a virtual of the same record, the label now receives its fields in variables of its
   own: a φ, written by each incoming edge. Which pairs qualify is decided optimistically — assume every
   candidate does, emit, withdraw the pairs some path contradicted, emit again until none is. Starting
   pessimistic would never find the loop: the back edge brings a virtual only if the loop head already made
   one. Each edge reads all its sources before writing any join variable, because two locals carried at the
   same label can share field variables; a test pins that case, and another pins a record that becomes a real
   cell on one path, where the assumption has to be withdrawn.
2. **Records by value across calls.** Between emitted functions, a record whose fields are all scalars
   crosses as a C struct — `flet_record_N_value` — in and out, and the callee is `static` so clang inlines it.
   A parameter that arrives this way is a virtual from the first instruction; a record returned this way is
   built in the result from its fields. Only the entry point keeps the host's ABI, which is now the one place
   a runtime receiver check is still needed. Tests pin a parameter escaping inside the callee, a return built
   from a real cell, recursion, and an overflow raised inside the callee crossing back with FLET2003.

The integer control, 15 repeats: native 0.90x C#, C by hand 0.86x.

### Level with hand-optimised C: records that never escape are never built, 2026-11-20

```
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel record --iterations 300000 --repeats 15
```

| Runtime | Median | Minimum | vs C# |
|---|---|---|---|
| Native C# | 2.212 ms | 2.093 ms | 1.00 |
| Froglet IL (.NET) | 65.202 ms | 64.717 ms | 29.47 |
| Froglet VM | 178.954 ms | 177.956 ms | 80.88 |
| **Froglet native C** | **0.436 ms** | **0.417 ms** | **0.20** |
| C by hand, heap records | 1.274 ms | 0.878 ms | 0.58 |
| C by hand, optimised | 0.496 ms | 0.494 ms | 0.22 |

There are two hand-written C references now, and the distinction is the honest part of the claim. *Heap
records* is C written the way the backend used to work — records as reference-counted cells from the pool.
*Optimised* is the same kernel after a C programmer noticed that the records never escape and replaced them
with their fields. Froglet native beats the first by 2.9x and is **level with the second** — slightly ahead on
this run, within the range one run can resolve. So: Froglet emits what someone hand-optimising C would write,
from source that still says `Box(...)` and `with`.

How it got from 7.09 ms to 0.44 ms, every step measured by hand on the emitted C before it was implemented:

1. **Records that never escape are never allocated.** A record whose fields are all scalars is built as a
   *virtual*: its fields live in C variables, and it becomes a cell only where it escapes — passed to a
   call, returned, stored in another record, compared, or still alive across a jump. Applied by hand to the
   emitted kernel first: 4.81 ms became 0.50 ms. It is legal in Froglet without the conditions C# would need,
   because a Froglet record is immutable and has no identity a program can observe, so taking one apart and
   putting it back together is indistinguishable from keeping it whole. Every generic consumer of a stack
   slot materialises a virtual on the way in, so an operation nobody taught about virtuals costs an
   allocation, never a wrong value.
2. **A backward liveness analysis over locals**, which the virtuals need: one alive across a loop's back edge
   has to be a real cell there, and materialising the dead ones would allocate every iteration. It also gives
   last-use moves — the final read of a local takes its count instead of lending it, measured at 31% on the
   escaping version of the kernel.
3. **The release fast path inlined.** With everything virtual the emitted loop was the hand-written one,
   yet it measured 1.30 ms against 0.36. The assembly still had four calls to `froglet_release` per
   iteration, on locals nothing ever wrote: the release was one recursive function, clang will not inline a
   function caught in a cycle, so each released local's address escaped into a call and could no longer be
   proven null. Split into an inline decrement and an out-of-line free that only recurses into itself, the
   calls fold away to nothing — 1.30 to 0.37 ms, and zero calls left in the kernel's assembly.

Measured and not done, because the numbers said no: branch hints on the status checks (0.50 against 0.49 ms
— the checks are free), and, earlier, eliding the receiver checks (slower).

One correctness fix fell out of this work and is pinned by a test: a dynamic value of the wrong kind reaching
a typed record field was unboxed directly and reported as FLET9031, where the interpreter says FLET2005. The
field's contract is now checked before the value is read out.

The integer kernel is the control, at 15 repeats over three runs: native 0.94–0.96x C#, C by hand
0.93–0.96x — level with C there too.

### Four changes to the emitted C, and C by hand as the floor, 2026-11-20

The benchmark grew a `C by hand` column, which changed how all the others read. It is the record kernel
written by hand in C, using the native runtime's *own* reference count, cell pool and checked arithmetic —
so the only thing separating it from the emitted column is how a record's fields are represented, which is
the number worth having. A ratio against C# says how Froglet compares with a managed language; a ratio
against C by hand says how much of the distance is Froglet's own representation.

```
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel record --iterations 300000 --repeats 9
```

| Runtime | Median | vs C# | Taken from the system |
|---|---|---|---|
| Native C# | 2.812 ms | 1.00 | 19 200 000 B |
| Froglet IL (.NET) | 84.149 ms | 29.93 | 62 400 000 B |
| Froglet VM | 231.686 ms | 82.39 | 62 400 000 B |
| **Froglet native C** | **11.347 ms** | **4.04** | **0 B** |
| **C by hand** | **1.157 ms** | **0.41** | **0 B** |

C by hand at **0.41x** is the target: hand-written C with reference counting, a pool and overflow checks is
2.4x faster than C#, so Froglet reaching it would land there too. The emitted column went from 13.66x C# to
4.04x over four changes, each measured on its own:

| Change | Median | vs C# |
|---|---|---|
| records on `calloc`/`free` | 39.52 ms | 13.66 |
| the cell pool | 27.17 ms | 9.30 |
| borrowing stack slots instead of counting them | 19.89 ms | 7.11 |
| holding a scalar-contract slot as a scalar | 16.09 ms | 5.91 |
| typed arithmetic and borrowed field reads | **11.35 ms** | **4.04** |

What each one was, and why it was not obvious:

1. **Borrowing.** Every slot-to-slot move went through retain-and-release, which is uniformly correct and
   was half the remaining time: stripping the counting out of the emitted C by hand took it from 26.9 to
   13.4 ms. A value loaded from a local does not need its own count, because the local keeps one for as long
   as the slot is read. Owning and borrowing slots are now different C variables, so "must this be released?"
   never depends on which path reached the epilogue.
2. **Scalar slots.** The lowering types a record field read as a dynamic `Int`, and the backend was holding
   it as a 16-byte value. A contract of exactly one scalar kind that cannot be null loses nothing as that
   scalar — null is the only thing it could not hold, and the contract already forbids it.
3. **Typed arithmetic.** `box.value + 1` was boxing two `int64_t` to call a dynamic helper whose first act
   was to unbox them. The rules are identical either way: the runtime's dynamic path on two Integers *is*
   the checked integer path.
4. **Borrowed field reads.** Reading an `Int` field cost an increment, a temporary and a decrement for a
   value that has no count at all.

And one change that was measured and **not** made: eliding the field-contract and receiver checks that the
static type already proves. Removing them by hand from the emitted C changed the time from 26.96 to 26.87 ms
— nothing. Clang already folds them, because the boxing that feeds them is inlined and the kind is a
constant. That work would have been wasted, and the measurement is what said so.

What is left is the record cell itself: its fields are still 16-byte uniform values, so construction boxes,
reading unboxes, and `with` copies 16 bytes a field. Laying them out by their declared types is the
remaining lever, and it is also the one that takes a two-field record from 48 bytes to 32.

### The cell pool, and how far 1.1x C# actually is, 2026-11-20

The record kernel is now a kernel of its own — `--kernel record`, the allocation kernel without the list,
because the native backend has no list yet and comparing different programs compares nothing. One command
runs all four runtimes on it:

```
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel record --iterations 300000 --repeats 7
```

| Runtime | Median | vs C# | Taken from the system |
|---|---|---|---|
| Native C# | 2.806 ms | 1.00 | 19 200 000 B |
| Froglet IL (.NET) | 85.089 ms | 30.33 | 62 400 000 B |
| Froglet VM | 230.908 ms | 82.29 | 62 400 000 B |
| **Froglet native C** | **27.139 ms** | **9.67** | **0 B** |

Zero bytes, with 600 000 cells reused: records now come off a free list per field count rather than from
`malloc`, which took the kernel from 39.5 ms to 27.1 ms. That is within 0.3 ms of what a bump pointer with no
reclamation measured earlier (26.91 ms), so the pool recovers essentially all of the allocator cost while
still giving memory back — and it is capped per class, because a pool that never returns anything is a leak
with a nicer name.

#### What it takes to reach 1.1x, measured rather than projected

Four hand-written C versions of the same kernel, in the shape four emitter designs would produce, with the
allocator in its own translation unit so the optimiser cannot elide it — the first attempt at this measured
LLVM removing a `calloc`/`free` pair, not the designs:

| Design | Best of 9 | vs C# |
|---|---|---|
| typed fields, `calloc`/`free` | 16.69 ms | 5.8 |
| typed fields, pooled cells | **1.02 ms** | **0.35** |
| typed fields, on the C stack | **0.55 ms** | **0.19** |
| checked arithmetic alone (the floor) | 0.55 ms | 0.19 |

So 1.1x is not a ceiling to reach but a line to cross, and it takes **both** remaining levers, neither of
which suffices alone:

1. **Typed field layout** — a `Box { value: Int, tag: Int }` becomes `struct { int64_t value; int64_t tag; }`
   rather than two 16-byte uniform values. It removes the boxing, the per-field contract check and the
   receiver check, because the static type already proves them. Worth about 26 of the 27 ms that remain.
2. **The allocator** — done, above. It is the one that crosses the line: typed fields with `calloc`/`free`
   still measure 5.8x C#.

On memory, the same two levers answer "how much RAM" directly. A two-field record is **48 bytes** today
against .NET's 104 and C#'s 32. With typed fields it is **32 bytes**, level with C#, and **24** where the
record provably never needs a dynamic view, since the definition pointer is only there for nominal identity
at runtime. On the C stack, for a record that does not escape, it is **nothing**.

#### On variance, which is a separate argument

The C# kernel was run 40 times to test the claim that its 64 bytes an iteration cost it in pauses. It does
collect — **3 gen0 collections per run**, 0 gen1, 0 gen2 — but the spread is **1.15x** between fastest and
slowest run (2.62 to 3.02 ms). So the collections are real and nearly free here, because everything dies in
gen0. The variance argument is sound but modest on this workload; it would matter far more with objects that
survive into gen1 or gen2, which this kernel never produces. Worth stating plainly rather than amplifying:
reference counting's advantage here is predictability, not a large time saving.

### Records natively: the reference-counted partition, 2026-11-20

A record built and updated per iteration, with no list, so the same kernel runs on all three runtimes — the
native backend has no list yet, and comparing different kernels would compare nothing. 300 000 iterations,
7 repeats, `-O2`.

| Runtime | Median | vs C# | Allocated | B/iteration | vs C# |
|---|---|---|---|---|---|
| Native C# | 2.89 ms | 1.00 | 19 200 000 B | 64 | 1.00 |
| Froglet IL (.NET) | 85.54 ms | 29.57 | 62 400 000 B | 208 | 3.25 |
| **Froglet native C** | **39.52 ms** | **13.66** | **28 800 000 B** | **96** | **1.50** |

Identical checksums on all three, and zero live cells after the run.

The footprint is the headline, because it is what the whole native-port argument rested on. A value is
**16 bytes** natively against .NET's 24 — the payload is a union, since a value is either a scalar or a
reference and never both, where .NET keeps the two in separate fields. A two-field record is **48 bytes**
against 104: a reference count, the definition it belongs to, and its fields inline, with no object header,
no type handle, no separate array and no collector walking any of it. Per iteration that is 96 bytes against
the IL tier's 208, and 1.50x hand-written C# where the IL tier is 3.25x.

Time halved too, 85.5 to 39.5 ms, but it is still 13.66x C# and the reason was measured rather than guessed.
Substituting a bump pointer with no reclamation for `calloc`/`free` in the same kernel:

| Allocator | Median |
|---|---|
| `calloc` + `free` | 39.30 ms |
| bump pointer, no reclamation | 26.91 ms |

So **`malloc` and `free` are about 32% of what remains** — roughly what the frame arenas in the plan would
recover — and the other two thirds are the reference-counting traffic and the dynamic-value dispatch. The
traffic is reducible: a value moved from one slot to the next is currently counted up and down again,
because the first version of an ownership convention should be uniformly correct rather than clever. Beyond
that sits typed field layout, which would put two `Int` fields in two `int64_t` and take a two-field record
from 48 bytes to 32 — level with C#.

What this still does not measure: a list, a string or an enum natively, none of which the backend emits yet.

The typed IL backend also supports exact-width signed and unsigned integers plus `Float32`/`Float64`, but this first
kernel intentionally keeps the original `Int` workload for stable historical comparisons. Numeric-width and
floating-point kernels are reported separately, as the suite's `widths` and `float`, rather than merged into this
baseline.

### The whole language, every tier, 2026-11-20

The first full run of the suite: 31 kernels, 3 runs × (3 warm-ups + 7 samples), commit `4cdf6d9d`, Apple M1
Pro, macOS 27.0, .NET 10.0.3, Apple clang 21. The full report, with every table, is
[`Reports/suite-2026-11-20.md`](Reports/suite-2026-11-20.md). Four other sessions were building on the machine
during the run, which is visible as wide ranges on a few rows (`units`, `calls` on IL, `closures`); the medians
across runs are what is quoted. Every column with a figure returned C#'s checksum on every run, the `Float`
kernel's bit for bit on all five columns, and the emitted C never left a live cell.

Geometric means against C#, each over the kernels that column ran:

| Column | Kernels | vs C# | vs C (reference) |
|---|---|---|---|
| Froglet VM | 31 | 97.2x | 272x |
| Froglet IL | 28 | 16.9x | 53.8x |
| **Froglet native C** | **12** | **0.58x** | **1.69x** |
| C by hand, reference | 31 | 0.36x | 1.00x |

On the 12 kernels all three tiers ran, the VM is 101x C#, the IL tier 14.9x and native C 0.58x. Between the
tiers: the VM takes 6.9x the IL tier's time (geometric mean over 28 kernels, from 1.4x on `slices` to 887x on
`refs`), and the IL tier 25.5x native C's (over 12, from 0.89x on `calls` to 299x on `step`).

What the suite shows that the seven tuned kernels could not:

1. **Native C covers 12 of 31 kernels**, and where it runs it is level with hand-written C on scalars and on
   flat records — `integer` 1.02x the C reference, `float` 1.01x, `units` 0.96x, `calls` 1.11x, `state` 0.90x,
   `record` 0.77x, `step` 0.77x. The 19 refusals, by code: `FLETC1501` (no representation) on 12 — function
   values, `ref`, class and struct types, enums, `Result`, `String`, and a `Null` stack slot, which is what
   refuses `sort`, `slices` and `optional` (a `Void` call, an omitted slice step, `Int?`); `FLETC1502` on 3 —
   `CheckRangeStep` (`for … step`) and `CreateMap`; `FLETC1508` on `widths`, the checked `Int64` to `Int32`
   narrowing; and `FLETC1503` on the three string kernels, inherited from the lowering.
2. **Records holding records are cells natively.** `nested` is the one kernel the native backend runs slower
   than C#: 3.25x C# and 30.9x the hand-written C, with 200 997 pool cells per pass — two per iteration, the
   inner `Vec`s. Flat records are virtual and land below C; a record with a record field is not.
3. **The IL tier refuses every string kernel**, with `FLETIL1317`: a native property or method on a statically
   typed `String` (`.length`, `.trim()`) wants a dynamic receiver. One gap, and it also blocks the native
   backend, which lowers through the same path.
4. **The IL tier allocates more than the interpreter on objects and closures**: `methods` 448 bytes an
   iteration against the VM's 48, `dispatch` 200 against 48, `structs` 2 384 against 1 160, `closures` 1 496
   against 552. On those kernels the VM takes only 1.7–4.3x the IL tier's time, against 42–887x on the other
   scalar kernels — what the IL tier buys is almost all on code that does not allocate.
5. **Units are not scalars on the IL tier.** `units` (`Duration`, `Angle`) is 19.8x C# on IL where plain
   `Float` arithmetic (`float`) is 1.15x: the dimensional values travel as dynamic values. Native C erases them
   and is level with C.
6. **Froglet's exceptions are cheap next to .NET's.** On `exceptions`, which throws once in fifty calls, the
   IL tier is 1.32x C# and the VM 4.85x — the smallest VM ratio in the suite — because a C# throw costs about
   4 µs. `setjmp`/`longjmp` C costs about what the VM does; error codes are about 250x cheaper than either.
7. **Idiomatic C is not always the floor.** C# beats `snprintf`-based C on `strings` (C 2.34x C#) and
   `string-build` (2.62x), and the runtime-shaped C — heap strings, heap environments — sits at 2.06x C# overall:
   the representation, not the language, is what costs.

Two defects were found on the way. One was in the measurement: C# was measured on tier-0 code until the 250 ms
first warm-up recorded in the methodology above. The other was in the IL tier, for any host: the context the
generated code calls back into held its class methods and function values only weakly, so a host keeping just
the delegate lost them at the next collection and failed with `FLET2404` or `FLET2028` — the suite's own
collection between columns provoked it on every object and closure kernel. The run above was taken with the
compiled function held alive as a workaround. The bug was fixed afterwards in `dea9ee5a`: the method table
now belongs to the context lease, which the generated type holds, so it lives as long as the code can be
called and no longer, and the suite now keeps only the delegate.

### Sum types and errors natively, 2026-11-21

```
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel enums,optional,result,exceptions,sort
```

All five kernels were refused natively before this work: `FLETC1501` on `Shape`, on `Null` (twice), on
`Result<Int, String>` and on a `String` constant. Medians over three runs, in ms, after the native strings
landed (lilyframe/main 164e3739):

| Kernel | C# | Native C | C by hand | vs hand C | vs C# |
|---|---|---|---|---|---|
| `enums` | 0.800 | **0.123** | 0.158 | **0.78** | 0.15 |
| `optional` | 0.419 | **0.464** | 0.396 | **1.17** | 1.11 |
| `result` | 0.869 | **0.163** | 0.127 | **1.28** | 0.19 |
| `exceptions` | 25.56 | **0.616** | 0.483 (error codes) | **1.28** | 0.024 |
| `sort` | 1.093 | **1.351** | 0.906 | 1.49 | 1.24 |

Zero bytes allocated per iteration on the first four; C# allocates 2.1 MB on `enums`, 3.9 MB on `result` and
1.6 MB on `exceptions`. The `setjmp`/`longjmp` version of the exceptions kernel, by hand, is 126 ms: 200 times the
native figure.

How, each step written by hand in C first and timed against the hand-written kernel:

1. **An enum is a value struct.** One whose payloads are all scalars is `flet_enum_N_value`, a tag and the
   payload fields laid out by payload index, passed and returned by value. clang takes it apart into registers
   the way it does a hand-written tagged union, which is why it comes out *ahead* of the hand C: by hand, 0.12 ms
   with the payload arithmetic still dynamic against 0.15 ms. A `Result` built from a scalar is a precise
   struct — `Ok(Int)` is a `Result<Int, Never>` — converted field by field into the declared instantiation.
   Everything else (a nullable enum, one in an `Any`, a payload holding a record, a `Result` at a join) is a
   boxed cell under its variant's static definition, which shares the record cell's release and equality.
2. **`Int?` is the 16-byte dynamic value it already was.** By hand it was level with the hand-written
   `{bool, int64_t}` struct (0.40 against 0.39 ms), so it got no struct of its own. What the first emission
   lost was in the null test: `x == null` went through `froglet_equals`; it is now a kind test. A check of a
   call's result against the callee's own return type is no longer repeated, now that the callee enforces
   its return contract between two dynamic values (FLET2006), which it did not before.
3. **Exceptions travel in the status.** A failure inside a `try` body jumps to a landing pad of its own
   instead of the epilogue: an uncatchable failure (out of memory, a kind mismatch) still goes to the
   epilogue, the loops being left settle what they deferred, and records the handler reads that are still
   taken apart into C variables are put back into cells. Every frame's epilogue still releases what it holds,
   which `longjmp` skips. The interpreter's caught-error stack is reproduced exactly, and kept only when a
   bare rethrow that can run exists in the module: keeping it was a third of the distance to the hand C.

`sort` is over 1.3x for a reason outside sum types: it was refused only for its `Void` call, and the
remaining gap is the four list bounds checks per inner iteration of `partition`, which the hand C does not
make. Without them the same emitted C measures 1.07 ms, 1.17x. They are not provably redundant —
`partition` reads `values[high]` but never `values[low]`, so a negative `low` must fail inside the loop as it
does in the interpreter — and removing them is loop versioning in `CLoopFacts`, not a change of representation.

`result` came last, once the native `String` existed, and in three steps from 2.38 ms:

1. **A String payload held by value, where it is a literal.** As cells, every `Result<Int, String>` was an
   allocation — three an iteration, 2.38 ms. A string literal is a static cell that is never freed, so a
   value struct can hold one with no count, as the hand-written C holds its `const char *`. The module is
   tested on its bytecode: if every String it ever puts into an enum payload is a literal or a payload taken
   out of another enum, every String in every enum payload is a literal, and those enums are value structs.
   A module that builds one at runtime (`Err("bad " + str(n))`) keeps them as counted cells. 0.40 ms.
2. **`froglet_assign` inlined again.** With strings and maps among the reference kinds, clang stopped
   inlining it, so every store of a dynamic value was a call taking a local's address. That had quietly
   doubled `optional` too (0.47 to 0.96 ms) when the strings merged. Marked always-inline, with
   `froglet_check_accepts`: 0.19 ms, and `optional` back where it was.
3. **The payload read after a variant test names its field**, and a String payload is lent rather than
   counted, so the `?` rewrap checks nothing it already knows. 0.163 ms.

The native timings of `result` are bimodal across processes on this machine (0.163 ms, or occasionally
0.475 ms for a whole run, while the hand-written C stays at 0.127 ms); the figure is the steady one, which
every run of the suite above reproduced.

**Later the same day, on lilyframe/main after the strings, VM-speed and Error work** (medians over three
runs, the machine in a slower state than above, so read the ratios):

| Kernel | C# | Native C | C by hand | vs hand C |
|---|---|---|---|---|
| `enums` | 1.004 | **0.154** | 0.196 | **0.79** |
| `optional` | 0.534 | **0.578** | 0.493 | **1.17** |
| `result` | 1.055 | **0.203** | 0.158 | **1.28** |
| `exceptions` | 32.65 | **0.768** | 0.611 (error codes) | **1.26** |
| `sort` | 1.366 | **1.420** | 1.132 | **1.25** |

- `sort` came under 1.3x without proving a single index in range. A swap checks `j` three times and `i` twice
  with nothing in between that could change either: a check that passed is now reused within straight-line
  code, for a steady list in a calm loop indexed by a local (`CFunctionEmitter.ListChecks.cs`). The remaining
  checks test the in-bounds index inline, hinted likely, before the runtime's helper. Neither alone sufficed
  (1.32x, 1.35x); together 1.47x became 1.25x.
- `enums` at 1.58x in the merged suite report was the machine, not the code: across twenty processes each, the
  native binary and the hand-written C alike land in a mode about 2.4x slower in a few of them — 4 of 20 and
  6 of 20 here — and that report's native column met it in two runs of three while its hand-C column met it in
  none. In the same mode the native kernel is 0.79x hand C, as before the merges.
- Boxing an Error and reading its message cost the exceptions kernel 1.26x → 1.53x for bookkeeping only those
  two features read; a unit now keeps it only when one of its functions reads a message or boxes an Error.

Found along the way, and fixed with a test each: a `Jump` into a label whose top slot the lowering widened
to `Any` did not box the value it carried (a `match` with an `Int` arm and an `Any` arm read the wrong
slot); a nullable record contract (`Vec?`) refused null; return and parameter contracts between two dynamic
values were not checked; a jump the lowering proved unreachable still produced a label. Three findings about
the other tiers, not changed here: a `break` out of a `try` body leaves the interpreter's handler installed
until the function returns (the IL tier leaves the region, so the two disagree; native refuses it,
`FLETC1511`); the interpreter does not pop its caught-error stack on a `return` from a catch, so a later bare
`throw` can rethrow a stale error (native reproduces it); and the IL tier rethrows `throw "text"` as the
string itself, where the interpreter makes an Error with FLET4000, so the IL's `catch (Error)` misses it.

### Map layouts: the compact Swiss-probed table, 2026-11-20

`dotnet run -c Release --project Tools/FrogletBenchmarks -- structures [sizes]` measures the runtime's Map at the
data-structure level, on the same keys, against the two layouts it replaced: the Dictionary plus key List that
shipped until c0d91a28, and the Dictionary plus tombstoned entry array of 2a4748db (both reproduced in
`Structures/ReferenceMaps.cs`). The new layout is CPython's compact dict (dense entries in insertion order, each with
its hash) indexed by a Swiss table: one control byte per slot holding seven bits of the hash, sixteen bytes compared
at once with `Vector128`.

Bytes are retained bytes per entry at 100 000 entries, keys excluded; they are exact and identical across runs.
Times are the minimum of fifteen samples, at load averages of 60 to 80, two runs each; the range is the two runs.

| 100 000 keys | Layout | insert ns | hit ns | miss ns | iterate ns/key | remove from front ns | bytes/entry |
|---|---|---:|---:|---:|---:|---:|---:|
| Int | Dictionary + key list | 47–65 | 36–38 | 26 | 0.9–1.0 | 55 000–211 000 | 125.3 |
| Int | Dictionary + tombstones | 46–50 | 29–44 | 23–28 | 1.4 | 38–41 | 142.2 |
| Int | compact, Swiss-probed | 41–42 | 38–50 | 23–24 | 1.2–1.4 | 37–38 | **80.0** |
| String | Dictionary + key list | 80–82 | 75–155 | 45–53 | 0.9 | 199 000–218 000 | 125.3 |
| String | Dictionary + tombstones | 59–62 | 68–76 | 44–48 | 1.9–2.0 | 58–66 | 142.2 |
| String | compact, Swiss-probed | 42–55 | 64–67 | 34 | 1.5–1.7 | 50 | **80.0** |

What it bought: 36% fewer bytes per entry than the original layout and 44% fewer than the tombstoned one, removal
in constant time instead of a shift of the whole key list (four orders of magnitude at this size), and inserts and
misses at least level with both. What it cost: iteration walks 56-byte entries instead of a 24-byte key list, so it
is 0.3 to 0.8 ns slower per key, still far below the interpreter's own cost per loop iteration. Hits are level within
the noise. At 1 000 entries the per-entry bytes are dominated by the fixed arrays and move between runs, so they are
not quoted. The timings say nothing beyond this machine and this load; the byte column is the one to compare against.

### Sorted map layouts: a B+tree against a red-black tree, 2026-11-21

`dotnet run -c Release --project Tools/FrogletBenchmarks -- structures sorted [sizes]` measures the B+tree behind
SortedMap and SortedSet at four node widths against .NET's `SortedDictionary`, the red-black tree a B-tree is chosen
over, on the same keys. Integer keys arrive scrambled; String keys (`entity-0000000`…) arrive in ascending order.
100 000 keys, minimum of fifteen samples, load average 14 to 25, two runs; ranges are the two runs.

| 100 000 keys | Layout | insert ns | hit ns | miss ns | iterate ns/key | remove ns | bytes/entry |
|---|---|---:|---:|---:|---:|---:|---:|
| Int | SortedDictionary | 234–241 | 176–190 | 102–105 | 25–46 | 120–122 | 88.0 |
| Int | B+tree, 16 | 233–237 | 183–185 | 158–163 | 3.5–3.7 | 204–205 | 85.8 |
| Int | B+tree, 32 | 231 | 157–174 | 162–163 | 3.2–3.3 | 203–206 | 72.9 |
| Int | **B+tree, 64** | 214–240 | **145–148** | 147–165 | **2.8–2.9** | 214–252 | **67.1** |
| Int | B+tree, 128 | 254–264 | 149–155 | 151–161 | 2.8–2.9 | 246–268 | 65.1 |
| String | SortedDictionary | 470–472 | 334–371 | 202–208 | 15.4 | 249–251 | 88.0 |
| String | B+tree, 16 | 205–213 | 367–388 | 130–138 | 2.9–3.0 | 244–249 | 63.8 |
| String | B+tree, 32 | 176–180 | 337–339 | 126 | 2.6–2.7 | 245–253 | 55.4 |
| String | **B+tree, 64** | **163–164** | 324–344 | 115–124 | 2.7 | 246–252 | **51.6** |
| String | B+tree, 128 | 161–174 | 326–332 | 113–115 | 2.7–2.8 | 298–308 | 49.9 |

The byte column was re-measured after the reading was corrected (see the next section): the first run counted the free
space between small objects and doubled every figure in it, for both trees alike, so the ratios never moved.

Width 64 is the one shipped: the fastest hits on numbers, the cheapest iteration (ten times cheaper than following
red-black tree pointers), and 24% to 41% fewer bytes than the red-black tree; 128 saves another 3% of bytes but
starts to lose on removal, which shifts a node's arrays. Where the red-black tree wins is removal and misses on
numbers: it unlinks one node, where the B+tree shifts up to 64 keys and sometimes rebalances.

The String rows include one change found by this measurement. Keys loaded in ascending order used to fill every leaf
to exactly half (about 103 bytes per entry at width 64), because an even split leaves the left half behind for good;
the last leaf now keeps all but one entry when it splits on an append, as SQLite's B-tree does, which halved the bytes
for a sequential load (51.6) without changing scrambled loads.

### What every collection keeps alive per element, and a measuring trap, 2026-11-21

`dotnet run -c Release --project Tools/FrogletBenchmarks -- structures memory` builds each collection with a million
Int elements and reports the bytes it keeps alive per element (the values themselves excluded, growth slack included)
and the bytes allocated while building it. The figures are exact and identical across runs.

| Collection | retained bytes/element | allocated while building |
|---|---:|---:|
| List | 25.2 | 50.3 |
| Map | 69.2 | 138.4 |
| Set | 52.4 | 104.9 |
| Deque | 25.2 | 50.3 |
| PriorityQueue | 41.9 | 83.9 |
| PersistentList, built by `add` | 25.0 | 486.0 |
| PersistentList, built from a List | 25.0 | 50.7 |
| PersistentMap | 71.2 | 1 521.2 |
| SortedSet | 37.3 | 37.3 |
| SortedMap | 68.3 | 68.3 |
| SlotMap | 41.9 | 83.9 |

The array-backed collections retain 24 bytes per value (one `FletValue`) times their growth slack, plus their own
per-entry fields; they allocate about twice what they keep, which is the doubling's discarded arrays. The persistent
collections retain as little as the mutable ones but pay per update: every `add` copies the list's tail, about 486
bytes per element when a list is built one `add` at a time, and every `set` on a map copies its path, about 1.5 KB.
Building a PersistentList from a List (`PersistentList(items)`) costs 50 bytes per element instead.

**The trap.** `GC.GetTotalMemory(true)` counts the free space between surviving small objects as in use. For anything
made of one large array the difference is invisible, but for a structure of many small arrays (a tree, a trie) it
doubled the figure: the B+tree's first table said 134.5 bytes per entry. The probe now reads the heap size less its
fragmentation after compacting collections, and checks itself with a calibration row: the same values split into bare
32-element arrays, which allocate nothing but their result and read 25.0 retained and 25.0 allocated.

### The other collections natively, 2026-11-21

```
dotnet run -c Release --project Tools/FrogletBenchmarks -- --kernel deque,priority-queue,set-int,sorted-map,persistent-list,persistent-map,slot-map,map-int,map-string --runs 5
```

Seven kernels added with the native Set, Deque, PriorityQueue, SortedSet/SortedMap, PersistentList/PersistentMap and
SlotMap, each with a hand-written C counterpart of the same data structure specialised to `int64_t` (a ring buffer, a
binary heap, an open-addressing set, a treap, a refcounted 32-way trie, a HAMT, a slot map) and an idiomatic C#
one. Medians over five runs, in ms, on lf/native-collections:

| Kernel | C# | Native C | C by hand | vs hand C |
|---|---|---|---|---|
| `deque` | 1.46 | **0.926** | 0.728 | **1.27** |
| `priority-queue` | 10.31 | **4.97** | 5.77 | **0.86** |
| `set-int` | 1.62 | **1.34** | 0.903 | 1.48 |
| `sorted-map` | 29.22 | **8.62** | 14.75 | **0.58** |
| `persistent-list` | 38.62 | **25.68** | 20.93 | **1.23** |
| `persistent-map` | 57.58 | **43.77** | 39.07 | **1.12** |
| `slot-map` | 2.86 | **1.23** | 0.833 | 1.48 |
| `map-int` | 1.27 | **0.286** | 0.310 (idiomatic), 0.238 (optimised) | **0.92** |
| `map-string` | 5.09 | **4.86** | 9.32 | **0.52** |

The native SortedMap's B+tree beats the hand-written treap: a lookup is two binary searches in contiguous nodes where
the treap chases a dozen pointers. The persistent collections pay what a hand-written persistent structure pays —
a copied path per update — plus the generic element size the runtime reads from its definition.

The map table the Set shares with Map got three changes, measured on `set-int` and `map-int`: an insertion probes once
(the probe that misses remembers the first free slot, and is reused when no room had to be made); an Int removal
probes once; and a removed slot whose successor is empty becomes empty itself, with the markers just before it, so a
table that keeps removing and adding stops walking markers. The entry clear is always inlined. `map-int` went from
1.31x to 0.92x of its idiomatic hand C; `set-int` from 1.58x to 1.48x.

Two kernels are over 1.3x, and what was measured:

- **`set-int`, 1.48x.** Without its removals it runs at 1.12x. The cost is the insertion-ordered compact table under
  churn: compaction is 15% of the native time (0.21 of 1.39 ms, eleven compactions of an 8 192-entry table), and the
  footprint is 192 KB (16-byte entries and a 4-byte index twice their number) against the hand-written set's 72 KB,
  which has no order to keep and deletes by backward shift. Order is observable — iteration and display — so the
  table keeps it; renumbering the index in one pass instead of rebuilding it did not help. A Set layout without the
  stored hash for Int keys, or an ordered open-addressing table with links, are the candidates.
- **`slot-map`, 1.48x.** Neither the kernel's List of handles (growing it by hand changes 1.45x to 1.42x), nor the
  List's version bump, nor the second resolve of `contains` followed by an indexed read accounts for it; giving the
  hand-written slot map a heap cell, to test aliasing, made it faster rather than slower. Not found yet.
