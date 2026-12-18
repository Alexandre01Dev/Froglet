# std.streams

Source: Bundled/std.streams/project.pad. Typed streams over bounded channels with backpressure: map, filter, mapAsync, take, merge, debounce, throttle. Modules: `std.streams`. Tiers: vm.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.streams/streams.flet (exported declarations):

- `record Stream<T> { next: fun(): Future<Received>, cell: StreamCell }`: An asynchronous sequence of T: read it with for await (item in stream), or collect(stream). Reading it twice from two places shares the items between the readers, as two receivers share a Channel. Examples: `std-streams-foreach`, `std-streams-map`.
- `record Sink<T> { cell: StreamCell }`: The producing end that generate hands its producer: push(sink, value) waits while the stream is full. Examples: `std-streams-generate`, `std-streams-merge`.
- `class StreamCell`: The state behind a Stream. It belongs to std.streams: use the functions of this module, not its members.
  - `var channel: Channel`
  - `var failure: Error? = null`
  - `var cancelled: Bool = false`
  - `var upstream: List = []`
  - `init(channel: Channel)`
  - `fun next(): Received`: The next item, or the end; at the end of a stream that failed, its error.
  - `fun complete()`
  - `fun fail(error: Error)`: Ends the stream with error, which its reader gets after the items already buffered, and stops what feeds it.
  - `fun cancel()`: Stops the stream: its producer's next push fails, which ends the producer quietly, and so on upstream.
  - `fun cancelUpstream()`
  - `fun settle(error: Error)`: The end of a stage's task: a push refused because this stream was cancelled is a normal end, not an error.
- `fun streamOf<T>(items: List<T>, capacity: Int = 16): Stream<T>`: A stream of the items of a list, in order. Examples: `std-streams-foreach`, `std-streams-map`.
- `fun generate<T>(producer: fun(Sink<T>): Future<Any>, capacity: Int = 16): Stream<T>`: A stream that producer, an async function, fills through its Sink: each push waits while the stream holds capacity items, so the producer runs at the pace of whoever reads. The stream ends when producer returns, fails with its error, and a push after the stream was cancelled ends the producer quietly. Examples: `std-streams-generate`, `std-streams-merge`.
- `fun push<T>(sink: Sink<T>, value: T)`: Puts value in the stream, waiting while it is full. Fails with StreamCancelled once nothing reads it anymore, which ends a generate producer quietly. Examples: `std-streams-generate`, `std-streams-merge`.
- `fun fromChannel<T>(channel: Channel): Stream<T>`: A stream of what is sent on channel, until it is closed. Cancelling the stream closes the channel. Examples: `std-streams-from-channel`.
- `fun collect<T>(stream: Stream<T>): List<T>`: Reads the whole stream into a list; fails with the stream's error. Examples: `std-streams-map`, `std-streams-generate`.
- `fun forEach<T>(stream: Stream<T>, action: fun(T): Future<Any>)`: Calls action with each item, in order, one at a time: an async action is awaited before the next item is read, so a slow action slows the producer down. A plain function works too. Fails with the stream's error or the action's. Examples: `std-streams-foreach`.
- `fun cancel<T>(stream: Stream<T>)`: Stops reading the stream: whatever produces it stops at its next push. Examples: `std-streams-cancel`.
- `fun map<A, B>(source: Stream<A>, transform: fun(A): B): Stream<B>`: transform applied to each item, in order. Examples: `std-streams-map`, `std-streams-from-channel`.
- `fun filter<T>(source: Stream<T>, keep: fun(T): Bool): Stream<T>`: The items for which keep returns true, in order. Examples: `std-streams-filter`, `std-streams-take`.
- `fun mapAsync<A, B>(source: Stream<A>, transform: fun(A): Future<B>, concurrency: Int): Stream<B>`: transform, an async function, applied to each item with at most concurrency of them running at once; the results come out in the order of the items. The stream fails with the first transform that fails. Examples: `std-streams-map-async`.
- `fun take<T>(source: Stream<T>, count: Int): Stream<T>`: The first count items, then the end; what feeds it is cancelled once it has them. Examples: `std-streams-take`.
- `fun merge<T>(sources: List<Stream<T>>): Stream<T>`: The items of every stream as they come, interleaved; it ends when they all have, and fails with the first that fails, cancelling the others. Examples: `std-streams-merge`.
- `fun debounce<T>(source: Stream<T>, quiet: Duration): Stream<T>`: Each item that is not followed by another within quiet, once quiet has passed: a burst of items comes out as its last one. When the source ends, the item still waiting comes out at once. Examples: `std-streams-debounce`.
- `fun throttle<T>(source: Stream<T>, interval: Duration): Stream<T>`: The first item, then only the items that come at least interval after the last one let through; the others are dropped. Time is the host clock's, read when an item arrives. Examples: `std-streams-throttle`.

Include, as the examples write it: `import std.streams.{ Stream, Sink, generate, push }`, `import std.streams.{ Stream, Sink, generate, push, merge, collect }`, `import std.streams.{ Stream, cancel }`, `import std.streams.{ Stream, collect }`, `import std.streams.{ Stream, debounce, collect }`, `import std.streams.{ Stream, filter }`, `import std.streams.{ Stream, filter, take }`, `import std.streams.{ Stream, forEach }`, `import std.streams.{ Stream, fromChannel, map, collect }`, `import std.streams.{ Stream, map }`, `import std.streams.{ Stream, mapAsync }`, `import std.streams.{ Stream, throttle, collect }`, `include std.streams as checks`.

## Example

Example `std-streams-foreach` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-streams-foreach): Run an action for each item of a stream. Its output is checked by `verify`.

```froglet
import std.streams.{ Stream, forEach }

fun greetAll(names: Stream<String>) {
    await forEach(names, fun(name: String) { print("hello ${name}") })
    print("done")
}
```

driver.flet, appended after the solution by the grader:

```froglet
include std.streams as checks
fun check() {
    await greetAll(checks.streamOf(["Ada", "Alan", "Grace"]))
}
check().detach()
```

Output of the driver:

```text
hello Ada
hello Alan
hello Grace
done
```

Other examples that include it: `std-streams-map`, `std-streams-generate`, `std-streams-filter`, `std-streams-collect`, `std-streams-take`, `std-streams-from-channel`, `std-streams-map-async`, `std-streams-merge`, `std-streams-throttle`, `std-streams-debounce`, `std-streams-cancel`.
