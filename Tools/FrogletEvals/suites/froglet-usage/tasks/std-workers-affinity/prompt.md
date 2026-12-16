# Ask for a worker to run on a performance core

`affinity:` takes an `Affinity` from `std.workers`, imported by name: `Any`, `Performance`, `Efficiency` or `Core(n)`. The system honours it as it can; the result is the same wherever the thread runs.

Signatures:
```froglet
module std.workers
export enum Affinity { Any, Performance, Efficiency, Core(Int) }
```

Output:
```text
960
```

Not: `affinity: Affinity.Core(64)` — the run fails with `FLET2032: A Future failed and nothing awaited it: WorkerAffinity: Affinity.Core(64) names no core: this machine has cores 0 to 15.`.

Keywords: Affinity, Performance, Efficiency, Core, thread affinity, QoS, pin thread, big.LITTLE, std.workers
