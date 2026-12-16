# Wait for a worker from top-level code

Top-level code cannot `await`; `worker.joinBlocking()` blocks the calling thread until the worker ends and gives its result directly. `join()` there gives a Future, printed as `<future>`.

Signatures:
```froglet
// built in, described with std.workers
Worker.spawn(entry, arguments..., affinity: Affinity.Any): Worker<R>
worker.joinBlocking(): R
```

Output:
```text
168
```

Not: `Worker.spawn(countPrimes, 1000).join()` — prints `<future>` instead of `168`.

Keywords: joinBlocking, join, blocking wait, top-level, Thread.join, future.get, worker, std.workers
