# Guarantees and limits

What `PagedList` promises when things go wrong, and what it does not. The tests named here are in
`paged_list_test.flet`.

## A read returns the element that was added, or an error

`tryGet` and `trySlice` return the error as a `Result`; `get`, `slice`, `each` and `last` throw it (code
`PagedListError`). There is no third outcome:

- **Damaged or truncated files.** Every page is checked by the log before it is decoded (lengths against the
  file, two checksums, exact uncompressed size), then the list checks that the codec returned exactly the
  page's element count. `testTruncatedFilesGiveAPrefixNeverAWrongValue` cuts the file at every byte;
  `testCorruptFilesGiveErrorsNeverAWrongValue` changes every byte: each index reads as its own value or as an
  error.
- **A codec that fails**: throws, returns an `Err`, returns something that is not a list, or a list of another
  length. All are the "codec" error, and nothing is loaded.
- **A dropped segment** (the storage ceiling, or a file removed from outside): "this part of the log was
  dropped".
- **A slice through a bad page** fails as a whole: no partial list.

## Sudden stop

- Full pages are written as they fill. `sync()` (or `flush()`, `close()`) also writes the page being filled.
- After a crash the list reopens with every element written: at most the elements added since the last full
  page or `sync` are missing. With the default page of 256 elements and no `sync`, that is up to 255 elements.
  None of the elements that are there is wrong, and indexes do not shift.
- Each `sync` that finds elements waiting writes a short page. Call it at quiet moments (a timer, a pause), not
  after every `add`.
- As for the log beneath: data is handed to the operating system, not forced to the physical disk.

## A storage that refuses writes

Nothing is lost: the page stays in memory and readable, `writeFailures` counts, and the next `add` or `sync`
writes it. While that lasts the memory ceiling cannot hold, since those pages exist nowhere else
(`testAStorageThatRefusesWritesLosesNothing`).

## Closing, and loads in progress

`close()` writes what waits, then every operation answers "closed": `add` throws, `tryGet` returns the error, a
`RangeLoad` in progress finishes with the "closed" code on its next `step` and gives no items, and a
`loadRange` Future fails. Closing twice is fine. Nothing is left open in the storage: `file_storage` keeps no
file handle between calls.

## Concurrent use

One runtime, one list object per log name. Froglet runs one thread per runtime, and asynchronous code shares
that thread, so two operations never interleave inside the list. Two `PagedList` objects (or two processes)
appending to the same name would overwrite each other's blocks; the checksums expose that at the next read,
they do not prevent it.

## Hosts without a disk

With `block_storage.MemoryStorage` the list works unchanged and its "storage" is memory: useful for examples
and tests (this site runs them that way), pointless for saving memory. A host with another store implements the
storage interface.

## Limits

- **Append-only.** No `removeAt`, `pop`, `clear` or assignment to an index.
- **The memory ceiling is the list's estimate**, not the process's measured memory, and needs room for two
  pages.
- **Not generic, no `[]`, no `for … in`**: `get(i)` returns `Any`, checked where it meets a typed variable.
  These are limits of Froglet today (classes take no type parameters and cannot define indexing or iteration).
- **Elements must be what the codec can encode.** With `fory`: records, enums, numbers, strings, lists and maps
  of those. A delta transform must undo itself exactly.
- **Speed on the virtual machine**: a first read of an old page costs tens of milliseconds there (see "Design
  decisions" for measurements). Use `beginRange` or `paged_list.future` to keep an interface moving.
- **Integrity, not secrecy or authenticity**: files are not encrypted, and Adler-32 does not stop someone who
  rewrites the file on purpose.
