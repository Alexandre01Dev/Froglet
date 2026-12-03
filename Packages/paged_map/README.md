# paged_map

A map whose values live in storage. `PagedMap` has the members of a `Map` and keeps in memory only its keys and,
for each, where its value is; values are read back a page at a time, under a memory ceiling.

```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "sizes";
options.maxMemoryBytes = 32768;
var sizes = PagedMap(storage, intCodec(), intCodec(), options);    // a codec for keys, one for values

for (pid in 0..20000) {
    sizes.set(pid, pid * 4096);
}
sizes.set(7, 1);
sizes.remove(8);
print(sizes.length, sizes.at(7), sizes.get(8) == null, sizes.at(19999), sizes.containsKey(8));

sizes.close();
var again = PagedMap(storage, intCodec(), intCodec(), options);
print(again.length, again.at(7), again.tryGet(8));
```

```output
19999 1 true 81915904 false
19999 1 Err(Error(PagedMapError): no such key (-33))
```

## Install

```sh
frog add paged_map
```

## From `Map` to `PagedMap`

| `Map<K, V>` | `PagedMap` |
|---|---|
| `map.set(key, value)` | the same |
| `map.get(key)` (`V?`) | the same (`Any?`) |
| `map[key]` | `map.at(key)`: throws when the key is missing |
| `map.containsKey(key)`, `map.remove(key)`, `map.length` | the same (`remove` answers whether the key was there) |
| `for (key in map)` | `for (key in map.keys())`: first-insertion order, like a `Map` |
| `map[key] = value` | `map.set(key, value)` |

`tryGet(key)` returns a `Result`: the value, "no such key", or the reason a page could not be read. A damaged
value page is an error, never a wrong value. Keys are Strings or numbers.

## How it is stored, and what that costs

Three `paged_list`s: the values, the key of every operation in order, and for each operation the index of its
value (-1 for a removal). Opening the map reads the keys and operations once and rebuilds the key index.

- **Memory**: every key stays in memory (a `Map` entry each); values do not. `options.maxMemoryBytes` bounds the
  loaded value pages (`memoryBytes()`), not the keys.
- **Nothing is rewritten**: a replaced or removed value keeps its place in storage. `copyInto(other)` writes the
  current content into another map; copy into a fresh one and switch to it to give the space back.
- **Crash**: an operation is believed at the next open only if its value, its key and its entry were all written,
  so a crash leaves each operation whole or absent. `sync()` writes everything waiting; `close()` does too.
- **Opening** costs one pass over the keys: proportional to the number of operations ever made, not to the
  number of keys. A damaged key or operation page fails the open (`status`), rather than guess.

Other members: `keys()`, `storedBytes()`, `memoryBytes()`, `status`, `statusText(code)`.

## Not in scope

Ordered access (`floor`, `range`), and trees or graphs on disk.
