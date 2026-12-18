# Give a permit back by hand and count free permits

`permit.release()` gives the permit back once, however often it is called; `gate.permits()` counts the free ones and `gate.waiting()` the tasks waiting. Release through the Permit: `gate.release()` adds a permit every time.

Signatures:
```froglet
module std.sync
export class Permit : Disposable {
    fun release()
}
export class Semaphore {
    init(permits: Int)
    fun acquire(): Future<Permit>
    fun release()
    fun permits(): Int
    fun waiting(): Int
}
```

Output:
```text
free during: 0, free after: 1, waiting: 0
```

Not: `gate.release() twice` — prints `free during: 0, free after: 2, waiting: 0` instead of `free during: 0, free after: 1, waiting: 0`.

Keywords: release, Permit, permits, waiting, Semaphore, double release, available permits, std.sync
