# Return values a worker can hand back

Results cross between workers by copy, so they must be immutable: numbers, Strings, records, enums, `PersistentList`. A mutable `List` result fails the call with FLET2040 once the call really runs on the pool (`sequential: false`, or 256 elements and more).

Signatures:
```froglet
module std.parallel
export async fun map<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>
```

Output:
```text
[PersistentList[3, 2, 1], PersistentList[5, 4], PersistentList[9]]
```

Not: `fun digitsOf(n: Int): List<Int>` — the run fails with `FLET2032: A Future failed and nothing awaited it: FLET2040: The value sent on a WorkerChannel is a mutable List, which cannot cross to another worker: give it up with 'move', or send an immutable value (a record, a PersistentList).`.

Keywords: immutable, PersistentList, copy between threads, Send, FLET2040, worker result, std.parallel
