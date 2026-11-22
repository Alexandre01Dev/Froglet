# Several constructors: named constructors and disjoint overloads

Status: decided by the user on 2026-11-22 ("both: named + disjoint") and implemented on every tier (VM, typed IL,
native C), in the language server, the JavaScript emitter and `frog build --lib`. The normative rules are in
`FROGLET_SPEC.md` §10, "Named constructors and disjoint overloads", which also lists what is not done yet: an
explicit export name for an overload, and native (C#) overload sets with their `.fleti`. This note records why the
design was chosen, and the alternatives that were weighed and rejected.

## The decision

- **Named constructors in the Dart style** (option B below): one unnamed `init(...)` plus named
  `init polar(...)`, called `Point.polar(...)`, each a full constructor, with `super(...)` and `super.name(...)`
  as its first statement, and usable as a function value.
- **Disjoint overloads**, for functions, methods, static methods and constructors. This replaces A's ranking.
  Two declarations of a name may coexist only if no call fits both: `Any` overlaps everything, numbers overlap
  each other, and nullable types overlap through `null`. A call with known argument types picks its overload
  statically. With a gradual argument, it makes a run-time choice that disjointness keeps unambiguous.

Why disjoint rather than ranked: with no ranking there is nothing to be ambiguous. Adding an overload can never
change which declaration an existing call reaches, because a new overload that could accept an old call is refused
at declaration. And a gradual argument no longer forces an error or a cast, since at most one overload can fit
its value. What it costs over plain named constructors: the overlap check, the run-time choice (bytecode
`TypeIs` and direct calls, so the three backends need nothing new), readable names for C and JavaScript, and the
language server's active-overload logic.

## Rejected: ranked overloads (option A)

The first proposal resolved calls by ranking. Overloads that could not bind the call were dropped, then each
argument's conversion was ranked: exact, then numeric widening, then reference (class to base or interface, `T`
to `T?`, anything to `Any`). One overload was better than another when no argument converted worse and at least
one converted better, with the most specific type breaking ties between reference conversions. It needed:
`FLET1441` (no overload binds), `FLET1442` (an ambiguous call), `FLET1443` (a gradual argument leaves several
candidates, so a cast is required), and `FLET1444` (defaults make two overloads accept the same call, at
declaration). A method without `override` and with new parameters became a new overload, Java style.
Referencing an overloaded name as a value needed an expected function type. A dynamic call on an untyped
receiver to an overloaded name failed at run time.

It was rejected because it cannot express two constructors with the same parameter types. Its ambiguity errors
and its "cast this argument" errors make gradual code worse. A mistyped override silently becomes an overload.
And adding an overload can change which declaration an existing call reaches.

## The comparison that informed the decision

**A. Full overloads.** Functions, methods, static methods and `init` may share a name when their parameter lists
differ. Calls are resolved statically: arity, then exact over numeric widening over reference conversions, then
the most specific. Ambiguous calls, and calls where a gradual argument leaves several candidates, are errors.
Its rules are summarized above, under "Rejected".

```flet
class Point {
    init(x: Float, y: Float) { ... }
    init(other: Point) { ... }
}
fun describe(value: Int): String { ... }
fun describe(value: String): String { ... }
```

**B. Named constructors, in the Dart style.** A class keeps at most one unnamed `init(...)` and may add any number
of named ones. Each is a full constructor: definite assignment of required fields, `const` fields writable inside
it, and `super(...)` or `super.name(...)` to run a base constructor. Functions and methods keep one name = one
signature; defaults, named arguments, sum types and generics cover the rest. C# overloads are mapped by the
generator to distinct Froglet names, or merged by arity only.

```flet
class Point {
    var x: Float
    var y: Float
    init(x: Float, y: Float) { this.x = x; this.y = y; }
    init polar(radius: Float, degrees: Float) { ... }   // same (Float, Float) parameters as init: fine under B
    init origin() { this.x = 0.0; this.y = 0.0; }
}

var a = Point(1.0, 2.0)
var b = Point.polar(2.0, 90.0)
var c = Point.origin()
```

B rules, so the costs below are concrete:

- Grammar: `constructorDecl = "init", [IDENTIFIER], "(", [parameters], ")", block`. The name shares the type's
  static namespace: a named constructor named like a field, method or static member is `FLET1402`, and two with
  the same name are `FLET1402`.
- `Point.polar(...)` resolves where static calls resolve today. It returns the class type and is emitted exactly
  like `Point(...)`: `CreateObject` followed by a direct call to that constructor.
- Constructors are not inherited. `super(...)` (unnamed base constructor) or `super.name(...)` (a named one) is
  allowed only as the first statement of an `init`. Without it no base constructor runs, as today.
- Default construction (a field `var p: Point` with no initializer) uses the unnamed `init()` only, as today.
- A named constructor is not a function value in the first version. Write `fun(r, d) => Point.polar(r, d)`. Since its
  signature is unique, `Point.polar` as a value of type `fun(Float, Float): Point` can be added later at no risk.
- Bytecode and stack-trace name: `Point.polar`, which is how it is called. In C it becomes `flet_Point_polar_<id>`.

## What each costs

| Area | A. Overloads | B. Named constructors |
|---|---|---|
| Parser | None. | `init` takes an optional name: `Parser.ParseConstructorDeclaration`, `ConstructorDeclarationSyntax`, and the grammar in §16. |
| Checker and binder (`BytecodeCompiler`) | Large. Function tables become overload sets: about 15 `TryResolveFunction` callers, imports, exports and `include`. Class method tables need hierarchy-aware bytecode names (about 20 sites). A resolution engine is needed, with a conversion ranking that does not exist yet. Return-type inference and the real-time validator must resolve overloads too. Declaration checks: same signature, overlap caused by defaults, value hooks, generics. Override matching moves from name to signature, and a mistyped override quietly becomes a new overload unless `override` is written. | Small. `DeclareConstructor` keeps a list. A static-call lookup finds named constructors before static methods. Type inference maps `Type.name(...)` to the class. Definite assignment runs per constructor. |
| `super(...)` | Needed: it does not exist today. Resolution runs among the base constructors. | Needed: it does not exist today. `super(...)` or `super.name(...)`, no resolution step. |
| Three backends (VM, typed IL, native C) | Mostly free: an overload is a separate function with a mangled bytecode name, and instance dispatch already works by name. Remaining work: `FletClass` gains a list of constructors (C struct receivers read `Constructor`). A dynamic call on an untyped receiver to an overloaded name needs a new runtime error (`FLET2040`), identical on the VM and IL. Names with `(`, `,` and `?` are sanitized for C; nothing in the code splits function names, as checked. | Free. The bytecode has the same shape as today's constructor call. Only `FletClass` metadata changes (the constructor list, read in `CObjectModel`). No dynamic-dispatch case. |
| Function values | `var f = describe` is ambiguous unless an expected function type picks one. Passing an overloaded name to a parameter of function type is a nested resolution (C#'s "method group conversion" problem). | Unchanged: one name, one signature. |
| Defaults and named arguments | New declaration-time overlap check (`f(a)` against `f(a, b = 0)`). Named arguments bind per candidate. | Unchanged. |
| Error messages | New codes FLET1441–1448 and FLET2040. "No overload matches" has to list every candidate with its signature. Every existing arity and type message (`FLET1205`, `FLET1216`, `FLET1290–1293`) must say which overload it means. | One or two new codes: a misplaced `super(...)`, and an unknown named constructor (an extension of `FLET1438`). Every other message keeps naming one exact signature. |
| `.fleti` and native modules | Native modules register one function per name (`FletModuleBuilder` throws on a duplicate, generator `FROGGEN104`). Users of A would expect native overloads too, which means type ranking in the native call path. That path picks the first candidate whose arity fits today. | `native init polar(...)` in `.fleti` (generator, `FletLibraryInterfaceGenerator`, the LSP's `InterfaceFileReader`). `FROGGEN110` ("more than one constructor") becomes "one unnamed, the rest named". |
| C# host bindings | Generated wrappers become C# overloads with handles keyed by the mangled name. Froglet types that map to one C# type (`Int` and `Int64` both become `long`) collide and need a generator diagnostic. | C# overloads get distinct Froglet names through the attribute's `Name`, which works today. An arity-only merge is a generated adapter that switches on the argument count, which the native descriptors' min/max arity already models. |
| C ABI (`frog build --lib`, branch `lf-frog-build-lib-15300c`, not merged) | Exports are named `<lib>_<name>`, so two exported overloads are one C symbol, refused today as `FLETC1516`. A C naming scheme is needed (an explicit name on the export, or the C types in the symbol) and must be documented in `Docs/froglet/c-abi.md`. | Nothing: functions keep one name. Classes cross as opaque handles. If constructors are exported one day, `<lib>_Point_polar` is a natural symbol. |
| JS emitter (`Froglet.Js` spike) | Its function table is keyed by source name but looked up by bytecode name, so overloads would crash it. Minimum fix: refuse overloaded names. Full support needs one JS name per overload. | Nothing: the spike has no classes. |
| Language server and MCP navigation | Large. Signature help, hover and definition are syntax-only today: the first declaration with that name in the file, no argument types, no receiver type. Choosing the active overload needs argument types, so the compiler must expose a binding table (call span to chosen declaration, like the JS spike's `BoundCalls`), with a fallback by arity for code that does not compile. Signature help returns several signatures, and completion shows "+N overloads". | Small, and the name-based model stays correct. `Point.polar(` finds the `init polar` in `Point`. Completion after `Point.` lists the named constructors. Signature help for `Point(` (the unnamed `init`) is a small addition: constructors are not covered today. |
| Expressiveness | Function overloading (`describe(Int)` and `describe(String)`). Cannot express two constructors with the same parameter types, for example cartesian and polar `(Float, Float)`. | Constructors whose names say what they build, including same-typed ones (`Point.polar`, `Point.fromJson`, `Color.hex`). No function overloading: use distinct names, sum types, generics or defaults. |
| Rough size | Several sessions: the checker, an LSP binding table, the C ABI naming and generator work, and the tests (resolution rules, VM/IL/native differential, LSP). | One session: parser, checker, `super(...)`, metadata, `.fleti`, the LSP, and tests. |

## Compatibility between the two

B does not close the door on A. Named constructors stay valid if overloads are added later, and the unnamed
`init` could then gain overloads under A's rules. A first and B later would leave two ways to write the same
thing. Either way, `super(...)` is new work that both designs need.

## Recommendation at the time

B. It answers the question that was asked ("several constructors with different parameters") with names that
document intent. It handles the case A cannot (two constructors with the same parameter types). It costs no
backend, C ABI or JS work, and it keeps every error message about one exact signature. Function overloading,
the expensive half of A, can be decided separately once there is a program that needs it.
