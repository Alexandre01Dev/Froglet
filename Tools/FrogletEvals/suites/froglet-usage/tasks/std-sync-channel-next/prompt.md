# Read a channel step by step with next() and Received

`channel.next()` gives a `Received { value, done }`: check `done` before using `value`, since the step that says the channel ended carries a null value.

Signatures:
```froglet
module std.sync
export record Received { value: Any?, done: Bool }
export class Channel {
    fun next(): Future<Received>
}
```

Output:
```text
[1, 2]
```

Not: `values.add(step.value) before the done check` — prints `[1, 2, null]` instead of `[1, 2]`.

Keywords: next, Received, done, iterator protocol, async iterator, IteratorResult, manual loop, Channel, std.sync
