# bounded_cache

A cache folder with a ceiling on size and on age. What a crashed run left is removed at the next open; a
temporary cache is deleted at close.

```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = CacheOptions();
options.maxBytes = 100;
var cache = BoundedCache(storage, options);
cache.open();

List<UInt8> thirty = [];
for (i in 0..30) {
    thirty.add(i);
}
for (i in 0..6) {
    storage.clock = 1000 + i;                 // seconds; a real folder uses the system clock
    cache.put("thumbnail-${i}", thirty);
}
print(cache.totalBytes(), storage.names());

List<UInt8> into = [];
print(cache.get("thumbnail-0", into), cache.get("thumbnail-5", into));
print(cache.close(), storage.names());
```

```output
90 [thumbnail-3, thumbnail-4, thumbnail-5]
-1 30
3 []
```

## Install

```sh
frog add bounded_cache
```

## What it gives

`BoundedCache(storage, options)` owns every file of the storage it is given.

| Member | Does |
|---|---|
| `open()` | removes leftovers, applies the limits; the number of files removed |
| `storage` | the storage to hand to whatever writes the cache's files (a log, a list) |
| `put(name, bytes)`, `get(name, into)` | whole files, for simple uses; `put` applies the limits |
| `enforce()` | applies the limits now: too old first, then the least recently written until the size fits |
| `protect(name)`, `unprotect(name)` | a protected file is never removed by the limits |
| `totalBytes()`, `evicted`, `leftoversRemoved` | what the cache holds and what it removed |
| `close()` | deletes everything, unless the cache keeps |

`CacheOptions`: `maxBytes` (64 MiB; 0 = none), `maxAgeSeconds` (0 = none), `keep` (false).

## Temporary or kept

- **Temporary** (`keep` false, the default): files live as long as the run. `close` deletes them. If the run dies
  without closing, the next `open` finds files nobody asked to keep and removes them.
- **Kept** (`keep` true): `open` leaves a small marker file (`cache.keep`) in the folder; files stay at close and
  after a crash, and the next run finds them, minus what the limits remove.

The cache works through the storage interface only: the same code bounds a real folder (`file_storage`) and a
`MemoryStorage`. A file the limits removed is absent (`get` answers -1), never partial.
