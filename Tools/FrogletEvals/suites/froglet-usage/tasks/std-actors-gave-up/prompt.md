# Find out that a Supervisor gave up

More than `maxRestarts` failures within `period`, and the Supervisor gives up: it stops its actors and `await supervisor.exited()` fails with `SupervisorGaveUp`. Nothing awaiting it makes the run fail with FLET2032.

Signatures:
```froglet
module std.actors
export class Supervisor {
    init(name: String, strategy: Strategy, maxRestarts: Int = 3, period: Duration = 5s)
    fun exited(): Future<Void>
    fun isRunning(): Bool
}
```

Output:
```text
SupervisorGaveUp, running: false
```

Not: `return "running: ${supervisor.isRunning()}" without awaiting exited()` — the run fails with `FLET2032: A Future failed and nothing awaited it: SupervisorGaveUp: Supervisor 'strict' gave up after 1 restarts within 5s: actor 'fragile' failed with Boom: asked to fail`.

Keywords: maxRestarts, restart intensity, SupervisorGaveUp, exited, give up, escalate, OTP, std.actors
