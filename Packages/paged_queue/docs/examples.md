# Examples of `paged_queue`, one per public declaration

Every example of the package's doc comments, as a program you can run. `frog publish` runs each one
and compares what it prints with the output shown, so this page cannot drift from the code. It is
written by `Packages/tools/doc-examples.py` from the sources: change the doc comment, not this page.

## `class PagedQueue`

<!-- paged_queue/paged_queue.flet:14 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
queue.pushBack(2);
queue.pushBack(3);
print(queue.length, queue.popFront(), queue.front(), queue.length);   // 3 1 2 2
```

```output
3 1 2 2
```

## `init(storage: Storage, codec: PageCodec, options: PagedListOptions)`

<!-- paged_queue/paged_queue.flet:37 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "jobs";
var queue = PagedQueue(storage, intCodec(), options);
queue.pushBack(1);
queue.pushBack(2);
queue.popFront();
queue.close();
var again = PagedQueue(storage, intCodec(), options);
print(again.length, again.front());   // 1 2
```

```output
1 2
```

## `fun status(): Int`

<!-- paged_queue/paged_queue.flet:95 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
print(queue.status());   // 0
```

```output
0
```

## `fun statusText(code: Int): String`

<!-- paged_queue/paged_queue.flet:105 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
print(queue.statusText(-32));   // the queue is empty
```

```output
the queue is empty
```

## `fun failure(code: Int): Error`

<!-- paged_queue/paged_queue.flet:118 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
print(queue.failure(-32));   // Error(PagedQueueError): the queue is empty (-32)
```

```output
Error(PagedQueueError): the queue is empty (-32)
```

## `fun pushBack(value: Any)`

<!-- paged_queue/paged_queue.flet:128 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
queue.pushBack(2);
print(queue.length, queue.front());   // 2 1
```

```output
2 1
```

## `fun front(): Any`

<!-- paged_queue/paged_queue.flet:155 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
queue.pushBack(2);
print(queue.front(), queue.length);   // 1 2
```

```output
1 2
```

## `fun popFront(): Any`

<!-- paged_queue/paged_queue.flet:173 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
queue.pushBack(2);
print(queue.popFront(), queue.popFront(), queue.length);   // 1 2 0
```

```output
1 2 0
```

## `fun tryPopFront(): Result<Any, Error>`

<!-- paged_queue/paged_queue.flet:191 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
print(queue.tryPopFront());   // Ok(1)
print(queue.tryPopFront());   // Err(Error(PagedQueueError): the queue is empty (-32))
```

```output
Ok(1)
Err(Error(PagedQueueError): the queue is empty (-32))
```

## `fun skipFront(): Bool`

<!-- paged_queue/paged_queue.flet:210 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
queue.pushBack(2);
print(queue.skipFront(), queue.front(), queue.length);   // true 2 1
```

```output
true 2 1
```

## `fun sync(): Int`

<!-- paged_queue/paged_queue.flet:240 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var storage = MemoryStorage();
var options = PagedListOptions();
options.name = "jobs";
var queue = PagedQueue(storage, intCodec(), options);
queue.pushBack(1);
queue.pushBack(2);
print(queue.sync(), storage.size("jobs.head"));   // 2 12
```

```output
2 12
```

## `fun close(): Int`

<!-- paged_queue/paged_queue.flet:267 -->
```froglet run
import paged_queue.{PagedQueue};
import paged_list.{PagedListOptions};
import paged_list.codecs.{intCodec};
import block_storage.{MemoryStorage};

var queue = PagedQueue(MemoryStorage(), intCodec(), PagedListOptions());
queue.pushBack(1);
print(queue.close(), queue.closed);   // 0 true
```

```output
0 true
```
