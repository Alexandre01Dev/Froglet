# Froglet Implementation Roadmap

This document is the persistent implementation plan for Froglet.
It should be updated whenever a major phase is started, completed, or re-scoped.

Status convention:

- `[x]` means implemented and supported by code and regression evidence.
- `[ ]` means not implemented or not yet accepted across the required backends.
- A partially implemented phase contains both checked and unchecked acceptance items.
- Design rules and explanatory bullets do not use checkboxes because they are not implementation claims.

The complete positive inventory is maintained in `FROGLET_DELIVERED_FEATURES.md`. This roadmap is the authoritative
source for remaining work and dependency order.

## Reprioritization Notice

The implementation order was deliberately changed on July 18, 2026: JSON-driven language modding and external
syntax shortcuts are now the priority track. One delivered implementation replaces and regroups the former steps
6 (JSON packages and deterministic resolution), 9 (controlled plugin/handler contracts), 10 (controlled parse
hooks and the extension AST), and 11 (lowering, `use` shortcuts, and manifest-defined annotations). The generic
framework is delivered and proven by three external example features (`component`, `shared`, `singleton class`);
`core.ecs` is delivered (2026-11-21) as an ordinary package on this framework with no compiler change: a runtime
written in Froglet (`Examples/Froglet/ecs/ecs.flet`) and a JSON feature whose `component`, `system` and `query` lower
to ordinary declarations — thinner sugar than planned, because the declarative lowering cannot generate member
bodies or records (the gaps are listed in `Examples/Froglet/ecs/README.md`).

## Current Stage

- [x] Code/test/document audit and phase-status correction.
- [x] Deterministic physical `.fleti` generation in normal and design-time builds.
- [x] Editor handoff for generated-interface discovery.
- [x] Phase 4, stabilization Gate A, step 1 - one canonical native-interface model and renderer.
- [x] Native type/member/event attributes on the canonical model.
- [x] Gate A milestone: registered native-object shapes and alias-preserving native `ref` shapes.

The project remains in Phase 4 native metadata expansion, while Phase 1 IL closure continues as the next stabilization
track. The canonical interface contract now drives generated functions, handle-backed and registered-object native
types, constructors, members, properties, events, and alias-preserving invariant `ref` parameters.
Phase 2 AOT has not started, and Phase 5 executable syntax extensions must wait for the shared semantic contracts.

## Current Position

Delivered and verified:

- [x] Core parser, AST, bytecode compiler, and VM pipeline
- [x] Standalone VM execution
- [x] Dynamic IL backend for typed functions and module initializers
- [x] Object model foundations
- [x] Field modifiers: `const`, `readonly`, `private`
- [x] Classes, constructors, methods, value hooks, abstract classes, and interfaces
- [x] Single inheritance with `extends`
- [x] Multiple interface implementation with `: Interface1, Interface2`
- [x] Explicit `override` markers with inherited signature validation
- [x] Direct `super.method(...)` calls to base implementations
- [x] Dynamic object-method dispatch in VM and IL
- [x] Shared IL module artifacts for initialization and event handlers
- [x] IL coverage for collections, slices, iteration, native calls, and runtime callbacks
- [x] VM/IL parity tests for collections, loops, native members, and event state
- [x] Project manifest auto-includes via `froglet.fletproj`
- [x] Project startup and entry-point configuration with VM/IL runner parity
- [x] Value-semantic `struct` declarations in the VM and dynamic IL backend
- [x] Per-runtime `static` fields and methods on classes and structs
- [x] Direct, grouped, wildcard, and aliased source type imports with VM/IL parity
- [x] Versioned C# feature manifests, project permission flags, `use` activation, dependency/conflict validation, and an
  immutable compilation feature registry
- [x] Deterministic native interface generation under `obj/Froglet/interfaces` in normal and design-time builds
- [x] One canonical serializable native-interface model and renderer shared by runtime and generated modules

Remaining major scope:

- [ ] True AOT backend
- [ ] Broader package alias rules and native module type imports
- [ ] Native primitive static members such as `Int.parse` and `Float.tryParse`
- [x] Registered native-object shapes and alias-preserving multi-`ref` adapters, with VM/IL parity
- [x] JSON packages with deterministic resolution, versions, dependencies, and permission validation
- [x] Controlled parser hooks, the intermediate extension AST, declarative lowering, JSON-defined annotations,
  and explicitly registered versioned lowering handlers
- [ ] Runtime and native executable plugin interfaces beyond the compiler lowering-handler contract
- [x] `core.ecs` shipped as an external package on the delivered framework (`Examples/Froglet/ecs`)
- [ ] Language server architecture
- [ ] Final diagnostics pass
- [ ] Full spec hardening

## Audited Phase Matrix

This matrix records the July 18, 2026 code-and-test audit. Written status claims were accepted only when the
implementation and regression tests agreed.

### Phase 1 audit: Solid IL Backend

- Stage: active stabilization.
- [x] Every currently declared opcode has a lowering case.
- [x] Typed functions, shared modules, events, exceptions, collections, refs, objects, and statics execute in IL.
- [x] Every inference rejection and whole-module fallback carries a stable `FLETIL` code, category, support level,
  and source location, published through the authoritative `FletIlSupportMatrix`.
- [ ] Every fallback classified as temporarily limited is closed or promoted to an explicitly accepted policy.
- Evidence: `Froglet/Compilation/Il/TypedBytecodeLowerer.cs` handles every opcode currently declared in
  `Froglet/Bytecode/OpCode.cs`; `DynamicMethodEmitter.cs` emits the shared module; `IlCompilationTests.cs`,
  `FrogletCommandRunnerTests.cs`, and `FrogletIlScriptRuntimeTests.cs` cover typed functions, whole modules, Core
  callbacks, exceptions, collections, refs, objects, statics, and VM/IL parity.
- Obsolete text corrected: missing opcode coverage is no longer the main IL task. The 59 current opcodes all have
  lowering cases.
- [ ] Remaining acceptance criteria: remove the broad whole-module VM fallback when a supported mixed strategy
  exists, close or explicitly accept the remaining temporarily limited reason codes, preserve source-mapped native
  failures, and keep platforms without dynamic code on VM or future AOT explicitly (`FLETIL1001`).

### Phase 2 audit: True AOT Backend

- Stage: not started.
- [ ] Persistent AOT artifact emitter.
- [ ] VM/IL/AOT contract and behavior parity.
- Evidence: `FletIlCompiler.cs` emits in-memory dynamic methods only; no persistent C#, assembly, or native artifact
  emitter exists. AOT appears only in contracts and future-facing documentation.
- [ ] Remaining acceptance criteria: emit a persistent artifact from the shared lowered model, implement
  `IFletRuntimeExports`, events, exceptions, refs, value copies, and native boundaries, then add VM/IL/AOT parity.

### Phase 3 audit: More Mature Type System

- Stage: VM/IL milestone delivered; AOT parity remains.
- [x] Nullable/default/collection, struct, static, ref, and definite-assignment rules for VM and IL.
- [x] Inherited value-method and final-override policy: equality hooks are final across a hierarchy
  (`FLET1439`), interfaces cannot declare equality contracts (`FLET1440`), and `toString` stays overridable.
- [ ] Persistent AOT typed-export parity.
- Evidence: `BytecodeCompiler.cs`, `FletTypeFacts.cs`, and the runtime implement `T?`, `?.`, `??`, `??=`, narrowing,
  definite assignment, default construction, `Optional<T>`, typed Lists/Maps, structs, statics, and refs.
  `TypeAnnotationTests.cs`, `ClassTests.cs`, `ReferenceTests.cs`, `CollectionTests.cs`, and `IlCompilationTests.cs`
  provide regression and parity coverage.
- Obsolete text corrected: nullable rules, default initialization, and try-variable promotion were still listed as
  missing even though their implementation and tests were present.
- [ ] Remaining acceptance criteria: carry the same typed export/value contracts into true AOT and keep
  diagnostics/editor metadata aligned. The inherited value-method/final-override policy is delivered
  (`FLET1439`/`FLET1440` with regression coverage in `ValueRealtimePolicyTests.cs`).

### Phase 4 audit: Standard Library and Metadata Model

- Stage: active implementation.
- [x] Module descriptors, events, manifests, project startup, generated functions, and physical `.fleti` output.
- [x] Transitive real-time analysis covers emitted source-event handler groups, static method calls, and
  `super` calls; generator policy checks reject contradictory native-constructor policies (`FROGGEN115`).
- [ ] Primitive static APIs, packages, and executable plugins.
- Evidence: `FletModuleBuilder`, native descriptors, `FletLibraryInterfaceGenerator`, Core/standard `.fleti` files,
  source/native events, imports/includes/aliases, `froglet.fletproj`, startups, feature permissions, and generated
  `[FletModule]`/`[FletFunction]` adapters and handle-backed/registered-object native attributes are executable and
  tested. `Froglet.Sdk.targets` now writes generated
  interfaces from the source-generator model to `obj/Froglet/interfaces` during normal and design-time builds.
  `Froglet.InterfaceModel` supplies the shared serializable contract and deterministic renderer.
- Obsolete text corrected: this phase was marked wholly planned despite delivered events, manifests, aliases,
  startups, feature activation, descriptors, and interface generation foundations.
- [ ] Remaining acceptance criteria: native static primitive APIs; JSON
  package manifests/version resolution; executable plugin contracts;
  and complete module-scoped editor consumption.

### Phase 5 audit: Syntax Extensions and Lowering

- Stage: the generic JSON modding framework is delivered; first-party `core.ecs` is delivered as a package.
- [x] Feature authorization, permissions, dependencies, conflicts, immutable activation, and `use`.
- [x] JSON package discovery/resolution, controlled parse shapes, the intermediate extension AST,
  backend-neutral declarative lowering with source mapping, JSON-defined annotations, and explicitly
  registered versioned lowering handlers.
- [x] `core.ecs` (`component`, `system`, `query`) shipped as an external package on this framework:
  `Examples/Froglet/ecs` (runtime in Froglet, VM/IL/native identical, `Tests/Froglet.Tests/EcsPackageTests.cs`).
- Evidence: `Froglet/Extensions` (package model, JSON reader, resolver, active syntax set, pipeline, lowerer,
  handlers), `Parser.Extensions.cs`, `ExtensionSyntaxNodes.cs`, the example package under
  `Examples/Froglet/packages`, and `Tests/Froglet.Tests/LanguageModdingTests.cs` (21 tests, including VM/IL
  parity for lowered programs and the extension-node boundary).
- [ ] Remaining acceptance criteria: extend the lowered-declaration templates as package needs grow (core.ecs needs
  record declarations, generated member bodies, `extends`, and expression templates beyond literal-name calls —
  see `Examples/Froglet/ecs/README.md`), and connect the shared editor consumption of package metadata.

### Phase 6 audit: Diagnostics Pass

- Stage: diagnostic families delivered incrementally; systematic completion pass remains.
- [x] Diagnostics for current types, imports, manifests, features, objects, refs, events, and runtime errors.
- [ ] Systematic span/message review and package, extension, AOT, and shared-LSP diagnostics.
- Evidence: stable diagnostics exist for types, imports, manifests, features, objects, refs, events, runtime errors,
  and real-time rules throughout `BytecodeCompiler.cs`, project loading, and the tests.
- Obsolete text corrected: the phase was marked planned even though substantial diagnostic families are delivered.
- [ ] Remaining acceptance criteria: systematic message/span review, project/package and extension diagnostics, AOT
  diagnostics, and shared language-server publication.

### Phase 7 audit: Tests and Spec Completion

- Stage: broad regression foundation delivered; completion follows the remaining backends and ecosystem work.
- [x] Automated VM/IL, Core, manifest, generated-binding, native-interface, event, and type-system coverage.
- [x] Maintained spec, READMEs, examples, roadmap, and plugin handoff.
- [ ] AOT/package/extension/LSP coverage and final specification reconciliation.
- Evidence: `Tests/Froglet.Tests`, `Tests/Froglet.GeneratorIntegration`, and `Tests/Core.Tests` cover the VM, dynamic
  IL, manifests, modules, generated bindings, native interfaces, events, types, and Core separation. The spec,
  runtime README, generator README, examples, roadmap, and plugin handoff are maintained in the repository.
- Obsolete text corrected: the phase was marked planned despite a broad automated suite and extensive documentation.
- [ ] Remaining acceptance criteria: true AOT parity and snapshots, package/extension/LSP coverage, final spec grammar
  reconciliation, and removal of stale limitations as milestones land.

## Engineering Assessment and Stabilization Plan

Froglet is a serious compiler implementation beyond the prototype stage, but it is not production-complete. The VM
is the most mature execution path, dynamic IL is an advanced beta with broad feature coverage, and native binding
generation is a usable foundation. Persistent AOT, packages, executable plugins, extensible lowering, and the shared
language server remain development work and must not be presented as delivered features.

Current engineering strengths:

- The standalone language remains separated from Core-owned engine APIs.
- VM and dynamic IL share observable contracts and have broad parity coverage for the implemented language surface.
- IL fallback is explicit at the runner boundary instead of being hidden inside individual opcodes.
- Native binding generation is build-time, deterministic, trimming-friendly, and does not require runtime reflection.
- Public native contracts are materialized as `.fleti` files for compiler and editor consumption.
- The automated suite covers the language, generated bindings, build integration, and Core separation.

Current structural risks and required responses:

1. `BytecodeCompiler.cs` owns too many semantic responsibilities. Incrementally extract symbol collection, type
   resolution, control-flow/definite-assignment analysis, and backend-neutral lowering without changing behavior.
   Each extraction requires focused regression tests and VM/IL parity before the next responsibility moves.
   Delivered so far: constructor definite-assignment flow and statement-termination analysis live in
   `Froglet/Compilation/Semantics/ControlFlowAnalyzer.cs`, pure type-analysis facts live in
   `Froglet/Compilation/Semantics/TypeAnalysisFacts.cs`, and the explicit backend-neutral
   `Froglet/Compilation/Lowering/FletLoweredModule.cs` model (function extents, declaration-order event groups,
   conservative reachability) is consumed by both the VM and the dynamic IL compiler. Symbol resolution, the
   remaining type analysis, and expression lowering still live in `BytecodeCompiler.cs`.
2. Dynamic IL still depends on inference that can reject an otherwise executable VM module. The undifferentiated
   fallback is replaced: every rejection now reports a stable `FLETIL` reason code with category, support level, and
   source location through the reportable `FletIlSupportMatrix`, and the untyped callee-parameter fallback is closed
   with parity tests. Do not call IL complete while a supported language construct can still move the whole module
   to the VM; the remaining temporarily limited codes are the authoritative closure worklist.
3. VM, IL, and future AOT do not yet consume one fully specified lowered semantic model. Define the shared symbol and
   lowered-operation contracts before building the persistent AOT emitter or adding ECS syntax sugar.
4. The generated and runtime `.fleti` paths now use the same dependency-free `Froglet.InterfaceModel` model and
   renderer. Keep future function, type, member, and event metadata on that contract so formatting cannot split again.
5. The inline MSBuild writer is operational but is a relatively fragile long-term integration point. Keep it for the
   current slice, then move the task to a versioned, directly testable task assembly once the interface model settles.
6. Documentation drift, nullable warnings, and generated build artifacts in the worktree reduce audit confidence.
   Add documentation/snapshot checks, remove the remaining test nullable warnings, and define repository hygiene for
   build outputs without deleting or rewriting unrelated user changes.

Stabilization gates, in order:

- Gate A - native metadata convergence:
  - [x] Descriptors, generated adapters, and `.fleti` rendering consume one canonical model and renderer.
  - [x] Implement handle-backed native type/member/event attributes and deterministic generated contracts.
  - [x] Implement direct native-object adapters and alias-preserving invariant `ref`.
- Gate B - IL support map: delivered classification milestone. Every inference rejection now carries a stable
  `FLETIL` reason code with category, support level, and source location, and `FletIlSupportMatrix` is the
  authoritative machine-readable matrix. The untyped callee-parameter fallback is closed. Remaining Gate B work:
  close or explicitly accept the temporarily limited codes and use the matrix to define shared lowering
  requirements in Gate C.
- Gate C - compiler semantic boundaries: introduce explicit symbol and lowered-operation contracts and split the
  corresponding responsibilities out of `BytecodeCompiler.cs` with behavior-preserving tests. Complete IL closure
  against these contracts while retaining explicit VM selection for platforms without dynamic code.
  First slice delivered: `ControlFlowAnalyzer` (constructor definite assignment, statement termination),
  `TypeAnalysisFacts` (pure type facts), and the shared `FletLoweredModule` consumed by the VM (event dispatch)
  and the IL compiler (extents, reachability, event grouping) with structural regression tests.
- Gate D - build and tooling hardening: replace the inline writer when justified, publish generated-interface items
  consistently to consumers, and validate normal, incremental, clean, and design-time builds.
- Gate E - first persistent AOT vertical slice: emit an artifact from the shared lowered model and prove the same
  exports, errors, events, refs, native calls, and value-copy behavior as VM and IL before broadening coverage.
- Gate F - ecosystem expansion: implement packages/version resolution, executable plugins, controlled syntax hooks,
  lowering, the shared language server, and finally first-party ECS sugar. ECS syntax must not precede the shared
  semantic and lowering contracts.

These gates are readiness boundaries, not claims that an entire phase becomes complete after one vertical slice.

## Guiding Principle

Froglet should stay simple for users while becoming more powerful internally.
New advanced features should lower to the standard Froglet AST so that:

- the VM stays generic
- IL stays generic
- AOT stays generic
- editor tooling shares the same source of truth

Every public library or module feature must also have a source-visible contract:

- a feature implemented in C# or native code must expose a generated or maintained `.fleti` declaration using
  `native` declarations
- a feature implemented in Froglet must expose its public declarations from readable `.flet` source using `export`
- manifests may select and combine these contracts, but they must not be the only place where callable functions,
  types, members, events, or annotations are described
- the compiler, language server, JetBrains plugin, and VS Code extension must consume the same declarations rather
  than maintaining hidden editor-only symbol lists
- Ctrl+Click must lead to the `.flet` implementation when source is available, or to the `.fleti` native interface
  when the implementation cannot be shown
- intrinsic language syntax and operators are the only exception; they belong to the language specification and
  shared machine-readable syntax metadata rather than a library interface

## Phase Plan

### Phase 1: Solid IL Backend

Status: Partially implemented. All current opcodes have lowering cases; broad whole-module fallback and non-dynamic
platform coverage still need a formal completion strategy.

Goals:

- Make whole-file IL execution reliable
- Expand IL support coverage for existing Froglet features
- Keep VM fallback only for explicitly classified unsupported cases
- Give each inference rejection and fallback a stable reason code that tests and tooling can observe
- Preserve source-mapped diagnostics and stable runtime behavior

Completed in the current implementation slice:

- [x] Whole-file IL execution handles user-defined object methods with concrete arguments.
- [x] Void-returning object methods use a dedicated null conversion in generated IL.
- [x] Module-initializer regression coverage includes typed object calls and Void methods.
- [x] Command-runner coverage proves the standalone `--mode il` path stays on IL for this script class.
- [x] Shared IL module compilation covers module initialization and event handlers.
- [x] VM/IL parity covers List/Map state, loops, native members, and event callbacks.
- [x] Whole-file standalone IL compiles declared non-Core events without a VM fallback.
- [x] Core window scripts use the shared IL artifact for `game.start`, `game.update`, and `game.fixedUpdate`.
- [x] Non-graphical examples have been checked in IL.
- [x] `try`, typed `catch`, `throw`, and cleanup unwinding emit native .NET exception regions without VM fallback.
- [x] VM/IL parity covers custom Error subclasses, multiple catches, `finally`, `defer`, and `using`.
- [x] Every IL rejection produces a structured `FletIlFallbackReason` with a stable `FLETIL` code, category,
  support level, function, construct, and source-mapped location.
- [x] `FletIlSupportMatrix` publishes the authoritative supported/rejected/temporarily-limited matrix and is
  locked by completeness tests.
- [x] Calling a function with untyped parameters no longer forces a whole-module VM fallback; the call site boxes
  its arguments into the dynamic representation, with VM/IL parity coverage.
- [x] The standalone runner prints the classified `FLETIL` reason before announcing an explicit VM fallback, with
  runner regression coverage proving the selected backend.

Exit criteria:

- [x] Main non-graphical examples intended for typed execution run in IL.
- [x] Object dispatch, inheritance, and typed calls have VM/IL regression coverage.
- [x] IL and VM produce consistent visible behavior for the covered surface.
- [x] Every fallback reason is classified and documented with a stable code, category, and support level.
- [ ] Every user-reachable fallback code is covered by its own targeted test (representative request,
  type-inference, promotion, runtime-contract, and closure reasons are covered today).
- [ ] No supported construct falls back only because the whole-module inference result is opaque (the untyped
  callee-parameter fallback is closed; over-approximated object-method and value-hook reachability remains).

### Phase 2: True AOT Backend

Status: Not implemented

Goals:

- Add ahead-of-time Froglet compilation as a first-class backend
- Define and reuse the same lowered Froglet model as VM and IL before implementing the persistent emitter
- Support exportable generated C# or a buildable AOT artifact path
- Prepare hot reload and caching architecture around generated artifacts

Exit criteria:

- [ ] Froglet code can be compiled without relying on runtime dynamic IL generation.
- [ ] AOT output is valid for standalone execution or engine integration.
- [ ] The first vertical slice implements the same export, error, event, ref, native-call, and value-copy contracts.
- [ ] VM, dynamic IL, and AOT parity tests compare behavior from the same lowered semantic input.

### Phase 3: More Mature Type System

Status: Partially implemented. The VM/dynamic-IL milestone is delivered; persistent AOT parity and a few final object
model rules remain.

Initial implementation completed:

- [x] `T?` nullable syntax is parsed in declarations, parameters, returns, and generic arguments such as `List<Int?>`.
- [x] Declarations may omit their initializer when a safe default exists.
- [x] Numeric, Boolean, nullable, List, and Map values implement their documented safe defaults.
- [x] Eligible classes support default construction through field defaults or parameterless `init()`.
- [x] `List<T>()` constructs an empty mutable typed List.
- [x] `??` provides typed fallback and `??=` assigns only when an optional value is Null.
- [x] `const`, `ref`, untyped, and non-defaultable non-nullable declarations require an initializer.
- [x] Mutable collection field defaults are independent for every object instance in VM and IL.
- [x] `Any` is non-nullable and `Any?` represents a dynamic value that may be Null.
- [x] `?.` short-circuits nullable access and null comparisons narrow values.
- [x] `if (value is Type binding)` exposes a narrowed binding.
- [x] Ordered catches and `finally` execute consistently in VM and IL.
- [x] `defer` and `using` clean up during exception unwinding; `using` requires `Disposable`.
- [x] Structs copy at variable, assignment, argument, return, field, and collection boundaries.
- [x] `ref` parameters and aliases preserve mutation of the original value.
- [x] Struct equality, hashing, and display are structural by default, with explicit value hooks supported.
- [x] Structs may implement interfaces but cannot be abstract or extend a base class.
- [x] Static fields and methods use declaring-type access and one storage location per Froglet runtime.
- [x] Static methods have no `this`, dynamic dispatch, abstract form, or instance override behavior.
- [x] VM/IL parity covers struct copies, `ref`, structural Map keys, and static state.
- [x] The C# generator recognizes `export struct` and emits a safe runtime-handle proxy.
- [x] Exported types expose `FletTypeHandle`, `FletStaticFieldHandle`, and `FletStaticMethodHandle` contracts.
- [x] Generated C# bindings expose static members through a separate `TypeNameFletType` facade.
- [x] Static struct fields and non-ref method arguments preserve value copies across the VM/C# boundary.
- [x] VM and generated IL implement the same backend-neutral `IFletRuntimeExports` handles.
- [x] Whole-file IL roots exported object/static methods that are not otherwise reachable from Froglet source.
- [x] Generated IL supports C# `ref` write-back, handle invalidation, struct copies, and explicit context disposal.
- [x] `Optional<T>` is an allocation-free explicit view of `T?`, with construction, `hasValue`, `value`,
  and `orElse`
- [x] `Map<K, V>` supports default/explicit construction, typed access and mutation, nullable `get`, and typed key
  iteration
- [x] Mutable `List<T>` and `Map<K, V>` are invariant; raw forms remain gradual compatibility forms.
- [x] Constructor definite assignment follows `try`, ordered catches, `finally`, returns, and throws.
- [x] Direct `try` declarations are promoted only when every catch definitely returns or throws.
- [x] VM/IL parity covers explicit Optional values and typed Maps.

Still required in this phase:

- [ ] Implement the same typed export contract for persistent true AOT artifacts.

Goals:

- Improve object assignability and interface/class rules
- Add clearer numeric conversion and promotion rules
- Tighten generic collection typing
- Improve return, override, and constructor typing rules
- Define final override requirements and inherited value-method rules
- Clarify `equals`, `hashCode`, and `toString` behavior across inheritance
- Add Froglet value types with `struct`, including value-copy and `ref` semantics
- Add `static` fields and methods with one storage location per class
- Define default initialization for primitive values, collections, structs, and classes
- Define explicit default construction through field initializers and parameterless `init()`
- Distinguish `T`, `T?`, `Any`, and `Any?` in declarations, calls, fields, and generics
- Keep `T?` as the lightweight language syntax and reserve explicit `Optional<T>` for APIs needing presence operations
- Define when `Optional<T>` is useful for serialization, generic APIs, and explicit `hasValue`/`value` handling
- Keep error-with-value APIs separate through a future `Result<T, E>` type rather than overloading `T?`
- Add nullable flow analysis and safe access operators such as `?.`, `??`, and `??=`
- Reject ambiguous nullable forms such as `var?`, `var x = null`, and nested `T??` syntax
- Keep null-forgiving `!!` out of the safe language surface
- Prepare the type model needed by metadata-driven APIs

Default initialization rules to specify:

- `Int i;` initializes to `0`; `Float` to `0.0`; `Bool` to `false`
- `Int? i;` initializes to `null`
- `List<T> list;` is equivalent to `List<T>()` and remains logically mutable
- Immutable collections use an explicit type or constructor such as `ReadOnlyList<T>` and `List.unmodifiableList()`
- A class is default-constructible only when its field initializers or a parameterless `init()` define a valid instance
- `Player p;` is an error when `Player` has no default construction path; `Player? p;` is valid and equals `null`
- Every constructor must initialize required non-nullable fields
- `const` declarations always require an explicit compile-time value

The compiler may optimize empty mutable collections internally, but syntax must not silently change their mutability.

Structured errors and cleanup rules:

Delivered:

- [x] `Error`, `throw expression`, `try/catch`, and `on runtime.error(error: Error)` execute in the VM.
- [x] Thrown values normalize into `Error` values with `code`, `message`, and `filePath`.
- [x] Local catches receive explicit Froglet throws and VM/native failures across Froglet calls.
- [x] `throw;` rethrows the current error without losing its code, message, or source context.
- [x] `on runtime.error` observes uncaught failures without suppressing them.
- [x] `defer` runs in last-in-first-out order on normal scope exit and loop/function exits.
- [x] `using Type name = expression { ... }` lowers to scoped `dispose()` cleanup.
- [x] Ordered typed catches, `finally`, and error type bindings execute in VM and native IL.
- [x] `defer` and `using` execute during throw/unwind and normal control flow.
- [x] `Disposable` is a built-in interface requiring parameterless `dispose()`.
- [x] Generated IL preserves custom Error objects and normalizes CLR failures into Froglet Error values.

Still required before error handling is complete:

- [ ] Add AOT exception-region emission when the true AOT backend is introduced.

Current rules that the future AOT backend must preserve:

- A `catch` binding is local to its catch block. `throw;` inside a catch rethrows the currently handled error without losing its source context.
- Variables declared directly in a `try` block may be used after it only when every catch path terminates with `return` or `throw`. This is a compile-time flow rule, not a separate syntax form.
- `defer expression;` runs on normal scope exit, `return`, `throw`, `break`, or `continue`, in last-in-first-out order.
- `using Type name = expression { ... }` requires the standard `Disposable` contract and disposes at block exit.
- `Error` is the shared base class. It provides `code`, `message`, and `filePath`; specialized errors such as
  `AssetError`, `NetworkError`, and `IndexError` may add structured context.
- `if (error is AssetError assetError) { ... }` is the concise, type-safe way to distinguish subclasses without a
  separate cast.
- Error classes are ordinary Froglet classes, not ECS components. Core may optionally adapt an unhandled error into an `ErrorEvent` for editor UI, telemetry, or game-level recovery.
- Neither `defer` nor `using` is a memory-management primitive. They deterministically release resources such as files, sockets, native buffers, or graphics handles; the managed garbage collector continues to own object memory.
- Entering a `try` must not allocate. Exceptions remain exceptional control flow and must not be used for normal `game.update` logic; throwing/catching is intentionally treated as an expensive path for real-time code.
- `free` is reserved for a future explicitly unsafe native-memory API and is not part of normal Froglet resource management. `use` is not used as a cleanup keyword because its lifecycle semantics are ambiguous.

Exit criteria:

- The type checker is predictable enough to drive both compiler diagnostics and IDE support

### Phase 4: Standard Library and Metadata Model

Status: Partially implemented. Module descriptors, `.fleti`, module-owned events, imports/includes/aliases,
project startup, feature permissions, and generated function bindings are delivered; packages, primitive static APIs,
native type/member attributes, and executable plugins remain.

Goals:

- Define richer metadata for standard modules and engine modules
- Support module-provided API docs, signatures, comments, and editor data
- Remove hard-coded engine event names and real-time policies from the Froglet compiler and runtime
- Make engine events, functions, native types, and feature rules available only through enabled modules
- Add native static methods and properties to built-in and module-provided types
- Provide navigable native type declarations for every primitive type without introducing runtime wrapper objects
- Extend `froglet.proj` so projects can enable named feature manifests
- Introduce first-party manifest loading for Core-driven features
- Support compile-time module aliases with `include ... as ...`
- Define the difference between module inclusion, global member exposure, and feature activation with `use`
- Define project startup configuration: root execution, a named function, an event, or a specific file
- Allow CLI startup options to override project defaults deterministically

#### Native primitive types and static APIs

Primitive types remain specialized runtime values rather than heap-allocated wrapper classes. Their native type
declarations are metadata and callable API surfaces only; they must not introduce boxing, object allocation, or
virtual dispatch for ordinary primitive operations.

The native registration model should gain an explicit static-member distinction:

- add `IsStatic` to native member descriptors and pending registrations
- add `FletModuleBuilder.NativeStaticMethod(...)` and `NativeStaticProperty(...)`
- keep instance and static members in separate lookup spaces
- resolve native static members through a type receiver such as `Int.parse(...)`
- reject static members through values and instance members through type receivers
- preserve direct native calls in VM, dynamic IL, and true AOT without creating primitive wrapper objects

Library interface files should expose the same distinction with declarations such as:

```flet
native type Int {
    native static fun parse(text: String, radix?: Int): Int;
    native static fun tryParse(text: String, radix?: Int): Int?;
    native static property minValue: Int;
    native static property maxValue: Int;
}
```

Initial standard-library coverage should include:

- `Int.parse` and `Int.tryParse`, with an optional radix
- equivalent parsing APIs for exact integer types (`Int8` through `UInt64` and `Byte`)
- `Float.parse`, `Float.tryParse`, and equivalents for `Float32` and `Float64`
- `Bool.parse` and `Bool.tryParse`
- documented numeric limits and relevant constants such as `minValue`, `maxValue`, `infinity`, and `nan`
- navigable native declarations for `Bool`, every numeric type, `String`, `List`, `Map`, `Optional`, and other
  standard built-ins, even when a type initially has no callable members

`parse` should return the requested non-nullable type and throw a structured format or range error when conversion
fails. `tryParse` should return `T?` and use `null` for invalid or out-of-range input without throwing. Parsing rules
must be culture-invariant and documented consistently across VM, IL, AOT, generated interfaces, and editor tooling.

The shared metadata and both editor plugins must support completion, hover, signature help, diagnostics, and
Ctrl+Click navigation for native static members. The standard module owns built-in primitive members initially;
third-party modules should not silently add or replace members on built-in types because import-order-dependent
extension conflicts would make code unpredictable.

#### Attribute-Driven Native Binding Generation

Status: In progress. `[FletModule]` and `[FletFunction]` generate typed runtime registration, descriptor metadata,
and a deterministic physical `.fleti` during normal and design-time builds. Native type/member/event attributes
remain planned.

Native C# libraries should be able to expose Froglet APIs without manually reading or constructing `FletValue`:

```csharp
[FletModule("math", Version = "1.0.0")]
public static partial class MathModule
{
    /// <summary>Clamps a value between two limits.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static double Clamp(double value, double minimum, double maximum) =>
        Math.Clamp(value, minimum, maximum);
}
```

An incremental C# source generator must produce, at build time:

- the `IFletModule` registration implementation and immutable native descriptors
- strongly typed `FletValue` argument/return adapters with arity and runtime boundary checks
- documentation and parameter metadata from XML comments and C# symbols
- real-time and allocation-policy metadata
- deterministic metadata consumed by an MSBuild target that writes the module `.fleti`
- trimming/AOT-safe registration with no runtime reflection or assembly scanning

Delivered in the first milestone:

- [x] Generated `IFletModule` registration is exposed as `ModuleType.FrogletModule`.
- [x] Scalar, nullable scalar, optional parameter, String, and Void adapters are generated.
- [x] Exact signed/unsigned fixed-width numeric metadata is generated.
- [x] XML summary and parameter documentation flow into native descriptors.
- [x] `RealTimeSafe` and `MayAllocate` descriptor metadata is generated.
- [x] Module/interface names are deterministic and diagnostics `FROGGEN101` through `FROGGEN106` are defined.
- [x] VM and typed IL parity tests cover generated native calls.
- [x] The source-generator model produces deterministic `obj/Froglet/interfaces/<module>.fleti` output.
- [x] Normal/design-time builds preserve UTF-8 without BOM, LF, stale cleanup, and unchanged-file reuse.
- [x] Tests compare descriptor/interface equality and a stable physical-content snapshot.
- [x] Runtime and generated modules map to one dependency-free canonical interface model and renderer.
- [x] `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]`, and `[FletEvent]` generate canonical
  descriptors, adapters, events, and `.fleti` declarations.
- [x] `FROGGEN107` through `FROGGEN114` diagnose invalid and duplicate native types, constructors, members, and events.
- [x] JetBrains and VS Code consume generated `.fleti` native types, constructors, members, properties, and events.

Generator delivery checklist:

- [x] Replace duplicated interface formatting with one canonical serializable model and renderer.
- [x] Add `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]`, and `[FletEvent]`.
- [x] Support registered native object shapes and alias-preserving multi-`ref` adapters.
- [x] Add analyzer checks for obvious signature-level violations of declared real-time/allocation policies
  (`FROGGEN115` rejects `RealTimeSafe = true` and `MayAllocate = false` on native constructors); proving
  arbitrary C# method bodies remains intentionally out of scope.
- [ ] Move the interface writer to a versioned MSBuild task assembly after the canonical model is stable.
- [ ] Extend parity coverage to the true AOT backend when it is available.

The initial attribute surface should include:

- `[FletModule]`
- `[FletFunction]`
- `[FletType]`
- `[FletConstructor]`
- `[FletMethod]`
- `[FletProperty]`
- `[FletEvent]`

The default scalar mapping should be deterministic: `bool -> Bool`, signed and unsigned fixed-width C# integers to
their matching Froglet types, `float -> Float32`, `double -> Float64`, `string -> String`, `void -> Void`, and nullable
`T? -> T?`. Native object classes require an explicit `[FletType("Name")]` contract. Unsupported generic, pointer,
delegate, ambiguous overload, and unregistered object shapes must produce build diagnostics rather than falling back
to `Any` silently. Optional C# parameters become optional Froglet parameters when their defaults are representable.
`ref` support must preserve Froglet's explicit invariant ref contract; arbitrary `out` parameters are not implicitly
converted into return tuples.

The generated type/member surface supports both representations. A handle-backed native type is a static class whose
constructor returns a positive `long` and whose members receive that hidden handle. A registered-object type is a
non-static `[FletType]` class with an attributed CLR constructor or typed factory, instance methods, and instance
properties. Its instances are stored per host with stable identity; generated adapters use typed generic registration
and never scan assemblies or reflect over members. Functions and methods may expose multiple scalar, nullable, or
registered-object `ref` parameters. One cell is allocated per distinct Froglet target, CLR aliasing is preserved, and
successful values write back identically in VM and IL. `out`, `in`, `params`, ref constructors/events, and
`MayAllocate = false` ref adapters remain rejected.

Generated interfaces are written deterministically under `obj/Froglet/interfaces/<module>.fleti`. The interface
carrier, host descriptor metadata, and executable adapter come from the same source-generator model, and integration
tests compare the physical file with `FletLibraryInterfaceGenerator`. JetBrains, VS Code, and the future language
server share the generated interface contract. JetBrains and VS Code now use it for completion, hover, signature help,
and Ctrl+Click; the future language server should do the same. Copying or packing the generated item remains a
consuming-library policy.

`RealTimeSafe = true` and `MayAllocate = false` are enforceable API contracts, not proof that arbitrary C# is safe.
The generator/analyzer should reject known incompatible signatures and flag obvious allocations where possible;
native authors remain responsible for the implementation. Native exceptions must be normalized through the standard
Froglet `Error` boundary with source context.

The manual fluent/module-builder API remains the required escape hatch for dynamic registrations and advanced host
integration. Generated and manual modules must produce the same descriptors, `.fleti` declarations, VM behavior,
IL behavior, and future AOT behavior. Snapshot tests should compare generated interfaces and descriptor tables, while
runtime tests should verify conversions, nullable/default parameters, refs, errors, native objects, and events.

#### Standalone language and module-owned engine APIs

Froglet must remain a standalone language. The compiler, VM, IL backend, AOT backend, CLI, and type system must work
without Core or any game-engine module. The language owns only general mechanisms such as declarations, functions,
classes, values, control flow, `on` handler syntax, event compilation/dispatch, and structured runtime errors. It must
not intrinsically own game-loop, window, input, rendering, ECS, asset, physics, or editor concepts.

Engine-specific contracts currently recognized by the Froglet layer must be migrated out of it. In particular:

- move `game.start`, `game.update`, and `game.fixedUpdate` ownership from Froglet hosting constants to a Core module
  or Core feature manifest
- remove direct `FletEventNames.GameUpdate` / `GameFixedUpdate` checks from compiler real-time analysis
- let event metadata declare parameter types, documentation, delivery phase, real-time status, allocation policy, and
  optional scheduling information
- let Core dispatch its own registered events through the backend-neutral Froglet event mechanism
- keep `runtime.error` as a language/runtime lifecycle contract unless it is later generalized behind an always
  available runtime manifest
- move every engine-specific function and native type behind its owning module, including window, input, sprite,
  rendering, ECS, physics, audio, assets, and scene APIs
- audit shared editor metadata so engine symbols are not globally available when their module or feature is disabled

The module registration model should support event descriptors alongside native functions and members, for example:

```csharp
module.Event(
    "game.update",
    parameters: [new FletEventParameterInfo("dt", "Float")],
    realTime: true,
    mayAllocate: false,
    summary: "Runs once per rendered frame.");
```

The exact C# API may change, but event semantics must come from registered module metadata rather than string checks
inside the compiler. The same descriptor must drive compile-time validation, VM/IL/AOT dispatch, real-time
diagnostics, generated `.fleti` declarations, and editor tooling.

Expected availability rules:

- a plain Froglet file can run arithmetic, functions, classes, collections, and root code with no engine dependency
- the standard library may remain the default library selected by project policy, but it is not an engine dependency
- `include core` or a more focused include such as `include core.game` makes the corresponding Core APIs available
- `on game.update(dt: Float)` is valid only when the owning Core module/feature is enabled
- disabling or omitting Core removes its events and APIs from completion and produces a clear unavailable-module
  diagnostic instead of silently accepting an engine-specific global symbol
- third-party C# modules may register their own typed event namespaces without changing Froglet source code
- local/user-defined event contracts should use a standard language declaration or project metadata mechanism rather
  than relying on undeclared magic names

#### Source-visible event contracts

Froglet needs three separate standard constructs:

- `event` declares a typed event contract
- `on` declares a handler for a visible event contract
- `emit` dispatches a Froglet-implemented event

A Froglet module should be able to declare and implement an event entirely in `.flet`:

```flet
module combat

export event damaged(target: Entity, amount: Int)

fun applyDamage(target: Entity, amount: Int): Void {
    emit damaged(target, amount)
}
```

Consumers resolve the declaration through a normal include and may omit repeated parameter types in the handler
because the event contract supplies them:

```flet
include combat as combat

on combat.damaged(target, amount) {
    print(target, "lost", amount)
}
```

Explicit handler annotations may be accepted, but they must exactly match the declared event signature. Event
parameters cannot use `ref`, and an event has no return value. A `struct` or class can be used as the single payload
when a domain event needs a named reusable data shape:

```flet
export struct DamageEvent {
    Entity target
    Int amount
}

export event damaged(event: DamageEvent)
```

C#-implemented or engine-emitted events must appear in the owning module's `.fleti` interface:

```flet
module core.game

/// Runs once per rendered frame.
/// Real-time: yes. Emitter: native host.
native event game.update(dt: Float)
```

`native event` means the host owns emission, so ordinary Froglet code may subscribe with `on` but may not call
`emit game.update(...)`. A normal `.flet` `event` is emitted by its declaring Froglet module. If public third-party
emission is needed later, it must use an explicit capability or modifier rather than making every exported event
implicitly writable.

Required compiler and runtime semantics:

- event contracts are non-executable declarations and are valid in imported library modules
- handlers and emitters resolve by symbol identity, not by undeclared strings
- a duplicate contract is an error, while multiple handlers are supported and run in deterministic registration
  order
- `emit` is synchronous and returns `Void`; asynchronous queues or scheduled delivery require a separate explicit API
- event argument count and types are checked at compile time and again at dynamic/native boundaries
- a real-time event descriptor makes its handlers real-time callbacks without hard-coded event-name checks
- emitting a real-time event validates the transitive handler path against its allocation and blocking policy
- VM, IL, and AOT use the same backend-neutral event descriptor and dispatch contract
- existing host invocation APIs remain generic and invoke a resolved event descriptor rather than defining its meaning

Required interface and tooling semantics:

- `.fleti` generation emits every registered native event with parameters, documentation, emitter ownership,
  real-time policy, and delivery metadata
- `.flet` exports expose event declarations through normal module indexing
- completion after `on`, `emit`, and a module alias comes from visible event declarations
- hover and signature help show the event payload and delivery policy
- Ctrl+Click navigates to the `.flet` event declaration or `.fleti` native event declaration
- rename and find-usages include declarations, handlers, emit sites, and qualified imports
- unavailable module events produce a compiler/LSP diagnostic instead of an editor-only warning

Migration work must preserve the generic event artifact already shared by VM and IL. Only event ownership and policy
move to modules; backends continue to compile and invoke event handlers without knowing what `game` means. Tests and
examples must be split between standalone Froglet coverage and Core-enabled coverage so accidental coupling cannot
return.

Delivered in the first event-contract implementation:

- [x] `event`, `on`, and `emit` syntax uses typed contracts and inferred handler parameter types.
- [x] Source event contracts can be exported/imported through grouped and wildcard symbol infrastructure.
- [x] `FletModuleBuilder.NativeEvent` registers native event descriptors.
- [x] Generated `.fleti` events include documentation, emitter, allocation, and real-time policy.
- [x] Core owns `game.start`, `game.update`, and `game.fixedUpdate`; Froglet has no implicit lifecycle events.
- [x] Real-time validation is driven by event metadata rather than hard-coded event names.
- [x] Diagnostics `FLET1260` through `FLET1267` cover event contracts, use, and ownership.
- [x] VM and typed IL have parity for synchronous source event emission.
- [x] Multiple handlers dispatch deterministically in source order in VM and IL.
- [x] Emit arguments are evaluated once regardless of handler count.
- [x] Source/native `include module [as alias]` supports global or qualified functions and events.
- [x] Source event identity is preserved across aliases.
- [x] Standalone and Core event tests prevent engine lifecycle events from becoming language globals.
- [x] Projects support root, named-function, and event startup entries.
- [x] `.fletproj` execution supports deterministic `--root`, `--function`, and `--event` overrides.
- [x] Typed startup arguments have matching VM/IL initialization and dispatch semantics.

Remaining event work:

- [ ] Preserve ordered multiple-handler dispatch in the future AOT emitter.
- [ ] Expose module-scoped event availability through generated editor metadata and both plugins.
- [ ] Add rename/find-usages across declarations, handlers, emits, imports, and `.fleti` files.
- [ ] Add optional scheduling and delivery metadata when scheduler syntax exists.

Expected direction:

- `include core` loads runtime/API availability
- `include core.window as window` exposes a qualified module alias such as `window.createWindow()`
- `include core.window` exposes its public members directly, with strict collision diagnostics
- `use core.ecs` enables exactly the metadata, syntax, diagnostics, and runtime registrations declared by that manifest

Implemented startup configuration:

```text
startup Scripts/Game.flet root
startup Scripts/Game.flet function main
startup Scripts/Game.flet event game.start
```

Supported startup kinds are `root`, `function`, and `event`. Function and event arguments are supplied with repeated
`--arg` options and converted from declared types. Core scenes continue to initialize once and let the engine own
their continuous event lifecycle; one-shot `--function` and `--event` execution currently targets non-Core modules.

Exit criteria:

- [x] The compiler resolves registered C# manifests and validates their current dependencies.
- [ ] Compiler and tooling resolve package-provided manifests from the same metadata.

### Phase 5: Syntax Extensions and Lowering

Status: Partially implemented foundation. Feature authorization and `use` activation are delivered; parser hooks,
extension nodes, lowering, annotations, and ECS syntax are not implemented.

This is the phase where custom Froglet syntax such as ECS sugar should be implemented.

Examples:

- `component Player { ... }`
- `system DamageSystem { ... }`
- `query Health health`

Primary goal:

- Make Froglet syntax selectively extensible without making the language unstable
- Allow first-party engine features such as ECS to feel native in Froglet
- Ensure the implementation is shared by compiler, IL/AOT backends, and editor tooling

Non-goals:

- Do not allow arbitrary third-party grammar rewrites
- Do not let syntax extensions emit backend-specific code directly
- Do not create different semantic behavior between VM, IL, and AOT
- Do not require JetBrains and VS Code to each re-implement the extension model independently

Important constraints:

- Extensions must lower into the standard Froglet AST
- Extensions must not generate VM/IL/AOT code directly
- Grammar extension points must stay controlled
- Extensions must be activated explicitly by project/module metadata
- The same extension metadata must drive compiler activation and editor understanding
- Lowering must preserve source spans as much as possible for diagnostics and navigation

Allowed extension categories should stay limited to:

- type declarations
- member declarations
- statements
- expressions
- modifiers
- annotations

Phase 5 should be implemented in the following sub-phases.

#### Phase 5.0: Extension Permission Model and API Surface

Goals:

- Provide official extension points without allowing arbitrary changes to the Froglet compiler
- Keep compiler, runtime, native, and declarative permissions separate
- Implement the first stable extension interfaces in C# before considering Froglet-authored compiler plugins
- Version the extension API and validate capabilities before loading a plugin

The four extension levels are:

- declarative configuration: modules, imports, feature manifests, safe syntax activation, and metadata
- runtime plugin: functions, classes, events, resources, systems, and asset importers
- compiler plugin: diagnostics, limited AST transformations, lowering hooks, and code generators
- native plugin: explicitly authorized low-level engine or platform access

Terminology and ownership must remain explicit:

- package: distributable container that may provide modules, manifests, plugins, interfaces, and editor metadata
- module: runtime/API surface made available with `include`, optionally through an alias
- feature manifest: independently activatable capability bundle selected with `use`
- plugin: authorized executable implementation behind runtime, compiler, or native capabilities
- annotation schema: manifest-owned metadata declaration with targets, parameters, documentation, and handlers

One package or Core module may ship several manifests so projects can activate only the capabilities they need. A
pure annotation or diagnostic manifest does not need to expose runtime symbols. A runtime-oriented manifest may declare
required `include` modules, while a compiler or native plugin additionally requires the matching project permission.

First-party engine modules should expose a stable C# contract such as:

```csharp
public sealed class MyGameModule : EngineModule
{
    public void Configure(EngineBuilder engine)
    {
        engine.AddSystem(typeof(MySystem));
    }
}
```

Compiler-facing contracts should initially be implemented in C# through interfaces such as `CompilerPlugin` and
`PluginContext`. `PluginContext` may register diagnostics, API metadata, generators, and approved syntax categories,
but must not allow unrestricted lexer, precedence, or backend rewrites.

Annotations are a safe first extension surface, but Froglet must not hardcode domain-specific annotation names.
A named feature manifest may declare annotation names, valid targets, parameters, documentation, diagnostics, and
the controlled handler or generator that consumes their metadata. The same package may expose no annotations at all.

`use vendor.feature` activates the declarations exported by that feature bundle. This applies equally to annotations,
syntax shapes, diagnostics, generators, editor metadata, and approved runtime registrations. `use` does not download
a package, load an unapproved native assembly, or grant new permissions: installation and capability authorization
belong to `froglet.proj` and package metadata.

A future package-authoring surface may support declarations such as `attribute` and `generator`, but these are generic
extension mechanisms rather than built-in Froglet annotations. The initial implementation should define the same
schemas and handlers through the stable C# plugin API to avoid a compiler bootstrapping cycle.

The implementation order is:

1. metadata and annotations
2. runtime plugins
3. engine modules and asset importers
4. compiler diagnostics and code generators
5. controlled syntax transformations
6. advanced native extensions

Plugins must not replace the complete grammar. All syntax extensions remain limited to known, versioned categories
and lower into the standard Froglet AST. Annotations and generators must produce validated metadata or standard AST
changes before backend compilation. Every extension category is consumed through the same compiler and editor model.

#### Phase 5.1: Activation and Registry

Status: Foundation implemented. C# hosts can register versioned feature manifests; `froglet.fletproj` authorizes
independent permission flags; source modules activate manifests with `use`; required includes, incompatibilities,
unknown manifests, permissions, and duplicates are validated. The immutable active registry is exposed through
`FletCompilationResult.Features`. JSON/package discovery and extension-specific registry entries remain pending.

Progress checklist:

- [x] Versioned host feature manifests and immutable active compilation registry.
- [x] Project permissions and source-level `use` activation.
- [x] Required-include, dependency, conflict, duplicate, unknown-manifest, and permission diagnostics.
- [ ] JSON/package manifest discovery.
- [ ] Annotation, parser-hook, lowering, generator, and runtime-plugin registry entries.

Goals:

- Extend the project/module metadata model so a project can authorize and activate named feature bundles
- Load manifests from first-party modules, external libraries, and project-local packages
- Merge active manifests into one feature registry before parsing source files
- Build the syntax-extension registry as one controlled part of that broader feature registry
- Allow one package or module to expose multiple independently selectable manifests
- Combine manifests deterministically while validating dependencies, permissions, and conflicts

Expected activation model:

```text
include std
include core

use core.ecs
use core.scene
```

`use` is the source-level activation boundary for an available feature manifest. It activates only capabilities that
the project has already installed and authorized. `include` remains the boundary for module/API availability and
optional global member exposure. A manifest may require an `include` dependency and must fail early if that dependency
is absent.

Expected registry responsibilities:

- know which feature bundles are installed, authorized, and active
- know which keywords are active
- know which extension category each keyword belongs to
- know where the extension is valid
- know how the extension lowers into the standard AST
- know which editor-facing metadata is attached to the extension
- know which annotation schemas, diagnostics, generators, and runtime registrations are active
- know which permission level authorized each executable capability
- expose qualified API metadata for aliases and direct global imports

Expected failure cases:

- unknown `use` target
- missing manifest file
- duplicate extension keyword in the same scope
- incompatible manifests activated together
- manifest requires a module that is not included
- `use` targets a package or capability that is installed but not authorized by the project
- plugin requests a capability outside its declared permission level
- annotation is used without the manifest that defines it

#### Phase 5.2: Controlled Parse Hooks

Goals:

- Add controlled parser extension points instead of fully dynamic grammar mutation
- Keep the parser deterministic and predictable
- Make extension parsing context-aware

Expected parser extension points:

- top-level type declarations
- class/system/component member declarations
- statement heads
- expression heads
- modifiers
- annotations

Important rule:

- the parser should not accept arbitrary manifest-defined grammar strings as executable parser code
- instead, the compiler should support a fixed set of parse shapes that manifests can select from

Examples of good controlled shapes:

- `component <identifier> <classBody>`
- `system <identifier> <classBody>`
- `query <type> <identifier>`
- `on <identifier> <identifier> <block>`

Examples of shapes to avoid:

- arbitrary recursive grammar fragments
- unrestricted precedence rewrites
- custom tokenization rules per plugin

#### Phase 5.3: Extension AST Nodes

Goals:

- Introduce explicit intermediate syntax nodes for activated extensions
- Keep them separate from standard Froglet declaration nodes
- Make lowering a distinct and testable compiler step

Expected flow:

```text
source
-> read base-language `include` and `use` directives
-> validate project authorization and activate feature manifests
-> parser with active extension hooks
-> extension-aware syntax tree
-> resolve manifest-defined annotations and handlers
-> lowering/desugaring pass
-> standard Froglet syntax tree + normalized metadata
-> type checking
-> VM / IL / AOT
```

Important rule:

- `use` is part of the base grammar and must be readable before any extension syntax is parsed
- `use` itself does not become executable runtime code; it selects an already authorized feature bundle
- generic annotation syntax such as `@Name(arguments)` is part of the base grammar, but `Name` is resolved from active manifests
- the parser may produce nodes such as `ComponentDeclarationSyntax` or `QueryDeclarationSyntax`
- those nodes must not survive past the lowering boundary
- everything after lowering should see only normal Froglet constructs and backend-neutral normalized metadata
- no later stage should depend on a plugin-specific parser node or arbitrary plugin code

#### Phase 5.4: Lowering / Desugaring

Goals:

- Convert extension nodes into the normal Froglet declaration model
- Resolve and consume manifest-defined annotations through controlled handlers
- Make `use` activate useful groups of syntax, annotations, diagnostics, generators, and editor metadata
- Preserve meaning, spans, and predictable semantics
- Keep lowering pure and backend-agnostic

##### `use`-Driven Simplification Contract

A single `use vendor.feature` may activate several related capabilities declared by one manifest. The user should not
need to call generators manually, register every diagnostic separately, or reproduce boilerplate that the feature can
lower safely. The activation sequence is:

1. resolve `vendor.feature` from project-authorized package metadata
2. validate its `include` dependencies and requested permissions
3. add its syntax shapes, annotation schemas, diagnostics, generators, and editor metadata to the feature registry
4. parse the rest of the file with those capabilities active
5. lower every consumed extension into normal Froglet AST or normalized metadata

`use` does not import ordinary functions into scope; that remains the role of `include`. Pure compile-time features may
need only `use`, while runtime-oriented features can require both an `include` module and a `use` manifest.

Examples of intended lowering:

Input:

```flet
component Position {
    Float x = 0
    Float y = 0
}
```

Lowered shape:

```flet
class Position : Component {
    Float x = 0
    Float y = 0
}
```

Input:

```flet
system DamageSystem {
    query Health health
}
```

Possible lowered shape:

```flet
class DamageSystem : System {
    private Query<Health> __froglet_query_health = Query<Health>()
}
```

The exact internal lowered representation may change, but the invariant is:

- the sugar lowers into standard Froglet declarations
- later compiler stages do not need to know that `query` ever existed

##### Manifest-Defined Annotation Example

The names below are illustrative and are not built into Froglet. Assume an authorized `acme.codegen` manifest declares
an `AutoToString` annotation, its valid class target, and a controlled generator.

Input:

```flet
use acme.codegen

@AutoToString
class Position {
    Float x = 0
    Float y = 0
}
```

Possible lowered shape:

```flet
class Position {
    Float x = 0
    Float y = 0

    override fun toString(): String {
        return "Position(x=" + x + ", y=" + y + ")"
    }
}
```

The generated method is an ordinary Froglet method. The type checker, VM, IL, and AOT backends do not know that an
annotation generated it. JetBrains, VS Code, and the future language server resolve `@AutoToString` from the same
manifest and can navigate from generated behavior back to the annotation source span.

##### Annotation Handler Categories

An annotation declaration must select one or more controlled behaviors:

- metadata-only: attach a normalized, backend-neutral metadata record
- diagnostic: validate the annotated declaration and report source-mapped diagnostics
- generator/lowering: add or transform standard Froglet declarations before type checking
- runtime registration: lower to standard module/API calls and require the corresponding `include` dependency

An annotation is inert unless its manifest defines a valid behavior. A handler cannot emit raw VM bytecode, IL, native
machine code, or editor-only semantics that disagree with the compiler.

Lowering requirements:

- preserve source location mapping from sugared nodes to lowered nodes
- avoid introducing user-visible magic names unless they are compiler-reserved
- reserve a consistent internal prefix such as `__froglet_`
- guarantee deterministic output for the same source + manifest set

#### Phase 5.5: First-Party ECS Surface

This should be the first real syntax-extension target.

Suggested first ECS batch:

1. `component`
2. `system`
3. `query`

Suggested later ECS batch:

4. event sugar such as ECS-specific `on DamageEvent event`
5. optional query filters or view helpers
6. optional scheduling/dependency annotations

ECS event sugar must lower to the standard `event` / `on` / `emit` model from phase 4. It must not create an
editor-only event registry or a Core-specific backend path. The ECS manifest may generate event contracts and payload
types, but those generated declarations must remain navigable and source-mapped to the manifest or originating code.

Suggested semantic rules for ECS sugar:

- `component` is a type declaration
- `system` is a type declaration
- `query` is a member declaration
- `query` is valid only in activated ECS contexts
- `query` should likely be valid only inside `system`
- ECS sugar should require `use core.ecs`
- ECS manifests should require `include core`

Expected diagnostics for ECS:

- `component` used without ECS activation
- `system` used without ECS activation
- `query` used outside a valid container
- `query` missing its type
- duplicate query names
- ECS manifest active but required core module missing

#### Phase 5.6: Conflict Policy

Conflict handling must be defined early and kept strict.

Default policy:

- conflicts are errors, not warnings
- two active manifests cannot own the same keyword in the same extension category
- two active manifests cannot define incompatible parse shapes for the same keyword
- first-party core manifests should not silently override third-party manifests

If project-local overrides are ever supported later, they should be:

- explicit
- opt-in
- visible in diagnostics and tooling

#### Phase 5.7: Tooling Contract

The extension metadata must be consumable by:

- the Froglet compiler
- the future Froglet language server
- JetBrains plugin support
- VS Code support

Editor-facing manifest data should eventually include:

- keyword names
- declaration kind
- valid contexts
- icons or semantic token hints
- documentation strings
- completion/snippet metadata
- navigation targets if generated declarations map back to lowered constructs
- nullability and default-constructor information for completion and diagnostics
- available annotations, their targets, arguments, and documentation
- project startup entry points and valid `--function`/scene targets

Important rule:

- editor tooling should not invent its own semantic meaning for an extension
- editor tooling should read the same metadata model the compiler uses

#### Phase 5.8: Testing Strategy for Extensions

This phase should ship with dedicated tests at multiple levels.

Required test layers:

- manifest parsing tests
- activation and dependency validation tests
- parser tests for activated syntax
- lowering snapshot or structural tests
- semantic/type-check tests after lowering
- VM execution tests
- IL execution tests
- later AOT execution tests
- editor metadata generation tests where applicable

Examples of must-have assertions:

- without `use core.ecs`, `component` is rejected
- with `use core.ecs`, `component` parses successfully
- lowered `component` becomes a normal class declaration
- `query` lowers consistently and is visible to later compiler phases
- an annotation name is rejected when its declaring manifest is not active
- `use vendor.feature` resolves only project-authorized capabilities
- annotation targets and arguments are validated from manifest metadata
- annotation generators produce only standard Froglet declarations or normalized metadata
- editor metadata and compiler resolution agree for the same annotation manifest
- IL and VM behave the same for lowered ECS constructs

#### Phase 5.9: Spec and Documentation Deliverables

When this phase is implemented, update:

- Froglet language spec
- project/manifests format documentation
- examples using first-party ECS sugar
- plugin handoff notes
- future language-server protocol notes for syntax extensions

The documentation must explain clearly:

- what is standard Froglet syntax
- what is activated syntax from manifests
- which manifests are first-party
- which features require `include core`
- which features require `use core.ecs`

Suggested order inside this phase:

1. extension registry and activation
2. parser hooks and intermediate extension nodes
3. lowering infrastructure
4. `component`
5. `system`
6. `query`
7. event/domain sugar such as ECS-specific handlers

Exit criteria:

- [ ] Compiler can load extension manifests.
- [ ] Parser recognizes activated extensions only when the right manifests are active.
- [ ] Lowering produces normal Froglet declarations with stable source mapping.
- [x] `component`, `system`, and `query` are implemented for first-party ECS (as declarative lowerings over the
  pure-Froglet runtime; see `Examples/Froglet/ecs/README.md` for what they lower to and what they cannot do yet).
- [ ] Dependency validation catches missing required modules such as `core` for extension manifests.
- [ ] JetBrains/VS Code metadata is generated or consumed from the same manifest model.
- [ ] Plugins load through explicit, versioned permission levels.
- [ ] Feature-defined annotations activated through `use` are understood by the compiler and editors, then consumed or
  lowered before VM/IL/AOT backend compilation
- [ ] VM/IL/AOT backends remain unaware of the sugar layer.

### Phase 6: Diagnostics Pass

Status: Partially implemented. Stable diagnostic families exist across the current compiler/runtime surface; the
systematic final pass, package/extension/AOT diagnostics, and shared LSP publication remain.

Goals:

- Improve project-level errors
- Improve extension-related errors
- Improve type mismatch clarity
- Improve override/inheritance/interface diagnostics
- Improve manifest and dependency diagnostics
- Diagnose invalid nullable access and invalid implicit default construction
- Explain missing parameterless constructors and uninitialized required fields
- Report import alias collisions and invalid `include`/`use` combinations
- Report unavailable project startup files, functions, and event entry points

Exit criteria:

- [x] Current implemented features have stable diagnostic families and regression coverage.
- [ ] The systematic span/message review covers all common user mistakes.
- [ ] Package, extension, AOT, and LSP diagnostics are implemented and shared.

### Phase 7: Tests and Spec Completion

Status: Partially implemented. VM/IL, manifests, modules, native interfaces, generated bindings, events, type-system
rules, and Core separation have automated coverage; AOT/package/extension/LSP completion remains.

Goals:

- Expand end-to-end tests for VM, IL, and AOT
- Add coverage for manifests and syntax extensions
- Add parity coverage for nullable values, default constructors, structs, and static members
- Add project startup and import-alias integration tests
- Add extension permission and annotation activation tests
- Stabilize benchmark scenarios
- Update the language spec with final syntax and rules
- Produce plugin/tooling handoff notes from the same roadmap state
- Add checks that generated interface snapshots and documentation status claims remain synchronized
- Remove nullable warnings from tests and define repository hygiene for generated build outputs

Exit criteria:

- [x] Current VM/IL behavior is documented and regression-tested.
- [x] Generated native interfaces and Core separation have integration coverage.
- [ ] AOT, package, extension, and LSP behavior is documented and regression-tested.
- [ ] Final specification and implementation status have been reconciled.

## Syntax Extension Architecture

The long-term direction is:

1. `froglet.proj` selects modules, startup configuration, and feature manifests
2. `include` resolves module/API availability and optional aliases
3. `use` activates authorized feature bundles and the capabilities they declare
4. Froglet loads module/package/plugin metadata and validates permissions
5. A feature registry and its controlled syntax-extension subregistry are built
6. Source is parsed with controlled extension points
7. Extension nodes are lowered to the standard AST
8. Type checking runs on the standard AST, including nullability and default construction
9. VM / IL / AOT compile the standard AST only

## First-Party Core Feature Strategy

For official engine features such as ECS:

- the runtime logic lives in `Core`
- the Froglet feature metadata can be split into multiple first-party manifests
- projects can toggle those manifests explicitly

Example direction:

```text
include std
include core

use core.ecs
use core.scene
```

Core manifests are one provider of the generic feature-bundle model, not a special annotation system. An annotation
is available only when a selected manifest declares it; the compiler and editor tooling resolve its targets,
arguments, documentation, diagnostics, and handlers from that manifest. External and project-local packages use the
same mechanism, and no example annotation name is reserved by Froglet itself.

This keeps the engine modular while preserving a single official implementation path.

## Tooling Alignment

JetBrains, VS Code, and the future language server should consume the same manifest model used by the compiler.

The target architecture is:

- compiler = source of truth for lowering and diagnostics
- shared metadata = source of truth for syntax activation and API shape
- language server = shared semantic layer for editor tooling

## Delivered Error Model

The VM and native IL error model now provides:

- `Error(message)` and `Error(code, message)` structured values
- custom error declarations such as `class SaveError extends Error`
- an implicit positional constructor over a custom error's declared fields when no `init` is present
- typed catches using `catch (error: SaveError)` with propagation to an outer compatible catch on mismatch
- runtime type tests such as `error is SaveError`
- `throw` expressions, including `value ?? throw Error(...)`, without requiring an assignment target
- preservation of custom error objects and their fields across Froglet function calls
- preservation of the custom error type in the global `runtime.error` observer
- common `code`, `message`, and `filePath` members when a custom error is viewed through `Error`

`throw` expressions have the internal bottom type `Never`, which is assignable to every expected expression type but
cannot produce a runtime value. VM/native failures are still surfaced as base `Error` values, so existing catches and
the `runtime.error` observer remain compatible. Typed IL emits native CLR exception regions and real terminal `throw`
instructions, including for `value ?? throw Error(...)`, so standalone whole-file execution does not require a VM
fallback for these constructs. Equivalent exception-region emission remains required for the future true AOT backend.

## Next Recommended Work

Completed current slice:

- [x] Generated native interfaces flow from the attribute generator's module model into normal and design-time
  MSBuild output at `obj/Froglet/interfaces/<module>.fleti`.
- [x] Integration coverage verifies stable bytes, descriptor/interface equality, line endings, and VM/IL behavior.
- [x] `Froglet.InterfaceModel` now provides one canonical serializable model and renderer to both the runtime and
  Roslyn generator, with exact-byte, model-mapping, ordering, and line-ending regression coverage.

Immediate priority order:

1. [x] Extend the canonical model with `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]`, and
   `[FletEvent]`, with deterministic diagnostics and generated contracts.
2. [x] Add registered native-object adapters and finish alias-preserving multi-`ref` adapters with VM/IL parity.
3. [x] Classify every IL inference rejection and expose stable fallback reason codes before restructuring the
   compiler (`FletIlFallbackReason`, `FletIlSupportMatrix`); the support matrix now feeds the shared
   lowered-operation requirements of the next extraction step.
4. [ ] Extract explicit symbol, type-analysis, control-flow, and lowered-operation boundaries incrementally from
   `BytecodeCompiler.cs`, preserving behavior and tests after every extraction. Delivered so far: constructor
   definite-assignment/termination analysis (`ControlFlowAnalyzer`), pure type facts (`TypeAnalysisFacts`), and
   the shared `FletLoweredModule` (extents, event groups, reachability) consumed by VM and IL. Remaining:
   symbol resolution, the stateful type/nullability/assignability analysis, and expression lowering.
5. [ ] Add native static member descriptors and the first primitive APIs (`Int.parse`, `Int.tryParse`, Float, and Bool
   equivalents) through the canonical metadata and `.fleti` model.
6. [ ] Harden generated-interface publication and replace the inline writer with a directly testable task assembly
   after the interface model is stable, if it remains the appropriate deployment mechanism.
7. [ ] Add JSON package manifests, deterministic version resolution, and referenced-package interface discovery.
8. [ ] Implement the first persistent AOT vertical slice from the shared lowered model while preserving exports,
   events, errors, refs, native calls, and value-copy behavior.
9. [ ] Add executable plugins, controlled extension hooks/lowering, and the shared language server; implement ECS
    `component`, `system`, and `query` sugar only after those shared contracts are operational.

## Maintenance Rule

Whenever we finish a phase or change direction, update:

- phase status
- goals
- exit criteria
- next recommended work
- `FROGLET_DELIVERED_FEATURES.md`
- every applicable `[x]`/`[ ]` status without marking partial backend work as full phase completion
