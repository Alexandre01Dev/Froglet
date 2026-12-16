# Run an action for each item of a stream

`await forEach(stream, action)` calls the action with each item in order, awaiting an async action before reading the next; the code after it runs once the stream has ended.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun forEach<T>(stream: Stream<T>, action: fun(T): Future<Any>)
```

Output:
```text
hello Ada
hello Alan
hello Grace
done
```

Not: `forEach(names, ...) without await` — the run fails with `FLET2032: A Future failed and nothing awaited it: FLET2033: await and then need a Future, but found Null.`.

Keywords: forEach, for each, subscribe, collect, consume, Stream, Flow.collect, std.streams
