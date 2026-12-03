# How it works, and why

Why the paged collections talk to an interface instead of files, what the interface promises, and how the
in-memory implementation behaves.

## Why an interface

Froglet runs under several hosts. Some have files; the browser playground has none; an application may want
its data in its own store. The collections therefore never open a file: they call eight functions on a
`Storage`, and the program chooses which storage to give them. Tests and the examples on this site use
`MemoryStorage`; a program with a disk uses `file_storage.FileStorage`.

## The contract

A storage is a flat folder of named byte files.

| Member | Promise |
|---|---|
| `names()` | every file, in no particular order |
| `size(name)` | the size, or -1 |
| `read(name, at, count, into)` | appends **exactly** `count` bytes to `into` and returns `count`; or returns a negative code and leaves `into` untouched. Never a short read |
| `write(name, at, bytes)` | writes at `at`, which may be anywhere up to the end; creates the file; grows it when the write passes the end. A write beyond the end is refused (-2): files have no holes |
| `truncate(name, size)` | cuts down, never grows |
| `remove(name)` | deletes |
| `modified(name)` | when the file was last written, in seconds on the storage's clock |
| `now()` | that clock |

Codes: -1 no such file, -2 range outside the file, -3 the system refused, -4 closed, -5 name not allowed.

Three choices worth knowing:

- **Codes, not `Result` and not exceptions.** A storage is called from inner loops and from code that must
  compile on every Froglet backend; an `Int` is the one thing all of them carry.
- **All-or-nothing reads.** The callers read a block whose size they know. A read that returns "some" bytes
  would push a retry loop and a truncation check into each of them; here a short file is simply -2.
- **No handles.** There is no open or close: each call names its file. Nothing can leak, and "closing" a
  collection has nothing to release in the storage.
- **Names are checked** (`validName`): 1 to 120 characters, no `/`, `\` or `:`, not `.` or `..`. A storage
  cannot be talked into leaving its folder.

## `MemoryStorage`

A `Map` from name to `List<UInt8>`, and a second from name to modification time. `clock` is an `Int` the
program sets: tests move it forward to age files, which is how `bounded_cache`'s age limit is tested without
waiting. `reads` and `writes` count calls, which is how the tests of `paged_list` show that reading recent
elements touches no storage.

```froglet run
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
List<UInt8> bytes = [1, 2, 3, 4];
storage.clock = 100;
storage.write("a", 0, bytes);
storage.write("a", 2, bytes);              // overwrites two bytes, grows by two
List<UInt8> into = [];
storage.read("a", 0, storage.size("a"), into);
print(into, storage.modified("a"), storage.reads, storage.writes);
print(storage.write("a", 9, bytes), storage.write("../a", 0, bytes), storage.read("a", 4, 9, into));
```

```output
[1, 2, 1, 2, 3, 4] 100 1 2
-2 -5 -2
```

## Writing your own

Implement the eight members on a class (`class MyStorage : Storage`). What the collections rely on: reads are
all or nothing; a write at the end appends; after a successful write the bytes are what `read` returns; `size`
is exact. They do not rely on `modified` or `now` except `bounded_cache`.

## Limits and guarantees

- `MemoryStorage` holds everything in memory, at eight bytes or more per stored byte on the virtual machine: it
  is for examples, tests and hosts without a disk, not for saving memory.
- The interface has no "force to disk" and no locking. One writer per file is the caller's responsibility.
- Nothing in the interface is asynchronous: a storage call returns when it is done. The collections above cut
  their work into steps so a caller can spread it.
