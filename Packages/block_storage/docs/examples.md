# Examples of `block_storage`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `interface Storage`

<!-- block_storage/block_storage.flet:10 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
print(storage.size("greeting"), storage.names());   // 2 [greeting]
```

```output
2 [greeting]
```

## `fun names(): List<String>`

<!-- block_storage/block_storage.flet:19 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
print(storage.names());   // [greeting]
```

```output
[greeting]
```

## `fun size(name: String): Int`

<!-- block_storage/block_storage.flet:29 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
print(storage.size("greeting"), storage.size("missing"));   // 2 -1
```

```output
2 -1
```

## `fun read(name: String, at: Int, count: Int, into: List<UInt8>): Int`

<!-- block_storage/block_storage.flet:40 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
List<UInt8> into = [];
print(storage.read("greeting", 1, 1, into), into);   // 1 [105]
print(storage.read("greeting", 1, 5, into), into);   // -2 [105]
```

```output
1 [105]
-2 [105]
```

## `fun write(name: String, at: Int, bytes: List<UInt8>): Int`

<!-- block_storage/block_storage.flet:53 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
print(storage.write("greeting", 0, hello));   // 2
print(storage.write("greeting", 2, hello), storage.size("greeting"));   // 2 4
print(storage.write("greeting", 9, hello));   // -2
```

```output
2
2 4
-2
```

## `fun truncate(name: String, size: Int): Int`

<!-- block_storage/block_storage.flet:64 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
print(storage.truncate("greeting", 1) >= 0, storage.size("greeting"));   // true 1
```

```output
true 1
```

## `fun remove(name: String): Int`

<!-- block_storage/block_storage.flet:74 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
print(storage.remove("greeting"), storage.remove("greeting"));   // 0 -1
```

```output
0 -1
```

## `fun modified(name: String): Int`

<!-- block_storage/block_storage.flet:84 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

var storage = MemoryStorage();
storage.clock = 1000;
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
print(storage.modified("greeting"), storage.modified("missing"));   // 1000 -1
```

```output
1000 -1
```

## `fun now(): Int`

<!-- block_storage/block_storage.flet:95 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

var storage = MemoryStorage();
storage.clock = 1000;
print(storage.now());   // 1000
```

```output
1000
```

## `fun storageErrorText(code: Int): String`

<!-- block_storage/block_storage.flet:105 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

print(storageErrorText(-1));   // no such file
```

```output
no such file
```

## `fun validName(name: String): Bool`

<!-- block_storage/block_storage.flet:132 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

print(validName("page-1.seg"), validName("a/b"), validName(".."));   // true false false
```

```output
true false false
```

## `class MemoryStorage : Storage`

<!-- block_storage/block_storage.flet:144 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

var storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("greeting", 0, hello);
List<UInt8> into = [];
storage.read("greeting", 0, 2, into);
print(storage.totalBytes(), storage.writes, storage.reads);   // 2 1 1
```

```output
2 1 1
```

## `fun totalBytes(): Int`

<!-- block_storage/block_storage.flet:267 -->
```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText, validName};

var storage = MemoryStorage();
List<UInt8> hello = [104, 105];
storage.write("a", 0, hello);
storage.write("b", 0, hello);
print(storage.totalBytes());   // 4
```

```output
4
```
