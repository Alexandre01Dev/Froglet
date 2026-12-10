> **2026-12-10 — state corrected:** step 1 (Style on the C backend) is done, merged `4c3a3a1a`; step 2 (Futures on typed IL) is done, merged `cd87fffc`; step 3 (Futures on the C backend) is paused on `feat/c-futures` (one WIP commit `f3efad10`; closure captures missing, `FLETC1511`; no native run yet). The "none of it is started" below is outdated. Current status: `FROGLET_IMPLEMENTATION_ROADMAP.md`.

# TODO — Futures on typed IL and native, std.ui's Style on native

Written 2026-12-10, as an estimate and a plan only: none of it is started. Both block the same thing — a LilyFrame app
(lily.app) whose logic runs as typed IL or as a native library instead of on the virtual machine.

## 1. std.ui's `Style` on the C backend (native)

**Today.** `Style` is a newtype over String (`export type Style = String`, `StandardUiSource.cs`). The virtual machine
and the typed IL take it; the C backend refuses any function that holds one: `FLETC1501: The C backend has no
representation for 'Style' (stack slot 3); scalars only for now`. `frog build --lib` on an app whose views use MOSS
styles (lily.app's host, every `.fletx` with a `class={ui.x}`) therefore fails, and `frog run --native` refuses it.

**Plan.**
1. CValueModel: a newtype is represented as its underlying type (erased); `.value` and the newtype's constructor become
   no-ops in CFunctionEmitter (they are already conversions in the bytecode: check which opcodes carry them).
2. The `…Y` functions of std.ui (`fx_…Y`, the dispatch letter Y in `BytecodeCompiler.Ui`) as C: the same as their
   String twins, which the C backend already emits through the DOM ABI.
3. MOSS's generated `Style` constants (a style sheet's classes) as C string constants.
4. Tests: a page with styles, built for the web and with `frog build --lib`, whose HTML is the same line for line
   (the DOM differential tests of Froglet.Js.Tests, and LilyFrame's tests/froglet_dom); a newtype over Int and over a
   record, to check the erasure is general and not Style's alone.

**Estimate.** 1.5 to 2.5 days. Risk: low (a type erasure); the time is in the tests across the three backends.

**Done (2026-12-10, feat/native-style).** The erasure was already in the bytecode (a newtype's construction is a type
check of its underlying value, `.value` emits nothing) and in every contract the compiler writes; the `…Y` functions and
MOSS's styles are ordinary Froglet the backend already took. What it refused was a written name that reached the typed
lowering un-erased: a function value's signature read from a record field's source type (`views.style(…)` in lily.app's
host, `style: fun(String, Bool, String): Style`). The module now carries each newtype's names to its erased contract
(`BytecodeModule.NewtypeErasures`), and `FletRuntimeTypeCheck.Resolve` answers a newtype as its underlying type. Tests:
`CBackendTests.Newtypes.cs` (over String, Int and a record, VM against native; std.ui under its three include forms),
the web DOM case `Web/dom/styles` and its native twin in LilyFrame's `froglet_dom.rs`. LilyAppDemo then builds with
`frog build --lib` once its generator keeps a dialog's pending value in a plain variable and its `App` is not exported
(a `Node` has no C mapping): both on LilyFrame's side.

## 2. Futures and async functions on typed IL

**Today.** `FletIlFallbackCode.AsyncUnsupported` (`FletIlSupportMatrix.cs`): a module that creates, completes or awaits
a Future stays on the virtual machine, whose scheduler holds the continuations as VM closures
(`FletVirtualMachine.Futures.cs`, `BytecodeCompiler.Futures.cs`, `AsyncLowerer.cs`, ~2 150 lines between them).

**Plan.**
1. A Future type for the IL tier (state, value or error, continuations) that the VM's Future can stand for across a
   call between tiers (a function value crossing from IL to the VM and back).
2. Continuations as IL delegates; the AsyncLowerer's output (functions resumed at a state) emitted as IL state machines,
   the instruction budget charged as today.
3. The scheduler: the host's `IFletScheduler`, shared with the VM, so that a continuation posted by IL code and one
   posted by the VM run in one order.
4. The support matrix entry moves to Supported; the IL differential tests (VM against IL) get the async corpus.

**Estimate.** 4 to 6 days. Risk: medium (ordering between tiers, and the error paths of `await` inside `try`).

**Done (2026-12-10, feat/il-futures).** The VM's own `FletFuture` serves both tiers. The four future opcodes call
`IlDynamicOperations.Futures.cs`, whose execution context posts continuations to the host's scheduler, or to a queue
of its own that each entry point drains (`Settle`, with `sleep`'s timers; FLET2031, FLET2032 as on the VM). The
AsyncLowerer's closures are already plain functions, so no IL state machine was needed. The native `then` (a receiver
typed Any) goes through `IFletTimerRuntime.AttachContinuation`. A merge whose stacks differ only in the source type of
dynamic values (`a ?? f()` inside a `try`) no longer refuses. The std.actors, std.streams, host-clock and canon tests
now compare IL with the VM (`AsyncLibraryTestKit.AssertVmAndIlPrint`), plus `AsyncIlTests`. FLETIL1407 remains only
for workers: spawning one, or awaiting `join`, `send`, `receive` or `next` on a typed receiver, stays on the VM.

## 3. Futures on the C backend (native)

**Today.** `CreateFuture`, `CompleteFuture` and `FutureThen` are refused by the C backend; an async export is refused
on purpose (`FletCLibrary.cs`: a C caller cannot await it, and that stays).

**Plan.**
1. A Future in the C runtime (reference-counted like the other heap objects, `CHeapEffects`), its continuations as
   closures the backend already knows how to emit.
2. A run queue in the library, drained by the host: LilyFrame's host already pumps (`__lily_pump`, the `Later` queue of
   `froglet.rs`); the library exports one more entry point that runs ready continuations, and the host calls it from
   its pump. A timer (`sleep`) needs the host's clock: one more host import.
3. Async functions: the AsyncLowerer's state machines as C functions over a frame object.
4. Tests: the async corpus on VM and native, and a LilyFrame page that awaits (a dialog's answer through a Future
   instead of the callback lily.app uses today: `open(Confirm(…), fun(yes: Bool): Void {…})`).

**Estimate.** 6 to 10 days (after 2, which settles the model). Risk: medium-high (memory of continuations crossing the
host's pump, re-entrance from event handlers).

## Order

1 first (small, unblocks the native build of every lily.app page), then 2, then 3. With 1 alone, lily.app's host
runs natively except where it awaits; with 2 and 3, the dialog answer can become a Future on every backend, and
lily.app can drop its callback form.
