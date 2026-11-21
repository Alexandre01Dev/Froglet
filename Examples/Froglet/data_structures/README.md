# Data structures in Froglet, by example

One runnable program per collection, each on a problem it is the right tool for. The full reference — every
operation's cost, memory per element, what a real-time callback may do — is [`Docs/collections.md`](../../../Docs/collections.md).

Run one from the repository root:

```bash
frog run Examples/Froglet/data_structures/02_deque_maze_bfs.flet          # the bytecode VM
frog run --il Examples/Froglet/data_structures/02_deque_maze_bfs.flet     # the typed IL tier
frog run --native Examples/Froglet/data_structures/01_list_undo_redo.flet # native C, through clang
```

| Example | Collection | The problem | Key costs |
|---|---|---|---|
| [`01_list_undo_redo.flet`](01_list_undo_redo.flet) | `List<T>` as an array and a stack | Undo and redo in a drawing editor | `add`, `pop`, `last`, `list[i]`: O(1); `contains`: O(n) |
| [`02_deque_maze_bfs.flet`](02_deque_maze_bfs.flet) | `Deque<T>` as a queue, and a sliding window | The shortest path through a maze (breadth-first search) | `pushBack`, `popFront`, both ends: O(1) |
| [`03_map_set_words.flet`](03_map_set_words.flet) | `Map<K, V>` and `Set<T>` | Word counts, a vocabulary, stop words, friends in common | lookup, insert, remove: O(1) expected |
| [`04_priority_queue_routes.flet`](04_priority_queue_routes.flet) | `PriorityQueue<T>` | Dijkstra's shortest routes, then a timer scheduler | `push`, `pop`: O(log n); `peek`: O(1) |
| [`05_sorted_map_race.flet`](05_sorted_map_race.flet) | `SortedMap<K, V>` and `SortedSet<T>` | Respawn at the last checkpoint (`floor`), a range of the track, a leaderboard | `get`, `set`, `floor`, `ceiling`: O(log n); `range`: O(log n + k) |
| [`06_slot_map_entities.flet`](06_slot_map_entities.flet) | `SlotMap<T>` | Enemies that spawn and die while a turret holds a handle to one | everything by handle: O(1); stale handles detected |
| [`07_persistent_history.flet`](07_persistent_history.flet) | `PersistentList<T>` and `PersistentMap<K, V>` | A document's whole edit history, time travel, value equality | `list[i]`, `set`: O(log₃₂ n); old versions shared, never copied |

## Which one?

- Indexed or iterated sequence, or a stack: **List**. A queue, or both ends: **Deque**. There is no Stack, Queue or
  LinkedList type: a List and a Deque do those jobs faster (contiguous memory, no node per element).
- Find by key: **Map**. "Seen it already?": **Set**. Both O(1) and in insertion order.
- Always the smallest or most urgent next: **PriorityQueue**.
- Keys in order, the nearest key, a range: **SortedMap** / **SortedSet** (a Map is faster when order does not matter).
- References to things that come and go: **SlotMap** (a plain index into a List would silently point at the wrong thing).
- A value that must never change under its holder, with cheap updated copies: **PersistentList** / **PersistentMap**.

## Where they run

Every example gives the same output on the VM and on the typed IL tier; that is checked on every test run, since each
example is also a program of the differential corpus (`Tests/Froglet.Corpus`, ids `example-ds-*`). The native C
backend runs `01_list_undo_redo.flet` today; the other collections are being added to it (`LILLYFRAME_STATUS.md`),
and until then `frog run --native` says which construct it does not compile yet.
