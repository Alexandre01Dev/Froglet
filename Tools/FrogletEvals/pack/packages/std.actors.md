# std.actors

Source: Bundled/std.actors/project.pad. Actors with typed mailboxes, send and call, supervisors with restart strategies, a registry by name. Modules: `std.actors`. Tiers: vm.

## API

Examples next to a name are usage examples that include this package and write that name (a text match).

From Bundled/std.actors/actors.flet (exported declarations):

- `record ActorRef<M> { id: Int, name: String, cell: ActorCell }`: A handle on an actor whose mailbox takes messages of type M. It stays valid across restarts: a restarted actor keeps its handle, its name and the messages still waiting in its mailbox. Two handles on one actor are equal. Examples: `std-actors-trysend`, `std-actors-lookup`.
- `record Reply<T> { slot: ReplySlot }`: Where an actor answers a call: the message that asks carries one, and answer(reply, value) completes the caller's Future. Only the first answer counts; one that comes after the caller gave up is dropped. Examples: `std-actors-call`, `std-actors-trysend`.
- `enum Strategy { OneForOne, OneForAll }`: How a Supervisor restarts after a failure: only the actor that failed, or every actor it supervises. Examples: `std-actors-supervisor-events`, `std-actors-gave-up`.
- `enum SupervisorEvent`: What a Supervisor tells the listener given to onEvent, as it happens. Examples: `std-actors-supervisor-events`.
  - `Started(String)`
  - `Restarted(String, Error)`
  - `Stopped(String)`
  - `GaveUp(Error)`
- `class ReplySlot`: The waiting end of a call. It belongs to std.actors: use answer, not its members.
  - `var settled: Bool = false`
  - `var completer: Any? = null`
  - `var timer: Future<Void>? = null`
  - `fun settle(outcome: Result<Any?, Error>): Bool`: Completes the call once; later attempts return false.
  - `fun arm(timeout: Duration, actorName: String)`: Fails the call with CallTimeout unless it is answered within timeout.
- `class ActorCell`: The state behind an ActorRef. It belongs to std.actors: use the functions of this module, not its members.
  - `var id: Int = 0`
  - `var name: String = ""`
  - `var mailbox: Channel`
  - `var incarnation: Int = 0`
  - `var running: Bool = true`
  - `var exited: Bool = false`
  - `var restarts: Int = 0`
  - `var handled: Int = 0`
  - `var supervisor: Supervisor? = null`
  - `var exitCompleter: Any? = null`
  - `var exit: Future<Void>`
  - `init(id: Int, name: String, capacity: Int)`
  - `fun restart()`: Back to the declared initial state, which the actor's loop picks up before its next message; whatever a handler of the old incarnation still returns is dropped.
  - `fun crashed(error: Error)`: A handler failed: the Supervisor decides, or, with none, the actor ends with the error.
  - `fun finish(error: Error?)`: Ends the actor for good: its name is freed, the messages still queued are refused with ActorStopped, and exited(actor) completes, or fails with the error that ended it.
- `class Supervisor`: Restarts the actors it supervises when one fails. strategy says which: OneForOne restarts the one that failed, OneForAll every one of them. More than maxRestarts restarts within period, and the Supervisor gives up: it stops every actor it supervises and exited() fails with SupervisorGaveUp. Examples: `std-actors-supervisor-events`, `std-actors-gave-up`.
  - `var name: String = ""`
  - `var strategy: Strategy`
  - `var maxRestarts: Int = 0`
  - `var period: Duration = 0s`
  - `var children: List = []`
  - `var recent: List = []`
  - `var total: Int = 0`
  - `var running: Bool = true`
  - `var stopping: Bool = false`
  - `var listener: Any? = null`
  - `var exitCompleter: Any? = null`
  - `var exit: Future<Void>`
  - `init(name: String, strategy: Strategy, maxRestarts: Int = 3, period: Duration = 5s)`
  - `fun onEvent(listener)`: Calls listener, a fun(SupervisorEvent): Void, with each event, as it happens.
  - `fun childNames(): List<String>`: The names of the actors it supervises, in the order they started.
  - `fun restarts(): Int`: How many restarts it has made, each OneForAll restart counting once.
  - `fun isRunning(): Bool`: Whether it still supervises: false once stopped or given up.
  - `fun exited(): Future<Void>`: Completes once it stops; fails with SupervisorGaveUp if it gave up.
  - `fun stop()`: Stops every actor it supervises once each has handled the messages already in its mailbox, then itself.
  - `fun adopt(cell: ActorCell)`
  - `fun childFailed(cell: ActorCell, error: Error)`
  - `fun childEnded(cell: ActorCell)`
  - `fun giveUp(cell: ActorCell, error: Error)`
  - `fun report(happened: SupervisorEvent)`
  - `fun complete(failure: Error?)`
- `fun spawn<S, M>(name: String, initial: S, handle: fun(S, M): Future<S>, capacity: Int = 64, supervisor: Supervisor? = null): ActorRef<M>`: Starts an actor and returns its handle. handle(state, message) returns the next state; declare it async fun, so it may await (a call to another actor, a sleep) while the actor waits for it before its next message. The actor starts from initial and, under a supervisor, restarts from it: make it an immutable value (a record, an enum, a PersistentMap). capacity bounds the mailbox, so send waits while it is full. A non-empty name is registered in the local registry until the actor ends; lookup(name) finds it. Examples: `std-actors-exited`, `std-actors-spawn-send`.
- `fun send<M>(actor: ActorRef<M>, message: M)`: Puts message in the actor's mailbox, waiting while the mailbox is full: a fast sender slows down to the actor's pace. Fails with ActorStopped once the actor has ended. Examples: `std-actors-exited`, `std-actors-spawn-send`.
- `fun trySend<M>(actor: ActorRef<M>, message: M): Bool`: Puts message in the mailbox if there is room right now; false when it is full or the actor has ended. Examples: `std-actors-trysend`.
- `fun call<M, T>(actor: ActorRef<M>, ask: fun(Reply<T>): M, timeout: Duration = 5s): T`: Asks and waits for the answer: ask builds the message around the Reply the actor answers. Fails with CallTimeout when no answer comes within timeout (the clock starts before the message waits for room), with the actor's own error when its handler fails on this message, and with ActorStopped once it has ended. T comes from the expected type or an explicit argument: Int total = await call<Counter, Int>(counter, ...). Examples: `std-actors-call`, `std-actors-supervisor`.
- `fun answer<T>(reply: Reply<T>, value: T): Bool`: Answers the call that carried reply; false when it was already answered or the caller gave up. Examples: `std-actors-call`, `std-actors-trysend`.
- `fun stop<M>(actor: ActorRef<M>): Future<Void>`: Asks the actor to stop once it has handled the messages already in its mailbox; new messages are refused. The Future completes when it has ended, or fails with the error that ended it. An actor stopped this way is not restarted. Examples: `std-actors-spawn-send`, `std-actors-supervisor-events`.
- `fun exited<M>(actor: ActorRef<M>): Future<Void>`: Completes when the actor ends normally; fails with its error when a failure ended it, which awaiting this handles. An actor nobody supervises and nobody awaits fails the run instead (FLET2032). Examples: `std-actors-exited`, `std-actors-gave-up`.
- `fun isRunning<M>(actor: ActorRef<M>): Bool`: Whether the actor still takes messages. Examples: `std-actors-gave-up`, `std-actors-status`.
- `fun restartCount<M>(actor: ActorRef<M>): Int`: How many times its supervisor has restarted it. Examples: `std-actors-status`.
- `fun lookup<M>(name: String): ActorRef<M>?`: The running actor registered under name, or null. Its message type is the one the caller expects, as Erlang's whereis trusts the caller: ActorRef<RoomMsg>? room = lookup("room"). Examples: `std-actors-lookup`.
- `fun registered(): List<String>`: The names of the running registered actors, in the order they were registered. Examples: `std-actors-lookup`.

Include, as the examples write it: `import std.actors.{ ActorRef, Reply, spawn, call, answer, lookup, registered }`, `import std.actors.{ ActorRef, Reply, spawn, trySend, answer }`, `import std.actors.{ Reply, Supervisor, Strategy, spawn, send, call, answer }`, `import std.actors.{ Reply, Supervisor, Strategy, spawn, send, call, answer, stop, isRunning, restartCount }`, `import std.actors.{ Reply, spawn, send, call, answer }`, `import std.actors.{ Supervisor, Strategy, spawn, send }`, `import std.actors.{ Supervisor, SupervisorEvent, Strategy, spawn, send }`, `import std.actors.{ spawn, send, exited }`, `import std.actors.{ spawn, send, stop }`, `include std.actors as checks`.

## Example

Example `std-actors-exited` (Tools/FrogletEvals/suites/froglet-usage/tasks/std-actors-exited): Catch the error of an actor nobody supervises. Its output is checked by `verify`.

```froglet
import std.actors.{ spawn, send, exited }

async fun fragile(state: Int, message: Int): Int {
    throw Error("Boom", "asked to fail")
}

fun runFragile(): String {
    var actor = spawn(name: "", initial: 0, handle: fragile)
    await send(actor, 1)
    try {
        await exited(actor)
        return "ended normally"
    } catch (error: Error) {
        return "failed: ${error.code} (${error.message})"
    }
}
```

driver.flet, appended after the solution by the grader:

```froglet
fun check() {
    print(await runFragile())
}
check().detach()
```

Output of the driver:

```text
failed: Boom (asked to fail)
```

Other examples that include it: `std-actors-spawn-send`, `std-actors-supervisor-events`, `std-actors-gave-up`, `std-actors-call`, `std-actors-trysend`, `std-actors-supervisor`, `std-actors-lookup`, `std-actors-status`, `std-actors-one-for-all`.
