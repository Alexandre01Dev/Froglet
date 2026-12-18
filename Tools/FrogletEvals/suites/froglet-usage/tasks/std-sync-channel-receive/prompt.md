# Receive single values from a channel

`await channel.receive()` gives the next value itself: it waits while the channel is empty and fails with `ChannelClosed` once the channel is closed and drained. `next()` gives a `Received` record instead, for `for await`.

Signatures:
```froglet
module std.sync
export class Channel {
    init(capacity: Int = 0)
    fun send(value): Future<Void>
    fun receive()
    fun next(): Future<Received>
}
```

Output:
```text
ping then pong
1
```

Not: `var first = await channel.next()` — prints `Received(ping, false) then Received(pong, false)` instead of `ping then pong`.

Keywords: receive, Channel, await, recv, take, get, queue, message passing, std.sync
