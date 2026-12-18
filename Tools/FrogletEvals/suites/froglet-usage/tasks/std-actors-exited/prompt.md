# Catch the error of an actor nobody supervises

An unsupervised actor that fails ends, and `await exited(actor)` throws its error, which a `try` catches. If nothing awaits `exited(actor)`, the failure fails the whole run (FLET2032).

Signatures:
```froglet
module std.actors
export fun exited<M>(actor: ActorRef<M>): Future<Void>
```

Output:
```text
failed: Boom (asked to fail)
```

Not: `return "sent" without awaiting exited(actor)` — the run fails with `FLET2032: A Future failed and nothing awaited it: Boom: asked to fail`.

Keywords: exited, actor failure, monitor, link, EXIT signal, crash, error handling, FLET2032, std.actors
