# Examples of `bounded_cache`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `class CacheOptions`

<!-- bounded_cache/bounded_cache.flet:16 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var options = CacheOptions();
options.maxBytes = 100;
options.maxAgeSeconds = 3600;
options.keep = true;
var cache = BoundedCache(MemoryStorage(), options);
print(cache.open());   // 0
```

```output
0
```

## `class BoundedCache`

<!-- bounded_cache/bounded_cache.flet:35 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = CacheOptions();
options.maxBytes = 5;
var cache = BoundedCache(storage, options);
cache.open();
List<UInt8> bytes = [1, 2, 3];
storage.clock = 1;
cache.put("a", bytes);
storage.clock = 2;
cache.put("b", bytes);
print(storage.names(), cache.evicted);   // [b] 1
```

```output
[b] 1
```

## `init(storage: Storage, options: CacheOptions)`

<!-- bounded_cache/bounded_cache.flet:66 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var cache = BoundedCache(MemoryStorage(), CacheOptions());
print(cache.opened);   // false
```

```output
false
```

## `fun markerName(): String`

<!-- bounded_cache/bounded_cache.flet:79 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var cache = BoundedCache(MemoryStorage(), CacheOptions());
print(cache.markerName());   // cache.keep
```

```output
cache.keep
```

## `fun open(): Int`

<!-- bounded_cache/bounded_cache.flet:90 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
List<UInt8> bytes = [1, 2, 3];
storage.write("left-by-a-crash", 0, bytes);
var cache = BoundedCache(storage, CacheOptions());
print(cache.open(), storage.names());   // 1 []
```

```output
1 []
```

## `fun protect(name: String)`

<!-- bounded_cache/bounded_cache.flet:134 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = CacheOptions();
options.maxAgeSeconds = 60;
var cache = BoundedCache(storage, options);
cache.open();
List<UInt8> bytes = [1, 2, 3];
storage.clock = 1000;
cache.put("a", bytes);
cache.put("b", bytes);
cache.protect("a");
storage.clock = 2000;                        // both files are now too old
print(cache.enforce(), storage.names());   // 1 [a]
```

```output
1 [a]
```

## `fun unprotect(name: String)`

<!-- bounded_cache/bounded_cache.flet:154 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = CacheOptions();
options.maxAgeSeconds = 60;
var cache = BoundedCache(storage, options);
cache.open();
List<UInt8> bytes = [1, 2, 3];
storage.clock = 1000;
cache.put("a", bytes);
cache.put("b", bytes);
cache.protect("a");
storage.clock = 2000;                        // both files are now too old
print(cache.enforce(), storage.names());   // 1 [a]
cache.unprotect("a");
print(cache.enforce(), storage.names());   // 1 []
```

```output
1 [a]
1 []
```

## `fun totalBytes(): Int`

<!-- bounded_cache/bounded_cache.flet:176 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var cache = BoundedCache(MemoryStorage(), CacheOptions());
cache.open();
List<UInt8> bytes = [1, 2, 3];
cache.put("a", bytes);
cache.put("b", bytes);
print(cache.totalBytes());   // 6
```

```output
6
```

## `fun enforce(): Int`

<!-- bounded_cache/bounded_cache.flet:201 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = CacheOptions();
options.maxAgeSeconds = 60;
var cache = BoundedCache(storage, options);
cache.open();
List<UInt8> bytes = [1, 2, 3];
storage.clock = 1000;
cache.put("a", bytes);
storage.clock = 1030;
print(cache.enforce(), storage.names());   // 0 [a]
storage.clock = 2000;
print(cache.enforce(), storage.names());   // 1 []
```

```output
0 [a]
1 []
```

## `fun put(name: String, bytes: List<UInt8>): Int`

<!-- bounded_cache/bounded_cache.flet:282 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var cache = BoundedCache(MemoryStorage(), CacheOptions());
cache.open();
List<UInt8> bytes = [1, 2, 3];
print(cache.put("a", bytes));   // 3
```

```output
3
```

## `fun get(name: String, into: List<UInt8>): Int`

<!-- bounded_cache/bounded_cache.flet:316 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var cache = BoundedCache(MemoryStorage(), CacheOptions());
cache.open();
List<UInt8> bytes = [1, 2, 3];
cache.put("a", bytes);
List<UInt8> into = [];
print(cache.get("a", into), into);   // 3 [1, 2, 3]
print(cache.get("missing", into));   // -1
```

```output
3 [1, 2, 3]
-1
```

## `fun close(): Int`

<!-- bounded_cache/bounded_cache.flet:339 -->
```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var cache = BoundedCache(storage, CacheOptions());
cache.open();
List<UInt8> bytes = [1, 2, 3];
cache.put("a", bytes);
print(cache.close(), storage.names());   // 1 []
```

```output
1 []
```
