# Keep only some items of a stream with filter

`filter(source, keep)` keeps the items for which `keep` returns true, in order, as Java's `Stream.filter` and Python's `filter` do: it does not remove them.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun filter<T>(source: Stream<T>, keep: fun(T): Bool): Stream<T>
```

Output:
```text
[ERROR disk full, ERROR timeout]
```

Not: `filter(lines, fun(line: String): Bool { return !line.startsWith("ERROR") })` — prints `[INFO start, INFO retry]` instead of `[ERROR disk full, ERROR timeout]`.

Keywords: filter, where, predicate, Stream, Flow.filter, Observable.filter, keep, std.streams
