# How it works, and why

How `file_storage` reaches files from Froglet, what the C side does, and what it guarantees.

## Why there is C in this package

Froglet's standard library has no file module yet. A package reaches the system through `extern`, Froglet's
C interface, and the C standard library alone is not enough: seeking needs a 64-bit offset, whose C type differs
between systems (`long` is 32 bits on Windows), and listing a folder has no portable C function at all. So the
package ships one C file, `csrc/file_storage.c`, about 250 lines, with a POSIX half and a Windows half, whose
functions take only fixed-width types. `frog install` compiles it for the machine it runs on; the manifest
declares the `ffi` capability so whoever adds the package sees that it runs native code.

## The C functions

| Function | Does |
|---|---|
| `fst_size(path)` | size of a regular file, or -1 |
| `fst_modified(path)` | modification time, Unix seconds |
| `fst_now()` | Unix time |
| `fst_read(path, at, buffer, length, skip)` | reads exactly `length - skip` bytes at `at` into `buffer + skip` |
| `fst_write(path, at, buffer, length)` | writes at `at`, creating the file; `at` beyond the end is refused |
| `fst_truncate(path, size)` | cuts the file |
| `fst_remove(path)` | deletes it |
| `fst_make_directory(path)`, `fst_remove_directory(path)` | the folder, with its parents; removed only when empty |
| `fst_count(directory)`, `fst_name(directory, index)` | the regular files of the folder |

Each returns a count or a size, or -1 (no such file), -2 (range), -3 (the system refused). Each call opens the
file, does its one thing and closes it. No handle outlives a call.

## The path of a read

`FileStorage.read(name, at, count, into)`:

1. checks the name (`validName`: no separator, no `..`), so the path stays inside the folder;
2. asks the file's size and refuses a range that is not inside it, **before** growing `into`: a `count` taken
   from a damaged file cannot allocate more than the file holds;
3. grows `into` by `count` zero bytes and passes the list to `fst_read` with the number of bytes to skip, so
   the C side writes directly after what `into` already held;
4. if the C side did not read everything (the file shrank in between), removes the bytes it added and returns
   the error. `into` is unchanged on any failure.

A write passes the list to `fst_write`, which opens the file for update (creating it if needed), seeks, writes
and closes; a failed `fclose` is reported as a failed write.

## Decisions

- **Stateless calls rather than open handles.** Opening a file costs microseconds; in exchange nothing can be
  left open, a crash leaks nothing, and closing a collection is only a matter of its own state. The collections
  read and write whole blocks, so calls are few.
- **C source, built at install, rather than prebuilt binaries.** One small file is easier to read and trust
  than a binary per platform, and `frog` already builds C for packages.
- **No `fsync`.** Data is handed to the operating system when the file is closed. A crash of the program loses
  nothing that was written; a power failure can.

## Limits and guarantees

- A name cannot leave the folder; the tests try `..`, separators and a drive prefix.
- Reads are all or nothing, as the interface requires.
- Paths longer than about a thousand bytes are refused.
- **Tested on Linux only.** The Windows half (wide-character paths converted from UTF-8, `_fseeki64`,
  `FindFirstFileW`) has not been compiled or run yet.
- Needs a host that allows native libraries (`frog run` does) and a C compiler at install time. It does not run
  in the browser playground: use `block_storage.MemoryStorage` there.
- Listing walks the folder once per name: fine for the tens of files a log makes, slow for thousands.
