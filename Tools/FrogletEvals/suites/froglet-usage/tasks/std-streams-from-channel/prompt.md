# Turn a channel into a stream

`fromChannel(channel)` reads what is sent on a std.sync `Channel` as a `Stream<T>`; write the stream's type where you keep it. The stream ends when the channel is closed, so close it.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun fromChannel<T>(channel: Channel): Stream<T>
export fun map<A, B>(source: Stream<A>, transform: fun(A): B): Stream<B>
export fun collect<T>(stream: Stream<T>): List<T>
```

Output:
```text
[HEY, YOU]
```

Not: `the same without channel.close()` — prints nothing at all instead of `[HEY, YOU]`: the run ends with the work still waiting.

Keywords: fromChannel, Channel to stream, adapter, Flow from channel, receiveAsFlow, Stream, std.streams
