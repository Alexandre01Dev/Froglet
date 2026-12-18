# Find a running actor by its name

A non-empty `name` registers the actor; `lookup<M>(name)` returns it as `ActorRef<M>?` (null when no running actor has that name) and `registered()` lists the names. Names are compared exactly.

Signatures:
```froglet
module std.actors
export fun lookup<M>(name: String): ActorRef<M>?
export fun registered(): List<String>
```

Output:
```text
[scores]
42 -1
```

Not: `lookup("Scores") for an actor named "scores"` — prints `[Scores]` instead of `[scores]`.

Keywords: lookup, registry, whereis, registered names, find actor, actor name, Akka actorSelection, std.actors
