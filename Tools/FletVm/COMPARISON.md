# FletVm against the C# virtual machine

Where the port of the bytecode virtual machine to Froglet (Tools/FletVm) stands against the C# machine it ports
(Froglet/Runtime/FletVirtualMachine*.cs). Measured on 2026-12-06, branch `feat/froglet-vm-in-froglet`.

## Opcodes

The format is the `.fletbc` of `feat/caps-fletmod` (version 1.0); FletVm reads every section of it.

| Opcodes | Count | Status |
|---|---|---|
| 0–7, 9–73, 80 (loads and stores, references, arithmetic, comparisons, jumps, calls, objects, lists, maps, slices, iteration, try/catch, closures, enums, records, casts) | 74 | run as in C# |
| 75 CreateCollection | 1 | dispatched; every kind it creates (Set, Deque, PriorityQueue, the persistent and sorted collections, SlotMap) is refused with FLETVM03 |
| 8 CreateNativePropertyReference, 74 CallExtern, 76–79 the futures | 6 | refused with FLETVM01, naming the opcode |

Natives and members: `print`, `str`, `typeOf`, `len`, `Int`, `Float`, `String`, `range`, `min`, `max`, `clamp`, `panic`,
`assert`; String (11 members), List (9), Map (6), Error (3). A native the module names and this machine lacks
(`std.Worker`, `utf8Length`, `toFixed`, `resize`...) is refused with FLETVM02 when the module is loaded, before any
instruction runs. Refusals are the machine's: no `catch` and no `on runtime.error` handler of the program sees them.

## Parity

Every program of Tests/Froglet.Corpus (98) is compiled, written as `.fletbc` and run by the C# machine; FletVm runs the
same file and must print the same lines and end with the same error code and message.

| FletVm running on | Identical | Refused as listed | Different |
|---|---|---|---|
| the C# virtual machine (FletVmParityTests) | 85 | 13 | 0 |
| the typed IL tier (FletVmParityTests) | 85 | 13 | 0 |
| natively, `frog run --native` (clang 19, Linux x64) | 82 of 95 single-file programs | 13 | 0 |

The 13 refusals: 12 programs that build the collections FletVm does not have (FLETVM03) and one that starts a Worker
(FLETVM02). What each printed before its refusal matches the C# machine (checked on the C# machine and IL). The three
multi-file programs of the corpus were not run natively (the native check reads single-file dumps).

## Speed

A mixed load, `bench/mixed.flet`: recursive `fib(24)`, a sieve to 200,000,
100,000 Map updates on built words, 500 objects stepped 200 times, 200,000 closure calls. Agents VM (Linux x64), wall
clock, best of 2–3 runs.

| How | Seconds | Against the C# machine |
|---|---|---|
| C# virtual machine, `frog run --vm bench/mixed.flet` | 0.60 (0.38 without the CLI's 0.22 s start) | 1 |
| typed IL tier, `frog run --il bench/mixed.flet` | 0.53 | ≈ 1.2× faster |
| the program compiled natively, `frog run --native` | 0.42 (cached build) | – |
| **FletVm native** on its `.fletbc` | **2.47** | ≈ 6.5× slower |
| FletVm on the typed IL tier | 13.8 | ≈ 36× slower |
| FletVm on the C# virtual machine | over 60 (stopped) | over 150× slower |

The whole corpus (95 files) runs natively in 0.37 s.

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
