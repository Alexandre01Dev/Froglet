# Merge several streams into one as items arrive

`merge([a, b])` yields the items of every stream in the order they arrive and ends when all have ended. Collecting one stream and then the other gives them one after the other instead.

Signatures:
```froglet
module std.streams
export record Stream<T>
export record Sink<T>
export fun generate<T>(producer: fun(Sink<T>): Future<Any>, capacity: Int = 16): Stream<T>
export fun push<T>(sink: Sink<T>, value: T)
export fun merge<T>(sources: List<Stream<T>>): Stream<T>
export fun collect<T>(stream: Stream<T>): List<T>
```

Output:
```text
[a0, b0, a1, a2, b1]
```

Not: `collect(a) then collect(b)` — prints `[a0, a1, a2, b0, b1]` instead of `[a0, b0, a1, a2, b1]`.

Keywords: merge, interleave, combine streams, Flow.merge, Observable.merge, select, fan-in, std.streams
