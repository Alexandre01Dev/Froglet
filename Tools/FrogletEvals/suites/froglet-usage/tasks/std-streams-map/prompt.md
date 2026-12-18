# Transform every item of a stream with map

`map(source, transform)` returns a new stream of the transformed items; the source is not changed, so use what `map` returns. Operators are module functions: `map(stream, f)`, not `stream.map(f)`.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun map<A, B>(source: Stream<A>, transform: fun(A): B): Stream<B>
export fun collect<T>(stream: Stream<T>): List<T>
```

Output:
```text
[12, 3, 120]
```

Not: `map(prices, ...) then return prices` — prints `[2.5, 100]` instead of `[12, 3, 120]`.

Keywords: map, transform, select, Stream, Flow.map, Observable.map, Rx, std.streams
