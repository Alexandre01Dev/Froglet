# Stop reading a stream so its producer stops

`cancel(stream)` tells whatever produces the stream to stop: its next `push` ends the producer quietly. Leaving a `for await` early without cancelling leaves the producer waiting on a full stream.

Signatures:
```froglet
module std.streams
export record Stream<T>
export fun cancel<T>(stream: Stream<T>)
```

Output:
```text
true
[producer stopped]
```

Not: `return true without cancel(numbers)` — prints `[]` instead of `[producer stopped]`.

Keywords: cancel, unsubscribe, dispose, stop producer, AbortController, Job.cancel, Stream, std.streams
