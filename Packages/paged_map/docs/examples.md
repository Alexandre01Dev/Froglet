# Examples of `paged_map`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `class PagedMap`

<!-- paged_map/paged_map.flet:15 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
sizes.set(8, 8192);
sizes.remove(8);
print(sizes.length, sizes.at(7), sizes.containsKey(8));   // 1 4096 false
```

```output
1 4096 false
```

## `init(storage: Storage, keyCodec: PageCodec, valueCodec: PageCodec, options: PagedListOptions)`

<!-- paged_map/paged_map.flet:41 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var sizes = PagedMap(storage, intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
sizes.close();
var again = PagedMap(storage, intCodec(), intCodec(), PagedListOptions());
print(again.length, again.at(7));   // 1 4096
```

```output
1 4096
```

## `fun statusText(code: Int): String`

<!-- paged_map/paged_map.flet:124 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
print(sizes.statusText(-33));   // no such key
```

```output
no such key
```

## `fun failure(code: Int): Error`

<!-- paged_map/paged_map.flet:137 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
print(sizes.failure(-33));   // Error(PagedMapError): no such key (-33)
```

```output
Error(PagedMapError): no such key (-33)
```

## `fun set(key: Any, value: Any)`

<!-- paged_map/paged_map.flet:157 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 1);
sizes.set(7, 2);
print(sizes.length, sizes.at(7));   // 1 2
```

```output
1 2
```

## `fun containsKey(key: Any): Bool`

<!-- paged_map/paged_map.flet:175 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
print(sizes.containsKey(7), sizes.containsKey(8));   // true false
```

```output
true false
```

## `fun get(key: Any): Any?`

<!-- paged_map/paged_map.flet:187 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
print(sizes.get(7) == 4096, sizes.get(8) == null);   // true true
```

```output
true true
```

## `fun at(key: Any): Any`

<!-- paged_map/paged_map.flet:203 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
print(sizes.at(7));   // 4096
```

```output
4096
```

## `fun tryGet(key: Any): Result<Any, Error>`

<!-- paged_map/paged_map.flet:219 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
print(sizes.tryGet(7));   // Ok(4096)
print(sizes.tryGet(8));   // Err(Error(PagedMapError): no such key (-33))
```

```output
Ok(4096)
Err(Error(PagedMapError): no such key (-33))
```

## `fun remove(key: Any): Bool`

<!-- paged_map/paged_map.flet:245 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
print(sizes.remove(7), sizes.remove(7), sizes.length);   // true false 0
```

```output
true false 0
```

## `fun keys(): List`

<!-- paged_map/paged_map.flet:264 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 1);
sizes.set(3, 2);
sizes.set(7, 3);
print(sizes.keys());   // [7, 3]
```

```output
[7, 3]
```

## `fun copyInto(target: PagedMap)`

<!-- paged_map/paged_map.flet:282 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 1);
sizes.set(7, 2);
sizes.set(8, 3);
sizes.remove(8);
var compact = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.copyInto(compact);
compact.sync();
sizes.sync();
print(compact.length, compact.at(7), compact.storedBytes() < sizes.storedBytes());   // 1 2 true
```

```output
1 2 true
```

## `fun storedBytes(): Int`

<!-- paged_map/paged_map.flet:302 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
sizes.sync();
print(sizes.storedBytes() > 0);   // true
```

```output
true
```

## `fun memoryBytes(): Int`

<!-- paged_map/paged_map.flet:314 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var sizes = PagedMap(storage, intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
sizes.close();
var again = PagedMap(storage, intCodec(), intCodec(), PagedListOptions());
Int before = again.memoryBytes();
again.at(7);
print(again.memoryBytes() > before);   // true
```

```output
true
```

## `fun sync(): Int`

<!-- paged_map/paged_map.flet:330 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
sizes.set(8, 8192);
print(sizes.sync());   // 2
```

```output
2
```

## `fun close(): Int`

<!-- paged_map/paged_map.flet:359 -->
```froglet run
import paged_map.{PagedMap};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var sizes = PagedMap(MemoryStorage(), intCodec(), intCodec(), PagedListOptions());
sizes.set(7, 4096);
print(sizes.close(), sizes.closed);   // 0 true
```

```output
0 true
```
