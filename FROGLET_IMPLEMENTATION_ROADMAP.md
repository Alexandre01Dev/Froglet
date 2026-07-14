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

Not complete yet:

- True AOT backend
- Mature object/type-system rules
- Standard library metadata and module/package metadata model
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

Status: In progress (shared module and Core event dispatch implemented)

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

Status: Planned

Goals:

- Improve object assignability and interface/class rules
- Add clearer numeric conversion and promotion rules
- Tighten generic collection typing
- Improve return, override, and constructor typing rules
- Define final override requirements and inherited value-method rules
- Clarify `equals`, `hashCode`, and `toString` behavior across inheritance
- Prepare the type model needed by metadata-driven APIs

Exit criteria:

- The type checker is predictable enough to drive both compiler diagnostics and IDE support

### Phase 4: Standard Library and Metadata Model

Status: Planned

Goals:

- Define richer metadata for standard modules and engine modules
- Support module-provided API docs, signatures, comments, and editor data
- Extend `froglet.proj` so projects can enable named feature manifests
- Introduce first-party manifest loading for Core-driven features

Expected direction:

- `include core` loads runtime/API availability
- `use core.ecs` enables feature metadata and syntax additions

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

#### Phase 5.1: Activation and Registry

Goals:

- Extend the project/module metadata model so a project can activate named syntax features
- Load first-party manifests from engine modules such as `core.ecs`
- Merge active manifests into one syntax-extension registry before parsing source files

Expected activation model:

```text
include std
include core

use core.ecs
use core.scene
```

Expected registry responsibilities:

- know which keywords are active
- know which extension category each keyword belongs to
- know where the extension is valid
- know how the extension lowers into the standard AST
- know which editor-facing metadata is attached to the extension

Expected failure cases:

- unknown `use` target
- missing manifest file
- duplicate extension keyword in the same scope
- incompatible manifests activated together
- manifest requires a module that is not included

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
-> parser with active extension hooks
-> extension-aware syntax tree
-> lowering/desugaring pass
-> standard Froglet syntax tree / semantic model
-> type checking
-> VM / IL / AOT
```

Important rule:

- the parser may produce nodes such as `ComponentDeclarationSyntax` or `QueryDeclarationSyntax`
- those nodes must not survive past the lowering boundary
- everything after lowering should see only normal Froglet constructs

#### Phase 5.4: Lowering / Desugaring

Goals:

- Convert extension nodes into the normal Froglet declaration model
- Preserve meaning, spans, and predictable semantics
- Keep lowering pure and backend-agnostic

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
- VM/IL/AOT backends remain unaware of the sugar layer

### Phase 6: Diagnostics Pass

Status: Planned

Goals:

- Improve project-level errors
- Improve extension-related errors
- Improve type mismatch clarity
- Improve override/inheritance/interface diagnostics
- Improve manifest and dependency diagnostics

Exit criteria:

- Common user mistakes produce clear and actionable errors

### Phase 7: Tests and Spec Completion

Status: Planned

Goals:

- Expand end-to-end tests for VM, IL, and AOT
- Add coverage for manifests and syntax extensions
- Stabilize benchmark scenarios
- Update the language spec with final syntax and rules
- Produce plugin/tooling handoff notes from the same roadmap state

Exit criteria:

- Froglet behavior is documented and regression-tested across its main backends

## Syntax Extension Architecture

The long-term direction is:

1. `froglet.proj` activates modules and feature manifests
2. Froglet loads module/package metadata
3. A syntax-extension registry is built
4. Source is parsed with controlled extension points
5. Extension nodes are lowered to the standard AST
6. Type checking runs on the standard AST
7. VM / IL / AOT compile the standard AST only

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

This keeps the engine modular while preserving a single official implementation path.

## Tooling Alignment

JetBrains, VS Code, and the future language server should consume the same manifest model used by the compiler.

The target architecture is:

- compiler = source of truth for lowering and diagnostics
- shared metadata = source of truth for syntax activation and API shape
- language server = shared semantic layer for editor tooling

## Next Recommended Work

Immediate priority order:

1. Continue strengthening IL support
2. Start the true AOT design and execution pipeline
3. Mature the type system where IL/AOT need stronger guarantees
4. Build the metadata model for modules and `use ...` manifests
5. Only then implement syntax extensions such as ECS sugar

## Maintenance Rule

Whenever we finish a phase or change direction, update:

- phase status
- goals
- exit criteria
- next recommended work
