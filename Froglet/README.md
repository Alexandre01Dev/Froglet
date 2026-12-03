# Froglet Reference Implementation

Froglet is FrogEngine's lightweight game scripting language. Source files use the `.flet` extension and compile to
portable Froglet bytecode executed by a virtual machine written entirely in C#.

The `Froglet` project has no dependency on `Core`. FrogEngine and external libraries extend the language by
registering `IFletModule` implementations with `FletHostBuilder`.

`frog` is the one command-line tool: it creates, runs, checks and tests projects and manages packages. The first five
minutes are in [Running Froglet with `frog`](#running-froglet-with-frog).

## Implementation Status

- [x] Parser, AST, bytecode compiler, VM, and the documented core language surface are implemented.
- [x] Dynamic IL executes whole modules with broad VM/IL parity coverage.
- [x] Projects, imports/includes, events, feature activation, native descriptors, and generated `.fleti` contracts
  are implemented.
- [ ] Persistent AOT, packages, executable plugins, syntax-extension lowering, shared LSP, and ECS sugar are complete.

See `../FROGLET_DELIVERED_FEATURES.md` for the checked delivered inventory and
`../FROGLET_IMPLEMENTATION_ROADMAP.md` for ordered remaining work. A checked language feature may still require the
future AOT parity milestone before the corresponding roadmap phase is complete.

## Implemented Language Subset

- integer, floating-point, string, Boolean, and `null` runtime values;
- `var`, `const`, assignment and compound assignment on variables, fields, properties, and indexed values;
- arithmetic, comparison, equality, and short-circuit logical operators;
- `if`, `else`, `else if`, `while`, and allocation-free `for`/`in` collection iteration;
- top-level functions with positional and `ref` parameters, optional parameter and return types, and `return`;
- forward calls, recursion, mutual recursion, local slots, and implicit `null` returns;
- source modules with private-by-default functions, `export fun`, and dotted imports;
- single, grouped, and wildcard imports for source and C# native functions;
- entry-module classes, interfaces, structs, inheritance, static members, and typed object contracts;
- typed `event` contracts, `on` handlers, and synchronous `emit` dispatch;
- native event contracts supplied by modules, including Core-owned `game.start`, `game.update`, and
  `game.fixedUpdate`;
- direct calls to pre-registered C# native functions;
- immutable String values with properties and methods;
- mutable `List` and insertion-ordered `Map` values with indexing and member operations;
- opaque native objects with property reads and method calls;
- transitive rejection of non-real-time native calls from update callbacks;
- structured compile-time diagnostics and source-mapped runtime errors;
- compile-time named arguments and constant defaults on Froglet functions, methods, and constructors;
- value-producing `if ... else` expressions and same-line child-builder blocks;
- `${...}` string interpolation with left-to-right evaluation;
- dimensioned literals for Length, Duration, and Angle, with unit-aware arithmetic;
- host-registered source/generated module providers and pluggable analyzers.

Functions support positional and named arguments, constant defaults for trailing parameters, anonymous functions, and
closures that capture local variables by reference. Local recursion is supported, but local forward/mutual recursion is
not. Captured `ref` aliases and parameters are conservatively rejected. User-defined functions/classes do not yet
support generics; closures and function-value calls use the VM fallback in typed IL (`FLETIL1405`).

## Events

Standalone Froglet code declares its own typed events. Handler parameter types may be omitted because the visible
contract supplies them:

```flet
event scored(points: Int);

on scored(points) {
    print("score", points);
}

emit scored(10);
```

Event contracts are non-executable and can be exported and imported like functions. A handler cannot return a value,
event parameters cannot use `ref`, and `emit` checks both argument count and types. Native modules register their
events through `FletModuleBuilder.NativeEvent`; Froglet code may handle those events but cannot emit them. An imported
source contract may be handled, while only its declaring module may emit it. Core owns the `game.*` lifecycle events,
so they are available only when the Core module is registered. A contract may have multiple `on` handlers. Synchronous
dispatch runs them in source declaration order, and each `emit` argument is evaluated exactly once.

## Example

```flet
fun factorial(value: Int): Int {
    if (value <= 1) {
        return 1;
    }

    return value * factorial(value - 1);
}

var result = factorial(6);
print("factorial", result);
```

## Source Modules

An import names one symbol. The module path is relative to the entry file directory and maps to a `.flet` file:

```flet
import game.math.isOdd;

var result = isOdd(9);
```

`game.math.isOdd` loads `game/math.flet` and imports its exported `isOdd` function. Functions are private unless
they use `export fun`:

```flet
export fun isOdd(value: Int): Bool {
    return !isEven(value);
}

fun isEven(value: Int): Bool {
    return value % 2 == 0;
}
```

Native functions use the same syntax, such as `import core.createSprite;`. Imports are resolved and linked during
compilation, so source and native calls keep their direct numeric bytecode targets with no path lookup in the game
loop. Imported source modules may contain imports, includes, exclusions, functions, event contracts, classes,
structs, and interfaces; event handlers and executable top-level state remain in the entry module.

Grouped and wildcard imports work for both source and native modules:

```flet
import game.math.{clamp, lerp};
import core.*;
```

A wildcard imports only public/exported symbols. Any duplicate local name is a compilation error rather than an
implicit override.

`include` makes a complete source or native module available. Without an alias its public functions, events, and
source types are added to the current scope; with `as`, they remain qualified:

```flet
include game.math as math;
include combat.events as combat;
include models.player as models;
include std as standard;

Int total = math.add(20, 22);
on combat.damaged(amount) {
    standard.print("damage", amount);
}

models.Player player = models.Player("frog");
```

Source include paths map to `.flet` files exactly like import paths. Native include names match modules registered by
the C# host. Aliases are compile-time namespaces, add no runtime lookup, and cannot collide with another imported or
locally declared symbol.

Source classes, structs, and interfaces are private unless exported. Direct, grouped, wildcard, and aliased imports
all preserve the original runtime type identity. Qualified type names work in annotations, nullable and generic type
arguments, constructors, inheritance declarations, `is` checks, and static member access. As an initial identity
safety rule, one module cannot import two distinct source types that share the same declared name, even under
different aliases (`FLET1310`).

### Project Manifest and Startup

A Froglet project may place a `froglet.fletproj` file beside an entry file or in any parent directory. The nearest
manifest is used. Its line-oriented format lists native modules whose public functions are available without
explicit imports, authorizes installed feature manifests, and may select one startup entry:

```text
# froglet.fletproj
include std
include core
feature core.ecs runtime
startup Scripts/Game.flet root
```

The startup forms are:

```text
startup Scripts/Game.flet root
startup Scripts/Game.flet function main
startup Scripts/Game.flet event game.start
```

Only one startup declaration is allowed. Its file is relative to the manifest and must remain inside the project.
Running a `.flet` directly ignores the startup selection, while running `froglet.fletproj` uses it. The standalone
runner accepts `--root`, `--function <name>`, or `--event <qualified-name>` as explicit overrides; repeated `--arg`
values are converted from the selected function or event parameter types.

Semicolons are optional and `#` starts a comment. When no manifest exists, Froglet behaves as if the project
contained `include std`. When a manifest exists, its list replaces that default, so include `std` explicitly when
the project needs it. Every listed module must be registered by the C# host before compilation.

Feature permissions are independent and explicit:

```text
feature acme.annotations
feature acme.assets runtime
feature acme.codegen compiler
feature acme.platform declarative runtime native
```

`declarative` is granted automatically by every `feature` declaration. A source module activates an authorized
feature with `use`:

```flet
include core;
use core.ecs;
```

The C# host installs manifests with `FletHostBuilder.AddFeature(...)`. A manifest is versioned, declares its required
permissions, required `include` modules, and incompatible features. `use` performs no runtime work and cannot grant
permissions or download code. In-memory compilations treat explicit host registration as authorization because the
embedding application is the project boundary. `FletCompilationResult.Features` exposes the immutable active
registry. Host-registered JSON language-extension packages, annotation schemas, declarative syntax lowering, source
module providers, and analyzer hooks are implemented. Resolution is local and explicit: Froglet does not download
packages, and this does not make arbitrary native plugin code sandboxed.

An individual source file can remove one project auto-include:

```flet
exclude core;
import core.createSprite;
```

`exclude` applies only to its source module. Explicit imports still work and take priority over auto-includes. Local
functions and classes also take priority, so an auto-include does not prevent a source file from declaring a symbol
with the same name. Auto-includes are expanded and linked during compilation and add no runtime lookup cost.

### JSON Language-Extension Packages

A project can install external language shortcuts from JSON packages. A `package <relative-path>` manifest line
points at a `froglet-package.json` inside the project (embedded hosts use `FletHostBuilder.AddPackage`), the
`feature` lines authorize its features, and a source module activates one with `use`:

```text
# froglet.fletproj
include std
package example-shortcuts
feature example.components
feature example.singleton compiler
```

```flet
use example.components;
use example.singleton;

component TestComponent {
    Int health;
}

singleton class GameServices {
    Int startedAt;
}

GameServices services = GameServices.Instance();
```

The keywords `component`, `shared`, and `singleton` are not part of Froglet: they come entirely from the example
package's JSON manifests (`Examples/Froglet/packages`). Activated syntaxes parse through controlled pattern
shapes, produce intermediate extension nodes, and a pure lowering pass expands them into standard Froglet
declarations before semantic analysis — the VM, IL, and future AOT backends never see the original keyword.
Annotations such as `@GenerateEquality` and `@Category(Name = "…")` are declared the same way. Behavior beyond
declarative lowering goes through versioned handlers registered explicitly on the host
(`FletHostBuilder.AddStandardLoweringHandlers()` registers the first-party lazy-instance and equality
generators); a manifest can only reference already registered handler ids and never a reflection-loaded type.
Packages, versions, dependencies, conflicts, and permissions are validated deterministically with the
`FLET1701`–`FLET1718` diagnostic family. The JSON contract is documented by
[`froglet-package.schema.json`](../Examples/Froglet/packages/froglet-package.schema.json).

A package is data written by someone else, so every step is bounded (`FletPackageLimits`): a document is at most
256 KB (`FLET1740`) and nests at most 32 levels, its patterns 4 and its expression templates 8 (`FLET1741`); it has
at most 32 features, 128 syntaxes, 128 annotations, 64 pattern elements per syntax and 16 declarations per lowering,
and every string has a length limit (`FLET1742`). Package, dependency and syntax ids use `[a-z0-9._-]`, feature
names are dotted lower-case names, keywords and captures are ASCII identifiers (`FLET1743`). A syntax may never
start with a core Froglet keyword — `if`, `for`, `fun`, `class`, `record`, `import`, `var`, `on`, … — nor an
annotation be named like one or like `@allow` (`FLET1744`); two packages claiming one keyword or annotation is an
error naming both (`FLET1745`). Lowering spends an expansion budget, so a template copying its captures stops with
`FLET1746` instead of growing exponentially. [`Docs/froglet/security.md`](../Docs/froglet/security.md) lists every
limit and what the tooling may do with a folder it did not write.

Online package resolution is not implemented; packages are local, explicit, and never downloaded implicitly.

### Generated C# Bindings

Entry files may export classes and typed global variables for C# interop:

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

`Froglet.Sdk` is an experimental preview Roslyn generator package containing the analyzer and transitive MSBuild
configuration. It discovers `Scripts/**/*.flet` during ordinary builds without a game process or Froglet daemon.
The local preview has been smoke-tested with .NET SDK 10.0.103 on macOS arm64; other compiler hosts and IDE design-time
builds have not been verified. Reference the `Froglet` runtime separately at the same preview version:

```xml
<PackageReference Include="Froglet" Version="0.2.0-preview.1" />
<PackageReference Include="Froglet.Sdk" Version="0.2.0-preview.1" PrivateAssets="all" />
```

See [local preview packaging](../docs/froglet-packaging.md) for feed setup, license and verification limitations.

The generated API uses ordinary C# types and extension methods:

```csharp
PlayerFlet player = runtime.GetPlayer();
player.Health = 80;
FletInvocationResult<long> damage = player.Damage(15);
```

Froglet `ref` parameters become ordinary C# `ref` parameters. Generated wrappers use a temporary
`FletReferenceCell` and copy the final value back after execution:

```csharp
long score = 5;
FletExecutionResult execution = api.AddTen(ref score);
```

Set `FrogletScriptRoot` to replace the default `Scripts` directory, `FrogletGeneratedNamespace` to choose the C#
namespace, or `EnableFrogletGenerator` to `false` to disable generation. During Froglet repository development, the
generator is referenced as an analyzer project; consumers never reference its `.csproj` path.

Generated wrappers resolve field slots and method IDs once and reuse one argument buffer. Primitive field access and
successful primitive method calls therefore avoid per-call reflection, string lookup, and argument-array allocation.
Handles become invalid after VM re-execution or disposal. Host method calls retain an instruction budget, but are
not yet statically certified as real-time safe; that certification remains a separate language milestone.

## Classes

Classes support literal field defaults, typed constructors, methods, and `this`:

```flet
class Counter {
    readonly name: String = "counter";
    var value: Int = 0;

    init(name: String, start: Int) {
        this.name = name;
        this.value = start;
    }

    fun add(amount: Int): Int {
        this.value = this.value + amount;
        return this.value;
    }
}

Counter counter = Counter("score", 1);
counter.add(2);
```

A class may declare one unnamed `init` constructor. Constructor parameters use the same optional type contracts as function
parameters. Construction returns `this` implicitly; a bare `return` may exit early, but returning an explicit value
is invalid. A `const` field may be initialized inside `init` and cannot be assigned by ordinary methods.

By default, class instances use identity equality and an immutable VM-assigned identity hash, so field mutation does
not affect Map keys. Typed fields are checked statically when possible and at runtime across dynamic boundaries.
Object construction allocates and is rejected inside `game.update` and `game.fixedUpdate`.

Classes may be exported from source modules and imported directly, through groups or wildcards, or behind a module
alias. Entry-module exports additionally form generated C# binding contracts. A class may extend one base class and
implement multiple interfaces using `: Interface1, Interface2`. Abstract classes and abstract methods are supported.
The `new` keyword is intentionally unnecessary.

Methods may mark an inherited implementation explicitly with `override`. The compiler verifies that the inherited
method exists and that its signature matches. Existing files may still omit the marker for compatibility, but new
code should use it when replacing an inherited method. `super.method(arguments)` calls the direct base-class
implementation and does not re-enter virtual dispatch:

```flet
class Entity {
    fun describe(): String {
        return "entity";
    }
}

class Player extends Entity {
    override fun describe(): String {
        return super.describe() + ":player";
    }
}
```

A class may also declare named constructors, called through the class name. Each one is a full constructor, and
its first statement may run a base-class constructor with `super(...)` or `super.name(...)`:

```flet
class Point {
    var x: Float = 0.0
    var y: Float = 0.0
    init(x: Float, y: Float) { this.x = x; this.y = y; }
    init origin() {}
    init onAxis(x: Float) { this.x = x; }
}

class Pixel extends Point {
    var color: Int = 0
    init lit(x: Float, color: Int) {
        super.onAxis(x)
        this.color = color
    }
}

var p = Point.onAxis(2.0)
var make: fun(Float): Point = Point.onAxis
```

Named constructors share the class's static namespace with static methods and fields. Without a `super(...)` first
statement, no base constructor runs. See FROGLET_SPEC.md §10, "Named constructors and disjoint overloads".

Functions, methods, static methods and constructors may also be overloaded, as long as the overloads are disjoint:
no call can fit two of them. `Any` overlaps every type and all numeric types overlap each other, so
`describe(value: Int)` and `describe(value: String)` coexist while `area(size: Int)` and `area(size: Float)` do
not (`FLET1442`). A call whose argument types settle it is static; when only an `Any` argument leaves several
overloads, the choice is made when the program runs, the same way on the VM, typed IL and native C. See
`Examples/Froglet/constructors.flet`.

## Structs and static members

`struct` declares a value type. Assignments, ordinary parameters, returns, fields, and collection storage copy its
value. Use `ref` explicitly when a function must mutate the caller's value:

```flet
struct Vec2 {
    Float x = 0.0;
    Float y = 0.0;

    fun translate(dx: Float, dy: Float): Void {
        this.x += dx;
        this.y += dy;
    }
}

fun translateOriginal(ref value: Vec2): Void {
    value.translate(1.0, 2.0);
}

Vec2 first;
Vec2 copy = first;
translateOriginal(ref first);
```

Structs may implement interfaces with `: Interface1, Interface2`, but they cannot be abstract or extend a class.
Their default equality, hash, and display are structural, so an unchanged struct is a safe `Map` key. Explicit
`toString`, `equals`, and `hashCode` hooks may replace those defaults.

Classes and structs may own static fields and methods. Static members are qualified by their declaring type, have
one storage location per Froglet runtime, and are not inherited or dynamically dispatched:

```flet
class Counter {
    private static Int value = 0;

    static fun next(): Int {
        Counter.value += 1;
        return Counter.value;
    }
}

print(Counter.next());
```

A static method has no `this` and cannot be `abstract` or `override`. Generated C# bindings recognize
`export struct` but intentionally use a handle proxy class so a C# wrapper copy cannot pretend to clone a Froglet
value. Static members are omitted from instance wrappers and exposed through a separate per-runtime type binding:

```csharp
FletTypeHandle counter = runtime.GetExportedType("Counter");
FletExecutionResult next = counter.GetStaticMethod("next").Invoke([]);

// Generated for an exported Counter declaration.
CounterFletType typedCounter = runtime.GetCounterType();
FletInvocationResult<long> typedNext = typedCounter.Next();
```

The same generated binding works with `FletVirtualMachine`, `FletIlCompiledModule`, `FrogletScriptRuntime`, and
`FrogletIlScriptRuntime` through `IFletRuntimeExports`. Handles become invalid when their runtime executes its module
initializer again or is disposed. Static struct fields preserve value semantics at the C# boundary: reads and writes
copy their values.

Classes use identity equality, identity hashing, and `<Class #id>` display by default. A class may opt into value
semantics with three Java/Haxe-style methods:

```flet
class PlayerKey {
    const id: Int = 0;

    fun toString(): String {
        return "player-key";
    }

    fun equals(other: PlayerKey): Bool {
        return this.id == other.id;
    }

    fun hashCode(): Int {
        return this.id;
    }
}
```

`toString` controls `print`, including objects nested in Lists and Maps. `equals` controls `==`, `!=`, List searches,
and Map key equality. `hashCode` controls Map buckets. `equals` and `hashCode` must be declared together and their
signatures are exact. Fields used by `equals` or `hashCode` should not change while the object is stored as a Map
key, matching the rule used by Java hash maps. All three value methods should be deterministic and free of side
effects.

Equality hooks are final across a hierarchy: once a base class declares `equals` and `hashCode`, a derived class
cannot redeclare them (`FLET1439`) and inherits the base contract unchanged, keeping base-typed comparisons, List
searches, and Map keys symmetric. `toString` remains overridable with its exact signature. Interfaces may declare a
`toString(): String` contract but cannot declare `equals` or `hashCode` contracts (`FLET1440`).

Compound assignment supports `+=`, `-=`, `*=`, `/=`, and `%=`. The target is evaluated once:

```flet
counter.value += 1;
player.x -= speed * dt;
scores["frog"] *= 2;
numbers[index] %= 10;
```

## Optional Type Contracts

Froglet uses gradual typing. An omitted annotation keeps a variable or parameter dynamic; an annotation adds a
runtime contract and enables earlier compiler diagnostics and precise editor completion:

```flet
fun move(player: Sprite, distance: Float): Void {
    player.move(distance, 0);
}

var speed: Float = 240;
```

Variable declarations support both Froglet/Python-style and Java/Haxe-style ordering:

```flet
var player: Sprite = createSprite(0, 0);
var Sprite secondPlayer = createSprite(0, 0);
Sprite thirdPlayer = createSprite(0, 0);
const Sprite mainPlayer = createSprite(0, 0);
```

`var` is optional only when a type is written before the name. Omitting both keeps the existing `var name = value`
form. `const` is never implicit and always makes the binding read-only.

Nullability is explicit. `T` cannot contain `null`, while `T?` defaults to `null` and works with `?.`, `??`, and
`??=`. `Optional<T>` is an allocation-free API-facing view of the same representation. It is assignment-compatible
with `T?` and adds explicit presence operations:

```flet
Optional<Player> selected;
Optional<Player> current = Optional<Player>(player);
Bool found = current.hasValue;
Player required = current.value;
Player fallback = selected.orElse(defaultPlayer);
```

`Optional<T>()` creates an absent value. `Optional<T>(value)` creates a present value. Nested forms such as
`Optional<Int?>`, redundant `Optional<Int>?`, and value types `Null`, `Void`, or `Never` are rejected. Use `T?` for
ordinary gameplay code and `Optional<T>` when an API benefits from `hasValue`, `value`, or `orElse`.

The simple numeric names remain `Int` and `Float`; they are aliases for `Int64` and `Float64`. Code that needs an
exact layout may use `Int8`, `Int16`, `Int32`, `Int64`, `UInt8`, `UInt16`, `UInt32`, `UInt64`, `Float32`, or
`Float64`. `Byte` is an alias for `UInt8`, and `Number` accepts every numeric type.

```flet
var score = 10;             // inferred Int / Int64
UInt8 alpha = 255;          // no literal suffix or cast required
Float32 simulationTime = 0.0;
const UInt32 layerMask = 4294967295;
```

Integer narrowing and signed/unsigned boundaries are checked. A statically known out-of-range literal reports
`FLET1234`; computed values are checked when assigned to their annotated storage. Integer arithmetic promotes to at
least 32 bits, mixed signed/unsigned arithmetic selects a safe wider signed type when one exists, and floating-point
arithmetic selects `Float32` or `Float64` from its operands. A combination with no safe representation is rejected
by typed IL and remains eligible for VM fallback.

The VM currently stores all supported integer values in its `Int64` payload and floating-point values in its
`Float64` payload while enforcing narrower contracts. Typed IL uses the exact CLR representation. Consequently,
full-range `UInt64` values are supported by IL delegates, but VM-created `UInt64` values are limited to
`Int64.MaxValue` until `FletValue` gains unsigned storage. Narrow scalar annotations reduce field and array memory in
IL/AOT code, not in the current generic VM value stack.

The other built-in names are `Any`, `Null`, `Bool`, `String`, `List`, `Map`, and `Void`. When both operand types are
known, incompatible arithmetic is rejected during compilation with `FLET1224`, before any code runs. An operation
involving `Any` remains valid and is checked dynamically at runtime. Registered native types such as `Sprite` can
also be used.

## Ref Parameters and Aliases

Use `ref` when a function intentionally modifies its caller's storage. The modifier is required in both the
parameter and the call, so mutation stays visible at the call site:

```flet
fun addTen(ref value: Int): Void {
    value += 10;
}

Int score = 5;
addTen(ref score);
```

A local alias can reference a mutable variable, mutable Froglet field, or writable native property. `var` is
optional in the alias declaration:

```flet
on game.update(dt: Float) {
    ref x = player.x;
    ref var y = player.y;

    x -= speed * dt;
    y += gravity * dt;
}
```

Aliases are local to functions and events, cannot be `const`, and cannot be returned or stored. Constants,
read-only fields, temporary expressions, and read-only native properties are invalid targets. Annotated ref types
are invariant: an `Int` target cannot be passed to `ref value: Float`, because the function could write a Float
back into the Int storage. Internal VM references and native Sprite property aliases are allocation-free. A native C#
binding bridge allocates one `FletReferenceCell` per distinct ref target and shares it across aliased arguments.

## String API

Strings are immutable values, not Java-style wrapper objects. They support natural member syntax:

| Member | Result | Real-time safe |
|---|---|---|
| `length`, `isEmpty` | size and empty state | yes |
| `contains`, `startsWith`, `endsWith` | ordinal Boolean search | yes |
| `indexOf` | ordinal index or `-1` | yes |
| `substring`, `replace`, `trim` | new String | no |
| `toUpper`, `toLower` | new invariant-case String | no |

Allocating String methods are rejected in `game.update` and `game.fixedUpdate`. Interpolation (`${expression}`) is
implemented; String indexing and slicing remain planned, while List indexing and slicing are supported. Parsing
conversions are not implemented. Nullable and `is Type binding` narrowing are implemented for the current object model.

## Collections

Lists are mutable and ordered. Maps preserve key insertion order and use stable Froglet hashes:

```flet
List<String> inventory = ["key", "potion"];
inventory.add("coin");
inventory[1] = "large potion";
var lastItem = inventory[-1];
var reversed = inventory[::-1];

Map<String, Int> scores = {froggy: 10, "toad": 7};
scores["froggy"] = 12;
var safeScore = scores.get("missing", 0);

for (item in inventory) {
    print(item);
}

for (name in scores) {
    print(name, scores[name]);
}

for (index in 0..inventory.length) {
    print(index, inventory[index]);
}

for (index in 10..0 step -2) {
    print(index);
}
```

Bare map keys such as `froggy:` are String keys. List indexes must be `Int` values within bounds; negative indexes
count backward from the end, so `values[-1]` reads the last value. `map[key]` reports `FLET2502` when the key is
absent; `map.get(key, fallback)` provides safe lookup. Froglet class instances, native objects, primitives, Lists,
and Maps all have stable hash behavior, so mutating an object field does not invalidate it as a map key.

List literals infer their element type. `[10, 20]` is `List<Int>`, `[10, 2.5]` is `List<Float>`, and incompatible
elements such as `[10, "twenty"]` produce `List<Any>`. Writing `List<Any>` explicitly disables homogeneous element
checking. The inferred type propagates through indexed reads, `removeAt`, and `for` loop variables. A raw `List`
annotation retains the inferred literal element type.

Maps support `Map<K, V>` and `Map<K, V>()`. Typed maps validate keys and values for indexing and member calls, return
`V?` from `get`, and infer `K` for `for (key in map)`. Mutable `List<T>` and `Map<K, V>` are invariant: for example,
`List<Int>` is not assignable to `List<Any>` because the receiver could then insert a String. Raw `List` and `Map`
remain gradual compatibility forms; use explicit generic arguments for strict library and engine APIs.

`List` provides `length`, `add`, `removeAt`, `contains`, `indexOf`, `clear`, and, as a stack, `pop()` and `last`.
`Map` provides `length`, `containsKey`, `get`, `set`, `remove` (amortised constant time), and `clear`. Collection
literals and growing mutations allocate, so they are rejected in real-time callbacks. `for (item in list)` visits List
values, while `for (key in map)` visits Map keys in insertion order. Iteration itself is allocation-free and allowed
in real-time callbacks when the collection was created beforehand. Mutating a collection during iteration reports
`FLET2504`.

Three more collections take one type argument and are built with `Set<T>()`, `Deque<T>()` and
`PriorityQueue<T>()` (or by a declaration without an initializer):

```haxe
Set<String> visited = Set<String>();
if (visited.add("hall")) { print("first visit"); }

Deque<Int> queue = Deque<Int>();
queue.pushBack(1);
var next = queue.popFront();

PriorityQueue<String> tasks = PriorityQueue<String>();
tasks.push("save", 2);
tasks.push("load", 1);
print(tasks.pop()); // load
```

Every collection, with the cost of each operation, its memory per element and when to choose it, is described in
[`Docs/collections.md`](../Docs/collections.md). A `Set` keeps insertion order and compares members as Map keys do. A `Deque` is a ring buffer, indexable like a List
and iterable front to back; it is also the queue. A `PriorityQueue` pops the lowest priority first and equal
priorities in push order; it is not iterable. Popping or reading an end of an empty collection reports `FLET2507`.

Python-style slices support omitted or negative start, end, and step values: `values[:-1]`, `values[-3:]`,
`values[-4:-1]`, `values[::-1]`, and `values[::-2]`. A slice creates a new `List<T>`, so slicing is rejected in
real-time callbacks. A zero slice step reports `FLET2506`.

Integer ranges use an inclusive start and exclusive end. `for (index in 0..list.length)` therefore visits every valid
List index. Start, end, and the optional `step` expression are evaluated once before the loop. The default step is
`1`; positive and negative steps are supported, while zero reports `FLET2505`. Ranges do not allocate and are safe in
real-time callbacks when their bound expressions are safe. `step` is contextual and remains a valid name elsewhere.
`break` and `continue` work in `while`, collection `for`, and range `for`; `continue` resumes at the correct per-loop
step without allocating.

## Runtime Model

The compiler emits a constant pool, indexed global and local slots, function metadata, and stack VM instructions.
Function calls use reusable call-frame storage. The VM grows its value and frame arrays only when their warmed-up
capacity is exceeded; ordinary local access and numeric bytecode instructions do not allocate. Native member call
sites use monomorphic inline caches, so repeated access avoids dictionary lookup after the receiver type is known.

Every execution has a deterministic instruction budget. The default is 1,000,000 bytecode instructions and hosts
can provide a lower per-callback limit through `FletExecutionOptions`. `FletExecutionResult` reports the exact
instruction count for profiling, including failed executions.

Module initialization runs through `FletVirtualMachine.Execute()`. C# then dispatches events with `InvokeEvent()`.
Globals remain alive between callbacks, while the value stack, call frames, and instruction budget are reset for
each invocation. Multiple handlers share the callback budget and run in declaration order. Missing handlers are
ignored, which lets the engine broadcast optional events without branching.

A host can also call back a function value it was handed. `IFletCallbackInvoker.InvokeFunctionValue(function,
arguments)` is implemented by both `FletVirtualMachine` and `FletIlCompiledModule`; a value built by another runtime
is refused with `FLET2028` and a wrong argument count with `FLET2029`. A native call does not carry its runtime, so
the layer that owns the runtime hands it to the module that stores callbacks. Work may complete on any thread, but
Froglet code runs only where the host drains its `IFletScheduler`; `FletEventLoop` is a scheduler a host thread can
block on until something is posted.

### Typed IL Tier

`FletIlCompiler` provides an opt-in performance tier for code whose complete reachable bytecode can be proved
compatible with typed .NET IL. The fast scalar path supports `Bool`, `String`, `Null`, `Void`, and every concrete
numeric type in parameters, returns, locals, and globals. The general path retains Froglet's dynamic behavior with
`FletValue`. Together they emit all 59 bytecode opcodes: checked numeric operations and conversions, branches,
loops, direct recursive calls, every `ref` target, objects and value hooks, lists, maps, slices, iteration, native
functions, native members, and module initializers.

```csharp
using Froglet.Compilation.Il;

FletIlCompilationResult il = new FletIlCompiler(compilation.Module!).CompileFunction("kernel");
if (il.IsSuccess)
{
    Func<long, long> kernel = il.Function!.CreateDelegate<Func<long, long>>();
    long result = kernel(250_000);
}
```

Unsupported functions return a structured, source-mapped fallback reason and remain eligible for VM execution; the
IL compiler never silently weakens dynamic Froglet behavior. Every rejection carries a stable `FLETIL` code (for
example `FLETIL1301` for a global read before its IL type is known), a category, a cross-backend support level, the
rejecting function, and the source file and span of the rejecting instruction.
`FletIlSupportMatrix` is the authoritative machine-readable matrix: it describes every fallback code with its
category, support level, affected construct, and description, and lists the complete opcode set covered by the
lowerer. `FletIlCompilationResult.Reason` and `FletIlModuleCompilationResult.Reason` expose the structured value;
the `FailureReason` string keeps the formatted `[FLETIL....] message` form printed by the runners. Calling a
function whose parameters are untyped no longer causes a whole-module VM fallback: untyped callee parameters use
the dynamic representation and call sites box their arguments. Whole-file execution first attempts `CompileModule()` and prints the selected
backend before running. Numeric kernels stay unboxed on native CLR types; dynamic operations box only at the boundary
that requires a `FletValue`. Dynamic IL is used by FrogStudio and JIT-capable runtimes. The same typed lowering is
intended to feed generated C# for AOT exports.

`FletIlCompiler.CompileModule()` now emits one shared IL artifact containing the module initializer and declared event
handlers, including ordered handler groups for one event. Globals, collections, and Froglet objects therefore keep
their state between generated callbacks. The
standalone runner uses this artifact for both non-Core files and Core window scripts; Core events are dispatched by
`FrogletIlScriptRuntime` on the game loop. The remaining IL runtime milestones are hot reload, instruction-budget
polling refinements, source-mapped failures, a persistent artifact cache, AOT source emission, bytecode
serialization, and richer engine object APIs. These are execution-host features rather than missing bytecode
opcodes. See
[`FROGLET_SPEC.md`](../FROGLET_SPEC.md) for the complete Froglet design target.

## HTTP Server Module

The `http` native module (`Froglet/StandardLibrary/Http`, contract `Interfaces/http.fleti`) serves HTTP/1.1 with
routes that are Froglet functions. A source file opts in with `include http;`:

```flet
include http;

fun hello(request: HttpRequest, response: HttpResponse): Void {
    response.html("<h1>Hello, ${escapeHtml(str(request.params.get("name", "")))}</h1>");
}

HttpServer server = HttpServer();
server.get("/hello/{name}", hello);
server.listen(8080);
```

| Type | Members |
|---|---|
| `HttpServer` | `get`, `post`, `route(method, …)`, `notFound`, `listen(port, address?)`, `stop`, `port`, `url`, `listening` |
| `HttpRequest` | `method`, `path`, `query`, `headers`, `header(name)`, `params`, `body`, `form` |
| `HttpResponse` | `status(code)`, `header(name, value)`, `text`, `html`, `json(value)` |

`json` encodes a `Map`, a `List`, a record or a scalar; `escapeHtml` escapes text a visitor sent. Sockets are served
on thread-pool threads and each request is posted to the host scheduler, so handlers run one at a time on the
Froglet thread. The server binds `127.0.0.1` unless given another address and refuses malformed or oversized
requests itself (400, 413, 417, 431, 501, 505). A handler failure answers 500. `FLET3201` reports a server that
cannot listen and `FLET3202` a request or response used after its handler returned. A host registers
`HttpFletModule` with its scheduler, attaches the runtime with `AttachRuntime`, and keeps draining while
`IsServing` holds. `Examples/Froglet/web_server` is a complete site with its commands.

## Running Froglet with `frog`

`frog` (`Tools/FrogCli`) is a single executable that carries the .NET runtime, so installing it is all a newcomer
needs. On macOS and Linux:

```bash
curl -fsSL <release address>/install.sh | sh
```

On Windows, in PowerShell:

```powershell
irm <release address>/install.ps1 | iex
```

Both scripts install `frog` into `~/.frog/bin` and ask before adding it to `PATH`; `installer/frog/install.sh` from a
checkout installs the build of `Tools/FrogCli/publish.sh` instead of downloading one. Then:

```bash
frog new hello        # a project: manifest, main.flet, a module and its test, README, .gitignore
cd hello
frog run              # Hello, world!
frog test             # 1 test passed
```

| Command | What it does |
|---|---|
| `frog new <name> [--template app\|lib\|game\|web]` | creates a project that runs and passes its tests as created; `web` serves a site with the `http` module |
| `frog init [folder]` | makes a project of an existing folder |
| `frog run [file.flet]` | runs a file, inside a project or not, on the VM (`--vm`, default), the IL tier (`--il`) or the C backend (`--native`) |
| `frog check [file.flet…]` | compiles without running and prints every diagnostic with its source line |
| `frog test [file\|folder…]` | runs the `*_test.flet` files: each function named `test…` is a test, and fails by throwing |
| `frog explain <CODE> [--json]` | what a diagnostic means, how to fix it, and for common codes a failing and a fixed example |
| `frog trace [app] [--list]` | the engine's newest black box report (`resume.md`), or an app's, or the five newest with their time |
| `frog diagnose [file.flet]` | one run instrumented for the Tracy profiler: a `capture.tracy` and a black box report folder beside it ([`Docs/froglet/tracy.md`](../Docs/froglet/tracy.md)); `frog run --native --tracy` to watch live |
| `frog add`, `install`, `publish`… | packages: see [`Docs/PACKAGES.md`](../Docs/PACKAGES.md) |

The native C backend's runtime has a code name, **CCMEL** — "CCMEL's Chocolate Milk Execution Layer", a recursive
acronym in the spirit of GNU, and a nod to a classic Belgian chocolate milk, because frogs love chocolate. `frog
--version` names it; the option stays `--native`.

`frog fmt` is not available yet: Froglet has no formatter, and `frog` will reuse the language server's once it
exists rather than ship a second set of rules. During development, `dotnet run --project Tools/FrogCli -- <command>`
runs the same tool from the sources. `Tools/FrogletCli` is a deprecated alias of `frog run` kept for existing scripts:
it prints one notice on standard error and forwards its command line unchanged.

Any example of the repository runs without a project:

```bash
frog run Examples/Froglet/hello.flet
frog run Examples/Froglet/control_flow.flet
frog run Examples/Froglet/functions.flet
frog run Examples/Froglet/modules/main.flet
frog run Examples/Froglet/classes.flet
```

`frog run` hosts the `http` module and keeps running while a server listens, until Ctrl+C or SIGTERM. `--il` runs the
file on the typed IL tier instead of the VM, and `--port <n>` imposes the port every server listens on (`0` picks a
free one):

```bash
frog run --il --port 8081 Examples/Froglet/web_server/server.flet
```

### FrogEngine Standalone Runner

The `Core` executable can run a Froglet file with an explicit backend. VM mode supports the complete implemented
language and automatically creates a `ScriptWindow` when the entry project includes the `core` module:

```bash
dotnet run --project Core/Core.csproj -- Examples/Froglet/hello.flet --mode vm
dotnet run --project Core/Core.csproj -- Examples/Froglet/core/sprite_movement.flet --mode vm
dotnet run --project Core/Core.csproj -- \
  Examples/Froglet/il_numeric_kernel.flet --mode vm --function kernel --arg 250000
```

VM function mode initializes the module first, then invokes the selected function while preserving its globals.
Initialization and function invocation each receive an independent `--max-instructions` budget. CLI arguments support
`Bool`, numeric types, `String`, `null`, and inferred `Any` scalar values. Pass objects, collections, and `ref`
arguments through the C# `FletVirtualMachine.InvokeFunction()` API.

IL mode runs the complete file with IL preferred. The runner compiles a typed module artifact, including reachable
event handlers, when every required opcode is supported and otherwise announces an explicit VM fallback for
non-Core files instead of requiring a synthetic `main` function. Core window files fail with a diagnostic when their
IL requirements are not supported, rather than silently switching execution engines. Use `--function` to require and run an eligible typed function directly; each argument is parsed from its
declared Froglet scalar type:

```bash
dotnet run --project Core/Core.csproj -- \
  Examples/Froglet/il_numeric_kernel.flet --mode il --function kernel --arg 250000

# Low-overhead loop and recursion protection
dotnet run --project Core/Core.csproj -- \
  Examples/Froglet/il_numeric_kernel.flet --mode il --function kernel --arg 250000 \
  --max-instructions 10000000

# Exact Froglet bytecode accounting in generated IL
dotnet run --project Core/Core.csproj -- \
  Examples/Froglet/il_numeric_kernel.flet --mode il --function kernel --arg 250000 \
  --max-instructions 10000000 --budget-mode exact

# Explicitly request the default uninstrumented mode
dotnet run --project Core/Core.csproj -- \
  Examples/Froglet/il_numeric_kernel.flet --mode il --function kernel --arg 250000 \
  --budget off
```

Every run reports source reading, project discovery, bytecode compilation, and the total time until the program is
ready. IL mode additionally reports `IL generation (cold)`, the aggregate `Flet to IL (cold)`, and
`First invocation/JIT`. Dynamic IL is currently generated in memory for every new process, so the runner prints an
explicit cache miss. A persistent IL/AOT artifact cache will later make it possible to compare cold generation with
a cache hit.

Whole-file fallback is always printed as `Backend selected: VM fallback`; it is never hidden. Strict IL function mode
does not fall back. Core window projects and game events remain unsupported with `--function` in both backends. Use
`--function <name>` to select a function, repeat `--arg <value>` for its parameters, and pass `--help` with a `.flet`
path to see all runner options. IL budget instrumentation is an explicit opt-in so uninstrumented performance builds
keep their native-speed hot loops.

Without `--max-instructions`, IL generation uses `FletIlBudgetMode.Off`: it emits no counter field, wrapper, or runtime
budget calls. Supplying `--max-instructions` enables `safe` mode by default. Safe mode checks function entries and
taken loop back edges, protecting against runaway loops and recursion with lower overhead, but its reported count is
an approximation. Add `--budget-mode exact` to count every reachable Froglet bytecode instruction in basic-block
batches. Exact mode is deterministic but inserts more checks. Both modes reset the budget for each root invocation
and throw `FLET5001` when the next batch would exceed the limit.

The runner accepts both `--budget` and `--budget-mode` as IL-only aliases. Valid values are `off`, `safe`, and
`exact`. `off` may be specified explicitly without `--max-instructions`, but `safe` and `exact` require a positive
`--max-instructions` value. Combining `--budget off` with `--max-instructions` is rejected so performance-oriented
runs do not silently ignore a requested limit.

Events can be invoked in order after module initialization. Every `--arg` belongs to the preceding `--invoke`:

```bash
frog run Examples/Froglet/source_events.flet --invoke scored --arg 3 --invoke scored --arg 10
```

(`Examples/Froglet/events.flet` handles `game.*` events, which only a game host such as `Core` declares.)

CLI arguments are converted to `null`, Boolean, integer, floating-point, or string Froglet values.

## FrogEngine Integration

`Core` references `Froglet`, while `Froglet` remains independent from `Core`. A compiled script can be attached to
`ScriptWindow` without Python or the GIL:

```csharp
using Core.Scripting.FrogletBindings;
using Froglet.Runtime;

FrogletScriptLoadResult load = FrogletScriptRuntime.LoadFileForWindow("game.flet", window);
if (!load.IsSuccess)
{
    foreach (var diagnostic in load.Diagnostics)
        Console.Error.WriteLine(diagnostic);
    return;
}

using FrogletScriptRuntime script = load.Runtime!;
FletExecutionResult initialization = script.Attach(window);
if (!initialization.IsSuccess)
    Console.Error.WriteLine(initialization.Error);

window.Run();
```

`FrogletRuntimeOptions` configures initialization, start, update, and fixed-update instruction budgets. It also
defines the fixed timestep and maximum catch-up steps per rendered frame. Callback failures are reported once and
that callback is disabled, preventing the same error from flooding every frame.

The first `CoreFletModule` registers these functions under `core`. They can be imported explicitly; global names
remain available temporarily for backward compatibility:

| Area | Functions |
|---|---|
| Window | `windowWidth`, `windowHeight`, `setBackground` |
| Input | `keyDown`, `keyPressed`, `mouseX`, `mouseY` |
| Sprite lifecycle | `createSprite`, `destroySprite`, `setVisible` |
| Transform | `setPosition`, `spriteX`, `spriteY`, `setSize`, `setColor`, `setRotation` |

`createSprite` returns an opaque `Sprite` value. The object exposes `x` and `y` properties plus `setPosition`,
`move`, `setSize`, `setColor`, `setRotation`, `setVisible`, and `destroy` methods:

```flet
import core.createSprite;
import core.windowHeight;
import core.windowWidth;

var player = createSprite(windowWidth() / 2, windowHeight() / 2);
player.setSize(64, 64);
player.setColor(0.2, 0.8, 0.3);

on game.update(dt) {
    player.move(120 * dt, 0);
    var currentX = player.x;
    var currentY = player.y;
}
```

Object values contain a registered native type name and a validated integer handle; they never expose arbitrary C#
objects or reflection. The original global sprite functions remain available for compatibility. Creation,
destruction, and visibility changes are initialization operations; transforms and input calls are real-time safe.
The complete example is
[`sprite_movement.flet`](../Examples/Froglet/core/sprite_movement.flet).

External C# modules can expose the same object-style API explicitly:

```csharp
module.NativeType("Particle", "A native particle handle.");
module.NativeConstructor("Particle", 2, 2, CreateParticle, constructorInterface: particleConstructorInterface);
module.NativeProperty("Particle", "x", GetX, realTimeSafe: true, mayAllocate: false);
module.NativeMethod("Particle", "move", 2, 2, Move, realTimeSafe: true, mayAllocate: false);
```

Native property and method callbacks receive the native object as `arguments[0]`. Method arity describes only the
arguments visible after the receiver in Froglet. Members are registered ahead of execution and Froglet cannot access
unregistered .NET members.

Native functions can publish one structured interface used by the compiler and language tools:

```csharp
module.NativeFunction(
    "createParticle",
    minimumArguments: 2,
    maximumArguments: 2,
    CreateParticle,
    realTimeSafe: false,
    mayAllocate: true,
    functionInterface: new FletNativeFunctionInterface(
        "Creates a particle at the requested position.",
        "Particle",
        [
            new FletNativeParameterInfo("x", "Number", Description: "Initial X coordinate."),
            new FletNativeParameterInfo("y", "Number", Description: "Initial Y coordinate.")
        ]));
```

`FletHost.GetFunctionsForModule()`, `GetMembersForModule()`, and `GetEventsForModule()` expose summaries, formatted
signatures, parameter names, type information, and runtime policy metadata. Native interface types participate in
compile-time argument checking and return-type inference. This lets plugins display completion documentation without
reflecting over arbitrary C# methods.

Every native module may publish a human-readable `.fleti` interface next to its assembly:

```flet
module core;

/// Runs once per rendered frame.
native event game.update(dt: Float);

/// Creates a sprite at the requested position and returns its engine object.
native fun createSprite(x: Number, y: Number, texture?: Any, layer?: Int): Sprite;
```

Set `FletModuleInfo.InterfaceFileName` and generate the declaration with
`FletLibraryInterfaceGenerator.Generate()` or `WriteFile()`. Plugins use the `.fleti` file for completion,
documentation, signature help, and `Ctrl+Click` navigation. Core ships
[`core.fleti`](../Core/Scripting/FrogletBindings/Interfaces/core.fleti), while the standard library ships
[`std.fleti`](Interfaces/std.fleti).

`FletLibraryInterfaceGenerator.CreateModel()` exposes the same dependency-free canonical model used by the C#
attribute generator. `FletLibraryInterfaceRenderer.Render()` is the single formatting implementation for manual and
generated modules, so module descriptors and build-time output cannot acquire separate `.fleti` formatting rules.

The first attribute-based native API milestone removes manual `FletValue` adapter and registration boilerplate:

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

Register the generated module directly:

```csharp
FletHost host = new FletHostBuilder()
    .AddModule(MathModule.FrogletModule)
    .Build();
```

The incremental generator emits typed scalar, nullable, optional, String, and Void adapters without runtime
reflection. It also generates descriptor signatures, XML documentation, and real-time/allocation metadata. The
manual `IFletModule` API remains supported for advanced or dynamic registrations.

Generated modules may also declare handle-backed or registered-object native types. A nested static `[FletType]`
class supplies one
`[FletConstructor]` returning a positive `long` handle, handle-first `[FletMethod]` methods, handle-first
`[FletProperty]` getters with an optional named setter, and module-level `[FletEvent]` signature markers. The hidden
handle never appears in Froglet source or `.fleti`; consumers use ordinary construction and members:

```flet
Counter counter = Counter(10);
counter.value = 20;
Int32 updated = counter.add(2);
```

A non-static `[FletType]` class instead uses an attributed CLR constructor or typed factory, instance methods, and
instance properties. Generated adapters register each instance in its `FletHost`, resolve it through generic typed
calls, preserve identity when it is returned again, and support object parameters, returns, nullability, and refs.
The manual equivalent is `NativeObjectType<T>` plus `FletCallContext.RegisterNativeObject` and
`ResolveNativeObject<T>`.

A registration keeps its CLR object alive, because a Froglet value holds only the handle. A host that creates
objects as it runs — per frame, per request — drops each one it is done with: `FletCallContext.ReleaseNativeObject`
from a native call such as `destroy(value)`, or `FletHost.ReleaseNativeObject(clrObject)` from host code.
`FletHost.NativeObjectCount` reports what is still registered. A released handle is never issued again, so a stale
Froglet value fails to resolve instead of reaching another object; registering the same object again gives it a new
handle. Releasing does not dispose the object, which stays the host's.

The generated interface contains `native init(...)` inside `native type Counter`. The marker method for
`[FletEvent]` is never invoked; it supplies the host-owned event signature and policy. Generated functions and methods
may expose multiple scalar, nullable, or registered-object C# `ref` parameters. Froglet calls them with `ref`, the
`.fleti` signature preserves every `ref name: Type`, and VM/IL allocate one cell per distinct target. Repeating a
local, global, field, property, or index preserves CLR aliasing and commits it once after success. `out`, `in`,
`params`, ref constructors/events, variadic refs, and allocation-free ref adapters remain rejected.

The generator maps the matching `.fleti` payload, descriptors, and adapters through the canonical interface model.
`Froglet.Sdk.targets` writes `obj/Froglet/interfaces/math.fleti` during ordinary and design-time builds. Output is
deterministic UTF-8 without a BOM, uses LF line endings, removes stale generated interfaces, and preserves timestamps
when content is unchanged. `FletLibraryInterfaceGenerator.Generate()` produces the same text from the registered
descriptor table and remains available to manual `IFletModule` implementations.

Set `FrogletNativeInterfaceOutputPath` to override the directory or
`EnableFrogletNativeInterfaceGeneration=false` to disable physical output. Invalid or duplicate native types,
constructors, members, properties, and events report `FROGGEN107` through `FROGGEN114` during compilation, and a
`[FletConstructor]` declaring `RealTimeSafe = true` or `MayAllocate = false` reports the contradictory-policy
diagnostic `FROGGEN115`.

Language-tool maintainers should read [`FROGLET_PLUGIN_HANDOFF.md`](../FROGLET_PLUGIN_HANDOFF.md) for the exact AST,
diagnostic, type, and completion changes introduced by optional types and String members.

Use a custom instruction budget when testing potentially unbounded code:

```bash
frog run --max-instructions 100 Examples/Froglet/errors/instruction_budget.flet
```

Compilation diagnostics and runtime errors are written to standard error with their original file, line, column and
the source line they point at; `frog explain <CODE>` says more about any code. An instruction-budget overrun produces `FLET5001`. The process exits with a non-zero code when loading,
compilation, or execution fails.

## Verification

```bash
dotnet build Froglet/Froglet.csproj -c Debug
dotnet test Tests/Froglet.Tests/Froglet.Tests.csproj -c Debug
```
