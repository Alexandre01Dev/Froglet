# Froglet Delivered Feature Inventory

This document is the positive inventory of Froglet behavior that is implemented and backed by code and tests.
It records delivered scope only. Open work, dependency order, and acceptance criteria remain in
`FROGLET_IMPLEMENTATION_ROADMAP.md`.

## Status

- [x] Audit baseline: July 18, 2026; status updated 2026-12-10 against main `63cbbd8b` (see "Delivered Since the
  July Audit" below)
- [x] Overall stage: advanced language implementation with a mature VM, typed IL, a native C backend, a web build
  (Froglet.Js), a self-hosted compiler (CCMEL) on a native VM (FletVm), packages, and a language server
- [x] Native binding stage: build-time function, handle-backed type, registered-object, member, event, and multi-ref
  adapters plus deterministic physical `.fleti` generation delivered
- [x] Test count: not re-run on 2026-12-10. Counted by reading only (`[Fact]`/`[Theory]` attribute lines in the `.cs`
  files under `Tests/`, ripgrep, generated files excluded by `.gitignore`): 2 545 in `Tests/Froglet.Tests`, 3 636
  under `Tests/` in total. A `[Theory]` counts once whatever its cases; these are test methods, not passing runs. The
  earlier figure, 861 passing tests, dates from the July audit series and is obsolete
- [x] Package ecosystem (`frog`, frogpkg), syntax extensions and lowering, shared LSP, and `core.ecs`
- [ ] Production-complete release
- [ ] Executable runtime/native plugins, primitive static APIs (`Int.parse`…), and 100 % backend parity (see
  `FROGLET_IMPLEMENTATION_ROADMAP.md`)

An item is checked only when the implementation and its available regression evidence agree. A checked item does
not imply that every future backend or ecosystem integration is complete.

## Delivered Since the July Audit

Merged on main by 2026-12-10 (`63cbbd8b`); hashes are merge commits. Work still on branches is listed in the roadmap,
not here.

- [x] Packages: library packages and the `frog` package manager (`3d3978d8`, `fff85eb4`), the frogpkg registry and
  its UI (`a5b410ba`), folder dependencies read from sources (`e8d03712`); see "JSON Language-Extension Packages"
- [x] Syntax extensions and lowering: the JSON language-extension framework (`c57f5593`), enums, repetition and
  computed initializers in JSON lowerings (`ddb2a70b`), lowerings written in the package's own Froglet
  (`froglet.lowering.froglet`, `2e322f8d`)
- [x] `core.ecs` in pure Froglet, identical on the VM, typed IL and native C (`728142a1`, `Examples/Froglet/ecs`)
- [x] Language server (`Tools/FrogletLanguageServer`), with `frog mcp` and AI skills on its engine (`ca7f40db`) and
  definition/references for natives as the editors give them (`5b927d25`)
- [x] Native C backend: C emitted and compiled by clang, agreeing with the VM (`cfccaf05`); whole programs
  (`e4332436`); enums, Result, Optional, match, try/catch/throw (`426710c8`); user error classes and type tests
  (`9bce11a6`); the Tadpole slice (`3b1bef44`); `std.ui`'s `Style` through newtypes (`4c3a3a1a`); MSVC toolchains
  (`677ca291`, `f97f979c`, `f314c399`). Futures on C are not delivered
- [x] Futures and async functions on typed IL (`cd87fffc`)
- [x] CCMEL and FletVm: Froglet compiling itself to a fixed point (stage2 = stage3 = stage4), run natively by FletVm
  (`b90ffba6`)
- [x] Froglet Canon, the bundled standard packages, lots 1 to 5 (`a5668dc5`, `5384e6e8`, `faa9ccb4`, `24e0706a`,
  `cacddf9f`)
- [x] Tiered loading v1: VM first, hot functions moved to IL or native C (`1d7f91f8`, `Docs/froglet/tiered-loading.md`;
  the Linux path is written but has not been run)
- [x] Web build (Froglet.Js) without classes or structs (`aef682df` and follow-ups through `63cbbd8b`)
- [x] WebAssembly playground, route 1 (`855c975f`)
- [x] Studio gaps: `std.fs.createFolder`, `on` as a name (`8df93c2e`)

## Frontend and Compilation Pipeline

- [x] UTF-8 `.flet` source text and source-span tracking
- [x] Lexer, parser, syntax tree, diagnostics, bytecode compiler, and bytecode module pipeline
- [x] Interpolated strings with nested expressions, nested strings/braces, and escaped dollar signs
- [x] Stack-based bytecode VM with source-mapped runtime failures
- [x] Async substrate: a `Future` value kind compared by identity, `FletFuture` completing exactly once with a
  `Result`, and `IFletScheduler` plus a queue whose single pass never runs work queued during it and whose drain
  refuses to spin forever. A continuation is always posted, never run inline, so a program sees the same ordering
  whether the value was ready or not
- [x] `Future<T>` in Froglet (A8, spec §10.1): `Future.resolved`, `Future.failed`, `Future.from(fun(complete))`,
  `then` and `detach`; `Future<T>` writable and covariant; completing twice is `FLET2031`; a Future that fails while
  nothing observes it fails the run (`FLET2032`)
- [x] `await` and async functions (A8, spec §10.1): `await` and `async` are contextual; async is inferred from
  `await` (T becomes `Future<T>`) or declared on functions, methods, lambdas and `on … async` handlers; an ignored
  Future is `FLET1961`, a warning in gradual code and an error in strict code; diagnostics `FLET1960`–`FLET1972`
- [x] The AsyncLowerer: async bodies lowered AST to AST into continuation-passing style before bytecode; awaits leave
  expressions in evaluation order; `if`, `match`, loops (trampolined, no stack growth), `for … in`, `try`/`catch`/
  `finally`, `defer`, `using`, `?`, `break`, `continue` and `return` keep their meaning across an `await`
- [x] Continuations on the host scheduler (`FletHostBuilder.UseScheduler`, `FletVirtualMachine.TakeAsyncFailures`),
  or on the VM's own queue, which every entry point settles before returning under the instruction budget
- [x] `std.sync` in Froglet (spec §10.2): `Semaphore` with `Permit`s usable with `using`, `Channel` bounded or not,
  and `for await (item in source)`. VM only: typed IL `FLETIL1407`, native C `FLETC1502`/`FLETC1503`
- [x] The host clock (spec §10.3): `now()` and `sleep(duration)` as std globals, `Future.cancel()` for a pending
  sleep; `FletHostBuilder.UseClock` with `FletClock.System` or a `FletTestClock` that jumps to the next timer once the
  VM has nothing runnable; timers fired by deadline then creation on the VM's scheduler, or posted to a host scheduler
  (`RunDueTimers`, `PendingTimerCount`)
- [x] `std.actors` in Froglet (spec §10.4): typed mailboxes (`ActorRef<M>`, messages checked at compile time, handlers
  matching their enum exhaustively), `send` with backpressure, `trySend`, `call` with `Reply<T>` and a timeout,
  `stop`/`exited`; `Supervisor` with `OneForOne`/`OneForAll`, a restart budget (`maxRestarts` within `period`),
  restart from the declared initial state keeping handle and mailbox, events; a local registry (`lookup`,
  `registered`); an unsupervised failure fails the run (`FLET2032`) unless `exited(actor)` is awaited
- [x] `std.streams` in Froglet (spec §10.5): `Stream<T>` over bounded channels with real backpressure; `streamOf`,
  `generate`/`push`, `fromChannel`; `for await`, `forEach`, `collect`, `cancel`; `map`, `filter`, `mapAsync`
  (concurrency limit, ordered), `take`, `merge`, `debounce`, `throttle`; errors downstream, cancellation upstream.
  Example: `Examples/Froglet/actors` (a supervised game room, then fed by a debounced stream)
- [x] All declared bytecode opcodes have explicit typed-IL handling; typed IL lowers function values, the shared cells
  they capture and function types in signatures (build, call, and module ownership checked), while a function that
  captures as an entry point or a direct-call target, and a function value called with a `ref` argument, intentionally
  fall back to the VM with `FLETIL1405`
- [x] Whole-module compilation for module initialization, functions, and event handlers
- [x] Explicit VM selection when dynamic code is unavailable or IL inference rejects a module
- [x] Structured, source-mapped IL fallback reasons with stable `FLETIL` codes, categories, and support levels
- [x] Authoritative `FletIlSupportMatrix` describing every fallback code and the covered opcode set
- [x] IL calls to functions with untyped parameters without a whole-module VM fallback
- [x] Runner output that prints the classified `FLETIL` reason before an explicit VM fallback
- [x] Shared backend-neutral `FletLoweredModule` (function extents, declaration-order event groups, conservative
  reachability) consumed by the VM and the dynamic IL compiler
- [x] Extracted `ControlFlowAnalyzer` (constructor definite assignment, statement termination) and
  `TypeAnalysisFacts` (pure type facts) semantic boundaries with unchanged compiler behavior
- [x] Direct numeric call targets for linked source and native functions
- [x] Structured compile-time diagnostics for the implemented syntax and semantic surface

Primary evidence: `Froglet/Lexing`, `Froglet/Parsing`, `Froglet/Syntax`, `Froglet/Compilation`,
`Froglet/Bytecode`, `Froglet/Runtime`, and `Tests/Froglet.Tests`.

## Core Language

- [x] Primitive Boolean, integer, floating-point, String, Null, and dynamic values
- [x] Name-first and type-first variable declarations
- [x] `var`, `const`, assignment, and compound assignment
- [x] Arithmetic, comparison, equality, logical, coalescing, indexing, slicing, and member expressions
- [x] `if`, `else`, `while`, and `for`/`in` iteration
- [x] Optional iteration source, `for (item in x?)` (spec ?9.2): over a nullable collection the loop runs when it is not
  null and zero times when it is, `x` is evaluated once and is not null in the body (the narrowing of `x != null`, and
  the `if` refinement for a top-level variable); the operand's static type picks the reading, so a Result keeps `?`
  propagation (`FLET1268`/`FLET1269`) and an operand that is never null is `FLET1474`; a lowering to a null test
  around the plain loop, with no new instruction, run by the VM, typed IL, native C, FletVm and the web target, and
  by `async` functions
- [x] Value-producing `if (...) ... else ...` expressions with branch type joining and lazy evaluation
- [x] Contextual parenthesized `match` statements and expressions with literal/wildcard arms, one-time subject
  evaluation, first-match execution, Bool/wildcard exhaustiveness, and expression type joins
- [x] Closed, non-generic user enums with plain and positional-payload variants; typed construction, equality, display,
  `str`, contextual `.Member` in annotated variable/field assignment, record construction/`with`, function-argument, and
  return contexts, and VM execution
- [x] Enum-variant match arms with nested literal/variant patterns, payload bindings/destructuring, duplicate/unreachable
  diagnostics, and closed-variant exhaustiveness; typed IL lowers plain and data-carrying enums alike -
  construction with the VM's payload type rule, name-based matching, and payload extraction
- [x] Built-in `Result<T, E>` as a reserved typed data enum; `Ok(value)` / `Err(error)` inference and contextual checks,
  both-variant match exhaustiveness/destructuring, Result-aware match-expression joins, and Result type arguments through
  source-module signatures
- [x] Postfix `?` with single evaluation, Ok unwrapping, early Err propagation, static error compatibility, dynamic `Any`
  runtime checks, and cleanup through active `defer` / `finally`; typed IL lowers Result and `?`, verified against the
  VM including the early-Err path
- [x] Nongeneric immutable records with required typed named fields, structural equality/hash/display, immutable field
  access, fresh `with { field: value }` updates, and shallow reference-field semantics; exported records flow through
  source-module imports and records flow through functions, lists, map keys, enum/Result payloads, and returns. VM
  execution is supported; typed IL lowers the four record operations (construction, copy, field read, copy-with) as
  dynamic values with the same assignability check, and also lowers a record type reaching a function signature, an
  object field type, a type test or an object method signature, checking the record's nominal identity at runtime
  against the module's definition table (`FLETIL1406` is now a reserved, unproduced code)
- [x] Simple generics for module-level functions, records and enums (`fun first<T>(items: List<T>): T?`,
  `record Pair<A, B>`, `enum Tree<T>`), without constraints: opaque type parameters inside the declaration, inference
  from arguments, field values and payloads with the expected type filling undetermined parameters, explicit
  `first<Int>(…)` / `Pair<Int, String>(…)` instantiation, covariant generic records and enums with argument-wise
  `if`/`match` joins, typed match payload bindings, and cross-module use. Erased at runtime: type parameters check as
  `Any?`, generic records and enums keep their nominal identity, and both backends read the same erased contracts
  (VM/IL differential tests); runtime type tests on erased types and generic function values are refused
  (`FLET1277`–`FLET1279`); the native C backend refuses generic functions with a `FLETC15xx` reason
- [x] Newtypes `type UserId = Int`: nominal and distinct from the underlying type and from other newtypes, built with
  `UserId(x)` and read with `.value`, exported and imported like records; erased to the underlying type at runtime, so
  both backends run the same bytecode and a C kernel over a newtype of a scalar compiles as the scalar one
  (`FLET1288`; runtime type tests refused with `FLET1279`)
- [x] `ReadList<T>` / `ReadMap<K, V>` read-only views: `List<T>` and `Map<K, V>` assign to them, reading members,
  indexing, slicing (into a fresh `List<T>`) and iteration work unchanged, mutation through the view is refused
  statically (`FLET1289`), covariant in the element and the map value (keys invariant), never assignable back to the
  mutable collection; erased to the raw collection at runtime, with VM/IL differential tests
- [x] Record field patterns in `match` arms (`Person { name, age: 37 }`, nested in enum payloads and other record
  patterns, generic records at the subject's instantiated types, runtime identity test only when the subject is not
  statically the record) with irrefutable record patterns counting as exhaustive (`FLET1248`); per-arm narrowing of a
  variable subject (variant/record patterns narrow `Any` and nullable subjects, non-null literals and arms after a
  `null` arm remove absence) and nullable enum/record subjects exhaustive once `null` is covered; VM/IL differential
  tests
- [x] Casts (spec §7.1): `value as T` (checked; the runtime error `FLET2012` names both types) and `value as? T` (the
  value or `null`, typed `T?`), binding tighter than binary operators and looser than prefix operators and member
  access; redundant casts are the warning `FLET1471`, impossible ones `FLET1470`, numeric conversions `FLET1472`
  (pointing to `Int(x)` / `Float(x)`), untestable targets `FLET1279`; a `CAST_TYPE` guard plus the ordinary
  `CHECK_TYPE`; VM, typed IL and native C differential tests, successes, failures and `as?` nulls included
- [x] Type patterns in `match` (spec §9): `Enemy e =>`, `T _`, nested in payloads and record fields, narrowing the
  binding and the subject for the arm, unreachable arms after a covering type (`FLET1255`), exhaustive only with `_`
  or a pattern covering the subject's own type (Froglet has no sealed classes); hover shows the narrowed types;
  VM, typed IL and native C differential tests
- [x] A C-style cast `(Enemy) thing` / `(Int) x` is `FLET1113`, saying what to write (`thing as Enemy`, `Int(x)`),
  while `(a) - b`, `(f)(3)` and `(x)` stay expressions
- [x] Smart casts and narrowing after an exit (spec §9.1): `is` and null tests narrow locals, parameters and
  readonly/const fields of `this` in branches, `&&`/`||` operands, `while` bodies and the rest of a block after a
  branch that certainly leaves; assignments, `ref`, mutating closures, globals, elements and calls never narrow, and
  the missing-member error and the hover say why; decided on the syntax before the async lowering; no instruction
  emitted; VM, typed IL and native (ASan/UBSan) differential tests
- [x] Enum exports and imports across source modules (`export enum`, `import m.{ Direction }`, `include m as alias`
  with `alias.Direction.North`), plain, payload and generic enums, both spellings naming one type; two different enums
  with one declared name visible in a module are refused (`FLET1310`), since enum runtime identity is the declared
  name; VM/IL differential test
- [x] Top-level functions, forward calls, recursion, mutual recursion, and implicit Void returns
- [x] Block and expression lambdas, nested named functions with self-recursion, and top-level function values
- [x] Shared capture cells, transitive captures, fresh `for` iteration bindings, and function values surviving returns
- [x] Indirect positional calls, invariant `fun(...): T` contracts, and VM event callbacks holding closures
- [x] Conservative `FLET1287` rejection of all captured `ref` aliases/parameters and `FLETIL1405` fallback for the
  three cases typed IL still cannot express
- [x] Shared capture cells lowered by typed IL: a captured global in one static cell, a captured local in one cell per
  frame, a fresh cell per `for` iteration, transitive captures through a closure's environment, and cells outliving a
  frame that leaves by throwing; proven against the VM by a differential test over the closure-semantics table
- [ ] Local forward/mutual recursion, contextual lambda type inference, nullable `fun` suffixes, and named/default
  arguments on function values (see `FROGLET_SPEC.md` §10 for current boundaries)
- [x] Positional parameters, typed parameters and returns, trailing optional parameters, and explicit `ref`
- [x] Constant default parameter values and compile-time named arguments for functions, methods, and constructors
- [x] Same-line trailing child-builder blocks with scoped locals, conditional/loop collection, recursive List splicing,
  null omission, and source-order argument evaluation on VM and dynamic IL
- [x] `return`, `break`, and `continue`
- [x] Immutable String member access
- [x] `${expression}` string interpolation with left-to-right evaluation and standard `str` display conversion
- [x] Adjacent `px`, `em`, `rem`, `vw`, `vh`, `%`, `fr`, `ms`, `s`, `min`, `deg`, `rad`, and `turn` numeric
  unit literals, preserving source units while normalizing Duration to seconds and Angle to radians
- [x] `%` unit-versus-modulo lexer lookahead, including whitespace, digit, identifier, and parenthesis cases
- [x] Same-dimension arithmetic, scalar scaling, Length-unit checks, and FLET1246/FLET1247 diagnostics
- [x] Mutable typed and gradual Lists and Maps
- [x] List as a stack: `pop()` and `last`, both real-time safe, FLET2507 on an empty List
- [x] `List.sort()` and `List.sort(compare)`: in place, stable, the same bottom-up merge sort (and comparator calls) on
  the VM, typed IL, native C and the web; numbers exactly and Strings by UTF-16 code unit; FLET1249/FLET1216 at compile
  time, FLET2508, FLET2504 and FLET3002 at run time, a failing comparator's failure propagated
- [x] `now()` natively (C and `frog build --lib`: the platform monotonic clock) and on the web (`performance.now()`)
- [x] Map removal in amortised constant time: entries in insertion order with tombstones, compacted in place, so
  iteration order and the FLET2504 version rules are unchanged
- [x] `Set<T>`: insertion-ordered hash set whose members compare as Map keys do (identity for objects and mutable
  collections, content for records), with `add`, `remove`, `contains`, `length`, `clear` and `for (x in set)`
- [x] `Deque<T>`: ring-buffer double-ended queue, also the queue type, with `pushFront`, `pushBack`, `popFront`,
  `popBack`, `front`, `back`, `length`, `clear`, negative indexing and front-to-back iteration
- [x] `PriorityQueue<T>`: binary min-heap with `push(item, priority)`, `pop`, `peek`, `length` and `clear`; equal
  priorities pop in push order; not iterable (FLET1219)
- [x] Map and Set on a compact ordered hash table with Swiss-table probing (`Vector128` group matching): 80 bytes per
  Map entry instead of 125, constant-time removal, insertion-ordered iteration
- [x] `PersistentList<T>` (32-way trie with a tail) and `PersistentMap<K, V>` (canonical CHAMP trie): immutable values
  with structural sharing, structural equality and hashing, usable in records and as Map keys, covariant in their
  elements or values, built empty or from a source; FLET1259 for an indexed write or a dropped update
- [x] `SortedSet<T>` and `SortedMap<K, V>` on an in-memory B+tree (64 keys per node, linked leaves, subtree counts):
  ordered iteration, `first`/`last`, `floor`/`ceiling` and `range(from, to)`; number or String keys, compared exactly;
  FLET1249 for a key type that cannot be ordered and FLET2508 for such a key at run time
- [x] `SlotMap<T>`: generational Int handles (never 0), O(1) insert, get, set and remove by handle, stale handles
  detected (FLET2509 when indexed), slots retired before their generation wraps, dense iteration and `handleAt`
- [x] The collections under A7 generics: construction with inferred type arguments (`Set()`, `PersistentList(xs)`),
  generic functions over them on VM and IL, contracts erased to the collection's kind, and if/match joins that keep
  the mutable collections invariant
- [x] Deterministic value hashing (`FletHashing`): a value hashes the same in every process, so a hash-ordered
  PersistentMap iterates identically on every run
- [x] The collections compiled natively by the C backend: Set on the native Map's compact table, Deque as a power-of-two
  ring, PriorityQueue as a binary heap with FIFO ties, SortedSet and SortedMap on a C port of the B+tree,
  PersistentList as a 32-way trie of shared counted nodes, PersistentMap as the same CHAMP with the virtual machine's
  hash (same iteration order), and SlotMap with the same handles; elements stored by type, counted cells pooled by
  size, `FLET2504` on iteration, the cycle collector tracing every mutable one that can hold a reference, and empty
  collection defaults for class fields; differential tests under ASan and UBSan with a live-cell check
- [x] Allocation-free `Optional<T>` view over nullable values

Primary evidence: `Froglet/Compilation/BytecodeCompiler.cs`, `Froglet/StandardLibrary`,
`Tests/Froglet.Tests/UnitLiteralTests.cs`, `Tests/Froglet.Tests/CollectionTests.cs`,
`Tests/Froglet.Tests/NamedArgumentTests.cs`, `Tests/Froglet.Tests/IfExpressionTests.cs`,
`Tests/Froglet.Tests/MatchTests.cs`, `Tests/Froglet.Tests/ResultPropagationTests.cs`,
`Tests/Froglet.Tests/ClosureTests.cs`, `Tests/Froglet.Tests/ChildBlockTests.cs`, `Tests/Froglet.Tests/TypeAnnotationTests.cs`,
and `Tests/Froglet.Tests/CollectionTypeTests.cs`.

## Type System and Nullability

- [x] Optional type syntax `T?` in declarations, parameters, returns, fields, and generic arguments
- [x] Safe nullable access with `?.`, `??`, and `??=`; lazy `??` fallback with nullable result inference
- [x] Null narrowing through comparisons and `is Type binding`
- [x] Distinct non-nullable `Any` and nullable `Any?`
- [x] Safe default initialization for numeric, Boolean, nullable, List, Map, struct, and eligible class values
- [x] Required initializers for `const`, `ref`, untyped, and non-defaultable non-nullable declarations
- [x] Independent mutable collection defaults for each object instance
- [x] Typed `List<T>` and `Map<K, V>` construction, access, mutation, and invariant compatibility
- [x] Typed `Set<T>`, `Deque<T>` and `PriorityQueue<T>` construction (`Set<T>()`) and default initialization, element
  checks (FLET1226), element propagation through pops, `front`/`back`/`last`, indexing and iteration, invariance with
  a gradual bare form, and the List/Map real-time rules (growing operations and default-built collections are
  FLET5004)
- [x] Statically distinct `Duration`/`Angle` types and allocation-free inline `Length { value, unit }` values
- [x] Constructor definite assignment across `try`, catches, `finally`, returns, and throws
- [x] Promotion of direct `try` declarations only when every catch path terminates

Primary evidence: `Froglet/Runtime/FletTypeFacts.cs`, `Froglet/Runtime/Length.cs`,
`Froglet/Compilation/BytecodeCompiler.cs`, `Tests/Froglet.Tests/TypeAnnotationTests.cs`,
`Tests/Froglet.Tests/UnitLiteralTests.cs`, and `Tests/Froglet.Tests/CollectionTests.cs`.

## Object and Value Models

- [x] Classes, fields, constructors, methods, and instance dispatch
- [x] `const`, `readonly`, and `private` field rules
- [x] Abstract classes and abstract methods
- [x] Interfaces and multiple interface implementation
- [x] Single class inheritance with `extends`
- [x] Explicit `override` validation and direct `super.method(...)` dispatch
- [x] VM/IL dynamic method dispatch parity
- [x] Value-semantic `struct` declarations
- [x] Struct copies at assignment, argument, return, field, collection, and host boundaries
- [x] Explicit `ref` parameters and aliases for mutating original values
- [x] Structural struct equality, hashing, and display defaults
- [x] Static fields and methods with per-runtime storage
- [x] Static-member access through declaring types without instance dispatch
- [x] Hierarchy-final equality hooks: derived classes cannot redeclare `equals`/`hashCode` (`FLET1439`)
- [x] Interface value-method policy: `toString` contracts allowed, `equals`/`hashCode` rejected (`FLET1440`)
- [x] Overridable `toString` with derived-hook dispatch across inheritance

Primary evidence: `Tests/Froglet.Tests/ClassTests.cs`, `Tests/Froglet.Tests/ReferenceTests.cs`,
`Tests/Froglet.Tests/IlCompilationTests.cs`, and the object/runtime implementation under `Froglet`.

## Errors and Deterministic Cleanup

- [x] Structured `Error` values with code, message, and file path
- [x] Custom Froglet Error subclasses and typed error catches
- [x] `throw expression` and catch-local `throw;` rethrow
- [x] Ordered `catch` clauses and `finally`
- [x] Runtime type tests for caught errors
- [x] Unhandled `runtime.error` observation without suppressing the failure
- [x] `defer` execution on normal and exceptional control-flow exits and postfix-`?` Err returns
- [x] Postfix `?` propagation through active `finally` blocks, preserving the original error payload and running deferred
  cleanup in LIFO order
- [x] `using` blocks over the built-in `Disposable` contract
- [x] Native CLR exception regions in typed IL
- [x] Preservation of custom Froglet Error objects across Froglet and generated IL calls

Primary evidence: `Froglet/Compilation`, `Froglet/Runtime`, `Tests/Froglet.Tests/CompilationTests.cs`, and
`Tests/Froglet.Tests/IlCompilationTests.cs`.

## Source Modules, Imports, and Projects

- [x] Private-by-default source declarations and exported public declarations
- [x] Direct, grouped, and wildcard imports for source and native modules
- [x] Import aliases and strict collision diagnostics
- [x] Direct and aliased `include` for source and native modules
- [x] Imported source classes, structs, interfaces, functions, and event contracts
- [x] `project.pad` project loading and deterministic auto-includes
- [x] Root, named-function, and event startup declarations
- [x] Typed startup arguments
- [x] Deterministic CLI overrides for root, function, and event startup
- [x] Matching VM/IL project initialization and startup behavior
- [x] Host source module providers: `include "file.ext" as alias` loads a typed constant module
- [x] Host generated module providers (virtual source modules with declared inputs for caching)
- [x] `edition gradual|strict` manifest declaration and `strict;` file header; strict `if` expressions require `Bool`
- [x] Host-claimed manifest directives with typed configuration results

Primary evidence: `Froglet/ProjectSystem`, `Froglet/Hosting/FletModuleProviders.cs`, `Tools/FrogletCli`,
`Tests/Froglet.Tests/ProjectManifestTests.cs`, `Tests/Froglet.Tests/ModuleProviderTests.cs`,
`Tests/Froglet.Tests/FrogletCommandRunnerTests.cs`, and `Examples/Froglet`.

## Events

- [x] Typed source `event` declarations, `on` handlers, and synchronous `emit`
- [x] Inferred handler parameter types from visible event contracts
- [x] Exported and imported source event contracts
- [x] Native event descriptors registered by modules
- [x] Host-owned native emission and compiler-enforced emitter ownership
- [x] Multiple handlers dispatched deterministically in source order
- [x] One-time event argument evaluation regardless of handler count
- [x] Real-time and allocation policies driven by event metadata
- [x] Transitive real-time analysis across emitted source-event handler groups, static method calls, and
  `super` calls
- [x] VM/IL parity for source and native event state
- [x] Core ownership of `game.start`, `game.update`, and `game.fixedUpdate`
- [x] Standalone Froglet remains free of implicit engine lifecycle events

Primary evidence: `Froglet/Hosting`, `Core/Scripting/FrogletBindings`, event tests under
`Tests/Froglet.Tests`, and `Tests/Core.Tests`.

## Feature Manifests

- [x] Versioned C# feature manifests
- [x] Project authorization through independent permission flags
- [x] Source-level activation with `use`
- [x] Required-include validation
- [x] Dependency, incompatibility, duplicate, unknown-manifest, and permission diagnostics
- [x] Immutable active feature registry exposed on compilation results
- [x] Clear separation between `include` API visibility and `use` feature activation

Primary evidence: the feature-manifest types under `Froglet`, project loading, and
`Tests/Froglet.Tests/ProjectManifestTests.cs`.

## JSON Language-Extension Packages

- [x] Versioned `froglet-package.json` schema (schema version 1) with id, version, Froglet compatibility,
  dependencies, documentation, and independently activatable features
- [x] Manual, reflection-free JSON reading with precise per-path schema diagnostics and a stable content hash
- [x] Project installation via `package <relative-path>` manifest lines with traversal-safe resolution, plus
  embedded installation via `FletHostBuilder.AddPackage`
- [x] Deterministic package resolution: duplicates, Froglet-version compatibility, SemVer constraints, and
  dependency cycles (`FLET1701`–`FLET1706`); legacy minimum versions remain supported
- [x] Opt-in host-supplied `IFletPackageSource` candidates, safe local project source, deterministic backtracking
  selection, and stable `froglet.lock` serialization and verification (`FLET1719`–`FLET1720`); no network or
  executable package loading. Explicit host/CLI wiring is still required: the compiler does not enforce locks.
- [x] Library packages and the `frog` package manager (`Tools/FrogCli`, `Froglet.Packages`, `Docs/PACKAGES.md`):
  `name`/`version`/`froglet`/`dependency`/`native` manifest lines (`FLET1512`–`FLET1518`), npm-style version ranges,
  a backtracking resolver with conflict explanations, a deterministic `frog.lock` with SHA-256 integrity, folder and
  HTTP registries plus a self-hostable server, a content-addressed cache, and compiler resolution of `import` /
  `include` through installed packages restricted to declared dependencies (`FLET1730`–`FLET1735`); commands
  `init`, `add`, `remove`, `install`, `update`, `list`, `search`, `publish`, `run`, `registry serve`
- [x] `use`-driven activation of package features through the existing authorization pipeline, scanned before
  parsing so activated keywords parse through controlled JSON-declared pattern shapes
- [x] Pattern model: keyword, punctuation, identifier, qualifiedName, typeReference, parameterList, expression,
  statement, block, classBody, memberDeclaration, optional, bounded repeat, and choice elements
- [x] Categories: top-level declarations, type declarations, member declarations, modifiers, statements,
  expression heads, and annotations
- [x] Intermediate extension AST nodes with feature owner, syntax id, typed captures, and full source spans,
  eliminated entirely by the lowering boundary (`FLET1717` guard plus structural tests)
- [x] Pure declarative lowering to standard classes, structs, globals, functions, expression statements, and
  passthroughs with normalized metadata, origin-anchored spans, context enforcement (`FLET1710`), expansion
  depth limits (`FLET1711`), and generated-name collision checks (`FLET1716`)
- [x] JSON-defined annotations with targets, typed parameters, defaults, repeatability, metadata records, and
  validation diagnostics (`FLET1712`–`FLET1714`)
- [x] Explicitly registered, versioned lowering handlers gated by project permissions (`FLET1715`), including
  the first-party `froglet.lowering.lazyInstance` and `froglet.lowering.generateEquality` handlers
- [x] Keyword conflict policy naming both manifests (`FLET1707`) and reserved-word rejection (`FLET1708`)
- [x] Installed-but-unactivated keywords report the exact `use` line to add (`FLET1709`)
- [x] External example package providing `component`, `shared`, and `singleton class` entirely from JSON, with
  VM and typed-IL execution of the lowered programs and zero backend knowledge of any keyword
- [x] Normalized extension metadata exposed on `FletCompilationResult.ExtensionMetadata`
- [x] Deterministic repeated compilation (identical instructions and metadata) and content-hash invalidation

Primary evidence: `Froglet/Extensions`, `Froglet/Parsing/Parser.Extensions.cs`,
`Froglet/Syntax/ExtensionSyntaxNodes.cs`, `Examples/Froglet/packages`, and
`Tests/Froglet.Tests/LanguageModdingTests.cs`.

## Host-Registered Analyzers and Suppressions

- [x] Explicit `FletHostBuilder.AddAnalyzer(IFletAnalyzer)` registration, executed in stable registration order
- [x] Analyzer context with detached, extension-lowered compilation snapshots or active-syntax parse snapshots,
  conservative declaration type facts, and linked-syntax state; analyzer mutations cannot reach compiler trees
- [x] Structured analyzer diagnostics: code, message, severity, help, notes, and multi-edit fixes
- [x] Same analyzer runner used by normal compilation and `FletSyntaxAnalysis` / LSP analysis
- [x] Built-in `@allow(CODE, reason: "…")` targets the next class, function or variable and requires a non-empty
  string reason; only matching analyzer diagnostics within that declaration can be suppressed
- [x] Compiler/core diagnostics are not suppressible; unused valid directives are `FLET2720`, malformed or missing
  reasons are `FLET2721`, invalid targets are `FLET2722`, and analyzer exceptions are `FLET2700`
- [x] Actually applied suppressions are exposed on compilation, syntax-analysis, and LSP analysis results

Primary evidence: `Froglet/Hosting/IFletAnalyzer.cs`, `Froglet/Compilation/FletAnalyzerRunner.cs`,
`Froglet/Compilation/FletAllowAnnotationProcessor.cs`, and `Tests/Froglet.Tests/FletAnalyzerTests.cs`.
The reserved `FLET27xx` range belongs to analyzer/suppression infrastructure; the `LF` ranges in the LilyFrame
prompt are not Froglet diagnostic codes.

## Native Hosting and Interface Contracts

- [x] Manual `IFletModule` and `FletModuleBuilder` registration API
- [x] Native function, member, type, event, documentation, and policy descriptors
- [x] Source-visible native `.fleti` declarations
- [x] Deterministic library-interface rendering
- [x] Dependency-free canonical native-interface model shared by runtime and build-time producers
- [x] One deterministic renderer for manual and attribute-generated module interfaces
- [x] Compiler consumption of standard and module-provided interfaces
- [x] VM and IL invocation of registered native functions and members
- [x] Source-mapped normalization of native failures into Froglet errors
- [x] Core engine APIs registered from Core rather than built into the language

Primary evidence: `Froglet.InterfaceModel`, `Froglet/Hosting`, `Froglet/StandardLibrary`,
`Core/Scripting/FrogletBindings`, and native binding tests under `Tests/Froglet.Tests` and `Tests/Core.Tests`.

## Native Libraries Through the C ABI

- [x] `extern "library" fun name(parameters): Result as "symbol"` declarations: contextual keyword, module scope,
  compiled to an ordinary Froglet function whose body is one `CallExtern`, so named arguments, defaults, arity,
  parameter contracts and function values all apply
- [x] Scalars of every width (`Bool`, `Int8`…`Int64`, `UInt8`…`UInt64`, `Float32`, `Float64`, `Void` results) and
  `List<Int>`/`List<Float>`/`List<Bool>` parameters as pointer + `size_t`, with native writes visible afterwards
- [x] Records of `Int`/`Float`/`Bool` fields passed and returned by value as C structs (register aggregates and
  hidden-pointer returns alike), never allocated by the C backend when taken apart
- [x] Two-part opt-in: `FletHostBuilder.AllowNativeLibraries` (`FLET1850` without it, `FLET3101` at runtime) and a
  `native <library>` line per library in `project.pad` (`FLET1851`)
- [x] Logical library names resolved by host mapping, path, `c`/`m`, then platform conventions; lazy resolution with
  `FLET3102` (library) and `FLET3103` (symbol) runtime errors instead of crashes
- [x] VM calls through per-signature `calli unmanaged cdecl` stubs; typed IL calls scalars directly with the address
  cached in the generated module; the C backend declares prototypes, calls directly and reports what to link
- [x] C backend numeric width conversions: lossless widenings as casts, checked narrowings failing with the VM's
  `FLET2005`; calls to `Void` functions
- [x] Exact-width lists (`List<Float32>`, `List<UInt8>`, `List<Int32>`…) as `T *` + `size_t`, and records of
  exact-width fields (`Color { r, g, b, a: UInt8 }`, `Vec3f { x, y, z: Float32 }`) by value; natively stored at their
  own width in list arrays, record cells and value structs, with the VM's range contracts on writes (`FLET2005`)
  and `FLET2003` for a native `UInt64` above `Int64.MaxValue`
- [x] Differential VM / IL / native C tests over libm and a C library compiled during the test, including stack-passed
  arguments of mixed widths

Primary evidence: `Froglet/Compilation/BytecodeCompiler.Externs.cs`, `Froglet/Runtime/FletExternCalls.cs`,
`Froglet/Hosting/FletNativeLibraries.cs`, and `Tests/Froglet.Tests/ExternFunctionTests.cs`; specification §14.6.

## HTTP Server Module

- [x] `http` native module with `HttpServer`, `HttpRequest`, `HttpResponse` and `escapeHtml`, and its physical
  `Froglet/Interfaces/http.fleti` contract asserted equal to the generator's output
- [x] Route handlers as Froglet function values (`get`, `post`, `route`, `notFound`), with `{name}` path parameters
- [x] Request method, decoded path, query, headers, path parameters, UTF-8 body and URL-encoded form; response
  status, headers, text, HTML and JSON encoding of `Map`, `List`, records and scalars
- [x] Threading contract kept: sockets on thread-pool threads, every handler on the thread that drains the host
  scheduler, through `IFletCallbackInvoker.InvokeFunctionValue` on the VM and on typed IL
- [x] Strict HTTP/1.1 parsing with bounded heads and bodies, timeouts, a connection cap, keep-alive,
  `Expect: 100-continue`, graceful closes and refused response splitting; loopback binding by default
- [x] Froglet CLI hosting with a blocking `FletEventLoop`, SIGINT/SIGTERM shutdown, `--port` and `--il`
- [x] Integration tests over real HTTP on an ephemeral port on both the VM and the IL tier

Primary evidence: `Froglet/StandardLibrary/Http`, `Froglet/Hosting/FletEventLoop.cs`,
`Examples/Froglet/web_server`, and `Tests/Froglet.Tests/HttpServerTests.cs`.

## Binary Serialization: Apache Fory XLang and Codecs

- [x] Reified type parameters on native functions: the compiler passes each type argument (explicit, inferred
  from the arguments or from the expected type) as a hidden leading String; `.fleti` renders `native fun f<T>(…)`;
  typed IL hands natives its runtime as the VM does
- [x] A registered native module qualifies its own functions (`fory.encode`), shadowed by any variable or type of
  that name; under a project manifest an included module is reachable qualified too
- [x] `Froglet.Fory`, an optional host assembly (`AddForyModules()`), registered by `froglet` and `frog run`:
  the XLang wire format from the open specification — varints, tagged integers, strings, meta strings in all five
  encodings with dedup, primitive arrays in bulk, LIST/SET/MAP, STRUCT/NAMED_STRUCT in the specification's field
  order, ENUM/NAMED_ENUM, enums with payloads as unions, DURATION, MurmurHash3
- [x] `fory.encode`, `fory.decode<T>` (Result, never a crash), `fory.schemaHash<T>`, `fory.register<T>`,
  `fory.registerId<T>`; plans built once per type from the compiler's record and enum definitions
- [x] Fail-closed decoder: bounded lengths, an element budget, bounded nesting, refused reserved bits, unknown ids,
  dangling references and trailing bytes; a seeded random-input test in the normal suite
- [x] `IFletCodec` with `Json` (the HTTP module's JSON and a typed decoder), `Binary` and `Raw`, and the `codec`
  module (`toBytes`, `fromBytes<T>`, `contentType`)
- [x] Size and speed against JSON recorded (`Tools/FrogletBenchmarks/Reports/serialization-2026-11-21.md`)
- [ ] Native C: functions calling fory are refused with FLETC15xx; the C encoder is designed, not written
- [ ] Interoperability run against pyfory or the Java library (`Tools/ForyInterop/interop.sh`, once installed)

Primary evidence: `Froglet.Fory`, `Froglet/Compilation/BytecodeCompiler.ReifiedNatives.cs`,
`Examples/Froglet/fory`, and `Tests/Froglet.Tests/Fory*Tests.cs`, `CodecTests.cs`, `ReifiedNativeTests.cs`.

## C# Source Generation

- [x] Build-time C# proxy generation for exported Froglet globals, classes, and structs
- [x] Per-runtime `FletTypeHandle`, `FletStaticFieldHandle`, and `FletStaticMethodHandle` contracts
- [x] Separate generated static-type facades
- [x] Generated IL rooting of exported methods not otherwise reachable from Froglet source
- [x] C# `ref` write-back, handle invalidation, struct copying, and explicit context disposal
- [x] `[FletModule]` and `[FletFunction]` native binding attributes
- [x] `[FletType]`, `[FletConstructor]`, `[FletMethod]`, `[FletProperty]`, and `[FletEvent]` native binding attributes
- [x] Handle-backed native construction, instance methods, writable properties, and host-owned event contracts
- [x] Host-scoped registered CLR objects with attributed constructors/factories, instance methods, properties,
  parameters, returns, nullability, and stable identity
- [x] Generated reflection-free `IFletModule` registration
- [x] Generated scalar, nullable scalar, String, Void, and representable optional-parameter adapters
- [x] Multiple invariant scalar, nullable, or registered-object `ref` adapters with alias-preserving VM/IL parity
- [x] Manual `IFletModule`/`FletModuleBuilder` object and reference descriptors with host-scoped VM/IL parity
- [x] Exact fixed-width signed and unsigned numeric metadata
- [x] XML summary and parameter documentation in generated descriptors
- [x] Generated real-time and allocation-policy metadata
- [x] Compile-time `FROGGEN101` through `FROGGEN106` diagnostics
- [x] Compile-time `FROGGEN107` through `FROGGEN114` native type, constructor, member, and event diagnostics
- [x] Compile-time `FROGGEN115` rejection of contradictory native-constructor real-time/allocation policies
- [x] VM/IL parity for generated native calls

Primary evidence: `Froglet.Generators`, `Froglet/Hosting/FletNativeBindingAttributes.cs`,
`Tests/Froglet.GeneratorIntegration`, and `Tests/Froglet.Tests/GeneratedNativeBindingTests.cs`.

## Physical Generated Interfaces

- [x] Normal-build generation at `obj/Froglet/interfaces/<module>.fleti`
- [x] Design-time-build generation for editor discovery
- [x] Deterministic module and file ordering
- [x] UTF-8 output without BOM and LF-only line endings
- [x] Unchanged-file reuse
- [x] Scoped stale-output cleanup
- [x] Configurable output path and generation opt-out
- [x] Descriptor/interface equality coverage
- [x] Stable physical-content snapshot coverage
- [x] Canonical model mapping, ordering, line-ending, and renderer-equality coverage
- [x] JetBrains and VS Code parsing, indexing, completion, hover, signature help, and navigation for generated native
  types, constructors, members, properties, and events

Primary evidence: `Froglet.InterfaceModel`, `Froglet.Generators/FrogletNativeSourceGenerator.cs`,
`Froglet.Generators/buildTransitive/Froglet.Sdk.props`,
`Froglet.Generators/buildTransitive/Froglet.Sdk.targets`, `Tests/Froglet.GeneratorIntegration`, and `Editors`.

## Backend Parity and Validation

- [x] VM execution of the implemented language surface
- [x] Typed dynamic IL execution for whole modules
- [x] VM/IL parity for collections, loops, objects, inheritance, statics, refs, events, errors, and native calls
- [x] Literal/wildcard match lowered to existing VM/IL branches; nullable joins and closures use existing structured
  `ControlFlowStackMismatch` and `ClosureUnsupported` fallbacks when required
- [x] Result propagation and data-enum matching are lowered by typed IL and verified against the VM; every declared
  opcode now has an explicit handling case, so `FLETIL1401` only guards future opcodes
- [x] A control-flow join whose paths carry different IL types for the top of the stack widens that slot to the
  dynamic representation, and the typed path converts on its own edge, so a match arm yielding a payload or a null
  joins a typed arm. Narrow by design: top of stack only, equal depths, unconditional jumps, and no exception region
  in the function; outside that shape the join still reports `FLETIL1305`. Matching `Result` against `Any` still emits
  a jump outside the function body (`FLETIL1603`) - both explicit, neither a silent substitution
- [x] Unit-aware VM Length arithmetic plus IL dynamic-value operations; typed IL also lowers inline Length and
  LengthUnit constants and resolves their `.value`/`.unit` members, verified against the VM by a differential test
  (FLETIL1404 is now a reserved, unproduced code)
- [x] Record types in function signatures, object fields, type tests and object method signatures lowered by typed IL,
  with the nominal record contract checked at the argument and return boundaries the way the VM checks it; proven by
  differential tests over equal, foreign and wrong-definition records (FLETIL1406 is now a reserved, unproduced code)
- [x] `Set<T>`, `Deque<T>`, `PriorityQueue<T>` and the List stack members run identically on the VM and typed IL,
  proven by differential tests and two corpus programs recorded `match`; the native C backend refuses each of them
  with a FLETC15xx reason; their hot operations allocate zero bytes per operation on the VM once storage has grown
- [x] Shared backend-neutral runtime export handles
- [x] Shared module artifacts for initialization and event handlers
- [x] Non-graphical Froglet examples validated in VM and typed IL
- [x] Froglet test suite passing at the audit checkpoint
- [x] Core test suite passing at the audit checkpoint
- [x] Generator and generator-integration builds passing at the audit checkpoint
- [x] Specification, runtime README, generator README, roadmap, and editor handoff maintained in the repository

Primary evidence: `Tests/Froglet.Tests`, `Tests/Froglet.GeneratorIntegration`, `Tests/Core.Tests`,
`Examples/Froglet`, and the root Froglet documentation.

## Scope Boundary

This inventory intentionally does not mark a whole phase complete when only its current VM/IL milestone is complete.
The authoritative unchecked work and its dependency order are maintained in `FROGLET_IMPLEMENTATION_ROADMAP.md`.
