# Send values through a channel and read them until it closes

A `Channel` carries values between async functions; `for await (value in channel)` reads them in order and ends only once the channel is closed and empty, so the producer must call `close()`.

Signatures:
```froglet
module std.sync
export class Channel {
    init(capacity: Int = 0)
    fun send(value): Future<Void>
    fun close()
}
```

Output:
```text
[10, 20, 30, 40]
true
```

Not: `produce without channel.close()` — prints nothing at all instead of `[10, 20, 30, 40]`: the run ends with the work still waiting.

Keywords: Channel, for await, producer consumer, Go channel, BlockingQueue, asyncio.Queue, close, std.sync
