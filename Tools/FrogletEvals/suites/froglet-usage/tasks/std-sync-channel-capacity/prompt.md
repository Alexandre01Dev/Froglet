# Make a sender wait while a bounded channel is full

`Channel(capacity: n)` holds at most n values, and `await channel.send(v)` waits while it is full: that is backpressure. `Channel()` with no capacity is unbounded and never makes a sender wait.

Signatures:
```froglet
module std.sync
export class Channel {
    init(capacity: Int = 0)
    fun send(value): Future<Void>
    fun receive()
}
```

Output:
```text
[sent 1, sent 2]
1
[sent 1, sent 2, sent 3]
```

Not: `Channel()` — prints `[sent 1, sent 2, sent 3, sent 4]` instead of `[sent 1, sent 2]`.

Keywords: bounded channel, capacity, backpressure, ArrayBlockingQueue, buffered channel, asyncio.Queue maxsize, std.sync
