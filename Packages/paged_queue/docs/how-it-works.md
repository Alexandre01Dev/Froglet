# How it works, and why

A `PagedQueue` is a `paged_list` and a position. This page says how pops, crashes and freed storage work.

## A list and a position

`pushBack` appends to the list. The queue keeps `head`, the index of the front element; `front` reads the
element at `head`, `popFront` reads it and adds one to `head`. `length` is the list's length minus `head`.
Because the list loads pages on demand under its memory ceiling, only two regions are in memory: the page being
filled at the back, and the page being consumed at the front.

## The saved position

`head` is saved in the file `<name>.head`, twelve bytes:

| Offset | Bytes | Content |
|---:|---:|---|
| 0 | 4 | low 32 bits of the position, little-endian |
| 4 | 4 | high 32 bits |
| 8 | 4 | Adler-32 of the first eight bytes |

It is written by `sync()`, by `close()`, and every 1024 pops when there is storage to free. At open, a file of
another size, or whose checksum does not match, counts as "no saved position": the queue starts from the oldest
element it still has.

## Crashes: at least once

Between two saves, pops only move `head` in memory. After a crash the queue restarts from the last saved
position, so the elements popped since then come out **again**, in the same order. Nothing is skipped and
nothing is lost, except elements pushed and never synced (the list's rule). A consumer that cannot do the same
work twice calls `sync()` after the work, or makes its work idempotent.

The opposite choice, saving the position at every pop, would cost a storage write per element; at-least-once
with a periodic save is the usual trade.

```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "jobs";
var queue = PagedQueue(storage, intCodec(), options);
for (job in 0..10) {
    queue.pushBack(job);
}
queue.popFront();
queue.popFront();
queue.sync();                          // position 2 is saved
queue.popFront();
queue.popFront();                      // jobs 2 and 3 are popped, and then the program dies

var restarted = PagedQueue(storage, intCodec(), options);
print(restarted.length, restarted.popFront(), restarted.popFront());
```

```output
8 2 3
```

## Giving storage back

The list's log is cut into segment files. When every element of the oldest segment is below `head`, the segment
is deleted (`PagedList.dropBefore`). The position is saved **first**: a saved position never points into
elements that were dropped.

## A damaged element

If the page at the front cannot be read, `popFront` throws (or `tryPopFront` returns the error) and `head` does
not move: the queue never hands out a wrong element or silently skips one. `skipFront()` is the explicit way
past it.

## Limits and guarantees

- First in, first out; at least once across a crash; never a wrong element.
- A queue only: no `pushFront`, `popBack` or indexing.
- One consumer and one producer in one runtime. Two processes on the same queue are not supported.
- Memory is bounded by `options.maxMemoryBytes` (the list's estimate); the backlog is bounded only by storage.
