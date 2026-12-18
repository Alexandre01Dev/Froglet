# Limit how many async tasks run at once with a Semaphore

`Semaphore(n)` hands out n permits; `using Permit permit = await gate.acquire() { ... }` holds one for the block and gives it back on every way out. Write the type `Permit`: with `using var` the checker sees `Any` and refuses it (FLET1243).

Signatures:
```froglet
module std.sync
export class Permit : Disposable {
    fun release()
}
export class Semaphore {
    init(permits: Int)
    fun acquire(): Future<Permit>
}
```

Output:
```text
at most 2 at once; free again: 2
```

Not: `var permit = await gate.acquire() with no using or release` — prints nothing at all instead of `at most 2 at once; free again: 2`: the run ends with the work still waiting.

Keywords: Semaphore, permit, acquire, using, concurrency limit, asyncio.Semaphore, rate limit, try finally, std.sync
