# How it works, and why

How `bounded_cache` decides what is a leftover, what to evict and when, and what it guarantees.

## The marker

A cache owns every file of the storage it is given. The one question at open is: were the files that are there
meant to be kept? The answer is one small file, `cache.keep`:

- A **keeping** cache (`options.keep`) writes the marker when it opens and never removes it. Its files survive
  `close` and a crash.
- A **temporary** cache writes no marker. If it closes normally it deletes its files; if the run dies first,
  the files remain *without a marker*.

So at open: files and no marker means leftovers of a run that died, and they are removed (`leftoversRemoved`).
Files with the marker are kept, and the limits are applied. A temporary cache that opens a folder a keeping
cache left can read it, and deletes it, marker included, when it closes.

```froglet run
import bounded_cache.{BoundedCache, CacheOptions};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
List<UInt8> bytes = [1, 2, 3];

var first = BoundedCache(storage, CacheOptions());
first.open();
first.put("a", bytes);
// The run dies here: no close.

var second = BoundedCache(storage, CacheOptions());
print("removed at open:", second.open(), storage.names());

var keepOptions = CacheOptions();
keepOptions.keep = true;
var third = BoundedCache(storage, keepOptions);
third.open();
third.put("b", bytes);
// This run dies too, but it asked to keep.
var fourth = BoundedCache(storage, keepOptions);
print("removed at open:", fourth.open(), storage.names());
```

```output
removed at open: 1 []
removed at open: 0 [cache.keep, b]
```

## Enforcing the limits

`enforce()` makes one pass over the files (the marker and protected names aside):

1. a file last written more than `maxAgeSeconds` ago is removed;
2. the others are sorted by last write, oldest first, and removed from the old end until the total is at most
   `maxBytes`.

It runs at `open`, after every `put`, and whenever the owner calls it (a log that writes its files itself calls
`cache.enforce()` at its own pace). "Age" and "oldest" come from the storage's `modified` and `now`: Unix time
for a real folder, the settable `clock` of a `MemoryStorage` in tests.

`protect(name)` takes a file out of both rules. The intended use is the file a log is writing right now: it is
also the most recently written, so it would go last anyway, but a ceiling smaller than one file would otherwise
remove it.

## Decisions

- **Leftover detection by absence of a marker**, rather than a lock file or a process id: nothing to clean up
  after a crash, nothing that depends on process ids being unique, and it works on any storage.
- **Whole files only.** The cache does not know what is inside a file. A log made of segment files loses its
  oldest segment and reports those records as dropped; that is why `append_log` is cut into segments.
- **Last-write time, not last-read time**: reading through the storage interface leaves no trace, and a history
  is aged by when it was recorded.

## Limits and guarantees

- A file the limits removed is absent (`get` returns -1); never partial.
- If the storage refuses a deletion, `open`, `put`, `enforce` and `close` return that refusal rather than
  pretend; the tests use a storage that refuses to delete.
- After `close()` every operation answers -4. Closing twice is fine.
- Two caches on one folder at once are not supported: each would evict the other's files by its own limits.
- A temporary cache opened on a folder holding files you care about **deletes them**. Give a cache a folder of
  its own.
- The size ceiling is enforced after a write, so the folder can pass it by one file for the length of a `put`.
