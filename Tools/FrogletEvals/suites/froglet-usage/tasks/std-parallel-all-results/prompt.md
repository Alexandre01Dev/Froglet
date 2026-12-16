# Run tasks at once and collect each success or failure

`parallel.allResults([...])` gives each task's `Ok(value)` or `Err(error)` in the order of the list, like JavaScript's `Promise.allSettled`; `parallel.all` fails as soon as one task fails.

Signatures:
```froglet
module std.parallel
export async fun allResults<R>(tasks: List<worker fun(): R>, on: Pool? = null, limit: Int = 0, order: Order? = null, timeout: Duration? = null, cancel: CancelToken? = null, sequential: Bool? = null): List<Result<R, Error>>
```

Output:
```text
failures: 1
```

Not: `await parallel.all([...]) then counting failures` — the run fails with `FLET2032: A Future failed and nothing awaited it: Empty: no file name`.

Keywords: allResults, allSettled, Promise.allSettled, gather return_exceptions, Result, tasks, std.parallel
