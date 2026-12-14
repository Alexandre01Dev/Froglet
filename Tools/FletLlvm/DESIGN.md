# FletLlvm: an LLVM IR backend for Froglet

FletLlvm turns Froglet bytecode (`.fletbc`) into LLVM IR text (`.ll`), which `clang` or `llc` turn into native code,
as Rust, Swift and Zig do. It is written in Froglet. This document is the plan; the code in this folder is its first
step, a walking skeleton that compiles the scalar subset and matches the virtual machine on every kernel it accepts.

## Where it sits

| Backend | Written in | Input | Output | Role |
|---|---|---|---|---|
| Virtual machine (C#, FletVm) | C#, Froglet | bytecode | — | runs every program; the reference |
| IL tier | C# (`Froglet/Compilation/Il`) | bytecode | .NET IL | frozen |
| C backend | C# (`Froglet/Compilation/C`) | bytecode + `FletLoweredModule` | C, then clang/gcc | native builds today (`frog run --native`, `frog build --lib`) |
| FletVm native tier | C# (`frog tier`) | bytecode | one C library per module | hot functions of FletVm |
| **FletLlvm** | **Froglet** | **bytecode** | **LLVM IR** | **release builds, later** |

The C backend stays the way to build natively for now. LLVM IR is the path for release builds: LLVM's optimiser
sees the program directly rather than through C, there is no C text to parse (the C backend's Tadpole build spends
about 12 minutes in clang -O2), and IR can say things C cannot (overflow intrinsics, branch weights, vector types,
precise aliasing, debug locations). The hot-reload and tier side wants something else: compile time in
milliseconds, which LLVM does not give. See "The JIT side" below.

## Why Froglet, and why bytecode

- The IL backend is frozen and the rest of the compiler is C#. A backend in Froglet is one more step of
  self-hosting (Tools/FletSelfHost, Tools/FletVm): once built natively it needs no .NET.
  `frog run --native` builds FletLlvm itself with the C backend in about 11 s, and that binary writes the same IR,
  byte for byte, as FletLlvm run on the virtual machine.
- Bytecode is the one input every backend already shares: the precompiled packages decision (SPEC.md, 2026-12-12)
  links libraries at the bytecode level "so that every backend stays on one bytecode", and format 1.2 carries the
  declared local types (section `0x83`) for exactly this kind of reader.
- Textual IR needs no library: no LLVM C API binding, no new dependency. Clang is already required by the C
  backend. The text format changes slowly; the IR this emits uses opaque pointers (LLVM 15 and later). Bitcode can
  come later if parsing the text ever shows up in a profile.

## Pipeline

```
frog build --bytecode app.flet           -> app.fletbc
FletLlvm (FLETLLVM_FILE, FLETLLVM_OUT)   -> app.ll
clang -O2 app.ll runtime/fletllvm-rt.c   -> app(.exe)        (or llc -O2 -filetype=obj, then link)
```

Inside FletLlvm:

1. `Bytecode/Module.flet` reads the sections it needs (strings, natives, constants, code, globals, functions,
   declared local types) and skips the others by their length. Float constants are kept as their eight bytes, written
   as LLVM's exact hex form (`0x3FE0000000000000`): no decimal round trip, -0.0 and NaN payloads survive.
2. `Ir/Analysis.flet` gives every stack slot and local a static type by abstract interpretation of the stack machine
   (the verifier guarantees one depth per instruction). A local without a declared type takes the type of its
   first store, a global the type of its StoreGlobal, an undeclared result the type of its Return; when one of
   these changes, the module is analysed again until nothing changes. Only functions reachable from the top-level
   code and `main` are compiled.
3. `Ir/Emitter.flet` writes the IR.

## Types

The skeleton's subset: `Int` is `i64`, `Float` is `double`, `Bool` is `i1`, and `null` exists only as what a
function without a result returns or what `print` leaves (only `Pop` and `Return` take it). An `Int` stored where a
`Float` is declared is converted (`sitofp`); any other mix at a join or a store is refused, with the function and
the instruction. Everything else (String, objects, lists, records, closures, enums, try) is refused by the
instruction that needs it, and one refused function refuses the program, as the C backend does: a function split
between native code and an interpreter needs both to agree on every live value at the boundary.

## Code generation

The IR is written the way clang writes it at -O0, and LLVM does the rest:

- Every local is an `alloca` in the entry block; parameters are stored into theirs.
- Inside a basic block the operand stack is a compile-time list of SSA operands, so `a * x + b` is three SSA
  instructions with no memory traffic.
- A value still on the stack when control leaves a block (`a && b`, `if` expressions, `match` arms) is stored into
  a spill slot per depth and type, `%s<depth>.<type>`, and reloaded where the next block starts.
- mem2reg and SROA turn all of it into SSA registers: at -O2 the spring kernel's loop is thirteen floating-point
  instructions and four phis, its counter's overflow check removed (`add nuw nsw`).

## Semantics kept

The virtual machine is the reference; `scripts/run-kernels.sh` compares outputs and failure codes with it.

| Operation | Virtual machine | FletLlvm |
|---|---|---|
| Int `+ - *` | checked, FLET2003 | `nsw` for proven-safe operands, otherwise `llvm.s{add,sub,mul}.with.overflow.i64` and a cold branch to `fail.1` |
| Int `/ %` | FLET2002 on 0, FLET2003 on MIN / -1 | explicit tests, skipped for a literal divisor that cannot trigger them |
| Int negation | FLET2003 on MIN | explicit test |
| Float `/ %` by 0 | FLET2002 | `fcmp oeq 0.0` test, then `fdiv`/`frem` |
| Range step 0 | FLET2505 | `CheckRangeStep` test |
| Float printing | shortest text that round-trips | shortest of `%.15g`, `%.16g`, `%.17g` that round-trips |

Failure branches carry branch weights (`!prof`), so LLVM lays them out of the hot path.

Two known differences, listed so they are decided rather than found:

- The virtual machine compares two Ints of magnitude 2^53 or more as Floats; FletLlvm compares them as integers.
- Float `==` is `double.Equals` on the C# machine (NaN equals NaN) and IEEE natively (Tools/FletVm/GAPS.md §9).

## ABI

A compiled function takes its arguments, then a `FrogletStatus *` (`{const char *code; const char *message;}`, the
layout of `Froglet/Native/froglet-rt.h`), exactly as the C backend's functions do. A failure fills the status and
returns a zero; each caller loads `status->code` after a call and leaves through `fail.out` when it is set.
Keeping the C backend's convention means code from both backends can call each other once they share a runtime.

It has a cost the C backend's comments already measured: the load after each call is memory any store may alias.
When the IR gets the heap, two cheaper conventions are worth measuring: returning `{T, i1}` (the error in a
register), or a thread-local status with `nounwind` callees. That choice is the first one to make before records
(see Next steps), because it is part of every signature.

## Results of the skeleton (2026-12-12, Windows, clang 23.1.7, -O2)

`scripts/run-kernels.sh`: 8 of 8 kernels identical to the virtual machine, output and failure code: `fib`,
`collatz`, `mixed-scalars`, `overflow` (FLET2003), `divide-by-zero` (FLET2002), and the suite's `calls`,
`control` and `float` kernels in the bench's form (Tools/FletVm/bench/prepare.sh).

A first look against `frog run --native` (the C backend) on the same sources, 300 000 iterations, best of 5,
alternated: `calls` 841–884 ms against 973–1102 ms; `float` and `control` take 55–67 ms on both, which is mostly
starting a process. One machine, three kernels: an indication, not a benchmark.

## Next steps

In order; each ends with the kernels still identical to the virtual machine.

1. **Wire it into frog.** `frog build --llvm` (FrogCli, not the frozen IL backend) runs FletLlvm, then clang;
   a parity row in `BackendParityMatrixTests` (`FROGLET_PARITY_BACKENDS=llvm`), and the run of
   `scripts/run-kernels.sh` in a suite of `.work/suites.json`. Top-level locals, which the skeleton refuses.
2. **Choose the error convention** (ABI above), measured on `calls` and a kernel that calls in a loop.
3. **Link the C runtime.** Compile `froglet-rt.h`'s runtime as one translation unit (or to bitcode, for LTO with
   the program) and call it for strings, lists and maps: `FrogletValue`, reference counts and the collector stay
   the C backend's, so the two backends keep one memory model.
4. **Records and structs as LLVM struct types**, passed by value; the native port's gain the C backend's comments
   count in bytes (24 against .NET's 104 for a two-field record). Then vector types (`<4 x float>`) for the SIMD
   the language does not have yet.
5. **Classes, closures, enums, try regions, async**, in the order the parity matrix lists the C backend's gaps.
6. **Debug information** from the bytecode's spans (`DILocation`), a target triple and data layout, and LTO with
   the runtime's bitcode for release builds.

## Integer ranges

`Ir/Bounds.flet` tracks signed intervals for constants, SSA values and local slots. A comparison can narrow
a local on a single incoming edge. The load, right operand, comparison and branch must be contiguous in one
block. A new block drops earlier local facts, a store replaces its slot's interval, and a join assumes the
full Int64 range. Globals and function results are unknown. A remainder by a positive constant has both
negative and positive bounds.

Addition and subtraction check their extreme endpoints before computing them. Products use all four endpoint
pairs only when both inputs lie within ±3037000499. All other operations keep the overflow path. The kernel
suite checks that safe arithmetic emits plain signed instructions and that a reassignment, a join and a
product just outside the safe interval still raise FLET2003.

## The JIT side

Hybrid mode's LLVM tier (Docs/froglet/hybrid.md, 2026-12-13) uses this emitter at run time after all, off the hot
path: `FLETLLVM_MODE=functions` writes one self-contained module per function of Int, Float and Bool values (its
callees included, `fletllvm_fail` internal and storing its code), between `; fletllvm-function id=K root=@"..."` and
`; fletllvm-end`; a function it refuses gets `; fletllvm-refused id=K <name>: <why>` (globals and printing are refused
there). The hybrid runtime wraps the root in a specialised entry and compiles it with ORC on a background thread, in
about 10 to 30 ms. `FLETLLVM_MODE=library` writes the whole module with an external `fletllvm_aot_<id>` per function
it compiles (`; fletllvm-aot id=K symbol=...`), Bools as `zeroext i1`: `frog run --native --llvm` links it in place of
those functions' C.

What follows was written before that, and still holds for code wanted in microseconds: hot reload and FletVm's tier want code in milliseconds, which LLVM at -O0 does not give and ORC adds megabytes for.
That is Cranelift's place, or a template JIT in FletVm. What carries over from this backend is the analysis, not the
emitter: `Ir/Analysis.flet` produces typed blocks with explicit spills, which is what a Cranelift `FunctionBuilder`
or a template JIT consumes. So the analysis stays free of LLVM text, and a second emitter can sit beside
`Ir/Emitter.flet`. FletVm's native tier (`frog tier`, SPEC.md 2026-12-12) already chooses the same subset, functions
of Int, Float and Bool, so FletLlvm can also become its code generator once FletVm can load a library built from IR.

## Running it

```bash
# All kernels, compared with the virtual machine (Windows: Visual C++ is found through vswhere):
FROG="dotnet <frog.dll>" bash Tools/FletLlvm/scripts/run-kernels.sh [work folder]

# One program:
frog build --bytecode app.flet -o app.fletbc
cd Tools/FletLlvm && FLETLLVM_FILE=../../app.fletbc FLETLLVM_OUT=../../app.ll frog run main.flet
clang -O2 app.ll Tools/FletLlvm/runtime/fletllvm-rt.c -o app
```

`FLETLLVM_DUMP=1` prints the bytecode as FletLlvm reads it. `frog run --native main.flet` builds FletLlvm itself
natively. A refusal prints `#fletllvm-error FLETLLVM1001: <function>, instruction <ip>: <why>`.
