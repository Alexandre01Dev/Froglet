# Hybrid native mode: compiled ahead of time, JIT where it measures faster

> This guide describes the C backend at `aa94f6bcfba4`. The native CLI written in Froglet rejects `--hybrid`, `--hybrid-profile` and `--llvm-jit`. It compiles natively by default or runs the virtual machine with `--vm`. To optimize a later native build using a recorded run, see [profile-guided compilation](application-exports.md#optimize-a-native-program-using-a-recorded-run).

`frog run --native --hybrid` builds the native program as `--native` does (the C backend, clang) and adds two things:
the module's JIT program, and a small runtime that can swap a hot function for JIT code at run time. The program
starts with no interpreter and no warm-up; the C version of every function stays in the binary, and the runtime only
lets JIT code serve a function after timing it against the C on real calls.

```bash
# Once: a FletVm binary, which writes the JIT program (its front end, TierFlow and JitTier, is Froglet code).
cd Tools/FletVm && frog run --native main.flet            # prints where it built program.exe
export FROGLET_HYBRID_FLETVM=<that program.exe>           # on Windows, with fletvm_jit.dll and fletvm_tier.dll beside it
frog run --native --hybrid game.flet
FROGLET_HYBRID_VERBOSE=1 frog run --native --hybrid game.flet   # one line per decision on stderr
```

## How a function is chosen and swapped

The build (`FletCHybrid.cs`) hooks only the functions FletVm's JIT can compile (Int, Float and Bool parameters and
result; records, lists and other functions inside are fine) and whose code has a loop. Each such `F` becomes a wrapper:

```c
static int64_t F(int64_t v0, FrogletStatus *status) {
    if (FROGLET_HYBRID_UNLIKELY(--froglet_hybrid_state[k] < 0)) { /* pack, froglet_hybrid_call, return */ }
    return F__native(v0, status);          /* the C the backend emitted, unchanged */
}
```

The runtime (`Froglet/Native/froglet-hybrid.c`) takes the function through four phases:

1. **observe**: the first calls (`FROGLET_HYBRID_OBSERVE`, 3) run the C, timed, and keep the arguments. A function whose
   C call takes under `FROGLET_HYBRID_MIN_NS` (2000 ns) stays C for good: a JIT call costs a few tens of nanoseconds
   more than a C call.
2. **compile**: FletVm's copy-and-patch JIT (`Tools/FletVm/Host/native/fletvm_jit.c`, linked in as it is) compiles the
   program in microseconds, specialised when an Int or Bool argument was the same on every observed call: the
   function's loads of that parameter become constants the JIT folds (a remainder by it becomes a multiplication).
3. **trial**: the next calls (`FROGLET_HYBRID_TRIAL`, 3 each) alternate JIT code and C, timed with the time-stamp
   counter. The JIT keeps the function only if its fastest call beats the C's by `FROGLET_HYBRID_MARGIN` percent (3).
4. **settled**: C (the counter is set to INT32_MAX: one decrement and one predicted branch per call remain, and the
   counter doubles as the call count of the profile) or JIT (every call goes through the runtime to the JIT code).

The runtime turns on the JIT's exact Int ordering (`fletvm_jit_set_exact_ints`): FletVm orders two Ints as doubles,
the C backend exactly, and JIT code that stands in for C must give the C's answer above 2^53 too.

A JIT call runs only while its guards hold (the specialised arguments). One whose guard misses, or whose code fails
(an overflow, a division by zero: the JIT leaves through its bail stub before any effect, its functions have none),
runs the C instead, which reports the error as it always does. When guards keep missing, the function is
deoptimised: back to a trial of the generic JIT code, then to the C for good.

## The LLVM tier (optional)

`frog run --native --llvm-jit` (or `hybrid = llvm` in `project.pad`) adds a third candidate. Once a function has been
observed, its LLVM IR, written at build time by FletLlvm (`Tools/FletLlvm`, function mode: one self-contained module
per function, with every function it calls), goes to a background thread that compiles it with LLVM's ORC JIT at O3
for this CPU, specialised on what the observation saw: an Int or Bool argument that was always the same becomes a
constant (guarded), and the other Int arguments get the range they stayed in (guarded too, so LLVM may narrow the
arithmetic). The program keeps running on whatever serves the function meanwhile (its C or its copy-and-patch code).
When the LLVM code is ready, the next calls alternate it with that incumbent, timed, and it is kept only if its fastest
call beats the incumbent's by the margin. A guard that misses runs the C for that call; misses that keep coming send
the function back to the generic LLVM code, then to the incumbent.

LLVM is loaded at run time, never linked: `LLVM-C.dll` on Windows (from `PATH` or `%ProgramFiles%\LLVM\bin`),
`libLLVM.so` or `libLLVM-<n>.so` on Linux (LLVM 15 or newer; `apt install libllvm19`), or the file
`FROGLET_LLVM_LIBRARY` names. A program that finds none runs without the tier, as plain hybrid mode. The first
function that gets hot loads LLVM on the program's own thread (a few tens of milliseconds, once); every compile after
that is on the background thread, at below-normal priority, and exit waits for a compile in flight (so LLVM's own
destructors never run under it).

FletLlvm compiles functions of Int, Float and Bool values with no globals and no printing; a function it refuses keeps
the copy-and-patch path only (`; fletllvm-refused` lines in its output say why).

```bash
cd Tools/FletLlvm && frog run --native main.flet               # once: the FletLlvm binary
export FROGLET_HYBRID_FLETLLVM=<that binary>
frog run --native --llvm-jit game.flet
FROGLET_HYBRID_VERBOSE=1 frog run --native --llvm-jit game.flet   # "LLVM: measured faster than the C", ...
```

Runnable examples, with the same commands in PowerShell: `Examples/Froglet/hybrid/README.md`.

## LLVM builds (`--llvm`)

`frog run --native --llvm` builds ahead of time with LLVM where it can: FletLlvm's library mode writes the module's
functions as one `.ll` with an external `fletllvm_aot_<id>` per function it compiles, the C of each such function
becomes a call to it, and clang links the `.ll` with the C. The rest of the program (records, lists, strings, globals)
stays the C backend's. `FROGLET_LLVM_LTO=1` adds clang's ThinLTO, so the C and the LLVM code inline into each other.
`--llvm --llvm-jit` puts the run-time tier over such a build: the LLVM AOT code is then the incumbent.

## Switches

| Variable | Effect |
|---|---|
| `FROGLET_HYBRID` | `on` (default), `off` (the C only: every counter set out of the way at the first call), `jit` (JIT code wherever it compiles, no trial: for parity tests) |
| `FROGLET_HYBRID_VERBOSE=1` | a `#froglet-hybrid` line per decision |
| `FROGLET_HYBRID_PROFILE=<file>` | writes the profile at exit: per function its decision, calls, fastest C and JIT call, constant arguments, misses and bails |
| `FROGLET_HYBRID_OBSERVE`, `_TRIAL`, `_MIN_NS`, `_MARGIN` | the thresholds above |
| `FROGLET_HYBRID_LLVM` | in a build with the LLVM tier: `on` (default), `off`, `only` (LLVM against the C, no copy-and-patch), `force` (LLVM wherever it compiles, compiled at once, no trial: for parity tests) |
| `FROGLET_HYBRID_LLVM_SYNC=1` | compiles on the program's thread instead of the background one (the benchmark does, so every process measures the same thing) |
| `FROGLET_LLVM_LIBRARY`, `FROGLET_LLVM_PASSES`, `FROGLET_LLVM_DUMP=1` | the LLVM library to load, the pass pipeline (`default<O3>`), print each optimised module on stderr |

A platform that forbids memory written then made executable (iOS, strict W^X policies) builds the runtime with
`-DFROGLET_HYBRID_NO_JIT`: the hooks and the swap API stay, the JIT never runs. Off x86-64 the JIT reports version 0
and every function stays C. `froglet_hybrid_configure(FROGLET_HYBRID_MODE_OFF)` does the same from the embedder.

## The hot-swap API

`froglet-hybrid.h` exports what a plugin host, a mod runner or a hot reload needs, in a shipped program:

- `froglet_hybrid_swap(name, impl, context)`: `impl` serves function `name` from its next call (returning nonzero
  hands the call back to the C); `froglet_hybrid_restore(name)` gives it back to the runtime.
- `froglet_hybrid_reload(program, length, floats, count, width)`: a new JIT program (HybridExport.flet's, from the
  changed source) replaces the embedded one, and its functions run from it as of their next call, without a trial.
  Functions keep their ids: it is for a changed body, not a new function.

## Profile-guided builds

Two profiles carry a run over to the next build:

- the hybrid profile (`FROGLET_HYBRID_PROFILE=<file>` at run time, `--hybrid-profile <file>` at build time): the
  functions that stayed C are not hooked again, so they do not even pay the counter;
- clang's own (`--pgo-generate <file.profraw>` builds a program that writes it at exit, `--pgo-use <file>` builds with
  it; a `.profraw` is merged by the `llvm-profdata` beside the compiler). This works with or without `--hybrid`.

### Automatic feedback on the same machine

Set `FROGLET_HYBRID_REUSE=1` for `frog run --native --hybrid` or a project with `hybrid = on`.
After a successful run the CLI remembers the IDs of measured functions that settled on C.
The next build omits those wrappers. Unmeasured functions and JIT winners keep their hooks.
Changing the bytecode, entry point, runtime target, CLI build or tuning thresholds starts a new set.
The files under `$FROG_HOME/cache/hybrid/decisions` contain only numeric IDs. An explicitly
requested `FROGLET_HYBRID_PROFILE` still writes the full profile of the remaining hooks.

Unset the option to measure everything again. An explicit `--hybrid-profile` takes precedence.
Forced JIT, disabled hybrid mode, Tracy and LLVM builds bypass automatic feedback.
Workloads can change without changes to the program. Leave reuse disabled when comparing workloads.
Run `Examples/Froglet/hybrid/reuse.ps1` in PowerShell with a built CLI and FletVm to check the round trip.

## Measuring

The benchmark suite has a hybrid column beside the native one, measured in the same rounds:

```bash
FROGLET_BENCH_HYBRID=1 FROGLET_HYBRID_FLETVM=<FletVm binary> FROGLET_HYBRID_PROFILE='<folder>/hybrid-%p.txt' \
  dotnet Tools/FrogletBenchmarks/bin/Release/net10.0/FrogletBenchmarks.dll --kernel all --columns c --runs 5 --warmups 12
```

`--warmups 12` lets each process settle (3 observed calls, 6 of trial) before its samples; `%p` gives each process its
own profile, which says what went JIT. A kernel whose JIT program holds no hookable function compiles to the same C
as the native column. On Windows clang needs the INCLUDE and LIB of `vcvars64.bat`.

First figures (2026-12-13, Windows PC shared with other builds, 39 kernels, 5 rounds): hybrid over native has a
geometric mean of 0.993. Kernels with no hook, whose C is identical, still moved by up to ±50% between columns, so
the machine's noise is far above the hybrid's own cost. Of 79 processes' profiles, 6 kept the JIT for the hooked
function (measured 10–15% faster than clang -O2, on call-heavy kernels such as `calls`); the 73 others stayed native,
where the JIT code was 1.5–20× slower. An in-process A/B of `calls` (best of 180 runs) gives 0.730 ms both ways: the
trial picks the JIT only where the two are close, and the worst case stays native. Measure again on a quiet machine
(the agents VM) before reading anything finer than that.

## Known gaps

- No on-stack replacement: a function called once, whose loop runs the whole program, is never swapped. A kernel
  called many times, a frame function or an event handler is.
- A library (`frog build --lib`) is not hooked: `--hybrid` is for programs (`frog run --native`, whose binary is the
  one cached under `~/.frog/cache/native`).

## Not in shipped binaries

The clang tier (FletVm's native tier, `frog tier`) is not part of hybrid mode: a shipped program carries the JIT and
its stencils (about 1.3 MB of C, compiled once), never a C compiler.
