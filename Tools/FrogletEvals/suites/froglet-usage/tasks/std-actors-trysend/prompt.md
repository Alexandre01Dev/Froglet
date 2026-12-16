# Offer a message to an actor without waiting

`trySend(actor, message)` returns false when the mailbox is full or the actor has ended, and never waits; `send` waits for room instead. The actor's own first read takes one message straight away.

Signatures:
```froglet
module std.actors
export fun spawn<S, M>(name: String, initial: S, handle: fun(S, M): Future<S>, capacity: Int = 64, supervisor: Supervisor? = null): ActorRef<M>
export fun trySend<M>(actor: ActorRef<M>, message: M): Bool
```

Output:
```text
refused 3
```

Not: `send(actor, Tally.Add(v)) without looking at the result` — prints `refused 0` instead of `refused 3`.

Keywords: trySend, tell, mailbox full, non-blocking, backpressure, offer, capacity, std.actors
