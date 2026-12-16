# Use a first-in, first-out queue

`Deque<T>` is the queue: `pushBack` to enqueue and `popFront` to dequeue. There is no separate Queue type, and `popBack` takes the newest element instead.

Output:
```text
Kat
Mo
Ada
```

Not: `queue.popBack()` to dequeue — prints `Ada` / `Mo` / `Kat` instead.

Keywords: queue, FIFO, Deque, ArrayDeque, enqueue, dequeue, poll, offer, collections.deque, shift
