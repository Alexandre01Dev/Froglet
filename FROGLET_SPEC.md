> **Note (2026-12-10):** the state and plans of CCMEL (the self-hosted compiler and FletVm), the `.fletbc` bytecode file and the native C backend are tracked in `FROGLET_IMPLEMENTATION_ROADMAP.md`; this specification has not been reconciled with them yet.

# Froglet Language Specification

> Document stage: implementation-aligned draft for Froglet 0.1
> Source extension: `.flet`  
> Bytecode extension: `.fbc`  
> Encoding: UTF-8  
> Reference implementation: .NET bytecode compiler and C# virtual machine

Implementation tracking:

- [x] The current VM and dynamic IL language surface is tracked against code and regression tests.
- [x] Delivered behavior is listed in `FROGLET_DELIVERED_FEATURES.md`.
- [ ] Persistent AOT, packages, executable plugins, extensible lowering, LSP, and ECS sections are final.
- [ ] Froglet 0.1 specification is frozen and production-complete.

Use `FROGLET_IMPLEMENTATION_ROADMAP.md` for dependency order and unchecked work. A rule described as future work is
not an implementation claim.

## 1. Vision

Froglet is the native scripting language of FrogEngine. It combines:

- the structured syntax of Java and Haxe;
- the simplicity and dynamic typing of Python;
- modern error handling with `Result`, `match`, and `?`;
- first-class real-time game concepts;
- direct C# integration without Python, `pythonnet`, or another external runtime.

The language principle is:

> Dynamic without magic, concise without ambiguity.

Froglet 0.1 must remain small enough to implement, test, benchmark, and document thoroughly. It does not attempt to
reproduce every feature from Python, Java, or Haxe.

All Froglet code, public APIs, diagnostics, comments, and documentation are written in English.

## 2. Architecture

The compiler and virtual machine live in their own repository, independent from FrogEngine. The engine's
bindings live in the engine's repository and consume Froglet as a package:

```text
Froglet.sln                                  (the froglet repository)
|-- Froglet/
|   |-- Froglet.csproj
|   |-- Text/
|   |-- Diagnostics/
|   |-- Lexing/
|   |-- Parsing/
|   |-- Syntax/
|   |-- Compilation/
|   |-- Bytecode/
|   |-- Runtime/
|   |-- Hosting/
|   `-- StandardLibrary/
|-- Tools/FrogCli/
`-- Tools/FrogletLanguageServer/

FrogEngine.sln                               (the FrogEngine-Csharp repository)
|-- Core/
|   `-- Scripting/FrogletBindings/
`-- Tools/FrogEditor/
```

The dependency direction is mandatory:

```text
Core ----------> Froglet
Froglet --X----> Core
```

Froglet does not know any FrogEngine type. `Core` explicitly registers engine objects, functions, constants, and
events with the Froglet host. Arbitrary access to C# through reflection is not allowed.

The execution pipeline is:

```text
.flet source -> lexer -> parser -> AST -> validation -> compiler -> bytecode -> C# VM -> C# bindings
```

The AST is never walked directly in the game loop. It exists for validation and bytecode generation.

### 2.1 Execution Modes

FrogEditor compiles source in memory:

```text
main.flet -> AST -> in-memory bytecode -> VM
```

Game exports precompile source files:

```text
main.flet -> main.fbc
```

An exported game loads `.fbc` files directly. It does not need to distribute `.flet` files or parse source at
startup. A bytecode module contains:

- a format version;
- a constant pool;
- function bodies and instructions;
- local slot counts;
- closure capture information;
- instruction-to-source mappings;
- required native modules and symbols;
- minimum compatible Froglet and FrogEngine API versions.

An incompatible bytecode module must be rejected before any instruction is executed.

### 2.2 Virtual Machine Model

Froglet 0.1 uses a stack-based VM. Instructions operate on a value stack and indexed slots:

```text
LOAD_LOCAL      0
GET_PROPERTY    x
LOAD_LOCAL      1
LOAD_LOCAL      2
MULTIPLY
ADD
SET_PROPERTY    x
RETURN
```

The VM follows these constraints:

- local variables use indexed slots, not dictionaries on the hot path;
- constants live in a per-module pool;
- value stacks and call frames are reused;
- ordinary numeric operations and local access do not allocate after warm-up;
- native bindings are pre-registered delegates;
- no reflection runs in the frame loop;
- repeated property access may use inline caches;
- validation may emit specialized opcodes such as `ADD_INT` and `ADD_FLOAT`;
- instructions retain source mappings for diagnostics.

`FletValue` uses a compact tagged representation to avoid systematic boxing of numbers. Benchmarks select its exact
memory layout without changing language semantics.

### 2.3 Performance Tiers

Bytecode remains the required portable and debug backend. On platforms that support dynamic code, a typed lowering
can compile eligible functions to .NET IL delegates. Unsupported functions stay on the bytecode VM without changing
their language semantics. The current IL tier supports `Bool` and all concrete signed, unsigned, and floating-point
numeric types in typed control flow, including checked integer overflow, checked narrowing, and CLR-native storage.

FrogStudio loads valid bytecode immediately after a source change, compiles eligible functions in the background,
and swaps delegates only at a frame boundary. Precise instruction stepping can force VM execution. Release exports
reuse the typed lowering to generate C# for Roslyn/AOT instead of relying on dynamic code generation. Restricted
platforms continue to use bytecode for any function not covered by the AOT backend.

Compiled real-time functions poll their execution budget at loop backedges and selected call boundaries rather than
after every source-level operation. Runtime failures are mapped back to Froglet source spans before they cross the
host boundary. These two behaviors are required before automatic IL dispatch is enabled for game callbacks.

### 2.4 Real-Time Target

Froglet targets the soft real-time requirements of games. It aims to respect a frame budget, but it does not claim
hard real-time guarantees. .NET, the garbage collector, the operating system, and graphics drivers may introduce
non-deterministic latency.

| Domain | Purpose | Constraints |
|---|---|---|
| `start` | initialization and loading | allocations and asynchronous operations are allowed |
| `update` | per-frame gameplay | non-blocking, budgeted, allocation-aware |
| `fixedUpdate` | fixed-step simulation | non-blocking, stable order, allocation-aware |
| `task` | loading and deferred work | may suspend; worker code cannot mutate the world directly |

Modules describe whether an event is real-time. Core provides these game-loop contracts and Froglet subscribes with
`on`:

```haxe
on game.update(dt) {
    player.position += velocity * dt;
}

on game.fixedUpdate(step) {
    physics.move(player, velocity, step);
}
```

A callback may declare optional profiling metadata:

```haxe
on game.update(dt) budget 1ms {
    enemies.updateAll(dt);
}

on game.fixedUpdate(step) at 60hz {
    physics.update(step);
}
```

Time budgets produce profiler warnings. Infinite-loop protection uses a VM instruction budget because wall-clock
timing alone is not deterministic enough. The scheduler caps fixed-step catch-up iterations per frame and preserves
stable callback order within a phase.

The reference VM applies a default budget of 1,000,000 instructions to each execution. Hosts may provide a lower
budget per callback. Exceeding it stops execution with `FLET5001` and preserves the current source location.

`event`, `on`, and `emit` belong to the standalone Froglet language. `game.start`, `game.update`, and
`game.fixedUpdate` belong to Core rather than the language. `async` functions and `await` are implemented (§10.1);
`task`, `wait`, `after`, `every`, `budget`, and `at` are reserved syntax whose scheduler support may ship in Froglet 0.2.

An event contract may have multiple handlers. Synchronous source emission and host dispatch invoke every handler in
source declaration order. Event payload expressions are evaluated once before dispatch, so adding a handler never
duplicates argument side effects. VM callbacks apply one instruction budget across the complete handler group.

### 2.5 Real-Time Validation

Inside `update` and `fixedUpdate`, the compiler diagnoses:

- synchronous file I/O;
- blocking waits or locks;
- blocking network calls;
- native functions not declared real-time safe;
- large or repeated allocations;
- repeated string or collection construction;
- loops whose work cannot be reasonably bounded.

```haxe
on game.update(dt) {
    var level = File.read("level.json");
}
```

```text
FLET5004 RealtimeViolation: File.read is not allowed in a real-time callback.
Move this operation to game.start or to a task.
```

Native functions describe their behavior:

```csharp
[FletFunction("move", RealtimeSafe = true, MayAllocate = false)]
public static void Move(Entity entity, Vector3 velocity, float deltaTime)
{
    // Bounded and non-blocking work.
}
```

Missing metadata means a native function is not real-time safe. The compiler checks known metadata and the bytecode
loader verifies it again before execution.

The transitive analysis follows every reachable execution path out of a real-time handler: direct and aliased
function calls, instance method calls, static method calls through their type receiver, `super` calls, declared
`equals` hooks reached through `==`/`!=`, and the complete handler group of every source event dispatched with
`emit`, because synchronous emission runs those handlers inside the caller's frame budget. Native constructors are
allocation boundaries by contract; the binding generator rejects `[FletConstructor]` declarations that claim
`RealTimeSafe = true` or `MayAllocate = false` (`FROGGEN115`).

### 2.6 Time and Scheduling

The runtime distinguishes frame time, fixed simulation time, scaled game time, and unscaled time.

Scheduled syntax never blocks a thread:

```haxe
task loadLevel() {
    var data = await File.read("level.json")?;
    applyLevel(data);
}

after 3s {
    openDoor();
}

every 500ms {
    spawnParticle();
}
```

The compiler transforms tasks into bytecode state machines.

| Domain | Literals |
|---|---|
| Duration | `250ms`, `2s`, `1min` (normalized to seconds) |
| Angle | `90deg`, `1.57rad`, `0.25turn` (normalized to radians) |
| Length | `32px`, `1.5em`, `1rem`, `50vw`, `25vh`, `40%`, `2fr` |

These are numeric literals with an adjacent, recognized unit suffix. `Duration` and `Angle` are distinct static types
whose runtime payload is a `Float`; conversion to seconds or radians happens while lexing/compiling the literal.
`Length` is an inline value `{ value: Float, unit: LengthUnit }`. Its value keeps its original unit because resolving
`em`, `rem`, viewport units, percentages, or fractions requires layout context that the compiler does not have.

Addition and subtraction require matching dimensions; Length values additionally require the same unit. A statically
known mismatch reports `FLET1246`. A dimensional value may be multiplied by a scalar, and divided by a scalar on the
right; other dimensional operations report `FLET1247`. There is no implicit viewport/font conversion or general
`calc()` evaluation. When a Length's unit is not statically known, the VM performs the same-unit check at runtime.

### 2.7 Memory and Garbage Collection

The reference implementation runs on the .NET garbage collector and does not implement a second GC. The host
controls latency modes: collection and preparation happen during loading, followed by a low-latency gameplay mode
when supported.

Garbage collection is a property of a backend, not of the language. Froglet's memory model is defined so that a
backend can reclaim memory **without** a tracing collector, by partitioning the heap by type with no annotation in
the source:

- **records and enums** are reference counted, and need **no weak references**, because that half of the heap is
  acyclic by rule (see 2.7.1);
- **frame-local values** live in a bump-pointer arena that is reset when the frame ends;
- **class `var` fields, mutable `List`/`Map`, and capture cells** are the only cyclic part, and the only part that
  needs a cycle collector.

No syntax expresses this partition. A program cannot name it, opt into it, or annotate against it; the backend
derives it from the type of each value.

The runtime targets these guarantees:

- numeric operations, local access, and jumps do not allocate after warm-up;
- stacks, call frames, and argument storage are reused;
- scheduler collections and event queues are pooled;
- scripts cannot trigger collection from `update` or `fixedUpdate`;
- FrogEditor displays allocation counters per frame;
- pools can be prepared before gameplay starts.

The advanced `Memory` API provides diagnostics, not mandatory manual memory management:

```haxe
var stats = Memory.stats();
print("Allocated this frame: ${stats.allocatedThisFrame}");

Memory.snapshot("before-level");
var result = Memory.collect();
```

`Memory.stats()` exposes at least `managedBytes`, `allocatedThisFrame`, collection counts, and `lastPause`. **Every
one of those metrics is conditional on the backend.** A metric the running backend does not measure is returned as
`null`; it is never replaced by a plausible-looking zero. In particular, on a backend with no collector, collection
counts and `lastPause` are `null`, because a count of collections that never happen and the duration of a pause
that never occurs are not measurements. Which metrics a backend publishes is fixed per backend, not per call, so a
script can read the capability once and keep the answer.

`Memory.collect()` returns `Err(RealtimeViolation(...))` inside a real-time callback. Outside one it **succeeds**.
On a backend with a collector it runs one. On a backend that frees eagerly it does nothing and still succeeds:
"nothing to collect" is the normal answer there, not an error, and a program must not read a successful
`Memory.collect()` as evidence that memory was reclaimed.

The host-side contract behind this section is implemented on .NET by `FletMemoryDiagnostics` in
`Froglet/StandardLibrary`, with its backend description (`FletMemoryCapabilities`), its nullable reading
(`FletMemoryStats`) and its three collection outcomes: collected, nothing to collect, real-time violation. That
type is the specification a native runtime answers to from its own counters. The Froglet-visible `Memory`
namespace itself is **planned, not implemented**: no binding exposes `Memory.stats()` or `Memory.collect()` to a
script yet.

#### 2.7.1 Record and enum acyclicity

**Rule.** The structural graph formed by record fields, enum payloads and the contents of the persistent collections
is acyclic. A structural cycle is not constructible by any Froglet program.

**Cause.** Structural traversal of a value follows record fields, enum payloads and the elements of a
`PersistentList` or the entries of a `PersistentMap`, **and nothing else**. All four are immutable values built from
values that already existed, so following them cannot come back to where it started. A child of any other kind —
`List`, `Map`, `Set`, `Deque`, `PriorityQueue`, a class instance, a function value — is compared, hashed and traversed
as a *reference identity*, never entered. Traversal therefore never crosses a mutable container, so it can never come
back out through one. Record fields and enum payloads are themselves fixed at construction from values that already
exist, which rules out a direct self-reference.

The load-bearing half of that cause is the non-traversal, not field immutability. A record **is** reachable from a
`List` held in its own field:

```haxe
record Loop { links: List, tag: Int }
var links = [];
var loop = Loop(links: links, tag: 1);
links.add(loop);          // legal, and not a structural cycle
```

That program is legal and `loop` is not a cyclic value only because traversal refuses to follow `links`. Were a
container ever made traversable, this very program would build a structural cycle and the rule would die silently.

**Why the rule matters.** It is what makes reference counting complete on the record/enum half of the heap: an
acyclic graph is fully reclaimed by counts alone, so that half needs no cycle collector and no weak references.
Weak references are deliberately absent from the language and no keyword expresses them. Only the cyclic partition
— class `var` fields, mutable containers, capture cells — requires a collector.

**Obligation on implementers.** Widening structural traversal to any mutable container breaks this rule; it is not
an implementation detail. `MemoryModelTests` fails if a container becomes traversable: it asserts that a record's
hash does not move when a container it holds is mutated, and that two records built over the same self-containing
list stay equal.

Reusable buffers and pools are the primary tools for avoiding garbage:

```haxe
var nearby = Buffer(capacity: 128);

on game.update(dt) {
    nearby.clear();
    physics.overlapSphere(player.position, 5m, into: nearby);

    for (entity in nearby) {
        entity.applyDamage(1);
    }
}
```

APIs that can return many values should accept `into:` and fill caller-owned storage.

```haxe
var bullets = Pool(
    capacity: 256,
    create: fun() { return createBullet(); }
);

bullets.warmup();

on fire.pressed {
    match bullets.acquire() {
        Ok(bullet) => bullet.launch(player.position, player.direction)
        Err(error) => print(error.message)
    }
}
```

An exhausted pool returns `Err(PoolExhausted(...))` during a real-time callback instead of growing silently.
Beginners do not need these APIs; FrogEngine should pool common particles, short sounds, timers, and tweens
automatically.

## 3. Minimal Example

```haxe
var win = Window(800, 600, "Froglet");
win.setBackground(0.08, 0.08, 0.12);

var player = win.createSprite(400, 300);
player.setSize(60, 60);
player.setColor(0.3, 0.6, 1.0);

const speed = 300;

on win.update(dt) {
    if (keyDown(Key.LEFT)) {
        player.x -= speed * dt;
    }

    if (keyDown(Key.RIGHT)) {
        player.x += speed * dt;
    }

    player.x = clamp(player.x, 30, 770);
}

win.run();
```

## 4. Lexical Rules

Froglet is case-sensitive. Identifiers start with a Unicode letter or `_`, followed by letters, digits, or `_`.

A unit literal is a numeric literal immediately followed by one recognized suffix: `px`, `em`, `rem`, `vw`, `vh`,
`%`, `fr`, `ms`, `s`, `min`, `deg`, `rad`, or `turn`. The suffix is part of the numeric token, not an identifier
that may be appended after parsing. Named suffixes must end at an identifier boundary. For `%`, the percent sign is
a length suffix only when immediately adjacent to the number and the next character is not a digit, identifier-start
character, or `(`. Otherwise it is the modulo operator: `5 % 2`, `5%2`, `5%foo`, and `5%(x)` all keep `%` as
modulo; `50%` is a length literal.

Recommended naming is `camelCase` for values and functions, `PascalCase` for types, and `UPPER_SNAKE_CASE` for
global constants when appropriate.

Froglet 0.1 keywords are:

```text
var const ref if else while for in is break continue defer using
try catch finally throw fun return on event emit
import include use as exclude export
abstract static override class struct interface extends init private readonly
this super true false null
```

Reserved future words are:

```text
yield task wait after every
at budget persist state goto enum public
```

`async` and `await` were reserved and are now contextual words (§10.1): `await` is an operator when an operand
follows it on the same line, and `async` is a modifier directly before `fun` or before an event handler's body.
Anywhere else both remain ordinary identifiers, so programs that used them as names keep compiling.

`match` is contextual: it remains an ordinary identifier except when a parenthesized subject is followed by a
brace whose first arm begins with a literal or `_` and `=>`. Installed syntax extensions owning `match` take
priority, as do extensions owning `_` when the first arm is a wildcard. See §9 for the implemented subset.

Comments use `//` for one line. Multi-line comments use the conventional slash-star delimiters and are not nested.

A semicolon is optional when a complete statement ends at a newline, before `}`, or at end of file. An expression
continues across lines after a binary operator, after the `(` of a call or `emit`, around the `,` between its
arguments and before its `)`, and inside `[]` and `{}` literals. A line break anywhere else ends the statement, so a
line that starts with an operator is a statement of its own.

## 5. Values and Types

Froglet uses gradual typing. Optional annotations are checked statically when enough information is known and are
always enforced at runtime when a dynamic value crosses an annotated boundary.

| Type | Representation | Example |
|---|---|---|
| `Null` | absence of value | `null` |
| `Bool` | Boolean | `true` |
| `Int` / `Int64` | signed 64-bit integer | `42` |
| `Int8`, `Int16`, `Int32` | exact-width signed integer | `Int32 score = 42` |
| `Byte` / `UInt8` | unsigned 8-bit integer | `Byte alpha = 255` |
| `UInt16`, `UInt32`, `UInt64` | exact-width unsigned integer | `UInt32 mask = 4294967295` |
| `Float` / `Float64` | 64-bit floating point | `3.14` |
| `Float32` | 32-bit floating point | `Float32 dt = 0.016` |
| `Number` | gradual supertype for all numeric values | `var value: Number = 42` |
| `Duration` | statically distinct time quantity; runtime `Float` stores seconds | `250ms` |
| `Angle` | statically distinct angle; runtime `Float` stores radians | `90deg` |
| `Length` | inline `{ value: Float, unit: LengthUnit }` value | `32px` |
| `LengthUnit` | enum used by `Length.unit` | `length.unit` |
| `String` | Unicode string | `"frog"` |
| `Object` | identity-based Froglet class instance | `Enemy()` |
| user `record` | immutable, structurally comparable record value, optionally generic | `Person(name: "Ada", age: 37)` |
| `List` | mutable ordered list | `[1, 2, 3]` |
| `Map` | mutable ordered map | `{name: "Kat"}` |
| `ReadList<T>`, `ReadMap<K, V>` | read-only views of a List or Map, erased to it at runtime (§8) | `ReadList<Int> view = items` |
| `Read<T>` | deep read-only view of any value, erased to it at runtime (§6.2) | `fun show(readonly e: Entity)` |
| `Set<T>` | mutable insertion-ordered hash set | `Set<String>()` |
| `Deque<T>` | mutable double-ended queue (also the queue) | `Deque<Int>()` |
| `PriorityQueue<T>` | mutable min-heap keyed by a numeric priority | `PriorityQueue<Job>()` |
| `PersistentList<T>` | immutable list value with structural sharing | `PersistentList<Int>([1, 2])` |
| `PersistentMap<K, V>` | immutable map value with structural sharing | `PersistentMap<String, Int>({hp: 3})` |
| `SortedSet<T>` | mutable set kept in order (B+tree) | `SortedSet<Int>()` |
| `SortedMap<K, V>` | mutable map ordered by key (B+tree) | `SortedMap<Int, String>()` |
| `SlotMap<T>` | mutable slot map with generational handles | `SlotMap<Enemy>()` |
| `Optional<T>` | allocation-free explicit view of `T?` | `Optional<Int>(42)` |
| `Function` | Froglet or native function | `update` |
| `NativeObject` | explicitly exposed C# object | `Window(...)` |
| `Result<T, E>` | built-in success/error sum value, statically parameterized and runtime-erased to `Result` | `Ok(value)` |
| user newtype | nominal type distinct from its underlying type, erased to it at runtime (§16.5) | `UserId(42)` |
| `Error` | structured error data | `FileError("missing")` |

User-defined plain and positional-payload enums, enum matching, and contextual enum members are implemented in §9.
The built-in `Result<T, E>` is also implemented; its type arguments flow through static inference and source-module
signatures, while its immutable runtime payload uses the data-enum representation. `Result` is reserved and cannot be
redeclared. Immutable user records and copy-with updates are implemented as described in §16.2. Functions, records and
enums can be generic (§16.4): type parameters are checked statically and erased at runtime. Newtypes such as
`type UserId = Int` are distinct nominal types erased to their underlying type (§16.5). `ReadList<T>` and
`ReadMap<K, V>` are read-only views of the mutable collections (§8). `value as T`, `value as? T` (§7.1) and type
patterns in `match` (§9) turn a value of a base class, an interface or `Any` into a narrower type.

Unannotated integer and floating-point literals infer `Int` and `Float`, keeping ordinary scripts simple. A literal
uses its annotation as a checked context, so `UInt8 alpha = 255` needs no suffix or manual cast. Integer-to-integer,
integer-to-float, and float-to-float assignments are range checked; float-to-integer conversion is not implicit.
It is written `Int(value)`, which truncates toward zero and fails with `FLET2009` on NaN, the infinities and values
outside `Int`; `Float(value)` turns any number, a `Number` included, into a `Float` (§13.1).
Integer arithmetic promotes to at least 32 bits. Signed/unsigned combinations use a wider signed representation when
one exists, and otherwise have no safe typed promotion.

The portable VM currently normalizes numeric payloads to signed 64-bit integer and 64-bit floating-point storage
while enforcing exact-width contracts. An integer stored in a place declared with a floating-point type — a local, a
global, a parameter, a return, a field and its default, a record field, an enum payload — is stored as the Float it
widens to, on every backend: `Float y = 7; y / 2` is `3.5`, and `y is Int` is false. The VM does not yet widen the
elements of a collection: `List<Float> xs = [1, 2]` holds Ints there and Floats on typed IL. Typed IL and future generated C# AOT use the descriptor's exact CLR type.
The VM therefore cannot construct `UInt64` values above `Int64.MaxValue` yet; typed IL parameters and returns support
the complete `UInt64` range. Specialized typed collections remain required before narrow annotations reduce VM
collection memory.

### 5.2 Nullability and Optional Values

`T` is non-nullable and `T?` explicitly permits absence. `Optional<T>` uses the same runtime representation as
`T?`; it does not allocate a wrapper. The two forms are assignment-compatible. `Optional<T>` exists for APIs that
benefit from `hasValue`, checked `value`, and `orElse(fallback)` operations. `Optional<T>()` is absent and
`Optional<T>(value)` is present. Nested or redundant optional forms are invalid.

An optional collection must be checked for non-null before ordinary indexing or ordinary `for-in` iteration.
`for (key in collection?)` and `for (key, value in collection?)` skip a null optional collection and otherwise
iterate normally, evaluating the collection once. A bare collection name is non-null within the loop body.
In this header only, a trailing `?` on an optional collection means optional iteration; on a `Result` it retains
its existing error-propagation meaning. Use `collection ?? throw Error("REQUIRED", "Collection required")`
when absence must raise an error instead of skipping the loop.
Passing the result to `print` or applying `??` to it does not make the receiver safe. The current `??=`
implementation supports optional variables only; indexed values and members report `FLET1236`.

These values are false in conditions:

```text
false, null, 0, 0.0, "", [], {}
```

Every other value is true.

A nullable collection is iterated with `for (item in items?)`, which runs zero times when `items` is null and
otherwise iterates it with `items` known not to be null in the body (?9.2).

The current reference implementation stores a native type name and a positive 64-bit host handle in each
`NativeObject`. It never stores or reflects over an arbitrary C# object. Native properties are read with
`object.property`; native methods are called with `object.method(arguments)`.

### 5.1 Math Value Types

A6 adds the unit-bearing value types `Duration`, `Angle`, `Length`, and `LengthUnit`. `Duration` and `Angle` keep
separate static identities even though both are erased to `Float` payloads in the VM (seconds and radians respectively).
They do not implicitly convert to `Float`, `Number`, or one another. `Length` is represented by the VM as a value, not
an allocated/dynamic wrapper, with `value: Float` and `unit: LengthUnit`; its Froglet properties are `length.value` and
`length.unit`. `LengthUnit` enumerates `px`, `em`, `rem`, `vw`, `vh`, `%`, and `fr`. Unit metadata remains attached to
the Length value so the host can resolve context-dependent CSS units later.

Performance-critical math types are VM-native value types implemented in C#, not ordinary Froglet classes and not
opaque engine-object handles. The planned core set is `Vec2`, `Vec3`, `Vec4`, `Quaternion`, `Color`, `Rect`, and
`Matrix4`. Their Froglet syntax remains natural:

```flet
var velocity: Vec2 = Vec2(120, 0);
var next = position + velocity * dt;
```

The C# implementation may use `System.Numerics`, SIMD, inline storage, and specialized bytecode while preserving
portable Froglet semantics. Stateless functions such as `sin`, `cos`, and `lerp` belong to a native `math`
module; `clamp`, `min` and `max` are standard-library globals (§13.4). Froglet classes remain the right choice for mutable gameplay concepts such as `Enemy`, `Inventory`, and
`Quest`. Math value types are planned and are not part of the current executable subset yet.

```haxe
var score = 0;
var speed: Float = 300;

score = "reset"; // Allowed: no annotation.
speed = "fast";  // TypeError: expected Float.
```

## 6. Variables and Scope

`var` declares a mutable variable. `const` declares a value that must be initialized immediately and cannot be
reassigned. User-defined record fields are immutable independently of whether the local variable holding the record
uses `var` or `const`; use the record's `with` expression to create an updated value.

Froglet supports both name-first and type-first declarations. `var` is optional when a type appears first, while
`const` remains explicit:

```flet
var player: Sprite = createSprite(320, 180);
var Sprite enemy = createSprite(500, 180);
Sprite cameraTarget = createSprite(0, 0);
const Sprite mainCharacter = player;
```

These forms have the same type-checking behavior. Type-first declarations provide a familiar Java-like style without
removing the concise inferred form used for local values.

Scope is lexical. Blocks and functions create scopes. Assignment targets the nearest declaration, and assigning an
undeclared name raises `NameError`. Closures capture outer variables by reference in shared heap cells; sibling and
transitively nested closures observe the same mutations, even after the creating function returns. Noncaptured locals
remain ordinary frame slots. Each `for` iteration has a fresh loop-variable cell when captured, as do captured local
declarations reached repeatedly. Module globals are shared by the runtime. Closure values belong to the VM instance
that created them and cannot be invoked in another instance.

```haxe
var count = 0;

fun increment() {
    count += 1;
}
```

### 6.1 Explicit References

A function parameter prefixed with `ref` receives a mutable reference rather than a copied value. Calls must repeat
the modifier, making caller-visible mutation explicit:

```flet
fun addTen(ref value: Int): Void {
    value += 10;
}

Int score = 5;
addTen(ref score);
```

`ref alias = target` and `ref var alias = target` create local aliases. Implemented targets are mutable local or
global variables, mutable Froglet fields, and writable native properties. An alias may forward another reference.
Aliases may exist only inside a function or event, cannot be `const`, and cannot escape through an ordinary value,
return, collection, object field, or global. Event parameters cannot be `ref` because their values are supplied by
the host.

Ref annotations are invariant. `Int` is not compatible with `ref Float`, despite ordinary Int-to-Float widening,
because the callee could write a Float into Int storage. Untyped refs remain dynamic and are validated when used.
Ordinary uncaptured VM local references are allocation-free; captured locals use heap cells, which also serve `ref`
arguments targeting them. C# generated bindings use an external reference cell and copy its final value back to the
C# `ref` argument. A closure may not capture a `ref` alias or a `ref` parameter (`FLET1287`), even if it is invoked
immediately; escape analysis is not yet implemented. Capturing the underlying ordinary local and passing it as `ref`
inside the closure is supported.

#### Reference safety without lifetimes

Froglet has no garbage collector and no lifetime annotations. A `ref` stays sound because it cannot outlive what lent
it and because one call never receives two references that may alias; the semantic checker enforces both, and the VM,
the IL tier and the C backend need no extra check for it.

- **A ref is never stored or returned.** Every ordinary read of a ref yields its value, so `var copy = alias;`,
  `return alias;` and `items.add(alias)` copy the value. Writing `ref` where the reference itself would be kept is
  `FLET1211`: `return ref v;`, `var copy = ref v;`, a global or field initializer, an assignment (`x = ref v`,
  `this.f = ref v`, `list[0] = ref v`), and a List or Map literal element. Its fixes are mechanical: drop `ref` to copy
  the value, or, for a local, declare a ref alias (`ref var copy = v;`). A closure may not capture a ref (`FLET1287`)
  and a ref alias exists only inside a function or event (`FLET1228`). `ref` in any other expression (`1 + ref v`)
  remains `FLET1233`.
- **No two references that may alias in one call** (`FLET1232`): the same storage twice (`swap(ref a, ref a)`, also
  through a ref alias of `a`), or two elements of one collection unless their indices are distinct constants.
  `swap(ref list[0], ref list[2])`, `swap(ref m["a"], ref m["b"])`, `swap(ref p.x, ref p.y)` and
  `swap(ref grid[i][0], ref grid[j][1])` are accepted; `swap(ref list[i], ref list[j])` and
  `swap(ref list[i], ref list[i + 1])` are not, even when the program guarantees `i != j`. Integer constants of
  different signs may alias (`list[-1]` can be `list[2]`).
- **No reference into a container together with the container** (`FLET1239`): `reset(ref list, ref list[0])`,
  `replace(ref p, ref p.x)`, `grow(list, ref list[0])` with `list` passed by value, `keep(p, ref p.items[0])`, and a
  method receiving a reference into its own receiver (`p.bump(ref p.items[0])`, `this.bump(ref this.items[0])`). A
  by-value object with a reference to one of its own fields stays valid (`touch(p, ref p.x)`, `p.bump(ref p.x)`): the
  caller keeps the object alive and a field cannot be resized.
- **A ref alias is not used after its container changes** (`FLET1241`). Inside one function, once a strict prefix of
  the alias's target is resized (`add`, `removeAt`, `pop`, `clear`, `set`, `remove`, `pushBack`, `pushFront`,
  `popBack`, `popFront`, `push`), assigned (`items = []`, `p = Point()`, `grid[0] = [7]`), or passed by `ref`, the
  alias may not be read, written or passed again on any path. The check is a forward data flow over branches, loops
  (a change late in a loop body reaches a use early in the next iteration), `break`, `continue`, `return`, `throw`,
  `try`/`catch`/`finally` and `defer`, so the alias may be used freely before the change and the container changed
  freely after the alias's last use. Writing the aliased element itself (`items[0] = 3`) and changing another element
  (`grid[1].add(6)` with an alias into `grid[0]`) are accepted.

The aliasing rules apply to Froglet functions, methods, constructors and function values. Calls to C# host bindings
are exempt: the generated bridge copies each distinct target into one cell and writes it back once, so
`accumulateRefs(ref value, ref value)` has defined C# `ref` semantics.

What a call site cannot show is answered at run time, and every backend must keep it so: a callee may still reach
the lent storage through a global, through a method of the object that owns it, through a closure, or through a second
variable holding the same object. A reference to a collection element is therefore a (collection, index or key)
handle that keeps the collection alive and is checked on every access (the VM's `FletIndexReference`: an index past
the end is `FLET2501`, never a stray write), and a reference to an object field keeps the object alive for as long as
the reference exists (the VM holds the `FletObject`; native C holds a count). A backend may lower a ref to a raw
pointer only into storage that cannot move during the reference's life: a local of a running frame, or a field of an
object it holds a count on.

Froglet has no `in` (read-only reference) parameter. Records are immutable and shared by reference count, so they
already pass without a copy; only a large `struct` would gain from one, and a backend may pass a struct argument the
callee never writes by address as an optimisation. Should `in` be added, it follows the same rules: never stored or
returned, and it may not alias a `ref` argument of the same call (two `in` arguments may alias each other).

### 6.2 Copies and Read-Only Views: `clone`, `deepClone`, `readonly`, `Read<T>`

> Stage: implemented on 2026-12-10 in the C# compiler, on the VM, typed IL and native C; the web build runs them for
> records, Lists and Maps (it has no classes yet). Not yet in CCMEL. The design and its open questions:
> `Docs/froglet/copy-control.md`.

Objects, Lists and Maps are passed by reference. Froglet never copies one behind the programmer's back; it offers
three explicit ways to stop a callee from changing what the caller holds, each visible at the call or in the
signature.

**`value.clone()` and `value.deepClone()`.** The compiler writes them for every class, List, Map and record; nothing
has to be declared. `clone()` is a shallow copy: a new object (of the same runtime class, a subclass included) or
collection whose fields and elements are the same values as the original's, so nested objects are shared.
`deepClone()` copies nested objects, Lists and Maps too, all the way down. Scalars, Strings, enums, newtypes and
records without mutable parts are values already and are returned as they are; a `struct` is copied as any struct
assignment is. A type the compiler cannot see into (`Any`, an untyped `List`, an interface with an implementer
outside the program, a native handle) is `FLET1623`. A user method named `clone` or `deepClone` wins over the
generated one.

`deepClone()` copies a tree. Two references to one object become two copies, and a cycle is followed until it is
more than 1 000 objects or records deep, where it stops with `FLET2013` rather than exhausting memory. A
`deepClone()` inside a loop or a frame handler (`update`, `fixedUpdate`, a real-time event) is the warning
`FLET1625`: it allocates as much as it copies, every time.

**`clone` parameters.** `fun simuler(clone e: Entite)` gives the callee its own shallow copy, made on entry, so the
caller's object is never changed and the signature says so. The caller writes nothing special. `clone` on a scalar,
record, struct or untyped parameter is `FLET1624`.

**`Read<T>` and `readonly` parameters.** `Read<T>` is a deep read-only view of a `T`: the same object, through a
reference that cannot be used to change it. `fun afficher(readonly e: Entite)` is shorthand for
`fun afficher(e: Read<Entite>)`; `Read<T>` is the spelling for variables, fields and return types.

- A `T` converts implicitly to `Read<T>`, never back: `Read<Entite>` is not assignable to `Entite` or to `Any`
  (`FLET1215`), except as an argument of `print`, `str`, `typeOf` and the other display functions.
- The view is deep. A field read through a view is itself a view: `Read<Entite>`'s `armes: List<Arme>` reads as
  `ReadList<Read<Arme>>`. `Read<List<E>>` is `ReadList<Read<E>>`, `Read<Map<K, V>>` is `ReadMap<K, Read<V>>`, and
  `Read<S>` for a scalar or an immutable record is `S`. This unifies `Read` with the `ReadList` and `ReadMap` of §8.
- Assigning a field through a view, or calling a mutating List or Map member, is `FLET1289`. A method may be called
  through a view only if the compiler can see that it changes neither `this` nor anything reachable from it
  (`FLET1621`); for a method that is overridden, every implementation must pass. Its result is read through a view
  too.
- `view.clone()` is `FLET1627` (the copy would share the nested objects the view protects); `view.deepClone()`
  returns an owned `T`.
- `ref`, `clone` and `readonly` are mutually exclusive on one parameter (`FLET1622`).
- A view promises something about one reference, not about the object: the caller, or another reference, may still
  change it, and the view sees the change.

`Read<T>` costs nothing. It exists only in the checker: the bytecode, its type names and the generated C and IL are
the same as for `T`, with no wrapper, allocation or indirection (`CopyControlTests`). Unlike `ref`, which lets the
callee write the caller's storage, `readonly` makes the opposite promise and the compiler enforces it.

When a function never changes an object, List or Map parameter, `frog check` hints `FLET1626` that it could be
`readonly` (a build does not report hints; `FletCompilation.ReportHints` turns them on), except for overrides and interface implementations, whose signature is not their own.

## 7. Operators

From highest to lowest precedence:

| Category | Operators |
|---|---|
| Access and call | `.`, `[]`, `()` |
| Error propagation | postfix `?` |
| Unary | `!`, `-`, `+` |
| Cast | `as`, `as?` |
| Multiplicative | `*`, `/`, `%` |
| Additive | `+`, `-` |
| Range | `..` |
| Comparison | `<`, `<=`, `>`, `>=` |
| Equality | `==`, `!=` |
| Logical AND | `&&` |
| Logical OR | `||` |
| Fallback | `??` |
| Assignment | `=`, `+=`, `-=`, `*=`, `/=`, `%=` |

`&&`, `||`, and `??` short-circuit. `a ?? b` evaluates `a` once and evaluates `b` only if `a` is `null`; false,
zero, and other non-null values are retained. For `a: T?`, the fallback must be compatible with `T` (or `T?`
if it can be null). The expression has type `T` when the fallback is statically non-null and `T?` when the fallback
is statically nullable or `null`. A statically `Null` left operand takes the type of the fallback, while a dynamic
operand can leave the result type dynamic. A statically non-optional left operand is rejected (`FLET1236`).

Postfix `?` propagates the error of a `Result` (?11). In the source of a `for`, `for (item in x?)`, it has a second
reading when `x` is nullable: the loop is skipped when `x` is null (?9.2). The operand's static type tells the two
apart; everywhere else `?` is the Result operator.

`start..end` includes `start` and excludes `end`.

### 7.1 Casts: `as` and `as?`

`value as T` is a checked cast: it is the value when `value is T` holds at run time, and otherwise the runtime error
`FLET2012`, whose message names the value's run-time type and `T` (`Cannot cast a 'Base' to 'Enemy'.`). It never
gives a wrong value. `value as? T` is the value or `null`, and its static type is `T?`, so the usual null operators
finish the read:

```flet
class Entity { var name: String = "entity"; }
class Enemy extends Entity { var damage: Int = 3; }

Entity thing = Enemy();
Enemy enemy = thing as Enemy;                    // checked: FLET2012 if thing is not an Enemy
Int damage = (thing as? Enemy)?.damage ?? 0;     // the damage, or 0

Map document = { name: "frog", hp: 12 };         // values read from a decoded document are Any
Int hp = document["hp"] as Int;
```

**No C-style cast.** `(Enemy) thing` and `(Int) x` are not Froglet. A type in parentheses directly followed, on the
same line, by an operand (a name, a literal, `this`) is reported as `FLET1113`, which says what to write: `thing as
Enemy`, or `if (thing is Enemy enemy)` to test first, and for a number `Int(x)` (a conversion, which fails instead of
wrapping) or `Float(x)`. Everything else in parentheses stays an expression: `(a) - b`, `(f)(3)`, `(e).dmg`,
`(xs)[1]` and `(x)`.

**What a cast is.** A cast tests and never converts. Once it succeeds, the value is exactly what a declaration of
type `T` initialised with it would hold, and its static type is `T` (`T?` for `as?`). `value as T?` lets `null`
through and checks any other value against `T`; `value as? T?` is `value as? T`. A cast in an expression where the
target type is known still has its own static type: `Enemy e = thing as? Enemy` is `FLET1215`, as for any `Enemy?`.

**Precedence.** `as` and `as?` bind tighter than every binary operator and looser than a prefix operator, member
access, a call, an index and postfix `?` (§7): `a + b as Int` casts `b`, `-x as Int` casts `-x`, `x as Int < 3`
compares the cast value, and `(thing as? Enemy)?.damage` needs its parentheses. A line may end after `as` or `as?`;
the type follows on the next line. A `<` after the target type opens type arguments only when they close as a type
would, so `value as Int < limit` is a comparison.

**The checker.** Every cast falls in one of five cases, decided from the static type `S` of the value (for `as?`,
from `S` without its `?`) and the target `T`:

- *Dynamic*: a value of `S` may or may not be a `T`. That is a cast from `Any` (the main use: values from JSON or a
  `Map`), from an unannotated variable, from a type parameter, from a base class to a subclass, between an interface
  and a class or two interfaces, from `Number` to an integer or floating type, and from `T?` to `T` (`null` fails).
  The run time tests the value.
- *Redundant*: every value of `S` is a `T`, so the cast cannot fail. That is an upcast to a base class or an
  interface, a cast to `Any` or `Number`, or to the type the value already has. It is the warning `FLET1471`, and the
  cast emits nothing.
- *A numeric conversion*: `S` and `T` are two different number types (`3.7 as Int`, `3 as Float`, `n as Int32`,
  `seconds as Duration`). That is `FLET1472`, which points to `Int(x)` (truncation toward zero) and `Float(x)`
  (§13.1): a cast never chooses between truncating and rounding. From `Any` or `Number`, `as Int` is a real test.
- *Impossible*: no value of `S` can be a `T`: two classes unrelated by inheritance, a struct and an interface it does
  not implement, two different records or enums, a `String` and a number, `null` cast to a type without `?`. That is
  `FLET1470`. A newtype is never its underlying type at compile time, so `id as Int` is `FLET1470` too: read it with
  `.value`.
- *Untestable*: the run time cannot tell whether a value is a `T`, because `T` is a generic instance, a type parameter
  or a newtype (§16.4, §16.5). That is `FLET1279`, the limit `is` has.

**Numbers at run time.** A cast tests what `is` tests. An `Int` value is a `Float` at run time (`3 is Float`), so
`(3 as Any) as Float` succeeds and leaves the `Int` as it is on every tier, and `(2.5 as Any) as Int` is `FLET2012`.

**`Any` and overloads.** A cast gives its operand a static type, and overload resolution drops the overloads an
argument's static type cannot reach (§10, disjoint overloads): `describe(value as String)` with `value: Any` calls the
`String` overload directly, where `describe(value)` leaves the choice to the run-time test made for a gradual
argument. The cast is checked first, so an `Int` is never handed to the `String` overload: it is `FLET2012`.

**Backends.** `value as T` compiles to a guard, `CAST_TYPE T`, which fails with `FLET2012` unless the value is a `T`,
followed by the ordinary `CHECK_TYPE T`, which then narrows the value for typed IL and the C backend and can no longer
fail (it is left out for a floating target, where it would turn an `Int` into a `Float`). `value as? T` is a `TYPE_IS`
test whose two paths both join as a dynamic value. The VM, typed IL and the native C backend give the same results and
the same error codes; the native message names `T` only, because native messages are static text.

## 8. Strings and Collections

Strings use double quotes and support common escapes. `${expression}` interpolates an expression; `\$` produces a
literal dollar sign, while a `$` not followed by `{` is literal. Interpolation expressions support nested braces and
quoted strings, including nested interpolated strings. An empty `${}` and an interpolation without a closing `}` are
compile-time errors. Strings are immutable.

Interpolation evaluates each expression once, from left to right, converts it with the standard `str(value)` display
conversion, and concatenates the resulting String parts. `str` uses the same display semantics as `print`, including
`null`, invariant numeric formatting, and an object's `toString()` hook. Interpolation is not real-time safe because
conversion and concatenation may allocate.

The current reference implementation provides `length`, `isEmpty`, `contains`, `startsWith`, `endsWith`, `indexOf`,
`substring`, `replace`, `trim`, `toUpper`, and `toLower`. Search operations are ordinal. Methods that produce a new
String are not real-time safe. String indexing remains planned work. `utf8Length` is the number of bytes the String
takes in UTF-8, a lone surrogate counting as U+FFFD (three bytes): the length a C function receiving the String
measures (§14.6.2). `toUtf8` and `fromUtf8` (§13.7) convert to and from the bytes.

The compiler written in Froglet (`Tools/FletSelfHost`) adds three members, on its FletVm, LLVM and web backends (the
C# compiler, frozen, does not have them): `s.repeat(count)` is `count` copies of `s` end to end (`FLET3002` for a
negative count); `s.padStart(width, fill)` and `s.padEnd(width, fill)` are JavaScript's: `fill`, a space when left
out, is repeated and cut so that the result is `width` UTF-16 code units long, `fill` of any length; `s` comes back
unchanged when it is that long already or `fill` is empty. `s * n`, a String times an Int, is the shortcut of
`s.repeat(n)`: the compiler lowers it to the call, and a project may turn it off (§15.1, "Library syntax"). Only the
String on the left: `n * s` stays `FLET1224`, so the receiver is still evaluated first, as the method's.

Lists are mutable and ordered. The implemented members are `length`, `add`, `removeAt`, `contains`, `indexOf`,
`clear`, `pop`, `last`, `sort`, `resize`, and `truncate`. `resize(length, fill)` makes the List `length` values long,
removing the values past it or appending `fill` until it is; `truncate(length)` removes the values from position
`length` on and leaves a shorter List as it is. A length below 0 or above the largest List (2147483591) is `FLET3002`,
and `fill` is checked as `add`'s argument is. Both are mutations: a List being iterated refuses them, and a
read-only view does not have them. Negative indexes count backward from the end for indexed reads, writes, and `removeAt`;
`-1` selects the last value. Non-integer and out-of-range indexes produce `FLET2501`. A List is also Froglet's stack:
`pop()` removes and returns the last value and `last` reads it without removing it; both are real-time safe, and both
produce `FLET2507` on an empty List. There is no separate Stack type.

`list.sort()` sorts a List in place, ascending, and `list.sort(compare)` sorts it by a function `fun(a, b): Int` that
answers negative when `a` goes first, positive when `b` does and zero for a tie. Both are stable: equal values, and
values the comparator ties, keep their order. Without a comparator the elements are all numbers or all Strings and
compare as SortedSet keys do: numbers exactly (an Int against a Float by value, `2` and `2.0` tie), Strings ordinally
by UTF-16 code unit (`"Apple"` before `"Zebra"` before `"apple"` before `"é"`), with no locale. The checker refuses a
natural sort of an element type that cannot be ordered (`FLET1249`) and a comparator whose type is known not to be a
two-parameter function of the element answering an integer (`FLET1216`); at run time, a value that cannot be ordered,
a NaN, or a mix of numbers and Strings is `FLET2508`, a comparator that is not a function is `FLET2028` (`FLET2029`
for a wrong number of parameters), one that answers anything but an Int is `FLET3002`, and one that changes the List
is `FLET2504`. A comparator that fails propagates its failure unchanged (a `try` around the sort catches what it
threw) and leaves the List as it was. Every backend runs the same bottom-up merge sort, so the comparator is called
the same number of times with the same pairs on the VM, typed IL, native C and the web; O(n log n) comparisons and
O(n) extra memory. A sort moves the List's version, so sorting a List while iterating it is `FLET2504`. `sort` is not
real-time safe.

`List<T>` and `Map<K, V>` are the implemented generic collection contracts. Homogeneous List literals infer their exact element type. An
Numeric combinations use the central promotion rules from section 5; combinations without a concrete safe result
promote to `Number`, and incompatible types infer `Any`. An explicit `List<Any>` disables homogeneous checking. Raw
`List` declarations preserve the
initializer's inferred element type. Indexed reads, `removeAt`, and List iteration propagate `T`; `add` and indexed
writes reject statically known incompatible values with `FLET1226`.

List slices use `list[start:end:step]` with optional and negative bounds. They follow Python's exclusive-end
semantics, including reverse forms such as `list[::-1]` and `list[::-2]`. A slice returns a new `List<T>` and is not
real-time safe. A dynamic zero step produces `FLET2506`.

Maps preserve key insertion order. Identifier keys in literals become Strings. Typed maps validate keys and values,
propagate `K` into key iteration, and return `V?` from `get`. Mutable generic collections are invariant, while raw
`List` and `Map` remain gradual compatibility forms. The implemented members are `length`,
`containsKey`, `get`, `set`, `remove`, and `clear`. Direct access to a missing key produces `FLET2502`;
`map.get(key, fallback)` returns the fallback or `null`. Froglet objects and mutable collections use identity hashing,
so content mutation never invalidates a map key. Removal costs amortised constant time: a removed entry leaves a
tombstone that the map compacts in place, never changing the insertion order a program iterates.

`ReadList<T>` and `ReadMap<K, V>` are read-only views. A `List<T>` is assignable to `ReadList<T>` and a `Map<K, V>` to
`ReadMap<K, V>`; a view offers the reading members (`length`, `contains`, `indexOf`, `last`, `containsKey`, `get`),
indexed reads, slicing and iteration exactly as the collection does, and the checker refuses `add`, `removeAt`, `pop`,
`sort`, `clear`, `set`, `remove`, indexed and compound index assignment, and `ref` to an element (`FLET1289`). `Set`, `Deque`
and `PriorityQueue` have no read-only view yet. Because nothing is written
through a view, `ReadList` is covariant in its element and `ReadMap` in its value (`List<Int>` is assignable to
`ReadList<Number>`, `ReadMap<String, Int>` to `ReadMap<String, Number?>`); the key stays invariant, since `get` and
`containsKey` take one as input. A view is never assignable back to `List`, `Map` or their typed forms, and its type
arguments are required (`FLET1225`). Slicing a view returns a fresh `List<T>` its caller owns, so `view[:]` is the way to
get a mutable copy. A view is the collection itself, not a copy or a wrapper: whoever holds the mutable reference still
changes it, and every view sees those changes. It promises what this reference does, not that the collection is
immutable; a view handed to `Any` and tested with `is List` is the List again. At runtime a view's contract is the raw
`List` or `Map` — the element types are not kept, since a covariant view must not let a backend assume the storage of
the collection it was taken from — so typed IL handles views as dynamic collections.

Three further collections take one type argument each and follow the mutable-collection rules: invariant in `T`, the
bare name (`Set`, `Deque`, `PriorityQueue`) as the gradual form, an empty value from `Set<T>()` or from a declaration
without an initializer, and identity equality. None has a literal: `{}` is already the empty Map.

- `Set<T>` is an insertion-ordered hash set with `length`, `add`, `remove`, `contains`, and `clear`. Members compare
  and hash exactly as Map keys do: by content for numbers, Strings, records and enums, by identity for objects and
  mutable collections. `add` returns whether the value was absent; adding a present value changes nothing and is not
  a mutation during iteration. `for (value in set)` yields values in insertion order.
- `Deque<T>` is a double-ended queue over a ring buffer with `length`, `front`, `back`, `pushFront`, `pushBack`,
  `popFront`, `popBack`, and `clear`, plus List-style indexing (negative indexes included, `FLET2501` out of range)
  and front-to-back iteration. `pushBack` with `popFront` is Froglet's queue; there is no separate Queue type.
- `PriorityQueue<T>` is a binary min-heap with `length`, `push(item, priority)`, `pop`, `peek`, and `clear`. The
  priority is an `Int` or `Float` compared as Froglet's `<` compares numbers; the lowest pops first, and equal
  priorities pop in the order they were pushed, so the pop order is deterministic. A NaN or non-numeric priority
  produces `FLET3002`. A PriorityQueue is not iterable (`FLET1219`): its storage order is not its pop order.

Two further collections are **persistent**: immutable values whose updates return a new collection and share every
unchanged part with the old one, so keeping old versions (an undo history, a replay, a snapshot per frame) costs only
what changed.

- `PersistentList<T>` is a 32-way trie with a tail (Clojure's persistent vector). It reads `length`, `last`, indexes
  (negative included, `FLET2501` out of range) and iterates in order; `add(value)`, `set(index, value)` and
  `removeLast()` return a new list. `contains` searches it.
- `PersistentMap<K, V>` is a hash array mapped trie in the canonical CHAMP layout. It reads `length`, `containsKey`,
  `get(key)` (`V?`), `get(key, fallback)` and `map[key]` (`FLET2502` when missing), and iterates its keys;
  `set(key, value)` and `remove(key)` return a new map. Keys compare and hash as Map keys do. It iterates in an order
  fixed by its keys' hashes, not by insertion; value hashes are deterministic, so that order is the same in every
  run, except for Function and Error keys, which hash by identity.

Both are built empty with `PersistentList<T>()` / `PersistentMap<K, V>()`, or from a source:
`PersistentList<T>(source)` copies a List, Set, Deque or PersistentList, and `PersistentMap<K, V>(source)` a Map or
PersistentMap. A declaration without an initializer holds the shared empty value. They are values, unlike every other
collection: two with equal contents are equal (`==`) and hash alike, they can be record fields and Map keys, and an
immutable record holding one stays a value. Because nothing can write into them they are covariant where no
conversion is needed — a `PersistentList<Int>` is a `PersistentList<Number>` or a `PersistentList<Any>`, and a
`PersistentMap<K, Int>` a `PersistentMap<K, Number>` — while concrete numeric widening (`Int` to `Float`) and a map's
key type stay exact. An indexed write into one, and an update whose result is dropped (`list.add(3);` changes
nothing), are `FLET1259`.

Two more mutable collections keep their keys **in order**, on an in-memory B+tree whose nodes hold 64 keys each:

- `SortedSet<T>` has `length`, `first`, `last`, `add`, `remove`, `contains`, `floor(value)`, `ceiling(value)`,
  `range(from, to)` and `clear`, and iterates in ascending order.
- `SortedMap<K, V>` has `length`, `first`, `last` (keys), `containsKey`, `get`, `set`, `remove`, `floor(key)`,
  `ceiling(key)`, `range(from, to)` and `clear`, reads and writes `map[key]` like a Map, and iterates its keys in
  ascending order.

`floor` returns the greatest key not above its argument and `ceiling` the least key not below it, or `null`.
`range(from, to)` returns the keys from `from` inclusive to `to` exclusive as a `PersistentList`. Keys are all numbers
or all Strings: numbers compare exactly (an Int and a Float by value, so `2^53 + 1` stays above `2^53.0`), Strings
ordinally. A key type that cannot be ordered is `FLET1249` (a type parameter, a newtype or `Any` is checked when a key
arrives); at run time a NaN, a non-number non-String, or a key of the other kind is `FLET2508`. `first` and `last` on
an empty collection are `FLET2507`. Both are identity values and invariant in their type arguments, like Map.

`SlotMap<T>` is the game-engine standard for things that are created and destroyed while other code holds on to them.
`insert(value)` returns a **handle**, an `Int` that is never `0`; `get(handle)` (`T?`), `contains`, `set(handle,
value)` and `remove(handle)` are O(1), and `slots[handle]` reads or writes like a Map key. Removing a value bumps its
slot's generation, so every handle to it is from then on **stale**: `get` returns `null`, `contains`, `set` and
`remove` return `false`, and `slots[handle]` is `FLET2509`, instead of silently reaching whatever value reuses the slot.
A slot whose generation would wrap is retired, so a stale handle never comes back. Values live in one dense array:
`for (value in slots)` walks it with no holes, and `handleAt(i)` is the handle of the i-th value. Removal moves the
last value into the hole, so iteration order is insertion order only until the first removal. `insert` and `clear`
are forbidden in real-time callbacks; every other member, removal included, is allowed.

They are not the planned `ReadList<T>` / `ReadMap<K, V>`: those are read-only *views* of a mutable List or Map, which
the owner can still change underneath, and which compare by identity. A persistent collection is a value that
nobody can change.

Every collection in this section can be constructed without writing its type arguments, the way §16.4 instantiates
generics: `Set()`, `SortedMap()`, `PersistentList(scores)`. The arguments come from the source when there is one
(`PersistentList([1, 2])` is a `PersistentList<Int>`), else from the type the context expects
(`Set<Int> seen = Set()`), else the construction is the bare gradual form, as an empty List literal is `List<Any>`.
Generic functions take and return them like any other type (`fun drain<T>(queue: Deque<T>): List<T>`), and their
runtime contracts keep only the collection's kind.

`pop`, `popFront`, `popBack`, `peek`, `front`, `back`, and `last` produce `FLET2507` on an empty collection. Element
arguments are checked against `T` with `FLET1226`, and every member that returns an element returns `T`. The native C
backend emits every one of them with the virtual machine's observable behaviour — iteration and display order, the
version rules behind `FLET2504`, the handles a `SlotMap` issues, the order ties pop from a `PriorityQueue` — and holds
their elements by type, as it holds a List's. It refuses, with `FLETC1513`, the bare gradual forms and an element it has
no layout for; and sorted and persistent keys other than `Int` or `String`. A persistent collection whose type can lead
back to itself is emitted, but the cycle collector does not look into it (its nodes are shared between versions, so
their edges cannot be counted per cell): a cycle that runs through one is never collected, and nothing is freed early.

Linked lists are deliberately absent. A contiguous array beats a linked list for iteration and for almost every
update on current hardware, and under the reference-counted native memory model a doubly linked list forms cycles
that leak while freeing a long chain recurses.

The cost of every operation, the memory each collection keeps per element, and when to choose which are in
[`Docs/collections.md`](Docs/collections.md). In brief (*n* elements, *k* returned):

| Collection | Read / lookup | Insert | Remove | Iterate | Bytes per element |
|---|---|---|---|---|---:|
| `List<T>` | O(1) index | O(1) amortised at the end | O(1) `pop`, O(n) `removeAt` | O(n) | 25 |
| `Map<K, V>` | O(1) expected | O(1) amortised | O(1) amortised | O(n), insertion order | 69 |
| `Set<T>` | O(1) expected | O(1) amortised | O(1) amortised | O(n), insertion order | 52 |
| `Deque<T>` | O(1) ends and index | O(1) amortised at both ends | O(1) at both ends | O(n) | 25 |
| `PriorityQueue<T>` | O(1) `peek` | O(log n) | O(log n) `pop` | — | 42 |
| `SortedMap<K, V>` / `SortedSet<T>` | O(log n), `floor`, `ceiling`; O(1) `first`, `last` | O(log n) | O(log n) | O(n), ascending; `range` O(log n + k) | 68 / 37 |
| `SlotMap<T>` | O(1) by handle | O(1) amortised | O(1) by handle | O(n), dense | 42 |
| `PersistentList<T>` | O(log₃₂ n) index, O(1) `last` | O(1) amortised, returns a new list | O(1) amortised `removeLast` | O(n) | 25 |
| `PersistentMap<K, V>` | O(log₃₂ n) | O(log₃₂ n), returns a new map | O(log₃₂ n) | O(n), hash order | 71 |

Collection literals, collection construction, and declarations that default to an empty collection allocate and are
forbidden in real-time callbacks. List and Deque indexed replacement allocates nothing in the collection (the virtual machine currently allocates a
small reference cell per indexed write, a known defect; `map.set` and the other methods do not); Map insertion and every
growing operation (`add`, `pushFront`, `pushBack`, `push`) remain forbidden there, while reading and shrinking members
(`contains`, `pop`, `popFront`, `popBack`, `peek`, `front`, `back`, `last`, `length`) are real-time safe. `remove` and
`clear` keep the List/Map rule and are not. Every persistent update allocates a new version and is forbidden there; a
persistent collection's reads, iteration, and an empty one declared without an initializer are allowed. A sorted
collection's `add`, `set`, `map[key] = value` and `range` may allocate and are forbidden; its `contains`,
`containsKey`, `get`, `first`, `last`, `floor`, `ceiling`, `length` and iteration are allowed. The reference implementation supports allocation-free iteration with
`for (item in list)`, `for (key in map)`, `for (key, value in map)`, `for (value in set)`, and `for (item in deque)`.
Maps yield keys and Sets values in insertion order; `for (key, value in map)` yields each entry's key and value
together, in the same order, reading the value at the entry's position rather than looking the key up again. A
SortedMap yields its entries in key order and a PersistentMap in its own order, with one name or two. A collection is
evaluated once before iteration, and structural or value mutation during iteration produces `FLET2504`, with one name
or two.

### 8.1 Iterator chains

A collection that `for` iterates, and a call to the standard `range` (§13.3), take chained adapters and terminals in
the manner of Rust's iterators and Java's streams, without an `.iter()` or `.stream()` step:

```flet
Int total = scores.filter(s -> s > 3).map(s -> s * 10).sum();
List<Int> top = scores.filter(s -> s >= 7).take(2).collect();
Int dot = xs.zip(ys).map((a, b) -> a * b).sum();
Int squares = range(0, 1000).map(i -> i * i).sum();              // builds no List
Map<String, Int> cheap = prices.filter((name, price) -> price < 10);
```

**Sources.** A List, ReadList, Set, Deque or any other collection a `for` iterates with one name yields one value
per step; a Map, SortedMap or PersistentMap yields two, its key and value, as `for (key, value in map)` does. A call
to the standard `range(start, end[, step])` yields the Ints `for (i in start..end step step)` visits, without
building the List `range` would return, so the List size limit does not apply to it. A receiver of any other type
(`Any` included) keeps its own members: the names below are chain members only on a source.

**Adapters** pass one value or two from step to step: `map(f)` (one or two in, one out), `filter(p)`, `take(n)`,
`skip(n)`, `takeWhile(p)`, `skipWhile(p)`, `enumerate()` (one in, `(index, value)` out, counting from 0 the steps
that reach it), `zip(other)` (one in, `(value, otherValue)` out, ending at the shorter, where `other` is a one-value
collection or a `range` call) and `flatMap(f)` (`f` returns a one-value collection whose values all flow on).

**Terminals** end a chain: `collect()` (a `List<T>`, or a `Map<K, V>` for two values, the key set as `map.set`
sets it), `toList()`, `toSet()` (a `Set<T>`), `count()` (`Int`), `sum()` (`Int` for integer values, `Float` for
floating ones, `0` or `0.0` when empty, overflowing as `+` does; other values are `FLET1351`), `min()` and `max()`
(`T?`, `null` when empty; ordered as `sort()` orders, `FLET1249` otherwise; `min` keeps the first of equal values
and `max` the last), `fold(initial, f)` (the type of `initial`; `f(accumulator, value...)`), `reduce(f)` (`T?`),
`any(p)` and `all(p)` (`Bool`), `find(p)` (`T?`) and `forEach(f)` (`Void`). A chain that ends in an adapter is
collected as `collect()` collects it, so `xs.map(f)` is a `List`. `toList`, `toSet`, `sum`, `min`, `max`,
`reduce` and `find` need one value per step (`FLET1350`).

**In place.** Three terminals change the source List instead of reading it, and return `Void`:
`list.retain(p)` keeps the elements `p` accepts, in order, moving them to the front and truncating the rest (no
allocation); `list.replaceAll(f)` stores `f(value)` in each element (`f` must return the element type, `FLET1215`);
and `list.forEach(ref s -> body)` lets the body change each element. `retain` and `replaceAll` are called on the List
itself; `forEach(ref ...)` may follow `filter`, `take`, `skip`, `takeWhile` and `skipWhile`, whose steps are still
the List's elements. A read-only view, a Map, a range, or a `ref` after `map`, `enumerate`, `zip` or `flatMap` is
`FLET1352`; a `ref` parameter anywhere but `forEach` is `FLET1353`, and so is a `ref` lambda that cannot be compiled
in place. The `ref` parameter is the step's copy of the element, written back after the body as a C# binding's `ref`
cell is (§6.1): for a `struct` element, `ps.forEach(ref p -> p.x += 1)` moves every `p`, while
`ps.forEach(p -> p.x += 1)` changes copies only; objects and Lists are shared either way. It follows `ref`'s rules:
it is never stored, and a closure may not capture it (`FLET1287`). These writes are the only changes the loop allows
itself: a function that otherwise changes the List is still `FLET2504`, checked before each write.

**Functions.** Each function argument takes as many parameters as the step has values (`fold`'s and `reduce`'s
take the accumulator first); another count is `FLET1350`. An unannotated parameter of a lambda written in the chain
takes the type of its value, which is the one place a lambda's parameter is typed from its context; an annotated one
must accept that type (`FLET1216`). Predicates read their result as `if` reads a condition.

**Evaluation.** The source is evaluated first, then, left to right, every argument that is not a lambda compiled in
place (a function value, `take`'s and `skip`'s counts, `zip`'s collection, `fold`'s initial value). Then each step
of the source runs through every stage before the next step is read: `xs.map(f).filter(p)` calls `f` and `p`
alternately. No stage runs for a step that a `take` would not let through, nor after `takeWhile`'s predicate first
fails, nor after `any`, `all` or `find` know their answer: `xs.map(f).take(2)` calls `f` twice. `skipWhile` stops
calling its predicate once it has answered false. The source is iterated as `for` iterates it, so a function that
changes the collection being iterated is `FLET2504`.

**No iterator value.** A chain is a compile-time form, not a value: storing `xs.map(f)` stores the collected List,
and a function cannot return a half-built chain. Lazy iterator values need generators or generic classes (§17).

**Lowering.** The compiler fuses a chain into the one loop a person would write: a lambda whose body is an
expression, or a block whose only `return` is its last statement (and which does not `break`, `continue` or
`defer`), is compiled in place, its parameters being the loop's locals, so
it creates no closure and allocates nothing; any other function argument is evaluated once and called per step.
The result is the bytecode of a `for`, which is why the virtual machine, typed IL, native C, the web build and CCMEL
(whose compiler ports this lowering) run a chain as they run that loop, at its cost. A chain whose functions are all
compiled in place and whose terminal is not `collect`, `toList` or `toSet` (nor implicit) is allowed in a real-time
callback; collecting, `flatMap` and a called function value are `FLET5004` there. Docs/froglet/iterators.md gives the
design and the lowering of each stage.

## 9. Control Flow

**Resource scopes.** `using var a = acquire() { ... }` binds one initialized resource.
A parenthesized header accepts one or more initialized declarations separated by semicolons,
with an optional final semicolon. A block is required in both forms. Acquisition runs left to
right. Each binding is in scope for the following declarations and the block. The effect of
`using (var a = acquire(); var b = copy(a)) { work(b); }` is exactly that of two nested
`using` statements. Exiting disposes successfully acquired resources in reverse order,
including on `return`, propagation with `?`, or a throw during a later acquisition.
A declaration without an initializer produces `FLET1107`.

Froglet supports `if`/`else`, `while`, and `for`/`in`. The condition of an `if`, `else if` or `while` statement and
the header of a `for` are written in parentheses; when a block follows, the parentheses may be left out (`if ready {`,
`while n > 0 {`, `for x in xs {`, `for key, value in map {`, `for await item in source {`), the shortcut
`shortcuts.bare-condition` (§15.1, "Core shortcuts"), which reads as the parenthesized form. Without parentheses the
first `{` outside parentheses and brackets ends the condition and opens the block, as in Rust: a map literal, a record
`with { }`, a lambda's block or a `match` there needs the parenthesized form (`if (m == {}) {`). A condition may start
with a parenthesis (`if (a) || b {`); a header that does not read that way is read as the parenthesized form, with its
errors. An `if` expression keeps its parentheses. The frog written in C# requires the parentheses. The current
reference implementation supports `for` over Lists, Maps, and integer ranges.

```haxe
if (health <= 0) {
    destroy();
} else {
    continueGame();
}

for (enemy in enemies) {
    enemy.update();
}

for (i in 0..enemies.length) {
    print(i, enemies[i]);
}

for (i in 10..0 step -2) {
    print(i);
}

for (name, score in scores) {
    print(name, score);
}

for (name, score in scores?) {      // scores is a Map?: nothing runs when it is null (?9.2)
    print(name, score);
}

```

A `for` over a Map, SortedMap or PersistentMap may name two variables, `for (key, value in map)`: the first takes
each entry's key and the second its value, typed from `Map<K, V>` (and from `SortedMap<K, V>` and
`PersistentMap<K, V>`). Both names are local to the body, as the single name is. The loop allocates nothing per step,
so it is allowed in real-time code, and a change to the map in the body stops it with `FLET2504` as the one-name form
does. Anything that yields one item per step names one variable: two names over a List, Set, Deque, SortedSet,
PersistentList, an integer range or a `for await` source, or the same name twice (`for (k, k in map)`), are
`FLET1473`. An untyped `Map` or `Any` is accepted and checked at run time: a value that is not a map stops the loop
with `FLET2503`. The header parses any number of comma-separated names, `for (a, b, c in source)`, so that
destructuring a step's item by position can use the same form; today no source takes three names or more, and such a
loop is `FLET1473`, which names the supported forms.

A conditional can also be used as a value:

```flet
const label = if (health > 0) "alive" else "defeated";
return if (ready) start() else wait();
```

An `if` expression requires parentheses around the condition and an `else` branch. Both branches are expressions,
not statement blocks. Branches may contain other `if` expressions; an `else` belongs to the nearest unmatched
`if`. Line breaks are allowed between clauses, just inside the condition's parentheses, and after the arithmetic,
logical, and assignment operators within the clauses. At statement start, a brace after the condition still opens
an `if` statement block, whose `else` is optional. Map literals can be branches in a value context such as an
initializer, or can be parenthesized to disambiguate a bare expression statement.

The condition is evaluated once; only the selected branch is evaluated at runtime. Conditions use truthiness in
`gradual` code and must produce `Bool` in `strict` code. A direct `x != null` test or `is Type name` binding can
refine the then branch just as it does for an `if` statement; an `is` test without a binding narrows the tested
variable itself (§9.1). Both branches are checked at compile time. Equal
branch types are kept; compatible numeric branches use the existing numeric promotion rules. Joining `null` with
`T` produces `T?`, and a throwing branch does not constrain the type of the other branch. Incompatible branches
are rejected. Parenthesize the entire conditional to apply a trailing operator to its result instead of to its
`else` value.

`enum` declarations define closed sum types with plain or positional-payload variants; an enum may be generic (§16.4):

```flet
enum Direction { North, South, East, West }
enum Load { Idle, Ready(Int), Failed(String) }

Direction heading = Direction.North;
Load current = Load.Ready(3);
var name = str(heading); // "North"
```

Each enum constructor produces a typed value. Equality compares enum type, variant, and payload values; display and
`str()` use the variant name for plain cases and `Variant(payload, ...)` for data-carrying cases. Payload arguments are
checked against their declared types. Named payload fields are not part of this enum slice; immutable records are
described in §16.2. An enum can be declared in an imported source module and exported with `export enum`; `import
m.{ Direction }` and `include m as alias` make it available as `Direction` or `alias.Direction`, both spellings name
the same type, and `alias.Direction.North` / `alias.Load.Ready(1)` construct its values. Patterns name an imported enum
by its imported name or contextually (`.North`). An enum value carries its declared name at runtime, so two different
enums sharing a declared name cannot both be visible in one module (`FLET1310`). A generic enum such as `enum Tree<T> { Leaf(T), Node(Tree<T>, Tree<T>), Empty }` infers
its type argument from the payload (`Tree.Leaf(1)` is a `Tree<Int>`) and a match arm's payload bindings receive the
subject's instantiated types.

`Result<T, E>` is a built-in typed sum with the data variants `Ok(T)` and `Err(E)`. The unqualified constructors
`Ok(value)` and `Err(error)` infer the active payload type; an expected `Result<T, E>` context checks the active payload
against its corresponding type argument. `Result` is reserved, takes exactly two type arguments, and is not a user-defined
generic-type facility. Runtime values use the same immutable enum representation as positional-payload enums; their
runtime type name is `Result`, with generic arguments retained in compiler and module-signature type facts.

A `match` can be a statement or an expression. It accepts signed numeric, String, `true`, `false`, and `null` literals,
`_`, enum variants, and nested payload patterns:

```flet
var label = match (score) { 0 => "none", 1 => "one", _ => "many" };
fun describe(load: Load): String {
    return match (load) {
        Load.Idle => "idle",
        Load.Ready(value) => str(value),
        Load.Failed(message) => message
    };
}
```

Patterns may use `Direction.North`, contextual `.North` when the subject type is known, and `Load.Ready(value)` for
payload binding/destructuring. `Result<T, E>` additionally accepts unqualified `Ok(value)` and `Err(error)` patterns
(and explicit `Result.Ok(...)` / `Result.Err(...)` patterns), in both match statements and expressions. Result payload
bindings receive the corresponding `T` or `E` static type. Expression shorthand `.North` is inferred from an expected enum
type in typed variable initializers/assignments, class-field assignments, positional function arguments, and explicit
function returns; record constructor and `with` field values also provide typed enum contexts. Nested enum and literal
patterns are supported; bindings and `_`
cover a payload. A closed enum match is exhaustive when every declared variant is covered by a whole-variant pattern
(plain case, or payloads covered only by bindings/`_`); Result therefore requires both `Ok` and `Err`, unless `_` is
present. Otherwise it reports `FLET1254`. Duplicate or unreachable arms report `FLET1255`; unknown or mismatched
variants/constructors report `FLET1253`; payload pattern arity reports `FLET1256`; invalid or duplicate enum
declarations/variants report `FLET1252`. A match on a gradual/open subject still requires `_` (`FLET1250`), as does a
non-Bool literal match. A statically `Bool` subject may omit `_` when both Boolean literals are covered, and is checked
at runtime before the compiler relies on that exhaustiveness.

The parenthesized subject is evaluated once. Arms are tested in source order and only the first matching body executes.
Commas, semicolons, or newlines separate arms. Statement arms can be expressions or blocks; expression arms are
expressions (parenthesize a Map literal in statement position). The first arm must be present to disambiguate
`match(...) { children }`, which continues to be a normal call with a child block. Match expression arm types are joined
like `if` expressions, including numeric widening, nullable results, and covariant `Result<T, E>` arguments; incompatible
types report `FLET1251`. The constructor definite-assignment and catch-termination analyses recognize wildcard coverage,
but conservatively do not prove Boolean-only or enum-only coverage. The VM supports enum and Result construction and
matching. Typed IL lowers data-carrying enum operations as well: a payload travels as dynamic values, construction
checks the payload types with the same rule the VM applies, matching compares the enum and variant names as
the VM does, and payload extraction is lowered. `Result` and postfix `?` follow, since they are built on that
representation. An arm that yields a payload pushes a dynamic value where another arm pushes a
typed one; the flow analysis widens such a merged stack slot to the dynamic representation and the typed path
converts on its own edge, so both arms are lowered. The widening is deliberately narrow: only the top of the
stack, only when the depths match and nothing below differs, only on unconditional jumps, and not in a
function that opens an exception region — a jump crossing one is emitted as `leave`, which empties the
evaluation stack. Outside that shape the join still reports `FLETIL1305`. Matching the built-in `Result`
against an `Any` subject emits a jump outside the function body, which the analysis refuses
(`FLETIL1603`).

A record pattern `Person { name, age: 37 }` matches a value of that record whose listed fields match: a field written
alone binds a variable of the same name, `field: pattern` matches the field against any nested pattern (literal, `_`,
binding, enum variant or another record pattern), and fields that are not listed are not tested. It can be a whole arm,
an enum payload (`Shape.Line(Point { x, y }, _)`) or a field of another record pattern, and generic records bind their
fields at the subject's instantiated types. A record pattern whose subject is not statically that record (an `Any`, a
nullable record, a type parameter) tests the record's nominal identity at runtime first. An unknown record or field, a
field listed twice, and a record pattern on a value of another static type report `FLET1248`. A record pattern whose
field patterns all match every value covers its record type, so it makes the match exhaustive and later arms
unreachable (`FLET1255`).

A type pattern `T name` matches a value that is a `T` at run time and binds it, narrowed to `T`, for the arm; `T _`
tests without binding. `T` is anything `is` can test: a class, an interface, a record, an enum, a built-in type such as
`String`, `Int` or `List`. Type patterns are the `match` form of `as?`:

```flet
fun describe(thing: Entity): String {
    return match (thing) {
        Boss boss => "boss in phase ${boss.phase}",
        Enemy enemy => "enemy dealing ${enemy.damage}",
        _ => "harmless ${thing.name}"
    };
}
var count = match (document["tags"]) { List tags => tags.length, String one => 1, _ => 0 };
```

A type pattern may also sit in an enum payload or a record field (`Slot.Full(Boss b)`). It is checked like a cast: a
type the value can never have is `FLET1470` and an untestable one `FLET1279`; a nullable type pattern is `FLET1111`
(match `null` with its own arm). Arms are tested in order, so a type an earlier type pattern already accepts can never
be reached: a subclass after its base, a type after an interface it implements, or the same type twice is `FLET1255`
— write the most specific type first. Froglet has no sealed classes: a class can always gain a subclass, in another
module or later, so arms never list every case of a hierarchy, and a match on types needs `_` (`FLET1250`). The
exception is a type pattern that covers the subject's own static type (`Base b` on a `Base`), which matches every
non-null value and makes the match exhaustive once `null` is covered (otherwise `FLET1254` lists `null`). For a closed
set of cases, use an enum.

When the subject is a variable, each arm sees it narrowed to what the arm's pattern established, as the then-branch of
`if (x != null)` does: an enum-variant or record pattern narrows an `Any` subject to that enum or record and a nullable
subject to its value type, a type pattern narrows it to the pattern's type (never widening it: `Base b` on an `Enemy`
only removes absence), a non-null literal removes absence, and `_` and every arm after a `null` arm see the value
type (`match (name) { null => "anon", _ => name.toUpper() }`). Patterns are resolved against the subject's value type,
and absence is covered by a `null` arm or `_`, so a nullable enum or record subject is exhaustive once every variant and
`null` are covered; otherwise `FLET1254` lists `null` among the missing cases. The narrowing lasts for the arm only:
there is no flow narrowing after the whole `match`, just as there is none after an `if` statement.

Range starts are inclusive and ends are exclusive. Bounds and the optional step are evaluated once. The default step
is `1`; zero is invalid. `step` is a contextual keyword, so event parameters and variables may still use that name.
Ranges lower directly to integer slots and bytecode branches without allocating a range object. `break` and
`continue` are implemented for `while`, collection `for`, and range `for`. `continue` resumes at the condition check
for `while` and at the increment step for both `for` forms.

### 9.1 Narrowing: smart casts and exits

An `is` test narrows the tested variable itself, as `x != null` does, beside the `is Type name` binding:

```flet
fun damage(thing: Entity): Int {
    if (thing is Enemy) { return thing.damage; }        // thing is an Enemy in the branch
    return 0;
}
fun strong(thing: Entity): Bool { return thing is Enemy && thing.damage > 5; }
fun hit(thing: Entity): Int {
    if (!(thing is Enemy)) { return 0; }                 // leaves: thing is an Enemy below
    thing.damage -= 1;
    return thing.damage;
}
```

**Where a test holds.** `x is T` and `x != null` narrow `x` in the then-branch of an `if` statement or expression,
in the body of a `while`, in the body of `for (item in x?)` for `x` (?9.2), and in the right operand of `&&`; `!(x is T)` and `x == null` narrow it in the `else`
branch and in the right operand of `||`. A chain applies every test in order (`x is Enemy && x is Boss` ends at
`Boss`), and an inner test refines an outer one. A branch that certainly leaves — every path ends in `return`,
`throw`, `break` or `continue`, through nested blocks, both branches of an `if`, every arm of a `match` with `_`, a
`try` whose body and catches leave (or whose `finally` leaves) and a `using` body — narrows the rest of the block by
the other branch's condition: `if (!(x is T)) { return; }`, `if (x is T) { } else { return; }`, `if (x == null)
{ return; }`. A `match` statement whose arms all leave except one type pattern `T t` narrows its subject variable to
`T` after it, and one whose `null` arm leaves and whose `_` arm does not narrows it to its value type.

**What narrows.** A local variable or a parameter of the function, and a `readonly` or `const` field of `this`
(`if (this.target is Enemy)`): a `readonly` field is fixed once the object is built, and Froglet's `const` holds a
literal. Never a top-level variable, a variable of an enclosing function seen from a lambda, a `ref` parameter, a
variable passed anywhere by `ref`, a variable a closure assigns, a `var` field, an element (`list[i]`), a call result or
another member: those can change behind the compiler's back — in another function, an event handler, a closure or
through another reference. Bind a name instead: `if (this.target is Enemy enemy)`.

**What ends it.** Any assignment to the variable, compound or through `ref`, and a declaration that shadows its name:
a narrowing after an exit stops before the statement that does it, and a branch that does it is not narrowed at all. A
narrowing from before a loop reaches into the loop only if the body never assigns the variable. A lambda inside a
narrowed region sees the narrowing only if the function never assigns the variable, since the lambda may run later.
An `await` ends nothing: everything that narrows can only be assigned by code the analysis sees. The analysis runs
on the source, before the async lowering rewrites a body into continuations, so a function narrows the same with or
without `await`.

**What a narrowing is.** A test narrows only to a narrower type: `Boss` tested `is Enemy` stays a `Boss`, and a class
tested against an interface it does not implement keeps the class (Froglet has no intersection type; bind a name to
use the interface). Narrowing changes what the checker accepts and emits no instruction: every typed boundary still
checks its value at run time — a field read checks the object's class (`FLET2401`), a parameter, a return, a field
store and a typed declaration their contract — so typed IL and the native C backend never read an object as a class it
does not have. Where a test did not narrow, a missing-member error says why: ``Class 'Base' has no field 'dmg'
(`thing` is not narrowed here: line 9 assigns it)``, and the language server's hover shows the narrowed type, or the
reason.

### 9.2 Optional iteration source: `for (item in x?)`

When the collection of a `for` may be null, a postfix `?` after it says to iterate only if it is not:

```flet
Map<GreetingKey, String>? greetings = loadGreetings();
for (_, value in greetings?) { print(value); }        // nothing happens when greetings is null
for (key in greetings?) { print(greetings[key]); }    // inside, greetings is not null: no ! and no ??
```

`for (p in x?) body` evaluates `x` once. If the value is `null` the loop runs zero times and execution continues after
it; otherwise the loop iterates the value exactly as `for (p in x)` does over the non-nullable type, with the same
order, the same one or two names (`_` is an ordinary name here and in any `for`), the same `break` and `continue`, the
same `FLET2504` on a change under the loop and the same typing of the loop variables. The source can be anything a
plain `for` takes: a List, Map, SortedMap, PersistentMap, Set, Deque, SortedSet, PersistentList or SlotMap. A range has
no optional form (`for (i in 0..n?)` is the Result `?` on `n`, as before) and neither does `for await`.

**Which `?` it is.** The static type of the operand decides, and the Result `?` (?11) does not change:

| Operand of the `?` in a for source | Reading |
|---|---|
| `T?` (a nullable type, `Any?` included) | optional source: the loop is skipped when it is null |
| `Result<T, E>` | error propagation, with its `FLET1268` and `FLET1269` as everywhere |
| `Any` | error propagation, checked at run time, as before |
| a type that is never null (`List<Int>`, a value narrowed not null by an `if`, an earlier `?`) | `FLET1474`: the `?` has nothing to skip, remove it |
| the literal `null` | `FLET1474`: the loop would never run |

Only a `?` written directly on the source is read this way: `for (x in (items?))`, `var copy = items?;` and a `?` in
a range bound or in the body are the Result operator.

**Narrowing.** Inside the body the variable is not null, exactly as in the then-branch of `if (x != null)`: a local or
a parameter is narrowed by the analysis of ?9.1 (the same rules end it: an assignment in the body, a closure that
assigns it, a `ref`), and the body also reads it as the compiler already reads a variable tested by `if (x != null)`, so
that `x[key]`, `x.get(key)` and `x.length` need no `!` or `??`; a top-level variable is refined as it is by an `if`. A
source that is not a plain variable (`for (i in find()?)`) is evaluated once into a hidden temporary and narrows
nothing. The compiler keeps the loop's own copy of the collection as the variable's value in the body only where
nothing can assign the variable there, so the body cannot see a different collection from the one being iterated.

**How it runs.** It is a lowering to what exists: `{ tmp = x; if (tmp != null) { for (p in tmp) body } }`. It adds no
instruction, so the virtual machine, typed IL, the native C backend and the Froglet-written virtual machine run it as
they run any loop; it works in an `async` function, including a body or a source that awaits. A `?` on a Result inside
the body, or in the enclosing Result-returning function, keeps working. Line information, the debugger and stack
traces are those of the loop and its body.

## 10. Functions and Events

Functions support dynamic or annotated parameters, defaults, named arguments, closures, and `return`.

```haxe
fun move(entity, dx: Float, dy: Float = 0) {
    entity.x += dx;
    entity.y += dy;
}

move(player, 10, dy: -5);
```

A function without explicit `return` returns `null`.

Anonymous functions are values: `fun(x: Int): Int { return x + 1; }` or `fun(x) -> x + 1`. The short lambda drops
`fun`: `x -> x + 1`, `(a, b) -> a + b`, `() -> 0` and `(x: Int) -> x * 2`, with `ref` before a parameter where a chain
allows it (§8.1, `ref s -> s.x += 1`). After `->`, a `{` opens a block whose last expression is the value
(`s -> { var t = s * 2; t > 3 }`, as `{ ...; return t > 3; }`); an explicit `return` works too, and a Map literal
there is parenthesised, as in statement position. `->` is the lambda arrow; `=>` is accepted as an alias for code
written before it, and keeps its earlier reading of a `{` as a Map literal (`fun() => {"a": 1}`); match arms keep
`=>`, and both arrows are one token. A project can refuse the alias with Flint's `fat-arrow-lambda` restriction
(in `flint.strict`): a lambda written with `=>` is then `FLINT1005`, and match arms are unaffected. A short lambda is the same node as the `fun` form, so everything below applies
to it. There is no implicit parameter (`it`) and no brace-only lambda (`{ it > 3 }`): a name is always declared
before `->`.
Named functions can also be used as values, and nested named declarations produce closures (including self-recursion).
A local function is visible after its declaration and in its own body; local forward and mutual recursion are not yet
supported. Values can be returned, placed in collections, passed to functions, and stored for non-real-time event
handlers. Calling a non-function value fails with `FLET2028`; wrong indirect-call arity fails with `FLET2029`.

Function type references use `fun(Int, String): T`. Signatures are invariant; a fully annotated lambda or named
function can be checked statically, while values flowing through `Any` are checked against the exact runtime signature.
Unannotated parameter or result types are not inferred from an expected functional type. A nested named function's
local binding is dynamic unless explicitly assigned to a functional type; its arity and parameter types are then
checked at runtime. Function type syntax does not express `ref` parameters or a nullable function value;
`Optional<fun(...): T>` can represent the latter. Indirect calls
accept positional arguments only: named arguments and omitted defaults remain available only to statically resolved
calls. Lambda and nested-function parameter defaults are not supported. Dynamic calls and closure creation are
conservatively rejected in real-time callbacks (`FLET5004`).

The VM executes function values and closure cells. Typed IL lowers function values, the shared cells they capture and
function types in signatures: it builds the value, calls it, and refuses any value that does not belong to its own
module, exactly as the VM refuses a closure from another runtime (`FLET2028`). A captured global is held in one static
`FletReferenceCell` for the whole run and a captured local in one cell of its frame, chosen from the same metadata the
VM reads when it allocates its own cells, so a closure and the code around it read and write one storage; `fun`
iteration bindings get a fresh cell per iteration, and a closure's environment is carried by the value and reaches the
generated method as a trailing argument. `FLETIL1405` is still reported, and the function falls back to the VM, in
three cases: a function that captures cannot be an IL entry point (a root function, an event handler or an exported
method) nor the target of a direct call, because only a function value supplies its environment; and a function value
called with a `ref` argument cannot be bound by the generated dispatch. Unrelated functions remain eligible for IL. A
function value built by typed IL carries no owning virtual machine, so the VM refuses to call it and refuses it as a
function contract, which keeps the two backends from sharing a value neither could execute for the other. Function
values preserve identity, not structural equality.

Defaults and named arguments are bound entirely at compile time for calls to statically resolved Froglet functions,
methods (instance, static, `super`) and constructors. A call is rewritten into a positional call in parameter order,
and each omitted optional parameter receives its default expression at the call site, so the bytecode and both
backends only ever see positional calls:

- Positional arguments come first; a positional argument after a named one is `FLET1292`.
- An unknown name is `FLET1290` (with a "did you mean" suggestion), a parameter supplied twice `FLET1291`, and a
  missing required parameter `FLET1293`. Other arity mistakes remain `FLET1205`, which now describes the accepted
  range ("between 1 and 3").
- Explicit arguments are evaluated once, in source order; their values are then passed in parameter order. Omitted
  defaults are evaluated afterward at the call site.
- A default must be a constant expression: a literal, `null`, a negated numeric literal, or a list or map literal of
  constants (`FLET1295`). List and map defaults are allocated afresh at each call. A required parameter cannot follow
  an optional one (`FLET1296`); `ref` parameters and event handler parameters cannot declare defaults (`FLET1298`);
  a default must match the parameter type (`FLET1216`).
- Native functions, `Error(...)` and implicit Error constructors take positional arguments only (`FLET1294`). A named
  argument passed anywhere else that cannot bind names — collection methods, event emission — is `FLET1297`.

### Named constructors and disjoint overloads

Decided by the user on 2026-11-22: a class has named constructors, and functions, methods, static methods and
constructors may be overloaded when the overloads are *disjoint*. Rejected alternatives are recorded in
`Docs/froglet/overloads-vs-named-constructors.md`.

#### Named constructors

A class has at most one unnamed `init(...)` (or a disjoint overload set of them, below) and any number of named
constructors, in the Dart style:

```flet
class Point {
    var x: Float
    var y: Float
    init(x: Float, y: Float) { this.x = x; this.y = y; }
    init polar(radius: Float, degrees: Float) { ... }
    init origin() { this.x = 0.0; this.y = 0.0; }
}

var a = Point(1.0, 2.0)
var b = Point.polar(2.0, 90.0)
var polar: fun(Float, Float): Point = Point.polar
```

- A named constructor is a full constructor. Required fields must be assigned on every path (`FLET1433`), it may
  write `readonly` fields, and it may use a bare `return`. It is called as `Type.name(arguments)`, with named
  arguments and defaults bound as for any call, and it returns the new instance.
- Named constructors, static methods and static fields share one namespace per class. A clash is `FLET1402`, and
  so is a named constructor named like an instance field or method of the same class. Constructors are not
  inherited.
- `Type.name` without a call is a function value whose type is `fun(parameters): Type`. Each use builds a value
  that allocates and runs that constructor. An overloaded named constructor follows the function-value rule below.
- The first statement of any constructor may be `super(arguments)`, which runs the base class's unnamed
  constructor on `this`, or `super.name(arguments)`, which runs the base class's named constructor `name`. Either
  form anywhere else, in a class without a user-declared base class, or naming a constructor the base class does not
  have, is `FLET1446`. Without such a statement no base constructor runs, which keeps the meaning existing programs
  have.
- Default construction (a field or variable of class type with no initializer) uses the unnamed constructor that
  accepts no arguments.

#### Disjoint overloads

Several functions of a module, several instance methods or static methods of a class, several unnamed `init`
constructors, or several named constructors with the same name, may share that name. The condition: no call can
fit two of them. When the second declaration's parameters overlap an earlier one, it is `FLET1442`, and the message
names both. Two declarations overlap when there is an argument count both accept (counting defaults, and named
arguments by name) at which every argument position has types that can hold the same value:

- `Any`, and an untyped parameter, overlap every type.
- All numeric types overlap each other (`Int`, `Float`, `Number`, every exact width, and `Duration` and `Angle`,
  which are numbers at run time), because widening lets one numeric argument reach any of them. A new overload can
  therefore never silently capture a call an older one accepted.
- `T` overlaps `T?`, and two nullable types overlap each other, since both hold `null`.
- A class overlaps its base classes and its subclasses, and overlaps every interface, because it or a subclass could
  implement it. A struct overlaps only the interfaces it implements. Two interfaces always overlap.
- Two instantiations of the same generic type overlap (`List<Int>` and `List<String>`: an untyped list fits both).
  So do two function types, and two `Future` types.
- `String`, `Bool`, numbers, each record, each enum and each other collection kind are disjoint from each other.
  So are classes unrelated by inheritance, and a struct and any class.

With these rules `init()` and `init(x: Any)` coexist, `init(x: Any)` then `init(x: Int)` is refused, and
`init(a: Any, b: Int)` with `init(a: Any, b: String)` coexist. Other declaration rules:

- A generic function or method cannot be overloaded yet (`FLET1445`).
- The value hooks `toString`, `equals`, `hashCode` and `dispose` cannot be overloaded (`FLET1444`), because the
  runtime finds them by name.
- A method whose parameter types are exactly those of an inherited method with the same name overrides it. Return
  types must match (`FLET1425`). `override` on a method that matches no inherited overload is `FLET1425`, which
  lists the inherited overloads, or `FLET1430` when nothing of that name is inherited. A method that overrides none
  must be disjoint from every inherited method of that name (`FLET1425` otherwise): it is then a new overload.
  Dispatch goes through the overload's bytecode name, so a call through a base-class or interface type reaches the
  override.

**Calls.** The compiler drops the overloads that cannot bind the call: argument count, names, and argument types
whose static types cannot reach the parameter type. When one overload is left, the call is static, exactly as for
an ordinary function. When none is left, it is `FLET1441`, which lists every overload with its signature. Several can
be left only because an argument is gradual (`Any` or untyped). The call then compiles to a small run-time choice:
the arguments are evaluated once, in order, the gradual ones are tested against the remaining overloads'
parameter types, and the one overload that fits is called. Disjointness guarantees at most one fits. When none
does, the last candidate is called and its parameter contract reports the ordinary run-time type error. The choice
uses only `TypeIs` and direct calls, so it means the same on the VM, typed IL and native C. A `ref` argument is
passed as written, never copied into a temporary. Froglet methods are only reached through a receiver whose class
the compiler knows: on an untyped receiver a method call reaches native members only (`FLET1213`). Every method
call is therefore resolved as above, and a dynamic method call, if one is added, must make the same choice at run
time.

**Function values.** Referring to an overloaded name without calling it needs an expected function type that
picks exactly one overload by its parameter types, for example `var f: fun(String): String = describe` or an
argument passed to a parameter of function type. Without one, the reference is `FLET1443`.

**Names.** A name declared once keeps its plain name in bytecode, stack traces, C and JavaScript, so existing
modules and host handles do not change. Each member of an overload set is named by its Froglet parameter types:
`describe(String)`, `Point.init(Float,Float)`, `Point.polar(Float,Float)`, with `Any` for an untyped parameter.
That name appears in bytecode, stack traces and diagnostics, and host handles use it (`FletMethod.SourceName`
keeps the declared name). An override takes the name of the method it overrides. A new method keeps the plain name
only if no other method of that name is visible in its class. Native C gives every function its own C name
(`flet_<name>_<id>`). Identifiers meant to be read are built by `FletOverloadNames.ReadableIdentifier` from the
same types (`area(Circle)` becomes `area_circle`), and the JavaScript emitter names its bindings this way.
`extern` declarations may form an overload set over different C symbols:

```flet
extern "render" fun draw(sprite: Sprite) as "draw_sprite"
extern "render" fun draw(label: String) as "draw_text"
```

The language server shows every overload in signature help and marks the one the arguments select. Hover and go
to definition follow that overload, and completion offers an overloaded name once, with its number of overloads.
The server reads syntax, so the arguments' types are those the file states: literals, typed variables and
parameters, constructions.

`frog build --lib` prefixes the readable identifier with the library's name (`geo_area_circle`) and shows each
overload's Froglet signature above its symbol in the header (`Docs/froglet/c-abi.md`).

Not yet: an exported overload has no explicit export name. Native modules still register one function per name, so
C# overloads need a Froglet name each (`FROGGEN104`); mapping disjoint C# overloads to Froglet overloads, with
`.fleti` listing them, is still to do.

### Trailing child-builder blocks

A call may supply its `children` named argument with a block after its closing parenthesis:

```flet
fun column(children: List): List { return children; }
var result = column() {
    const first = 1;
    first;
    if (true) { 2; }
    for (i in 0..2) { [i, null]; }
};
```

The parentheses are mandatory and `{` must be on the same physical line as `)`, including across comments.
Statement headers (`if`, `while`, `for`, and `using`) and declaration bodies never capture their own braces.
The block is passed through ordinary named-argument binding as `children`; a missing parameter, duplicate argument,
or a native or otherwise unsupported target is diagnosed. Explicit arguments precede the block in evaluation order.

Expression statements contribute their values. Initialized local `var` and `const` declarations introduce scoped
names but do not themselves contribute values; `if` branches and `for` bodies collect their expression statements
recursively. A false `if` without `else` contributes nothing (equivalent to `null`), and a loop contributes the
values from all iterations. Other statements produce `FLET1110`. The resulting fresh List recursively splices only
List values, skips `null`, and keeps strings, maps and other values as single children. Cyclic Lists fail with
`FLET2027`. No framework-specific node types or closures are required. Both VM and dynamic IL implement the operation.

Native events use `on`:

```haxe
on player.collision(other) when other.tag == "Enemy" {
    player.applyDamage(10);
}
```

Event descriptors define parameter count, types, delivery phase, and real-time metadata.

### 10.1 Async functions, `Future<T>` and `await`

A `Future<T>` is a value that is not ready yet. It completes exactly once, with a `Result<T, Error>`:

```flet
fun ready(): Future<Int> { return Future.resolved(42); }
fun broken(): Future<Int> { return Future.failed(Error("Load", "not found")); }
fun later(): Future<String> {
    return Future.from(fun(complete) { pending.add(complete); });   // complete(Ok("done")) when it is
}
ready().then(fun(result) { print(result); });                     // Ok(42), after the current code
```

`Future.resolved(value)` and `Future.failed(error)` build a completed Future. `Future.from(executor)` builds a pending
one and calls the executor at once with a completer of type `fun(Result<T, Error>): Void`, which may be kept and called
later; `T` comes from an annotation on the completer, else from the expected type, else `Any`. Completing a Future twice
is the catchable runtime error `FLET2031`; an exception the executor itself throws propagates to the caller of
`Future.from`. `future.then(callback)` registers a callback for the `Result<T, Error>`; a lambda that leaves its one
parameter unannotated receives that type. `future.detach()` lets a Future run without being awaited. `Future` is a
reserved receiver name the compiler recognizes, as it recognizes `Ok`, `Err` and `Error`; `then` and `detach` are also
std members, so a receiver typed `Any` reaches them at run time. `Future<T>` is covariant in `T`.
Diagnostics: `FLET1970` (`Future.failed` without an Error), `FLET1971` (an executor that cannot take the completer),
`FLET1972` (a `then` callback that cannot take the Result).

`Future.all(futures)` takes a `List<Future<T>>` and gives a `Future<List<T>>` that completes with every value in the
order of the list once all have, or fails with the first failure to arrive; an empty list completes at once with `[]`.
`Future.any(futures)` gives a `Future<T>` that completes with the first value to arrive and fails only when every Future
failed, with the error of the first in the list, or at once with the error `FutureEmpty` for an empty list.
`Future.race(futures)` takes the same list and gives the same value or error as `Future.any`. On the first success,
`race` cancels the other pending Futures (§10.3) unless something else waits for them too. `any` leaves them running.
`Future.withTimeout(future, limit)` gives what the Future gives if it comes within the Duration `limit`, else fails with
the error `TimedOut`; the Future is then cancelled (§10.3), unless something else waits for it too.

They are functions of the library `std.future`, written in Froglet over `Future.from` and `then`, so every backend that
runs Futures runs them. The compiler includes it in the file that writes one of them, so there is nothing to import, and a
program that writes none holds none of it; `include std.future as future;` also gives them as `future.all`, `future.any`,
`future.race` and `future.withTimeout`. A list whose Future type is not known is `FLET1215`.

```flet
var both = await Future.all([fetch("a"), fetch("b")]);      // ["a", "b"], in this order
var first = await Future.any([mirror1(), mirror2()]);       // whichever succeeds first
var text = await Future.race([mirror1(), mirror2()]);       // the first success, and stop the other download
var page = await Future.withTimeout(fetch("a"), 2s);        // or the error TimedOut, and the fetch is stopped
```

**Continuations never run synchronously.** A callback, and the code after an `await`, is always posted to the
scheduler, even when the Future is already complete, so a program sees one ordering whether a value happened to be
ready or not. A host that drains its own loop gives it with `FletHostBuilder.UseScheduler`; continuations then run where
the host drains it, whichever thread completed the Future, and the host collects their failures with
`FletVirtualMachine.TakeAsyncFailures()`. Without one, the VM keeps a queue of its own, and every entry point
(`Execute`, `InvokeFunction`, `InvokeEvent`, `InvokeFunctionValue`) runs it to the end before returning, under what
is left of the instruction budget. A callback that fails makes the run fail with its error, and so does a Future that
failed while nothing ever observed it (`FLET2032`): an asynchronous error is reported where a synchronous one would be.

**`await`.** `await expression` suspends the enclosing function until the `Future<T>` operand completes, then yields
its `T`, or throws its error at the point of the `await`. A trailing `?` applies to the awaited value:
`await load()?` is `(await load())?`. Awaiting something that is not a Future is `FLET1960`.

```flet
fun loadLevel(path: String): Result<Level, Error> {
    var text = await files.read(path)?;
    return Ok(parse(text));
}
```

**Async is inferred.** A function, method, local function or lambda is async when it awaits, or when it is declared
`async` (`async fun ready(): Int { return 1; }`, `async fun() => 3`). An async function declared to return `T` returns
`Future<T>` to every caller, function value, override and interface check; one that declares nothing returns
`Future<Any>`. The code before the first `await` runs at once, in the caller; the rest runs on the scheduler. An event
handler must say so: `on tick() async { ... }`; one that awaits without `async` is `FLET1965`, and a real-time handler
cannot be async (`FLET1967`). `await` outside a function is `FLET1962` (top-level code and field initializers cannot
await; wrap the code in a function), in a constructor `FLET1966`, and inside a trailing child block `FLET1963`.

**Ignored Futures.** An expression statement or a `defer` whose value is a Future is `FLET1961`: a warning in the
gradual edition, an error in strict code. Awaiting it, calling `then` or `detach`, or keeping it in a variable all
consume it.

**Lowering.** The compiler rewrites each async body, AST to AST, into continuation-passing style before bytecode
(`AsyncLowerer`), so every construct keeps its meaning across an `await`. Awaits leave their expressions in evaluation
order: an operand evaluated before an await is saved first, and `&&`, `||`, `??`, `if` and `match` expressions only
evaluate (and await) the branch they select. `if`, `match` and blocks join their branches in a continuation. `while`
and `for` become a trampolined recursive closure, so an iteration that does not suspend repeats without growing the
stack; `for … in` keeps the version-checked iteration of the ordinary loop, and `break` and `continue` keep their
targets. `try`/`catch`/`finally` route an error raised after an await to the right `catch`, and the `finally` runs
before whatever was leaving — the next statement, a `return`, an error, a `break` — continues. `defer` and `using`
are cleanups of the same kind, so a deferred call and a `dispose` run after the awaits of their scope. `?` and
`return` complete the function's Future. Code that neither awaits nor jumps out through a cleanup is left unchanged.
A redeclaration that a split at an `await` would otherwise make legal is still `FLET1201`. A variable declared in a
`try` that awaits is not visible after the `try`.

**`for await`.** `for await (item in source) { ... }` awaits each item of an asynchronous source: anything whose
`next()` returns a Future of a value with `done` and `value` fields, such as a std.sync `Channel`. It is an `await`,
so its function is async, and outside a function it is `FLET1962`.

**Backends.** The VM runs async code. Typed IL refuses the future opcodes with `FLETIL1407`, so a module that awaits
stays on the VM; the native C backend refuses them with `FLETC1502`/`FLETC1503`.

### 10.2 `std.sync`

`std.sync` coordinates async functions that share one thread, with nothing that blocks and nothing that locks: a task
that has to wait suspends on a Future, and whoever frees what it waits for completes it. It is written in Froglet and
comes with `std` on every host. Import the types a program uses by name:

```flet
import std.sync.{ Semaphore, Permit, Channel, Received }

var gate = Semaphore(2);
fun fetch(url: String) {
    using var permit = await gate.acquire() {
        await download(url);       // at most two downloads at once
    }
}

var jobs = Channel(capacity: 8);
fun worker() {
    for await (job in jobs) { await run(job); }
}
```

- `Semaphore(permits)`: `acquire()` is a `Future<Permit>`, at once while a permit is free, otherwise once a holder
  releases one, first in first out; `tryAcquire()` returns a `Permit?` without waiting; `permits()` and `waiting()`.
  A `Permit` is `Disposable`: `using` releases it on every way out of its block, awaits and errors included, and
  releasing it twice releases it once.
- `Channel()` is unbounded; `Channel(capacity: n)` holds at most `n` values and makes `send` wait while full.
  `send(value)` hands a value straight to a waiting receiver; `receive()` waits while empty; `next()` yields
  `Received { value, done }`, which `for await` reads. `close()` ends the waiting receivers, fails the waiting senders
  with `ChannelClosed` and keeps buffered values readable; after it, `send` fails and `receive` drains, then fails with
  `ChannelClosed`. `trySend`, `size()` and `isClosed()` never wait.

A `Channel` carries `Any` values until classes can take type parameters, when it becomes `Channel<T>`.

### 10.3 The host clock: `now`, `sleep` and `Future.cancel`

Time is the host's: `now()` reads a monotonic clock and `sleep(duration)` is a `Future<Void>` that completes once
`duration` has passed on it. They are `std` globals, so a source function of the same name takes precedence.

```flet
fun blink() {
    var started = now();
    await sleep(250ms);
    print("waited", now() - started);       // 0.25 under a test clock
}
var timeout = sleep(5s);
timeout.cancel();                           // true: it never completes, and nothing waits for it
```

- The host chooses the clock with `FletHostBuilder.UseClock`: `FletClock.System`, the default, is real time from a
  monotonic stopwatch; a `FletTestClock` starts at `0s` and moves only forward. `now()` returns the clock's `Now` as a
  `Duration`, on the VM and on typed IL. Natively (C, `frog build --lib` included) `now()` reads the platform's
  monotonic clock (`clock_gettime(CLOCK_MONOTONIC)` on POSIX, `QueryPerformanceCounter` on Windows) and on the web
  `performance.now()`; both count seconds from the first reading in the process or page, as `FletClock.System`
  counts from its first use. Only the meaning is shared: the origin is each process's own, so a reading is compared
  with another reading of the same program, never with wall-clock time. `sleep` stays on the VM.
- **Timers belong to the virtual machine that made them** and fire on its scheduler, ordered by deadline and then by
  creation: two sleeps due at the same instant complete in the order they were started, and a continuation after a
  timer is posted like any other. `sleep` with zero or a negative duration completes on the next timer turn, after
  the work already runnable. A NaN or infinite duration is `FLET3002`.
- **Settling waits for timers.** A VM that owns its queue (§10.1) runs what is runnable, then waits for its earliest
  timer — or, on a test clock, jumps the clock to it — fires everything due by then, and repeats until neither work
  nor timers are left or a continuation has failed. A program whose only pending work is `sleep(10min)` therefore
  takes ten minutes on the real clock and no time on a test clock, which is what makes timed tests instant and
  deterministic. The instruction budget still bounds a timer loop. An entry point therefore returns only once the
  sleeps it started are over: right for a script or a test, wrong for a game frame, so a host whose calls must not
  block gives its own scheduler.
- With a host scheduler (`UseScheduler`), a real timer arms a system timer that posts the firing to that scheduler
  when due; a test clock moves when the host calls `FletTestClock.Advance`, and `FletVirtualMachine.RunDueTimers()`
  fires what became due. `PendingTimerCount` tells how many wait.
- `future.cancel()` stops a pending Future and returns `true`; a Future that is complete, or that was already asked to
  stop, returns `false` and is left as it is. What stops depends on the Future:
  - A `sleep`: its timer stops, the Future never completes and no longer holds the run.
  - An async function's: the error `Cancelled` arrives at the `await` the function is at, as if what it awaits had
    failed. Its `catch`, `finally`, `defer` and `using` run, and may await; what the function then gives, or the error,
    is what its Future completes with. When the function awaits another async function that nothing else waits for, that
    one gets the error first, and so on down to the Future at the end, whose timer stops.
  - One made by `Future.all`, `Future.any`, `Future.race` or `Future.withTimeout`: the Futures it is made of are
    cancelled, those that nothing else waits for.
  - One made by `Future.from`: it fails with `Cancelled`, and what its completer is given later is ignored. When the
    executor returns a function, `cancel()` calls it, to stop the work behind the Future:
    `Future.from(fun(complete): fun(): Void { ask(complete); return fun() { forget(complete); }; })`.
- **What cancelling never does.** It does not stop a Future that something else waits for too: only the cancelled wait
  ends. It does not lose a value: one that has already come is delivered, and the error arrives at the next `await` of a
  Future that is not complete yet; a function that awaits no such Future ends normally. It does not interrupt code that
  runs, nor another thread: a function that waits for a worker (`join`) or a `WorkerChannel` gets its answer, and the
  error at its next `await`. `cancel()` on the Future of a `join`, a `send` or a `receive` is `false`.
- A program that cancels a Future need not await it: the `Cancelled` it fails with is not `FLET2032`. A wait of std.sync
  that is cancelled leaves its queue, so no permit and no value goes to it.
- Cancelling is the Froglet-written compiler's (`frog`), natively, on the web and on Java; the C# toolchain still stops
  only `sleep` timers.
- `sleep` needs the VM's scheduler: called from typed IL it fails with `FLET2028`, and a module that awaits stays on
  the VM anyway (`FLETIL1407`).

### 10.4 `std.actors`

`std.actors` brings Erlang/OTP's ideas to Froglet as a library written in Froglet, on §10.1 to §10.3: an actor is an
async loop over its own bounded mailbox, with private state that nothing else touches; a `Supervisor` restarts an
actor that fails. Where Erlang matches untyped tuples at run time, an actor's messages are a type of the program's own,
usually an enum its handler matches exhaustively (`FLET1254` names a forgotten variant), and every send is checked
against it at compile time.

```flet
import std.actors.{ ActorRef, Reply, Supervisor, Strategy, spawn, send, call, answer }

enum Counter { Add(Int), Get(Reply<Int>), Fail }

async fun count(total: Int, message: Counter): Int {
    match (message) {
        Counter.Add(n) => { return total + n; }
        Counter.Get(reply) => { answer(reply, total); return total; }
        Counter.Fail => { throw Error("Boom", "asked to fail"); }
    }
}

fun main() {
    var counters = Supervisor("counters", Strategy.OneForOne, maxRestarts: 3, period: 5s);
    var counter = spawn(name: "counter", initial: 0, handle: count, supervisor: counters);
    await send(counter, Counter.Add(2));                       // send(counter, "two") is FLET1216
    Int total = await call<Counter, Int>(counter, fun(reply) => Counter.Get(reply), timeout: 1s);
    await send(counter, Counter.Fail);                         // restarted from 0, same handle, same mailbox
}
main().detach();
```

Classes cannot take type parameters yet (§16.4), so the typed handles are generic records and the operations are
module functions: `ActorRef<M>` (`id`, `name` and the actor's internal cell) and `Reply<T>`.

- `spawn(name, initial, handle, capacity = 64, supervisor = null): ActorRef<M>` starts an actor. `handle` is a
  `fun(S, M): Future<S>` — declare it `async fun` — that returns the next state; the actor awaits it before taking its
  next message, so messages are handled one at a time, in the order they were sent, and a handler may itself await
  (a call to another actor, a sleep). `initial` is the state the actor starts and restarts from: use an immutable value
  (a record, an enum, a `PersistentMap`); a mutable List or object is shared, not copied, on restart. `capacity`
  bounds the mailbox. A non-empty `name` is registered in the local registry until the actor ends
  (`ActorNameTaken` if a running actor holds it); `""` spawns an anonymous actor.
- `send(actor, message)` waits while the mailbox is full, so a fast sender runs at the actor's pace (backpressure);
  it fails with `ActorStopped` once the actor has ended. `trySend` returns `false` instead of waiting. An actor that
  sends to itself uses `trySend` or a mailbox large enough, since it is the only one that can make room.
- `call<M, T>(actor, ask, timeout = 5s): T` builds the message around a `Reply<T>` with `ask` and waits for
  `answer(reply, value)`. It fails with `CallTimeout` when no answer comes within `timeout` (the clock starts before
  the message waits for room), with the handler's own error when the handler fails on that message, and with
  `ActorStopped` once the actor has ended. `T` comes from an explicit argument or the expected type
  (`Future<Int> total = call(...)`); the actor's side is always typed by the `Reply<T>` in its message. `answer`
  returns `false` for a second answer, or one that comes after the caller gave up, which is dropped.
- `stop(actor)` closes the mailbox: the actor handles what is already in it, refuses the rest with `ActorStopped`, and
  the returned Future completes when it has ended. An actor stopped this way is not restarted. `exited(actor)`,
  `isRunning(actor)` and `restartCount(actor)` observe it.
- `Supervisor(name, strategy, maxRestarts = 3, period = 5s)` supervises the actors spawned with it. When a handler
  fails, `OneForOne` restarts that actor, `OneForAll` every actor it supervises. A restart puts the state back to
  `initial` before the next message; the handle, the name and the messages still in the mailbox survive it, the
  message that failed is dropped, and a handler of an older incarnation that was still awaiting has what it returns
  discarded. More than `maxRestarts` restarts within `period` (on the host clock), and the Supervisor gives up: it
  stops every actor it supervises and `exited()` fails with `SupervisorGaveUp`, naming the actor and its error.
  `onEvent(listener)` hears `SupervisorEvent.Started(name)`, `Restarted(name, error)`, `Stopped(name)` and
  `GaveUp(error)` as they happen; `childNames()`, `restarts()`, `isRunning()` and `stop()`, which stops its actors once
  their mailboxes are drained, complete the surface. `maxRestarts < 0` or `period <= 0s` is `ActorError`.
- `lookup<M>(name): ActorRef<M>?` returns the running actor registered under `name` — trusting the caller for `M`,
  as Erlang's `whereis` does, since type arguments do not exist at run time — and `registered()` lists the names. The
  registry is per runtime, the identity a later cluster routes by.
- **Errors in an actor always land somewhere:** in its Supervisor; in the caller of the `call` whose message failed;
  and, for an actor nobody supervises, in `exited(actor)`, which fails with the error. If nothing awaits that Future
  the run fails with `FLET2032`, at the site of the throw, exactly as an unobserved failed Future does; a Supervisor
  that gives up while nothing awaits its `exited()` fails the run the same way.
- Error codes: `ActorStopped`, `CallTimeout`, `ActorNameTaken`, `SupervisorGaveUp`, `SupervisorStopped` (spawning
  under a stopped Supervisor), `ActorError` (an impossible setting).
- Not yet: nested supervisors (a Supervisor supervising Supervisors), restart intensities per actor, links and
  monitors between arbitrary actors, and distribution — the cluster of Part G routes through the registry by name.

### 10.5 `std.streams`

`std.streams` gives typed asynchronous streams over bounded channels, in Froglet, without Reactor's machinery: a
`Stream<T>` is the reading end of a bounded `Channel` that a producer or an operator's own task fills.

```flet
import std.streams.{ Stream, Sink, generate, push, debounce, map, forEach }

fun main() {
    var keys = generate(fun(sink: Sink<String>) {
        await push(sink, "h");
        await push(sink, "he");
        await sleep(100ms);
        await push(sink, "hey");
    });
    var lengths = map(debounce(keys, 50ms), fun(text: String) => text.length);
    await forEach(lengths, fun(n) { print(n); });        // 2 at 50ms, then 3 when the keys end
}
main().detach();
```

- **Sources:** `streamOf(items, capacity = 16)`; `generate(producer, capacity = 16)`, whose producer — an async
  function of a `Sink<T>` — calls `push(sink, value)`, which waits while the stream is full; `fromChannel(channel)`.
- **Reading:** `for await (item in stream)` (import `std.sync.{ Received }` with it, as for a `Channel`), `forEach(stream,
  action)` — a plain or async action, awaited before the next item — and `collect(stream): List<T>`.
- **Operators**, each a stage with its own task and a buffer of 16: `map(stream, transform)`, `filter(stream, keep)`,
  `mapAsync(stream, transform, concurrency)` (at most `concurrency` async transforms at once, results in the order of
  the items), `take(stream, count)` (then cancels what feeds it), `merge(streams)` (items as they come; it ends when all
  have, and fails with the first that fails), `debounce(stream, quiet)` (an item comes out once `quiet` has passed
  without a newer one, so a burst comes out as its last item; when the source ends, the item still waiting comes out
  at once) and `throttle(stream, interval)` (the first item, then only items at least `interval` after the last one
  let through; the others are dropped). Time is the host clock's (§10.3), so a test clock times them exactly.
- **Backpressure is real:** a consumer that reads slowly leaves the stages in front of it full, and the producer's
  next `push` waits; nothing is dropped, and nothing grows without bound, except where an operator drops by design
  (`filter`, `debounce`, `throttle`).
- **Errors travel downstream:** a producer or transform that fails ends the stream with its error, which the reader
  gets after the items already delivered, and the stages upstream are cancelled. **Cancelling travels upstream:**
  `cancel(stream)`, `take` and a failure close the stages that feed them, whose next `push` fails with
  `StreamCancelled`, which ends a `generate` producer quietly.
- `Stream<T>` is a generic record, so operators are module functions; reading `map(filter(...), ...)` inside out, or
  one stage per line, replaces the fluent chain that generic methods will allow. An impossible setting is
  `StreamError`.

**Backends.** std.actors and std.streams are Froglet source served with `std` (like std.sync); they run on the VM.
Typed IL refuses every module that uses them with `FLETIL1407` and nothing else, so such a module stays on the VM;
the native C backend refuses async with `FLETC1502`/`FLETC1503`.

### 10.6 `std.workers`: shared-nothing parallelism

Async code (§10.1) shares one thread. `std.workers` runs code on several: a **worker** is a thread running a Froglet
runtime of its own — its own heap, cell pool, statics, scheduler and timers — over the same compiled program. Workers
share no mutable memory, so there is no data race, no lock in the language and no atomic reference count; they
communicate by passing values, which cross between runtimes by copy when they are immutable and by `move` when they are
a mutable collection or object the sender gives up. There are no virtual threads: a worker is an OS thread, and a task
inside it is an async function on its scheduler.

```flet
import std.workers.{ Affinity, Band, bands }

fun renderBand(start: Int, end: Int, width: Int, pixels: List<Float>): List<Float> {
    Int index = 0;
    for (y in start..end) {
        for (x in 0..width) { pixels[index] = shade(x, y); index = index + 1; }
    }
    return pixels;
}

fun render(width: Int, height: Int): List<List<Float>> {
    List<Worker<List<Float>>> workers = [];
    for (band in bands(height, cpuCount())) {
        List<Float> pixels = [];
        for (i in 0..(band.end - band.start) * width) { pixels.add(0.0); }
        workers.add(Worker.spawn(renderBand, band.start, band.end, width, move pixels,
            affinity: Affinity.Performance));
    }
    List<List<Float>> image = [];
    for (worker in workers) { image.add(await worker.join()); }   // the buffers come back, not copies
    return image;
}
```

`Worker` and `WorkerChannel` are built in, as `Future` is (a program's own `Worker` takes precedence); `Affinity`,
`Band` and `bands` come from `std.workers`, which is Froglet source served with `std`; `cpuCount()` is a `std` global.

**What a worker sees of its parent: nothing mutable.** A worker starts with its arguments, the values its function
captured, and copies of the consts its code reads (a `const` global or a `static const` holding an immutable value);
every other static of the worker's runtime is its own and starts empty. It cannot reach a mutable object, a mutable
static, a function value or a Future of the runtime that spawned it. The compiler proves this (below), and the runtime
checks at each crossing what a value typed `Any` turned out to be.

**`Worker.spawn(entry, arguments…, affinity: Affinity.Any)`** starts a worker and returns a `Worker<R>`, where `R` is
what `entry` returns (awaited when `entry` is async; `Any` when its return type is not written). The entry is a function
declared at module scope or a lambda written in the call — never a function value from a variable, nor a method, which
would carry its object — so the compiler can see what it captures and which statics it reaches (`FLET1981`). Its
arguments are checked against its parameters (`FLET1205`, `FLET1216`). The worker runs `entry` under the instruction
budget of the entry point that spawned it, counted separately, then settles what it queued, as an entry point does.

- `worker.join(): Future<R>` completes with what `entry` returned, or fails with the error it failed with — the same
  `code` and `message`, so a `catch` treats a worker's error as it would its own. The worker's heap is gone once it
  ends, so its result may be any value, mutable included, and comes back **without a copy**; only a function, a Future,
  a reference or a native object, bound to the runtime or host that made it, cannot come back (`FLET1991` when the
  entry's declared return type says so, `FLET2040` at run time). A mutable result belongs to the first runtime that
  joins (`FLET2044` for another); an immutable one goes to every joiner.
- `worker.joinBlocking(): R` blocks the calling thread instead, for code with no scheduler (top-level code, typed IL);
  a worker cannot join itself (`FLET2045`). `isRunning()`, `placement()` (what the affinity became) and `tier()` (where
  the function ran) complete the handle.
- **An entry point returns once the workers it spawned have ended**, joined or not, so no thread outlives the run. A
  worker that failed while nothing joined it fails the run with `FLET2041`, as an unobserved failed Future does
  (`FLET2032`): an error in a worker is never lost.
- **Deadlock.** When every runtime of a program waits — for a channel value or a worker's end — with nothing runnable,
  no timer and no message in flight, the run fails with `FLET2042` instead of hanging. A runtime whose scheduler its host
  drains (§10.1) can always be called again, so a family that contains one never reports a deadlock, and a thread
  blocked in `receiveBlocking` or `joinBlocking` is not counted: the detector may miss a deadlock, never invent one.
- Under a test clock each worker gets a test clock of its own starting at its parent's time, so virtual time in a worker
  never moves its parent's.

**`worker fun` parameters.** A library function that hands a function to a worker declares the parameter
`f: worker fun(T): R`, or `tasks: List<worker fun(): R>` for several. The argument is then checked **where the library
is called**, as `Worker.spawn`'s entry is: a function declared at module scope, a lambda written in the call — or in the
list literal — whose captures are immutable consts (`FLET1981`, `FLET1982`, the message naming the parameter), whose
reachable statics are consts holding immutable values (`FLET1983`), or the caller's own `worker fun` parameter,
forwarded. Inside the library, such a parameter is read-only and may be called, passed to another `worker fun`
parameter, given to `Worker.spawn` as its entry or as an argument, or sent on a `WorkerChannel`; it crosses by its
function's identity, with copies of its captures and of the consts it reaches, and is a function again in the runtime
that receives it. An ordinary function value never crosses (`FLET1980`, `FLET2040`). A capture that turns out mutable at
run time — a const typed `Any` holding a List — stops the crossing with `FLET2046`. `worker` anywhere else — a variable,
a field, a result, another type argument — is `FLET1992`: the compiler would lose track of where the function was
written.

```flet
fun applyOnWorker(f: worker fun(Int): Int, x: Int): Int {
    return Worker.spawn(fun(g: worker fun(Int): Int, v: Int): Int { return g(v); }, f, x).joinBlocking();
}
const offset = 10;
print(applyOnWorker(fun(n: Int): Int { return n + offset; }, 5));   // 15
```

**`WorkerChannel<T>(capacity: n)`** is a queue between workers with std.sync `Channel`'s surface: `send(value)` (a
`Future<Void>`, waiting while a bounded channel is full), `receive()` (a `Future<T>`, failing with `ChannelClosed` once
closed and empty), `for await (item in channel)`, `trySend(value)`, `close()`, `isClosed()`, `size()`, and the blocking
`sendBlocking(value)` and `receiveBlocking()` for code with no scheduler. It is the one object two workers may both
hold: a host object guarding its own state, never a runtime's object, and a channel or a worker handle may itself be
sent. Waiters are served first in, first out; a waiting receiver takes a value straight from the sender. A send that
fails because the channel closed drops its value. `WorkerChannel<T>(closeWhenIdle: true)` is closed by the runtime when
every runtime of the program waits with nothing that can wake one, instead of that being a deadlock: the queue of a pool,
whose workers, waiting on it with `await`, then end with the program.

**What crosses.** A value crosses between workers — as a `spawn` argument, a captured value, a value sent, a result — in
one of three ways:

- **by copy**, when it is immutable all the way down: `Null`, `Bool`, numbers, `String`, `Duration`, `Angle`, `Length`,
  `Error`, records and enums whose fields are such values, `Result`, optionals, `PersistentList` and `PersistentMap` of
  such values, and channels and worker handles. Nothing can write through such a value, so on the VM the "copy" is the
  value itself;
- **by move**, for a mutable `List`, `Map`, `Set`, `Deque`, `PriorityQueue`, `SortedSet`, `SortedMap` or `SlotMap` whose
  elements are immutable, or an instance of a self-contained class (below), given up with `move`: the object itself
  goes over, and the receiver owns it;
- **handed back**, a worker's result, as above.

A mutable value given without `move` is `FLET1980`, with the advice to move it or send an immutable value; so is a
function, a Future, a native object, a struct or a record holding a mutable field, and a `WorkerChannel<T>` whose `T`
can cross neither way. A spawned lambda may capture only `const` locals holding immutable values (`FLET1982`: a `var`
would silently diverge from the worker's copy), and the code a worker runs — the entry and everything it can call or
build, followed through the bytecode as the runtime does — may read only consts holding immutable values: reading or
writing any other static is `FLET1983`. At run time, a value typed `Any` that cannot cross is `FLET2040`, and a value
written `move x` that cannot move is `FLET2043`.

**`move`** gives up a local variable's value: `Worker.spawn(…, move buffer)`, `channel.send(move buffer)` and
`channel.sendBlocking(move buffer)`. It is the limited form of the ownership transfer of LILYFRAME_PLAN.md Part F1 —
not a general ownership system — and its rules are checked by a flow-sensitive analysis over branches, loops, `break`,
`continue`, `return`, `throw`, `try`/`catch`/`finally` and `defer`, in the shape of the ref-alias analysis (`FLET1241`):

- `move` is written only where a value crosses to a worker (`FLET1984`), and never with `trySend`, which may refuse the
  value and would lose it. `move` is a contextual word: followed by a name it is the operator, anywhere else it stays an
  identifier (`fun move(dx)`, `player.move(1, 2)`, `for (move in moves)`).
- It names a local variable of the function (`FLET1985`): not a field or an element, not a top-level variable (a static
  every function can reach), not a variable of an enclosing function.
- What it holds can move (`FLET1986`): a mutable collection of immutable elements — `List<List<Int>>` cannot move, its
  rows may be shared — or an instance of a **self-contained class**: every field holds an immutable value, and no
  constructor or method of the class or its bases lets `this` escape (hands it to a function, stores it, returns it,
  or captures it in a lambda; `this.field` and `this.method()` are uses, not escapes). Moving an immutable value, which
  crosses by copy anyway, is refused as pointless.
- The function holds **the only reference** (`FLET1987`): the variable was created here — from a literal, a constructor,
  a slice `items[:]`, or a value received from a worker (`receive`, `receiveBlocking`, `join`, `joinBlocking`, the item of
  `for await` over a WorkerChannel) — and has not been stored, passed to a function, assigned to another variable,
  captured or passed by `ref` since. A parameter never qualifies: the caller may still hold the value. Reading the value
  in place keeps it movable: its members and indices, `for … in` over it, comparisons, and `print`, `str`, `len`,
  `typeOf` and `assert`. The message names what shared it and suggests moving a copy (`var copy = items[:];`, then
  `move copy`).
- After the move the variable is dead until it is assigned again (`FLET1988`), on every path that may have moved it,
  a capture by a lambda included; a value moves once (`FLET1989`), so a loop that moves a variable must assign it again
  before the next iteration. The compiled code also clears the variable, so no stale reference survives in the sender.

**Affinity**, honest per platform. `Affinity.Performance` and `Affinity.Efficiency` are tiers the system honours as it
can, and `Affinity.Core(n)` pins the thread to one core where the kernel allows it:

| | macOS | Linux | Windows |
|---|---|---|---|
| `Performance` | thread created with QoS user-interactive: performance cores first | the performance cores sysfs lists (`cpu_core`, or the highest `cpu_capacity`), else unchanged | power throttling off |
| `Efficiency` | thread created with QoS background: efficiency cores only | the efficiency cores sysfs lists, else nice 10 | EcoQoS (power throttling on) |
| `Core(n)` | refused with `WorkerAffinity`: macOS offers no API to pin a thread | `sched_setaffinity` | `SetThreadAffinityMask` |

A .NET thread cannot take a QoS class once it runs, so on macOS a worker that asks for a tier gets a thread created by
`pthread_create` with the class in its attributes. A core that does not exist is refused before any thread starts.
`worker.placement()` says what was applied. Linux and Windows follow their documented APIs and have not been run yet.

**Backends.** The parent runs on the VM, which awaits its workers. A host chooses where workers' functions run
(`FletHostBuilder.RunWorkersOn`): on the worker's VM, the default, or on typed IL whenever the function lowers there —
typed, no capture, no await, no static read — each worker compiling an IL artifact of its own so that its statics stay
its own; `worker.tier()` says which, and why typed IL refused. Code on typed IL uses the blocking channel operations. The
native C backend runs a whole program that spawns workers: it builds the runtime with `FROGLET_RT_WORKERS`, each worker
is an OS thread with a runtime of its own (cell pool, collector, counters, globals, Futures and timers, all
thread-local, counts never atomic), and every value that crosses is written by the sender into plain bytes and read
back by the receiver into its own heap — copy and move alike; `worker.tier()` says `"native"`. Its failure codes are
the VM's, FLET2041 and the FLET2042 deadlock included; worker functions (FLET2046), `closeWhenIdle` channels and
`FROGLET_THREADS` behave as on the VM. A single function, a module's native tier or a library that uses
workers is refused with `FLETC1530`: a worker's runtime is started by the program's entry point.

**Not yet.** Spawning from typed IL; a `server (shards: Auto)` shape for thread-per-core servers (the
networking DSL's); `own` on fields and parameters (LILYFRAME_PLAN.md Part F1 says what it would add); cancelling a
worker; moving a class instance built by typed IL.

### 10.6.1 `std.parallel`: loops on a pool of workers

`std.parallel` (`include std.parallel as parallel`) is Froglet source over `Worker` and `WorkerChannel`. Each call cuts
its work into chunks, hands them one at a time to the workers of a pool — a worker that finishes early takes the next —
and gives the results in the order of the input:

```flet
include std.parallel as parallel;
var squares = await parallel.map(numbers, fun(n: Int): Int { return n * n; });
var primes = await parallel.sum(1000000, fun(i: Int): Int { return if (isPrime(i)) 1 else 0; });
var rows = parallel.rangeBlocking(height, renderRow);                  // the form that does not await
var both = await parallel.all([fun(): Int { return left(); }, fun(): Int { return right(); }]);
```

| Function | Result |
|---|---|
| `map(xs: List<T>, f: worker fun(T): R)` | `List<R>`, `f(x)` in the order of `xs` |
| `mapResults(xs, f)` | `List<Result<R, Error>>`: no failure stops the others |
| `forEach(xs, f: worker fun(T): Any)` | nothing |
| `range(n, f: worker fun(Int): R, from: 0)` | `List<R>` for `from <= i < n` |
| `sum(n, f: worker fun(Int): Int, from: 0)` | the exact `Int` sum over the same indices |
| `all(tasks: List<worker fun(): R>)` / `allResults(tasks)` | `List<R>` / `List<Result<R, Error>>`, in list order |

Each is `async`; `mapBlocking`, `mapResultsBlocking`, `forEachBlocking`, `rangeBlocking`, `sumBlocking`, `allBlocking`
and `allResultsBlocking` block instead, for code with no scheduler. Every call takes the named options `on: Pool`,
`limit: Int` (at most that many workers), `chunk: Int` (elements per chunk; about four chunks per worker by default),
`order: Order` (`Order.Input`, the default, or `Order.Completion`), `timeout: Duration` (the call stops between two
elements and fails with `Timeout`), `cancel: CancelToken` (`parallel.cancel(token)`; the call fails with `Cancelled`) and
`sequential: Bool` (`null` runs in sequence below 256 elements, `true` and `false` force it). A failure raises the error
of the smallest index that failed, once the chunks already running end; chunks not started do not run. Elements and
results cross by copy, so they are immutable values (`FLET2040` otherwise); `f` is synchronous.

The shared pool has `cpuCount()` workers, started on its first call and reused; `parallel.threads(n)` sizes it,
`parallel.pool(n)` makes a dedicated one, `parallel.shutdown(pool)` stops one. Its workers wait on channels made with
`closeWhenIdle: true`, so they end with the program. A pool serves one call at a time: a call that finds it busy — a
call made inside a pool worker always does — runs in sequence where it is, so nested calls never oversubscribe the
cores. `FROGLET_THREADS=n` in the environment replaces what `cpuCount()` reports; `FROGLET_THREADS=1` makes every call
run in sequence, with the same output. A project can require this behavior with `parallel = off` in the project
block or `parallel off` in a line manifest. Calls to `std.cpuCount()` compiled in that project then report one,
even with a larger environment setting. This does not disable explicit `Worker.spawn`. With `parallel = on`
(the default), the environment and hardware determine the count. Invalid or repeated settings report FLET1533.

**The `pool` syntax.** std.parallel ships it as a `recommended` syntax, on in every project unless
`syntax.deny = [std.parallel]` (then `pool for` is `FLET1759`, and the functions remain):

| Written | Lowered to |
|---|---|
| `pool for (x in xs) { body }` | `parallel.forEachBlocking(xs, fun(x) { body })`; `await parallel.forEach(…)` in an async function |
| `pool for (i in a..b) { body }` | `parallel.rangeBlocking(b, fun(i: Int) { body }, from: a)`, or `await parallel.range(…)` |
| `pool together { s1; var y = e2 }` | `const __pool_y = parallel.allBlocking([fun(): Any? { s1; return null; }, fun(): Any? { return e2; }]);` then `var y = …[1];`, or `await parallel.all(…)` |
| `var f = pool for (x in xs) { e }` | `parallel.map(xs, fun(x) { return e; })`: a Future of the values, in order |
| `pool(4, chunk: 8, order: Order.Completion) for …` | the same call with `on: parallel.poolOf(4), chunk: 8, order: …` |

A statement waits: it blocks in a function that is not async, so that writing one never makes a function async, and
awaits in one that is. As an expression the loop is a Future: `var squares = await pool for (x in xs) { x * x };`.
The body's value is its last statement when that is an expression (or what it `return`s). The body is a lambda given
to a `worker fun` parameter, so the checks of §10.6 apply to it, at the user's text: it reads consts and its own
values, never changes a variable outside (`FLET1982`). A `var`, `const` or `name = value` statement of `pool together`
is a task whose value is bound once the block ends, in the code that owns the variable. The first failure is raised
once the running tasks end; tasks not started do not run. The positional option is a `Pool` or a number of workers
(`poolOf` makes one pool per size and reuses it); the named ones are those of the functions. `pool for await` is
refused (`FLET1752`): `for await` reads a stream one value at a time. `pool(x)` with no `for` or `together` after it
is a call, and a variable `pool` stays one.

### 10.7 `compute fun`: WebAssembly in the web build

`compute fun f(...)` (or `@compute` on the line above) marks a numeric function that the web build compiles to
WebAssembly; the generated JavaScript calls it there, with the same results and the same failures, and keeps the
function's JavaScript version as the fallback. `compute` is a contextual word, valid only before `fun` at the top of a
module. The compiler drops it before writing bytecode: the same module compiles to the same bytecode and native ids
with or without it, and on every target other than the web it changes nothing. The subset (Int, Float, Bool,
`List<Float>`, `List<Int>`, loops, `std.math`, calls to other functions of the subset) and the errors `FLETJS020`
to `FLETJS023` are in Docs/froglet/compute.md.

On a page, `globalThis.frogletCompute.wasm = false` sends every compute function to its JavaScript version (`true`,
the default, back to WebAssembly). Comparing the two takes one function and the switch, not two copies.

## 11. Modern Error Handling

Froglet currently implements structured `Error` values, `throw`, ordered `catch` clauses, and `finally`:

```flet
try {
    Int value = loadValue();
}
catch (error: SaveError) {
    print(error.message);
    return;
}

print(value);
```

A declaration made directly in a `try` body is visible afterward only when every catch path definitely returns or
throws. Constructor definite-assignment analysis follows `try`, every `catch`, and `finally`; a required field must
be initialized on every normal constructor exit. `defer` and `using` clean up on normal and exceptional exits.

Recoverable results use the built-in sum type:

```text
Result<T, E> = Ok(T) | Err(E)
```

`Ok(value)` and `Err(error)` construct values; expected `Result<T, E>` contexts check the active payload. Postfix `?`
requires a `Result<T, E>` operand and a function with an explicit `Result<U, Eout>` return type. It evaluates its
operand once, yields the `Ok` payload with static type `T`, or returns `Err(error)` immediately from the current function.
The operand's error type must be assignable to `Eout`; the error payload is checked against `Eout` at runtime where a
dynamic `Any` is involved. A statically `Any` operand uses a runtime Result/payload check. `?` is error propagation,
not null coalescing, and does not evaluate later expressions on the Err path.

```flet
fun loadLevel(path: String): Result<Level, Error> {
    var content = File.read(path)?;
    var data = Json.parse(content)?;
    return Ok(Level(data));
}
```

`match` handles results in statements and expressions:

```flet
match (loadLevel("levels/world.json")) {
    Ok(level) => { game.level = level; },
    Err(error) => { print("Unable to load level: ${error.message}"); }
}
```

A Result match must cover `Ok` and `Err` unless it has `_`. `?` uses the ordinary return cleanup path: `defer` actions
run in reverse order and active `finally` blocks run before the propagated Err is returned. Existing helpers such as
`or(value)`, `orNull()`, `must()`, and `context(message)` are not implied by this implementation slice.

Recoverable errors are immutable data with `kind`, `message`, `context`, `cause`, source location, and stack.
Initial error kinds include `FileError`, `FormatError`, `AssetError`, `ImportError`, `EngineError`,
`RealtimeViolation`, and `PoolExhausted`.

Programming errors are fatal and include `SyntaxError`, `NameError`, `TypeError`, `ArityError`, `KeyError`,
`IndexError`, `MatchError`, `NativeError`, and `PanicError`.

`defer` runs at scope exit, including normal return, `?` propagation, and fatal failure. Deferred actions run in reverse
order. The built-in Result and propagation behavior described above is implemented, as are nongeneric immutable records
(§16.2). Generic user types (§16.4), newtypes (§16.5), read-only views (§8), casts (§7.1) and type patterns in `match`
(§9) are implemented too.

## 12. Diagnostics

Every diagnostic contains a stable code, English message, file path, line, column, source span, and Froglet stack.
The C# cause is visible only in development mode.

```text
FLET2003 TypeError: Sprite has no property named "speeed".

  main.flet:18:12
  |
18|     player.speeed += 10;
  |            ^^^^^^

Stack trace:
  at update(dt)          main.flet:18:12
  at <event win.update>  main.flet:24:16
  at <engine>
```

| Range | Category |
|---|---|
| `FLET1xxx` | lexing, syntax, and validation |
| `FLET2xxx` except `FLET27xx` | Froglet runtime errors |
| `FLET27xx` | host analyzers and suppression directives |
| `FLET3xxx` | bindings and engine errors |
| `FLET4xxx` | modules and files (`FLET41xx` platforms, `FLET42xx` capabilities and application settings, §15.4) |
| `FLET5xxx` | real-time constraints and budgets |
| `FLET9xxx` | compiler or VM internal failures |

The parser recovers when safe so one analysis can report multiple errors. No code runs while source diagnostics exist.
An event failure is reported once rather than every frame.

`FLET1252` reports duplicate enum type/variant declarations; `FLET1253` reports unknown, mismatched, or invalid enum
variants/constructors; `FLET1254` reports a non-exhaustive match on a closed enum; `FLET1255` reports duplicate or
unreachable match arms; `FLET1256` reports enum payload-pattern arity mismatches. `FLET1257` prevents user declarations
of the built-in `Result`; `FLET1258` reports a missing or invalid Result generic arity. `FLET1250` covers matches that
lack a wildcard or recognized closed Bool/enum coverage, and `FLET1251` reports incompatible match-expression arm types.
`FLET1268` reports postfix `?` outside an explicitly Result-returning function or on a statically non-Result operand;
`FLET1269` reports an error type that cannot propagate to the enclosing Result error type. In the source of a `for`, a
postfix `?` on a nullable operand is not the Result operator but the optional iteration source (?9.2), and one on an
operand that is never null is `FLET1474`.

The standard-library globals (§13) report `FLET2009` for a number with no `Int` value (`Int` of NaN, an infinity
or an out-of-range value), `FLET2010` for `panic`, and `FLET2011` for a failed `assert`. Their invalid arguments
use the codes the rest of the standard library uses: `FLET3002` for a dynamic argument of the wrong kind or a
`clamp` whose bounds are out of order or NaN, `FLET2507` for `min` or `max` of an empty collection, and `range`
reports what a range loop reports (`FLET1220`, `FLET1221`, `FLET2005`, `FLET2505`).

Casts and type patterns (§7.1, §9) report `FLET1113` for a C-style cast, `FLET1470` for a cast or a type pattern that
can never succeed, the warning
`FLET1471` for a redundant cast, `FLET1472` for `as` between two numeric types, and, at run time, `FLET2012` for a
failed `value as T`.

`FLET1224` reports an operator whose operands are statically known to be incompatible. Operators involving `Any`
remain valid at compile time and retain their runtime type checks (`FLET2001`).

`FLET1225` reports an unsupported generic type shape. `FLET1226` reports a statically incompatible `List<T>`
mutation, and `FLET1227` reports a statically non-`Int` List index or slice bound. Typed Map key/value mismatches use
the ordinary assignment diagnostic `FLET1215`. `FLET1246` reports incompatible dimensional types or statically known
Length units; `FLET1247` reports an unsupported operation on a dimensional value. `FLET1006` reports an unterminated
string interpolation, and `FLET1109` reports an empty `${}` interpolation. `FLET1110` reports a missing `else` in an
`if` expression, `FLET1299` reports incompatible branch types, and `FLET1801` reports a non-`Bool` condition in a
strict `if` expression.

`FLET1850`–`FLET1856` report `extern` declarations (§14.6): the host does not allow native libraries (`FLET1850`),
the project manifest does not list the library (`FLET1851`), a type with no C representation (`FLET1852`), a
missing library name or a symbol that is not a C identifier (`FLET1853`), a body or a declaration outside module
scope (`FLET1854`), a `ref` parameter of a type no pointer can stand for (`FLET1855`), one symbol declared with two
signatures (`FLET1856`), and a `free` clause on a result that is not a String (`FLET1857`). Their runtime
counterparts are `FLET3101`–`FLET3105`.

`FLET1880`–`FLET1885` belong to `frog embed` and `extern "app"` (§14.6.10): a program that calls its application and is
made without one (`FLET1880`), a type that cannot cross to it (`FLET1881`), a value or a function that is not given to it
(`FLET1882`, a note), a program that cannot be embedded (`FLET1883`), and, when the program runs, a message it does not
take (`FLET1884`) and a function of the application that failed or is not there (`FLET1885`).

### Host analyzers and allow annotations (FLET27xx)

Hosts may register `IFletAnalyzer` instances explicitly with `FletHostBuilder.AddAnalyzer`. An analyzer receives a
per-invocation, detached syntax snapshot, conservative public declaration type facts, and whether the snapshot came
from the linked compilation graph. It returns structured diagnostics (code, message, severity, help, notes and fixes
containing file/span/replacement edits). Analyzers run in host registration order and source-module graph order from
compilation, and on the active extension-aware parse from `FletSyntaxAnalysis`; mutating a snapshot cannot change the
AST used by the compiler or another analyzer. The analyzer API does not expose backend objects or mutation hooks.

A diagnostic may be suppressed only when it was returned by an analyzer. Parser, project, linking and compiler
diagnostics remain visible even if an `@allow` names the same code. Put an allow directly before a class, function or
variable declaration:

```flet
@allow(FLET2801, reason: "This generated adapter is intentionally broad.")
fun adapt(value: Any): String {
    return String(value)
}
```

The reason must be a non-empty string literal. An allow applies to analyzer diagnostics with that exact code whose
source span falls within the following declaration. A directive that matches nothing is reported and does not count
as an applied suppression; compilation/analysis results expose the directives that did suppress findings. Supported
codes are:

| Code | Meaning |
|---|---|
| `FLET2700` | A registered analyzer threw; compilation continues with other analyzers. |
| `FLET2720` | An allow directive was unused. |
| `FLET2721` | An allow directive is malformed or has no non-empty reason. |
| `FLET2722` | An allow directive does not directly precede a supported declaration. |

`FLET27xx` is reserved for the analyzer and suppression infrastructure; these are Froglet diagnostic codes (not the
`LF` ranges used by LilyFrame).

**Repairs at `frog check`.** In the frog written in Froglet, `frog check` first applies the repairs `frog fix` is certain
of (a diagnostic's `write:` line marked certain, or a table's single certain form) to the project's own `.flet` and
`.fletx` files it reports an error in, with `frog fix`'s rules, categories (`fix { skip = [...] }`, `--skip`, `--only`),
limits and undoing of a repair that adds an error. It prints each change (`fixed <file>:<line> <code> <category>
<rule>`, then `- old` and `+ new`) and one count line (`fixed N in M files`) before the diagnostics, in every output
format, then checks the repaired files: the diagnostics and the exit code are those of what is left. A repair to check
is not applied and stays a `write:` hint. Never written: a file of a library or package with its own `project.pad`, a
hidden folder (`.frog/packages`), a build output, a file outside the project, a file that says it is generated; a
read-only file gets its repairs printed as `not applied`. Line ends and a missing final newline are kept.
`frog check --no-fix`, and `fix { auto = off }` (line form `fix auto off`) in `project.pad`, check only;
`frog check --dry-run` prints the repairs and writes nothing. `frog run`, `build` and `test` write no file (author's
ruling of 2026-12-18; example `Examples/Froglet/check-fixes/`).

## 13. Minimal Standard Library

Global functions (module `std`; a host that adds the standard module with `exposeGlobally` makes them callable
unqualified, and after `include std as standard` they are also `standard.min(...)`):

```text
print(value...)
str(value)
typeOf(value)
len(value)
Int(value)
Float(value)
String(value)
range(start, end, step = 1)
min(a, b)        min(values)
max(a, b)        max(values)
clamp(value, minimum, maximum)
panic(message)
assert(condition, message = "Assertion failed")
now()            sleep(duration)          (the host clock, §10.3)
toUtf8(text)     fromUtf8(bytes)          (UTF-8, §13.7)
```

Every one of them but `sleep`, which needs the VM's scheduler (§10.3), runs on the virtual machine and on typed IL
with the same results and the same error codes and messages; the rules are written once (`Froglet/StandardLibrary/FletStandardFunctions.cs`) and both backends call
them. Arguments are positional. A source function, class, record or local of the same name takes precedence, as for
every native function. The native C backend emits all of them but `now` and `sleep` with the same results and codes
(`Froglet/Compilation/C/CFunctionEmitter.Standard.cs`); a failure message that names a value — the type found, a
number formatted as .NET formats it — is not rewritten natively, so reading it there is `FLET9032`, while the constant
ones (`Cannot convert NaN to Int.`, `min() requires a non-empty collection.`, a `panic` or `assert` message) read the
same.

### 13.1 Conversions

`Int(value)` converts a number to `Int`. An integer of any width is returned unchanged. A `Float` or `Float32` is
**truncated toward zero**, as C, C#, Rust's `as` and Python's `int()` truncate: `Int(2.7)` is `2`, `Int(-2.7)` is
`-2`, `Int(-0.0)` and `Int(-0.9)` are `0`. Rounding is a different operation and is not a conversion. A value with no
`Int` representation is the runtime error `FLET2009`, never a wrapped or saturated result: NaN, positive and
negative infinity, and any value whose truncation lies outside `-9223372036854775808..9223372036854775807`. The
boundary is exact: `-9223372036854775808.0` converts, while `9223372036854775807.0` fails, because that literal is
the double `2^63`; the largest Float that converts is `9223372036854774784.0`. On typed IL, where a `UInt64` can
exceed `Int64.MaxValue`, such a value fails with `FLET2009` too.

`Float(value)` converts a number to `Float` (64-bit). An integer becomes the nearest Float: exact up to `2^53` in
magnitude, rounded to nearest-even beyond. A Float is returned unchanged,
negative zero, NaN and the infinities included, and a `Float32` widens exactly. `Float` never fails on a number.

Both take a numeric argument: `Int`, `Float`, any exact width, `Number`, or `Any`. A statically non-numeric argument
(`String`, `Bool`, `Duration`, `Angle`, a nullable number) is `FLET1216`, and a dynamic non-number at runtime is
`FLET3002`. Neither parses text: `Int("42")` does not compile. Their static types are exactly `Int` and `Float`, so
`Float f = Float(n)` compiles where `Float f = n` with `n: Number` is `FLET1215`, and `Int i = Int(x)` is the explicit
spelling of the float-to-integer conversion that is never implicit (§5). Both are real-time safe and allocate nothing.

`String(value)` is the display conversion, identical to `str(value)`: the text `print` and interpolation produce,
`null`, `-0` for negative zero, `NaN`, `Infinity`, `-Infinity` and an object's `toString()` included. It takes the
same arguments as `str` (a statically nullable argument is `FLET1216` for both today), its type is `String`, and it
allocates and is not real-time safe.

### 13.2 Inspection

The generic form `typeOf<T>()` produces a `TypeInfo` descriptor of a closed static type. It preserves generic
arguments and nullability. `typeByName(fullName)` returns a nullable descriptor from the module's requested
types and their arguments. The compiler emits ordinary records. See [Type descriptors](Docs/REFLECTION.md)
for member visibility and the limits of this registry. An open parameter or incorrect call shape is FLET3310.

`typeOf(value)` returns the name of the value's runtime type: `Null`, `Bool`, `Int`, `Float`, `String`, `List`,
`Map`, `Set`, `Deque`, `PriorityQueue`, `Function`, `Error`, `Length`, `LengthUnit`, `Future`, the class name of an
object, the declared name of a record or enum (`Result` for `Ok` and `Err`), or the native type name of a native
object. It reports the runtime representation, never the static annotation: every integer width is `Int`, `Float32`
is `Float`, a `Duration` or `Angle` is `Float`, a newtype is its underlying type, a read-only view is `List` or
`Map`, type arguments are erased (`List`, not `List<Int>`), and a nullable value is `Null` or its payload's type. It
accepts any value, `null` included, allocates nothing, and is real-time safe.

`len(value)` returns, as an `Int`, the UTF-16 code-unit length of a String or the element count of a List, Map,
Set, Deque, PriorityQueue or read-only view: `len(x)` is always `x.length`, and an empty String or collection is `0`.
A statically known other type, or a nullable one, is `FLET1216`; a dynamic other value at runtime is `FLET3002`. It
allocates nothing and is real-time safe.

### 13.3 Ranges

`range(start, end, step = 1)` returns a new `List<Int>` holding exactly the values `for (i in start..end step step)`
visits: `start` included, `end` excluded, ascending for a positive step and descending for a negative one, and
empty when the bounds are already crossed (`range(5, 0)` is `[]`, `range(0, -5, -2)` is `[0, -2, -4]`). It follows
the loop's rules and reports the loop's errors: every argument must be an `Int` (`FLET1220` statically, `FLET2005`
for a dynamic non-Int), a literal zero step is `FLET1221` and a dynamic zero step `FLET2505`. The values never
overflow, so `range(9223372036854775806, 9223372036854775807)` is `[9223372036854775806]`. A range holding more values
than a List can (2,147,483,591) is `FLET3002`.

The two spellings do not overlap. `start..end` is not an expression: it exists only as the collection of a `for`,
where it lowers to an integer counter and allocates nothing. `range` is the expression form, for when the values
are needed as a List — stored, passed, sliced, counted or folded. `for (i in range(a, b))` works but builds the whole
List first; a loop should say `for (i in a..b)`. `range` allocates and is rejected in a real-time callback
(`FLET5004`).

### 13.4 Minimum, Maximum and Clamp

`min(a, b)` and `max(a, b)` take two numbers:

- Two `Int`s are compared exactly and the result is an `Int`.
- Otherwise both become Floats and the result is a Float, so `min(1, 2.5)` is `1.0`.
- NaN propagates: if either argument is NaN, the result is NaN.
- Negative zero is below positive zero: `min(0.0, -0.0)` is `-0.0` and `max(-0.0, 0.0)` is `0.0`.

These are IEEE 754-2019 `minimum` and `maximum` (C#'s `Math.Min` and `Math.Max`), not C's `fmin` and `fmax`, which
ignore a NaN. The static type is the arithmetic promotion of the two argument types (§5), the type `a + b` would
have: two `Int`s give `Int`, an `Int` and a `Float` give `Float`, two `Int32`s give `Int32`, and a `Number` or `Any`
argument gives `Number`.

`min(values)` and `max(values)` take one List, read-only List view, Set or Deque of numbers and fold the two-number
rule from the first element to the last, in iteration order. Their static type is the element type (`Number` for a
raw or `Any` collection). An empty collection is `FLET2507`, the error `pop`, `peek` and `last` report. A Map, a
PriorityQueue or a single number is not a collection of numbers: `FLET1216` statically, `FLET3002` at runtime.

`clamp(value, minimum, maximum)` is `min(max(value, minimum), maximum)` once the bounds are checked: a NaN bound or
`minimum > maximum` is `FLET3002`. So a NaN value stays NaN, the zero signs follow `min` and `max`
(`clamp(-0.0, 0.0, 1.0)` is `0.0`), and the static type is the promotion of the three argument types.

A statically non-numeric argument to any of them is `FLET1216` and a dynamic non-number `FLET3002`. All are
real-time safe and allocate nothing; on typed IL, two or three typed numbers are compared in their promoted type
without boxing.

### 13.5 Failing on Purpose

`panic(message)` raises the runtime error `FLET2010` with `message` as its message. Its type is `Never`, the type of
a `throw` expression, so it fits any expected type: `var x = if (ok) value else panic("unreachable")` has the type
of `value`, and a function whose last statement is `panic(...)` needs no return after it.

`assert(condition, message = "Assertion failed")` does nothing when `condition` is true and raises the runtime error
`FLET2011` with `message` when it is false. The condition must be a `Bool` (`FLET1216` statically, `FLET2005` for a
dynamic non-Bool; truthiness does not apply). The message is evaluated only when the assertion fails, so an
interpolated message costs nothing while the condition holds. Assertions are always checked; no build mode removes
them.

Both compile to `throw Error(code, message)`, with the message checked as a `String` (`FLET1216`, `FLET2005`).
Like every Froglet runtime error they run `defer` actions and `finally` blocks on the way out, and a `catch` clause
can intercept them — `error.code` is `FLET2010` or `FLET2011` — which is meant for test harnesses and top-level
reporting, not for control flow. An uncaught one ends the program with that code on both backends.

Initial namespaces are `Math` (`std.math`, §13.8), `File`, `Json`, and `Memory`. Initial native utility types are `Buffer` and `Pool`.
Fallible file and JSON operations always return `Result`.

### 13.6 Tracing: `std.trace`

`include std.trace as trace;` names instants and phases in the engine's black box (the last 30 s of every thread,
written as a report on a slow frame, a crash or on demand; §15.1.1 turns it on or off):

```flet
include std.trace as trace;

trace.mark("level loaded", "42 rooms");          // a named instant, with an optional detail
trace.measure("physics", fun() {                 // a named phase around a block
    step(world);
});
if (trace.report("the player asked")) {          // a report now; true when one is being written
    print("report written");
}
trace.plot("enemies", enemies.length);           // a number at this instant, under a name
trace.frame();                                   // a frame ends here; trace.frame("physics") names a frame set
```

`trace.measure(name, body)` takes the block as a function value, `fun() { … }`: Froglet's trailing blocks (§10) give a
call a List of children, not a block to run later. The phase ends on every way out of the block — its end, an early
`return`, a failure, caught around the measure or not — because the compiler writes the call as a function with a
`defer` (`FletTraceSynthesis`). Only the block's synchronous part is measured. `trace.measure` reached other than by a
direct call (as a function value) fails with `FLET3307`.

`trace.plot(name, value)` takes an Int or a Float. `trace.plot` and `trace.frame` are for a profiler: they are
Tracy's plots and frame marks in an instrumented native program (`frog diagnose`, `frog run --native --tracy`:
Docs/froglet/tracy.md), where `measure` is also a zone and `mark` a message.

Where the calls go depends on the backend:
- **Virtual machine and typed IL**: the `IFletTraceSink` the host installs on `StandardTraceModule` (its constructor or
  its `Sink` property): `Mark(name, detail)`, `BeginMeasure(name)`, `EndMeasure()`, `Report(reason)`, and
  `Plot(name, value)` and `Frame(name)`, which a sink may leave out (they do nothing by default). Without a sink
  every call does nothing and `report` answers false; a sink's exception never fails the program.
- **Native library** (`frog build --lib`): the page host's operations 180 to 183 (c-abi.md, Pages); without a host, or
  with one that refuses them, nothing happens and `report` answers false. The 64 innermost nested measures are sent.
  `plot` and `frame` have no host operation yet and do nothing there.
- **Native program** (`frog run --native`): nothing, unless the build is instrumented for Tracy; `report` answers
  false.
- **Web build**: `performance.mark(name, { detail })`, and a mark plus `performance.measure` for a phase; a plot is a
  mark whose detail is the value, a frame a mark named `frame` (or by its own name); `report` answers false. Every call is guarded, so a page never throws because of tracing.

### 13.7 UTF-8

`toUtf8(text)` returns a new `List<UInt8>` of the String's UTF-8 bytes, exactly the bytes a C function receiving the
String reads (§14.6.2) — a lone surrogate encoded as U+FFFD, `EF BF BD` — except that U+0000 is kept as a zero byte
rather than refused. `fromUtf8(bytes)` decodes a `List<UInt8>` into a new String, ill-formed UTF-8 becoming one
U+FFFD per maximal subpart, .NET's rule and the native runtime's decoder's: `[237, 160, 128]` (an encoded surrogate)
is three U+FFFD, `[240, 159, 144]` (a truncated four-byte sequence) one. An element outside 0 to 255, which the VM's
unchecked `add` can leave in a `List<UInt8>`, is `FLET2005`. `text.utf8Length == toUtf8(text).length` for every
String. All three run on the VM, in typed IL and natively with the same results; both functions allocate and are not
real-time safe.

### 13.8 Mathematics: `std.math`

`include std.math as math;` gives the elementary functions on Floats and two constants, on every backend (the virtual
machine, typed IL, the native C backend and the web build):

```flet
include std.math as math;

Float distance = math.sqrt(dx * dx + dy * dy);   // or math.hypot(dx, dy)
Float angle = math.atan2(dy, dx);                // radians, from -PI to PI
Float x = radius * math.cos(angle) + 2.0 * math.PI;
Int ticks = Int(math.ceil(math.log10(range)));   // Float results: Int(...) converts
```

| Function | Result |
| --- | --- |
| `sqrt(x)` | the square root, correctly rounded; NaN below zero, `sqrt(-0.0)` is `-0.0` |
| `sin(x)`, `cos(x)`, `tan(x)` | in radians |
| `atan2(y, x)` | the angle of the point (x, y), from `-PI` to `PI`; `atan2(-0.0, -1.0)` is `-PI` |
| `exp(x)` | e raised to the power x |
| `log(x)`, `log10(x)` | natural and base-10 logarithms; `-Infinity` at zero, NaN below |
| `pow(x, y)` | x to the power y, as C's `pow`: `pow(x, 0.0)` and `pow(1.0, y)` are `1.0` even with a NaN, `pow(-1.0, ±Infinity)` is `1.0`, a negative base with a non-integer exponent is NaN |
| `hypot(x, y)` | `sqrt(x * x + y * y)` without overflow or underflow on the way; `Infinity` if either is infinite, even with a NaN |
| `abs(x)` | x without its sign; `abs(-0.0)` is `0.0` |
| `floor(x)`, `ceil(x)` | the nearest integer below, above, as a Float; `ceil(-0.5)` is `-0.0` |
| `round(x)` | the nearest integer as a Float, **a half rounded away from zero** (C's `round`): `round(2.5)` is `3.0`, `round(-2.5)` is `-3.0`, `round(-0.4)` is `-0.0` |
| `isNaN(x)`, `isFinite(x)` | Bools: whether x is NaN; whether it is neither NaN nor infinite |
| `PI`, `E` | the Floats nearest π and e: `3.141592653589793`, `2.718281828459045` |

Every parameter is a `Float`, and an Int argument widens as for any Float parameter: `math.sqrt(16)` is `4.0`,
`math.abs(-3)` is the Float `3.0` (there is no Int `abs`; numeric overloads cannot coexist, §10). A non-number is a
compile-time error. Nothing fails at run time: results follow IEEE 754 as C's `math.h` and JavaScript's `Math` do —
NaN in, NaN out; `sqrt(-1.0)`, `log(-1.0)` and `sin(Infinity)` are NaN; `log(0.0)` is `-Infinity`; `exp(1000.0)` is
`Infinity`. Since Froglet's `==` finds NaN equal to itself (as .NET's `double.Equals` does), `isNaN` is how a program asks. `round` was chosen
against two other conventions: .NET's default `Math.Round` rounds a half to even (`2.5` to `2.0`), JavaScript's
`Math.round` a half up (`-2.5` to `-2.0`); `round` here gives what C's and Rust's give, and the same on every
backend (the web build has its own helper for it, and C's `pow` special cases too).

`sqrt`, `abs`, `floor`, `ceil`, `round`, `isNaN`, `isFinite` and the constants are exact: every backend gives the
same bits. The other functions are the platform's math library — .NET's `Math` on the VM and typed IL, the C
library natively, the browser's `Math` on the web — within an ulp or so of the true value, so two backends may
differ in the last bit, as two C libraries do.

`std.math` is Froglet source (`StandardMathModule`) wrapping the natives of `nativemath`, which every host offering
`std` registers whatever its target. All are real-time safe and allocate nothing.

## 14. C# Bindings and Extension API

Froglet lets `Core`, games, and external libraries register modules, functions, constants, controlled C# types,
constructors, properties, methods, and events.

An external extension references Froglet. It references `Core` only when it uses FrogEngine-specific types.

### 14.1 Native Modules

```csharp
public sealed class NoiseFletModule : IFletModule
{
    public FletModuleInfo Info { get; } = new(
        name: "noise",
        version: new Version(1, 0, 0),
        apiVersion: FletApiVersion.V1);

    public void Register(FletModuleBuilder module)
    {
        module.Constant("DEFAULT_SCALE", 0.01);
        module.Function("perlin2d", (double x, double y) => Noise.Perlin2D(x, y));
    }
}
```

```csharp
FletHost host = new FletHostBuilder()
    .AddModule(new FrogEngineFletModule(engine), exposeGlobally: true)
    .AddModule(new NoiseFletModule())
    .Build();
```

Third-party modules are namespaced by default:

```flet
import noise.perlin2d;

var value = perlin2d(10.0, 20.0);
```

A registered module also qualifies its own functions: `noise.perlin2d(10.0, 20.0)` needs no import, unless a
variable, class or record named `noise` is in scope, which then wins. Under a project manifest that enforces
auto-includes (§15.1), a module is reachable only once the source brought it in (`include noise;`, an import, or
a manifest `include`), and is then reachable qualified as well. Two modules that both export `encode` can
therefore be used side by side as `fory.encode` and another module's `encode`.

### 14.2 Low-Level API

```csharp
FletNativeFunctionInterface createSpriteInterface = new FletNativeFunctionInterface(
    "Creates a sprite at the requested position and returns its engine object.",
    "Sprite",
    new[]
    {
        new FletNativeParameterInfo("x", "Number", description: "Initial horizontal position."),
        new FletNativeParameterInfo("y", "Number", description: "Initial vertical position."),
        new FletNativeParameterInfo("texture", "Any", isOptional: true, description: "Optional texture."),
        new FletNativeParameterInfo("layer", "Int", isOptional: true, description: "Rendering layer.")
    });

module.NativeFunction(
    "createSprite",
    2,
    4,
    CreateSprite,
    realTimeSafe: false,
    mayAllocate: true,
    functionInterface: createSpriteInterface);
module.NativeProperty("Sprite", "x", GetSpriteX, realTimeSafe: true, mayAllocate: false);
module.NativeMethod("Sprite", "move", 2, 2, MoveSprite, realTimeSafe: true, mayAllocate: false);
```

The interface records a summary, return type, parameter names, parameter types, optional parameters, descriptions,
and variadic behavior. Registration validates that the interface matches the executable arity. The compiler uses the
metadata for argument diagnostics and return-type inference. Editors can enumerate the same descriptors through
`FletHost.GetFunctionsForModule()` and `GetMembersForModule()` to provide completion, hover documentation,
signatures, and parameter hints. Properties and methods use the equivalent `FletNativeMemberInterface` contract.

Creation returns `FletValue.FromNativeObject("Sprite", handle)`. A native member callback receives the native object
as `arguments[0]`; method arity counts only the arguments written after the receiver in Froglet source.

`FletCallContext` provides host services, source position, and error factories. Modules must not store runtimes in
static state.

### 14.3 Library Interface Files

Native modules publish a `.fleti` declaration file containing signatures and documentation without implementation:

```flet
module noise;

/// Returns deterministic two-dimensional Perlin noise.
/// @param x Horizontal sample coordinate.
/// @param y Vertical sample coordinate.
native fun perlin2d(x: Number, y: Number): Float;
```

`FletModuleInfo.InterfaceFileName` names the file shipped beside the library assembly.
`FletLibraryInterfaceGenerator.Generate()` and `WriteFile()` produce it from registered event, function, and member
interfaces, preventing documentation from drifting away from executable signatures. Plugins index `.fleti` files for
completion, signature help, documentation, type navigation, and go-to-definition. The compiler still links calls to
numeric descriptors; interface files add no runtime lookup or reflection.

Native types may declare one constructor inside their type body. The canonical syntax is `native init(...)`; it has
no written return type because construction returns the containing native type:

```flet
native type Counter {
    native init(initialValue: Int32);
    native fun add(amount: Int32): Int32;
    native property value: Int32;
}
```

### 14.4 Attributes and Source Generation

```csharp
[FletModule("math", Version = "1.0.0")]
public static partial class MathApi
{
    /// <summary>Clamps a value between two limits.</summary>
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static double Clamp(double value, double minimum, double maximum) =>
        Math.Clamp(value, minimum, maximum);
}
```

The implemented incremental source generator produces the `IFletModule` registration, descriptors, typed
`FletValue` adapters, arity/type checks, XML documentation, and real-time metadata at build time. The generated module
is exposed as `MathApi.FrogletModule` and can be registered directly with `FletHostBuilder`. It performs no runtime
reflection or assembly scanning and remains compatible with trimming and AOT. The fluent API always remains
available without the generator.

The companion MSBuild target writes the same source-generator model to
`obj/Froglet/interfaces/math.fleti` during normal and design-time builds. The output is deterministic UTF-8 without a
BOM, uses LF line endings, is preserved when its content is unchanged, and removes stale files previously recorded by
the generator. `FletLibraryInterfaceGenerator.Generate()` or `WriteFile()` renders the equivalent registered
descriptor model for manual modules.

The generated interface for the example is equivalent to:

```flet
module math;

/// Clamps a value between two limits.
/// Real-time: safe. Allocation: none.
native fun clamp(value: Float64, minimum: Float64, maximum: Float64): Float64;
```

The implemented family is `[FletModule]`, `[FletFunction]`, `[FletType]`, `[FletConstructor]`, `[FletMethod]`,
`[FletProperty]`, and `[FletEvent]`. Scalar C# types map to exact Froglet scalar types, nullable C# types map to `T?`,
and optional C# parameters become optional Froglet parameters when their defaults are representable. Unsupported or
ambiguous signatures are build errors, not implicit `Any` APIs. `FROGGEN107` through `FROGGEN114` diagnose invalid
or duplicate native type, constructor, member, property, and event declarations, and `FROGGEN115` diagnoses
contradictory real-time or allocation policies such as a `RealTimeSafe` native constructor.

The native-type bridge supports two explicit representations. A static `[FletType("Name")]` class remains
handle-backed: its `[FletConstructor]` returns a positive `long`, and its static methods/accessors receive that hidden
handle first. A non-static `[FletType]` class is object-backed: an attributed CLR constructor or typed static factory
creates it, `[FletMethod]` marks instance methods, and `[FletProperty]` may mark an instance property or compatible
getter/setter methods. Instances are registered per `FletHost`, retain stable identity when returned repeatedly, and
are resolved by generated generic adapters without assembly scanning or runtime member reflection. Registered object
types may also appear in generated function/member parameters, returns, nullability, and `ref` positions.

`[FletEvent]` remains a static `void` signature marker that is registered but never invoked. Generated registration,
descriptor metadata, and `.fleti` output deterministically describe the same callable contract. Generated functions
and methods may expose multiple scalar, nullable, or registered-object C# `ref` parameters. Canonical declarations use
`ref name: Type`; calls require `ref` and exact invariant types. One `FletReferenceCell` is created per distinct target,
including repeated locals, globals, fields, properties, or indexes. Generated C# adapters pass aliased CLR refs to the
same typed array slot, and VM/IL commit each successful target once. `out`, `in`, `params`, ref constructors/events,
variadic refs, and `MayAllocate = false` ref adapters are rejected.

`RealTimeSafe` and `MayAllocate` are native-author promises assisted by analyzers; they do not make arbitrary C# safe
automatically. Exceptions crossing a generated adapter are normalized into the standard structured Froglet error
model. Generated bindings and manual `FletModuleBuilder` registrations have identical VM and dynamic IL semantics;
the future AOT backend must preserve that contract.

### 14.5 External Libraries and Safety

External modules are added through project references, NuGet packages, or FrogEditor-approved plugin manifests.
A `.flet` script cannot load an arbitrary .NET assembly. Dynamic loading may be unavailable in AOT exports;
statically referenced modules remain compatible.

Native functions are resolved to numeric descriptor IDs before execution. Native member dispatch performs one
registered `(type, member)` dictionary lookup per call site and type, then stores the descriptor in a monomorphic
inline cache. Warm member calls perform no text lookup, reflection, or `object[]` allocation.

Interop rules:

- only registered members are visible;
- conversions are validated before entering C#;
- every function declares real-time safety, allocation behavior, and allowed domains;
- every event declares parameters and delivery phase;
- 0.1 has no native overload resolution;
- expected engine failure becomes `Err(EngineError(...))`;
- unexpected C# failure becomes fatal `NativeError`;
- no C# exception crosses the Froglet boundary directly.

### 14.6 Native Libraries Through the C ABI (`extern`)

The C ABI is the one calling convention every systems language can speak, so it is how Froglet reaches
libraries written in other languages: C, and anything that exports C symbols — Rust `#[no_mangle] extern "C"`,
Zig `export fn`, Go `//export` built with `-buildmode=c-shared`, C++ `extern "C"`, or a GPU API such as OpenGL,
Vulkan or Metal's C entry points. The reverse direction, other languages calling Froglet, is in §14.6.7.

#### 14.6.1 Declaration

```haxe
extern "m" fun cos(x: Float): Float
extern "m" fun pow(base: Float, exponent: Float = 2.0): Float
extern "m" fun root(x: Float): Float as "sqrt"
extern "sqlite3" fun sqlite3_libversion_number(): Int32
extern "game" fun draw_sprites(positions: List<Float>, count: Int): Void
record Vec2 { x: Float, y: Float }
extern "physics" fun integrate(position: Vec2, velocity: Vec2, dt: Float): Vec2

var length = root(pow(3.0) + pow(4.0));   // 5.0
```

A library's declarations can be written once, in a block:

```haxe
extern "sqlite3" {
    handle Connection close sqlite3_close_v2
    const SQLITE_OK: Int32 = 0
    const SQLITE_TRANSIENT: Pointer = -1
    fun sqlite3_open_v2(filename: String, ref database: Connection, flags: Int32, vfs: String?): Int32
    fun sqlite3_errmsg(database: Connection): String
}
```

```ebnf
externDecl   = "extern", STRING, ( externFun | "{", { externMember }, "}" ) ;
externFun    = "fun", IDENTIFIER, "(", [parameters], ")", [":", typeRef], ["as", STRING], ["free", STRING] ;
externMember = ["export"], ( externFun
                           | "handle", IDENTIFIER, "close", IDENTIFIER
                           | "const", IDENTIFIER, ":", typeRef, "=", constantLiteral ) ;
constantLiteral = ["-"], (INTEGER | FLOAT) | STRING | "true" | "false" ;
```

- A `fun` in a block is the one-line extern of the block's library: `extern "m" { fun cos(x: Float): Float }` and
  `extern "m" fun cos(x: Float): Float` declare the same function, and declaring both is `FLET1207`. Members are
  separated by newlines or `;`. `export extern "lib" { ... }` exports every member; `export` before one exports it.
  `handle`, `close` and `const` are keywords only inside a block. Anything else there is `FLET1103`. A block takes
  no annotation (`FLET1114`): `@platform` and the others go before one-line externs, each with its own.
- `handle Name close release` declares an opaque handle type of the block's library (§14.6.2, "Handles").
- `const NAME: Type = literal` names a constant of the library (§14.6.2, "Constants").

- The string after `extern` names the library (§14.6.3). `as "symbol"` binds to an exported C symbol other than the
  Froglet name, for a symbol that is not a valid or convenient Froglet name or that collides with one; the symbol
  must be a C identifier (`[A-Za-z_][A-Za-z0-9_]*`).
- `extern` is a contextual keyword: it starts a declaration only when a string literal follows, so `extern` remains
  usable as an ordinary name.
- An extern has no body. It is a module-scope declaration (`export extern ...` exports it); inside a function or a
  block it is `FLET1854`, and so is an extern block.
- Every parameter has an explicit type, and so does the result; an omitted result type means `Void`.
- An extern **is a Froglet function**. Calls bind named arguments and defaults at the call site, arity and argument
  types are checked statically and at the parameter contracts at runtime, and the extern can be passed as a
  function value (`fun(Float, Float): Float`). Only its body is native.

#### 14.6.2 Types across the boundary

| Froglet | C | Notes |
|---|---|---|
| `Bool` | `bool` | one byte, 0 or 1; any non-zero byte returned is `true` |
| `Int8`, `Int16`, `Int32`, `Int` / `Int64` | `int8_t` … `int64_t` | |
| `Byte` / `UInt8`, `UInt16`, `UInt32`, `UInt64` | `uint8_t` … `uint64_t` | a `UInt64` result above `Int64.MaxValue` is `FLET2003` on the VM, as any dynamic `UInt64` is |
| `CLong`, `CULong` | `long`, `unsigned long` | aliases of `Int64` and `UInt64` on macOS and Linux, of `Int32` and `UInt32` on Windows, where C's `long` is 32 bits |
| `Float32` | `float` | never widened to `double` on the way |
| `Float` / `Float64` | `double` | |
| `Void` (result only) | `void` | the call's value is `null` |
| `List<T>` of any type above but `Void` (parameter only) | `T *` at its C width, followed by `size_t` | one Froglet parameter is two C parameters: the elements and their count — `List<Float32>` is `float *, size_t`, `List<UInt8>` is `uint8_t *, size_t` |
| `xs: List<T> count N`, `N` an integer type (parameter only) | `T *`, followed by `N`'s C type | the count as the header declares it: `bytes: List<UInt8> count UInt32` is `uint8_t *, uint32_t`, `count CULong` is `unsigned long`; a list longer than `N` holds is `FLET2005` before the call, never a count cut short |
| a `record` whose fields are all of the scalar types above | a `struct` of those fields, in declaration order | passed and returned by value |
| `String` | `const char *` | NUL-terminated UTF-8; going in a copy valid for the call, coming back decoded at once |
| `String?` | `const char *` | `null` is `NULL`, both ways |
| `Pointer` | `void *` | an opaque address only a native function produces; a `NULL` result is `FLET3105` |
| `Pointer?` | `void *` | `null` is `NULL`, both ways |
| a handle `H` of the block's library (parameter, result) | `T *` | the pointer the handle holds; a handle used after `dispose()` is `FLET3107`, a `NULL` result `FLET3105` |
| `H?` | `T *` | `null` is `NULL`, both ways |
| `ref h: H` (parameter only) | `T **` | the handle's pointer, `NULL` while it holds none; what the library writes there is the handle's afterwards |
| `ref x: T`, `T` a number type, `Bool` or `Pointer[?]` (parameter only) | `T *` | an out or in-out parameter: `ref n: Int` is `int64_t *`, `ref p: Pointer?` is `void **` |
| `ref xs: List<T>` (parameter only) | `T *` | the elements **without** their count, for a function that takes the count elsewhere |

**Counts.** A C function whose count is not a `size_t` — zlib's `crc32(uLong crc, const Bytef *buf, uInt len)`,
`uint32_t f(char *buffer, uint32_t capacity)` — names its count's type after the list: `buf: List<UInt8> count
UInt32` passes the elements, then their number as a `uint32_t`, so the library is never told of more elements than the
list holds. `count` is contextual, read only after an extern parameter's type; the count is any integer type, `CLong`
and `CULong` included, and is written in C as the header writes it (`long`, `unsigned long`). A list longer than the
count's type holds — 256 elements for `count UInt8` — is `FLET2005` at the call, on every backend; since a list holds
at most 2147483591 elements, only a count narrower than 32 bits can be too small. `count` on anything but a list passed
with its count (a scalar, a record, a `ref` list, which crosses without one) and a count that is not an integer type
are `FLET1852`. The count follows the pointer; a function taking its count first is wrapped or declared with the
count as its own parameter and the list as `ref`.

**Strings.** A `String` argument is a fresh UTF-8 copy ending in a zero byte, freed when the call returns; a lone
surrogate is encoded as U+FFFD. A String holding U+0000 is `FLET2005` — a C string would end there — so bytes that
may be zero cross as a `List<UInt8>`. A `String` result is decoded into a new Froglet String before the call
returns, ill-formed UTF-8 becoming one U+FFFD per maximal subpart (.NET's rule, which the native runtime's decoder
follows), so a library's buffer is never held past the call; the library keeps it. A result the caller owns names
its release function: `extern "c" fun strdup(text: String): String free "free"` copies the string, then passes the
pointer to `void free(void *)` from the same library, exactly once, and never a `NULL`. `free` is contextual, like
`extern`; only a String or `String?` result takes it (`FLET1857`), the release function is resolved with the extern
(`FLET3103` when missing), and an extern declaring the same symbol must be `void (Pointer)` (`FLET1856`).

**Pointers.** `Pointer` is a built-in type for a C handle — `sqlite3 *`, a C++ object, a Rust `Box`. Nothing but a
`Pointer` is assignable to one and it has no literal, constructor, member or arithmetic (`Pointer p = 5`,
`Int a = p` and `p + 1` are compile errors); it is compared, stored and handed back. At runtime it is erased to its
address as an `Int`, as a newtype is to its underlying type, so `str` shows the address. A handle declared in an
extern block (below) is the `Disposable` class a facade would otherwise write around a `Pointer`.

**Handles.** `handle Connection close sqlite3_close_v2` declares `Connection`, a `Disposable` class of the module (an
exported one when the member is exported) that holds one pointer of the library and nothing else. `Connection()` holds
none. An extern of the same block, or of another block of the same library in the module, takes and returns it in place
of a `Pointer`:

- a `Connection` parameter passes the pointer it holds; a `Connection?` parameter passes `NULL` for `null`;
- a `Connection` result is a new `Connection` holding the returned pointer (`FLET3105` for `NULL`), a `Connection?`
  result is `null` for `NULL`;
- a `ref database: Connection` parameter is the `sqlite3 **` an open function fills: the call is given the handle
  itself, without `ref` (`sqlite3_open_v2(path, connection, flags, null)`), its pointer — `NULL` while it holds none —
  is passed by address, and what the library leaves there is what the handle holds afterwards, `NULL` included. What
  was there before is replaced, as in C: pass a handle that holds nothing.

`dispose()` passes the pointer to the release function once — `void release(T *)`, or any result, which is dropped —
and forgets it; a second `dispose()` does nothing, so `using` and an explicit `dispose()` combine. Passing a handle
that holds no pointer (disposed, or never filled) to a non-`ref` parameter is the runtime error `FLET3107`, before the
library is called, on every backend. The release function may also be declared as a `fun` of the block taking the
handle (`fun sqlite3_close_v2(database: Connection): Int32`): calling it releases and forgets the pointer as
`dispose()` does, gives the C result, and is itself a use (`FLET3107` once released).

The pointer is private: nothing but the handle's own functions reads it, and a handle is neither a `Pointer` nor
another handle — `Connection` and `Statement` of one library are two types, so passing one for the other is a
compile error, as `Pointer` for either is. A handle crosses only as itself, and only to its own library: a handle of
another library, `ref h: H?`, `List<H>` or any handle in a type argument, a handle result with `free`, two handles
of one name and a handle named after a built-in type are `FLET1860`, reported on the declaration that misuses it; a
record with a handle field is `FLET1852`, as a record with any non-scalar field is. A handle result is a new owner each time, so a function that returns a pointer it does not hand over
(`void *memset(void *, int, size_t)` returns its argument) is declared returning `Pointer`, never the handle — two
handles holding one pointer release it twice. Handles add no code to the native call itself: a handle is an ordinary
Froglet object around a `Pointer`, and the three backends call the same C signature as for `Pointer`.

**Constants.** `const SQLITE_ROW: Int32 = 100` in a block names a number the library defines. It is a literal written
at every use — its type is the declared one, it is never a variable (assigning it is `FLET1206`), a local of the same
name shadows it, and it exists in a module that cannot run top-level code, such as an included one. Its type is
`Bool`, a number type or `String`, its value a literal of that type in range (a `Float32` within ±3.4e38), a negated number included; anything
else — an expression, an out-of-range value, an unsupported type, two constants of one name — is `FLET1861`.
A `Pointer` constant is the one way to name a sentinel address, C's `((void *)-1)` for `SQLITE_TRANSIENT`: a non-zero
integer literal, `0` being `NULL` (`Pointer?` and `null` say that). It is not arithmetic: no expression can compute a
Pointer. A constant is exported as a function is — `export const`, or every member of an `export extern` block: a
module that imports it (`import sqlite_raw.*`, `import sqlite_raw.{SQLITE_ROW}`, an unaliased `include`) gets the same
literal under that name, still not a variable. A constant the module does not export is `FLET1306` from outside, and
an imported one whose name the importer already uses is `FLET1308`.

**`long`.** `CLong` and `CULong` are C's `long` and `unsigned long`, whose width the platform decides: 64 bits on
macOS and Linux, 32 on Windows. They are aliases of the integer type of that width on the platform that compiles and
runs the program, so they cross as that type and have its range and contract — a value that needs 64 bits is
`FLET2005` on Windows. A program meant for both keeps such values within 32 bits or checks them. The native backend
computes with `UInt64` only as a value crossing to and from a library, so a `CULong` read as an `Int` is a checked
conversion (`FLET2005` above `Int64.MaxValue`) and arithmetic on it is done after that conversion.

**Out-parameters.** A `ref` parameter is one C pointer to the argument's storage, written back when the call returns:
natively the variable's own address, on the VM and in IL a cell holding its value, stored back through the
reference with the target's contract. A `UInt64` written back above `Int64.MaxValue` is `FLET2003`, a `NULL` left in a
`ref Pointer` is `FLET3105`. `ref` String (`char **`) and `ref` records are `FLET1855`. Who allocates and frees each
kind of value is summed up in `Docs/froglet/ffi-ownership.md`.

A record crosses as the C struct a library would declare for it: `record Vec2 { x: Float, y: Float }` is
`struct { double x; double y; }`, `record Item { id: Int, weight: Float, active: Bool }` is
`struct { int64_t id; double weight; bool active; }`, `record Color { r: UInt8, g: UInt8, b: UInt8, a: UInt8 }` is
`struct { uint8_t r, g, b, a; }` (four bytes) and `record Vec3f { x: Float32, y: Float32, z: Float32 }` is
`struct { float x, y, z; }`, with C's own alignment and padding. Each backend passes it by
the platform's struct rules — in floating-point registers for a homogeneous aggregate on arm64, by eightbyte class on
x64 System V, through a hidden pointer when it is too large — because each hands the call a real struct of that
layout rather than its fields. A returned struct becomes a new record value. Field names do not cross; only their
order and types do. A record with any other field type, a nested record, or no fields is `FLET1852`. An exact-width
field keeps its contract: `Color(r: 300, ...)` is `FLET2005` on every backend before any struct is built.

An argument is converted to its C type exactly as an exact-width parameter contract converts it: out of range is the
contract error (`FLET2005` on every backend), never a truncated value. Maps, objects, nullable types other than
`String?` and `Pointer?`, lists of strings or pointers, and records with a `String` or `Pointer` field have no C
representation yet (`FLET1852`).

A list is passed as a pointer to its elements, valid for the duration of the call only, and its element count. The
library may read and write the elements; what it writes is what the list holds afterwards, on every backend. Writing
through the pointer is not a Froglet mutation: it does not count as changing a list that is being iterated. When the
count is 0 the pointer may be null and must not be dereferenced. A library must not keep the pointer, change the
count, or free it.

Natively a list of an exact-width type is stored at that width — a `List<Float32>` is a `float` array, so a vertex
buffer is handed to a library as it is, without a copy — and a record of exact-width fields is laid out the same way
in its cell and as the struct above. Reading one widens it to the `Int` or `Float` the VM holds; writing one applies
the contract the VM applies: an indexed assignment (`values[i] = x`) is range-checked (`FLET2005` on the VM and
natively; the IL tier's checked conversion reports `FLET2003`, as for every exact-width contract). `add` and a list
literal built from variables are not checked on the VM, which can therefore hold `300` in a `List<UInt8>` where a
`uint8_t` array cannot. Handing such a list to a library is `FLET2005` on the VM and in IL, where each element is
checked as it becomes a C scalar, exactly as a scalar argument is; the C backend refuses a function that stores such
a value (`FLETC1510`) rather than fail where the VM succeeds, and accepts an `add` or a literal element that already
fits — of a narrower or equal width, or a constant in range. A `UInt64` above `Int64.MaxValue` that the library writes into a list or a returned struct is
`FLET2003` on every backend, as a returned one is.

The VM holds a `Float32` as a double that is only range-checked, while typed IL and native C round it to a `float`:
`Float32 x = 0.1` is `0.1` on the VM and `0.100000001…` elsewhere. Values written by a library are `float`s on every
backend, so they agree; a program that needs the same answer everywhere from values it computes itself should keep
them exact in `float`.

#### 14.6.3 Naming a library

A library is named by a **logical name** so that the same source runs on every platform. A name is resolved, in order:

1. a host mapping — `FletNativeLibraryOptions.Map("sqlite3", "/opt/app/lib/libsqlite3.so.0")` — which is how a
   package manager binds a package's per-platform files to the name its Froglet code uses (`frog run` maps what
   `frog install` shipped, downloaded or built for this platform: `FrogNativeInstaller.LoadableLibraries`);
2. a file path: a name containing `/` or `\`, or ending in `.dylib`, `.so`, `.so.N` or `.dll`. A relative path is
   resolved against the directory of the source file that declares the extern;
3. the C runtime and libm, as `c` and `m`: `libSystem.B.dylib` on macOS, `libc.so.6` / `libm.so.6` on Linux and
   `ucrtbase.dll` on Windows;
4. the platform's conventions — `libNAME.dylib`, `NAME.dylib` on macOS; `libNAME.so` on Linux; `NAME.dll`,
   `libNAME.dll` on Windows — first in the host's search directories
   (`FletNativeLibraryOptions.AddSearchDirectory`) and the declaring source's directory, then on the system's own
   search path.

`FletHost.NativeLibraries.GetCandidates(name)` returns the files a name stands for on the current machine.

#### 14.6.4 The opt-in

Native code runs with the host's privileges and outside every guarantee Froglet makes: a declaration whose signature
does not match the library's, a bad pointer inside the library or a C++ exception unwinding through the call takes
the process down. Calling native code is therefore opt-in, twice:

- **The host** allows it with `FletHostBuilder.AllowNativeLibraries(options => ...)`, because the host is the
  process the library is loaded into. Without it every `extern` declaration is `FLET1850`, and
  `FletHost.AllowsNativeLibraries` is false. A module compiled on another host still cannot call native code on
  this one: the call fails with `FLET3101`.
- **The project** lists each library its code may load, when the compilation is governed by `project.pad`:

  ```text
  include std
  native m
  native sqlite3
  ```

  An extern naming a library the manifest does not list is `FLET1851`. The line authorizes; it loads nothing by
  itself. Embedded source (no manifest) is governed by the host's opt-in alone.
- **A library package** lists the libraries its own externs bind in its own manifest (`FLET1851` otherwise) and
  declares the `ffi` capability; the project consents by granting it, a grant `frog.lock` records (§15.1.2), so a
  dependency cannot start loading native code without the project saying so (`FLET1736`).

A C++ library is called through an `extern "C"` boundary that keeps exceptions on the C++ side: `frog` builds C++
sources with `froglet_boundary.hpp` on the include path, whose `froglet::guard` catches every exception and records a
code the package's Froglet wrapper turns into a Froglet `Error`; boundary functions are `noexcept`, so a missed guard
terminates instead of unwinding through Froglet.

**The frog written in Froglet** builds externs in native programs and in C libraries, with every type above. A page and a
bytecode file refuse them (`CCMEL04`), with one reason, whatever `project.pad` says; a C library refuses those of a
library that is a file of the project (below), which it would look for where the project was.

**Which file a library is.** Where the project's manifest gives a file for the platform (`native x { osx-arm64 =
"native/libx.dylib" }`), for its own externs or for a package's, the library is that file and no other. The file stays
inside the project's folder once its links are followed (they are not followed on Windows). A file or a symbol that is
missing is `FLET3102` or `FLET3103` when building, and again when running if it went away since; and a program that finds
another file loaded in its place, as `DYLD_LIBRARY_PATH` can do, stops with `FLET3102` before it calls it. For a package's
extern the project must give the file: without one, the build is refused (`FLET3102`). `c` and `m` are the system's. The
project's own extern of a library its manifest only names (`native sqlite3`) is looked for by its name (§14.6.5), as is
that of a file without a project.

#### 14.6.5 Resolution and failure

A library is loaded and its symbol resolved on the first call to an extern, not when the module loads, so a program
that declares an extern it never calls runs where the library is absent. Failure is a Froglet runtime error at the
declaration, never a crash, and the next call tries again:

| Code | Meaning |
|---|---|
| `FLET3101` | the executing host does not allow native libraries |
| `FLET3102` | the library could not be loaded; the message lists every file tried |
| `FLET3103` | the library does not export the symbol |
| `FLET3104` | the runtime cannot generate the native call stub (no dynamic code, e.g. NativeAOT) |
| `FLET3105` | the library returned `NULL`, or left it in a `ref Pointer`, where the declaration promises a String, a Pointer or a handle; a C function of a file wrote past the end of what it was given, and the program stops |
| `FLET3107` | a handle that holds no pointer — disposed, released, or never filled — was passed to the library |

Libraries are never unloaded: a function pointer held by generated code has no owner that could know its last
call has returned.

#### 14.6.6 Backends

All three backends call the same symbol with the same C signature and are verified against each other: the same
program over libm and over a C library compiled by the test suite gives identical results, bit for bit, on the VM,
in typed IL and as a native binary, including more integer arguments than any ABI passes in registers.

- **VM.** `NativeLibrary.Load` and `GetExport` resolve the symbol. The call goes through one stub per C signature,
  built once with `calli unmanaged cdecl` — what a C# `delegate* unmanaged[Cdecl]<...>` call compiles to — so every
  combination of the eleven scalar types works, including arguments passed on the stack, where arm64 macOS packs
  them by natural size. Arguments are converted to 64-bit slots in C# and read back by the stub as their exact C
  type; lists are copied into a native buffer and back, and a record is laid out as a generated blittable struct of
  its fields, so the JIT applies the platform's struct convention.
- **Typed IL.** A signature of scalars is called directly: each argument converted to its exact C type and the
  address passed to `calli unmanaged cdecl`, the address held in a static field of the generated module once
  resolved. A signature with a list, a record, a String, a Pointer, a `ref` or a `free` goes through the VM's
  marshalling, so the two cannot disagree on what any of them looks like natively.
- **Native C.** The unit declares each extern's prototype in Froglet's terms under a name of its own bound to the
  library's symbol by an assembler label — `double flet_extern_cos(double) FROGLET_EXTERN_SYMBOL(cos);` — and calls
  it directly; clang inlines the extern's Froglet function away. The alias is what lets a program bind libc, whose
  headers the unit includes: `strlen(text: String): Int` and `getenv(name: String): String?` would otherwise be
  conflicting redeclarations of `size_t strlen(const char *)` and `char *getenv(const char *)`. A record is the
  unit's own value struct for it, and a record taken apart into its fields is passed and received without ever
  being allocated.
  `FletCCompilationResult.Externs` and `NativeLibraries` say what the unit calls, and
  `FletNativeLibraries.GetLinkerArguments(result.NativeLibraries)` turns that into linker arguments (`-lm`, a mapped
  library's file, or `-L`/`-l` for a logical name). A missing library or symbol is then the linker's error when the
  binary is built. A symbol colliding with a name the unit or the runtime (`froglet_*`) already uses is `FLETC1509`.

Two externs may bind one symbol (for two Froglet names) only with the same signature; otherwise `FLET1856`, since
the backends would disagree on the program and the C one could not compile it.

#### 14.6.7 The other direction: calling Froglet from C, Rust, Go, Zig or C++

**`frog build --lib` is the supported way** (Docs/froglet/c-abi.md). It compiles a module's `export fun`s, with the
native runtime inside, into a static library, a shared library and a public header: every function takes the
library's runtime first and returns a status (`<LIB>_OK`, `<LIB>_ERR` for `Result.Err`, `<LIB>_FAILED` for a throw or
a runtime error, `<LIB>_MISUSE` for a broken contract), with the result through its last pointer. `Int` is `int64_t`,
`Float` `double`, `Bool` `bool`, exact widths their `<stdint.h>` types, a `String` `(const char *utf8, size_t length)`
in and a library-owned `<lib>_string` out, a record of scalars a C struct by value, an enum without payloads an
`int32_t`, anything else an opaque handle with `_retain`/`_release`. Only those symbols are visible; a signature that
cannot cross is `FLETC1515` at build time, a module with no export or colliding names `FLETC1516`, a misuse at run
time `FLETC1517`. An exported class or interface is a handle type with its members as functions (`<lib>_<Class>_new`, a named
constructor's or a method's `<lib>_<Class>_<name>`, `_get_`/`_set_` for public fields), a subclass handle accepted
where its base is expected; a member that cannot cross is left out with the warning `FLETC1518`. The built-in
annotation `@symbol("name")` before an exported function, constructor or method gives it that C symbol; the VM and the
IL tier ignore it.

Below that, a function compiled by the native C backend is a plain C function, which a host embedding the backend
can call directly. `FletCCompiler.CompileFunction("kernel")` emits a translation unit whose entry point is named by
`FletCCompilationResult.EntryPointName` (`flet_<name>_<function id>`), with the Froglet parameters as C scalars of
their exact type (`Int` is `int64_t`, `Float32` is `float`, ...) followed by a `FrogletStatus *`:

```c
/* kernel.c (generated) + froglet-rt.c + froglet-rt.h (FletCCompiler.RuntimeSource / RuntimeHeaderSource) */
int64_t flet_kernel_0(int64_t iterations, FrogletStatus *status);

FrogletStatus status = FROGLET_OK;
int64_t result = flet_kernel_0(1000, &status);
if (status.code != NULL)          /* a Froglet runtime error: "FLET2003", "Integer arithmetic overflow." */
    fprintf(stderr, "%s: %s\n", status.code, status.message);
```

```rust
#[repr(C)] struct FrogletStatus { code: *const c_char, message: *const c_char }
extern "C" { fn flet_kernel_0(iterations: i64, status: *mut FrogletStatus) -> i64; }
```

The status carries the same error codes the VM reports; when `code` is non-null the result is meaningless. A
record or list at the entry point is a `FrogletValue` built with the runtime header's API (`froglet_record_new`,
...); between functions inside one unit, records cross as C structs by value. Compile the unit with a C11 compiler
together with `froglet-rt.c`, as a static or shared library, and export the entry point the usual way for the
platform. Those names carry function ids and change when the module does; `frog build --lib` gives the stable ones.

#### 14.6.8 Generating a binding: `frog bind`

`frog bind <header…> --lang c|c++ --lib <name> --out <folder>` reads a library's headers with clang and writes a
package skeleton that uses the library as it is, without changing or rebuilding it. clang is needed only by the
author who runs it: what it writes is plain text the author commits, reviews and publishes, and users of the package
never run it.

| File | What it is | Rewritten by every run |
| --- | --- | --- |
| `<lib>_raw.flet` | one `export extern "<lib>"` block of the library's C API: handles, constants, functions, the records they pass by value, and a `// skipped: <declaration>: <reason>` line for each declaration that cannot cross | yes |
| `shim/shim.c`, `shim/shim.cpp` | only when needed: exported wrappers over what has no symbol (static inline functions, function-like macros a rule declares, a header-only library's whole API), over a buffer whose count is not a `size_t` (with `implementation`), or a C++ library's `extern "C"` boundary | yes |
| `abi_check.c`, `abi_check.cpp` | asserts at compile time the size and signedness of every scalar mapping, every constant's value, every record's size and offsets and every function's exact type | yes |
| `bind.rules` | the settings and the author's rules, then every default frog bind chose, commented, each one a rule to uncomment and change | the decisions only |
| `project.pad` | `project <package> { … }` with `capabilities ffi` and the `native` entries the binding needs (the shim's as a `native <lib>_shim { source = "shim" … }` block); a former `froglet.fletproj` counts as the manifest, and each run says what it lacks | no: written once |
| `<lib>.flet` | the package's API, which imports `<lib>_raw.*` | no: written once |

The decisions are deterministic heuristics, each written down: an opaque struct used by pointer with exactly one
single-parameter function named like a release (`close`, `free`, `destroy`, `finalize`, `release`, `delete`, `unref`)
is a `handle` closed by it; a `T *` followed by a `size_t` named like a count (`n`, `len`, `size`, `count`,
`capacity`, `nbytes`…, or unnamed) is one `List<T>` — a count named in bytes only for a list of bytes, and beside wider
elements (`const float *v, size_t nbytes`) the function is skipped with that reason; a `T *` or `void *` followed by a narrower integer named like a
count (`char *buffer, uint32_t capacity`, `const float *v, int n`) is one `List<T>` too when the shim is the library
(`implementation`), through a wrapper that passes it `min(length, the count type's maximum)`, so a caller can never name
more elements than the list holds; a separate shim library cannot call the library, so there such a typed buffer is
skipped with that reason (a `param` rule binds it as it is) and a `void *` stays a `Pointer?`; a `const char *` is a `String?`; another
`T *` to a number is a `ref` out-parameter; a `T **` to a handle is `ref h: H`; a pointer to a handle returned by a
function named like an owner (`new`, `create`, `open`, `alloc`, `init`, `dup`, `clone`) is a new handle and any other
is a borrowed `Pointer?`; enumerators and object-like macros whose value clang computes are constants. Variadic
functions, callbacks, `va_list`, structs by pointer and records with non-scalar fields are skipped and listed, never
dropped. The settings are `lang`, `lib`, `package <name or owner.name>` (the
project's name when it is not the library's; `--package` on the command line), `header`, `prefix`, `includedir` and
`define`; a setting given on the command line replaces the folder's own. The rules are `handle <C type> <Name> close <function>`, `free <function> <release>` (a `char *` result the
caller releases), `borrowed`/`owned <function>`, `skip <name>`, `rename <C name> <name>`, `param <function>
<parameter> <type>`, `implementation <MACRO>` (a header-only library compiled into the shim), `macro NAME(x: type):
type`, and for C++ `instantiate <template<arguments>> as <name>` and `overload <signature> <suffix>`; an unknown rule,
a malformed one or one that names nothing in the headers is an error at its `bind.rules:line:column`.

For C++ (`--lang c++`, header-only libraries), each public class is a handle created by `<lib>_<Class>_new` and closed
by a generated `delete`; methods are functions taking it first. `std::string` and `std::string_view` parameters are
the text and its UTF-8 length, a `std::string` result a copied `String?`, `std::vector` and `std::span` of numbers a
`List`, a returned vector a handle to copy from. Every shim function is `noexcept` and runs in `froglet::guard`: a C++
exception never crosses; its code is read with `<lib>_take_error()`, which the generated facade's `check()` turns into
a Froglet `Error`. A Rust crate is bound by writing its wrapper crate (`native <lib> cargo <folder>`) by hand.

`frog bind --check` regenerates in memory and fails when a committed file differs, when the manifest lacks
`capabilities ffi` or a needed `native` entry, or when `abi_check` or the shim no longer compiles against the headers
(`-Wall -Wextra -Werror`, C11 or C++17): a header that changed under the binding is caught before a program runs.

#### 14.6.9 Not yet

Records with nested fields, structs passed by pointer and records holding a `String` or a `Pointer`, callbacks
(a Froglet function as a C function pointer), variadic functions such as `printf` or `curl_easy_setopt`, strings
written back through `char **`, and calling conventions other than the platform's C one. `Docs/froglet/ffi-ownership.md` says what each of these needs. Extern calls are not checked by the real-time validator: an extern called from a
real-time callback is trusted to be real-time safe.

#### 14.6.10 A function of the application: `extern "app"`

```froglet
extern "app" fun use(item: String);
extern "app" fun price(item: String): Int;
extern "app" fun search(text: String, then: fun(List<Item>));
```

`"app"` names no library: it is the program that shows this page or runs this script, and `frog embed` makes what that
program opens (`Docs/froglet/embed.md`). No native code is loaded, no capability is asked, and §14.6.2's types do not
apply. What crosses is a copy: `Bool`, `Int`, `Float`, `String`, `T?`, `List<T>`, `Map<String, T>`, and the records and
enums of the project's files. A function with a result type is answered at once, or throws `FLET1885`; one whose last
parameter is a function gives it the answer, one value, when it comes. `as`, `free`, `ref` and `count` have no meaning
there, and a type that does not cross is an error (`FLET1881`). `frog check` accepts the declaration; the commands that
make or run a program with no application around it (`frog build`, `frog run`, `frog test`) refuse it (`FLET1880`).

### 14.7 Native Functions with Type Parameters

Froglet generics are erased (§16.4). That is right for Froglet code. It is wrong for a native that must build a value
of a type it only knows statically: a decoder asked for a `List<Point>` has to know it is building Points. Such a
native declares **reified type parameters**:

```csharp
module.NativeFunction("decode", 2, 2, Decode, functionInterface: new FletNativeFunctionInterface(
    "Decodes a message into a T.", "Result<T, Error>",
    [new FletNativeParameterInfo("bytes", "List<UInt8>")], typeParameters: ["T"]));
```

```flet
native fun decode<T>(bytes: List<UInt8>): Result<T, Error>;   // the .fleti form

var point = fory.decode<Point>(bytes);                // written out
List<UInt8> again = fory.encode(point);              // inferred from the argument: T = Point
Result<Point, Error> inferred = fory.decode(bytes);   // inferred from the expected type
```

At each call the compiler resolves the type arguments the way it resolves a generic Froglet call's. In order, it
takes the explicit `<…>`, then unification with the arguments' static types, then the expected type, then `Any`. It
substitutes them into the declared parameter and return types for checking. It passes each type argument as a
**hidden leading String argument**: the type's runtime contract name, the same text a `CheckType` instruction
carries, with records named by their nominal key. The implementation therefore sees `arguments[0]` as the first type
argument, and the registered minimum and maximum argument counts include the hidden ones. The call remains an
ordinary `CallNative`, so the virtual machine, typed IL and the C backend treat it like any other native call. Typed
IL hands natives its runtime (`FletCallContext.Runtime`), as the virtual machine does, so a native can build the
program's records and enums on either tier. A reified native cannot be variadic or take `ref` parameters. An explicit
type argument count that does not match is FLET1278.

The `fory` and `codec` modules (`Froglet.Fory`, an optional host assembly, not part of the core) are the first users.
`Froglet.Fory/README.md` documents them.

## 15. Source Modules and Classes

Froglet source files form a compile-time module graph rooted at the entry file. An import can select one symbol, a group or all exports:

```flet
import game.math.isOdd;
import game.math.{isOdd, isEven};
import game.math.*;
import core.createSprite;
```

`import module as alias` takes the entire path as a source or native module. Its exports are available through the
alias only. The alias is local to the importing file and must be distinct from its other module-scope names.

```flet
import game.math as math;
import combat.events as combat;
import std as standard;

Int result = math.add(20, 22);
on combat.damaged(amount) {
    standard.print(amount);
}
```

Edition 2026 also accepts `include game.math as math;`. `frog migrate` converts that spelling to `import game.math as math;`.
`include game.math;` brings exports into scope directly. A file path still uses `include "game/math.flet" as math;`.
An explicit reader goes before the alias (`import physics using interop.c as p;`), a syntax choice after it.
Neither a group nor a wildcard can take a module alias.

For a single-symbol import without `as`, the final path segment is the local symbol name. For a source import, the preceding segments map to a `.flet` file
relative to the entry directory. `game.math.isOdd` therefore loads `game/math.flet`. For a native import, the whole
path resolves against a C# module registration such as `core.createSprite`.

Source functions and types are private by default. Only an explicitly exported declaration can cross a file boundary:

```flet
export fun isOdd(value: Int): Bool {
    return value % 2 != 0;
}

fun privateHelper(): Int {
    return 42;
}

export class Player {
    String name = "frog";
}
```

Imports and exports are allowed only at module scope. The compiler resolves the complete graph, rejects cycles and
missing or private symbols, and emits one linked bytecode module. Calls use function or native descriptor IDs, so
imports add no dynamic lookup to the frame loop. Every instruction retains its source-file index for diagnostics.

Grouped imports name several symbols between braces, separated by commas. As in a list literal, a line break may
follow the `{`, each name and each comma, and a trailing comma is accepted, so a long list can take one name per
line:

```flet
import std.actors.{
    ActorRef,
    Supervisor,
    spawn,
};
```

An empty group is `FLET1105`; two names without a comma between them, on one line or two, are a syntax error
(`FLET1103`). Wildcard imports expose every exported source function, event
contract, class, struct, or interface, or every registered native function in a module. Expansion happens during
compilation, and conflicting local names produce `FLET1308` instead of silently shadowing one another.

Imported source files may contain imports, includes, auto-include exclusions, functions, event contracts, classes,
structs, and interfaces. Type references may be qualified (`models.Player`) and retain the defining class ID in both
VM and typed IL. Constructors, static members, inheritance, nullable/generic annotations, and `is` checks resolve
through the same linked type. Distinct imported types with the same declared name are currently rejected with
`FLET1310`, even when aliases differ, to prevent name-based runtime ambiguity. Executable top-level statements and
event handlers belong to the entry file. Re-exports, exported variables from dependencies, online package
dependencies, and native module type imports remain future work.

**Internal declarations.** `internal` in place of `export` (`internal fun`, `internal class`, `internal struct`,
`internal interface`, `internal enum`, `internal record`, `internal type`, `internal const`, `internal async fun`)
crosses the file boundary like `export`, but only inside the package that declares it: the package's own modules
import it, the project that depends on the package does not. An explicit import of an internal name from another
package is `FLET1311`; a wildcard import, an `include` and an alias leave internal names out, so they stay
undefined there. Outside a package (an application's own modules) `internal` is `export`. It compiles to the same
code as `export` on every backend: it decides who may name a declaration, never how it runs. A native library
(`frog build --lib`), a web module and `api.json` (`frog doc`) export only what is `export`. `internal` is a
keyword only before a declaration: `var internal = 1;` stays a variable.

```flet
// dreamnet/core.flet (package dreamnet)
import dreamnet.api.{Network};
internal class LocalNetwork : Network { /* ... */ }
internal fun createNetwork(): Network { return LocalNetwork(); }

// a plugin depending on dreamnet
import dreamnet.core.{createNetwork};   // FLET1311: internal to package 'dreamnet'
```

**Exported constants.** An imported module may export a constant: `export const NAME: Type = literal;`, where the
type is `Int`, `Float`, `String` or `Bool` (written, or the literal's own) and the value a literal of that type, a
number possibly negated (`-0.0` included); an Int literal is exact for a Float constant (`export const W: Float = 2;`
is `2.0`). It is not a variable: each use is the literal itself, compiled as if written there, so it costs nothing,
folds like a literal on every backend, and cannot be assigned (`FLET1285`) or called (`FLET1285`). It is read as
`alias.NAME` after `include module as alias` (`math.PI`, §13.8), as `NAME` after `include module` or
`import module.NAME` (a wildcard import brings constants too), and as `NAME` inside its own module; a local,
parameter or global of the same name hides it. A constant and another export of the same name are `FLET1304`, two
imported names alike `FLET1308`. Any other exported variable of an imported module, an expression, or a literal of
another type, is `FLET1305`:

```flet
// game/tuning.flet
export const SPEED: Float = 1.25;
export const LIMIT = 7;
export fun boosted(): Float { return SPEED * LIMIT; }

// main.flet
include game.tuning as tuning;
print(tuning.SPEED * 2.0, tuning.boosted());   // 2.5 8.75
```

### 15.1 Project Manifest, Auto-Includes, and Startup

A physical Froglet entry file discovers the nearest `project.pad` file in its directory or a parent directory; in a
folder without one, a `froglet.fletproj` (the manifest's former name) is read instead, with warning `FLET1523`, until
the line format's end of support. A `.pad` file is never a source module. The manifest is one declarative block in Froglet's syntax, data only (`Docs/MANIFEST.md` gives its grammar, its
limits and where every declaration of this section goes):

```froglet
project game {
    // Native modules made visible in every source module.
    include std, core
    features { core.ecs = [runtime] }
    startup { file = "Scripts/Game.flet", function = main }
}
```

Each entry of the block is the declaration of the line format below that it replaces: a property `key = value`, a
nested block `key { … }`, or a statement `key a, b`. A malformed block is `FLET1522`, a known key in the wrong shape
`FLET1524`, a limit exceeded `FLET1525`; every other check is the declaration's own, reported at the value. The
**line format** that follows is still read, with the warning `FLET1523`, until **2027-03-31**; `frog migrate`
converts a manifest, comments included. Its grammar is kept here as the meaning of each declaration:

```text
# Native modules made visible in every source module.
include std
include core;
feature core.ecs runtime
startup Scripts/Game.flet function main
```

Each non-empty declaration is an include, a feature authorization, a package, a native library authorization
(`native <library>`, §14.6.4), or one startup declaration, with an optional trailing semicolon. A `native` line
names a library an `extern` declaration may load, exactly as the declaration writes it; it loads nothing by itself,
and a duplicate or empty one is `FLET1512`. `#` begins a comment. Startup has one of these forms:

```ebnf
startup = "startup", relativeFletPath,
          ("root" | "function", IDENTIFIER | "event", qualifiedName) ;
```

The path is relative to the manifest, must end in `.flet`, and cannot leave the project directory. `root` executes
only module initialization, `function` invokes a named function after initialization, and `event` dispatches all
handlers for the named event after initialization. Duplicate includes, duplicate startup entries, and unknown
declarations are errors. A manifest supplies the complete auto-include list. If no manifest exists, the effective
list is exactly `std`. A module listed by the manifest must also be registered in the C# `FletHost`.

A feature authorization and its source activation have these forms:

```ebnf
featureAuthorization = "feature", qualifiedName,
                       {"declarative" | "runtime" | "compiler" | "native"} ;
useDeclaration = "use", qualifiedName ;
```

Every feature authorization grants `declarative`; the other independent permission flags must be written explicitly.
The C# host installs versioned `FletFeatureManifest` values. A source module activates one with `use`. Activation fails
when the manifest is unknown, unauthorized, requests an ungranted permission, lacks a required `include`, conflicts
with another active feature, or is activated twice. `use` is legal only at module scope, emits no bytecode, and cannot
download or execute an unregistered plugin. It is this directive's word only where a name follows it on its line; anywhere
else (`use(item)`, `fun use(item: String)`) it is an ordinary name. Embedded source trusts manifests explicitly registered by its host.

`FletCompilationResult.Features` exposes the immutable union of successfully activated manifests.

JSON language-extension packages are implemented. A project installs a package with a manifest line
`package <relative-path>` pointing at a `froglet-package.json` file (or a directory containing one) inside the
project; embedded hosts install packages with `FletHostBuilder.AddPackage`. A package declares an id, a version, a
minimum Froglet version, dependencies, and one or more independently activatable features.
Each feature may declare controlled syntax shortcuts, annotations, diagnostics-producing validation, declarative
lowering templates, references to registered lowering handlers, documentation, and snippets. Resolution is
deterministic: duplicate packages or features (`FLET1705`), incompatible Froglet versions (`FLET1702`), missing or
outdated dependencies (`FLET1703`), dependency cycles (`FLET1704`), and unsafe or unreadable package paths
(`FLET1706`, `FLET1701`) are stable diagnostics. `use vendor.feature` activates an installed, authorized feature;
before parsing, the compiler scans the module's `use` directives so activated keywords parse through controlled
pattern shapes compiled from the JSON. An installed-but-unactivated keyword reports `FLET1709` with the three ways to
turn it on (below). Keyword conflicts between two active features of one package name both features (`FLET1707`).

**Library syntax.** A library may offer its syntax, never impose it silently, and the project has the last word.
A language-extension package declares one level for its syntax, `"syntaxLevel"` in its `froglet-package.json`:

- `optional` (the default): off until the project or a file turns it on;
- `recommended`: `frog add` asks "Enable the syntax <keywords> of <lib>? [Y/n]" and writes a yes into `project.pad`
  (`--syntax` / `--no-syntax` answer for it; without a terminal the answer is yes, printed). A **bundled** package
  (`std.*`, `froglet.*`) declaring `recommended` is on in every project without that line;
- `required`: on in each file that imports or includes the library, and only there, never project-wide; `frog add`
  says so.

The *library* of a package is what a file imports to reach it: a library package's name (a dependency shipping
`froglet-package.json` at its root), a bundled package's modules; a package installed by path has none, so only
`use` and the project's list reach it. A syntax feature (one with syntaxes or annotations) is on in a module when:

```froglet
project game {
    syntax      = [pool, acme.units]   // on in every file of the project
    syntax.deny = [legacy.macros]      // off everywhere, whatever a file or a library asks
}
```

the project's `syntax` list names it; or the file imports its library with `with syntax` (`import units.* with
syntax`, `import units.{meter} with syntax`, `include units with syntax`: the words on the import's line); or the
file says `use vendor.feature`, the long form, still held to the project's `features` authorization; or its library
is `required` and the file imports it; or it is a bundled `recommended` one. A name of either list is a package id,
a feature name, a library (module) name or a syntax keyword. `syntax.deny` always wins: a denied syntax is off in
every file, a `required` library under deny compiles as API only, writing one of its keywords is `FLET1759` naming
the `project.pad` line that denies it, and a `use` or a `with syntax` asking for it is `FLET1760`. A feature turned
on by the policy rather than by `use` is granted `declarative` plus what the project's `features` line grants it;
a bundled package's feature gets every permission it declares (it ships with the toolchain that runs it). A keyword
of an off syntax reports `FLET1709` naming the three ways: `syntax = [<package>]` in `project.pad`,
`import <library>.* with syntax`, `use <feature>;`.

Diagnostics: `FLET1756` a malformed `syntax` or `syntax.deny` (a quoted or invalid name, a name twice); `FLET1757`
a `syntax` name matching no installed syntax (an error, listing what is installed); `FLET1758` a `syntax.deny` name
matching none (a warning: a project may refuse a syntax before any library brings it); `FLET1759` a denied keyword
written; `FLET1760` a denied syntax asked for; `FLET1761` `with syntax` on a module no installed library brings
syntax for; `FLET1762` a name in both lists (a warning: the deny wins).

**Library syntax slots.** Besides statements, expressions and annotations, a library's syntax may fill three places
of a program, each led by a keyword the package names in a feature's `syntaxes`:

| Category | Where | Example |
|---|---|---|
| `function-clause` | between a function's (method's, `init`'s, lambda's) signature and its body; it runs to the next clause keyword, a line break that is not followed by a clause or the body, or the body | `fun f(x: Int): Int requires x > 0 { ... }` |
| `module-declaration` | a declaration at module scope, `kw Name ...`, to the `}` of its first block, its `;` or the end of its line | `contract Percent(p: Int) { p >= 0 }` |
| `class-member` | a member of a class body, to its `;` or the end of its line | `invariant this.balance >= 0` |

```json
"syntaxes": [
  { "id": "requires", "category": "function-clause", "keyword": "requires" },
  { "id": "contract", "category": "module-declaration", "keyword": "contract" },
  { "id": "invariant", "category": "class-member", "keyword": "invariant" }
]
```

A feature may also give `"syntaxName"`, the name a project writes in `syntax = [...]` (`contracts` for
`std.contracts`; the package id otherwise). Only the Froglet-written compiler reads these categories; the C#
compiler is frozen and does not. Its slots pass (`Tools/FletSelfHost/Extensions/LibrarySlotsPass.flet`) runs on a
module's text before it is parsed and knows no keyword of its own: it takes them from the installed features, the
bundled ones and those of the project's `extensions`. The policy above gates every form: off is `FLET1709` naming
`syntax = [<syntaxName>]` and `import <package>.* with syntax`, a file's `import <package>.* without syntax` declines
it there (`FLET1709` naming that line), a deny is `FLET1759` (and `FLET1760` on `with syntax`); the form's text is
then blanked, its line breaks kept. A module declaration inside a block, or a class member outside a class body or
between a function's signature and its body, is `FLET1710`.

On, each form goes to its feature's **lowering**, Froglet compiled into the compiler as std.parallel's is, with two
entry points over the shared types of `Extensions/LibrarySlots.flet`:

- `lowerFunction(f: SlotFunction): SlotLowering`: the whole declaration (`text`, from its first modifier to the end
  of its body), where its signature ends and its body starts, its parameters' names and written types, its return
  type, its class, whether it is an `init`, `async` or `override`, its clauses (keyword, condition, offset), its line
  and file. A function with clauses of two features goes to each in turn, each seeing only its own clauses. A function
  inside another is lowered first, and the outer one is given its text with the inner lowerings made;
- `lowerForm(f: SlotForm): SlotLowering`: a module declaration or class member, its keyword, text, class, line, file.
  A class member's answer may give `classClauses`, which the pass adds (with offset -1) to the clauses of every
  method and `init` of the class that has a body, not a static method.

Beside the form, a lowering is given the compilation's syntax policy, which carries its options (for std.contracts,
which checks run: `contracts { checks = ... }`, `--no-contracts`), and its feature's module declarations of the same
module as written (std.contracts' `uses Name(args)` reads the module's `contract`s). The answer is plain Froglet that
replaces the form, with exactly as many line breaks (else `FLET1746`, and the form is blanked), so that every line
after it keeps its number, and its problems, `line:column: CODE message` counted in the form's text, which the
compiler reports with that code at that place in the file, every problem of a module in the order of the text. The
pass is idempotent: a lowering that leaves one of its keywords for a later stage writes a block comment right after
it, and such a keyword is left alone. A project's descriptor whose slot feature has no lowering in the compiler is
`FLET1601` where the syntax is used. `std.contracts` declares `requires`, `ensures`, `uses` (function clauses),
`contract` (module declaration) and `invariant` (class member), and its lowering (`Extensions/ContractsLowering.flet`)
writes them all as plain Froglet: the core parser and compiler know none of these words, nor `implies`.

**Core shortcuts.** Every shortcut of the core language has a method that gives the same result, and a project may
turn the shortcut off; where it is not denied, both forms compile (ruling of 2026-12-18). The shortcuts that can be
denied are named under one family, `shortcuts`: `syntax.deny = [shortcuts]` refuses them all, a member one of them.

| Name | Shortcut | Write instead |
|---|---|---|
| `shortcuts.repeat` | `s * n` (String times Int) | `s.repeat(n)` |
| `shortcuts.slice` | `xs[:]`, `xs[:n]`, `xs[n:]`, `xs[a:b]`, a step | `xs.clone()`, `xs.take(n)`, `xs.skip(n)`, `xs.skip(a).take(b - a)`; on a String `substring` |
| `shortcuts.range` | `a..b` and `a..b step s` of a `for` | `range(a, b)`, `range(a, b, s)` |
| `shortcuts.bare-condition` | `if c {`, `else if c {`, `while c {`, `for x in xs {` (§9) | `if (c) {`, `while (c) {`, `for (x in xs) {` |

A denied shortcut written in one of the project's own files is `FLET1759`, naming the `project.pad` line that denies
it and the method to write instead (`Shortcut '"-" * 20' (shortcuts.repeat) is denied by line 3 of project.pad
('syntax.deny = [shortcuts.repeat]'). Write '"-".repeat(20)' or change the restriction.`; for a bare condition,
`Shortcut 'if n > 2 {' (shortcuts.bare-condition) is denied by ... Write 'if (n > 2) {' or change the restriction.`);
a slice with a step or a negative literal bound, which no method does yet, says so. `frog fix` writes the form the
project allows where it is the same program: a bare condition in parentheses, `repeat`, `clone()` on a List, `range`
(category `shortcuts`, each repair under its deny name); it prints the other slices' methods to check;
`frog check` applies the same repairs before it checks (§12). A bare
condition has no method: its long form is the parenthesized one. A shortcut stays a shortcut of its method: the compiler
lowers `s * n` to `s.repeat(n)` before any backend sees it. The names are known to the compiler, so `syntax.deny`
naming one is not `FLET1758`; `syntax = [shortcuts...]` asks for nothing (they are on unless denied). `s *= n` is
`s = s * n`, so `shortcuts.repeat` covers it. Interpolation, indexing, the other compound assignments and the other
forms of the inventory in `HANDOVER-shortcuts.md` have no deny name yet.

**Project grammars and providers.** A `languages { monc = "minic.fgram" }` entry maps the extension
`.monc` to a module grammar relative to the project. A package lowering of kind `grammar` uses that same
engine for a statement or expression with the embedded form. A private template name such as `{local.counter}`
is fresh for each rule expansion. Public declarations retain their names and undergo ordinary type checking.
The generated module exports Froglet types. A caller needs no syntax activation to use those exports.

A path include may select a data reader directly, as in
`include "settings.yaml" using interop.yaml as movement;`. The selection overrides the suffix mapping
for this file, subject to project and file denials. One source path uses one reader per compilation.
Objects preserve key boundaries. Use `movement.player.speed` for a nested field. Only a literal key
named `player_speed` exports `movement.player_speed`. See [Data in Froglet](Docs/DATA.md) for the formats and runtime readers.

`rename { retourner = return }` adds project spellings. A file header such as `disable async` restricts the file.
A project denial also applies to alternate spellings of a disabled keyword in its own source. A source module
provider in `replace { allocator = arena }` can be selected more precisely by `use allocator pool` in the header,
by `from` on a named import or by `with allocator(pool) { ... }` for qualified calls in a block.
The selected implementation must supply the requested public signatures. See [Modular Froglet](Docs/MODULAR.md)
for the scope rules, restricted scalar profile and runnable examples.

A bundled package ships an extension by naming its file in its manifest (`Bundled/<owner>.<name>/project.pad`,
`extension = "froglet-package.json"`): the extension's id is the package's name and every feature is named
`<package>.<feature>`; any lowering kind works (declarative templates, a registered handler the package names in
`implementation { lowering = ... }`, or a `froglet` lowering whose module is a file of the package folder, read from
the toolchain's embedded files). `FletBundledCatalog.LanguagePackages` lists them; every compilation installs them,
`FletHostBuilder.UseBundledCatalog` substitutes another catalog (tests, a toolchain under construction).
std.parallel ships one: `pool for` and `pool together` (§10.6.1).

**A `froglet` lowering** is `export fun lower(text: String, file: String): String`, or with a third parameter
`where: String`: `"async"` for a statement in a function that is async (declared so, or awaiting), `"sync"` for one
elsewhere, `"expression"` for an expression syntax (`expressionHead`), whose answer is one expression. The answer is
parsed with the syntax the module has on, so a construct nested in copied code is lowered too. Its `include`s move
to module scope, once each, so a construct inside a function can name its package's library. A source marker
`/*@N*/` before text copied from offset N of the construct (up to the next marker; `/*@*/` ends one) keeps that
text's place in the file, so what the compiler says about the user's own code points at it. An answer that starts
with `!` is the package's own diagnostics, `!line:column: message`, reported as `FLET1752` there.

**Pattern elements** are those of `Docs/PACKAGES.md`, plus `parentheses`: a balanced `( … )` kept as text for a
`froglet` lowering; with `"followedBy": ["for", "together"]` it only matches when one of those words follows the
closing parenthesis, so a syntax `pool(4) for …` leaves the call `pool(4)` alone.

Declarative project validation is available through [Flint](Packages/flint/README.md).
A JSON feature may select `validationRules` and `forbiddenSyntax` from the supported catalogues;
these lists cannot be combined with syntax or annotation lowering in the same feature.
In a project block, `extensions = ["flint/froglet-package.json"]` installs the descriptor and
`features { flint.strict = [declarative] }` enables its checks for the project's own source modules.
Unlike a syntax feature, a validation feature is project-wide and needs no per-file `use`.
Installing without authorizing it changes nothing. Unknown rules or restrictions are configuration
errors; enabled findings are compiler errors and cannot be suppressed by `@allow`.
The LSP consumes the same policy and diagnostics and excludes incompatible contextual quick fixes.
Flint restricts the existing language; it does not add Rust ownership or lifetime semantics.

A package is untrusted data and is bounded (`FletPackageLimits`; the audit is `Docs/froglet/security.md`). A document
is at most 256 KB, refused before parsing and never read past the limit (`FLET1740`). JSON nests at most 32 levels,
`optional`/`repeat`/`choice` pattern elements at most 4 and expression templates at most 8 (`FLET1741`). A package
has at most 32 features, 128 syntaxes and 128 annotations, a syntax at most 64 pattern elements (nested ones
included) and 16 lowered declarations, a `repeat` at most 256 iterations, a declaration at most 64 fields and 8
handlers, an annotation at most 32 parameters, a `call` at most 32 arguments, a metadata object at most 32 entries;
ids and names are at most 128 characters, identifiers 64, templates 256, free text 8 192 (`FLET1742`). Package,
dependency and syntax ids use `[a-z0-9._-]` (starting and ending with a letter or digit, no `..`); feature names and
`incompatibleFeatures` are dotted lower-case identifiers (`vendor.feature`), `requiredModules` lower-case module
names; keywords, captures, annotations, parameters, `call` names and `interfaces` are ASCII identifiers; handler ids
are ASCII letters, digits, `.`, `_` and `-`; punctuation is one to three ASCII symbols (`FLET1743`). A syntax may not
start with a core Froglet keyword (every lexer keyword and the contextual words `async await extern match record step
strict type with native module package feature new let yield case default switch do`), and an annotation may not be
named like one or like `@allow` or `@platform` (§15.4.5) (`FLET1744`); the reader refuses such a package and activation refuses one a host
built in C#. Two packages claiming the same leading keyword or annotation name is `FLET1745`, naming both packages
and features, in a module that turns both on; installed side by side, each on in its own files, they are no
conflict. Lowering a module spends at most 100 000 units plus 16 per
source character (a node visited inside an expansion, a declaration produced, 64 characters of generated text); a
generated name or type over 1 024 characters or string over 64 KB, or an exhausted budget, is `FLET1746`. A `repeat`
iteration that consumes no token ends the repeat, and extension constructs nest at most 16 deep in the source and in
lowering (`FLET1711`).

**A20 source resolution and locks (opt-in host API).** `IFletPackageSource.GetCandidates(id)` returns raw UTF-8
JSON bytes and stable source locators. The host supplies the complete source list; Froglet has no registry, HTTP,
network access, implicit discovery, or native-code loading. `FletLocalPackageSource(projectDirectory, paths)` reads
only the explicitly supplied project-relative files or directories, not a directory tree or zip archive. Both it and
ordinary manifest `package` paths reject rooted paths, `.`/`..` segments and symbolic links in any component below
(and including files below) the trusted project root; they never follow links even if the target is inside the root.
The project root itself is trusted. The host must prevent concurrent mutation of the project filesystem while paths
are checked and files opened; these managed checks are not an atomic sandbox against a concurrent attacker.
Source locators should be stable across machines; the local source uses `/`-separated paths relative to the project.
Custom host sources are responsible for their own locator and content security.

A dependency may use the existing `"minimumVersion": "1.2"` (inclusive) or `"version": "^1.2.0"`, never both.
`FletVersionConstraint` supports exact versions (`1.2.3`, `=1.2.3`), `*`, `1.*`, `1.2.x`, caret (`^1.2.3`,
`^0.2.3`, `^0.0.3`), and whitespace-separated AND comparisons such as `>=1.2.0 <2.0.0`. Versions have numeric
major/minor/patch, optional SemVer prerelease and build metadata; one or two numeric components mean missing
components are zero for constraints. Numeric components are limited to 32-bit nonnegative integers. Prerelease
precedence follows SemVer; build metadata is ignored for precedence and exact comparison. Prereleases are eligible
for all ranges, including wildcards: no implicit npm-style prerelease exclusion is applied. OR, tilde, hyphen ranges,
comma separators and partial wildcard forms other than those above are not supported. Caret has an inclusive lower
bound and an exclusive next-major, next-minor (for major zero), or next-patch (for `0.0`) bound; prereleases below
that upper bound remain eligible. The old explicit-install API also accepts legacy `System.Version` package/minimum
versions (including four-part versions); non-SemVer versions must be migrated before source resolution/locking.
For compatibility, the existing `FletPackage.Version` and feature-manifest version remain `System.Version`: prerelease
and build metadata are carried by `FletPackage.SemanticVersion` and used for resolution and locking, not by those
legacy numeric properties.

`FletPackageSourceResolver.Resolve(roots, sources, diagnostics, source, span)` chooses versions in descending
SemVer precedence, backtracking on dependency, compatibility, cycle, and feature conflicts. Roots and dependencies
are considered by ordinal id, and equal-precedence candidates by ordinal locator then SHA-256; source enumeration
order is irrelevant. Duplicate root ids and conflicting contents for one locator are errors. The resulting package
set can be installed with `FletHostBuilder.AddPackage` for each package. Hosts must not simultaneously install the
same package via manifest path. The ordinary explicit package/manifest behavior is otherwise unchanged.

`FletPackageLock.Create(roots, set).ToBytes()` creates deterministic UTF-8 `froglet.lock` format 1: a formatVersion,
sorted roots with constraints, and sorted packages with id, exact normalized version, locator, SHA-256 of the exact
JSON file bytes (including a UTF-8 BOM), and sorted dependency ids with resolved exact versions. JSON properties have
fixed order, LF line endings and a final newline. `FletPackageLock.Read(bytes, ...)` rejects malformed or unsupported
locks (`FLET1719`); `Load(roots, sources, ...)` re-reads pinned locators and validates roots, versions, content hashes,
all dependency edges and graph reachability before returning packages (`FLET1720` for a mismatch). Usual package
errors still apply. The hash detects changes relative to a trusted lock; it is not a signature or publisher identity.
No API writes a lock implicitly. A host should read and validate an existing lock on normal builds, and resolve,
create, and atomically save a new lock only on explicit update. The current Froglet standalone CLI, project compiler
and language server do **not** automatically read, enforce, create or update `froglet.lock`, nor register sources;
LilyFrame must wire this host API and its update command before claiming locked builds. JSON language-extension
packages are still installed by package paths only; versioned *library* dependencies are a separate mechanism
(§15.1.2) with its own lockfile, `frog.lock`.

Activated syntaxes parse into intermediate extension nodes that never survive the lowering boundary: a pure,
deterministic pass expands every extension into standard Froglet declarations (classes, structs, globals,
functions, expression statements, or passthroughs with normalized metadata), preserving origin spans, enforcing
declared contexts (`FLET1710`), bounding expansion depth (`FLET1711`), and rejecting generated-name collisions
(`FLET1716`). Generic `@Name(arguments)` annotations belong to the base grammar; their names, targets, parameters,
repeatability, documentation, metadata, and handlers come only from active manifests (`FLET1712`–`FLET1714`).
Behavior beyond declarative lowering is reached exclusively through versioned handlers registered explicitly on the
host by id; a manifest referencing an unknown, incompatible, or insufficiently authorized handler reports
`FLET1715`. Handlers build ordinary Froglet nodes through an origin-anchored factory and cannot touch the lexer,
the parser, the type checker, or any backend. The VM, the IL backend, and the future AOT backend compile only the
lowered standard tree; no backend knows any extension keyword.

The standalone runner accepts either a `.flet` or a manifest (`project.pad`, or the legacy `froglet.fletproj`) as input. A direct `.flet` remains an explicit entry and
does not inherit the manifest startup selection. A manifest requires `startup`; `--root`, `--function`, and
`--event` override its kind while retaining its file. `--arg` values are parsed against function or event parameter
types. The VM and typed IL module backends preserve the same initialization-before-invocation behavior.

Auto-including a native module is equivalent to a compile-time wildcard import of its public functions in every
source module. An individual `.flet` file may opt out before using narrower explicit imports:

```flet
exclude core;
import core.createSprite;
```

`exclude` accepts a qualified module name, is valid only at module scope, and affects only the source module that
contains it. Explicit imports and local declarations take priority over automatic names. Ambiguous names introduced
by two auto-includes are rejected. Auto-includes are linked to descriptor IDs and therefore have no runtime lookup
or frame-loop cost.

Compilations whose source is embedded in memory retain the C# host's `exposeGlobally` behavior because they have no
project directory to discover. `exclude` can still hide one of those globally exposed modules. Fetching JSON
extension packages is not implemented; their source resolution is an opt-in host API as above. Library packages,
fetched and installed by the `frog` tool, are §15.1.2.

### 15.1.1 Host Module Providers, Editions, and Manifest Directives

Froglet stays agnostic of foreign file formats and generated code. A host extends module resolution with three
explicitly registered provider kinds; nothing is discovered or loaded implicitly.

**Source module providers.** `FletHostBuilder.AddSourceModuleProvider(IFletSourceModuleProvider)` claims file
extensions such as `.moss`. A string-path include loads such a file as a typed constant module:

```flet
include "styles/main.moss" as s;
var padding = s.card.padding;
```

The provider receives the absolute path, the text and the project directory, and returns either diagnostics
(mapped to the included file) or a `FletConstantModule`: named exports holding constant values (numbers, strings,
booleans, null, lists, maps, nested members) with a declared Froglet type and a source span. Member access is
resolved statically: an unknown member reports `FLET1284` with the available members, and a constant member
cannot be called or assigned (`FLET1285`). Lists and maps are materialised fresh at every use. The string-path
form of `include` also accepts a `.flet` file and then behaves like the dotted form. An empty path reports
`FLET1190`, an unclaimed extension `FLET1280`, a missing alias `FLET1281`, a failing provider `FLET1282`, an
unreadable file `FLET1302`; export names must be unique identifiers (`FLET1283`).

**Generated module providers.** `AddGeneratedModuleProvider(IFletGeneratedModuleProvider)` produces Froglet
*source* for a virtual module name (for example `routes`) from the project. The generated module compiles like any
source module under a virtual path, so its diagnostics point there; a provider failure is reported at the
requesting include (`FLET1286`). The provider declares its inputs (paths and globs plus a content hash) so tools
such as the language server can cache the result until an input changes.

**Editions.** A manifest may declare `edition gradual` or `edition strict` (default `gradual`; a malformed line
reports `FLET1509`, a second declaration `FLET1510`), and a source file may start with a `strict;` header. Both are
recorded on the compilation result and the syntax tree. Either form requires `Bool` conditions in `if` expressions
(§9); the broader strict rule set is a separate phase.

**Dated editions.** Any other word of `edition` is a dated edition (`edition = 2026`, `edition = [2026, strict]`; line
format `edition 2026`), read by the compiler written in Froglet (the C# compiler refuses it with `FLET1509`). A project
that states none is in the base edition, 2026; a file outside any project is in the current edition. An edition may
retire a core form that has a deny name: in the project's own files, from that edition on, the form is `FLET1759` naming
the edition and the form to write, as `syntax.deny` refuses it. An older edition stays accepted for twelve months after
its successor becomes current (a warning `FLET1509` on the `edition` line gives the date), then is retired (`FLET1509`, an
error); an unknown name is `FLET1509`, a second dated edition `FLET1510`. `frog migrate` moves a project to the current
edition with the compiler's certain rewrites, or refuses and changes nothing. Today 2026 is the only edition and no form
is retired. Docs/froglet/editions.md; Tools/FrogletEvals/DESIGN-EDITIONS.md.

**Native allocator.** `allocator auto|malloc|mimalloc` (block: `allocator = mimalloc`) chooses the allocator of the
project's native builds (Docs/froglet/memory.md). `auto`, the default, is mimalloc for a program built for Windows and
the C library's `malloc` for a `frog build --lib` library and on every other system; `--malloc malloc|mimalloc` and
`FROGLET_MIMALLOC=1|0` win over the line. Any other value, or a second line, reports `FLET1530`.

**Hybrid mode.** `hybrid off|on|llvm` (block: `hybrid = llvm`) chooses how `frog run --native` builds the project's
program (Docs/froglet/hybrid.md): `off`, the default, is a plain native build; `on` embeds the copy-and-patch JIT that
swaps hot functions measured faster; `llvm` adds the LLVM tier. `--hybrid` and `--llvm-jit` win over the line. Any
other value, or a second line, reports `FLET1532`.

**Black box.** `blackbox on|off [hitch <ms>]` turns the engine's black box on or off for the project's program: the
last 30 s of every thread's spans, markers, counters and logs, written as a report folder (`resume.md`, `logs.txt`,
`trace.json`) on a slow frame, a crash, Ctrl+Alt+F12 or a `trace.report` call (`std.trace`, §13). Without a line the
black box is on, at the engine's own slow-frame threshold. `hitch <ms>` sets that threshold: a decimal number,
optionally followed by `ms` (`hitch 33.4ms`), finite and from 1 to 600000. Words are split by spaces and tabs, `#`
starts a comment and a trailing `;` is allowed, as everywhere in the manifest. The last valid line counts; an invalid
line changes nothing and reports the warning `FLET1521`, naming the line, without failing the build. The setting is
`FletProjectManifest.Blackbox` (`FletBlackboxSetting { Enabled, HitchMs }`); the host applies it (natively,
`frog_trace_configure(enabled, hitch_ms)`), and LilyFrame's host reads the same line with the same grammar.
`frog trace` prints the newest report.

```text
blackbox on hitch 50     # a frame slower than 50 ms writes a report
```

**Manifest directives.** `AddManifestDirectiveProvider(IFletManifestDirectiveProvider)` claims the first word of
manifest lines (for example `web`, `server`, `db`). All claimed lines of a manifest are passed, in order, to the
provider, which returns diagnostics (mapped to the manifest) and a typed configuration object retrievable from the
compilation result; a throwing provider reports `FLET1511`. Built-in words (`include`, `feature`, `package`,
`startup`, `edition`, `blackbox`, and the library-package words of §15.1.2: `name`, `version`, `froglet`, `description`,
`license`, `author`, `repository`, `keywords`, `dependency`, `native`, `registry`, `capabilities`, `upstream`, the
folders of §15.1.3: `sources`, `site`, `public`, and those of §15.4: `platforms`, `capability`, `app`, `windows`, `macos`, `linux`, `android`, `ios`) cannot be claimed, and a first
word no provider claims is still rejected with `FLET1501`, so existing manifests parse exactly as before.

### 15.1.2 Library Packages

A project can depend on Froglet libraries published to a registry, and publish itself as one. The `frog` tool
(`Tools/FrogCli`) resolves, installs and publishes; the compiler only reads its results. The complete reference —
commands, registry protocol, archive format — is `Docs/PACKAGES.md`.

**Manifest.** The package lines extend `project.pad`:

```text
name        json                      # lowercase identifier, not a keyword; also the import root
version     1.2.0                     # full SemVer
froglet     0.1                       # minimum language version
description Write JSON                # also license, author (repeatable), repository, keywords, registry
dependency  text ^0.3.1               # the range is the rest of the line
dependency  colors git+https://codeberg.org/frogs/colors@v1.2.0   # from Git: a tag or a commit, never a range
native      sqlite3 linux-x64 native/linux-x64/libsqlite3.so      # a file the package ships
native      sqlite3 osx-arm64 https://example.org/libsqlite3.dylib sha256:5d41402a…   # downloaded, checked by hash
native      fnv source csrc fnv1a.c -DFNV_UNROLL=4                # C/C++ sources frog builds for the platform
native      rfnv cargo crate                                      # a Rust crate with a C ABI, built with cargo
capabilities ffi                      # what the package's own code reaches: net fs process env ffi
upstream    https://sqlite.org/2024/sqlite-amalgamation-3460000.zip 3.46.0   # origin of repackaged code
```

`name` and `version` make a project publishable. A `froglet` value newer than the compiler is an error.
Dependency ranges are npm-style (`FletVersionRange`): exact, `^`, `~`, partial and `x`/`*` wildcards,
comparators joined by spaces, hyphen ranges and `||` alternatives; a prerelease only satisfies a range naming a
prerelease of the same `major.minor.patch`. A dependency may instead name a Git repository at a tag or a full commit
(`git+https://…@v1.2.0`, `github:user/repo@v1.2.0`); `frog` packs the tree at that commit as `frog publish` would.
`native` declares, per library, files shipped or downloaded per .NET runtime identifier (a download names an https
URL and its SHA-256), or C/C++ sources or a cargo crate `frog` builds for the installing platform; the compiler only
reads the names, which authorize the library for `extern` (§14.6), and nothing is loaded or built here.
`Docs/PACKAGES.md` (Native libraries) has the rules. Diagnostics: `FLET1513` name, `FLET1514`
version, `FLET1515` language version, `FLET1516` dependency, `FLET1512` native line (shared with the `native
<library>` authorization form of the C FFI), `FLET1517` repeated or empty metadata line, `FLET1518` registry,
`FLET1519` capabilities, `FLET1520` upstream (an http(s), git or ssh URL and a version; repeatable); for the
project block (`Docs/MANIFEST.md`), `FLET1522` syntax, `FLET1523` the line format (a warning until 2027-03-31),
`FLET1524` a key in the wrong shape, `FLET1525` a limit exceeded.
`FletProjectManifest.ParsePackageManifest` reads a dependency's manifest tolerantly, skipping host-claimed
directive lines.

**Lock and install.** `frog.lock` (JSON format 1, next to the manifest, committed) records the manifest's ranges
(`requires`) and every package of the graph with its exact version, `sha256:` archive integrity, declared language
version, the exact versions of its dependencies and, when there is one, the capabilities the project granted it
(`"capabilities": ["net"]`), the downloaded native files of every platform with their SHA-256 (`natives`), whether
its cargo build was allowed (`cargoAllowed`) and, for a Git package, its `source` and `commit`; its bytes are
deterministic. Packages are unpacked into `.frog/packages/<name>/` and native libraries put in `.frog/native/`
(neither committed). Installing runs no package code — no install scripts — except the `build.rs` of a Rust crate
the user added by name.

**Compilation.** When the manifest declares dependencies or a `frog.lock` exists, the compiler loads the
installed set before parsing modules: a missing lock (`FLET1730`), a malformed lock (`FLET1731`), a lock that no
longer matches the manifest (`FLET1732`) or a package missing or differing from the lock (`FLET1733`) stops
compilation with a message naming the `frog` command to run. A package folder is a source root owning the
namespace of its name. A dotted module path resolves first in the importing module's own root (the entry folder,
or the package folder for package modules), then, when its first segment names an installed package, inside that
package (`json` → `json.flet`, `json.lexer` → `json/lexer.flet`) — only if the importer declares that package: the
project in its manifest, a package in its own (`FLET1734` otherwise). Package modules use their own manifest's
auto-includes; one the host does not register is `FLET1735`. Projects without dependencies or lock are unaffected.

**Public modules.** A package may list the modules other packages and projects can import, in an `api` block of
its manifest (`api modules dreamnet dreamnet.api` in the line format):

```text
project dreamnet {
    version = "1.0.0"
    api { modules = ["dreamnet", "dreamnet.api"] }
}
```

A name is a module of the package, written from the package name or relative to it (`"api"` is `dreamnet.api`).
Importing or including any other module of the package from outside is `FLET1312`; the package's own modules still
reach all of them. Without the block every module is public, as before. A malformed block, a name listed twice, a
name that is not a module name or that belongs to another package, or the block in a manifest without a package
name is `FLET1531`. `frog doc` describes only the listed modules, and `frog api diff` compares two descriptions to
say whether a new version's API breaks its users (`Docs/PACKAGES.md`, "Public API").

**Capabilities.** A package's code reaches outside the program only as far as its `capabilities` line declares
and `frog.lock` grants it: `net`, `fs`, `process` and `env` for a host module whose `FletModuleInfo.Capability`
says so (`http` is `net`), `ffi` for any `extern`. Froglet has no dynamic member invocation through reflection, eval or dynamic import, so the check
is complete at compile time: an `include`, an `import`, a manifest `include` line, a host-generated module that
reaches a capability, or an `extern` beyond the package's capabilities is `FLET1736`; a capability the package
declares but the lock does not grant is `FLET1737`; a path include leaving the package folder is `FLET1738`. A
project's own code is unrestricted unless its manifest has a `capabilities` line; `FletCompilation.CompileAsPackage`
holds a library to its declaration as its users will. The compiler written in Froglet also holds the project's own
files (those under the manifest's folder) to its `capability` lines (§15.4.8): an include or import of `std.fs`,
`std.env` or `std.process` without the line that grants it is `FLET4202` at the include, naming the line to add,
since without it every function of the module fails when it runs (`FLET3006`) or the request is missing; `fs-read`
counts for `std.fs`. `std.http` needs `net` only to listen: a call to `listen` without `capability net` is `FLET4202`
at the call. With a `capabilities` line, the project is held to that line instead (`FLET1736`). A file of no project
and the manifest's own `include` lines are not checked. Granting, the new-version cooldown and the registry's
rules belong to `frog` (`Docs/PACKAGES.md`, "Supply-chain defences").

### 15.1.3 Project Folders and the Site

Three settings name the project's folders, each a relative folder inside the project (no `.` or `..` segment, no
drive or root; `/` or `\` separate segments), named once; anything else is `FLET1526`:

| Line format | Block format | Meaning |
|---|---|---|
| `sources src` | `sources = "src"` | dotted module paths (`include app.shared`, `import model.tiles.{…}`) resolve from this folder, for every file of the project: an entry in `src/`, a test in `tests/` and a tool beside them import the same modules by the same names. Without it they resolve from the entry's folder |
| `site dist` | `site = "dist"` | `frog build --lib` writes the runnable site there: the library at `<site>/.lily/froglet/` (where LilyFrame's host loads it), the application's page `<site>/<app>.html`, its style sheets beside it |
| `public public` | `public = "public"` | its files are copied into the site as they are, sub-folders kept (a web app manifest, icons), before the page is written, so the page links `manifest.json` when it is there |

String includes (`include "../styles/app.moss"`) stay relative to the including file. The page a build writes
(`frog build --lib`, and `frog build --target web` for an application without a page of its own, from the nearest
manifest above it) carries the project's data: its title is `app title` (else the application's file name), and `app theme-color` and
`app theme-color-dark` (§15.4.2) become `<meta name="theme-color">` lines, one per colour scheme
(`media="(prefers-color-scheme: light)"`, `…dark`) when both are given:

```
project scalpel {
    sources = "src"
    site    = "dist"
    public  = "public"
    app { theme-color = "#ffffff", theme-color-dark = "#1c1f26" }
}
```

The window's own corners and border (`app window-radius`, `app window-border`, `app window-border-dark`,
`app window-border-inactive`, `app window-border-inactive-dark`, ?15.4.9) become custom properties on the page's root
(`<style>:root{--lf-window-radius:12px;--lf-window-border:#1d6b43}</style>`), valid CSS that a browser ignores and that
FrogLight reads to round the window's corners and colour its border. Without them the host's defaults apply.

Here `frog build --lib src/scalpel.fletx --shared` writes `dist/scalpel.html`, `dist/scalpel.css`,
`dist/.lily/froglet/libscalpel.so` (named after the application's file, as the host looks it up), and `dist/manifest.json` with
`dist/icons/` from `public/`. The site is an output: keep it out of version control.

### 15.2 C# Binding Exports

The entry module may export classes and typed global variables in addition to source functions:

```flet
export class Player {
    var health: Int = 100;
    fun damage(amount: Int): Int {
        this.health = this.health - amount;
        return this.health;
    }
}

export Player player = Player();
```

Function exports retain their source-module meaning. Exported entry classes and globals form the C# host contract;
exported classes, structs, and interfaces are also importable by source modules, while exported globals remain an
entry-only C# contract. `BytecodeModule.ExportedGlobals` records each exported name, global slot, and type, while
`FletClass.IsExported` marks generated class contracts.

`FletVirtualMachine` and `FletIlCompiledModule` implement `IFletRuntimeExports`; the Core VM and IL script runtimes
forward the same contract. C# obtains an exported object through
`GetExportedObject()`, resolves `FletFieldHandle` and `FletMethodHandle` values once, and invokes methods with the
ordinary instruction budget. `GetExportedType()` returns a `FletTypeHandle` for an exported class or struct;
`FletStaticFieldHandle` and `FletStaticMethodHandle` expose its non-private static contract without requiring an
instance. Handles carry a runtime generation and become invalid after the module initializer runs again or their
runtime is disposed. Whole-file IL compilation treats exported instance and static methods as host entry roots even
when Froglet source never calls them, while their internal callees remain direct generated IL calls.
Field writes enforce `const`, `readonly`, and declared runtime type contracts. Struct values are copied across all
field and non-ref argument boundaries.

The `Froglet.Sdk` incremental Roslyn generator consumes `.flet` files as `AdditionalFiles`. Its package contributes
the analyzer and transitive MSBuild props that discover `Scripts/**/*.flet`, so Rider design-time builds regenerate
bindings after saved source changes without a separate process. Generated wrappers use exact C# scalar types for
numeric annotations (`sbyte` through `ulong`, `float`, and `double`), while the simple aliases map `Int` to `long`
and `Float`/`Number` to `double`. `Bool` maps to `bool` and `String` to `string`. They cache field/method handles and
reuse an argument buffer. Non-void primitive calls return `FletInvocationResult<T>`; `Void` and dynamic calls return
`FletExecutionResult`. The VM bridge cannot transport `UInt64` values above `Int64.MaxValue` until unsigned
`FletValue` storage is implemented; generated checked conversions reject such values instead of truncating them.

The successful non-ref primitive bridge path performs no repeated reflection or argument-array allocation. A
generated ref argument uses one `FletReferenceCell` and copies its final value back to the C# `ref` parameter. This
does not yet certify an arbitrary exported method as real-time safe: host-callable real-time validation and explicit
method safety metadata remain required before generated methods may be advertised as certified frame-loop APIs.

An `export struct` also produces a generated handle proxy class. It intentionally does not produce a CLR value type,
because copying such a wrapper would otherwise appear to copy the Froglet value while retaining the same runtime
handle. Static Froglet members are omitted from instance wrappers. When an exported type has public static members,
the generator emits a separate `TypeNameFletType` binding and a `runtime.GetTypeNameType()` extension. This keeps
static state attached to a concrete Froglet runtime instead of introducing process-global C# state. VM and generated
IL share this typed export bridge, including ref write-back and struct-copy semantics. True AOT artifacts must
implement the same `IFletRuntimeExports` contract when that backend is introduced.

Entry-module classes support mutable `var` fields, read-only `const` fields, methods, `this`, member assignment, and
typed constructors: an unnamed `init`, named `init name(...)` constructors and disjoint overloads (§10).
Construction uses `ClassName(arguments)` or `ClassName.name(arguments)` without `new` and returns the new instance
implicitly. Constructor parameters follow ordinary function type rules. A constructor may use bare `return` for an
early exit but cannot return an explicit value. It may initialize `const` fields; those fields remain read-only in
every other method. Explicit field initializer expressions remain restricted, while safe implicit defaults are
implemented for primitives, nullable values, mutable collections, structs, and default-constructible classes.

By default, instances use identity equality and a stable VM-assigned identity hash; mutable fields do not
participate in that default hash. Class allocation is forbidden in real-time callbacks, while existing instances
and bounded methods can be used there. Inheritance plus imported/exported source classes are implemented. Named
constructors and disjoint overloads are described in §10; immutable records in §16.2.

Classes may override their default value behavior with `toString(): String`,
`equals(other: ClassName): Bool`, and `hashCode(): Int`. The signatures are exact, and `equals` plus `hashCode` must
be declared as a pair. `toString` is used by display and `print`; `equals` is used by equality, List searches, and
Map key matching; `hashCode` selects Map buckets. A class without these methods keeps identity behavior. Mutating a
field used by equality or hashing while an object is a Map key has the same unsupported semantics as mutating a Java
hash-map key. Value methods should be deterministic and side-effect free.

Inheritance keeps one equality contract per hierarchy: once a base class declares `equals` and `hashCode`, derived
classes cannot redeclare them (`FLET1439`), because a narrowed or replaced contract would make base-typed
comparisons, List searches, and Map keys asymmetric. Derived classes inherit the base hooks unchanged. `toString`
remains freely overridable with its exact signature, and `super.toString()` is available to compose display text.
Interfaces may declare a `toString(): String` contract but cannot declare `equals` or `hashCode` contracts
(`FLET1440`); equality hooks belong to concrete classes and structs, whose signatures must name the declaring type.
Structs keep their structural defaults and may declare all three hooks; because structs cannot extend a base type,
the hierarchy rule never applies to them.

The source graph is loaded only while compiling `.flet` files. Exported games will serialize the linked graph into
`.fbc`, so source files are not required at runtime.

Additional module, reference, and host diagnostics are:

```text
FLET1301 invalid source import or missing entry path
FLET1302 imported module cannot be read
FLET1303 import cycle
FLET1304 duplicate export
FLET1305 unsupported variable export from an imported source module
FLET1306 missing or private imported symbol
FLET1307 executable code or event in an imported module
FLET1308 duplicate or conflicting imported name
FLET1309 import, include, use, export, or auto-include exclusion outside module scope
FLET1310 distinct imported source types share the same declared name
FLET1501 invalid project-manifest declaration or module name
FLET1502 duplicate project auto-include
FLET1503 project manifest cannot be read
FLET1504 auto-included native module is not registered by the host
FLET1507 invalid feature authorization in project.pad
FLET1508 duplicate feature authorization in project.pad
FLET1512 invalid or duplicate native library line
FLET1513 invalid package name in project.pad
FLET1514 invalid package version in project.pad
FLET1515 invalid or unsupported Froglet language version in project.pad
FLET1516 invalid, duplicate or self-referencing dependency
FLET1517 repeated or empty package metadata line
FLET1518 invalid registry line
FLET1601 feature manifest is not installed
FLET1701 invalid package JSON document or schema violation
FLET1702 package requires an incompatible Froglet version
FLET1703 package dependency missing or does not satisfy its version constraint
FLET1704 package dependency cycle
FLET1705 duplicate package id or duplicate feature across packages
FLET1706 invalid, unsafe, duplicate, or unreadable package path
FLET1707 syntax or annotation conflict between two active features of one package
FLET1708 invalid lowering template for an extension syntax
FLET1709 installed extension syntax used without its `use` activation
FLET1710 extension syntax used in an invalid context
FLET1711 extension constructs nested deeper than 16, in the source or in lowering
FLET1712 annotation is not declared by any active manifest
FLET1713 annotation target is missing or invalid
FLET1714 invalid annotation arguments or non-repeatable duplication
FLET1715 lowering handler unknown, version-incompatible, or not permitted
FLET1716 generated declaration name collision
FLET1717 internal: extension node survived the lowering boundary
FLET1718 extension construct does not match its declared pattern
FLET1719 invalid or unsupported froglet.lock
FLET1720 froglet.lock does not match current roots, package content, or dependency graph
FLET1725 module of a package that ships with Froglet (Docs/DESIGN-BUNDLED-PACKAGES.md) which this host does not provide
FLET1730 project declares library dependencies but has no frog.lock
FLET1731 invalid or unreadable frog.lock
FLET1732 frog.lock does not match the manifest dependencies
FLET1733 locked library package missing from .frog/packages or different from the lock
FLET1734 import of a library package the importer does not declare as a dependency
FLET1735 library package auto-includes a native module the host does not register
FLET1740 language-extension package larger than 256 KB
FLET1741 package nesting too deep (JSON, pattern elements or expression templates)
FLET1742 package has too many of something, or something too long
FLET1743 package id, name or identifier outside its strict alphabet
FLET1744 package redefines or shadows a core keyword or the built-in @allow
FLET1745 two active packages claim the same syntax keyword or annotation name
FLET1763 invalid modular setting or ambiguous source module
FLET1764 incompatible module provider
FLET1765 allocation forbidden by profile
FLET1766 recursion forbidden by profile
FLET1746 extension lowering exceeded its expansion budget, or generated text too long
FLET1602 feature is not authorized by project.pad
FLET1603 feature requires an ungranted permission
FLET1604 feature requires a missing include module
FLET1605 incompatible features are active together
FLET1606 duplicate feature activation in one source module
FLET1211 a ref returned or stored in a variable, field, global, or collection
FLET1228 invalid ref alias scope or const ref alias
FLET1229 ref event parameter
FLET1230 invariant ref type mismatch
FLET1231 invalid or read-only ref target
FLET1232 a call receives two references that may alias
FLET1233 missing or unexpected ref argument modifier
FLET1239 a call receives a reference into a container together with the container
FLET1241 a ref alias used after its container was resized or replaced
FLET1409 invalid class value-method signature
FLET1410 equals and hashCode are not declared together
FLET1439 derived class redeclares an equality hook declared by a base class
FLET1440 interface declares an equals or hashCode value-method contract
FLET1436 struct is abstract or extends a base class
FLET1437 static method is abstract or uses override
FLET1438 missing or invalid type-qualified static member
FLET2007 runtime expected or unexpected ref value
FLET2008 stale runtime ref target
FLET4005 invalid or stale C# object handle
FLET4006 C# method call arity mismatch
FLET4007 C# attempted to invoke a VM that is already executing
FLET4011 invalid or stale C# type handle
FLET4012 C# static method call arity mismatch
FLET4013 per-invocation budget does not match the generated IL module budget
```

### 15.3 Build Targets and the Web Build

One source tree builds for every target. A program never forks into one copy per platform: it asks which target it
runs on where it must, and replaces only what differs. The targets are `native` (the VM, typed IL, the C backend,
`frog build --lib`) and `web` (the JavaScript backend, `frog build --target web`). The contract of the web build,
its page runtime, its sizes and its benchmark are in `Docs/froglet/web.md`.

**`std.platform`.** Every host that offers `std` offers this module, generated for the host's build target
(`FletHostBuilder.ForTarget`):

```flet
include std.platform as platform;

if (platform.isWeb() && platform.isMobile()) { print("a phone's browser"); }
```

| Function | Result |
| --- | --- |
| `target(): String` | `"native"` or `"web"`, a constant of the build |
| `isNative(): Bool`, `isWeb(): Bool` | from `target()` |
| `name(): String` | the platform, as a page's `data-platform` says it: `"web"` in a browser; natively, in a library attached to a page, what the page's root says (its host sets it from the device: `"android"` on a phone), else the operating system the build is for (`"windows"`, `"macos"`, `"linux"`, `"android"`, `"ios"`) |
| `form(): String` | the device's form, as a page's `data-form-factor` says it: `"mobile"`, `"tablet"` or `"desktop"`. A native build attached to a page answers what its root says, else `"desktop"`. A web build asks the browser when the program starts: a coarse pointer that cannot hover is `"mobile"`, or `"tablet"` when the screen's shorter side is at least 600 CSS pixels |
| `isMobile(): Bool`, `isTablet(): Bool`, `isDesktop(): Bool` | from `form()` |

**Per-target files.** A source module `dir/name.flet` may have `dir/name.web.flet` or `dir/name.native.flet` beside
it. For that target the per-target file replaces the whole module, so it declares everything the module exports.
The rule applies to modules found by name (`include`, `import`) and to the entry file; an include by explicit path
is not redirected. Only what differs belongs in a per-target file. §15.4.4 extends the rule to the operating systems (`name.ios.flet`,
`name.phone.flet`) and checks that every file of a module exports the same contract.

**The page.** A page's root element carries two attributes, the values of `name()` and `form()` (LILYFRAME_MOBILE_PLAN.md
§9), so that its CSS can follow them next to its media queries (`[data-form-factor=mobile] button { min-height: 44px; }`):
- `data-platform`: `web` in a browser (set by the web build's page runtime); in LilyFrame's host, the device it was
  told (the operating system; `android` or `ios` on a phone);
- `data-form-factor`: `mobile`, `tablet` or `desktop`, in a browser as `form()` reads it, in LilyFrame's host the
  device's.

Natively `name()` and `form()` ask `nativeplatform`, which a host building for `native` registers with `std`: the
virtual machine answers its operating system and `"desktop"`; a C library attached to a page reads its root's two
attributes, so the logic and the page agree.

**Int in the web build.** An `Int` is a JavaScript Number while it is a safe integer (|n| ≤ 2^53 − 1) and a BigInt
beyond that, within the 64-bit range. Arithmetic is exact, and a result outside the 64-bit range fails with
`FLET2003` as on the VM. The differences from the VM are these:
- the VM compares Ints beyond 2^53 as doubles (2^53 and 2^53 + 1 compare equal), while the web build and the native
  C build compare them exactly;
- the web build has no instruction budget, and its printing has no output limit or cycle detection;
- run-time errors carry the VM's codes, but their wording may differ.

**Float in the web build.** A Float the typed lowering proves is a JavaScript number; one whose type is only known at
run time (in a List, a record, a Map, an `Any`, a captured variable) is boxed, so that `2` and `2.0` stay an Int and a
Float as on the VM. Arithmetic, equality (NaN equals NaN), truthiness, `Int(x)` (`FLET2009`), division by zero
(`FLET2002`), `min`, `max` and `clamp` are the VM's, `str` writes .NET's "G" form (`1E+17`, `1E-05`, `-0`), and
`x.toFixed(digits)` writes as JavaScript's `toFixed` on every target (exact integer digits from 1e21 up).

**What the web build refuses.** It compiles Int, Float, String, Bool, null, List, Map, records, enums, top-level
functions, functions as values (lambdas and closures, capturing by reference as on the VM) and loops. It refuses the
rest with a diagnostic at the source line:
- `try`/`catch`/`throw`, classes and structs, `async`, list slices and the collections other than List and Map
  (`FLETJS002`);
- the sized numbers, `Int32`, `Float32` and the others (`FLETJS003`);
- natives with no JavaScript implementation (`FLETJS001`);
- members it does not implement (`FLETJS007`);
- exports a page cannot call (`FLETJS008`);
- `extern`.

### 15.4 Platforms and Application Settings

> Stage: implemented in the C# compiler and `frog` on 2026-12-03, with the defaults of `docs/platforms/QUESTIONS.md`
> (decided that day), the kernel families `apple` and `unix`, `std.process` and Kotlin and Swift through `extern`
> (§15.4.15) included; §15.4.14 is decided, not implemented. Rationale, prior art and the code each part touches: `docs/PLATFORMS-DESIGN.md`. Conformance
> cases: `Tests/Froglet.Conformance/platforms/`, run by `PlatformConformanceTests`. Not implemented yet: the language
> server's hover, code lenses, fixes and completions (§15.4.11), `FletHostBuilder.AddModuleInterface`, `@platform` in
> `.fleti` files, per-member platforms of a native module and of the generator's member attributes (§15.4.7),
> `FletLoweringContext.Platforms` (§15.4.10), `frog add --partial` and the registry (`docs/PLATFORMS-DESIGN.md` §8), and
> `std.permissions` on the mobile hosts and the web (lot P7).

One source tree builds for every target (§15.3). This section adds the operating systems: how a project names the
platforms it ships on, how code that differs from one platform to another is written and checked, and how the
settings the systems require — permissions and their reasons, identity, the files a store reads — come from
`project.pad`.

Three axes, decided at different times:

| Axis | Values | Decided | Read by |
|---|---|---|---|
| target | `native`, `web` | when compiling | `platform.target()`, `name.native.flet`, `name.web.flet` (§15.3) |
| platform | `windows`, `macos`, `linux`, `android`, `ios`, `web` | when compiling (this section) | `@platform(...)`, `name.ios.flet`, `when platform` |
| form | `mobile`, `tablet`, `desktop` | when running | `platform.form()`, a page's `data-form-factor` |

A phone and a tablet are not platforms: an iPad runs `ios`, an Android tablet runs `android`, and one binary serves
both shapes, so the shape is the form, read at run time. A component is a function that returns its element
(`component` is the `core.ecs` package's keyword), so everything this section says of functions holds for components.

#### 15.4.1 Platform names

```text
by device:  desktop = windows, macos, linux        mobile = android, ios
by kernel:  unix = linux, macos, android, ios      apple = macos, ios
native = every platform but web                    web
```

| Level | Names | Stands for |
|---|---|---|
| 3, platform | `windows`, `macos`, `linux`, `android`, `ios`, `web` | itself; the values of `platform.name()` and of a page's `data-platform` |
| 2, family | `desktop`, `mobile` | `windows macos linux`; `android ios` (their tablets included) |
| 2, family | `apple`, `unix` | `macos ios`; `linux macos android ios` (`android` is not `linux`) |
| 1, target | `native` | every platform but `web` |

`web` is both a target and a platform. The names are not keywords: they are recognized only where this section
uses them. The families overlap, as Kotlin's hierarchical source sets do (`appleMain`, `nativeMain`).

**Precision.** A name is **more precise** than another when the platforms it stands for are a strict part of the
other's: `ios` is more precise than `apple`, `apple` than `unix`, `mobile` than `unix`, `unix` than `native`. Two
names neither of which is part of the other — `apple` and `mobile`, `desktop` and `unix` — are not comparable. Where
several declarations or files cover a platform, the most precise is chosen (§15.4.4, §15.4.5); two that are equally
precise, or not comparable, are an error that names them (`FLET4124`, `FLET4128`).

`mobile` and `desktop` are also values of the device's form (`platform.form()`, decided at run time): as a platform
name, `mobile` is the family of android and ios, whatever the shape of the device. `tablet` is a form only:
`@platform(tablet)` is `FLET4101`, whose message says that a tablet runs android or ios, of the family `mobile`.

#### 15.4.2 The project's platforms

```text
platforms desktop mobile        # windows macos linux android ios
platforms windows macos android ios web
```

`platforms` lists, on one line, names of any level; the **targeted platforms** are the platforms they stand for. An
unknown name is `FLET4101`, with the nearest name (`macOS` → `macos`, `win` → `windows`, `phone` → `mobile`,
`browser` → `web`); a second `platforms` line or one with no name is `FLET4102`; a name another name of the line
already covers is the warning `FLET4111`.

Without a `platforms` line, the targeted platforms are the compilation platform alone, so a project written before
this section compiles as before and nothing in it is required for another platform.

**The compilation platform.** Every compilation is for one platform. A host chooses it with
`FletHostBuilder.ForPlatform("android")`, which implies the target (`ForTarget(FletBuildTarget.Web)` and
`ForPlatform("web")` are the same); without it, the platform is `web` for the web target and, for the native target,
the operating system the compiler runs on (what `platform.name()` answers on the virtual machine). `frog` takes the
same names after `--target`: `frog build --lib --target android --cc <ndk-clang> …`, `frog build --target web`, and
`--target native` keeps meaning the machine's own platform. Compiling for a platform the `platforms` line does not
list is `FLET4103`.

`std.platform` does not change: `target()` is a constant of the build; `name()` and `form()` are what §15.3 says,
answered at run time (a page's host may report another device than the one compiled for, in a preview).

#### 15.4.3 Selection and validity

**Selecting** the program for a platform P is a pure function of the project and of P. It runs after parsing and
after extension lowering (§15.1), before names are resolved and types checked:

1. each module is resolved to one file (§15.4.4);
2. in each module, each declaration group keeps one declaration, or none (§15.4.5);
3. each `when platform` is replaced by the arm that covers P (§15.4.6).

The result is an ordinary Froglet program in which nothing of this section remains. The type checker, the analyzers
and every backend (the VM, typed IL, native C, the web build) see only it.

**Validity.** A project is valid when the program selected for **each targeted platform** is valid. Every
compilation checks all of them — `frog check`, `frog build`, the language server, whatever the compilation platform —
and generates code for the compilation platform only. A diagnostic found in the programs of several platforms is
reported once; one found in some of them only ends its message with the platforms it holds on
(`… (on linux)`). A missing Linux implementation is therefore found on a Windows machine before anyone builds for
Linux, where Rust's `cfg`, Kotlin Multiplatform and .NET MAUI find it only when building for that platform.

Besides, three rules span platforms, so that what a call means does not depend on where it runs: the declarations
of one group share one signature (§15.4.5), the files of one module export one contract (§15.4.4), and the arms of a
`when platform` value share one type (§15.4.6).

Code for a platform that is not targeted — a file, a declaration, an arm, a settings line — is neither checked nor
compiled; it is reported by the warning `FLET4110`, once, so that it does not rot unseen.

An implementation may check each declaration once, under the set of platforms it serves, instead of selecting one
program per platform, provided its diagnostics are those of the definition above (`docs/PLATFORMS-DESIGN.md` §4).

#### 15.4.4 Per-platform files

This generalizes the per-target files of §15.3. A source module `dir/name.flet` may have, beside it,
`dir/name.<n>.flet` for any name `<n>` of §15.4.1. For a platform P, the module is the file whose name covers P at
the most precise name (§15.4.1): `name.ios.flet`, else `name.apple.flet` or `name.mobile.flet`, else
`name.unix.flet`, else `name.native.flet`, else `name.flet`. Two files that cover P and neither of which is more
precise (`camera.apple.flet` and `camera.mobile.flet` for ios) are `FLET4128`, at the module path. The file
replaces the whole module, and the rules of §15.3 hold unchanged: the redirection applies to modules found by name
(`include`, `import`) and to the entry file, not to an include by explicit path.

- **The contract.** When `name.flet` exists it is the module's contract: every other file of the module exports the
  same names, each with the same kind and signature (a function's parameters, their defaults and its result; a
  variable's type; a record's fields; an enum's variants; a class's, struct's or interface's public members).
  A missing export or a difference is `FLET4120`, naming both files. A file may export more than the contract —
  names only its platforms' code uses, as a web file's web-only helpers (§15.3) —; a use of such a name from another
  platform's program is an unknown name there. `name.flet` may hold the code every other platform runs, or only
  `abstract` functions (§15.4.5) when each targeted platform has a file of its own. Without `name.flet`, the files of
  the module agree with each other the same way (`FLET4120` against the most general of them). This check is new
  for `.web.flet` and `.native.flet` files, which §15.3 already required to declare everything the module exports.
- **A missing file.** A module that the program selected for P includes or imports, and that has no file covering P,
  is `FLET4121`: "module `camera` has no file for linux". Its fixes: add `camera.linux.flet` (or `camera.desktop.flet`,
  `camera.native.flet`, `camera.flet`), or remove `linux` from `platforms`.
- **An untargeted file** (`camera.windows.flet` in a project without `windows`) is `FLET4110`. A project without a
  `platforms` line targets its compilation platform only, and its per-target files of §15.3 (`name.web.flet` beside
  `name.native.flet`) are not reported: it compiles as before.
- **`tablet` is not a platform suffix.** `name.tablet.flet` is a form variant of `LILYFRAME_FLETX_MOSS_PLAN.md` §2.4,
  chosen at run time; this section never selects it. `name.mobile.flet` and `name.desktop.flet` are the families'
  files: the `.fletx` plan's form variants of those two shapes take the platform suffix first and the form last
  (`TreeItem.ios.tablet.fletx`), and its `mobile` and `desktop` form variants are to be renamed by that plan.

#### 15.4.5 Per-platform declarations

```flet
include std.dom;

/// The live picture of a camera, as an element of the page.
export abstract fun CameraPreview(facing: String = "back"): Element

@platform(mobile)
export fun CameraPreview(facing: String = "back"): Element {
    return phonecamera.preview(facing)
}

@platform(windows, macos)
export fun CameraPreview(facing: String = "back"): Element {
    return webcam.preview(facing)
}
```

With `platforms windows macos android ios`, this module is complete. With `platforms desktop mobile`, it is `FLET4122`:
"`CameraPreview` has no implementation for linux", whose fixes are the three of §15.4.11. Nothing is ever required
for a platform the project does not list.

**`@platform`.** The annotation names one or more platform names of §15.4.1, separated by commas. It is a core
annotation, like `@allow` (§12): no extension package may declare an annotation named `platform` (`FLET1744`). It
precedes, at module scope, a function, an `extern` (§14.6), a variable (`var`, `const`) or a type (class, struct,
record, enum, interface, newtype), and may follow other annotations. Anywhere else — a class member, a local, a
statement — or twice on one declaration, it is `FLET4126`. An unknown name, or `tablet`, is `FLET4101`.

**Groups.** In one module, the declarations of one name and kind form a group. The declaration without `@platform`
is the group's **base**, those with it its **variants**. When a function's name has several bases — an overload set
(§10) — each variant belongs to the base with the same parameter types, and a variant that matches none is
`FLET4125`, naming the overloads. Two bases with one signature are the existing duplicate-declaration errors.

**`abstract fun` at module scope** declares a function without a body: the contract of its group, which the variants
implement. An abstract function at module scope has no body (`FLET4127` otherwise), and only a base can be abstract
(`FLET4127`). Externs have no body either: they take `@platform` like functions, so the C symbols of one platform
are declared beside the code that calls them:

```flet
export abstract fun processId(): Int

@platform(windows)
extern "kernel32" fun GetCurrentProcessId(): UInt32
@platform(unix)
extern "c" fun getpid(): Int32

@platform(windows)
export fun processId(): Int { return Int(GetCurrentProcessId()) }
@platform(native)
export fun processId(): Int { return Int(getpid()) }
@platform(web)
export fun processId(): Int { return 0 }
```

On `windows` the variant that names it wins over the one that names `native`, whose body, calling `getpid`, is not in
the Windows program; on the `unix` systems, `getpid` is declared.

**Selection** keeps, for the platform P, the most precise variant covering P (§15.4.1): a variant that names `ios`
beats one that names `apple`, which beats one that names `unix`, which beats one that names `native`. A variant
covers P through the most precise of its names. When no variant covers P, the base is kept if it has a body (it is
the default); an abstract base with no variant for P is `FLET4122`; a group with no base and no variant for P is
absent from the program selected for P. Two variants that cover P equally precisely (`@platform(ios)` and
`@platform(ios, android)`) are `FLET4124`; two that cover P and neither of which is more precise (`@platform(apple)`
and `@platform(mobile)` on ios) are `FLET4128`, each naming both and P — a variant for P itself settles it. A variant
that covers no targeted platform is `FLET4110`.

**One signature.** A variant has the base's signature exactly: its parameters (names, types, `ref`, and default
expressions, compared token by token), its result, `async`, its type parameters and `export`. A group without a base
holds its variants to one signature among themselves. A difference is `FLET4125`. A variable's variants have one
declared type; each may have its own initial value. A variant's documentation comment may differ; the language
server shows the base's first.

**Types are restricted, never varied.** A type may carry `@platform`, which makes it absent from the programs of the
other platforms, but a group of types has one declaration: a second is the ordinary duplicate error. A type whose
implementation differs per platform goes in a per-platform file (§15.4.4), or behind an interface that an
`abstract fun` creates — the same advice Kotlin gives for its expect classes, which remain in beta.

**Availability.** A declaration is available on the platforms whose selected programs keep one declaration of its
group. Using a name — a call, a reference, a type annotation, an `is` test — in a program where it is absent is
`FLET4123`, anchored at the use: "`vibrate` is not available on linux: it is declared for android, ios
(haptics.flet:3)". An import or include of such a declaration is not an error by itself; a use is. Common code
reaches a platform's declarations through an abstract function, a per-platform file or a `when platform` arm.

#### 15.4.6 `when platform`

```flet
var corner = when platform {
    ios => 12px
    android => 8px
    desktop, web => 4px
}

when platform {
    mobile => { haptics.vibrate(10ms) }
    _ => {}
}
```

`when` is contextual: it starts this construct only when `platform` and `{` follow, at the start of a statement or
of an expression; `on … when …` (§10) is unchanged. Each arm is one or more platform names separated by commas, or
`_`, then `=>`, then a block or an expression in a statement, an expression in a value. Arms are separated as in
`match` (§9).

- Every targeted platform is covered by exactly one arm or by `_`: a missing one is `FLET4140`, naming it; one
  covered twice is `FLET4141` (`mobile => …` then `ios => …`, or `apple => …` then `unix => …`). Because arms never
  overlap, their order does not matter.
- `_` covering no targeted platform is the warning `FLET4142`; an arm covering no targeted platform is `FLET4110`.
- Selection replaces the construct by the arm covering P: its block, or its expression.
- In a value, the arms have one type, as an `if` expression's branches (`FLET1299`).

`when platform` is resolved when compiling: it costs nothing at run time and is not a run-time test of
`platform.name()`, which keeps its meaning.

#### 15.4.7 Availability of native modules, interface files and packages

- **Native modules.** `FletModuleInfo.Platforms` says where a module exists (by default everywhere), and a function's
  or member's interface may narrow it (`FletNativeFunctionInterface`, `FletNativeMemberInterface`); the source
  generator takes `Platforms = "mobile"` on `[FletModule]`, `[FletFunction]`, `[FletType]`, `[FletMethod]`,
  `[FletProperty]` and `[FletEvent]`. A module or member absent on P is absent from the program selected for P, and
  using it is `FLET4123`, naming where it exists.
- **Checking what this machine cannot run.** A Windows machine has no implementation of an Android-only module, yet
  checks the Android program. A host therefore registers a module's interface without its implementation
  (`FletHostBuilder.AddModuleInterface(path)`, a `.fleti` file, §14.3): a program that uses it is checked, and is
  never run on this machine.
- **Interface files** write the same facts with the same annotation, generated from the metadata:

  ```flet
  @platform(mobile)
  module haptics;

  /// Vibrates for the given time.
  native fun vibrate(duration: Duration): Void;
  ```

- **`extern`** declarations take `@platform` like functions (§15.4.5).
- **Library packages.** A package's own `platforms` line says where it works; without one it is taken to work
  everywhere, as before. The program selected for P that includes or imports a module of a package whose
  `platforms` exclude P is `FLET4123`, naming the package. `FletCompilation.CompileAsPackage` checks a package for
  every platform of its own line. `frog add` and the registry use the same line (`docs/PLATFORMS-DESIGN.md` §8).

#### 15.4.8 Capabilities

Two manifest words, two questions:

- `capabilities` (§15.1.2) says what a **package's code** may reach — a supply-chain rule, checked when compiling.
- `capability` says what an **application** asks of the system it runs on — the user's approval, a permission
  prompt, the declarations a store reads. LilyFrame's hosts already read these lines from `project.pad`
  (`capability fs <folder>`, `capability net <origin>…`, `capability pty`; `lilyframe-host/src/grants.rs`): a line
  is a request, granted only once the user approves it.

This section makes `capability` a word of the manifest itself, adds the device capabilities and checks them.

```text
capability camera "Photograph the documents you scan."
capability microphone "Record voice notes."
capability location "Show the shops near you." approximate
capability notifications
capability local-network "Find printers on your network." _ipp._tcp
```

A line is `capability <name>` followed by words, a word in double quotes when it holds a space;
`capability <name> off` withdraws an earlier line, as LilyFrame reads it. For a device capability, the first quoted
word is the **reason**, which the system shows when it asks the user (at most 1 000 characters); the other words are
the options of the table.

| Name | What the application reaches | Options |
|---|---|---|
| `camera` | the cameras | |
| `microphone` | audio input | |
| `location` | the device's position while the app is in use | `approximate` (no precise position) |
| `location-background` | the position while the app is in the background (implies `location`) | `approximate` |
| `photos` | the user's photo library, to read | |
| `photos-add` | the photo library, to add pictures only | |
| `notifications` | notifications the app posts | |
| `push` | notifications a server sends | `development` (Apple's sandbox environment) |
| `bluetooth` | Bluetooth devices | |
| `contacts` | the user's contacts, to read | |
| `background-audio` | playing audio in the background | |
| `background-tasks` | work the system schedules in the background | the tasks' identifiers |
| `local-network` | devices on the local network, discovery included | Bonjour service types (`_ipp._tcp`) |
| `process` | the system's programs, started by `std.process` (no system asks: no reason needed) | |

A name that is not in this table is a **host capability**: one the host registers
(`FletHostBuilder.AddCapability(name)`; `frog` registers LilyFrame's `fs`, `fs-read`, `pty`, `node`, `net`,
`storage`, `clipboard-read`, `clipboard-write`, `trusted-bytecode`, `open-external`, `plugin`, `froglet-native`),
whose words the host alone reads. A name neither table knows is `FLET4201`, with the nearest name.

Four of those names Froglet reads itself, whatever the host registers: `net`, `fs`, `fs-read` and `env` are the
**run-time grants** of `http`, `std.fs` and `std.env` (`FletRuntimeGrants`). Their words are endpoints
(`localhost:8080`, `*.example.com:443`, an origin), folders (relative to the manifest) and variable names (a trailing
`*` is a prefix); without words, every endpoint, the manifest's folder, every variable. In the project block each
value is quoted (`capability net "localhost:8080", "https://api.example.com"`), since `//` starts a comment there; a
legacy `froglet.fletproj` line keeps them bare. `frog` grants nothing without a statement, and a host module refuses
anything else with the run-time error `FLET3006`, which suggests the statement to add in the form of the program's
manifest (Docs/PACKAGES.md, "What a running program may reach"). A `forbid` statement and a `capability` statement
for the same capability contradict (`FLET1526`).

Checks, each on the programs selected for the targeted platforms:

- A module stands for the device capability its `FletModuleInfo.Capability` names (`camera` for a camera module, as
  `net` for `http`). Using such a module without the manifest's `capability` line is `FLET4202`, anchored at the
  include, import or use: "`phonecamera` uses the camera: add `capability camera "<why your app uses it>"`".
- A device capability requested and stood for by no module used in any selected program is the warning `FLET4203`.
  Capabilities no module stands for (`background-audio`, `background-tasks`, `local-network`, `push`) are exempt.
- A device capability without a reason, when a targeted platform shows one, is `FLET4204`: `ios` and `macos` for
  `camera`, `microphone`, `location`, `location-background`, `photos`, `bluetooth`, `contacts` and `local-network`;
  `ios` alone for `photos-add`. Apple terminates an app that asks without one.
- A malformed line — a reason that is not the first word, an option the table does not list, a repeated name — is
  `FLET4206`.
- A device capability that the package format of a targeted platform has no way to declare (`contacts` or `push` in
  a Flatpak) is the warning `FLET4207`: the application must ask for it through a fragment (§15.4.9).
- A package whose code reaches a device capability declares it in its `capabilities` line and the project grants it
  in `frog.lock`, exactly as for `net` (`FLET1736`, `FLET1737`); the project still requests it with its own
  `capability` line (`FLET4202`). `frog add` names the device capabilities a package asks for.

**The system's programs.** `std.process` starts a program of the system the application runs on — `uname`, `cmd`,
`sw_vers` — the native-command half of calling each system natively, the other half being `extern` with
`@platform` (§15.4.5). It stands for `process`: an application requests it with `capability process` (`FLET4202`
otherwise), and a package declares it in its `capabilities` line (`FLET1736` otherwise). It exists on windows,
macos, linux and android (§15.4.7): iOS and the web start no other program.

| Function | Result |
|---|---|
| `run(program: String, arguments: List<String> = []): Int` | runs the program and waits for it; its exit code |
| `output(program: String, arguments: List<String> = []): String` | runs it and returns what it printed on its standard output; an exit code other than 0 fails |

No shell is involved: the program is started directly and each argument reaches it as one argument, so text from the
program's data cannot become another command. A program runs at most 30 seconds and prints at most 1 MiB (a host may
choose other bounds); a program that cannot start, passes a bound, or fails `output` is the run-time error `FLET3005`.
One command per system is chosen with `when platform`:

```flet
include std.process as process;

fun systemName(): String {
    return when platform {
        windows => process.output("cmd", ["/c", "ver"]).trim()
        macos => process.output("sw_vers", ["-productName"]).trim()
        linux, android => process.output("uname", ["-s"]).trim()
        ios => "iOS"
    }
}
```

**At run time**, `std.permissions` asks the system:

| Function | Result |
|---|---|
| `status(name: String): String` | `"granted"`, `"limited"` (a part only: some photos, an approximate position), `"denied"`, `"prompt"` (the system has not asked yet) or `"unavailable"` (the device or the system has none) |
| `request(name: String, done: fun(String): Void): Void` | asks the system when it must, then calls `done` once with the new status |

The name is a string literal naming a device capability the manifest requests (`FLET4205`). Where a capability needs
no permission (a Windows `.exe`, a Linux package outside Flatpak), the status is `"granted"` unless the system is known
to refuse it. `request` takes a function rather than returning a `Future`, because native C has no `async` (§10.1).

What each capability becomes on each platform is §15.4.9's table.

#### 15.4.9 Application settings

Settings come in four layers, from the most common to the most particular: (a) the identity, (b) the capabilities of
§15.4.8, (c) the settings of one platform, (d) fragments of the systems' own files.

**Principle.** The systems' files — `Info.plist` and the entitlements on Apple systems, `AndroidManifest.xml`, a
Windows executable's application manifest or an MSIX package's `AppxManifest.xml`, a `.desktop` file, a Flatpak
manifest, an AppStream metainfo file — are products of the build. `frog` writes them under `.frog/build/<platform>/`
at each build, from the manifest and the fragments; they are never committed nor edited by hand, and the same inputs
give the same bytes. `frog build --target <platform> --print-native-files` prints them without building.

**(a) Identity.** `name`, `version` and `description` (§15.1.2) are the application's, with these lines:

| Line | Meaning | Default |
|---|---|---|
| `app id <reverse-dns>` | the identifier (`CFBundleIdentifier`, Android's `applicationId`, the MSIX identity's `Name`, the Flatpak and `.desktop` id) | none: packaging needs it (`FLET4214`) |
| `app title "<text>"` | the name users see | `name` |
| `app build <n>` | the build number, a positive integer that grows at each upload (`CFBundleVersion`, `versionCode`) | major × 1 000 000 + minor × 1 000 + patch of `version` |
| `app icon <path>` | a square PNG of at least 1024 pixels, or an SVG; every size each system wants is made from it | none |
| `app orientation <portrait \| landscape>…` | the orientations a phone may take | both |
| `app scheme <scheme>` | a URL scheme that opens the app (`notes://`); repeatable | none |
| `app link <https-url>` | a web address the app opens (universal links, Android app links); repeatable | none |
| `app theme-color <#hex>` | the colour the system paints around the app (a title bar, a phone's status bar); the light scheme's when `theme-color-dark` is given (§15.1.3) | none |
| `app theme-color-dark <#hex>` | that colour in the dark scheme | none |
| `app window-radius <0 \| Npx>` | the radius of the window's own corners where the host draws them (Windows 11's rounded corners): `0` for square ones, `10px` by default | host's |
| `app window-border <#hex>` | the colour of the window's border, light scheme; `window-border-dark` is the dark scheme's | host's |
| `app window-border-inactive <#hex>` | the same when the window is not the active one; `window-border-inactive-dark` is the dark scheme's | host's |

**(c) One platform.** A line `<platform> <key> <value>…` sets one key for one platform. `web` lines remain those of
the web build's host (`web route …`, `Examples/FrogWeb`), which already follow this form.

| Platform | Key | Value | Default | Becomes |
|---|---|---|---|---|
| `ios` | `min-os` | a version | the oldest the engine supports (26.0 while the renderer needs Metal 4) | `MinimumOSVersion` |
| `ios` | `team` | Apple's team id | none | the signing team |
| `ios` | `devices` | `phone`, `tablet` | both | `UIDeviceFamily` |
| `ios` | `status-bar` | `default`, `light`, `dark`, `hidden` | `default` | `UIStatusBarStyle`, `UIStatusBarHidden` |
| `ios` | `encryption` | `exempt`, `non-exempt` | none | `ITSAppUsesNonExemptEncryption` |
| `android` | `min-os` | an API level | 30 | `minSdkVersion` |
| `android` | `target-sdk` | an API level | 36 | `targetSdkVersion` |
| `android` | `abis` | `arm64-v8a`, `x86_64`, `armeabi-v7a`, `x86` | `arm64-v8a x86_64` | the native libraries packed |
| `android` | `backup` | `on`, `off` | `off` | `android:allowBackup` |
| `macos` | `min-os` | a version | the oldest the engine supports | `LSMinimumSystemVersion` |
| `macos` | `team` | Apple's team id | none | the signing team |
| `macos` | `category` | an Apple category (`public.app-category.productivity`) | none | `LSApplicationCategoryType` |
| `macos` | `sandbox` | `on`, `off` | `off` (`on` for the Mac App Store) | `com.apple.security.app-sandbox` |
| `windows` | `package` | `exe`, `msix` | `exe` | an executable with its application manifest, or an MSIX package |
| `windows` | `min-os` | a version (`10.0.17763`) | `10.0.17763` | the MSIX `MinVersion` |
| `windows` | `publisher` | `"CN=…"` | none: `msix` needs it (`FLET4214`) | the MSIX identity's `Publisher` |
| `windows` | `dpi` | `per-monitor-v2`, `system`, `unaware` | `per-monitor-v2` | `dpiAwareness` |
| `windows` | `long-paths` | `on`, `off` | `on` | `longPathAware` |
| `windows` | `utf8` | `on`, `off` | `on` | `activeCodePage` `UTF-8` |
| `linux` | `package` | `flatpak`, `deb`, `appimage`, `tar` | `tar` | the package made |
| `linux` | `categories` | freedesktop categories (`Office`) | none | the `.desktop` file's `Categories` |
| `linux` | `runtime` | a Flatpak runtime and version | the newest `frog` knows | the Flatpak manifest |

A Windows executable's manifest always declares Common Controls 6, the supported-OS id of Windows 10 and 11 and
`asInvoker`: without Common Controls 6 a system dialog of the application does not appear (it happened to École
ACE's renderer dialog). An unknown key is `FLET4210`, with the nearest key of that platform or the platforms that have
it ("`team` is a key of ios and macos"); a value outside the table is `FLET4211`; a key set twice is `FLET4212`; a line
for a platform the project does not target is `FLET4110`.

**What capabilities become.** `frog` writes, for each device capability (the sources and the notes are in
`docs/PLATFORMS-DESIGN.md` §6):

| Capability | iOS `Info.plist` / entitlements | Android `AndroidManifest.xml` | macOS `Info.plist` / entitlements | Windows MSIX | Flatpak |
|---|---|---|---|---|---|
| `camera` | `NSCameraUsageDescription` | `CAMERA`; `uses-feature android.hardware.camera.any`, `android.hardware.camera`, `required="false"` | `NSCameraUsageDescription`; `com.apple.security.device.camera` | `DeviceCapability webcam` | the Camera portal; nothing in `finish-args` |
| `microphone` | `NSMicrophoneUsageDescription` | `RECORD_AUDIO`; `uses-feature android.hardware.microphone` `required="false"` | `NSMicrophoneUsageDescription`; `com.apple.security.device.audio-input`, and `com.apple.security.device.microphone` under `sandbox on` | `DeviceCapability microphone` | `--socket=pulseaudio` |
| `location` | `NSLocationWhenInUseUsageDescription` | `ACCESS_COARSE_LOCATION`, and `ACCESS_FINE_LOCATION` unless `approximate`; `uses-feature android.hardware.location.gps` `required="false"` | `NSLocationUsageDescription`; `com.apple.security.personal-information.location` | `DeviceCapability location` | the Location portal |
| `location-background` | `NSLocationAlwaysAndWhenInUseUsageDescription` with the above; `UIBackgroundModes` `location` | `ACCESS_BACKGROUND_LOCATION` with the above | as `location` | as `location` | the Location and Background portals |
| `photos` | `NSPhotoLibraryUsageDescription` | `READ_MEDIA_IMAGES`, `READ_MEDIA_VIDEO`, `READ_MEDIA_VISUAL_USER_SELECTED`; `READ_EXTERNAL_STORAGE` `maxSdkVersion="32"` | `NSPhotoLibraryUsageDescription`; `com.apple.security.personal-information.photos-library` | `uap:Capability picturesLibrary` | the FileChooser portal |
| `photos-add` | `NSPhotoLibraryAddUsageDescription` | nothing (API 29 and later) | as `photos` | `uap:Capability picturesLibrary` | the FileChooser portal |
| `notifications` | nothing (asked at run time) | `POST_NOTIFICATIONS` | nothing | nothing | the Notification portal |
| `push` | `aps-environment` | the push service's own entries | `com.apple.developer.aps-environment` | the push service's own entries | none (`FLET4207`) |
| `bluetooth` | `NSBluetoothAlwaysUsageDescription` | `BLUETOOTH_SCAN` (`neverForLocation`), `BLUETOOTH_CONNECT`; `BLUETOOTH`, `BLUETOOTH_ADMIN` `maxSdkVersion="30"`; `uses-feature android.hardware.bluetooth_le` `required="false"` | `NSBluetoothAlwaysUsageDescription`; `com.apple.security.device.bluetooth` | `DeviceCapability bluetooth` | `--allow=bluetooth`, `--share=network` |
| `contacts` | `NSContactsUsageDescription` | `READ_CONTACTS` | `NSContactsUsageDescription`; `com.apple.security.personal-information.addressbook` | `uap:Capability contacts` | none (`FLET4207`) |
| `background-audio` | `UIBackgroundModes` `audio` | `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_MEDIA_PLAYBACK`; the service's `foregroundServiceType="mediaPlayback"` | nothing (always allowed) | `uap3:Capability backgroundMediaPlayback` | the Background portal |
| `background-tasks` | `UIBackgroundModes` `fetch`, `processing`; `BGTaskSchedulerPermittedIdentifiers` | nothing (WorkManager) | nothing | nothing | the Background portal |
| `local-network` | `NSLocalNetworkUsageDescription`; `NSBonjourServices` | `INTERNET`, `CHANGE_WIFI_MULTICAST_STATE`; `ACCESS_LOCAL_NETWORK` from `target-sdk 37` | `NSLocalNetworkUsageDescription`, `NSBonjourServices`; `com.apple.security.network.client`, `com.apple.security.network.server` under `sandbox on` | `Capability privateNetworkClientServer` | `--share=network` |

A Windows executable, a `.deb`, an AppImage and a tarball declare nothing: their users allow the camera, the
microphone or the position for all desktop applications at once, in the system's settings. The web build declares
nothing either: the browser asks at run time.

**(d) Fragments.** What the manifest cannot say goes in `platforms/<platform>/`, beside `project.pad`:

| File | Merged how |
|---|---|
| `platforms/ios/Info.plist`, `platforms/macos/Info.plist` | over the generated file: dictionaries key by key, recursively; any other value replaced |
| `platforms/ios/App.entitlements`, `platforms/macos/App.entitlements` | the same way |
| `platforms/ios/PrivacyInfo.xcprivacy` | copied |
| `platforms/android/AndroidManifest.xml` | the children of `<manifest>` and `<application>` are added; an element of the same name and `android:name` is merged attribute by attribute, the fragment's winning; `tools:node="remove"` removes the generated one |
| `platforms/android/res/…` | copied into the resources |
| `platforms/windows/app.manifest`, `platforms/windows/AppxManifest.xml` | the fragment's elements are added; an element of the same name and identity is replaced |
| `platforms/linux/app.desktop` | the keys of its `[Desktop Entry]` are merged, the fragment's winning |
| `platforms/linux/flatpak.yml` | its `finish-args` are added, its other keys merged |
| `platforms/<platform>/files/…` | copied as they are into the package |

Another file in `platforms/<platform>/` is `FLET4220`, with the names above; a fragment that is not a well-formed
plist, XML document, desktop entry or YAML document is `FLET4221`, at its line; a fragment value replacing one a
manifest line generates is the warning `FLET4222`, which names the line to use instead; a fragment that removes what a
capability needs (`tools:node="remove"` on `CAMERA` while `capability camera` is requested) is `FLET4223`. The
compiler reads the lines; `frog` reads the fragments, at `frog check` and `frog build`.

#### 15.4.10 Extensions, `@gpu` and lowering

- Extension lowering (§15.1) runs before selection, over every declaration of every file, whatever the platforms:
  extension code is checked for every targeted platform like the rest. A lowered declaration keeps the `@platform`
  and the file of the source it comes from.
- A lowering handler may read the platform names of the declaration it lowers (`FletLoweringContext.Platforms`) and
  may produce declarations that carry `@platform`; it never sees the compilation platform, so that the checked
  programs do not depend on the machine that compiles them. Handlers still cannot touch the type checker (§15.1):
  availability is the core's.
- `@gpu` (the `frog.gpu` extension) and `@platform` stack on one function in either order. A GPU function that exists
  on some platforms only carries `@platform` like any other; an extension that cannot lower a function for a
  platform reports its own diagnostic for the declarations covering it.
- The backends receive the selected program and know nothing of platforms; the native C backend's
  `FROGLET_PLATFORM_SYSTEM` is the compilation platform. A bytecode module records the platform it was selected for.

#### 15.4.11 The language server

- It analyzes the program of every targeted platform, as the compiler does, and reports each diagnostic once with
  the platforms it holds on. A file named for a platform (`camera.ios.flet`) is analyzed for the platforms it covers,
  through the language registry's variants (`froglet-ios`, …, as `froglet-web`).
- Hovering a declaration of a group says where it is available and which variant serves each targeted platform;
  above an abstract function, a code lens lists the targeted platforms with an implementation and those without.
- On `FLET4122` and `FLET4121` it offers three fixes: **Implement for linux** (adds `@platform(linux)` and the base's
  signature after the group's last variant, with a body that calls `panic("not implemented on linux")`),
  **Implement in a new file** (creates `camera.linux.flet` with the contract's exports and the same bodies), and
  **Remove linux from platforms** (edits `project.pad`). On `FLET4140` it adds the missing arm.
- It completes platform names in `@platform(…)`, in arms and in the `platforms` line, capability names, and each
  platform's keys; code for a platform that is not targeted is shown faded (`FLET4110`).

#### 15.4.12 Diagnostics

| Code | Severity | Meaning | Anchor |
|---|---|---|---|
| `FLET4101` | error | unknown platform name, or `tablet` (a form) where a platform is expected | the name |
| `FLET4102` | error | a second `platforms` line, or one without names | the word `platforms` |
| `FLET4103` | error | compiling for a platform the `platforms` line does not list | the word `platforms` |
| `FLET4110` | warning | code, a file or a settings line for a platform the project does not target: not checked, not compiled | the file's first character, the `@`, the arm's first name, the line's first word |
| `FLET4111` | warning | a platform name another name of the same list already covers | the name |
| `FLET4120` | error | a file of a module does not export the module's contract | the differing declaration's name, or the file's first character for a missing export |
| `FLET4121` | error | a module the program of a platform needs has no file for it | the module path of the include or import |
| `FLET4122` | error | an abstract function has no implementation for a targeted platform | the abstract function's name |
| `FLET4123` | error | a declaration, native module or member, or package used where it is not available | the use |
| `FLET4124` | error | two variants cover one platform equally precisely | the `@` of the later variant |
| `FLET4125` | error | a variant's signature differs from its group's | the variant's name |
| `FLET4126` | error | `@platform` where it cannot be, or twice on one declaration | the `@` |
| `FLET4127` | error | a module-scope abstract function with a body, or an abstract variant | the word `abstract` |
| `FLET4128` | error | two variants, or two files of a module, cover one platform and neither is more precise | the `@` of the later variant; the module path of the include or import |
| `FLET4140` | error | `when platform` misses a targeted platform | the word `when` |
| `FLET4141` | error | a platform covered by two arms | the later arm's name |
| `FLET4142` | warning | `_` covers no targeted platform | the `_` |
| `FLET4201` | error | unknown capability name | the name |
| `FLET4202` | error | a module standing for a device capability is used without its `capability` line | the module path of its first include or import, else its first use |
| `FLET4203` | warning | a device capability requested and used by no module | the name |
| `FLET4204` | error | a device capability without the reason a targeted platform shows | the name |
| `FLET4205` | error | a `std.permissions` argument that is not a literal requested device capability | the argument |
| `FLET4206` | error | a malformed `capability` line | the first wrong word |
| `FLET4207` | warning | a device capability a targeted platform's package format cannot declare | the name |
| `FLET4210` | error | unknown key in an `app` or platform line | the key |
| `FLET4211` | error | a value outside the key's table | the value's first word |
| `FLET4212` | error | a key set twice | the second line's key |
| `FLET4214` | error | a setting packaging needs is missing (`app id`; `windows publisher` for `msix`) | the `platforms` word, else the manifest's first character |
| `FLET4220` | error | an unknown file in `platforms/<platform>/` | the file's first character |
| `FLET4221` | error | a malformed fragment | the line of the fault |
| `FLET4222` | warning | a fragment replaces a value a manifest line generates | the fragment's value |
| `FLET4223` | error | a fragment removes what a requested capability needs | the fragment's element |

#### 15.4.13 Grammar

```ebnf
(* source; platformName is an IDENTIFIER the compiler checks against §15.4.1 *)
platformAnnotation = "@", "platform", "(", platformName, {",", platformName}, ")" ;
moduleAbstractFun  = "abstract", "fun", IDENTIFIER, [typeParameters], "(", [parameters], ")", [":", typeRef] ;
whenPlatform       = "when", "platform", "{", separators,
                     platformArm, {matchSeparator, platformArm}, [matchSeparator], "}" ;
platformArm        = (platformName, {",", platformName} | "_"), "=>", (block | expression) ;

(* project.pad, one declaration per line; WORD is a run of non-blanks or a double-quoted string *)
platformsLine      = "platforms", platformName, {platformName} ;
capabilityLine     = "capability", NAME, {WORD} ;
appLine            = "app", KEY, WORD, {WORD} ;
platformLine       = ("windows" | "macos" | "linux" | "android" | "ios"), KEY, WORD, {WORD} ;
```

`platforms`, `capability`, `app`, `windows`, `macos`, `linux`, `android` and `ios` become built-in manifest words:
no host may claim them (§15.1.1).

#### 15.4.14 Device components, platform packs and federated packages

> Stage: decided on 2026-12-03 (`docs/platforms/QUESTIONS.md` Q14 to Q20), not implemented. The design and the lots:
> `docs/PLATFORMS-DESIGN.md` §11 to §13.

**Device components come with Froglet.** The device's functions — `Camera`, `Location`, `Notifications`,
`FilePicker`, `Share`, `Biometrics`, and one for each capability of §15.4.8 — are components of Froglet's standard
component library: a program uses them by their name, in code or in a `.fletx` page
(`<Camera facing="back" onPhoto={save} />`), with nothing to install. How each system implements them — CameraX on
Android, AVFoundation on iOS and macOS, MediaCapture on Windows, the xdg portal and PipeWire on Linux, `getUserMedia` on
the web — is internal: per-platform files, the `apple` and `unix` families, or federated packages.

**Capabilities are deduced from use.** Each component's module names its capability (§15.4.7,
`FletModuleInfo.Capability`): using `Camera` asks for the line `capability camera "<reason>"` (`FLET4202`, whose message
is the line to write), and a line no use needs is the warning `FLET4203`. A third-party component (from frogpkg) is used
the same way, by its name; the editor or Studio writes its `dependency` line when it is inserted.

**Contracts and the most specific implementation.** Contracts live at three levels, and the most specific
implementation of a contract wins, as declarations and files do (§15.4.4, §15.4.5):

| Level | Holds | Implemented by |
|---|---|---|
| Froglet's standard library | the contracts every platform shares: the components of §15.4.8 | each platform pack |
| a family pack: `lily-mp-mobile`, `lily-mp-desktop`, `lily-mp-apple` | the contracts the family's systems share (`expect`, as Kotlin's `commonMain`): not everything, only what they all have | the family's system packs |
| a system pack: `lily-mp-windows`, `lily-mp-macos`, `lily-mp-linux`, `lily-mp-android`, `lily-mp-ios`, `lily-mp-web` | the implementations (`actual`) of every contract above it, and what only its system has, used from a `name.ios.flet` file or a `when platform` arm | — |

**A platform is added with its pack.** `frog add lily-mp-ios` adds `ios` to the `platforms` line and brings every iOS
implementation, the generator of its files (§15.4.9) and what LilyFrame's iOS host needs; `frog remove lily-mp-ios`
removes the line's name and the generated files. A system pack depends on its family packs at a compatible version,
which `frog.lock` fixes; packs follow the versions of LilyFrame and Froglet, and a pack too old for the compiler is
refused with that reason. Every compilation still checks every targeted platform: a targeted platform without its
pack, or a contract of a family pack that a targeted system pack does not implement, is an error that names the
contract and the pack to add (`frog add lily-mp-ios`). The `lily-mp-` prefix is reserved to the official packs on
frogpkg, as `lilyframe.` is.

**Federated packages (opt-in).** A third-party library may split across packages: an interface package declares the
contract — module-scope `abstract` functions —; implementation packages declare the interface they implement and for
which platforms or families; the interface package names a default implementation per platform, as Flutter's
`default_package`, so that one `dependency` brings the right implementations. `frog.lock` fixes one implementation per
platform, which the project may choose otherwise. Unlike Flutter, a targeted platform without an implementation is a
compilation error, as for per-platform files; an implementation package's capabilities stay under `frog.lock`'s
control. The default remains one package with its per-platform and per-family files (§15.4.4), checked for every
platform at every compilation.

#### 15.4.15 Kotlin and Swift through `extern`

> Stage: implemented on 2026-12-03 for the types below (`docs/platforms/QUESTIONS.md` Q21); byte buffers, opaque
> handles and callbacks are the next step. Verified on Linux: the generated JNI glue against a real JVM, and compiled
> for the four Android ABIs with the NDK; the Swift shims built with Swift 6.4 in both language modes and called from
> Froglet code. Not verified: UIKit and Xcode, the Kotlin check (the Kotlin compiler), ART and devices.

An implementation pack may hold Kotlin (or Java) for android and Swift for the apple systems, next to its Froglet and
its C. C and Rust are called directly through the C ABI (§14.6); Kotlin and Swift through an `extern` whose library
string names the language, and Froglet generates the glue, so that the pack's author writes no JNI and no C shim:

```flet
// haptics.android.flet: the static method vibrate of the Kotlin object dev.froglet.haptics.FrogletHaptics
extern "kotlin:dev.froglet.haptics.FrogletHaptics" fun kotlinVibrate(milliseconds: Int32): Bool as "vibrate"
export fun vibrate(milliseconds: Int32): Bool { return kotlinVibrate(milliseconds) }

// haptics.ios.flet: the static function vibrate(milliseconds:) of the Swift type FrogletHaptics
extern "swift:FrogletHaptics" fun swiftVibrate(milliseconds: Int32): Bool as "vibrate"
export fun vibrate(milliseconds: Int32): Bool { return swiftVibrate(milliseconds) }
```

- **The library string** is `kotlin:<class>` (a static method: `@JvmStatic` in an `object` or a companion, or a Java
  `static`) or `swift:<type>` (a `static func`, its parameters' names as argument labels). `as "<name>"` names the
  Kotlin method or Swift function when it differs from the Froglet name. No `native` line is needed and no library is
  linked: the glue is compiled into the program's library.
- **Where**: a Kotlin extern belongs to the android program, a Swift one to the macos and ios programs; elsewhere it is
  `FLET1859`, whose fix is `@platform(android)`, `@platform(apple)` or a per-platform file.
- **What crosses**, by value, for now: `Bool`, `Int32`, `Int64` (`Int`), `Float32`, `Float64` (`Float`) and `String`
  (non-null); anything else — a list, a record, a `Pointer`, `ref`, `String?`, a `free` clause — is `FLET1858`.
- **The glue** (`FletForeignBindings`; `frog build --lib` writes it under `bindings/` and compiles its C into the
  library): on android, `froglet_foreign_jni.c` caches the classes and method ids when the library is loaded
  (`JNI_OnLoad`, or `fletkt_bridge_init` from a host's own), attaches a thread the JVM does not know for the call and
  detaches it after, opens a local frame per call, converts strings itself (UTF-8, validated, to UTF-16 and back), and
  checks for a Java exception after every call. Two files compiled with the application fail its build where the glue
  would fail at load: `FrogletBindingsCheck.kt` when a Kotlin function does not have its extern's exact types, and
  `FrogletBindingsStaticCheck.java` when it is not a static method (`@JvmStatic` missing in an object), which Kotlin
  cannot tell. On the apple systems, `FrogletBindings.swift` holds one
  `@_cdecl` shim per function, which validates strings, binds the Swift function to a value of the extern's function
  type (`let function: (Int32) throws -> Bool = FrogletHaptics.vibrate(milliseconds:)`, so that another signature is
  the application's compile error) and catches thrown errors; the application's bridging header imports
  `froglet_foreign.h`.
- **Threads**: the glue calls the Kotlin or Swift function synchronously, on the thread that called Froglet. A Swift
  function may throw but is neither `async` nor isolated to an actor — `@MainActor` is a compile error in Swift 6 —:
  it reaches the main actor itself (`Task { @MainActor in … }`), as a Kotlin function posts to the main looper.
- **Errors**: a Java exception, a Swift error, a string that is not UTF-8, or a `null` where a `String` is declared, is
  the run-time error `FLET3106`, whose message names the function and what happened
  (`dev.froglet.haptics.FrogletHaptics.vibrate threw java.lang.SecurityException: …`).

**Java on the jvm target.** `extern "java:<class>"` calls a public static method of a Java class from the program's
own class files (Tools/FletJvm emits `invokestatic`), with no glue: `extern "java:java.lang.Math" fun max(a: Int,
b: Int): Int`. It belongs to the jvm program (`FLET1859` elsewhere, fixed by `@target(jvm)` or a file headed
`target jvm`). `as` may name the method and give its JVM descriptor, `as "abs(I)I"`, when the Java method's types
are narrower than Froglet's: `I`, `S` and `B` take an `Int` (narrowed at the call, widened back), `F` a `Float`;
without a descriptor the method is looked up with the descriptor of the extern's own types (`Int` is `J`, `Float`
is `D`, `String` is `Ljava/lang/String;`). A descriptor that does not parse or whose types do not fit the extern's
is `FLET1853`. Overloads of one Java name are one Froglet overload set, each with its descriptor. The types that
cross are the Kotlin and Swift ones above; a `free` clause is `FLET1858`. A module with Java externs is written to a
bytecode file (§15.5.1) with an optional section (`0x84`) listing each extern's class, method and descriptor; any
other extern is still `FLET6004`. The embedded engine and the native backends do not run a Java extern yet.

**`import java`.** With `interop java` in project.pad and as the file's header, `import java "java.lang.Math" as math`
generates the module `java.java.lang.Math`: every public static method of the class whose types cross, as Java
externs. Its interface comes from `java/<class>.fleti` in the project when present (`frog java stubs <class>`
writes it), otherwise from the JDK's `javap` (`JAVA_HOME`, then `PATH`; cached by JDK and class). Methods that would
differ only in numeric types (`FLET1442`) keep the name for the one with more `Int`s and take the differing types
as a suffix for the other (`abs(Float)` is `absFloat`). Only the jvm target runs Java, so a file that imports Java
without a `target jvm` header is `FLET4130` (§15.4.16); a class `javap` cannot read is `FLET1876`.

#### 15.4.16 Targets: `@target`, `when target` and file headers

> Stage: decided on 2026-12-13 (the user, in the Java thread); being implemented. Extends the target axis of the
> table at the top of §15.4 with `jvm` (Docs/froglet/java.md) and gives it the platform axis's machinery.

The target says which backend runs the program: `native` (the virtual machine, typed IL and C, what `frog run` and
`frog build --lib` produce), `web` (JavaScript), `jvm` (JVM class files, `frog build --java --engine jvm`). The
platform says which system it runs on. The two axes combine: the program is selected for one **(target, platform)
pair**.

| Target | Its platforms |
|---|---|
| `native` | `windows`, `macos`, `linux`, `android`, `ios` |
| `web` | `web` |
| `jvm` | `windows`, `macos`, `linux` |

`web` names both a target and its only platform, as before. `native` keeps its §15.4.1 meaning as a platform name
(every platform but web, on any target); as a target name, in `@target`, `when target`, `targets` and a `target`
header, it is the native backend only.

**Sets of pairs.** Every construct of §15.4 now stands for a set of pairs, and every rule of §15.4.3 to §15.4.6 holds
for those sets unchanged — the most precise covering declaration wins, two equally precise or incomparable ones are an
error, an abstract base needs an implementation for every targeted pair, arms never overlap:

- a platform name stands for its platforms on every target that has them (`android` is (native, android));
- a target name stands for that target on all its platforms (`jvm` is (jvm, windows), (jvm, macos), (jvm, linux));
- a declaration with both `@target(...)` and `@platform(...)` stands for their intersection, so
  `@target(native) @platform(android)` is (native, android) only, more precise than either annotation alone.

**The project's targets.**

```text
targets vm native jvm
platforms desktop
```

The project's existing `targets` setting (where it runs: `vm`, `il`, `native`, `web`) gains `jvm`. Listing it makes
the jvm pairs of the targeted platforms (§15.4.2) targeted: their programs are checked by every compilation, and an
abstract function needs an implementation for them. The native and web pairs keep their §15.4.2 meaning, whatever
the line says, so a project written before this section compiles as before. A compilation for the jvm
(`frog build --java --engine jvm`) checks the jvm pairs even when the line does not list `jvm`.

**`@target`.** Like `@platform` (§15.4.5): one or more target names, at module scope, before a function, an extern,
a variable or a type; it may come before or after `@platform`. Groups, bases, variants, `abstract fun` and one
signature per group are those of §15.4.5. An `abstract fun` is the way common code reaches target-specific code
("expect/actual"): it must be implemented for every targeted pair, and `FLET4122` names the missing ones
(`… has no implementation for jvm on linux`; for a whole target, `for jvm`).

```flet
export abstract fun httpGet(url: String): String

@target(jvm)
export fun httpGet(url: String): String { return javaHttp.get(url) }

@target(native)
export fun httpGet(url: String): String { return curl.get(url) }

@target(web)
export fun httpGet(url: String): String { return fetchText(url) }
```

**`when target`.** As `when platform` (§15.4.6), with target names in the arms:
`when target { jvm => … native, web => … }`. Every targeted target is covered once, or by `_`.

**File headers.** A file may start, before its first `include` or `import`, with a `target` line, a `platform`
line, or both:

```flet
target jvm
platform desktop

import java "java.net.http.HttpClient";
```

The file then belongs to the programs of those pairs only: it is the same as giving every module-scope declaration
of the file the corresponding annotations. A declaration's own `@target` or `@platform` narrows the file's, never
widens it (a wider one is `FLET4129`). There are no target file suffixes: `name.jvm.flet` is not a target file
(platform suffixes of §15.4.4 are unchanged). A header is never inferred: a file that imports a foreign language
whose code only one target can run (`import java …` without the JVM embedded in native builds) and has no `target`
header naming that target is `FLET4130`, whose fix adds the header. A file outside the targeted pairs is `FLET4110`,
as a platform file is.

**Diagnostics.** New codes: `FLET4129` (an annotation wider than the file's header), `FLET4130` (a foreign import
without the `target` header it needs), `FLET4131` (a `target` or `platform` header after a declaration, an `include`
or an `import`, or twice). A use of a declaration absent from a pair is `FLET4123` as before, whose message now names
the pair (`javaHttp is not available on native: it is declared for jvm (net.flet:3)`).

**Grammar.**

```ebnf
targetAnnotation = "@", "target", "(", targetName, {",", targetName}, ")" ;
whenTarget       = "when", "target", "{", separators, targetArm, {matchSeparator, targetArm}, [matchSeparator], "}" ;
targetArm        = (targetName, {",", targetName} | "_"), "=>", (block | expression) ;
fileHeader       = ["target", targetName, {",", targetName}, NEWLINE], ["platform", platformName, {",", platformName}, NEWLINE] ;
```

`targets` was already a built-in manifest word (§15.1); `jvm` is a new value of it.

#### 15.4.17 Project-defined platform, role and variant selection

In the self-hosted compiler, a project block using an imported platform catalogue, `platform`, `family`,
`variant`, `role`, `entrypoints`, `files`, `module`, `library`, `libraries` or `requireHeader` uses explicit file selection. The implicit
suffixes of $15.4.4 remain available for older manifests. Physical system names and compiler targets retain
their $15.4.1 and $15.4.16 meanings.

- `import std.platforms` makes the standard systems and families available. A selective import
  `import std.platforms.{desktop, mobile}` includes their members. A project may declare a logical platform
  with `platform counter extends android` or `platform panel { target = web }`, a group with
  `family kiosks = [counter, panel]`, and an independent edition with `variant dev`. Names must be unique.
  Parents must be concrete. Family membership and inheritance must be acyclic.
- A role identifies a program within the project. `role name` makes a concrete role available. A role family
  uses the same `family` syntax and can contain other role families. Mixing roles and platforms is invalid.
  No role or role annotation name is built in. `role name { annotation = true }` enables `@name` as a
  zero-argument shorthand for `@role(name)` in that project. A role is independent of capabilities.
- A syntax extension of category `modifier` with context `topLevel`, a single keyword and only
  `lowering.role` translates the prefix to `@role(name)` on a module declaration or import, including after
  `export`. It uses ordinary feature activation and role validation. An entry `"package:id"` in `extensions`
  reads the root `froglet-package.json` of the direct dependency with that id. Its descriptor id must match.
- One compiler pass selects one platform, at most one role and at most one variant using `--platform`,
  `--role` and `--variant`. No role or variant is active by default. A check can name a platform family to
  check each of its shipped members. The normal check without a platform also checks other shipped platforms.
  The chosen role and variant apply to each pass. A build or run names a concrete platform supported by its
  toolchain. A named file takes precedence over `entrypoints { name = "src/file.flet" }`, then startup.
  A file listed as an entry point is restricted to its listed roles, including when named explicitly.
- Selectors in file and library rules combine at most one name per axis with `+`, in any order. A file pattern
  has one `{module}` placeholder and a `.flet` or `.fletx` extension. Each module expands to its slash-separated
  path. A literal `module name { selector = "file.flet" }` replaces the patterns of that selector for that module.
  More axes take precedence. At equal length, prefer a role and then an edition. Where both rules name a role,
  prefer a narrower role group before comparing other axes. A concrete name beats an equivalent family.
  Ambiguous files give FLET4128. A module keeps its common public contract.
- Selected files have matching `platform`, `role` and/or `variant` headers before imports. `requireHeader = false`
  permits omission. A conflicting header gives FLET4129. A role-restricted file cannot be imported from a
  different role, even transitively. Role annotations on declarations and imports select them before name
  resolution. They can be combined with `@platform` and `@variant`. `when role` and `when variant` use the arm
  syntax of $15.4.6. A selection does not generate a network endpoint.
- Catalogue imports from local paths or direct dependencies read declarative `.pad` files. A selective import
  takes named definitions with their parents and members. A whole import also supplies library bindings.
  For `include ui;`, `library ui { mobile = [ui.touch] }` adds the named module's public exports on mobile systems.
  `libraries { mobile = [ui.touch] }` is the shorthand. All matching additions accumulate without duplicate
  modules. Duplicate public names are errors. A local list replaces the catalogue list for that library and selector.
  Ordinary package, availability and capability checks apply. See [the guide](Docs/froglet/platforms.md).


### 15.5 Bytecode Files and Mods

Code that nobody vouches for — a game's mods — reaches a host as bytecode in a file, never as source to compile or a
native binary. Docs/MODS.md is the reference for games and authors; this section states the rules.

#### 15.5.1 The bytecode file

A `.fletbc` file is a `BytecodeModule` in a stable, versioned layout (`FletBytecodeFile`): the magic `FLBC`, a major
and a minor format version, flags, then tagged sections (strings, sources, natives, constants, code, globals,
functions, classes, enums, records, events; debug information as an optional section). Opcodes, value kinds, length
units and other enumerations are written with frozen tags, independent of the compiler's enum order. A tag with bit
`0x80` is optional: a reader skips one it does not know and refuses an unknown required one. A reader refuses a major
version it does not read (`FLET6002`) and reads a later minor one. Format 1.2 adds the optional section `0x83`, each
function's declared local types (`FletFunction.LocalTypeNames`: a typed parameter, `this`, a typed variable, a
const), which a stripped file keeps and FletVm's reader reads; a file of format 1.1 reads without them.

Natives are written by qualified name and bound to the reading host's functions when read (`FLET6003` for a name the
host lacks or of another kind), so a file does not depend on module registration order. A reader checks every count
against the bytes left, accepts canonical LEB128 integers and strict UTF-8 only, and checks every index and span
(`FLET6001`). A module with an `extern` function cannot be written (`FLET6004`), unless every one is a Java extern
(§15.4.15, section `0x84`). A stripped file has no sources,
spans or debug information. Writing the same module twice gives the same bytes.

#### 15.5.2 The verifier

Before a host runs bytecode it did not compile, `FletBytecodeVerifier` checks it, region by region (the module
initializer, then each function up to the next entry point):

- the tables are consistent (`FLET6010`): ids, ascending entry points inside the code, locals, captures, classes,
  methods (an instance method's function takes `this` besides the method's parameters), constants of compiler kinds;
- the code is well formed (`FLET6011`): one stack depth per instruction along every path, never below the frame, at
  most 65,536; jumps and catch handlers (entered at the try's depth plus one) inside their region; no fall-through
  past the end; `Halt` only as the initializer's last instruction; `Return`, locals and upvalues only in functions;
  argument counts that match the callee or the native; valid closure captures and collection, error and future
  operands; unreachable instructions checked as well;
- imports are limited (`FLET6012`): every native's module is in the caller's allowed list, and a module that stands
  for a capability (§15.4.8) is refused whatever the list.

A module the verifier accepts never makes the VM read outside its stack, its frames or its code.

#### 15.5.3 Mods

A mod is a `.fletmod` archive: `manifest.json`, `code.fletbc`, files under `assets/` and an optional Ed25519
`signature.json` over `fletmod-sig-v1`, the mod's name, version and the manifest's SHA-256 digest. It carries no
native code: entries are refused by extension and by magic bytes (`FLET6022`). Its rights are the game modules it
calls; `std` is implicit, and no capability is ever a right.

A game states its policy in its manifest with a `mods` block (`game`, `api`, `allow`, `signatures`, `trust`,
`server`, `client`, `fallback`, and the limits `archive`, `unpacked`, `files`, `code`, `instructions`, `time`,
`memory`, `batch`; a legacy `froglet.fletproj` writes them as `mods` lines, the runners under `run`, the limits under
`limit`; each setting said once; `FLET6020`), defaulting to the standard library only, optional signatures, the VM,
and bounded sizes and instruction budget. A mod's own manifest names its game in a `mod` block (`game`, `versions`,
`api`, `assets`). Loading checks, in order: the archive's size, entries and names (`FLET6021`), native files, the manifest
(`FLET6025`, strict and canonical), each file's digest (`FLET6023`), the signature (`FLET6024`), the game and its API
version (`FLET6026`), the bytecode against the game's host, the declared rights against the code and the policy
(`FLET6027`), and the verifier. `frog build --mod` builds a mod against the description a game exports
(`FrogModApi`), whose stub functions fail with `FLET6028` outside the game.

A mod runs on the runner the game's policy names for its server and its clients: the VM within an
instruction budget, or native code that the game compiles from the verified bytecode through the C backend, without
floating-point contraction, cached by the mod's digest, the compiler's version, the target and the flags, and ended
past a time limit (`FLET6030`). A mod the asked runner cannot take runs on the VM, or is refused with `fallback = none`
(`FLET6029`). Every runner gives the VM's output and error codes. A native mod's process is confined before the
mod's first instruction, within the policy's memory limit: on Linux it confines itself (Landlock, then a seccomp
filter that leaves only a computation's system calls), on Windows the runner starts it in an AppContainer with no
capability and a job of one process, on macOS it enters the pure-computation sandbox. A process that cannot be
confined runs nothing (`FLET6031`). Docs/MODS.md, "Confinement of native mods", gives the details.

A native mod reaches the game's functions through its process's pipes: a host function the C backend has no C
implementation of is called by name when its arguments and result are null, Bool, Int, Float or String, and the
game runs the calls in order. Calls that return nothing go in batches (`batch`, 256 by default); a
failing call stops the mod with the game's error, and the calls queued after it are not run. A mod that exchanges
other values with the game runs on the VM.

#### 15.5.4 Precompiled packages

A library package can ship without its sources. `FletPackageBuild` compiles every module of the package into one
stripped bytecode module, `<short name>.fletbc`, and writes a header for each public module (§15.1.2; every module
without an `api` block): the module's imports of the standard library and of the package's public modules, and its
exported declarations that are not `internal`, with their doc comments, where each function, method and constructor
body is a stub that throws `FLET1753`. The file carries the package's exports in the optional section `0x82`: the
package's name, its public modules, the id of each function they declare, under its module, and the names of the
types they declare. It stays a format 1 file, which a reader that does not know the section reads as before.

A precompiled package installs like any other, with its headers where its modules' sources would be and its bytecode
beside its manifest. A program compiles against the headers; then, before any backend sees the program, the compiler
links the package's bytecode in: the package's tables follow the program's, the package's module initializer runs
first, and every reference of the program to a function, class, interface, enum, record or static field of a header
goes to the package's own, so a program's class can extend the package's classes and implement its interfaces. A
header function the exports do not have, a type of the program with the name of a type of the package, and bytecode
that cannot be read are `FLET1755`. The VM, the IL tier, the C backend, the web build and Tools/FletVm run the linked
program as they run one compiled from the sources. A precompiled package depends on the standard library only, and
has no `extern` function and no event handler (`FLET1754`).

## 16. Indicative Grammar

```ebnf
program         = separators, { declaration, separators } ;
declaration     = importDecl | includeDecl | excludeDecl | exportDecl | classDecl | structDecl | recordDecl |
                  enumDecl | newtypeDecl | variableDecl | functionDecl | externDecl | statement ;

importDecl      = "import", modulePath, ".", importSelection ;
includeDecl     = "include", modulePath, ["as", IDENTIFIER] ;
excludeDecl     = "exclude", modulePath ;
modulePath      = IDENTIFIER, {".", IDENTIFIER} ;
importSelection = IDENTIFIER | "*" | "{", IDENTIFIER, {",", IDENTIFIER}, "}" ;
exportDecl      = "export", (functionDecl | externDecl | classDecl | structDecl | recordDecl | enumDecl |
                  newtypeDecl | variableDecl | moduleAbstractFun) ;   (* moduleAbstractFun, @platform and
                  when platform: §15.4.13 *)
classDecl       = ["abstract"], "class", IDENTIFIER,
                  ["extends", typeRef], [":", typeRef, {",", typeRef}], "{", separators,
                  {classMember, separators}, "}" ;
structDecl      = "struct", IDENTIFIER, [":", typeRef, {",", typeRef}], "{", separators,
                  {classMember, separators}, "}" ;
recordDecl      = "record", IDENTIFIER, [typeParameters], "{", separators,
                  [recordField, {("," | NEWLINE | ";"), separators, recordField}], [separators], "}" ;
recordField     = IDENTIFIER, ":", typeRef ;
enumDecl        = "enum", IDENTIFIER, [typeParameters], "{", separators,
                  [enumVariant, {("," | NEWLINE | ";"), separators, enumVariant}], [separators], "}" ;
enumVariant     = IDENTIFIER, ["(", [typeRef, {",", typeRef}], ")"] ;
typeParameters  = "<", IDENTIFIER, {",", IDENTIFIER}, ">" ;
newtypeDecl     = "type", IDENTIFIER, "=", typeRef ;
classMember     = {"private" | "readonly" | "static"}, variableDecl |
                  constructorDecl | {"abstract" | "override" | "static"}, functionDecl ;
constructorDecl = "init", [IDENTIFIER], "(", [parameters], ")", block ;   (* named: see §10 *)

variableDecl    = referenceVariableDecl | inferredVariableDecl | typeFirstVariableDecl ;
referenceVariableDecl
                = "ref", ["var"], (IDENTIFIER, [":", typeRef] | typeRef, IDENTIFIER),
                  "=", expression ;
inferredVariableDecl
                = ("var" | "const"), IDENTIFIER,
                  [":", typeRef], "=", expression ;
typeFirstVariableDecl
                = [("var" | "const")], typeRef, IDENTIFIER,
                  "=", expression ;
functionDecl    = ["async"], "fun", IDENTIFIER, [typeParameters], "(", [parameters], ")",
                  [":", typeRef], block ;       (* async is contextual; see §10.1 *)
externDecl      = "extern", STRING, (externFun | "{", {externMember}, "}") ;   (* module scope only; §14.6 *)
externFun       = "fun", IDENTIFIER, "(", [parameters], ")", [":", typeRef], ["as", STRING],
                  ["free", STRING] ;
externMember    = ["export"], (externFun | "handle", IDENTIFIER, "close", IDENTIFIER
                  | "const", IDENTIFIER, ":", typeRef, "=", ["-"], (INTEGER | FLOAT) | STRING
                  | "true" | "false") ;
parameters      = parameter, {",", parameter} ;
parameter       = ["ref"], IDENTIFIER, [":", typeRef], ["=", expression] ;
typeRef         = IDENTIFIER, ["<", typeRef, {",", typeRef}, ">"], ["?"]
                | "fun", "(", [typeRef, {",", typeRef}], ")", ":", typeRef ;

statement       = block
                | ifStatement
                | whileStatement
                | forStatement
                | eventStatement
                | matchStatement
                | returnStatement
                | breakStatement
                | continueStatement
                | deferStatement
                | expression ;

block           = "{", separators, {declaration, separators}, "}" ;
ifStatement     = "if", "(", expression, ")", block,
                  ["else", (ifStatement | block)] ;
whileStatement  = "while", "(", expression, ")", block ;
forStatement    = "for", ["await"], "(", IDENTIFIER, "in", forValue, ")", block ;
forValue        = expression, ["..", expression, ["step", expression]] ;
eventStatement  = "on", eventPath, ["(", [eventParameters], ")"],
                  ["when", expression], ["async"], block ;
eventPath       = IDENTIFIER, {".", IDENTIFIER} ;
eventParameters = IDENTIFIER, {",", IDENTIFIER} ;
matchStatement  = "match", "(", expression, ")", "{", separators,
                  matchStatementArm, {matchSeparator, matchStatementArm}, [matchSeparator], "}" ;
matchStatementArm = matchPattern, "=>", (block | expression) ;
matchExpression = "match", "(", expression, ")", "{", separators,
                  matchValueArm, {matchSeparator, matchValueArm}, [matchSeparator], "}" ;
matchValueArm   = matchPattern, "=>", expression ;
matchPattern    = ["+" | "-"], (INTEGER | FLOAT) | STRING | "true" | "false" | "null"
                | enumVariantPattern | recordPattern | typePattern | "_" ;
typePattern     = typeRef, IDENTIFIER ;                  (* IDENTIFIER may be "_"; typeRef without "?" *)
recordPattern   = IDENTIFIER, [".", IDENTIFIER], "{", separators,
                  [fieldPattern, {",", separators, fieldPattern}], [separators], "}" ;
fieldPattern    = IDENTIFIER, [":", matchPattern] ;
enumVariantPattern = qualifiedVariant | contextualVariant | unqualifiedVariant ;
qualifiedVariant = IDENTIFIER, ".", IDENTIFIER, [enumPayload] ;
contextualVariant = ".", IDENTIFIER, [enumPayload] ;
unqualifiedVariant = IDENTIFIER, [enumPayload] ;
enumPayload     = "(", [matchPattern, {",", matchPattern}], ")" ;
matchSeparator  = ",", separators | (NEWLINE | ";"), separators ;
returnStatement = "return", [expression] ;
breakStatement  = "break" ;
continueStatement = "continue" ;
deferStatement  = "defer", (block | expression) ;

expression      = assignment ;
assignment      = nullCoalesce,
                  [("=" | "+=" | "-=" | "*=" | "/=" | "%="), assignment] ;
nullCoalesce    = logicalOr, {"??", logicalOr} ;
logicalOr       = logicalAnd, {"||", logicalAnd} ;
logicalAnd      = equality, {"&&", equality} ;
equality        = comparison, {("==" | "!="), comparison} ;
comparison      = range, {("<" | "<=" | ">" | ">="), range} ;
range           = additive, ["..", additive] ;
additive        = multiplicative, {("+" | "-"), multiplicative} ;
multiplicative  = cast, {("*" | "/" | "%"), cast} ;
cast            = unary, {("as" | "as?"), lineBreaks, typeRef} ;
unary           = [("!" | "+" | "-")], unary | awaitExpr | postfix ;
awaitExpr       = "await", (awaitExpr | postfix), {"?" | call | memberAccess | indexAccess} ;
                  (* the operand stops before a trailing "?", which applies to the awaited value *)
postfix         = primary, {call | memberAccess | indexAccess | sliceAccess | recordWith} ;
recordWith      = "with", "{", separators,
                  [recordUpdate, {matchSeparator, recordUpdate}, [matchSeparator]], "}" ;
recordUpdate    = IDENTIFIER, ":", expression ;
call            = "(", lineBreaks, [arguments, lineBreaks], ")", [childBlock] ;
childBlock      = "{", separators, {childItem, separators}, "}" ;
childItem       = expression | initializedLocal | childIf | childFor ;
initializedLocal = ("var" | "const"), IDENTIFIER, [":", typeRef], "=", expression ;
childIf         = "if", "(", expression, ")", childBlock,
                  ["else", (childIf | childBlock)] ;
childFor        = "for", "(", IDENTIFIER, "in", forValue, ")", childBlock ;
arguments       = argument, {lineBreaks, ",", lineBreaks, argument} ;
argument        = [IDENTIFIER, ":"], ["ref"], expression ;
memberAccess    = ".", IDENTIFIER ;
indexAccess     = "[", expression, "]" ;
sliceAccess     = "[", [expression], ":", [expression], [":", [expression]], "]" ;

primary         = literal
                | IDENTIFIER
                | ifExpression
                | matchExpression
                | listLiteral
                | mapLiteral
                | anonymousFunction
                | "(", expression, ")" ;
ifExpression    = "if", lineBreaks, "(", lineBreaks, expression, lineBreaks, ")",
                  lineBreaks, expression, lineBreaks, "else", lineBreaks, expression ;
lineBreaks      = {NEWLINE} ;
anonymousFunction = ["async"], "fun", "(", [parameters], ")", [":", typeRef], (block | "=>", expression) ;
listLiteral     = "[", [expression, {",", expression}], "]" ;
mapLiteral      = "{", [mapEntry, {",", mapEntry}], "}" ;
mapEntry        = mapKey, ":", expression ;
mapKey          = IDENTIFIER | expression ;
stringLiteral   = '"', {stringCharacter | escapeSequence | interpolation}, '"' ;
stringCharacter = ? any non-quote, non-backslash, non-line-break character except `$` before `{` ? ;
escapeSequence  = "\n" | "\r" | "\t" | "\"" | "\\" | "\$" ;
interpolation   = "${", expression, "}" ;
literal         = INTEGER | FLOAT | UNIT_NUMBER | stringLiteral | "true" | "false" | "null" ;
UNIT_NUMBER     = (INTEGER | FLOAT), UNIT_SUFFIX ;
UNIT_SUFFIX     = "px" | "em" | "rem" | "vw" | "vh" | "%" | "fr"
                | "ms" | "s" | "min" | "deg" | "rad" | "turn" ;
separators      = {NEWLINE | ";"} ;
```

The optional `childBlock` attaches only when its opening brace is on the same physical line as the call's closing
parenthesis and the call is not in a statement header. Separators between child items follow ordinary block rules.
An expression beginning with a map literal in statement position must be parenthesized to distinguish it from a block.

`match` is contextual and recognized only when the first arm starts with a literal, enum/Result variant, or `_`
followed by `=>`; this keeps existing `match(...) { children }` calls intact. At statement start, match arms may contain
blocks; in a value context they contain expressions only. Enum and `Ok`/`Err` patterns, including payload binding, and
postfix `?` are implemented. Record values can be carried as enum or Result payloads and matched with record patterns;
a first arm that is a record pattern followed by `=>` also starts a `match`. `record` is contextual: it starts a declaration only when followed by a type name and `{`.
`with` is contextual as a postfix copy-update before `{`, so both words remain usable as identifiers elsewhere. `type` is
contextual too: it starts a newtype declaration only at statement start when followed by a name and `=`, so
`var type = 1`, `type = 2` and a parameter named `type` keep their meaning; as a consequence a type literally named
`type` can no longer start a type-first variable declaration.

At statement start, a brace after the `if` header gives `ifStatement` priority over an expression statement.
Line breaks may follow the operator of every binary rule above. Within an `ifExpression` clause, a line break after a
unary or assignment operator also continues that clause.

`UNIT_NUMBER` is a single lexer token. A leading `-` remains a unary operator, so `-3s` parses as negation of the
unit literal `3s`. The `%` suffix uses the lookahead rule in §4; when it does not qualify as a suffix, `%` is the
multiplicative modulo operator. Unit literals are recognized only in this numeric-token position and never by
postfix identifier parsing.

### 16.1 Struct and Static Semantics

`struct` uses value-copy semantics at declarations, assignments, non-`ref` arguments and returns, object fields,
and collection storage. A `ref` boundary aliases the original storage instead. Struct equality, hashing, and display
are structural by default; explicit value hooks replace those defaults. Structs may implement interfaces but may
not use `abstract` or `extends`.

`static` fields and methods belong to a class or struct and are accessed as `Type.member`. Static storage is scoped
to one Froglet runtime, not process-global C# state. Static methods have no `this`, are not inherited, and cannot be
abstract or override an instance method. VM and dynamic IL execution follow the same rules.

### 16.2 Immutable Record Values

User-defined records are immutable value types with required, explicitly typed fields; a record may be generic (§16.4).
A record body contains
only field declarations; it has no constructor body, methods, inheritance, field defaults, or setters. Construction uses
every field exactly once with named values. Field names and value types are checked at compile time, and annotated or
dynamic boundaries check the runtime record type and field values:

```flet
record Person { name: String, age: Int }
Person ada = Person(name: "Ada", age: 37);
var older = ada with { age: 38 };
```

A local can be reassigned, but a field cannot be assigned or passed by `ref`. `with { field: value }` returns a fresh
record value, including for an empty update. Unknown or repeated field names and incompatible values are compile errors;
the source value is unchanged. Record type identity is nominal: a module alias refers to the same declaration, while two
same-named records from different modules or independently compiled modules remain distinct. A record keeps that
identity in a module that never imports it: a value can reach such a module through a signature (a callback parameter,
an enum payload, a return type, an event contract), and its fields can be read and its value passed on there. That
module has no name of its own for the record, so diagnostics name it by its signature name, the record, the keyword
`in` and its module's file name (`Cannot assign a value of type 'Plain.in.lib3' to variable 'mine' of type 'Plain'`
when the entry declares a `Plain` of its own). `in` is a keyword, so no program can write that name; importing the
record stays the only way to name it. The opaque VM identity is
scoped to one compiled module instance; Froglet exposes no bytecode serialization ABI for persisting it. Equality and
hashing compare that record identity and field values structurally. Equality and hashing traverse nested record/enum values
iteratively, following record fields and enum payloads only: `List`, `Map` and class instances held in a record field
keep reference identity, so a record reachable from its own list is not a structural cycle and still hashes. No
structural cycle is therefore constructible today; if a future internal producer creates one, cyclic structural roots
compare only by identity, so that `Equals` still implies an equal hash. That non-traversal is a rule of the memory
model, not an accident of this implementation: see §2.7.1 for what depends on it. Display uses `RecordName(value, ...)` in
declaration-field order and has a per-render budget of 16,384 characters, 4,096 values, and
256 nested levels; it emits `<output-limit>` when any budget is exhausted. This also makes record values suitable as map
keys.

Froglet `toString` hooks execute user code during display; the renderer carries its budget through synchronous, reentrant
Froglet calls and bounds the returned text, but it is not a sandbox and cannot bound arbitrary native callback work or
allocations performed before that callback returns. Equality/hash hooks reached through mutable object references can
also execute user code and must not recursively compare or hash cyclic object graphs; such hooks are not sandboxed.

Record immutability is shallow. Record fields cannot be rebound, and nested `struct` values retain their value-copy
boundaries when records are built or read. Reference-like field values such as `List`, `Map`, Froglet class objects, and
native objects are shared, not recursively frozen or cloned; mutating a referenced collection/object is still observable
through every record that holds it. Typed IL lowers every record construct: construction, copy, field access and
copy-with updates as dynamic values, applying the same field assignability rule as the VM, and a record type appearing
in a function signature, an object field type, a type test or an object method signature. Record identity is nominal and
belongs to one compiled module, and no IL type can carry it, so typed IL checks it at runtime from the module's own
definition table: the argument contract of a parameter and the return contract of a function are checked in the
generated method, where the VM checks them on entering and leaving a call frame. Both backends therefore refuse the same
program with `FLET2005` on an argument, a field or a type check, and with `FLET2006` on a return value.
`FLETIL1406` (`RecordUnsupported`) is retained as a reserved code and is no longer produced.

### 16.3 Unit Values

`Duration`, `Angle`, `Length`, and `LengthUnit` are built-in static types. `ms`, `s`, and `min` literals normalize to
seconds; `deg`, `rad`, and `turn` literals normalize to radians. `px`, `em`, `rem`, `vw`, `vh`, `%`, and `fr` remain
in their written Length unit. Duration and Angle values are represented by Float at runtime but do not statically
assign to Float, Number, or one another. Because they are erased, runtime `typeOf` reports `Float` and a gradual `Any`
boundary cannot distinguish Duration from Angle; annotated source expressions remain statically checked. Length is stored
as the inline value `Length { value: Float, unit: LengthUnit }`; `length.value` and `length.unit` expose those fields.

`+` and `-` accept two values of the same dimensional type; for Length their units must also agree. `*` accepts one
scalar and one dimensional value, while `/` accepts a dimensional left operand and scalar right operand. Unit-aware
operations preserve the dimension and Length unit. No relative-unit conversion is attempted without viewport, font, or
container context. Statically known mismatches use `FLET1246`/`FLET1247`; when a mutable or dynamic Length's unit is
unknown, the VM checks it at runtime and reports `FLET2001` on a mismatch. Typed IL lowers Length and LengthUnit
constants as dynamic values and reuses the same unit rules, so a function that only uses dimensional values no longer
falls back to the VM; `.value` and `.unit` resolve on both backends. `FLETIL1404` is retained as a reserved code and is
no longer produced.

### 16.4 Simple Generics

Module-level functions, records and enums may declare type parameters after their name; there are no constraints,
bounds, variance annotations or traits:

```flet
fun first<T>(items: List<T>): T? {
    if (items.length == 0) {
        return null;
    }
    return items[0];
}
record Pair<A, B> { first: A, second: B }
enum Tree<T> { Leaf(T), Node(Tree<T>, Tree<T>), Empty }

Int? head = first([3, 4, 5]);
var pair = Pair(first: 1, second: "one");      // Pair<Int, String>
Tree<Int> tree = Tree.Node(Tree.Leaf(1), Tree.Empty);
```

**Declarations.** A parameter name must be unique in its list and cannot be the name of an existing type (`FLET1277`).
Methods, local functions, lambdas and classes cannot declare type parameters (`FLET1277`); a closure created inside a
generic function may mention the enclosing function's parameters. Inside the declaration a type parameter is an opaque
type: a value of type `T` can be stored, passed, returned, compared with `==`, converted with `str`, and assigned to
`T?` or `Any`, but no member, operator or other type accepts it, and nothing but `T` (or `Never`, or a dynamic `Any`)
is assignable to it. A generic record or enum named in a type must be given exactly its declared number of type
arguments, and a type parameter takes none (`FLET1278`).

**Instantiation.** A call, construction or variant value is instantiated by inference. The arguments of a call — the
field values of a record construction, the payload of an enum variant — are lined up against the declared types; each
parameter takes the widest type observed in its positions (an observation another is assignable to is absorbed, and
incompatible observations keep the first, so the argument check then reports the other one with `FLET1216`, `FLET1275`
or `FLET1215`). A parameter that no argument determines takes its type from the expected type when the context supplies
one (a typed declaration, a parameter, a return, a record field), and otherwise `Any` for a function and `Never` for a
record or enum: `var t: Tree<Int> = Tree.Empty` and `return Tree.Empty;` therefore both check. Type arguments can also
be written: `first<Float>([1.5])`, `Pair<Int, String>(first: 1, second: "one")`; a wrong count reports `FLET1278`.
Generic enums take their arguments from the payload or the context only.

**Variance.** Records and enums are immutable, so every generic record or enum is covariant in each argument:
`Tree<Int>` is assignable to `Tree<Number>` and `Pair<Int, String>` to `Pair<Number, String?>`, never the reverse.
`List<T>` and `Map<K, V>` stay invariant, as do the other mutable collections (`Set`, `Deque`, `PriorityQueue`,
`SortedSet`, `SortedMap`); `PersistentList<T>` and `PersistentMap<K, V>` are covariant in their elements and values
(§8). `if` and `match` arms of two instances of one generic record or enum, or of one persistent collection, join
argument by argument; two different instantiations of a mutable collection do not join.

**Erasure.** Generics exist only in the checker. In every runtime contract — a parameter or return check, a record field,
an enum payload, a local's declared type — a type parameter becomes `Any?`, a generic record or enum keeps only its
nominal identity, `List` and `Map` mentioning a parameter keep only their kind, `Optional<T>` becomes `Any?`, and a
function type mentioning a parameter becomes `Any` (a function value's signature is compared exactly at runtime, which
an erased signature could not satisfy). Both backends read the same erased contracts, so the VM and typed IL check the
same things; type arguments themselves are never checked at runtime, so a dynamic value reaching `Box<Int>` is only
checked to be a `Box`, and the first typed boundary its fields reach checks their values. Because arguments do not
exist at runtime, a runtime type test cannot name a generic instance or a type parameter (`is Box<Int>`, `is T`:
`FLET1279`), and a generic function cannot be used as a function value (`FLET1279`): call it, or wrap the call in a
non-generic function. Generic functions, records and enums travel through `export`, `import` and `include` like their
non-generic forms. Typed IL lowers generic functions with their erased signatures; the native C backend refuses them
with a `FLETC15xx` reason, since a type parameter is a dynamic value it does not represent.

### 16.5 Newtypes

`type UserId = Int` declares a nominal type distinct from its underlying type. A value is built with `UserId(x)`, which
checks `x` against the underlying type (one positional argument), and read with `.value`, its only member:

```flet
type UserId = Int
type OrderId = Int

fun next(id: UserId): UserId { return UserId(id.value + 1); }
UserId first = UserId(41);
Int raw = first.value;
```

`UserId` is assignable only to `UserId`, `UserId?` and `Any`; nothing but a `UserId` (or `Never`, or a dynamic `Any`) is
assignable to it, so `UserId id = 5`, `Int raw = id`, passing a `UserId` where an `OrderId` or an `Int` is expected, and
`UserId(1) + UserId(2)` are all compile errors (`FLET1215`, `FLET1216`, `FLET1224`). The underlying type may be any
non-nullable type, including another newtype, a collection or a record; write `UserId?` where absence is allowed. A
newtype takes no type arguments (`FLET1225`). It is declared at module scope, can be exported and imported like a
record, and is immutable: `id.value = 2` is refused. `FLET1288` reports a nullable, `Null`, `Void` or `Never`
underlying type, a newtype defined in terms of itself, a built-in or already declared name, a declaration inside a
function, a construction with other than one argument, and a member other than `value`.

The representation is erased, as `Duration`'s is: at runtime a `UserId` is its `Int`, so building and reading one emit
no instruction of their own, every runtime contract naming `UserId` checks `Int`, and `str`, display, equality, hashing
and `typeOf` see the underlying value — a dynamic `Any` reaching a `UserId` parameter is checked exactly as it would be
against an `Int` one. Because nothing distinguishes a newtype at runtime, `is UserId` cannot be written (`FLET1279`).
Both backends execute the same erased bytecode; a native C kernel over a newtype of a scalar is the kernel over that
scalar.

## 17. Out of Scope for Froglet 0.1

- downloadable packages, version resolution, and re-exports;
- coroutines beyond `async`/`await` (§10.1): `task`, `after`, `every` and `wait` remain reserved, and async code
  runs on the VM only (typed IL `FLETIL1407`, native C `FLETC15xx`);
- generators and `yield` (iterator chains, §8.1, are fused at compile time and need neither);
- operator overloading;
- macros and metaprogramming;
- arbitrary C# reflection access;
- complete IL/AOT coverage for dynamic language features;
- script-controlled parallelism beyond std.workers (§10.6): shared mutable memory, locks and virtual threads;
- Python syntax compatibility.

## 18. MVP Acceptance Criteria

Froglet 0.1 is functional when it can:

1. analyze `.flet` and produce localized diagnostics;
2. compile and execute variables, expressions, blocks, conditions, and loops;
3. declare and call functions with closures;
4. manipulate strings, lists, and maps;
5. propagate and handle `Result`;
6. guarantee cleanup with `defer`;
7. create a window, sprite, and text through FrogEngine bindings;
8. register `on window.update(dt)` and invoke it from `ScriptWindow.OnUpdate`;
9. stop a failing callback without repeating its error;
10. load precompiled `.fbc` without parsing its original source;
11. run the moving-square example without Python;
12. measure compilation time, VM time, and native binding time separately;
13. register an `IFletModule` from an external project;
14. resolve native calls before execution and diagnose missing modules;
15. reject non-real-time bindings from real-time callbacks;
16. stop an instruction-budget overrun without blocking the host;
17. execute warmed-up numeric and local VM operations without allocation;
18. fill reusable buffers without allocating a list per frame;
19. link private-by-default source modules and preserve diagnostics for every imported file.

## 19. Open Questions for Froglet 0.2

- records semantics;
- exported variables and module initialization order;
- dedicated immutable-record syntax;
- deep immutability of constants;
- hot reload behavior for existing functions and objects;
- thresholds and platforms for optional hot-function IL compilation.
