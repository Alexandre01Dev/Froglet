# Call an async function on each item, a few at a time

`mapAsync(source, transform, concurrency)` runs at most `concurrency` async transforms at once and keeps the items' order. `map` with an async function would give a stream of Futures (`[<future>]` when collected).

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun mapAsync<A, B>(source: Stream<A>, transform: fun(A): Future<B>, concurrency: Int): Stream<B>
```

Output:
```text
[30, 60, 40, 50]
all four at once: true
```

Not: `mapAsync(items, lookupPrice, 1)` — prints `all four at once: false` instead of `all four at once: true`.

Keywords: mapAsync, concurrency, parallel map, flatMapMerge, mapAsync Akka, Promise.all, bounded concurrency, std.streams
