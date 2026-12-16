# Keep only the last item of each burst with debounce

`debounce(source, quiet)` lets an item through once `quiet` has passed with no newer one, so a burst comes out as its last item; when the source ends, the waiting item comes out at once.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun debounce<T>(source: Stream<T>, quiet: Duration): Stream<T>
export fun collect<T>(stream: Stream<T>): List<T>
```

Output:
```text
[fro, frog, frogs]
```

Not: `throttle(keys, 50ms)` — prints `[f, frog, frogs]` instead of `[fro, frog, frogs]`.

Keywords: debounce, burst, search as you type, quiet period, RxJS debounceTime, lodash debounce, Stream, std.streams
