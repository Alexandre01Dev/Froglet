# Apply a function to every element on several threads

`await parallel.map(xs, f)` runs `f` on the pool's workers and gives the results in the order of `xs`. `f` is a module-level function, or a lambda that captures only consts; the call is async, so await it.

Signatures:
```froglet
module std.parallel
export async fun map<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<R>
```

Output:
```text
[0, 1, 7, 8, 16, 111]
```

Not: `var steps = parallel.map(numbers, collatzSteps) without await` — prints `<future>` instead of `[0, 1, 7, 8, 16, 111]`.

Keywords: parallel map, map, thread pool, Parallel.ForEach, multiprocessing.Pool.map, rayon par_iter, PLINQ, std.parallel
