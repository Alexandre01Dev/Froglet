# std.streams

Typed asynchronous streams over bounded channels, written in Froglet. A `Stream<T>` is the reading end of a bounded
`Channel` that a producer, or an operator's own task, fills: a slow reader makes the producer wait, errors travel
down to the reader, and cancelling travels up to the producer.

## Use it

```froglet
include std.streams;
```

or import only the names a file uses, as the spec does:

```froglet
import std.streams.{ Stream, Sink, generate, push, debounce, map, forEach }
```

It is Froglet source that comes with `std` on every host: there is nothing to add to a project.

```froglet
import std.streams.{ Stream, Sink, generate, push, debounce, map, forEach }

fun main() {
    var keys = generate(fun(sink: Sink<String>) {
        await push(sink, "h");
        await push(sink, "he");
        await sleep(100ms);
        await push(sink, "hey");
    });
    var lengths = map(debounce(keys, 50ms), fun(text: String) => text.length);
    await forEach(lengths, fun(n) { print(n); });        // 2 at 50ms, then 3 when the keys end
}
main().detach();
```

`Stream<T>` is a generic record, so the operators are module functions: `map(filter(...), ...)` reads inside out, and
one stage per line reads best.

## Sources

| Function | Gives |
|---|---|
| `streamOf(items, capacity = 16)` | the items of a List, in order |
| `generate(producer, capacity = 16)` | what `producer`, an async function of a `Sink<T>`, pushes; the stream ends when it returns |
| `push(sink, value)` | puts a value in a generated stream, waiting while it is full |
| `fromChannel(channel)` | what is sent on a std.sync `Channel`, until it is closed |

## Reading

| Function | Does |
|---|---|
| `for await (item in stream)` | reads item by item (import `Received` from std.sync with it, as for a Channel) |
| `forEach(stream, action)` | calls `action` with each item; an async action is awaited before the next item |
| `collect(stream): List<T>` | reads the whole stream into a List |
| `cancel(stream)` | stops reading: whatever produces the stream stops at its next push |

## Operators

Each operator is a stage with its own task and a buffer of 16.

| Function | Gives |
|---|---|
| `map(stream, transform)` | `transform` applied to each item, in order |
| `filter(stream, keep)` | the items for which `keep` returns true |
| `mapAsync(stream, transform, concurrency)` | an async `transform` with at most `concurrency` running at once; results in the order of the items |
| `take(stream, count)` | the first `count` items, then the end; what feeds it is cancelled |
| `merge(streams)` | the items of every stream as they come; it ends when all have, and fails with the first that fails |
| `debounce(stream, quiet)` | an item once `quiet` has passed without a newer one: a burst comes out as its last item |
| `throttle(stream, interval)` | the first item, then only items at least `interval` after the last one let through |

Time is the host clock's, so a test clock times `debounce` and `throttle` exactly.

## Backpressure, errors and cancelling

- **Backpressure:** a reader that reads slowly leaves the stages in front of it full, and the producer's next `push`
  waits. Nothing is dropped, except by the operators that drop by design (`filter`, `debounce`, `throttle`).
- **Errors travel downstream:** a producer or transform that fails ends the stream with its error, which the reader
  gets after the items already delivered; the stages upstream are cancelled.
- **Cancelling travels upstream:** `cancel`, `take` and a failure close the stages that feed them, whose next `push`
  fails with `StreamCancelled`, which ends a `generate` producer quietly.
- An impossible setting (a capacity or concurrency below one, a negative count, a quiet period or interval of zero or less) is
  the error `StreamError`.

## Capability

None.

## Where it runs

std.streams is Froglet source, compiled with the program that uses it, and it runs on the bytecode
VM. Typed IL refuses a module that uses it (FLETIL1407), which then stays on the VM; native C refuses async code
(FLETC1502, FLETC1503). The spec, §10.5, gives the full rules.
