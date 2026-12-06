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

A host with no .NET — the Froglet VM written in Froglet, compiled natively (FletVm, `Tools/FletVm`) — reuses the same
pieces:

- **The redirect.** Every FletVm call already goes through one function, `FletVirtualMachine.enterFunction(functionId,
  argumentCount, returnIp, closure)` in `Runtime/FletVirtualMachine.flet`. That covers CallFlet, closure calls, method
  calls, object hooks and the `runtime.error` handlers. A slot list indexed by function id, checked at the top of
  `enterFunction`, is the redirect.
- **Calling the library.** A FletVm program cannot call a C function pointer, `dlopen` or `LoadLibrary` today:
  `CallExtern` is refused with FLETVM01, and Froglet's static `extern "c"` has no function pointers. The owner of
  `flet_tier_call` is therefore FletVm's C host (its milestone 4: a C entry point and a static library to embed the
  VM). The host would load the library and expose the call to the VM as an `IFletHostModule` function (`resolveFunction`,
  `callFunction(vm, id, args)`). Calling it from Froglet directly would need a compiler feature: function-pointer
  externs, or a `std.dlopen`.
- **Values.** A FletVm value is an `Any?`. Compiled natively, that is CCMEL's tagged `FrogletValue` (a kind and a 64-bit
  payload). An Int, Float or Bool maps onto the `FletTierValue` union once its kind is checked, exactly as
  `FletTierValues.TryNormalize` does on .NET.
- **The cache layout** is shared.

What it lacks is the C backend itself. Until the self-hosted compiler can emit C, such a host can only load libraries
already in the cache (built ahead of time by `frog`) or ask a .NET tool to build them.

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

## Version 1 at a glance

- Pure scalar functions only, counted on direct calls; IL under .NET, native with an external C compiler.
- Swap at the next call, never on the stack; failures replay on the VM, so errors are the VM's.
- Unloading frees IL by collection and native libraries by `dlclose` / `FreeLibrary`.
