# How it works, and why

A `PagedMap` is three paged lists and an in-memory index of keys. This page says how operations are stored, how
the map is rebuilt at open, and what that design costs.

## Three lists

| List | One element per | Holds |
|---|---|---|
| `<name>.values` | `set` | the value |
| `<name>.keys` | `set` or `remove` | the key of the operation |
| `<name>.operations` | `set` or `remove` | the index of the value in the values list, or -1 for a removal |

In memory: `index`, a `Map` from each key the map holds to the index of its current value.

- `set(key, value)` appends the value, then the key, then the value's index, and points `index[key]` at it.
- `get(key)` looks the key up in `index` and reads that element of the values list: a page load at most.
- `remove(key)` appends the key and -1, and removes the key from `index`.
- `containsKey` and `length` never touch storage.

Nothing is rewritten: a replaced or removed value stays where it is, unreferenced.

## Opening: replaying the operations

The map reads the keys and operations lists from the start, 1024 at a time, and applies each operation to
`index`. An operation whose value index is beyond the end of the values list is ignored.

That last rule is the crash rule. A `set` writes three things, values first. If the program dies in between,
the next open sees an operation without its value (ignored), or a key without its operation (not reached: the
replay stops at the shorter of the two lists). So each operation is whole or absent.

```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "ages";
var map = PagedMap(storage, intCodec(), intCodec(), options);
map.set(1, 10);
map.set(2, 20);
map.set(1, 11);
map.remove(2);
map.close();

var again = PagedMap(storage, intCodec(), intCodec(), options);
print(again.keys(), again.at(1), again.containsKey(2));
// Four operations were replayed; three values are stored, one of them current.
print(storage.names());
```

```output
[1] 11 false
[ages.values.000001.seg, ages.keys.000001.seg, ages.operations.000001.seg]
```

## Decisions

- **Keys in memory.** A lookup structure on disk (a B-tree, a hash file) needs in-place updates and their crash
  handling; an append-only design with the keys in a `Map` is small and exact. It fits maps whose values are
  the heavy part.
- **Two codecs.** Keys and values are different types; each list is encoded as a page of one type, which is
  what a codec such as `fory.encode` handles best.
- **No compaction in place.** `copyInto(other)` writes the current content into another map. Rewriting in place
  would need the map to move data under its own index and survive a crash halfway.

## Limits and guarantees

- A value read is the value last set for that key, or an error; a damaged value page never yields a value.
- A damaged page of keys or operations fails the open (`status`): the map does not guess which keys existed.
- Memory: every key, plus the loaded value pages under `options.maxMemoryBytes`.
- Opening costs a pass over every operation ever made. A map that is updated heavily should be copied into a
  fresh one from time to time.
- Keys are Strings or numbers. One writer, one runtime.
