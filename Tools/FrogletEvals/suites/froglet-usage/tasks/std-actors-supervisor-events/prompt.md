# Listen to what a Supervisor does

`supervisor.onEvent(listener)` hears `Started`, `Restarted`, `Stopped` and `GaveUp` as they happen, so register it before spawning; `await supervisor.stop()` stops its actors once their mailboxes are drained.

Signatures:
```froglet
module std.actors
export enum SupervisorEvent { Started(String), Restarted(String, Error), Stopped(String), GaveUp(Error) }
export class Supervisor {
    fun onEvent(listener)
    fun stop()
}
```

Output:
```text
Started(job)
Restarted(job, Error(Boom): asked to fail)
Stopped(job)
```

Not: `supervisor.onEvent(...) after spawn(...)` — prints `Restarted(job, Error(Boom): asked to fail)` instead of `Started(job)`.

Keywords: onEvent, SupervisorEvent, supervisor events, monitor, lifecycle, logging, Restarted, std.actors
