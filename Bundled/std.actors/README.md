# std.actors

Erlang/OTP's ideas as a library written in Froglet: an actor is an async loop over its own bounded mailbox, with
private state nothing else touches, and a `Supervisor` restarts an actor that fails. An actor's messages are a type
of the program's own, usually an enum its handler matches exhaustively, so every `send` is checked at compile time.

## Use it

```froglet
include std.actors;
```

or import only the names a file uses, as the spec does:

```froglet
import std.actors.{ ActorRef, Reply, Supervisor, Strategy, spawn, send, call, answer }
```

It is Froglet source that comes with `std` on every host: there is nothing to add to a project.

```froglet
import std.actors.{ ActorRef, Reply, Supervisor, Strategy, spawn, send, call, answer }

enum Counter { Add(Int), Get(Reply<Int>), Fail }

async fun count(total: Int, message: Counter): Int {
    match (message) {
        Counter.Add(n) => { return total + n; }
        Counter.Get(reply) => { answer(reply, total); return total; }
        Counter.Fail => { throw Error("Boom", "asked to fail"); }
    }
}

fun main() {
    var counters = Supervisor("counters", Strategy.OneForOne, maxRestarts: 3, period: 5s);
    var counter = spawn(name: "counter", initial: 0, handle: count, supervisor: counters);
    await send(counter, Counter.Add(2));                     // send(counter, "two") does not compile
    Int total = await call<Counter, Int>(counter, fun(reply) => Counter.Get(reply), timeout: 1s);
    print(total);                                            // 2
    await send(counter, Counter.Fail);                       // restarted from 0, same handle, same mailbox
}
main().detach();
```

## Actors

| Function | Does |
|---|---|
| `spawn(name, initial, handle, capacity = 64, supervisor = null): ActorRef<M>` | starts an actor; `handle(state, message)`, an `async fun`, returns the next state |
| `send(actor, message)` | puts a message in the mailbox, waiting while it is full (backpressure) |
| `trySend(actor, message): Bool` | the same without waiting: false when the mailbox is full or the actor has ended |
| `call<M, T>(actor, ask, timeout = 5s): T` | builds a message around a `Reply<T>` with `ask` and waits for the answer |
| `answer(reply, value): Bool` | answers a call; false for a second answer, or one that comes after the caller gave up |
| `stop(actor): Future<Void>` | closes the mailbox: the actor handles what is in it, refuses the rest, and is not restarted |
| `exited(actor): Future<Void>` | completes when the actor ends, or fails with the error that ended it |
| `isRunning(actor)`, `restartCount(actor)` | whether it still takes messages; how many times it was restarted |
| `lookup<M>(name): ActorRef<M>?` | the running actor registered under a name, trusting the caller for `M` |
| `registered(): List<String>` | the names of the running registered actors |

Messages are handled one at a time, in the order they were sent; a handler may itself await. `initial` is the state
an actor starts and restarts from, so make it an immutable value (a record, an enum, a `PersistentMap`). A non-empty
`name` is registered until the actor ends; `""` spawns an anonymous actor. `ActorRef<M>` and `Reply<T>` are generic
records, which is why the operations are module functions.

## Supervisors

`Supervisor(name, strategy, maxRestarts = 3, period = 5s)` supervises the actors spawned with it. When a handler
fails, `Strategy.OneForOne` restarts that actor and `Strategy.OneForAll` every actor it supervises. A restart puts the
state back to `initial`; the handle, the name and the messages still in the mailbox survive it, and the message that
failed is dropped. More than `maxRestarts` restarts within `period`, and the Supervisor gives up: it stops its actors
and its `exited()` fails with `SupervisorGaveUp`.

| Member | Does |
|---|---|
| `onEvent(listener)` | calls the listener with `SupervisorEvent.Started(name)`, `Restarted(name, error)`, `Stopped(name)`, `GaveUp(error)` |
| `childNames()` | the names of the actors it supervises, in the order they started |
| `restarts()` | how many restarts it has made |
| `isRunning()` | false once stopped or given up |
| `exited()` | completes once it stops; fails with `SupervisorGaveUp` if it gave up |
| `stop()` | stops its actors once their mailboxes are drained, then itself |

## Errors

An error in an actor always lands somewhere: in its Supervisor, in the caller of the `call` whose message failed, or,
for an actor nobody supervises, in `exited(actor)`; if nothing awaits that, the run fails with FLET2032. Error codes:
`ActorStopped`, `CallTimeout`, `ActorNameTaken`, `SupervisorGaveUp`, `SupervisorStopped` (spawning under a stopped
Supervisor) and `ActorError` (an impossible setting, such as a mailbox of less than one message).

Not yet: nested supervisors, restart limits per actor, links and monitors between arbitrary actors, distribution.

## Capability

None.

## Where it runs

std.actors is Froglet source, compiled with the program that uses it, and it runs on the bytecode
VM. Typed IL refuses a module that uses it (FLETIL1407), which then stays on the VM; native C refuses async code
(FLETC1502, FLETC1503). The spec, §10.4, gives the full rules.
