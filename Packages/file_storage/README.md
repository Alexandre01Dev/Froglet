# file_storage

`block_storage`'s interface on real files: each file of the storage is a file of one folder.

```froglet
import file_storage.{FileStorage};

var storage = FileStorage("/var/tmp/my-app/history");   // created with its parents
List<UInt8> bytes = [1, 2, 3];
storage.write("a.bin", 0, bytes);
print(storage.size("a.bin"), storage.names());
```

## Install

```sh
frog add file_storage
```

`frog` reports that the package runs native code and asks for the `ffi` capability: the file operations are a
small C file (`csrc/file_storage.c`, about 250 lines) built on the installing machine with the C compiler `frog`
finds. Nothing is downloaded.

## What it gives

`FileStorage(directory)` implements every member of `block_storage.Storage`, plus:

| Member | Does |
|---|---|
| `usable` | false when the folder could not be created; every operation then answers -3 |
| `removeDirectory()` | removes the folder once it is empty |

- Names are checked before they reach the system: no separator, no `..`, at most 120 characters. A name cannot
  leave the folder.
- A read checks the file's size before growing the destination list, so a length taken from a damaged file
  cannot make it allocate more than the file holds.
- Each call opens the file, does one thing and closes it. No handle stays open between calls: nothing to leak,
  nothing to close.
- `now()` and `modified()` are Unix time in seconds.

## Where it runs

Hosts that allow native libraries: `frog run` on the virtual machine, the IL tier and native C. Not the browser
playground, which has no disk: use `block_storage.MemoryStorage` there. The C file has a POSIX half and a Windows
half (wide-character paths from UTF-8); the Windows half has been compiled by nobody yet.
