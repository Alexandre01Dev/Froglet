# Take a permit only if one is free right now

`gate.tryAcquire()` returns a `Permit?`: a permit, or null when none is free; it never waits. `gate.acquire()` is a Future, which is never null.

Signatures:
```froglet
module std.sync
export class Semaphore {
    init(permits: Int)
    fun acquire(): Future<Permit>
    fun tryAcquire(): Permit?
}
```

Output:
```text
backup: started report: busy 0
```

Not: `var permit = gate.acquire()` — prints `backup: started report: started 0` instead of `backup: started report: busy 0`.

Keywords: tryAcquire, try_acquire, tryLock, non-blocking, Semaphore, Permit, null, std.sync
