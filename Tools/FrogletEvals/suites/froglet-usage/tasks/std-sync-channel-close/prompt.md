# Close a channel and still read what it holds

After `close()`, the values already buffered stay readable and `for await` ends after them; a `send` fails with the error `ChannelClosed`, which a `try` around the await catches.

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
[ChannelClosed, a, b]
```

Not: `await channel.send("c") with no try` — the run fails with `FLET2032: A Future failed and nothing awaited it: ChannelClosed: This Channel is closed.`.

Keywords: close, ChannelClosed, closed channel, drain, Go close, end of stream, Channel, std.sync
