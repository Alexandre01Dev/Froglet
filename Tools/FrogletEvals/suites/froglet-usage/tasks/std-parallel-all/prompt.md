# Run a few different tasks at once and get every result

`parallel.all([...])` runs each `fun(): R` of the list on the pool and gives the results in the order of the list. Write the lambdas in the call, so the compiler can check what they capture.

Signatures:
```froglet
module std.parallel
export async fun all<R>(tasks: List<worker fun(): R>, on: Pool? = null, limit: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>
```

Output:
```text
[333, 142]
```

Not: `var both = parallel.all([...]) without await` — prints `<future>` instead of `[333, 142]`.

Keywords: parallel all, run tasks, Promise.all, asyncio.gather, invokeAll, join, fork join, std.parallel
