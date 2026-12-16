# Check whether an actor runs and how often it restarted

`isRunning(actor)` and `restartCount(actor)` read an actor's state at the moment you ask. A `send` returns once the message is queued, not handled: make a `call` first to be sure the actor got that far.

Signatures:
```froglet
module std.actors
export fun isRunning<M>(actor: ActorRef<M>): Bool
export fun restartCount<M>(actor: ActorRef<M>): Int
export fun stop<M>(actor: ActorRef<M>): Future<Void>
```

Output:
```text
[restarts 1, running true, after stop: running false]
```

Not: `restartCount(actor) right after await send(actor, Job.Crash)` — prints `[restarts 0, running true, after stop: running false]` instead of `[restarts 1, running true, after stop: running false]`.

Keywords: isRunning, restartCount, actor status, alive, Process.alive?, stop, restarts, std.actors
