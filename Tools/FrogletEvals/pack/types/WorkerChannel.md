# WorkerChannel

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type WorkerChannel).

A queue between workers, with std.sync Channel's surface: values cross it by copy or by move.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `init(capacity?: Int, closeWhenIdle?: Bool)`: A channel between workers: WorkerChannel<T>() is unbounded, WorkerChannel<T>(capacity: n) holds at most n values and makes send wait while full. @param capacity At most this many values wait; 0 for no bound. @param closeWhenIdle Closed once every runtime of the program waits and nothing can wake one: a pool's queue, whose workers then end with the program.
- `fun close(): Void`: Ends the channel: receivers see the end once it is empty, waiting senders fail. Examples: `std-workers-channel`.
- `fun isClosed(): Bool`: Whether close() was called.
- `fun next(): Future`: A Future of the next step, its value or the end: what 'for await' reads.
- `fun receive(): Future`: A Future of the next value, waiting while the channel is empty; fails with ChannelClosed once it is closed and empty.
- `fun receiveBlocking(): Any`: Blocks this thread until a value arrives; fails with ChannelClosed once closed and empty.
- `fun send(value: Any, moved?: Int): Future`: Puts a value in: at once while there is room or a receiver waiting, otherwise once a receiver makes room. A mutable value crosses only as 'send(move x)'. Fails with ChannelClosed once closed. @param value The value; a mutable one written 'move x'. @param moved Written by the compiler: 1 when the value was given up with 'move', 3 when its contents are also proved immutable, 4 when it is a worker function. Examples: `std-workers-channel`.
- `fun sendBlocking(value: Any, moved?: Int): Void`: Blocks this thread until the value is in; fails with ChannelClosed once closed. @param value The value; a mutable one written 'move x'. @param moved Written by the compiler: 1 when the value was given up with 'move', 3 when its contents are also proved immutable, 4 when it is a worker function.
- `fun size(): Int`: How many values are buffered.
- `fun trySend(value: Any): Bool`: Puts a shareable value in if there is room right now; never waits. @param value An immutable value.

## Example

Example `std-workers-channel` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-workers-channel): Send values from a worker thread over a WorkerChannel. Its output is checked by `verify`.

```froglet
fun produce(out: WorkerChannel<Int>, count: Int) {
    for (i in 0..count) {
        await out.send(i * i)
    }
    out.close()
}

fun squaresFromWorker(count: Int): List<Int> {
    var channel = WorkerChannel<Int>(capacity: 4)
    var worker = Worker.spawn(produce, channel, count)
    List<Int> received = []
    for await (n in channel) {
        received.add(n)
    }
    await worker.join()
    return received
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    print(await squaresFromWorker(6))
}
check().detach()
```

Output of the driver:

```text
[0, 1, 4, 9, 16, 25]
```
