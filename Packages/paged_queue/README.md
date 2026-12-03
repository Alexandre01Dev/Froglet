# paged_queue

A first-in, first-out queue whose backlog lives in storage: a long queue takes disk, not memory.

```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "jobs";
options.maxMemoryBytes = 32768;
var queue = PagedQueue(storage, intCodec(), options);

for (job in 0..50000) {
    queue.pushBack(job);
}
print(queue.length, queue.front(), queue.popFront(), queue.popFront(), queue.length);

queue.close();                                 // the position is saved
var again = PagedQueue(storage, intCodec(), options);
print(again.length, again.popFront());
```

```output
50000 0 0 1 49998
49998 2
```

## Install

```sh
frog add paged_queue
```

## What it gives

`PagedQueue(storage, codec, options)`: the codec and the options are `paged_list`'s.

| Member | Like | Does |
|---|---|---|
| `pushBack(value)` | `Deque.pushBack` | adds at the back |
| `popFront()` | `Deque.popFront` | removes and returns the front; throws when empty or unreadable |
| `tryPopFront()` | | the same as a `Result` |
| `front()` | `Deque.front` | reads the front without removing it |
| `length` | `Deque.length` | how many elements wait |
| `skipFront()` | | drops the front without reading it: the way past a damaged element |
| `sync()`, `close()` | | write what waits and save the position |

## What it guarantees

- **Order**: elements come out in the order they went in.
- **At least once across a crash**: the position is saved by `sync` and `close` (and every 1024 pops when storage
  can be freed). After a crash the queue restarts from the last saved position, so the elements popped since are
  delivered again; none is lost and none is skipped. Elements pushed and never synced are lost with the crash.
- **Never a wrong element**: a damaged page is an error from `popFront`; the element stays at the front until
  `skipFront`.
- **Bounded memory**: only the pages at the two ends are loaded, under `options.maxMemoryBytes`.
- **Storage is given back**: consumed log segments are deleted as the queue advances.

It is a queue only: no `pushFront`, no `popBack`, no indexing.
