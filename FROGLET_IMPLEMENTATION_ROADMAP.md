# Froglet Implementation Roadmap

This document is the persistent implementation plan for Froglet.
It should be updated whenever a major phase is started, completed, or re-scoped.

## Current Position

Completed or largely in place:

- Core parser, AST, bytecode compiler, and VM pipeline
- Standalone VM execution
- Dynamic IL backend for typed functions and module initializers
- Object model foundations
- Field modifiers: `const`, `readonly`, `private`
- Classes, constructors, methods, value hooks
- Abstract classes
- Interfaces
- Single inheritance with `extends`
- Multiple interface implementation with `: Interface1, Interface2`
- Explicit `override` markers with inherited signature validation
- Direct `super.method(...)` calls to base implementations
- Dynamic object-method dispatch in VM and IL
- Shared IL module artifacts for initialization and event handlers
- IL coverage for collections, slices, iteration, native calls, and runtime callbacks
- VM/IL parity tests for collections, loops, native members, and event state
- Project manifest auto-includes via `froglet.proj`
- Value-semantic `struct` declarations in the VM and dynamic IL backend
- Per-runtime `static` fields and methods on classes and structs

Not complete yet:

- True AOT backend
- Mature object/type-system rules
- Nullable type rules and default initialization semantics
- Explicit module aliases and import collision rules
- Project startup and entry-point configuration
- Standard library metadata and module/package metadata model
- Official runtime/compiler/native extension API
- Syntax extension manifests and lowering pipeline
- Language server architecture
- Final diagnostics pass
- Full spec hardening

## Guiding Principle

Froglet should stay simple for users while becoming more powerful internally.
New advanced features should lower to the standard Froglet AST so that:

- the VM stays generic
- IL stays generic
- AOT stays generic
- editor tooling shares the same source of truth

## Phase Plan

### Phase 1: Solid IL Backend

Status: In progress (shared module, Core event dispatch, and native IL exception regions implemented)

Goals:

- Make whole-file IL execution reliable
- Expand IL support coverage for existing Froglet features
- Keep VM fallback only for unsupported cases
- Preserve source-mapped diagnostics and stable runtime behavior

Completed in the current implementation slice:

- Whole-file IL execution now handles user-defined object methods with concrete arguments
- Void-returning object methods use a dedicated null conversion in generated IL
- Added module-initializer regression coverage for typed object calls and void methods
- Added command-runner coverage proving the standalone `--mode il` path stays on IL for this class of script
- Added shared IL module compilation for module initialization and event handlers
- Added VM/IL parity coverage for list/map state, loops, native members, and event callbacks
- Whole-file standalone IL now compiles declared non-Core events without a VM fallback
- Core window scripts now execute through the same shared IL artifact, including `game.start`, `game.update`, and `game.fixedUpdate`
- Non-graphical examples were manually checked in IL; the remaining invalid example fails during normal Froglet type checking rather than during IL lowering
- `try`, ordered typed `catch`, `throw`, and cleanup unwinding now emit native .NET exception regions without VM fallback
- VM and IL parity covers custom Error subclasses, multiple catches, `finally`, `defer`, and `using`

Exit criteria:

- Main examples that are intended for typed execution run in IL
- Object dispatch, inheritance, and typed calls are stable
- IL and VM produce consistent visible behavior

### Phase 2: True AOT Backend

Status: Planned

Goals:

- Add ahead-of-time Froglet compilation as a first-class backend
- Reuse the same lowered Froglet model as VM and IL
- Support exportable generated C# or a buildable AOT artifact path
- Prepare hot reload and caching architecture around generated artifacts

Exit criteria:

- Froglet code can be compiled without relying on runtime dynamic IL generation
- AOT output is valid for standalone execution or engine integration

### Phase 3: More Mature Type System

Status: In progress

Initial implementation completed:

- `T?` nullable syntax is parsed in declarations, parameters, returns, and generic arguments such as `List<Int?>`
- Declarations may omit their initializer when a safe default exists
- Numeric types default to zero, `Bool` defaults to `false`, nullable types default to `null`, and `List<T>` / `Map` default to new mutable empty collections
- A class without constructor parameters is default-constructible only when its fields have defaults; a parameterless `init()` is also a default construction path
- `List<T>()` is supported as an explicit empty typed-list construction and has the same mutable semantics as a default `List<T>` value
- `??` provides a typed fallback for optional values and `??=` assigns a fallback only when an optional variable is `null`
- `const`, `ref`, untyped declarations, and non-defaultable non-nullable types require an initializer
- Empty list and map field defaults are created independently for every object instance in both VM and IL execution
- `Any` is non-nullable; use `Any?` when an API or variable may contain `null`
- `?.` safely short-circuits nullable field and method access, and `if (value != null)` narrows the value in its true branch
- `if (value is Type binding)` exposes a narrowed binding without an explicit cast
- Multiple ordered catches and `finally` execute consistently in VM and IL
- `defer` and `using` clean up during exception unwinding; `using` requires `Disposable`
- `struct` declarations copy at variable, assignment, argument, return, field, and collection boundaries
- `ref` parameters and aliases preserve explicit mutation of the original struct value
- Struct equality, hashing, and display are structural by default, while explicit value hooks remain supported
- Structs may implement interfaces but cannot be abstract or extend a base class
- `static` fields and methods are addressed through the declaring type and use one storage location per Froglet runtime
- Static methods have no `this`, are not dynamically dispatched, and cannot be abstract or override instance methods
- VM and native dynamic IL have parity coverage for struct copies, `ref`, structural map keys, and static state
- The C# source generator recognizes `export struct` and emits a safe runtime-handle proxy; static members are not
  exposed as instance members

Still required in this phase:

- Extend constructor definite-assignment analysis beyond fields, branches, returns, and conservative loop handling
- Explicit `Optional<T>` and the remaining generic collection rules
- A dedicated C# host API for accessing exported static fields and methods by runtime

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

- `Error`, `throw expression`, `try/catch`, and `on runtime.error(error: Error)` parse and execute in the VM.
- `throw` values are normalized into `Error` values with `code`, `message`, and `filePath` properties.
- A local `catch` receives explicit Froglet throws and VM/native runtime failures, including failures that cross Froglet function calls.
- `throw;` rethrows the current caught error without changing its code, message, or source context.
- `on runtime.error` observes uncaught Froglet and VM/native errors without suppressing the original execution failure.
- `defer expression` runs at normal scope exit, `return`, `break`, and `continue` in last-in-first-out order.
- `using Type name = expression { ... }` scopes the resource to its block and lowers to `name.dispose()` at block exit.
- Ordered typed catches, `finally`, and `if (error is Type binding)` execute in VM and native IL.
- `defer` and `using` execute during throw/unwind as well as normal control-flow exits.
- `Disposable` is a built-in interface contract; Froglet implementers must provide `dispose()` with no parameters.
- Generated IL preserves custom Error objects and normalizes CLR runtime failures into Froglet Error values.

Still required before error handling is complete:

- Implement definite-assignment analysis for variables promoted from a `try` block after terminating catch paths.
- Add AOT exception-region emission when the true AOT backend is introduced.

Target rules after those milestones:

- A `catch` binding is local to its catch block. `throw;` inside a catch rethrows the currently handled error without losing its source context.
- Variables declared directly in a `try` block may be used after it only when every catch path terminates with `return` or `throw`. This is a compile-time flow rule, not a separate syntax form.
- `defer expression;` will run on normal scope exit, `return`, `throw`, `break`, or `continue`, in last-in-first-out order.
- `using Type name = expression { ... }` will require the standard `Disposable` contract and dispose at block exit.
- `Error` will be the shared base class. It will provide `code`, `message`, `filePath`, and optional `cause`; specialized errors such as `AssetError`, `NetworkError`, and `IndexError` may add structured context.
- `if (error is AssetError assetError) { ... }` will be the concise, type-safe way to distinguish subclasses without a separate cast.
- Error classes are ordinary Froglet classes, not ECS components. Core may optionally adapt an unhandled error into an `ErrorEvent` for editor UI, telemetry, or game-level recovery.
- Neither `defer` nor `using` is a memory-management primitive. They deterministically release resources such as files, sockets, native buffers, or graphics handles; the managed garbage collector continues to own object memory.
- Entering a `try` must not allocate. Exceptions remain exceptional control flow and must not be used for normal `game.update` logic; throwing/catching is intentionally treated as an expensive path for real-time code.
- `free` is reserved for a future explicitly unsafe native-memory API and is not part of normal Froglet resource management. `use` is not used as a cleanup keyword because its lifecycle semantics are ambiguous.

Exit criteria:

- The type checker is predictable enough to drive both compiler diagnostics and IDE support

### Phase 4: Standard Library and Metadata Model

Status: Planned

Goals:

- Define richer metadata for standard modules and engine modules
- Support module-provided API docs, signatures, comments, and editor data
- Extend `froglet.proj` so projects can enable named feature manifests
- Introduce first-party manifest loading for Core-driven features
- Support compile-time module aliases with `include ... as ...`
- Define the difference between module inclusion, global member exposure, and feature activation with `use`
- Define project startup configuration: root execution, a named function, an event, or a specific file
- Allow CLI startup options to override project defaults deterministically

Expected direction:

- `include core` loads runtime/API availability
- `include core.window as window` exposes a qualified module alias such as `window.createWindow()`
- `include core.window` exposes its public members directly, with strict collision diagnostics
- `use core.ecs` enables exactly the metadata, syntax, diagnostics, and runtime registrations declared by that manifest

Expected startup configuration:

```json
{
  "startup": {
    "file": "Scripts/Game.flet",
    "kind": "root"
  }
}
```

Supported startup kinds should include `root`, `function`, and engine-specific event/scene entry points. A
function entry must name the function and may declare typed arguments. A Core scene should initialize the module
once, then dispatch its declared game events through the selected backend.

Exit criteria:

- Compiler and tooling can resolve manifests and validate dependencies

### Phase 5: Syntax Extensions and Lowering

Status: Planned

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

- Compiler can load extension manifests
- Parser recognizes activated extensions only when the right manifests are active
- Lowering produces normal Froglet declarations with stable source mapping
- `component`, `system`, and `query` are implemented for first-party ECS
- Dependency validation catches missing required modules such as `core`
- JetBrains/VS Code metadata can be generated or consumed from the same manifest model
- Plugins are loaded through explicit, versioned permission levels
- Feature-defined annotations activated through `use` are understood by the compiler and editors, then consumed or
  lowered before VM/IL/AOT backend compilation
- VM/IL/AOT backends remain unaware of the sugar layer

### Phase 6: Diagnostics Pass

Status: Planned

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

- Common user mistakes produce clear and actionable errors

### Phase 7: Tests and Spec Completion

Status: Planned

Goals:

- Expand end-to-end tests for VM, IL, and AOT
- Add coverage for manifests and syntax extensions
- Add parity coverage for nullable values, default constructors, structs, and static members
- Add project startup and import-alias integration tests
- Add extension permission and annotation activation tests
- Stabilize benchmark scenarios
- Update the language spec with final syntax and rules
- Produce plugin/tooling handoff notes from the same roadmap state

Exit criteria:

- Froglet behavior is documented and regression-tested across its main backends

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

Immediate priority order:

1. Continue strengthening IL support
2. Finish nullable flow, constructor analysis, generic collections, and static C# host interop
3. Build module aliases and project startup configuration
4. Build the metadata and permission model for modules, plugins, annotations, and `use ...` manifests
5. Start the true AOT design and execution pipeline on the stabilized type/metadata model
6. Only then implement syntax extensions such as ECS sugar

## Maintenance Rule

Whenever we finish a phase or change direction, update:

- phase status
- goals
- exit criteria
- next recommended work
