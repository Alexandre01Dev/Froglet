# canon.concurrent

What programs keep writing on top of `async`/`await`, `Future`, `sleep` and std.sync, with failures as
`ConcurrentError` values (`TimedOut`, `Failed`, `Empty`) instead of thrown errors.

```froglet
import canon.concurrent.{withTimeout, mapLimited, describeError};

async fun sizes(urls: List<String>): Result<List<Int>, ConcurrentError> {
    // At most four at a time, the results in the order of the URLs.
    return await mapLimited(urls, 4, fun(url: String): Future<Int> { return fetchSize(url); });
}
```

- `all` (the values in order, or the first failure), `settleAll` (every outcome), `settled` (one outcome),
  `first` (the first to complete and its position), `withTimeout`, `mapLimited` (a Semaphore keeps at most n
  running), `retry` (a doubling delay between tries).
- Futures run on the virtual machine only for now: the IL and C tiers refuse async code, so does this module.
  Threads (`Worker.spawn`, `WorkerChannel`) also run on the VM only, and take a module-level function, never a
  function value: a generic parallel map cannot be written yet.
