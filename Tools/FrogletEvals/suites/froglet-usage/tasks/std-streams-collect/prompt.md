# Read a whole stream into a list

`await collect(stream)` waits for the stream to end and gives its items as a `List`. A stream is read once: collecting it a second time finds it already drained, so keep the list.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun streamOf<T>(items: List<T>, capacity: Int = 16): Stream<T>
export fun collect<T>(stream: Stream<T>): List<T>
```

Output:
```text
5 7
```

Not: `Float(sum) / Float((await collect(numbers)).length)` — the run fails with `FLET2032: A Future failed and nothing awaited it: FLET2002: Division by zero.`.

Keywords: collect, toList, streamOf, Stream, async iterable, Flow.toList, reactive stream, std.streams
