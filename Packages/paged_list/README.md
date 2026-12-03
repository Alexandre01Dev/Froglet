# paged_list

A list that grows without growing in memory. `PagedList` has the members of a `List` and keeps only its newest
pages in memory; older pages are written to a storage and read back when asked for, under a memory ceiling given
at construction.

```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec, intDelta};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.maxMemoryBytes = 65536;               // the ceiling
options.delta = intDelta();                   // store differences: good for timestamps and counters
var history = PagedList(storage, intCodec(), options);

for (second in 0..100000) {
    history.add(1764763200 + second * 5);     // a timestamp every five seconds
}
print(history.length, "elements,", history.memoryBytes() <= 65536, storage.totalBytes(), "bytes stored");

print(history.get(0), history.get(-1), history.slice(50000, 50003));
print(history.tryGet(100000));
print("few pages in memory:", history.loadedPages() < 10, "- some read back from storage:", history.pageLoads > 0);
```

```output
100000 elements, true 18466 bytes stored
1764763200 1765263195 [1765013200, 1765013205, 1765013210]
Err(Error(PagedListError): index out of range (-31))
few pages in memory: true - some read back from storage: true
```

## Install

```sh
frog add paged_list
```

## From `List` to `PagedList`

| `List<T>` | `PagedList` |
|---|---|
| `List<Sample> history = [];` | `var history = PagedList(storage, codec, options);` |
| `history.add(sample)` | the same |
| `history.length` | the same |
| `history[i]`, `history[-1]` | `history.get(i)`, `history.get(-1)` |
| `history.last` | `history.last()` |
| `history[a:b]` | `history.slice(a, b)`: a real `List`, bounds read the same way |
| `for (sample in history) { … }` | `history.each(fun(sample) { … })`, or `eachInRange(a, b, …)` |
| `removeAt`, `pop`, `clear`, `history[i] = x` | none: a paged list is append-only |

The declaration changes; `add` and `length` do not. Indexing, slicing and `for` are spelled as methods because
Froglet has no operator overloading and no iteration protocol for classes yet, and the class is not generic
(`get` returns `Any`, checked where it meets a typed variable: `Sample s = history.get(i);`) because Froglet
classes cannot take type parameters yet. Both are limits of the language, written down in the handover of this
work; when they are lifted, `history[i]` and `PagedList<Sample>` can be added without changing what is stored.

## Reads that can fail

Reading an old element reads a file. `get` and `slice` throw an `Error` with code `PagedListError` when that
fails; `tryGet` and `trySlice` return it as a `Result`. A page that cannot be trusted (a damaged or truncated
file, a dropped segment, a closed list, a codec that fails) is always an error, never a wrong value.

## Without waiting on the disk

```froglet
import paged_list.future.{loadRange, loadRangeThen};

var rows = await loadRange(history, first, first + 200);          // a Future<List>
loadRangeThen(history, first, first + 200, fun(result: Result<List, Error>) { … });
```

Both read one page per turn of the host's scheduler, so an interface draws between pages; closing the list
meanwhile ends the load with the "closed" error. On a backend without `Future`, drive it yourself:
`var load = history.beginRange(a, b);` then `load.step()` once per frame until it returns true; `load.code` and
`load.items` hold the outcome.

## Elements to bytes: the codec

A `PageCodec` is two functions: a page (a `List` of elements) to bytes, and back.

```froglet
include fory;
record Sample { pid: Int32, name: String, memory: Int, cpu: Float, time: Int }

var codec = PageCodec(
    fun(items: List<Sample>): List<UInt8> { return fory.encode(items); },
    fun(bytes: List<UInt8>): Result<List<Sample>, Error> { return fory.decode<List<Sample>>(bytes); });
```

With the host's `fory` module (Apache Fory XLang, driven by the compiler's record metadata) that is all a record
type needs. Where there is no `fory` module, `paged_list.codecs` has `intCodec`, `floatCodec` and `bytesCodec`
in plain Froglet, and `byte_buffer` is there to write your own.

**Delta.** `options.delta = DeltaTransform(forward, backward)` stores each element of a page as its difference
from the previous one: `forward(previous, current)` returns what is stored, `backward(previous, stored)` returns
the element. For a record, subtract the fields that move slowly (`current with { time: current.time -
previous.time }`). `intDelta()` is the transform for plain `Int` elements.

**LZ4.** Each page is compressed by the log (`options.compress`, on by default).

Measured on a simulated process history (150 processes sampled every 5 s for 2 h, 216 000 samples of
`{ pid, name, memory, cpu, time }`; `Packages/measurements`):

| Layers | Bytes per sample | Of raw |
|---|---:|---:|
| raw fixed-width fields | 40.3 | 100 % |
| Fory | 32.8 | 81 % |
| Fory + delta (time) | 27.8 | 69 % |
| Fory + LZ4 | 10.1 | 25 % |
| Fory + delta + LZ4 | 5.6 | 14 % |

## Options

| Option | Default | Meaning |
|---|---:|---|
| `maxMemoryBytes` | 8 MiB | ceiling on the memory of loaded pages, as the list estimates it |
| `pageElements` | 256 | elements per page: the unit written, read and evicted |
| `memoryFactor` | 4 | memory counted per encoded byte of a loaded page |
| `maxStoredBytes` | 0 (none) | ceiling on storage; past it the oldest log segment is dropped |
| `segmentBytes` | 4 MiB | size of a log segment: what `maxStoredBytes` drops at a time |
| `compress` | true | LZ4 |
| `name` | `"list"` | the log's name in the storage |
| `delta` | none | a `DeltaTransform` |

**The memory ceiling is an estimate.** Froglet code cannot measure its own values, so the list counts a loaded
page as its encoded size times `memoryFactor`, plus 48 bytes per element, and keeps that sum under
`maxMemoryBytes` (`memoryBytes()` reads it). Check the factor against the host's real measurements for your
element type. The ceiling needs room for two pages: the one being filled is always in memory, and a read needs
its page.

**Durability.** A full page is written when it fills. `sync()` / `flush()` also write the page being filled, as a
short page; `close()` does that and closes. After a crash the list reopens with everything written: at most the
elements added since the last full page or `sync` are missing, and none is wrong.

## Other members

`firstAvailable()`, `dropBefore(index)`, `storedBytes()`, `segmentCount()`, `loadedPages()`, `pageLoads`,
`pageEvictions`, `writeFailures`, `status` and `statusText(code)`, `toList()`.

## Not in scope

Changing or removing elements, sorted access, and other shapes. `paged_queue` covers first-in first-out. A map
with its values on disk is not written yet; trees and graphs on disk are out of scope for these packages.
