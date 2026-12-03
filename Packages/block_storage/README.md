# block_storage

The narrow storage interface the paged collections write through, and its in-memory implementation.

```froglet run
import block_storage.{Storage, MemoryStorage, storageErrorText};

Storage storage = MemoryStorage();
List<UInt8> hello = [104, 101, 108, 108, 111];
print(storage.write("greeting", 0, hello));

List<UInt8> into = [];
print(storage.read("greeting", 1, 3, into), into);
print(storage.size("greeting"), storage.names());
print(storageErrorText(storage.read("greeting", 3, 10, into)), into.length);
```

```output
5
3 [101, 108, 108]
5 [greeting]
the range is outside the file 3
```

## Install

```sh
frog add block_storage
```

## The interface

A `Storage` is a flat folder of named byte files:

| Member | Does |
|---|---|
| `names()` | the files' names |
| `size(name)` | size in bytes, -1 when missing |
| `read(name, at, count, into)` | appends exactly `count` bytes to `into`, or nothing |
| `write(name, at, bytes)` | writes at an offset (at most the end), creating and growing the file |
| `truncate(name, size)` | cuts a file down |
| `remove(name)` | deletes a file |
| `modified(name)` | when it was last written, in seconds on the storage's clock |
| `now()` | the storage's clock |

Every operation returns a count or a size, or a negative code (`storageErrorText`): -1 no such file, -2 range
outside the file, -3 the system refused, -4 closed, -5 name not allowed. Nothing throws.

## Implementations

- `MemoryStorage` (this package): files in memory, a clock tests can set (`clock`), counters of reads and writes.
  It is what examples use, since the browser playground has no disk.
- `FileStorage` (package `file_storage`): the files of one folder.
- Your own: implement the eight members. A host that keeps data elsewhere (a browser's IndexedDB, an
  application's own store) plugs in here, and the collections above do not change.
