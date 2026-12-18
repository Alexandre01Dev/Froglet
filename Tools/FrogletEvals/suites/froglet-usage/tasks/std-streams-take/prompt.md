# Take the first few matching items of a stream

`take(source, count)` ends after `count` items and cancels what feeds it. Filter first, then take: taking first keeps the first `count` items before any are dropped.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun filter<T>(source: Stream<T>, keep: fun(T): Bool): Stream<T>
export fun take<T>(source: Stream<T>, count: Int): Stream<T>
```

Output:
```text
[4, 8]
[6]
```

Not: `filter(take(numbers, count), isEven)` — prints `[]` instead of `[4, 8]`.

Keywords: take, limit, first n, head, Stream, Flow.take, Observable.take, std.streams
