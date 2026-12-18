# Ask an actor a question and wait for its answer

`call<M, T>(actor, ask)` builds the message around a `Reply<T>` and waits; the handler must `answer(reply, value)`, or the call fails with `CallTimeout` once its timeout is up.

Signatures:
```froglet
module std.actors
export record Reply<T>
export fun call<M, T>(actor: ActorRef<M>, ask: fun(Reply<T>): M, timeout: Duration = 5s): T
export fun answer<T>(reply: Reply<T>, value: T): Bool
```

Output:
```text
35 0
```

Not: `Counter.Get(reply) => { return total }` — the run fails with `FLET2032: A Future failed and nothing awaited it: CallTimeout: Actor '' did not answer within 200ms.`.

Keywords: call, ask, request reply, answer, Reply, gen_server call, Akka ask, actor, std.actors
