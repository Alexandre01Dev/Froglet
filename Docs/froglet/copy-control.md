# Copy control: `clone`, `deepClone`, `Read<T>`, `readonly`

Design note, 2026-12-10. Status: accepted by the author (Alexandre), being implemented on `feat/copy-control`.

## Starting point

Froglet passes objects, `List` and `Map` by reference: the callee and the caller see the same object, nothing is
copied. `struct` values are copied at every boundary (§16.1). Records are immutable (§16.2). `ref` lets a callee
replace the caller's variable, or write into a struct the caller owns (§6.1). `ReadList<T>` and `ReadMap<K, V>`
already exist: a read-only view of the collection itself, checked at compile time, erased at run time.

What was missing is a way to say, in a signature or at a call, "this function does not change my object" or "this
function works on its own copy". The four features below add exactly that, and nothing at run time that the program
did not ask for.

## 1. `.clone()` and `.deepClone()`

```flet
var copie = e.clone();          // new object, same field values: nested objects shared
var monde2 = monde.deepClone(); // new object, nested objects, lists and maps copied too
```

| Type | `clone()` | `deepClone()` |
|---|---|---|
| class instance | a new instance of the **runtime** class (a `Boss` seen as `Entite` stays a `Boss`), every field copied as by assignment, no constructor run | same, and every field deep-cloned |
| `struct` | the value copied (what assignment already does) | copied, its fields deep-cloned |
| `List<E>` | `list[:]`: a fresh list, same elements | a fresh list, each element deep-cloned |
| `Map<K, V>` | a fresh map, same entries, same order | a fresh map, same keys, each value deep-cloned |
| record | the record itself (immutable: a copy cannot be told apart) | a new record whose fields are deep-cloned when one of them holds a `List`, `Map`, object or struct; otherwise the record itself |
| `Int`, `Float`, `Bool`, `String`, units, enums without payload | the value | the value |
| `T?` | `null` stays `null` | `null` stays `null` |
| function values, native objects, `Set`, `Deque`, … | refused at compile time (`FLET1623`) | refused at compile time (`FLET1623`) |

- The compiler writes the copy: per class a `clone` and a `deepClone` method made of the bytecode every backend
  already runs (allocate, read field, initialise field), and per collection type a typed helper function. No new
  opcode, no new native function, so the VM, typed IL, native C, the web build (JS and Wasm) and FletVm run the same
  bytecode. A class that declares its own `clone()` keeps it: that is the customisation hook.
- Keys of a `Map` are not cloned: they are hashed, and records and strings, the usual keys, are values.
- **Sharing and cycles.** `deepClone` copies a tree. Two fields pointing at the same list get two copies, and a cycle
  (a child that points back to its parent) is not followed forever: past 1 000 nested levels the copy stops with the
  runtime error `FLET2013` (`deepClone: the value is nested deeper than 1000 levels; is there a cycle?`). Keeping the
  sharing (Python's `deepcopy` memo) needs a table keyed by object identity on every backend; the native C backend
  has no `Map<Any, Any>` layout today, so it is left for later (see Open questions). The bound is the same on every
  backend, so a cycle fails the same way everywhere, including JavaScript, whose stack is the shallowest.
- **Cost.** `clone` is one allocation and one copy of the fields. `deepClone` allocates as much as it copies; that is
  why Flint warns about it in a hot loop (§4).

## 2. The `clone` parameter modifier

```flet
fun simuler(clone e: Entite) { e.vie = 0; }   // works on its own copy
simuler(heros);                               // heros is not touched
```

- Exactly `e = e.clone()` on entry to the function, written in the callee. Every caller (a direct call, a function
  value, a method, a callback from the host) gets it, and the signature says it.
- A shallow copy: what `clone()` copies. Whoever needs a full copy writes `.deepClone()` at the call.
- Allowed on a class, `List`, `Map` or a type parameter. On a `struct` it is refused (`FLET1624`): the struct is
  already copied. On a scalar, a `String` or a record it is refused for the same reason (nothing to protect).
- The call site writes nothing (unlike `ref`): copying cannot surprise the caller, only protect it.

## 3. `Read<T>` and the `readonly` modifier

```flet
fun afficher(readonly e: Entite) { print(e.nom); }      // same as e: Read<Entite>
fun total(stock: Read<Inventaire>): Int { ... }
```

`readonly e: T` is sugar for `e: Read<T>`. `Read<T>` stays the type to write everywhere else: a variable, a field,
a return type, a generic argument.

### Typing rules

1. **A promise about this reference, not a frozen object.** Whoever holds a `T` may still change the object, and
   the holder of the `Read<T>` sees it. Exactly the meaning of `ReadList` today.
2. **Deep.** Reading a field, an element or a value through a `Read<T>` gives a `Read` of what was read:
   `e.armes` is `ReadList<Read<Arme>>`, `e.armes[0].degats` is an `Int`. So `e.armes.add(x)` and
   `e.armes[0].degats = 3` are both refused (`FLET1289`).
3. **Normalisation**, so that a type has one spelling:
   - `Read<Int>`, `Read<String>`, … (scalars, units, enums without payload) are the type itself;
   - `Read<List<E>>` is `ReadList<Read<E>>`, `Read<Map<K, V>>` is `ReadMap<K, Read<V>>`, and `Read<ReadList<E>>`
     is `ReadList<Read<E>>`: this is how `Read` and the existing views are one family;
   - `Read<Read<T>>` is `Read<T>`, `Read<T?>` is `Read<T>?`.
4. **Conversions.** `T` converts implicitly to `Read<T>` (and `Read<Sub>` to `Read<Base>`). `Read<T>` never converts to
   `T`, to `Any` or to an untyped parameter (the ordinary type errors `FLET1215` and `FLET1217`; `FLET1620` is reserved): that would hand out a writable reference. The display
   functions (`print`, `str`, `String(...)`, string interpolation) and `==` accept it. To get a `T` back, copy:
   `e.deepClone()` returns a `T` you own.
5. **Writes refused** (`FLET1289`): field assignment and compound assignment, `++`/`--`, `ref e.champ`, index
   assignment, the mutating members of `List` and `Map`.
6. **Methods.** Through a `Read<C>`, a method may be called only if the compiler can see that it does not change its
   object (`FLET1621` otherwise). The compiler infers it, with no annotation: a method is *reading* when its body
   assigns no field of `this` (directly or through a field path), passes no field and not `this` by `ref`, calls only
   reading methods on `this` and on its fields, calls no mutating `List`/`Map` member on a field, and passes `this`
   or a field to a function only through a `Read`/`readonly` parameter. The value a method returns through a
   `Read<C>` is itself seen as `Read` (`e.arme()` returns `Read<Arme>`), so a reading method cannot leak a writable
   field.
7. **Type tests.** `e is Boss` narrows a `Read<Entite>` to `Read<Boss>`; `e as Boss` gives a `Read<Boss>`.
8. **`clone` on a view.** `Read<C>.clone()` is refused (`FLET1627`): a shallow copy would hand out the nested
   objects writable. `deepClone()` is allowed and returns a `C` the caller owns. `ReadList<E>.clone()` is
   `List<E>` (the elements keep their `Read`), as `view[:]` already is.

### Interaction with the rest

- **`ref`, `clone`, `readonly` are mutually exclusive** on one parameter (`FLET1622`). `ref e: Read<T>` stays possible
  (replace the caller's view by another view).
- **Structs.** `readonly s: Vec3` forbids writing the callee's copy. A backend may pass such a struct by address
  instead of copying it: the language allows it, as §6.1 already does for a struct the callee never writes.
- **Closures** capture a `Read<T>` as a `Read<T>`: the rules follow the variable.
- **Generics.** `Read<T>` with `T` a type parameter allows only reads.
- **Zero cost.** `Read<T>` exists only in the checker. The bytecode, the typed IL, the C and the JavaScript of a
  function taking `Read<Entite>` are those of the same function taking `Entite`: no wrapper, no allocation, no
  indirection, the same pointer. The runtime contract of a `Read<T>` parameter is the contract of `T`. A test compiles
  both and compares the instructions and the generated C.

### `readonly` versus `ref`

`ref` gives the callee more power (rebind the caller's variable); `readonly` gives it less (no write at all). The
three modifiers read as a scale: `ref` (the callee may replace), nothing (the callee may modify), `readonly` (the
callee may only read), `clone` (the callee may modify its own copy).

## 4. Lints

- `FLET1625` (warning): `deepClone()` inside a loop or an `update`/`fixedUpdate`/real-time handler. Suggest cloning
  once outside, or `clone()`.
- `FLET1626` (hint): a parameter of class, `List` or `Map` type that the function never writes, never passes to a
  writing parameter and never calls a mutating method on: suggest `readonly`. Not reported for `ref` parameters,
  overrides and interface implementations (their signature is not theirs to change), nor for `extern` and exported
  binding functions.

Both are emitted by the compiler as diagnostics, so the language server and Flint show them. When Flint's rule set
lands on main (`origin/feat/fletvm-complete`), they become Flint rules with the same codes.

## 5. Diagnostics

| Code | Meaning |
|---|---|
| FLET1289 | write through a read-only view (existing code, extended to `Read<T>`) |
| FLET1215, FLET1217 | a `Read<T>` used where a writable `T`, `Any` or an untyped parameter is expected (`FLET1620` reserved) |
| FLET1621 | method that may modify its object called through a `Read<T>` |
| FLET1622 | `ref`, `clone`, `readonly` combined on one parameter |
| FLET1623 | `clone`/`deepClone` of a type that has no copy |
| FLET1624 | `clone` modifier on a type already copied or immutable |
| FLET1625 | warning: `deepClone` in a hot loop |
| FLET1626 | hint, from `frog check` only (`FletCompilation.ReportHints`): parameter could be `readonly` |
| FLET1627 | `clone()` of a `Read<C>` object: use `deepClone()` |
| FLET2013 | runtime: `deepClone` nested deeper than 1000 levels |

## 6. State on 2026-12-10, and what remains

Done in the C# compiler (`BytecodeCompiler.Copies.cs`, `BytecodeCompiler.ReadViews.cs`, `Parser.ParseParameter`):
everything above. VM, typed IL and native C agree on the four `copy-*` corpus programs. The web build runs the
record, List and Map cases; it has no classes yet, so class copies wait for it. `CopyControlTests` checks the codes,
the two lints, and that a program compiles to the same instructions, constants, type names and C with or without
`Read`/`readonly`.

Not done yet:

- **CCMEL / FletSelfHost.** The self-hosted parser does not know `clone`/`readonly` on parameters or the `Read`
  type, and the self-hosted compiler has no copy helpers. To port: the modifier loop of `ParseParameter`
  (`Tools/FletSelfHost/Parsing/Parser.flet`), `Read` erasure at the points where type names enter runtime metadata,
  then the helper synthesis. The helpers are written as Froglet snippets (`CopySnippet`) for Lists, Maps and records,
  so that part ports as text; class copies emit raw `CreateObject`/`GetObjectField`/`InitializeObjectField`.
- **Short lambdas.** `s -> e` and `ref s -> e` go through `Parser.ShortLambdas.cs` (from the iterator thread),
  not `ParseParameter`. `readonly`/`clone` there need `IsShortLambdaStart` and `ParseShortLambda`, and a `clone`
  parameter of an inline chain must be copied in `EmitApplyChainFunction`.
- **Flint.** Flint is not on main; FLET1625 and FLET1626 are compiler diagnostics (warning and hint) until it is.

## Open questions

- Keeping sharing and cycles in `deepClone` (a memo keyed by identity): needs an identity-keyed table in the native C
  runtime and in JavaScript (a `Map` over objects there is already by identity). Worth doing once the C backend
  has an `Any`-keyed map layout.
- `Read` for `Set`, `Deque` and the other collections: today `Read<Set<T>>` is refused rather than given a view.
