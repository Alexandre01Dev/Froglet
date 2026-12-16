# Keep going when some elements fail, with mapResults

`parallel.mapResults(xs, f)` gives every element's outcome, `Ok(value)` or `Err(error)`, in order: no failure stops the others. `parallel.map` would fail the whole call with the first error.

Signatures:
```froglet
module std.parallel
export async fun mapResults<T, R>(xs: List<T>, f: worker fun(T): R, on: Pool? = null, limit: Int = 0, chunk: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<Result<R, Error>>
```

Output:
```text
[ok 25, failed: Zero, ok 10]
```

Not: `await parallel.map(numbers, inverse)` — the run fails with `FLET2032: A Future failed and nothing awaited it: Zero: no inverse of 0`.

Keywords: mapResults, Result, Ok, Err, partial failure, allSettled, return_exceptions, parallel, std.parallel
