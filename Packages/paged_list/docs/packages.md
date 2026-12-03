# The paged collections, together

`paged_list` is one of nine packages that build on each other. This page says which rests on which and which
to pick; each package's own pages say how it works.

## The family

| Package | Is | Built on |
|---|---|---|
| `byte_buffer` | bytes in and out of a `List<UInt8>`, Adler-32 | nothing |
| `lz4_block` | LZ4 block compression | nothing |
| `block_storage` | the storage interface, and storage in memory | nothing |
| `file_storage` | the storage interface on real files | `block_storage` |
| `append_log` | an append-only log of byte records in checked blocks | `byte_buffer`, `lz4_block`, `block_storage` |
| `bounded_cache` | a folder bounded in size and age | `block_storage` |
| `paged_list` | a list paged to storage under a memory ceiling | `append_log` |
| `paged_queue` | a first-in first-out queue paged to storage | `paged_list` |
| `paged_map` | a map with its values paged to storage | `paged_list` |

**Which one.** A history or a time series you append to and scroll back through: `paged_list`. Work to hand
over in order, with a backlog that may grow large: `paged_queue`. Values looked up by key, too many or too large
to keep in memory: `paged_map`. Your own record format, or a journal of events: `append_log` directly. Files
that are only worth keeping while they are recent or small: `bounded_cache`, around any of the others. Each of
them writes through a `block_storage.Storage`: `file_storage.FileStorage` for a real folder, `MemoryStorage`
where there is no disk.

## How they stack

```text
your elements ──PageCodec (fory.encode, or your own)──► page bytes ──► append_log block (LZ4, checksums)
      ▲                 ▲                                                        │
      │          DeltaTransform (optional)                                       ▼
 PagedList  ◄── pages loaded on demand, least recently used evicted ◄── Storage (MemoryStorage | FileStorage)
      ▲
 PagedQueue (a list and a position)      PagedMap (three lists and the keys in memory)
```

## A history on disk, start to finish

On a host with files and the `fory` module, the pieces assemble like this:

```froglet
include fory;
import file_storage.{FileStorage};
import bounded_cache.{BoundedCache, CacheOptions};
import paged_list.{PagedList, PagedListOptions, PageCodec, DeltaTransform};

record Sample { pid: Int32, name: String, memory: Int, cpu: Float, time: Int }

// A temporary folder: cleaned if the last run crashed, deleted when this run closes it.
var cache = BoundedCache(FileStorage("/var/tmp/inspector/history"), CacheOptions());
cache.open();

var options = PagedListOptions();
options.maxMemoryBytes = 4194304;                     // 4 MiB of loaded pages
options.maxStoredBytes = 268435456;                   // 256 MiB on disk, then the oldest hour goes
options.delta = DeltaTransform(
    fun(previous: Sample, current: Sample): Sample { return current with { time: current.time - previous.time }; },
    fun(previous: Sample, stored: Sample): Sample { return stored with { time: previous.time + stored.time }; });
var history = PagedList(cache.storage, PageCodec(
    fun(items: List<Sample>): List<UInt8> { return fory.encode(items); },
    fun(bytes: List<UInt8>): Result<List<Sample>, Error> { return fory.decode<List<Sample>>(bytes); }), options);

history.add(Sample(pid: 4, name: "System", memory: 151552, cpu: 0.1, time: 1764763200000));
Sample newest = history.get(-1);                      // from memory
List lastMinute = history.slice(-12, history.length); // the last twelve, like history[-12:]
// …and when the user scrolls back: history.slice(first, first + 200), or paged_list.future.loadRange.

history.close();
cache.close();                                        // deletes the folder's files
```

The same code runs with `block_storage.MemoryStorage()` in place of the cache's storage where there is no disk.
