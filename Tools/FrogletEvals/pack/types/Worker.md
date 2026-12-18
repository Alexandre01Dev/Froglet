# Worker

Module: `std`.
Sources: Bundled/std.core/interfaces/std.fleti (native type Worker).

A worker: a thread running its own Froglet runtime, with its own heap and statics. Worker.spawn starts one.

## Members

Examples next to a member are usage examples whose solution names this type and writes `.member` (a text match, not a type check).

- `init(entry: Any, affinity: Any, moved: Int, trusted: Int, arguments: List)`: Written Worker.spawn(entry, arguments…, affinity: Affinity.Any): the compiler checks what crosses to the worker, then calls this. A direct call is refused. @param entry The function the worker runs. @param affinity An Affinity from std.workers, or null. @param moved Bit i: argument i was written 'move x'. @param trusted Bit i: the compiler proved argument i's contents shareable. @param arguments The entry's arguments, in order.
- `fun isRunning(): Bool`: Whether the worker's function is still running.
- `fun join(): Future`: A Future of what the worker's function returns, or of the error it failed with. The worker's heap is gone once it ends, so a mutable result comes back without a copy. Examples: `std-workers-affinity`, `std-workers-channel`.
- `fun joinBlocking(): Any`: Blocks this thread until the worker ends, then returns its result or throws its error. For code with no scheduler (typed IL, native C); async code awaits join(). Examples: `std-workers-join-blocking`.
- `fun placement(): String`: What the affinity became on this platform, such as "efficiency cores (QoS background)".
- `fun tier(): String`: Where the worker's function ran: "virtual machine" or "typed IL" (the host chooses).

## Example

Example `std-workers-affinity` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-workers-affinity): Ask for a worker to run on a performance core. Its output is checked by `verify`.

```froglet
import std.workers.{ Affinity }

fun render(frames: Int): Int {
    return frames * 16
}

fun renderOnFastCore(frames: Int): Int {
    var worker = Worker.spawn(render, frames, affinity: Affinity.Performance)
    return await worker.join()
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    print(await renderOnFastCore(60))
}
check().detach()
```

Output of the driver:

```text
960
```

Other examples that name it: `std-workers-join-blocking`, `std-workers-channel`, `std-workers-spawn-join`.
