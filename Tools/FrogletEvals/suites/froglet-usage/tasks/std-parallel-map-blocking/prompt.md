# Run a parallel map from top-level code

Top-level code cannot await, so every call of `std.parallel` has a form that blocks: `parallel.mapBlocking(xs, f)` returns the list itself.

Signatures:
```froglet
module std.parallel
export fun mapBlocking<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>
```

Output:
```text
[1, 8, 27, 64, 125]
```

Not: `var cubes = parallel.map([1, 2, 3, 4, 5], cube)` — prints `<future>` instead of `[1, 8, 27, 64, 125]`.

Keywords: mapBlocking, blocking, top-level, synchronous, parallel map, thread pool, std.parallel
