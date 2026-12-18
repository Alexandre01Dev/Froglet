# Produce a stream from an async function with generate and push

`generate(producer, capacity)` runs `producer`, an async function of a `Sink<T>`, and `await push(sink, value)` waits while the stream is full. Without the `await`, the pushes past the capacity fail once the producer has returned.

Signatures:
```froglet
module std.streams
export record Stream<T>
export record Sink<T>
export fun generate<T>(producer: fun(Sink<T>): Future<Any>, capacity: Int = 16): Stream<T>
export fun push<T>(sink: Sink<T>, value: T)
```

Output:
```text
[5, 4, 3, 2, 1]
```

Not: `push(sink, n)` — the run fails with `FLET2032: A Future failed and nothing awaited it: StreamCancelled: Nothing reads this stream anymore.`.

Keywords: generate, push, Sink, generator, yield, async generator, Flow builder, emit, std.streams
