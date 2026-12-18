# Let at most one item through per interval with throttle

`throttle(source, interval)` lets the first item through, then only items that come at least `interval` after the last one let through; the others are dropped.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun throttle<T>(source: Stream<T>, interval: Duration): Stream<T>
export fun collect<T>(stream: Stream<T>): List<T>
```

Output:
```text
[1, 4]
```

Not: `debounce(clicks, 100ms)` — prints `[3, 5]` instead of `[1, 4]`.

Keywords: throttle, rate limit, throttleTime, sample, drop, lodash throttle, clicks, Stream, std.streams
