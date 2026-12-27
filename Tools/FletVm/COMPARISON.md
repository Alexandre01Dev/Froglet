# FletVm against the C# virtual machine

Where the port of the bytecode virtual machine to Froglet (Tools/FletVm) stands against the C# machine it ports
(Froglet/Runtime/FletVirtualMachine*.cs). Measured on 2026-12-06, branch `feat/fletvm-complete`.

## Opcodes

The format is the `.fletbc` of `feat/caps-fletmod` (version 1.0); FletVm reads every section of it.

| Opcodes | Count | Status |
|---|---|---|
| 0–7, 9–73, 75–81 (loads and stores, references, arithmetic, comparisons, jumps, calls, objects, lists, maps, slices, iteration including `for (key, value in map)`, try/catch, closures, enums, records, all 8 collections, futures/async, casts) | 80 | run as in C# |
| 8 CreateNativePropertyReference, 74 CallExtern | 2 | refused with FLETVM01, naming the opcode |

Natives and members: `print`, `str`, `typeOf`, `len`, `Int`, `Float`, `String`, `toUtf8`, `fromUtf8`, `range`, `min`, `max`, `clamp`, `panic`,
`assert`; String (12 members incl. `utf8Length`), Int/Float (`toFixed`), List (12 incl. `sort`, `resize`, `truncate`), Map (6),
Set (5), Deque (8), PriorityQueue (5), SlotMap (8), PersistentList (6), PersistentMap (5), SortedSet (10), SortedMap (11),
Future (3), Error (3), `std.now`, `std.sleep`, `std.math` and `std.memory`.
Unsupported host functions such as `std.Worker` are refused with FLETVM02 when the module is loaded, before any
instruction runs. Refusals are the machine's: no `catch` and no `on runtime.error` handler of the program sees them.

### Memory in a native standalone VM

`main.flet` supplies `StandaloneMemory` to both the normal and timed
drivers. All four `std.memory` calls refer to this process's Froglet world.
The interpreter, bytecode, guest objects and their backing arrays all count.
The native collector can reclaim several cells for one guest object.

An embedded runner starts without a memory provider. In this case `collect()`
and `collectFor(us)` return `0`, `bytes()` returns `-1` and `underPressure()`
returns `false`. A file grant never grants memory access. Supply a separate
`StandardFletModule` with its own `memoryHost` only if the VM owns that
memory domain. See [Memory](../../Docs/froglet/memory.md).

Run `bash tests/MemoryHost.sh <native-frog> <scratch>` to check isolated
hosts and `bash tests/StandaloneMemory.sh <native-frog> <scratch>` to test
the native runner and its four calls against a real cyclic program.

`python3 -B ../FrogCliSelfHost/tests/GraphVm.py <native-frog> <scratch> 129`
checks graph results against independent expected values in the native executable
and in FletVm with `FLETVM_TYPED` set to 0, 1 and 2. It also executes the same
bytecode twice in one machine and loads modules translated from two `.fgram`
languages. Native graph elimination happens after the bytecode stage. Matching
results do not establish that FletVm eliminates the same allocations or cycles.

## Parity

`FletVmParityTests` runs 99 Froglet corpus programs plus async/Future and `List.sort`/stdlib parity checks on both tiers against the C# reference VM (200 test cases total), comparing stdout and error codes/messages:

| FletVm running on | Passed | Failed / Skipped | Notes |
|---|---|---|---|
| the C# virtual machine (`FletVmParityTests`) | 100 / 100 | 0 / 0 | 99 corpus programs (incl. `example-workers-move` FLETVM02 parity) + async/sort/stdlib |
| the typed IL tier (`FletVmParityTests`) | 100 / 100 | 0 / 0 | All methods fit within `FLETIL1408` (<= 32,768 bytes IL) |
| natively, `frog run --native` (`clang.exe`, Windows x64) | Builds cleanly (0 C-backend refusals) | 0 | Standalone native binary with zero .NET dependency |

## Speed

A mixed load, `bench/mixed.flet` (30,785,184 VM instructions): recursive `fib(24)`, a sieve to 200,000,
100,000 Map updates on built words, 500 objects stepped 200 times, 200,000 closure calls (`fib 46368 sieve 17984 words 104 particles 124722 closures 2000000`). Windows x64, wall clock, best of 3 runs on compiled `.fletbc`:

| How | Seconds | Against the C# machine |
|---|---|---|
| C# virtual machine (`bench-mixed.fletbc` standalone) | 0.2210 | 1.00× |
| **FletVm native (`clang.exe`, Wave 6 superinstructions)** | **0.0865** | **0.39× (2.55× faster)** |
| FletVm native (Wave 5) | 0.1042 | 0.47× |
| FletVm native (Wave 4) | 0.1119 | 0.51× |
| FletVm native (Wave 3) | 0.1380 | 0.62× |
| FletVm native (Wave 2) | 0.2136 | 0.97× |
| FletVm native (Wave 1) | 0.2385 | 1.08× |
| FletVm native (pre-optimization baseline) | 3.1508 | 14.26× slower |

Wave 6 per-workload sub-benchmarks (Windows x64, best of 3 runs, each including process spawn + `.fletbc` load + `init`):
`fib` `0.0170 s`, `particles` `0.0221 s`, `closures` `0.0245 s`, `words` `0.0267 s`, `sieve` `0.0331 s`.

### The kernel suite

`bench/README.md`: the 30 kernels of `Tools/FrogletBenchmarks/Suite/Kernels` at the suite's iteration counts plus
`mixed.flet`, the same `.fletbc` on both sides, execution alone (median of 5 runs after 2 warm-ups), the agents
machine (Linux x64, gcc). FletVm time / C# machine time, below 1 is faster:

| Step (12/12) | Geometric mean |
|---|---|
| start | 5.39 |
| type plans, superinstruction loop only after a jump, call or return, Floats in it | 3.37 |
| FletMap/FletSet with tombstones and an Int index, as C#'s ordered table | 3.33 |
| plan-checked calls and returns, Result and enum plans, records and enums in place | 3.03 |
| local refs on the stack, refs, CheckType and enum ops inside the superinstruction loop | 2.69 |
| register code translated from the bytecode at load (`Runtime/TypedProgram.flet`), no native tier | about 2.2 |

The register code row comes from an interleaved run against the previous build on a busy machine: 0.81x its time
over 29 kernels (control 0.42, units 0.52, exceptions 0.54, widths 0.57, string-build 0.59, sort 0.60, methods 0.66;
slower: mixed 1.41, dispatch 1.37, closures 1.16, text 1.08). Functions where FastProgram finds a whole loop, a Map
update, an inlined method call or a field multiply-add stay with executeFast, which runs those patterns faster. The
loop alone does not reach the C# machine: what dominates now is the runtime work of objects and collections.

Faster than C#: calls 0.38, mixed 0.26. Slowest: sorted-map 8.9, objects 5.2, priority-queue 5.1, slices 5.0. What
remains is the general loop's generic paths (values boxed to `Any?`, type names read again), the C backend's
checks (bounds, overflow, fuel, reference counting across 17 units that do not inline into each other), and the
collections beside List and Map, which go through the standard module.

## What the port changed in the compiler

Three C backend fixes, each with its tests (CBackendTests.ErrorTexts, CBackendTests.NullableListMembers):

1. A fused concatenation (`"E" + str(n)`) left its left literal as the slot's static string: an Error built from it took
   `"E"` as its code, and a message lost its number. A miscompile, not only a refusal.
2. `Error(code, message)` with a code computed at run time is emitted (froglet_error_of_texts); a computed code the
   runtime keeps for uncatchable failures stops the program with FLET9032.
3. `add`, `length`, `last` and indexed assignment on a `List<T>?` tested against null are emitted behind the virtual
   machine's null-receiver failure.

GAPS.md lists the 17 places where Froglet could not express what the C# does.

## Not done

- Milestone 3: fuel, the allowed host functions, errors as values to the host.
- Milestone 4: a C entry point, a static library and a C test.
- The collections beside List and Map, futures, native properties and extern calls.
