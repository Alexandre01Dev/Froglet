# Offer a value to a full channel without waiting

`channel.trySend(v)` puts the value in only if there is room right now and returns whether it did; it never waits. `send` on a full channel does not fail: it waits.

Signatures:
```froglet
module std.sync
export class Channel {
    init(capacity: Int = 0)
    fun send(value): Future<Void>
    fun trySend(value): Bool
    fun size(): Int
}
```

Output:
```text
2 3
0
```

Not: `channel.send(value)` — prints `0 3` instead of `2 3`.

Keywords: trySend, offer, non-blocking send, try_send, drop when full, load shedding, Channel, std.sync
