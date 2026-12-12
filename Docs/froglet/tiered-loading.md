# Tiered loading: load Froglet code at run time, then move hot functions to IL or native code

A running program or game host can load Froglet code while it runs — a mod, for example. The code starts at once on
the virtual machine. Its hot functions are then recompiled in the background and swapped in at their next call: to
IL under a .NET host, to native code built by the C backend elsewhere. Nothing here writes machine code: each tier
above the VM is one of Froglet's own backends.

The implementation is `Froglet/Tiering/` (`FletTieredModule`, `FletTierEligibility`, `FletIlTier`, `FletNativeTier`)
and the VM's call redirect, `Froglet/Runtime/FletVirtualMachine.Tiering.cs`. The tests are
`Tests/Froglet.Tests/TieredLoadingTests.cs`.

```csharp
using FletTieredModule mod = new(module, host, new FletTieringOptions { CallThreshold = 1000 });
mod.Initialize();                                    // top-level code, on the VM
FletExecutionResult r = mod.InvokeFunction("onTick", [FletValue.FromFloat(dt)]);
mod.Describe("score");                               // { Tier = Il, CallCount = 1000, ... }
mod.Dispose();                                       // unload: VM gone, IL collectible, native libraries freed
```

## What exists, and what the design reuses

| Piece | Where | What tiering uses |
|---|---|---|
| The VM | `Froglet/Runtime/FletVirtualMachine*.cs` | Every direct call (`CallFlet`) goes through `EnterFunction`, or through the fast path's `EnterCall` for a callee whose metadata was checked once (`FastFunction.IsSimpleCall`). Host calls go through `InvokeFunction`. |
| The IL tier | `Froglet/Compilation/Il` | `FletIlCompiler.CompileFunction(name)` compiles one function and everything it reaches into a `RunAndCollect` dynamic assembly. The generated type holds its context lease, so the assembly is collected once nothing can call it (`IlLifetimeTests`). The Safe budget mode charges function entries and loop back edges. |
| The C backend | `Froglet/Compilation/C`, `Froglet/Native/froglet-rt.*` | `FletCCompiler.CompileFunction(id)` emits the unit of one function and its callees, with the entry `T f(args..., FrogletStatus *)`. `frog build --lib` shows how to make one translation unit with CCMEL private (`FROGLET_RT_PRIVATE`). `-DFROGLET_FUEL` charges what the IL tier's Safe mode charges. `frog run --native` caches binaries under `~/.frog/cache/native/<hash>/`. |
| Hosting | `Froglet/Hosting` | A host compiles a module and runs it on a `FletVirtualMachine`; nothing per function existed that could be redirected. |

There was no per-function slot. The VM gets one hook, the **call redirect** (`IFletCallRedirect`), asked in
`EnterFunction` after the arguments were checked and before the frame is pushed. The functions it watches lose
`IsSimpleCall`, so the fast path hands their calls to `EnterFunction`. A VM without a redirect runs exactly as
before.

## Call counting

- **Where.** In the redirect, once per call of a watched function: calls from bytecode (`CallFlet`, through
  `EnterFunction`) and calls from the host (`FletTieredModule.InvokeFunction`). Calls through a function value are not
  counted and stay on the VM in version 1 (their closure may carry cells).
- **Threshold.** `FletTieringOptions.CallThreshold`, 1000 by default. The call that reaches it queues the compilation on
  the thread pool (`CompileInBackground`; tests compile synchronously). The VM keeps running the function meanwhile.
  Once the code is published, counting stops: the counter says how many calls the VM ran.
- **Only candidates are watched.** A function that cannot move is never redirected, and keeps the fast path.

## Function-by-function replacement

- Each function has a slot. A finished compilation writes its code into the slot (`Volatile.Write`). The next call reads
  the slot on the VM's thread and runs the compiled code. That is the swap: at a call boundary, one function at a time.
- **No on-stack replacement.** A frame already running on the VM finishes there; a loop inside one long call is never
  moved mid-way.
- A compiled function calls its callees inside its own unit: the IL tier and the C backend compile the root with
  everything it reaches. A VM function calling it, or the host, goes through the slot.
- A compilation that fails (the backend declines, no C compiler, the compiler rejects the unit) marks the function
  refused, with the reason in `FletTierState.Reason`. It stays on the VM and is never retried.
- `FletTierTarget`: `Auto` (IL when the process can generate it, else native), `Il`, `Native`, `None`.

## Values across tiers

Version 1 moves **pure scalar functions** only (`FletTierEligibility`):

- parameters and result `Int`, `Float`, `Bool`, plus `String` on the IL tier; `Void` as a result;
- the body, and the body of every function it calls, uses only locals, constants of those kinds, arithmetic,
  comparisons, jumps, direct calls, type checks and casts.

So a value crosses as a scalar, with no shared heap:

- **IL**: `FletValue` to the CLR type (`long`, `double`, `bool`, `string`) and back, through
  `FletIlCompiledFunction.InvokeFletValues`.
- **Native**: one exported entry with a uniform ABI, whatever the signature. A host calls every tiered function through
  one unmanaged function-pointer type:

  ```c
  typedef union FletTierValue { int64_t i; double f; } FletTierValue;   /* Bool is i = 0 or 1 */
  int32_t flet_tier_call(const FletTierValue *args, FletTierValue *result, int64_t fuel,
                         int64_t *spent, const char **code, const char **message);
  void flet_tier_release(void);                                          /* before dlclose */
  ```

- An argument of another kind than the declared one (an `Int` the VM let through to a `Float` parameter) is not
  converted. That call stays on the VM, which keeps computing with what it was given.

**Failure goes back to the VM.** Compiled code that fails in any way — a runtime error (`FLET2002`, `FLET2003`), the
budget, the stack, a value that does not convert — has changed nothing the program can see, because the function is
pure. The redirect declines, and the VM runs the call again and reports its own error, with its own code, message and
span. Results are the VM's by construction whenever compiled code does not succeed. The tests check that they are the
same when it does.

**The budget.** The VM's instruction budget stays the authority. Compiled code runs under what is left of it: the IL
tier with `FletIlBudgetMode.Safe`, the native tier built with `-DFROGLET_FUEL` (they charge the same, see
`Docs/froglet/memory.md`). What it charged is added to the VM's count. Safe counting charges less than the VM's
per-instruction count, so a program close to its limit may get further tiered than on the VM. When compiled code runs
out, the VM runs the call again and fails with its own `FLET5001`.

## Unloading

`FletTieredModule.Dispose` waits for running compilations, disposes the VM, and empties every slot.

- **IL**: the code lives in its own collectible assembly (`AssemblyBuilderAccess.RunAndCollect`). Dropping the slot
  drops the last reference, and the collector reclaims the assembly. This is the reflection-emit form of a collectible
  `AssemblyLoadContext`. A later IL tier that loads assemblies compiled to disk would load them into a collectible
  `AssemblyLoadContext` per mod and `Unload()` it. Test: `Il_UnloadingTheModule_LetsTheCollectibleAssemblyGo`
  (a weak reference to the generated type dies).
- **Native**: `flet_tier_release` drains CCMEL's pool, then `NativeLibrary.Free` (`dlclose` / `FreeLibrary`). Each
  library carries a private copy of CCMEL, so freeing one never touches another. Test:
  `Native_UnloadingTheModule_UnloadsItsLibraries` (the library leaves `/proc/self/maps`, or `GetModuleHandle` returns
  null).
- A compilation that finishes after `Dispose` disposes its own code instead of publishing it.

## What blocks the swap

| Blocker | Version 1 | Later |
|---|---|---|
| **Globals** | The function stays on the VM. A function compiled alone would read its own copy of the globals: `CompileFunction` lowers without the module's initializer. | Pass the VM's global array to compiled code (IL: a `FletValue[]` field; C: `flet_program_global`-style accessors over a shared table), and treat a function that writes globals as impure (no replay on failure: deoptimise or keep it on the VM). |
| **Closures** | The function stays on the VM if it captures or is captured; calls through function values are not redirected. | Pass the closure's cells (`FletReferenceCell[]`) as a hidden parameter, which the IL tier already does inside a module. |
| **Objects, collections, records** | The function stays on the VM: the IL tier and the C backend have their own representations, and a VM object handed to compiled code would have to be copied or shared. | IL first: IL can work on `FletValue` objects directly (the untyped path). Native needs handles into the VM's heap, or values copied in and out, with value semantics kept. |
| **Natives, externs, `print`** | The function stays on the VM. A native call is an effect, so a failed compiled call could not be replayed. | Allow natives and drop replay-on-failure for such functions: they would report compiled errors, whose spans point at the call site. |
| **Reflection, debugger, traces** | A debugger or a value trace on the VM turns the redirect off: breakpoints, steps and traces are in the bytecode. The VM's stack does not show compiled frames. | Unwind compiled frames into the VM's call stack for error traces. |
| **Mod-sandbox capabilities** | A pure function calls no native, so it needs no capability. Capabilities are checked when the mod is compiled (its `capability` lines) and when natives are bound. Neither changes when code moves. | Once natives are allowed, compiled code reaches them through the same host descriptors. A capability checked per call must also be checked by the compiled call. The budget is already enforced (Safe / fuel). |
| **Recursion (native)** | Refused natively: native frames live on the C stack, and an overflow ends the process. The VM carries deep recursion in a growing array, and the IL tier's budget checks the stack at each entry. | A stack check in the native fuel charge. |
| **Strings (native)** | Refused natively: the uniform ABI carries scalars only. | A `(const char *, size_t)` pair in the union, as `frog build --lib` passes them. |

## Which compiler the process holds

The C# compiler is becoming the bootstrap only: Froglet must stop depending on it. The self-hosted compiler
(`Tools/FletSelfHost`) is meant to take over. So compilation sits behind an interface, and nothing in counting,
swapping, loading or unloading knows which compiler made the code.

```csharp
public interface IFletTierCompiler
{
    FletTier Tier { get; }                                   // Il or Native
    FletTierArtifact? TryCompile(FletTierRequest request, out string? failure);
}
public sealed record FletTierRequest(BytecodeModule Module, FletHost Host, FletTierCandidate Candidate);
public sealed record FletIlTierArtifact(MethodInfo Entry, Action<long>? SetFuel, Func<long>? FuelSpent);
public sealed record FletNativeTierArtifact(string TranslationUnit, IReadOnlyDictionary<string, string> SupportFiles);
```

- **The input is bytecode.** Both compilers produce it, and both VMs (the C# one, and the Froglet VM written in
  Froglet) run it. It is the IR every tier compiler reads, plus the candidate: which function, and how its values
  cross.
- **The output is an artifact, not running code.**
  - An IL artifact is a static method in a *collectible* assembly, whose signature is the CLR form of the candidate's
    kinds, plus two optional hooks for the budget. The loader refuses a method that is not static, is in a
    non-collectible assembly (it could never be unloaded), or has another signature.
  - A native artifact is one C11 translation unit that defines `flet_tier_call` and `flet_tier_release`, with the
    files it includes (CCMEL). The external C compiler, the cache, `dlopen`/`LoadLibrary` and `dlclose`/`FreeLibrary`
    belong to tiered loading.
- **Version 1** puts the C# compiler behind the interface: `FletTierCompilers.Bootstrap(tier)`, that is
  `FletCSharpIlTierCompiler` (`FletIlCompiler.CompileFunction`) and `FletCSharpNativeTierCompiler`
  (`FletCCompiler.CompileFunction` plus the wrapper). `FletTieringOptions.Compiler` takes any other.
  `Il_ACompilerOtherThanTheCSharpOne_IsSwappedAndUnloadedTheSameWay` checks this: a compiler that writes the IL of one
  function with an `ILGenerator` is counted, swapped and unloaded like the bootstrap.

**What the self-hosted compiler must gain to take over.** Today it is a front end only: lexer, parser, dump. It needs:

1. **Typing**: the facts `TypedBytecodeLowerer` establishes today, for a function and its callees — the type of each
   local and stack slot, which calls are direct, which values are scalars. Both emitters start from them.
2. **An emitter**, one of:
   - **C** (the native tier, and the IL tier's fallback): a translation unit with the uniform entry points. CCMEL stays
     as it is: it is C, not C#.
   - **IL**, by one of two paths:
     - **(a) it writes an ECMA-335 assembly itself** (metadata tables, IL bodies, a PE image). The loader loads the
       bytes into a collectible `AssemblyLoadContext` per mod and `Unload()`s it. This needs no C# at all to compile,
       but it is the larger job: metadata and signatures, and the IL encoding itself.
     - **(b) it emits a small IR** — stack operations close to the bytecode, typed — **that a tiny C# loader turns into
       IL** with `ILGenerator` on a `RunAndCollect` `TypeBuilder`, as the hand-written test compiler does. The loader
       is a few hundred lines with no Froglet semantics in it: it maps typed operations to opcodes. All the decisions
       stay in Froglet.

     Path (b) comes first. It reuses the CLR's own encoder and keeps the C# part dumb. Path (a) is what a host
     without `System.Reflection.Emit` would need, and an AOT'd .NET host has no dynamic IL at all; that host takes
     the native tier instead.

Under a C# host, the compiler in the process would be the self-hosted compiler, itself compiled to IL (by the
bootstrap once, then by itself), behind `IFletTierCompiler`. The C# runtime stays either way: `FletValue`, the VM,
and the `StandardFletModule` natives are what compiled code and the VM share. Only the compiler moves.

## The native tier off .NET

Version 1 drives the native tier from a .NET host: the C backend is C#, and the host runs `clang`/`gcc`/`cc`
(`FletTieringOptions.CCompiler`, `FROGLET_CC`, `CC`). The library is cached by hash under
`$FROG_HOME/cache/native-tier/<hash>/` (`~/.frog` by default), beside `frog run --native`'s `native/`. So loading the
same mod again costs no C compiler. Two processes building the same library each build under a name of their own and
move it into place.

### FletVm's native tier

FletVm, the Froglet VM written in Froglet and compiled natively (`Tools/FletVm`), has a native tier of its own, built
on the same C backend. It is wider than version 1's: a function leaves the machine when its arguments and result are
Int, Float or Bool (Void too for the result), and its body, with everything it reaches, touches nothing the machine
shares with the rest of the program (`FletTierEligibility.SharedStateUse`):

- no global, no extern, no future, no display;
- no host function but the pure ones (`std.math.*`, the conversions, `min`/`max`/`clamp`, `len`, `range`, UTF-8,
  `assert`, `panic`; not `print`, the clock or the processor count).

Lists, maps, objects, strings, closures and errors made inside the call are allowed: they live on the library's own
heap and die with the call, since nothing but a scalar comes back. A call that fails natively (a runtime error, the
stack guard) is run again by the machine, which reports its own error; the function is pure, so the failed attempt
changed nothing the program sees.

- **One library per module.** `frog tier <module.fletbc> -o <folder>` (`FletModuleTier.cs`) emits every such function
  and all it calls as one C unit, with one entry per function (ABI 2, below), and builds `tier.dll` / `tier.so` /
  `tier.dylib` with the C compiler. The manifest `tier.txt` is written last: `entry <index> <function id> <kinds>
  <name>` per entry (kinds such as `II>I`), `refused <id> <name>: <reason>` for the rest. A failed build writes
  `tier.failed` instead. Without `-o` the command lists what would move.
- **The runtime, prebuilt.** The library links in the C runtime built once per compiler, flags and runtime text
  (`FletTierRuntime.cs`), under `$FROG_HOME/cache/tier-runtime/<key>/`: `froglet-rt.c` as an object and, with clang,
  `froglet-rt.h` precompiled (`-include-pch`). Each build then compiles only the module's own C. On Windows (clang
  23 for MSVC, 2026-12-12) a three-function module went from 1.05 s to 0.30 s: the runtime header is 527 KB once
  spliced, and `froglet-rt.c` brings `windows.h`. The library still has a runtime of its own (linked statically,
  hidden symbols), but no longer inlines the runtime's out-of-line functions, as `frog run --native` never did. A
  precompiled header the compiler refuses is deleted and made again by the next build; a unit that cannot use the
  prebuilt runtime is built whole, as before, and `tier.prebuilt-failed` says why. `FROGLET_TIER_PREBUILT=0` always
  builds the unit whole.
- **FletVm's own C.** For the functions whose every value is an Int, a Float or a Bool, FletVm writes the C itself
  (`Host/TierEmitter.flet`), without starting frog: an abstract run of the stack code gives each local and each
  stack slot a kind at every instruction, and each instruction becomes a statement on C variables. It covers locals,
  constants, arithmetic, comparisons, equality, jumps, range loops and calls between such functions; anything else
  (a global, an object, a string, a native call) leaves the function, and its callers, to frog. The C does what the
  machine does: checked Int arithmetic, a division by zero that fails, Ints compared as doubles, two NaNs equal. It
  includes no header and calls no function, so a C compiler builds it alone (on Windows, clang links it with lld and
  no C library, so no MSVC environment): `FLETVM_CC`, else `FROGLET_CC`, else clang, gcc or cc on the `PATH`. The build
  writes `tier.txt` only once the library is there, and `tier.self-failed` when the compiler fails. A ten-function
  module (2026-12-12) is native 0.07 to 0.1 s after its build starts on Linux (clang 19) and 0.42 to 0.52 s on Windows
  (clang 23 through `cmd`), against 2.3 s through frog on the same PC.
  `FLETVM_TIER_EMIT` picks the writer: `auto` (the default) uses FletVm's C when it covers every function that may
  leave, else frog's; `self` uses FletVm's C for what it covers; `frog` always asks frog. The library, its ABI and
  its manifest are the same either way.
- **The stack guard.** Every unit guards the C stack: each function entry compares its frame address with a floor the
  library's entry sets 256 KiB below its own frame, and below it fails as above. Recursion is therefore allowed,
  and a recursion deeper than the guard runs on the machine, whose frames live in a growing array.
- **Calling the library.** Froglet's `extern` has no function pointers and starts no process, so a C shim does both:
  `Tools/FletVm/Host/native/fletvm_tier.c`, a native library of FletVm's project (`native fletvm_tier` in its
  `project.pad`). It opens a library and checks its ABI, calls entry *k* with the arguments in an Int array and a
  Float array, and starts `frog tier` in the background at a lower priority.
- **The redirect.** `FletVirtualMachine.callRedirect` (a `FletCallRedirect`) is asked at the top of `enterFunction`
  for every call with a return point. `Host/NativeTier.flet` answers for the functions its library holds: it checks
  each argument's kind, calls the entry, and writes the result where the call's frame would have returned it. A
  bound function has its fast-call flags cleared, so its calls reach `enterFunction`; a function that fails eight
  times gets them back and stays on the machine.
- **When it builds.** The library is cached by the module's bytes, under `FLETVM_TIER_CACHE`, else
  `$FROG_HOME/cache/native-tier`, else `~/.frog/cache/native-tier`, one folder per module (`fletvm-2-<length>-<hash>`).
  `FLETVM_TIER` picks the mode. `auto`, the default, uses a cached library at once; on a miss it starts the build in
  the background and routes the candidates through `enterFunction` meanwhile, looking at the build every 20 ms at
  most (a clock read per call, a system call per look) and at every call from the top level.
  `eager` builds before the program starts. `off` moves nothing. `FLETVM_FROG` is the command that starts frog
  (`frog` by default), and `FLETVM_TIER_VERBOSE=1` writes `#fletvm-tier` lines to the standard error, flushed.
- **Pages reloaded in development.** FletVm's page runners (`PageLogic.flet`, `PageDom.flet`, which FrogLight's
  `--watch` loads once and gives each new `.fletbc`) set up the tier of every page they open with
  `prepareNativeTierForPage`. FrogLight opens each version of a page in a new world, so the handover lives in the
  shim, which lists the builds of the whole process: `fletvm_tier_retire` stops the builds of the pages replaced
  (with the compiler they started: a job object on Windows, a process group elsewhere), whose library is then never
  loaded, and hands the build of the same bytes, when one runs, to the new page's machine. A page runs interpreted at once, and its pure functions move to
  native code at their first call after the build, without a restart; `#fletvm-tier N function(s) native from
  <folder>, <ms> ms after the build started` says when. The library of a replaced page stays loaded, for a listener
  of the old page that might still run. The runners import `fletvm_tier`, which `frog build --lib` copies beside
  them. Measured on a std.dom page (2026-12-12, PC): see LilyFrame's docs/froglight.md, "Hot reload".
- **Limits.** Only a call with no instruction budget leaves the machine; the budget's fuel is not counted natively.
  There is no on-stack replacement: a function already running when its library arrives finishes on the machine,
  and its next call is native. The C backend that builds the library is still C# (`frog`). FletVm on the C# machine or
  the IL tier has no shim, and so no native tier.

The library's exports, which the shim reads:

```c
typedef int32_t (*FletTierEntry)(const int64_t *ints, const double *floats, int64_t *int_result,
                                 double *float_result);
int32_t flet_tier_abi(void);                  /* 2 */
int32_t flet_tier_count(void);
const FletTierEntry *flet_tier_entries(void);
void flet_tier_release(void);                 /* before the library is unloaded */
```

**Embedding a compiler** (TCC, or libgccjit, or clang as a library) would remove the external `clang`. It is a later
question, not done here:

- TCC compiles C11 fast, but its code is slower, and it has to accept CCMEL's headers (C11 atomics, `_Thread_local`);
- the external compiler stays the reference.

## Where it was checked

- IL tier: Windows, .NET 10 (`TieredLoadingTests`, `IlLifetimeTests`).
- Native tier: Windows with MinGW gcc 13.1 (CLion's, through `FROGLET_CC`): the swap, the same results and errors as
  the VM, the fuel, and the libraries leaving the process on unload.
  - msys2's gcc 10.2 crashes on CCMEL's header (an internal compiler error in `froglet_narrow_f32`), so the function
    stays on the VM with the compiler's message as its reason.
  - Linux (`dlopen`/`dlclose`, `/proc/self/maps`) is written and tested by the same tests but has not been run yet.
- The native tests return early on a machine with no C compiler, as the C backend's own tests do.
- FletVm's native tier, 2026-12-12:
  - Windows, clang with the MSVC headers: `FletModuleTierTests` builds a module's library and calls every entry
    against the machine, the stack guard included; FletVm runs `calls` natively end to end.
  - Linux (Debian 13, clang 19, the agents machine): the corpus (124 programs, `bench/parity.sh`) prints the same
    with `FLETVM_TIER` off, eager and auto: 120 identical, and the two that already differ on main
    (`async-sleep-timers`, `streams-pipeline`). All 32 bench programs have their `kernel` native.
  - On the 31 bench programs the benchmark suite also times (its report of a1e5b5b8 gives the hand-written C#, IL and
    native C figures), FletVm with its tier built runs at **0.43x** hand-written C# (geometric mean), against 0.37x
    for Froglet native C, 3.23x for IL and 37.5x for the C# machine; FletVm without it is near 130x. The slowest
    against C# are the ones native C is slow on too: `calls` 2.35x (native C 1.86x), `dispatch` 2.0x (1.32x).
  - The first run of a module pays its build, about 0.45 s a module (`frog tier`: the C backend, then clang).
  - FletVm's own C (`FLETVM_TIER_EMIT`), same machine: the corpus prints the same with `self` and with `auto` (120
    identical, the same two differ); with `auto`, 8 corpus modules and 2 bench modules get FletVm's C, the others
    frog's, and no bench output differs. Windows (clang 23, no MSVC environment): a scalar test module prints the
    same off and native, its errors included.

## Version 1 at a glance

- Pure scalar functions only, counted on direct calls; IL under .NET, native with an external C compiler.
- Swap at the next call, never on the stack; failures replay on the VM, so errors are the VM's.
- Unloading frees IL by collection and native libraries by `dlclose` / `FreeLibrary`.
