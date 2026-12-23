# Froglet collections

Froglet ships ten collections. This page says what each one costs, operation by operation, how much memory it keeps per
element, what a real-time callback (`game.update`, `game.fixedUpdate`) may do with it, and when to pick it over the
others. The language rules are in [`FROGLET_SPEC.md` §8](../FROGLET_SPEC.md#8-strings-and-collections); the
measurements behind the numbers are in [`Tools/FrogletBenchmarks/README.md`](../Tools/FrogletBenchmarks/README.md).

Complexities are for the reference runtime (the virtual machine and the typed IL tier, which share one implementation
of every collection). *n* is the number of elements, *k* the number of elements an operation returns. "Amortised"
means an occasional call costs more (an array doubling, a compaction) but any long sequence averages to the bound.
Hash-based bounds are *expected* bounds: they assume keys spread across hashes, which Froglet's deterministic hashes do
for ordinary keys. Memory is retained bytes per element at a million `Int` elements on 64-bit .NET, values themselves
excluded and growth slack included; every element stores one 24-byte Froglet value, and a collection's own overhead
comes on top. **RT** says whether the operation is allowed in a real-time callback; a refusal is `FLET5004` at compile
time.

## Which one?

| You need | Use | Why |
|---|---|---|
| An ordered sequence you index, append to, iterate | `List<T>` | One contiguous array: the cheapest to iterate and index. |
| A stack (last in, first out) | `List<T>` | `add` pushes, `pop()` pops, `last` peeks, all O(1). There is no Stack type. |
| A queue (first in, first out), or both ends | `Deque<T>` | A ring buffer: O(1) at both ends. `pushBack` then `popFront` is the queue. There is no Queue type. |
| Look up values by key | `Map<K, V>` | O(1) expected; keeps insertion order. |
| Membership: "have I seen this?" | `Set<T>` | O(1) expected; keeps insertion order. |
| Always take the smallest (or most urgent) next | `PriorityQueue<T>` | O(log n) push and pop, O(1) peek; ties in push order. |
| Keys in order, or "the nearest key at or below" | `SortedMap<K, V>` / `SortedSet<T>` | O(log n) with `floor`, `ceiling`, `range`; ordered iteration. |
| Things created and destroyed while others hold references | `SlotMap<T>` | O(1) by handle; a removed thing's handle is detected as stale. |
| A value that never changes, with cheap updated copies | `PersistentList<T>` / `PersistentMap<K, V>` | Structural sharing; equal contents are equal; usable in records. |
| A read-only view of a List or Map you own | `ReadList<T>` / `ReadMap<K, V>` | No copy; see [§5](../FROGLET_SPEC.md#5-values-and-types). |

## Rules every collection follows

- **Construction.** `[1, 2]` builds a List and `{a: 1}` a Map; every other collection is built with
  `Name<Args>()` or, its type arguments inferred, `Name()` (`Set<Int> seen = Set()`), and a declaration without an
  initializer holds an empty one. The persistent collections also take a source: `PersistentList(items)`.
- **Identity or value.** The mutable collections compare and hash by identity: two Sets with equal contents are two
  different Sets. The persistent collections are values: equal contents mean equal, and they can be record fields
  and Map keys.
- **Variance.** Mutable collections are invariant (`Set<Int>` is not a `Set<Number>`, since the receiver could add a
  Float); persistent collections are covariant in their elements or values, and a map's key type stays exact.
- **Mutation during iteration** of the same collection is `FLET2504`.
- **An empty end** — `pop`, `popFront`, `popBack`, `peek`, `front`, `back`, `last`, `first` on an empty collection — is
  `FLET2507`.
- **Real time.** Literals, constructions and declarations that build an empty mutable collection allocate, and so do
  growing operations (`add`, `push…`, `insert`, `set` on a map): all are `FLET5004` in a real-time callback. Reading,
  popping and iterating are allowed.
- **Backends.** Every collection runs identically on the virtual machine, on the typed IL tier and natively. The native C
  backend stores elements by type — an `Int` as an `int64_t`, a record of scalars as its value struct, a `String` or an
  object as a counted value — with the same data structures as the virtual machine, so iteration order, display, the
  `FLET2504` version rules and `SlotMap` handles are the same. It refuses, with `FLETC1513`, a bare gradual collection,
  an element type it has no layout for, sorted and persistent keys other than `Int` or `String`, and a persistent
  collection whose type can lead back to itself (its shared nodes are invisible to the cycle collector). The native
  programs of the frog written in Froglet have no `PersistentMap` and no `SlotMap` yet: building one that makes them
  gives the warning `FLETC1502`, and it stops where it does.

## Why there is no linked list

Because an array wins. A linked list allocates one node per element, scatters them through memory, and walks them by
following pointers, so iterating it is one cache miss per element where an array streams through contiguous memory.
Inserting in the middle is "O(1)" only once you are already holding the node, and finding the node is O(n) anyway.
On modern hardware a List, a Deque or a SlotMap beats it for almost every use.

It would also be wrong for Froglet's native memory model. The native backend reclaims memory by reference counting.
A doubly linked list is made of cycles (each node points at its neighbour, which points back), and reference counting
alone never frees a cycle, so the list would leak. Freeing a long singly linked chain would also recurse once per node
and overflow the stack. What people reach for a linked list to do has a better tool here: a Deque for both ends, a
SlotMap for stable references to things that come and go, a SortedMap for ordered insertion.

---

## `List<T>`

A growable array. Also the stack.

| Operation | Complexity | RT |
|---|---|---|
| `list[i]`, `list[i] = v` (negative `i` counts from the end) | O(1) | yes |
| `add(value)` | O(1) amortised | no |
| `pop()`, `last` | O(1) | yes |
| `removeAt(i)` | O(n − i) | no |
| `contains(value)`, `indexOf(value)` | O(n) | no |
| `list[a:b:s]` (a new List) | O(k) | no |
| `clear()` | O(n) | no |
| `sort()`, `sort(fun(a, b): Int)`: in place, stable | O(n log n), O(n) extra | no |
| `length` | O(1) | yes |
| `for (item in list)` | O(n), O(1) per item | yes |

`sort()` orders numbers or Strings (Strings by UTF-16 code unit, as SortedSet keys); anything else takes a comparator
that answers negative, zero or positive. See [§5](../FROGLET_SPEC.md#5-values-and-types).

**Memory:** 25 bytes per element (24 plus growth slack; up to 48 just after a doubling).
**Choose it** for any sequence you index or iterate, and as the stack: `add` to push, `pop()` to pop, `last` to peek.
**Note:** on the virtual machine an indexed write `list[i] = v` currently allocates a small reference cell per write;
it is a known defect, not part of the contract.

## `Map<K, V>`

An insertion-ordered hash map: CPython's compact dict (dense entries in insertion order) indexed by a Swiss table (one
control byte per slot, sixteen compared at once).

| Operation | Complexity | RT |
|---|---|---|
| `map[key]`, `get(key)`, `get(key, fallback)`, `containsKey(key)` | O(1) expected | yes |
| `set(key, value)`, `map[key] = value` | O(1) amortised, expected | no |
| `remove(key)` | O(1) amortised, expected | no |
| `clear()` | O(n) | no |
| `length` | O(1) | yes |
| `for (key in map)`, `for (key, value in map)`, in insertion order | O(n); the first step after removals compacts, O(n) once | yes |

**Memory:** 69 bytes per entry (a 56-byte dense entry plus its index slot, with slack).
**Choose it** for lookups by key. Keys compare by content for numbers, Strings, records and enums, and by identity for
objects and mutable collections. `map.set(key, value)` is allocation-free once the map has grown; `map[key] = value`
has the same reference-cell cost as a List's indexed write on the virtual machine.

## `Set<T>`

An insertion-ordered hash set on the same table as Map, without values.

| Operation | Complexity | RT |
|---|---|---|
| `contains(value)` | O(1) expected | yes |
| `add(value)` (returns whether it was absent) | O(1) amortised, expected | no |
| `remove(value)` | O(1) amortised, expected | no |
| `clear()` | O(n) | no |
| `length` | O(1) | yes |
| `for (value in set)`, in insertion order | O(n) | yes |

**Memory:** 52 bytes per element.
**Choose it** for membership and deduplication. Adding a value already present changes nothing, so it is not a
mutation during iteration. Members compare exactly as Map keys do: `1` and `1.0` are the same member.

## `Deque<T>`

A double-ended queue on a ring buffer. Also the queue.

| Operation | Complexity | RT |
|---|---|---|
| `pushFront(value)`, `pushBack(value)` | O(1) amortised | no |
| `popFront()`, `popBack()` | O(1) | yes |
| `front`, `back` | O(1) | yes |
| `deque[i]`, `deque[i] = v` (negative `i` counts from the back) | O(1) | yes |
| `clear()` | O(n) | no |
| `length` | O(1) | yes |
| `for (item in deque)`, front to back | O(n) | yes |

**Memory:** 25 bytes per element, as a List.
**Choose it** as the queue (`pushBack`, then `popFront`), for breadth-first searches, event and command buffers,
sliding windows, and anything that grows at one end while it shrinks at the other. A List would pay O(n) to take from
its front.

## `PriorityQueue<T>`

A binary min-heap of items keyed by a numeric priority.

| Operation | Complexity | RT |
|---|---|---|
| `push(item, priority)` | O(log n), amortised for growth | no |
| `pop()` (the lowest priority) | O(log n) | yes |
| `peek()` | O(1) | yes |
| `clear()` | O(n) | no |
| `length` | O(1) | yes |
| iteration | not supported (`FLET1219`): storage order is not pop order | — |

**Memory:** 42 bytes per element (the item, its priority as a Float, and its push sequence number).
**Choose it** for pathfinding frontiers (A\*, Dijkstra), schedulers and timers, and "always the next most urgent".
Equal priorities pop in the order they were pushed, so the order is the same on every run. Priorities are Ints or
Floats compared as `<` compares numbers; a NaN or non-number priority is `FLET3002`. For a highest-first queue, push
the negated priority.

## `SortedMap<K, V>` and `SortedSet<T>`

A mutable map ordered by key, and a set kept in order, on an in-memory B+tree with 64 keys per node: lookups are a
binary search inside a few cache lines per level rather than one pointer per comparison, and leaves are linked for
iteration.

| Operation | Complexity | RT |
|---|---|---|
| `get(key)`, `map[key]`, `containsKey(key)`, `contains(value)` | O(log n) | yes |
| `set(key, value)`, `map[key] = value`, `add(value)` | O(log n) | no |
| `remove(key)` | O(log n) | no |
| `first`, `last` | O(1) | yes |
| `floor(key)`, `ceiling(key)` (or `null`) | O(log n) | yes |
| `range(from, to)`: keys from `from` inclusive to `to` exclusive, as a PersistentList | O(log n + k) | no |
| `clear()` | O(1) | no |
| `length` | O(1) | yes |
| `for (key in map)`, `for (key, value in map)`, `for (value in set)`, ascending | O(n), O(1) per key | yes |

**Memory:** 68 bytes per SortedMap entry and 37 per SortedSet element, a quarter fewer than a red-black tree's 88
(measured against .NET's `SortedDictionary`); keys loaded in ascending order fill their nodes, about 52 bytes.
**Choose them** when order matters: timelines and schedules by time, leaderboards, "the last checkpoint before this
position" (`floor`), buckets by coordinate, everything between two values (`range`). Keys are all numbers or all
Strings: numbers compare exactly (an Int against a Float by value), Strings ordinally. A key type that cannot be
ordered is `FLET1249`; a NaN, another kind of value, or a key of the other kind at run time is `FLET2508`. For lookups
alone, a Map is faster: O(1) against O(log n).

## `SlotMap<T>`

A slot map with generational handles, the game-engine standard for entities, bullets and particles.

| Operation | Complexity | RT |
|---|---|---|
| `insert(value)` → handle | O(1) amortised | no |
| `get(handle)` (`T?`, `null` when stale), `slots[handle]` (`FLET2509` when stale) | O(1) | yes |
| `contains(handle)` | O(1) | yes |
| `set(handle, value)`, `slots[handle] = value` | O(1) | yes |
| `remove(handle)` | O(1) | yes |
| `handleAt(i)` (the handle of the i-th value in iteration order) | O(1) | yes |
| `clear()` (every handle becomes stale) | O(n) | no |
| `length` | O(1) | yes |
| `for (value in slots)` | O(n), no holes | yes |

**Memory:** 42 bytes per value (the value, its slot, and the slot's generation, position and free-list link).
**Choose it** when other code keeps references to things that come and go. A handle is an `Int` packing the slot
index and its generation, and is never `0`, which can mean "no handle". Removing a value bumps its slot's generation,
so a handle kept afterwards is *stale*, detected instead of silently reaching whatever reuses the slot, and a slot
whose generation would wrap is retired rather than reused. Removal moves the last value into the hole, which is why it
is O(1) and iteration never skips a hole; iteration order is insertion order only until the first removal.

## `PersistentList<T>`

An immutable list with structural sharing: Clojure's persistent vector, a 32-way trie of leaves plus a tail.

| Operation | Complexity | RT |
|---|---|---|
| `list[i]` (negative `i` counts from the end) | O(log₃₂ n): at most 7 levels | yes |
| `last` | O(1) | yes |
| `add(value)` → a new list | O(1) amortised: copies the 32-element tail, sometimes one path | no |
| `set(i, value)` → a new list | O(log₃₂ n) | no |
| `removeLast()` → a new list | O(1) amortised | no |
| `contains(value)` | O(n) | no |
| `PersistentList(source)` from a List, Set, Deque or PersistentList | O(n) | no |
| `==`, hashing | O(n) | yes, but it allocates working memory, as record equality does |
| `length` | O(1) | yes |
| `for (item in list)` | O(n) | yes |

**Memory:** 25 bytes per element, like a List. Each update allocates what it copies: building a list one `add` at a
time allocates about 486 bytes per element in all; `PersistentList(items)` builds it in bulk for about 50.
**Choose it** for values that must not change underneath their holder: undo histories (keep every version, pay only
for what changed), snapshots per frame for replays or rollback, and record fields that should stay records. Every old
version stays valid. An indexed write, or an update whose result is dropped (`list.add(3);`), is `FLET1259`:
write `list = list.add(3)`.

## `PersistentMap<K, V>`

An immutable map with structural sharing: a hash array mapped trie in the canonical CHAMP layout.

| Operation | Complexity | RT |
|---|---|---|
| `map[key]`, `get(key)`, `get(key, fallback)`, `containsKey(key)` | O(log₃₂ n) | yes |
| `set(key, value)`, `remove(key)` → a new map | O(log₃₂ n) | no |
| `PersistentMap(source)` from a Map or PersistentMap | O(n log₃₂ n) | no |
| `==`, hashing | O(n log₃₂ n), O(n) | yes, but it allocates working memory, as record equality does |
| `length` | O(1) | yes |
| `for (key in map)`, `for (key, value in map)` | O(n); the first iteration of a map value flattens it once | yes; that first iteration allocates once |

**Memory:** 71 bytes per entry; each `set` allocates the path it copies, about 1.5 KB at a million entries.
**Choose it** where a PersistentList would be chosen, for keyed data. It iterates in an order fixed by its keys'
hashes rather than by insertion; Froglet's hashes are deterministic, so that order is the same on every run (except
for Function and Error keys, which hash by identity). Two maps with the same entries are equal, and iterate alike,
whatever order built them.

## Persistent collections are not read-only views

`ReadList<T>` and `ReadMap<K, V>` are *views*: the List or Map itself, seen through a type that cannot change it. Whoever
holds the mutable collection can still change it, and the view sees every change; a view compares by identity. A
`PersistentList` or `PersistentMap` is a *value* that nobody can change: a view is a promise about a reference, a
persistent collection a promise about the data.
