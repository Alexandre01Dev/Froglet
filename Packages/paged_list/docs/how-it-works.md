# How it works

What a `PagedList` keeps in memory, what it writes, how the memory ceiling is held, and what happens when a
program goes back through its history. The [overview](index.md) shows how to use it.

## Pages

The list cuts its elements into **pages** of `pageElements` (256 by default). There is one page being filled,
the **tail**, which is an ordinary `List` in memory. When it is full it is **sealed**: turned into bytes and
handed to an append-only log (package `append_log`), one log record per page. A sealed page never changes.

```text
index:      0 ………… 255 | 256 ……… 511 | 512 ……… 767 | 768 … 801
            page 0       page 1        page 2        tail (in memory, being filled)
            in storage   in storage    in storage
            └── some of the sealed pages are also loaded in memory, under the ceiling ──┘
```

## From a page to bytes on disk

Sealing a page goes through three layers, each optional except the codec:

1. **Delta** (`options.delta`): element *k* is replaced by `forward(element k-1, element k)`; the first element
   of the page stays as it is, so every page can be decoded alone.
2. **Codec** (`PageCodec.encode`): the page, a `List`, becomes a `List<UInt8>`. With the host's `fory` module
   this is `fory.encode(items)`: Apache Fory XLang, driven by the compiler's record metadata, the type's name
   written once per page.
3. **Log block**: `append_log` wraps the bytes in a block with its lengths and two Adler-32 checksums, and
   LZ4-compresses it when that makes it smaller. The block layout is described byte by byte in `append_log`'s
   "How it works".

The page's **key** in the log packs two numbers: the index of its first element times 1 048 576, plus its
element count. Because the log keeps each block's key in its header, the list finds where every page starts by
reading block headers only.

Reading a page back undoes the layers in reverse: block checks and LZ4, `PageCodec.decode`, then
`backward(previous, stored)` from the first element on. The list then checks that it got exactly the number of
elements the key announced; a codec that returns anything else is an error.

## What is in memory

| In memory | Size |
|---|---|
| the tail | up to `pageElements` elements |
| loaded pages | as many as fit under `maxMemoryBytes` |
| the page index | two integers per page (first index, count) |
| the log's index | seven integers per page |
| the log's last block | one page, encoded |

Everything else is in storage. A list of a million elements in pages of 256 keeps about 3900 index entries.

## How the memory ceiling is held

Froglet code cannot ask how large a value is, so the list **estimates**: a loaded page counts as its encoded
size (before compression) times `memoryFactor` (4 by default), plus 48 bytes per element. The tail counts as its
element count times the average of the pages sealed so far. `memoryBytes()` is the sum.

After every operation that can raise it (an `add`, a page seal, a page load), while the sum is above
`maxMemoryBytes` the list drops the **least recently used** loaded page. Dropping costs nothing: a sealed page
is already in storage. A page whose write was refused by the storage is the exception: it exists nowhere else,
so it is kept until it is written (see `writeFailures`).

Two consequences:

- The ceiling holds on the list's own count. How close that count is to the process's real memory depends on
  the elements; measure once on the host and set `memoryFactor`.
- The ceiling needs room for the tail and one page. Below that, the list keeps those two and stays above the
  ceiling.

This example shows the count staying under the ceiling while pages go to storage:

```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.maxMemoryBytes = 20000;
options.pageElements = 100;
var list = PagedList(storage, intCodec(), options);
Int highest = 0;
for (i in 0..50000) {
    list.add(i);
    if (list.memoryBytes() > highest) {
        highest = list.memoryBytes();
    }
}
print("highest count:", highest, "of", options.maxMemoryBytes);
print("pages written:", list.pageStarts.length, "- loaded now:", list.loadedPages(), "- evicted:", list.pageEvictions);
```

```output
highest count: 19995 of 20000
pages written: 500 - loaded now: 3 - evicted: 497
```

## Going back through the history

By default the pages in memory are the newest: a page stays loaded after it is sealed, and the oldest loaded
pages are the first evicted as new ones arrive. Reading recent elements touches no storage.

When the program asks for an old element (`get(i)`, a `slice`, an iteration):

1. A binary search of the page index finds the page; if it is loaded, its use time is refreshed and the element
   is returned.
2. Otherwise the page's block is read from storage (one read), checked, uncompressed and decoded, and the page
   joins the loaded ones as the most recently used.
3. If that passes the ceiling, the least recently used pages are dropped, which at that moment are the newest
   sealed pages the program is no longer looking at. The tail is never dropped.

Scrolling further back repeats this page by page. Coming forward again reloads the newer pages the same way.
Reading the neighbours of an element costs nothing: they are in the page just loaded.

```froglet run
import paged_list.{PagedList, PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.maxMemoryBytes = 20000;
options.pageElements = 100;
var list = PagedList(storage, intCodec(), options);
for (i in 0..50000) {
    list.add(i * 2);
}
Int before = storage.reads;
print(list.get(49990), "- storage reads:", storage.reads - before);
print(list.get(120), "- storage reads:", storage.reads - before);
print(list.get(121), list.get(199), "- storage reads:", storage.reads - before);
print(list.get(49990), "- storage reads:", storage.reads - before, "- pages loaded:", list.loadedPages());
```

```output
99980 - storage reads: 0
240 - storage reads: 1
242 398 - storage reads: 1
99980 - storage reads: 1 - pages loaded: 3
```

## A range without waiting

`beginRange(start, end)` returns a `RangeLoad`; each `step()` reads at most one page and returns true when the
range is complete or has failed. `slice` simply calls `step` in a loop. `paged_list.future` calls it once per
turn of the host's scheduler, so other work runs between two pages; closing the list in between ends the load
with the "closed" error. The result is all or nothing: `items` is filled only when every page was read.

## Reopening

Creating a `PagedList` on a storage that already holds its log opens the log (block headers only), unpacks each
page's key into its first index and count, and continues: the length is the last page's first index plus its
count. No page is read. A page whose key cannot be read (its segment was dropped, or its block header was
damaged) is marked gone; reading its elements is an error and the others keep their indexes.

## The storage ceiling

With `maxStoredBytes`, after each page write the list asks the log to drop its oldest segment while the total is
above the ceiling. `firstAvailable()` then moves forward; `length` and every index stay what they were.
