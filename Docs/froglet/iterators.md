# Iterator chains: design note

**Status: design, 2026-12-10.** Branch `feat/iterator-chains`. The normative text is FROGLET_SPEC.md §8.1 once merged;
this note says why it is shaped this way and how each compiler lowers it.

## What the programmer writes

```flet
List<Int> scores = [3, 8, 1, 9, 4, 7];

Int total     = scores.filter(s -> s > 3).map(s -> s * 10).sum();      // 280
List<Int> top = scores.filter(s -> s >= 7).take(2).collect();             // [8, 9]
Bool anyZero  = scores.any(s -> s == 0);                                  // false
Int? first    = scores.find(s -> s % 2 == 0);                             // 8
var labelled  = scores.enumerate().map((i, s) -> "${i}:${s}");              // List<String>
Int dot       = xs.zip(ys).map((a, b) -> a * b).sum();
Int squares   = range(0, 1000).map(i -> i * i).sum();                     // no List is built
Map<String, Int> kept = prices.filter((name, price) -> price < 10);         // a Map source yields (key, value)
```

The adapters are methods of the collection itself, as in Kotlin: no `.iter()` / `.stream()` step. A chain that ends
in an adapter is collected (a `List`, or a `Map` for a two-value chain), so `xs.map(f)` reads as it does in every
other language; a chain that ends in a terminal (`sum`, `any`, `fold`...) allocates nothing.

### The vocabulary

**Sources.** `List<T>`, `ReadList<T>`, `Set<T>`, `Deque<T>` (one value per step), `Map<K, V>` (two: key and value, as
`for (key, value in map)`), and a call to the standard `range(start, end[, step])`, which a chain iterates as the
`for (i in start..end)` counter without building its List.

**Adapters** (lazy, one value or two flowing through):

| Adapter | In → out | Meaning |
|---|---|---|
| `map(f)` | 1 or 2 → 1 | `f(x)` / `f(k, v)` |
| `filter(p)` | n → n | keeps the steps where `p` is true |
| `take(n)` / `skip(n)` | n → n | the first `n` steps / all but the first `n` |
| `takeWhile(p)` / `skipWhile(p)` | n → n | stops at / starts at the first step where `p` is false |
| `enumerate()` | 1 → 2 | `(index, x)`, the index counting the steps that reach it, from 0 |
| `zip(other)` | 1 → 2 | `(x, y)` with `other` a List/ReadList/Deque/Set/range; stops at the shorter |
| `flatMap(f)` | 1 or 2 → 1 | `f` returns a List/ReadList/Set/Deque, whose values all flow on |

**Terminals** (eager, consume the chain):

| Terminal | Result | Notes |
|---|---|---|
| `collect()` / `toList()` | `List<T>`; `collect()` gives a `Map<K, V>` for two values | what a chain without a terminal gives |
| `toSet()` | `Set<T>` | one value only |
| `sum()` | `Int` or `Float` | `0` / `0.0` when empty; Int overflow as `+` reports it; a Float sum adds value k to lane k mod 8 and returns ((0+4)+(2+6))+((1+5)+(3+7)) of the lanes, on every backend |
| `count()` | `Int` | |
| `min()` / `max()` | `T?` | null when empty; numbers or Strings, as `sort()` orders them |
| `fold(init, f)` | type of `init` | `f(acc, x)` or `f(acc, k, v)` |
| `reduce(f)` | `T?` | null when empty |
| `any(p)` / `all(p)` | `Bool` | short-circuit |
| `find(p)` | `T?` | one value only; short-circuit |
| `forEach(f)` | `Void` | `forEach(ref s -> ...)` changes each element (below) |
| `retain(p)` | `Void` | keeps, in place, the elements where `p` is true; on the List itself |
| `replaceAll(f)` | `Void` | `list[i] = f(list[i])` for every element; on the List itself |

### Lambdas

`s -> e`, `(a, b) -> e`, `(s: Int) -> e`, `() -> e`, and `s -> { ...; last }` whose last expression is the value
(an explicit `return` works too). `fun(s) -> e` stays valid, and `=>` is an alias of `->` for older code. There is
no implicit `it` and no brace-only lambda: `{ it > 3 }` was weighed and refused, because `scores.filter { it > 3 }`
and `scores.filter({ it > 3 })` read like a block and a Map literal, and an undeclared name can collide with a
variable already in scope. A name is always declared before `->`.

### Changing the List in place

Copies are what a chain does not make: `map` and `filter` produce nothing until a terminal, and only `collect` /
`toList` / `toSet` build a collection. For the cases where the List itself should change, three terminals write it:

```flet
enemies.retain(e -> e.health > 0);               // drops the dead, no allocation
scores.replaceAll(s -> s * 2);
particles.forEach(ref p -> { p.x += p.vx; p.y += p.vy });   // struct elements, moved in place
```

`ref p` is the step's copy, written back after the body (copy-in, copy-out, as a C# binding's `ref` cell): it is
what lets the native C backend compile it today, where a reference into a List element (`ref var a = list[i]`) is
not emitted yet, and it keeps the body from holding a reference into storage that `add` could move. Each of these
writes is the one change the loop allows itself; the List's version is checked before it and taken again after it,
so a body that adds, removes or sorts is still `FLET2504`. Refused: a `ReadList` (it promises not to write), a Map
or range source, `retain`/`replaceAll` after an adapter, `ref` after `map`/`enumerate`/`zip`/`flatMap` (the value is
no longer an element) — all `FLET1352` — and `ref` outside `forEach` (`FLET1353`).

The adapters and the read-only terminals exist on every source; `retain`, `replaceAll` and `forEach(ref ...)` only on
a `List` (the rules above). Nothing else is added to a collection. The names already taken on a
collection (`length`, `contains`, `indexOf`, `last`, `sort`...) keep their meaning: `count()` is a chain terminal,
`length` the collection's size.

## Semantics

- **Lazy and fused, step by step.** One step of the source runs through every stage before the next step is read, as
  Rust's iterators and Java's streams do: `xs.map(f).filter(p).take(2)` calls `f` and `p` alternately and stops
  calling both once two steps passed. Nothing is evaluated for steps a `take`, `takeWhile`, `any`, `all` or `find`
  never reaches. This order is the observable contract on every backend.
- **Evaluated once, left to right.** The source first, then every argument that is not an inline lambda (a function
  value, `take`'s count, `zip`'s other source, `fold`'s initial value), then the loop.
- **The source is iterated as `for` iterates it**, with the same version rule: a lambda that adds to or removes from
  the collection being iterated is `FLET2504`, as the loop body would be.
- **No iterator value exists at run time.** A chain is a compile-time form. It cannot be stored half-built: assigning
  `xs.map(f)` stores the collected List. This is what keeps the feature free of generic classes, closures and
  generators (SPEC §17 keeps those out of 0.1).

## Typing

The checker types a chain as a tuple of one or two value types flowing between stages, never as a type a program can
name.

- **Lambda parameters take the step's types.** In `xs.map(x -> x * 2)` over a `List<Int>`, `x` is an `Int`
  without an annotation. This is the one place where an unannotated lambda parameter is typed from its context; it is
  sound because the lambda is inlined at that one use (below). An annotated parameter must accept the step's type
  (`FLET1216`).
- **Arity is checked.** A lambda taking one parameter after `enumerate()`, two over a List, or `find` on a two-value
  chain is `FLET1350` with the expected shape (`fun(index, value)`).
- **Results.** `map`'s output type is the type of its lambda's body (or the function type's result); `filter`'s
  predicate is a condition (Froglet truthiness, as `if`); `sum` needs numbers (`FLET1351` otherwise); `min`/`max` need
  orderable values (`FLET1249`, as `sort()`).
- **No generics needed.** A chain is resolved entirely by the checker, which already knows `List<T>`'s `T`; nothing
  needs a type parameter on a class or a generic lambda (§16.4 forbids both).

## Lowering: one compiler pass, every backend

Fusion happens once, in the bytecode compiler (`BytecodeCompiler.IteratorChains.cs`; ported to
`Tools/FletSelfHost/Compilation/BytecodeCompiler.flet` for CCMEL). The chain becomes **the bytecode of the `for` loop
a person would have written**:

```text
xs.filter(x -> x > 3).map(x -> x * 10).sum()

    acc = 0; c = xs; ver = version(c); i = 0
top: if !(i < count(c, ver)) goto end
    x = item(c, i, ver)
    if !(x > 3) goto next          // filter, inlined
    y = x * 10                     // map, inlined
    acc = acc + y                  // sum
next: i = i + 1; goto top
end: push acc
```

- **Inline lambdas** (`x -> e`, and `fun(x) { return e; }` with one return) are not closures: their parameters
  become locals of the enclosing function and their body is compiled in place. No closure is created, nothing is
  allocated, and captured variables are simply the enclosing locals.
- **Other function arguments** (a named function, a variable holding a function, a lambda with a longer body) are
  evaluated once into a local and called per step, as `f(x)` would be.
- **`take`, `skip`, `enumerate`, `zip`** are integer locals; `takeWhile` and `any`/`all`/`find` are a jump out of the
  loop; `skipWhile` a Bool local; `flatMap` an inner loop over the returned collection with its own version check;
  `range(...)` the counter loop of `for (i in a..b step s)`.
- **Terminals** are an accumulator local (`sum`, `count`, `fold`, `min`, `max`, `reduce`) or the `add`/`set` of a
  collection created before the loop (`collect`).

Because the result is ordinary bytecode — the same opcodes as a `for` — **the VM, typed IL, native C, the web build
and wasm need no new code**: each already compiles that loop, and the C backend's loop facts (bounded counters, no
overflow test on `i += 1`) apply unchanged. That is how the chain reaches the hand-written loop's cost: it *is* the
hand-written loop.

**CCMEL** compiles Froglet with FletSelfHost, the port of this compiler, so the same lowering is ported there
instruction for instruction. The self-host bytecode parity tests (the module and diagnostics from both compilers,
compared through the canonical dump) are what proves the two compilers fuse identically.

## Real time

A chain whose lambdas are all inline and whose terminal does not allocate (`sum`, `count`, `fold` of a scalar,
`min`, `max`, `reduce`, `any`, `all`, `find`, `forEach`) allocates nothing and is allowed in a real-time callback.
`collect`, `toList`, `toSet`, a chain collected implicitly, `flatMap` and a called function value are `FLET5004` there,
for the reasons a List literal and a dynamic call are.

## Backends and tests

- Corpus programs `iter-*` (Tests/Froglet.Corpus) run in the parity matrix of « Aligner tous les backends Froglet à
  100 % » on VM, IL, C, web, CCMEL and FletVm.
- `toSet()` and a `Set` source are refused by the web build as `Set` is today (`FLETJS`), nothing more.
- Bench (Tools/FrogletBenchmarks): a chain and the hand-written loop over 10 million Ints, native C at -O2, must take
  the same time within noise.

## Not in this version

- An iterator *value* (storing `xs.map(f)` lazily, returning one from a function): needs generators or generic
  classes, out of 0.1.
- Sources other than the ones listed (SortedSet, SortedMap, PersistentList, SlotMap, Strings): later, one by one.
- Three-value steps (`zip` after `enumerate`).
- Parallel chains: `std.workers` stays the way to use several cores.
