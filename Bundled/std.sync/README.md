# std.sync

Coordination between async functions that share one thread: a `Semaphore` bounds how many tasks proceed at once, a
`Channel` queues values from one task to another. Nothing blocks and nothing locks: a task that has to wait suspends on
a Future, and whoever frees what it waits for completes it. Waiters are served first in, first out.

## Use it

```froglet
include std.sync;
```

or, as the spec writes it, import only the names a file uses:

```froglet
import std.sync.{ Semaphore, Permit, Channel, Received }
```

It is Froglet source that comes with `std` on every host: there is nothing to add to a project.

```froglet
import std.sync.{ Semaphore, Permit, Channel, Received }

var gate = Semaphore(2);
var jobs = Channel(capacity: 8);

fun produce() {
    for (i in 0..5) {
        await jobs.send(i);            // waits while eight jobs are already queued
    }
    jobs.close();                      // the readers drain what is left, then their loops end
}

fun work(name: String) {
    for await (job in jobs) {
        using var permit = await gate.acquire() {
            await sleep(10ms);         // at most two jobs hold a permit at once
            print(name, "did job", job);
        }
    }
}

produce().detach();
work("a").detach();
work("b").detach();
```

`for await` reads anything whose `next()` yields a `Received`: import `Received` along with `Channel`.

## Semaphore and Permit

| Member | Does |
|---|---|
| `Semaphore(permits)` | a semaphore with that many permits; a negative count is the error `SyncError` |
| `acquire(): Future<Permit>` | a Permit at once while one is free, otherwise once a holder releases one |
| `tryAcquire(): Permit?` | a Permit if one is free right now, else null; never waits |
| `release()` | hands a permit to the longest waiter, or makes it free (a Permit calls it) |
| `permits(): Int` | how many permits are free |
| `waiting(): Int` | how many tasks wait for one |
| `Permit.release()`, `Permit.dispose()` | gives the permit back; releasing twice releases once |

A `Permit` is `Disposable`: `using var permit = await gate.acquire() { ... }` releases it on every way out of the
block, awaits and errors included.

## Channel

| Member | Does |
|---|---|
| `Channel()` | an unbounded channel |
| `Channel(capacity: n)` | holds at most n values; `send` waits while it is full; a negative capacity is `SyncError` |
| `send(value): Future<Void>` | puts a value in, handing it straight to a waiting receiver if there is one |
| `trySend(value): Bool` | puts the value in if there is room or a receiver right now; never waits |
| `receive()` | the next value, waiting while the channel is empty |
| `next(): Future<Received>` | the next step, `Received { value, done }`: what `for await` reads |
| `close()` | ends the channel: waiting receivers see the end, waiting senders fail, buffered values stay readable |
| `size(): Int` | how many values are buffered |
| `isClosed(): Bool` | whether `close()` was called |

A task that is cancelled (`cancel()`, `Future.race` or `Future.withTimeout`) while it waits leaves the queue at once:
no permit and no value goes to it.

After `close()`, `send` fails with `ChannelClosed`, and `receive` drains the buffered values, then fails with
`ChannelClosed`. A Channel carries `Any` values until classes can take type parameters.

std.sync is for tasks on one thread. Between threads, use `WorkerChannel`, which has the same surface (std.core and
std.workers).

## Capability

None.

## Where it runs

std.sync is Froglet source, compiled with the program that uses it. That code awaits,
and async code runs on the bytecode VM: typed IL refuses the Future instructions (FLETIL1407), so such a module stays
on the VM, and native C refuses them (FLETC1502, FLETC1503). The spec, §10.1 and §10.2, gives the rules.
