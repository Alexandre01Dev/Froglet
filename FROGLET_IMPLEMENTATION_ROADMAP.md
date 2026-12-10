# Froglet Implementation Roadmap

**State as of 2026-12-10, main 63cbbd8b.** Rewritten on 2026-12-10 from `git log --merges` on main and the open
branches, replacing the July 18, 2026 audit text, which no longer matched the repository (AOT "not started", packages
and LSP "to do", and several items checked and unchecked at once).

This document is the persistent plan for Froglet: what is done, what is in progress and where, and what remains.
The positive inventory of delivered behavior is `FROGLET_DELIVERED_FEATURES.md`. `FROGLET_SPEC.md` is the language
specification. The spec does not describe CCMEL and covers `.fletbc` (its file layout) and the C backend only
where they touch language rules; for their state and plans, this roadmap and the documents it names are the reference.

Status convention, one status per item:

- **done (`hash`)**: merged on main; the hash is the merge commit.
- **in progress (`branch`)**: work exists on a branch that is not merged; the branch is named.
- **paused (`branch`)**: work exists on a branch and was deliberately stopped; what blocks it is stated.
- **to do**: no work merged or on a branch.
- **partial**: some slices are done on main, the rest is to do; both parts are listed.

A merged branch is not proof that every backend has the feature. Backend coverage is stated per item.

## Goals

Two goals frame everything below. Each has an owning thread; work that moves a goal is reported to its thread.

### Goal 1: instant, frugal start-up

- **Target.** Start-up under **10 ms** for the foundation (the runtime and the VM); **50 to 100 ms** for an app, with
  progressive loading (show the first frame from what is needed, load the rest behind it).
- **Measured today.** FletVm (the native self-hosted VM) starts in about **2.5 s**; LilyFrame reaches its first
  frame in **470 ms**. Both are far from the target.
- **Owner.** The perf thread « Rendre toute app Froglet instantanée et sobre ».
- **Levers already on main.** Tiered loading (start on the VM, move hot functions to IL or native in the background,
  `1d7f91f8`), the persisted bytecode (`.fletbc`) used by CCMEL, the native C backend (no JIT at start-up), and the
  web build's allocation-free DOM writes (`63cbbd8b`).
- **No plan existed before this date.** The first step is a reproducible start-up measurement per tier (VM, typed IL,
  native C, web, wasm) recorded next to the benchmarks in `Tools/FrogletBenchmarks`.
- **Separate workstream (2026-12-10): prune std.ui per file.** Every file built with std.dom carries all of std.ui
  (`SourceModuleGraph.LoadBuiltInModule`; `BytecodeCompiler.Compile` declares and compiles every function; full builds
  also embed its source text). The `{if}`/`{for}` among a component's children fix (`fx_q`, fix/if-in-children) adds
  +2.0 KB per full `.fletbc` and +0.56 KB stripped. Two ways: a pass after compilation keeping the functions reachable
  from the entry, exports and handlers (renumbering jumps, function indexes and debug spans; VM, verifier, web lowerer
  and C backend to accept it), or skipping std.ui functions no markup names before compiling (a pre-scan by name, as
  `UiReactiveFunctions` does); either way, std.ui's source text left out of full builds or cut to what is kept.

### Goal 2: 100 % parity across all backends

- **Target.** Every program the language accepts behaves identically on the **VM**, **typed IL**, **native C**,
  **web/JS** and **wasm**, or is refused at compile time with a stable, documented code (never a silent difference).
- **Owner.** The thread « Aligner tous les backends Froglet à 100 % ».
- **Known gaps today** (each is a refusal code, not a wrong answer):
  - native C: Futures/async (`feat/c-futures`, paused), `std.sync` (`FLETC1502`/`FLETC1503`), Fory (`FLETC15xx`),
    `Set`/`Deque`/`PriorityQueue` (`FLETC15xx`);
  - typed IL: `std.sync` (`FLETIL1407`), the temporarily limited `FLETIL` codes of `FletIlSupportMatrix`;
  - web/JS: classes and structs (`FLETJS002`; classes and list slices are in progress on `feat/ribbit-editor`);
  - wasm: route 1 runs the full VM; route 2 (C to wasm32) and mono-interpreted IL are to do; `@compute` to wasm is
    uncommitted (see "wasm and @compute").
- **Method.** The differential tests (`Tests/Froglet.Corpus`, `Tests/Froglet.Conformance`, the `CBackend*`,
  `WebBuildTests` and `FletVmParityTests` families) are the measure; a backend gap is closed when its corpus program
  is recorded `match` on that backend.

## Status at a glance

| Workstream | Status | Reference |
| --- | --- | --- |
| VM (C#) | done, the reference backend | — |
| Typed IL | partial: fallbacks classified, futures and IL perf merged; remaining limited codes to close | `cd87fffc`, `f0a783c8`, `ada88cce` |
| Native C backend | largely done; futures paused | `cfccaf05` … `3b1bef44`, `4c3a3a1a`; `feat/c-futures` |
| Native AOT of the `frog` tool | in progress | `origin/feat/frog-nativeaot` |
| Packages (`frog`, frogpkg) | done | `3d3978d8`, `fff85eb4`, `a5b410ba`, `e8d03712` |
| Syntax extensions and lowering | done; package-metadata editing to do | `c57f5593`, `ddb2a70b`, `2e322f8d` |
| Iterator chains and `->` lambdas | done on VM, IL, C, CCMEL; web except `toSet` (no Set there); flint rule for `=>` waits for flint | `feat/iterator-chains`, `Docs/froglet/iterators.md` |
| `core.ecs` | done | `728142a1` |
| Language server | done | `Tools/FrogletLanguageServer`, `ca7f40db`, `5b927d25` |
| CCMEL / FletVm self-hosting | fixed point done; extensions in progress | `b90ffba6`; `feat/ccmel-next` |
| Tiered loading | v1 done (Linux written, not run) | `1d7f91f8` |
| Web build (Froglet.Js) | partial: no classes/structs on main | `aef682df` … `63cbbd8b`; `feat/ribbit-editor` |
| Canon (bundled standard packages) | done, lots 1 to 5 | `a5668dc5` … `cacddf9f` |
| wasm | route 1 done; route 2 and `@compute` to do / uncommitted | `855c975f` |
| Studio | gaps merged; no plan file | `8df93c2e` |
| Start-up (Goal 1) | to do; no plan before this date | — |

## Next Recommended Work

The numbered list of the previous roadmap, with its real state. Items 1 to 3 and 7 are closed; the others keep
their number so older references stay readable.

1. **done** (older merges) — `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]`, `[FletEvent]` on
   the canonical interface model, with diagnostics `FROGGEN107`–`FROGGEN114`.
2. **done** (older merges) — registered native-object adapters and alias-preserving multi-`ref` adapters, VM/IL parity.
3. **done** (older merges) — every IL rejection classified with a stable `FLETIL` code through `FletIlSupportMatrix`.
4. **partial, to do** — compiler semantic boundaries in `BytecodeCompiler.cs`. Done: `ControlFlowAnalyzer`,
   `TypeAnalysisFacts`, the shared `FletLoweredModule` consumed by VM and IL. To do: symbol resolution, the stateful
   type/nullability/assignability analysis, and expression lowering.
5. **to do** — native static members and primitive APIs (`Int.parse`, `Int.tryParse`, `Float.parse`,
   `Float.tryParse`, `Bool` equivalents). The std globals `Int` and `Float` exist since `0983277b` (conversion
   functions), but no `parse`/`tryParse` member exists in the standard library or the spec. Design kept below
   ("Native primitive static APIs").
6. **to do** — generated-interface publication hardening: move the inline MSBuild writer to a versioned, directly
   testable task assembly once justified.
7. **done** — JSON packages and deterministic resolution: library packages and the `frog` package manager
   (`3d3978d8`, `fff85eb4`), the frogpkg registry and its UI (`a5b410ba`), path dependencies read from sources
   (`e8d03712`).
8. **partial** — persistent AOT. The first slice took the form of the **native C backend**, largely done (see "Native
   C backend"). Native AOT of the `frog` tool itself is **in progress** on `origin/feat/frog-nativeaot` (WIP: win-x64,
   0 IL warnings, parity run not finished).
9. **partial** — ecosystem: `core.ecs` **done** (`728142a1`); the language server **done** (`Tools/FrogletLanguageServer`,
   `ca7f40db`, `5b927d25`); lowering written in Froglet **done** (`2e322f8d`); executable runtime and native plugins
   **to do**.

## Phase status

### Phase 1: Solid IL backend — partial

- done: every declared opcode has a lowering case; typed functions, shared modules, events, exceptions, collections,
  refs, objects, statics, function values and closures execute in IL; every rejection carries a stable `FLETIL` code
  published by `FletIlSupportMatrix`; untyped callee parameters no longer force a VM fallback.
- done: Futures and async functions on typed IL (`cd87fffc`, `feat/il-futures`); IL reachability and single-compile
  performance work (`f0a783c8`, `ada88cce`).
- to do: close or explicitly accept the remaining temporarily limited codes (including `FLETIL1407` for `std.sync`);
  a targeted test for every user-reachable fallback code; remove the remaining whole-module fallbacks caused by
  over-approximated object-method and value-hook reachability; keep platforms without dynamic code on the VM or a
  native tier explicitly (`FLETIL1001`).

### Phase 2: AOT backend — partial (see item 8)

- done: the native C backend (programs, classes, enums, Result, match, try/catch, user errors, closures, strings,
  collections, newtypes, libraries via `frog build --lib`), differential against the VM.
- in progress: the `frog` tool as .NET Native AOT (`origin/feat/frog-nativeaot`).
- to do: a C backend parity statement over the whole corpus (Goal 2); futures on C (paused, see "Futures and native
  Style"). Rules the native backend must keep, inherited from the VM and IL: ordered catches and `finally`, `defer`
  and `using` during unwinding, `throw;` keeping its source context, ordered multiple-handler event dispatch, value
  copies of structs and `ref` write-back.

### Phase 3: Type system — partial

- done (VM and typed IL): nullability (`T?`, `?.`, `??`, `??=`, narrowing), default initialization and default
  construction, `Optional<T>`, typed invariant `List`/`Map`, structs and `ref`, statics, definite assignment, the
  inherited value-method policy (`FLET1439`/`FLET1440`).
- to do: the same typed export and value contracts proven on the native C backend (typed AOT parity), then on web
  and wasm (Goal 2).

### Phase 4: Standard library and metadata model — partial

- done: module descriptors, physical `.fleti` generation, module-owned events, imports/includes/aliases, project
  startup, feature permissions, generated native bindings, packages (item 7), Canon (see "Canon").
- to do: static primitive APIs (item 5); executable runtime and native plugins (item 9); module-scoped event
  availability in generated editor metadata; rename/find-usages across declarations, handlers, emits, imports and
  `.fleti`; scheduling and delivery metadata for events once scheduler syntax exists.

### Phase 5: Syntax extensions and lowering — done; one follow-up to do

- done: JSON language-extension packages (`c57f5593`): `use` activation, controlled parse shapes, the intermediate
  extension AST eliminated at the lowering boundary, declarative lowering with source mapping, JSON-defined
  annotations, versioned lowering handlers gated by permissions, conflict policy (`FLET1701`–`FLET1720`).
- done: lowering extensions — enums, repetition and computed initializers in JSON lowerings (`ddb2a70b`), and a
  lowering written in the package's own Froglet, `froglet.lowering.froglet` (`2e322f8d`).
- done: `core.ecs` as an ordinary package (`728142a1`), identical on the VM, typed IL and native C.
- to do: shared editing of package metadata (the editors and the language server reading and editing the same
  package manifests the compiler resolves).
- done (2026-12-10): iterator chains (`map`, `filter`, `take`, `skip`, `takeWhile`, `skipWhile`, `enumerate`, `zip`,
  `flatMap` and their terminals, plus `retain`, `replaceAll`, `forEach(ref ...)` in place), fused at compile time into
  one loop with no closure and no allocation; `->` short lambdas with block bodies, `=>` kept as an alias
  (`Docs/froglet/iterators.md`, SPEC §8.1 and §10). To do: the flint rule that can forbid `=>` once flint is on main.

### Phase 6: Diagnostics pass — to do

- done: stable diagnostic families for every implemented feature, with regression tests.
- to do: the systematic span/message review over common mistakes; package, extension, native-backend and
  language-server diagnostics reviewed as one set.

### Phase 7: Tests and spec completion — to do

- done: broad automated coverage (see the count in `FROGLET_DELIVERED_FEATURES.md`).
- to do: final reconciliation of `FROGLET_SPEC.md` with the implementation, including CCMEL (absent from the spec), `.fletbc`
  and the C backend (described only where they touch language rules); documentation status checks against the code.

## Workstreams

### Native C backend

- done: emits C, compiled by clang, binary agrees with the VM (`cfccaf05`); whole programs with top-level code and
  globals (`e4332436`); enums, Result and `?`, Optional and null, match, try/catch/throw (`426710c8`); user error
  classes, Void/List type checks, class type tests and display (`9bce11a6`); the Tadpole slice
  (`3b1bef44`, `feat/c-backend-tadpole`); `std.ui`'s `Style` (newtypes as their underlying type, `4c3a3a1a`);
  MSVC support — Visual C++ found without a Developer Command Prompt, no `-lm`/`-fPIC` for MSVC, `frog build --lib`
  under Visual C++ (`677ca291`, `f97f979c`, `f314c399`).
- paused: Futures on C (`feat/c-futures`, see below).
- in progress (unmerged): parallel C build, `origin/feat/c-parallel-build`.
- to do: the refusals listed under Goal 2.

### CCMEL and FletVm (self-hosting)

- done: CCMEL, Froglet compiling itself with a fixed point stage2 = stage3 = stage4, and FletVm running it natively
  (`b90ffba6`, `feat/self-hosting`). Bytecode is persisted as `.fletbc`.
- in progress (`feat/ccmel-next`, unmerged):
  - D11: the cycle collector's threshold follows the heap it walks (adaptive);
  - D12: language extensions written in Froglet — `?:`, `1e3` literals, bit operators, `import … as`;
  - D13: three bootstrap modes — a fast bootstrap on the C# VM by default, `--quick` and `--full` on FletVm.
- to do: hexadecimal literals; renamed `const` import; C and IL tests of the D12 extensions; FletVm speed (measured
  7 to 8 times slower than the C# VM) and start-up (about 2.5 s, Goal 1).
- other unmerged branches: `origin/feat/fletvm-complete` (Flint and LSP on FletVm),
  `origin/feat/selfhost-compiler` (WIP `48903476`, native-build refusal fixes, unverified).

### Tiered loading

- done: v1 (`1d7f91f8`) — code loaded at run time starts on the VM, hot functions move to IL under .NET or to native
  code built by the C backend, swapped at their next call. See `Docs/froglet/tiered-loading.md`.
- to do: run the Linux path (written, not run).

### Web build (Froglet.Js)

- done: the constrained JavaScript emitter (`aef682df`), then its follow-ups on main, among them the boxed-Float comparison fix
  (`c07ef2b7`), the `frame:<id>` route (`0968e4bc`), function names for browser
  profiles (`d378c96d`) and DOM writes that change nothing touching nothing (`63cbbd8b`).
- in progress: classes (`12fda82c`) and list slices (`a1bc3de8`) on the Ribbit branch `feat/ribbit-editor`.
- to do: structs and the class shapes still refused (`FLETJS002`: value hooks, collection field defaults).

### Canon

- done: Froglet Canon, the bundled standard packages (`Packages/canon`), lots 1 to 5: lot 1 (`a5668dc5`); time, math,
  data, regex (`5384e6e8`); net, http, ws, concurrent, bits and SHA-1 (`faa9ccb4`); crypto, compress, zip, db, TLS
  (`24e0706a`); image, i18n (`cacddf9f`); linear `canon.regex` findAll on native (`62ec41b9`).

### wasm and @compute

- done: route 1, the compiler, VM, standard library and analysis core on .NET `browser-wasm` (`855c975f`,
  `Docs/froglet/wasm-playground.md`).
- to do: route 2 (the C backend compiled to wasm32; measured, not built); dynamic IL interpreted by mono.
- **risk — uncommitted work.** `@compute` to wasm is in progress **only as uncommitted changes** in the worktree
  `H:/lf-build/froglet-wasm` (branch `wasm-compute`, still equal to main). Nothing of it is in any commit; a cleanup of
  that worktree would lose it. Commit it on `wasm-compute` before anything else.

### Ribbit

- in progress: `feat/ribbit-editor` (unmerged), which also carries the web build's classes and slices (`12fda82c`,
  `a1bc3de8`).

### Futures and native Style

Plan: `Docs/froglet/todo-futures-and-style-native.md`.

- step 1, `Style` on the C backend: done (`4c3a3a1a`).
- step 2, Futures on typed IL: done (`cd87fffc`).
- step 3, Futures on the C backend: paused on `feat/c-futures` (one WIP commit `f3efad10`); closure captures are
  missing (`FLETC1511`) and no native run has been made.

### Packages and frogpkg

- done: see item 7. The registry deployment branch `origin/deploy/frogpkg-lan-20261206` is unmerged (deployment
  configuration, not language work).

### Studio

- done: `feat/studio-gaps` (`8df93c2e`: `std.fs.createFolder`, `on` usable as a name). No plan file exists.

## Design kept for the remaining work

### Native primitive static APIs (item 5)

Primitive types stay specialized runtime values, never heap-allocated wrappers; their native declarations are
metadata and callable surfaces only, with no boxing or virtual dispatch for ordinary operations.

- Native member descriptors gain `IsStatic`; `FletModuleBuilder` gains `NativeStaticMethod(...)` and
  `NativeStaticProperty(...)`; instance and static members live in separate lookup spaces.
- Static members resolve through a type receiver (`Int.parse(...)`); a static member through a value, or an
  instance member through a type, is rejected.
- `.fleti` declares them as:

```flet
native type Int {
    native static fun parse(text: String, radix?: Int): Int;
    native static fun tryParse(text: String, radix?: Int): Int?;
    native static property minValue: Int;
    native static property maxValue: Int;
}
```

- First coverage: `Int.parse`/`tryParse` with optional radix and the exact integer types, `Float.parse`/`tryParse`
  with `Float32`/`Float64`, `Bool.parse`/`tryParse`, limits and constants (`minValue`, `maxValue`, `infinity`, `nan`),
  and navigable native declarations for every built-in type.
- `parse` returns the non-nullable type and throws a structured format or range error; `tryParse` returns `T?` and
  never throws. Parsing is culture-invariant and identical on every backend (Goal 2).
- The standard module owns built-in members; third-party modules cannot add or replace members on built-in types.

### Native binding generation

`[FletModule]`, `[FletFunction]`, `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]` and
`[FletEvent]` generate, at build time and without reflection, the module registration, typed adapters, descriptors
with documentation and real-time/allocation policy, and a deterministic `obj/Froglet/interfaces/<module>.fleti`.
`RealTimeSafe` and `MayAllocate` are enforced contracts at the signature level (`FROGGEN115`), not proofs about C#
bodies. The manual `FletModuleBuilder` API remains the escape hatch and must produce identical descriptors and
behavior. Remaining: the versioned MSBuild task (item 6) and parity of generated bindings on the native backend.

### Standalone language, module-owned engine APIs

Froglet stays a standalone language: the compiler, backends, CLI and type system work without Core. Engine events
(`game.start`, `game.update`, `game.fixedUpdate`) belong to Core and are declared as `native event` in Core's
`.fleti`; real-time validation is driven by event metadata, not event names. `event` declares a typed contract, `on`
handles it, `emit` dispatches a Froglet-owned event synchronously; handlers run in source order. Every backend must
use the same backend-neutral event descriptor.

### Extension architecture (delivered; invariants to keep)

1. `froglet.fletproj` selects modules, startup and authorized features.
2. `include` resolves module availability and aliases; `use` activates authorized features.
3. Controlled parse shapes only: no arbitrary grammar, no per-plugin tokenization, no precedence rewrites.
4. Extension nodes never survive the lowering boundary; backends see only standard Froglet.
5. Lowering is deterministic, source-mapped, and uses the reserved `__froglet_` prefix for generated names.
6. Conflicts are errors; first-party features never silently override third-party ones.
7. Compiler, language server and editors read the same metadata.

### Structural risks

- `BytecodeCompiler.cs` still owns symbol resolution, stateful type analysis and expression lowering (item 4). Each
  extraction needs focused regression tests and parity across backends before the next one.
- Every backend added since July (C, JS, wasm, FletVm) multiplies the parity surface; Goal 2's differential corpus is
  the only guard against silent divergence.
- Work living only on unmerged branches or uncommitted worktrees (see "Unmerged work") is at risk of drifting from
  main; rebase or merge it before it ages.

## Unmerged work

| Branch | Content | State |
| --- | --- | --- |
| `feat/ccmel-next` | CCMEL D11–D13 | in progress |
| `feat/c-futures` | Futures on C | paused (`f3efad10`) |
| `feat/ribbit-editor` | Ribbit; web classes and slices | in progress |
| `origin/feat/frog-nativeaot` | `frog` as Native AOT | in progress (WIP) |
| `origin/feat/c-parallel-build` | parallel C build | unmerged |
| `origin/feat/fletvm-complete` | Flint and LSP on FletVm | unmerged |
| `origin/feat/selfhost-compiler` | self-host native-build fixes | WIP `48903476`, unverified |
| `origin/deploy/frogpkg-lan-20261206` | registry deployment | unmerged |
| `wasm-compute` (worktree `H:/lf-build/froglet-wasm`) | `@compute` to wasm | **uncommitted** |

## Maintenance Rule

Whenever a workstream lands, changes direction or stops, update in the same change:

- its line in "Status at a glance" and its section, with the merge hash or the branch;
- "Next Recommended Work" and the phase status it moves;
- `FROGLET_DELIVERED_FEATURES.md` for anything newly merged;
- the header date and main hash of this document.

One status per item: never leave an item both done and to do.
