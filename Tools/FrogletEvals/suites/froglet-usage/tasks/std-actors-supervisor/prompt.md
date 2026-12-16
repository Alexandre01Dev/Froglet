# Restart an actor that fails with a Supervisor

An actor spawned with `supervisor:` is restarted when its handler throws: its state goes back to `initial`, while its handle and the messages still waiting survive. Without a supervisor, the failure ends the actor.

Signatures:
```froglet
module std.actors
export enum Strategy { OneForOne, OneForAll }
export class Supervisor {
    init(name: String, strategy: Strategy, maxRestarts: Int = 3, period: Duration = 5s)
}
```

Output:
```text
2
```

Not: `spawn(name: "tally", initial: 0, handle: tally)` — the run fails with `FLET2032: A Future failed and nothing awaited it: Boom: asked to fail`.

Keywords: Supervisor, restart, let it crash, OTP, supervision tree, fault tolerance, one_for_one, std.actors
