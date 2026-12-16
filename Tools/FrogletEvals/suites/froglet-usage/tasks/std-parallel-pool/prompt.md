# Run parallel calls on a dedicated pool of workers

`parallel.pool(n)` makes a pool of n workers, started on its first call; pass it with `on:`, and `parallel.shutdown(pool)` stops its workers (the next call starts them again). `pool(0)` is a pool with no worker: a call on it never runs.

Signatures:
```froglet
module std.parallel
export record Pool
export fun pool(size: Int): Pool
export fun shutdown(pool: Pool)
```

Output:
```text
[3, 1, 0]
```

Not: `on: parallel.pool(0)` — prints nothing at all instead of `[3, 1, 0]`: the run ends with the work still waiting.

Keywords: pool, thread pool, dedicated pool, Executors.newFixedThreadPool, ThreadPoolExecutor, shutdown, on:, std.parallel
