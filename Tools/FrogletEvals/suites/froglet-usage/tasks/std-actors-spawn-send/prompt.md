# Start an actor and send it messages

`spawn(name, initial, handle)` starts an actor whose `handle(state, message)` returns the next state; `await send(actor, message)` queues a message. `await stop(actor)` returns once the actor has handled everything already sent.

Signatures:
```froglet
module std.actors
export record ActorRef<M>
export fun spawn<S, M>(name: String, initial: S, handle: fun(S, M): Future<S>, capacity: Int = 64, supervisor: Supervisor? = null): ActorRef<M>
export fun send<M>(actor: ActorRef<M>, message: M)
export fun stop<M>(actor: ActorRef<M>): Future<Void>
```

Output:
```text
1: boot
2: load
3: ready
all handled
```

Not: `stop(actor) without await` — prints `all handled` instead of `1: boot`.

Keywords: actor, spawn, send, mailbox, Erlang, Akka, tell, message passing, std.actors
