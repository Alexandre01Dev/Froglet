# std.workers

Shared-nothing parallelism. A worker is an OS thread running a Froglet runtime of its own (its own heap, statics,
scheduler and timers) over the same compiled program; workers share no mutable memory and pass values instead. This
package adds what a program names besides the built-in `Worker` and `WorkerChannel`: the `Affinity` a worker asks
for, and `bands`, which splits a range of indices between workers.

## Use it

```froglet
include std.workers;
```

or import only the names a file uses, as the spec does:

```froglet
import std.workers.{ Affinity, Band, bands }
```

`Worker`, `WorkerChannel` and `cpuCount()` need no import: they are part of the prelude (std.core), as `Future` is.

```froglet
import std.workers.{ Affinity, bands }

fun sumBand(start: Int, end: Int): Int {
    var sum = 0;
    for (i in start..end) {
        sum = sum + i;
    }
    return sum;
}

fun main() {
    List<Worker<Int>> workers = [];
    for (band in bands(1000000, cpuCount())) {
        workers.add(Worker.spawn(sumBand, band.start, band.end, affinity: Affinity.Performance));
    }
    var total = 0;
    for (worker in workers) {
        total = total + await worker.join();
    }
    print("sum:", total);
}
main().detach();
```

## What this package declares

| Name | Is |
|---|---|
| `Affinity` | `Any`, `Performance`, `Efficiency` or `Core(Int)`: where a worker's thread runs |
| `Band` | a record `{ start, end }`: indices from `start`, included, to `end`, excluded |
| `bands(count, parts): List<Band>` | the indices 0 to count - 1 in at most `parts` bands of near-equal size, in order, none empty; a negative count or fewer than one part is the error `WorkerError` |

`Performance` and `Efficiency` are tiers the system honours as it can; `Core(n)` pins the thread to one core:

| | macOS | Linux | Windows |
|---|---|---|---|
| `Performance` | QoS user-interactive: performance cores first | the performance cores sysfs lists, else unchanged | power throttling off |
| `Efficiency` | QoS background: efficiency cores only | the efficiency cores sysfs lists, else nice 10 | EcoQoS |
| `Core(n)` | refused with `WorkerAffinity` | `sched_setaffinity` | `SetThreadAffinityMask` |

`worker.placement()` says what was applied. The Linux and Windows columns follow their documented APIs and have not
been run yet.

## The built-in types, in short

- `Worker.spawn(entry, arguments..., affinity: Affinity.Any)` starts a worker. The entry is a function declared at
  module scope, or a lambda written in the call, so the compiler can see what it captures (FLET1981).
- `worker.join()` is a Future of the entry's result, or fails with its error; `joinBlocking()` blocks instead, for
  code with no scheduler. `isRunning()`, `placement()` and `tier()` describe the worker.
- `WorkerChannel<T>(capacity: n)` has std.sync `Channel`'s surface (`send`, `receive`, `for await`, `trySend`,
  `close`, `isClosed`, `size`) plus the blocking `sendBlocking` and `receiveBlocking`.
- An immutable value crosses **by copy**; a mutable collection or a self-contained object crosses **by move**, written
  `move buffer`, after which the sender's variable is dead; a worker's result comes back without a copy.
- An entry point returns once the workers it spawned have ended. A worker that failed while nothing joined it fails
  the run (FLET2041); when every runtime waits with nothing runnable, the run fails with FLET2042 instead of hanging.

The spec, §10.6, gives every rule and its diagnostic.

## Capability

None.

## Where it runs

`tiers vm, il`. The parent runs on the bytecode VM. A host chooses where workers' functions run: on the worker's VM
(the default) or on typed IL whenever the function lowers there; `worker.tier()` says which. Native C runs a whole
program that spawns workers: one OS thread per worker, each with a runtime of its own, and `tier()` says `"native"`.
What crosses is copied into the receiving runtime's heap, a move included. Worker functions, `closeWhenIdle`
channels and `FROGLET_THREADS` behave natively as on the VM (std.parallel itself is refused, FLETC1513: it holds
`PersistentList<Any>`); a worker function's
consts come with the spawn, not with each send. Natively, a Deque, PriorityQueue, SortedSet, SortedMap or SlotMap
does not cross yet (FLET2040). A single function or a library that uses workers is refused (FLETC1530): a worker
needs the program's entry point.
