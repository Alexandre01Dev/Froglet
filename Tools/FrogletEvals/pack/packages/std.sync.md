# std.sync

Source: Bundled/std.sync/project.pad. Semaphore, Permit and Channel for async functions that share one thread. Modules: `std.sync`. Tiers: vm.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.sync/sync.flet (exported declarations):

- `record Received { value: Any?, done: Bool }`: One step of an asynchronous source: a value, or the end. `for await (item in source)` reads `done` and `value` from what `source.next()` yields. Examples: `std-sync-channel-next`, `std-streams-cancel`.
- `class Permit : Disposable`: The right to proceed that a Semaphore hands out. Releasing it twice releases it once; `using` releases it on every way out of the block, awaits included. Examples: `std-sync-permit-release`, `std-sync-semaphore`.
  - `var owner: Semaphore? = null`
  - `init(owner: Semaphore)`
  - `fun release()`: Gives the permit back to its Semaphore, which hands it to the longest waiter if there is one.
  - `fun dispose()`
- `class Semaphore`: A counter of permits and a queue of the tasks waiting for one: at most `permits` tasks hold one at a time. Examples: `std-sync-semaphore-tryacquire`, `std-sync-permit-release`.
  - `var available: Int = 0`
  - `var waiters: Deque`
  - `init(permits: Int)`
  - `fun acquire(): Future<Permit>`: A Permit now if one is free, otherwise once a holder releases one.
  - `fun tryAcquire(): Permit?`: A Permit if one is free right now, else null; never waits.
  - `fun release()`: Hands a permit to the longest waiter, or makes it free. Permit.release and dispose call it.
  - `fun permits(): Int`: How many permits are free.
  - `fun waiting(): Int`: How many tasks wait for a permit.
- `class Channel`: A queue between tasks: `send` puts a value in, `receive` takes one out in order and waits while it is empty. `Channel()` is unbounded; `Channel(capacity: n)` holds at most n values and makes `send` wait while full. After `close()`, sending fails and receiving drains what is left, then ends. Examples: `std-sync-channel-trysend`, `std-sync-channel-receive`.
  - `var capacity: Int = 0`
  - `var items: Deque`
  - `var receivers: Deque`
  - `var senders: Deque`
  - `var closed: Bool = false`
  - `init(capacity: Int = 0)`
  - `fun send(value): Future<Void>`: Puts a value in. Completes at once while there is room or a receiver waiting, otherwise once a receiver makes room; fails with ChannelClosed if the Channel is closed, or closes while the value waits.
  - `fun trySend(value): Bool`: Puts a value in if there is room or a receiver waiting right now; never waits.
  - `fun next(): Future<Received>`: The next value, or the end once the Channel is closed and empty: what `for await` reads.
  - `fun receive()`: The next value; fails with ChannelClosed once the Channel is closed and empty. Left unannotated so a value of any type, null included, comes back as it was sent.
  - `fun close()`: Ends the Channel: waiting receivers see the end, waiting senders fail, buffered values stay readable.
  - `fun size(): Int`: How many values are buffered.
  - `fun isClosed(): Bool`
  - `fun admitWaitingSender()`

Include, as the examples write it: `import std.sync.{ Channel }`, `import std.sync.{ Channel, Received }`, `import std.sync.{ Received }`, `import std.sync.{ Semaphore }`, `import std.sync.{ Semaphore, Permit }`, `include std.sync as checks`.

## Example

Example `std-sync-semaphore-tryacquire` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-sync-semaphore-tryacquire): Take a permit only if one is free right now. Its output is checked by `verify`.

```froglet
import std.sync.{ Semaphore }

fun tryStart(gate: Semaphore, job: String): String {
    var permit = gate.tryAcquire()
    if (permit == null) {
        return "${job}: busy"
    }
    return "${job}: started"
}
```

driver.flet, appended after the solution by the grader:

```froglet
include std.sync as checks
var gate = checks.Semaphore(1)
print(tryStart(gate, "backup"), tryStart(gate, "report"), gate.permits())
```

Output of the driver:

```text
backup: started report: busy 0
```

Other examples that include it: `std-sync-permit-release`, `std-sync-channel-trysend`, `std-sync-channel-receive`, `std-sync-channel-close`, `std-streams-from-channel`, `std-sync-channel-capacity`, `std-sync-channel-next`, `std-sync-channel-for-await`, `std-sync-semaphore`, `std-streams-cancel`.
