# Run a function on another thread and wait for its result

`Worker.spawn(entry, arguments...)` runs a module-level function on a new thread with its own heap; `await worker.join()` gives what it returned, or throws the error it failed with, same code and message. Start every worker before awaiting the first.

Signatures:
```froglet
// built in, described with std.workers
Worker.spawn(entry, arguments..., affinity: Affinity.Any): Worker<R>
worker.join(): Future<R>
```

Output:
```text
1000 and 7
failed: Negative (no root of -4)
```

Not: `the joins without try/catch` — the run fails with `FLET2032: A Future failed and nothing awaited it: Negative: no root of -4`.

Keywords: Worker, spawn, join, thread, Thread.start, std::thread, multiprocessing, error in thread, std.workers
