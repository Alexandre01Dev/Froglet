# canon.concurrent

What programs keep writing on top of `async`/`await`, `Future`, `sleep` and std.sync, with failures as
`ConcurrentError` values (`TimedOut`, `Failed`, `Empty`) instead of thrown errors.

```froglet run tiers=vm,il
import canon.concurrent.{all, first, retry, Winner, ConcurrentError, describeError};

async fun after(wait: Duration, value: String): String {
    await sleep(wait);
    return value;
}

async fun attempt(n: Int): Result<String, String> {
    return if (n >= 3) Ok("caught a fly on try ${n}") else Err("missed on try ${n}");
}

async fun pond(): Int {
    // Every value, in the order of the futures; the first failure otherwise.
    print(await all([after(30ms, "frog"), after(5ms, "toad"), after(15ms, "newt")]));
    // The first to finish, and where it was in the list.
    match (await first([after(300ms, "slow"), after(5ms, "quick")])) {
        Ok(winner) => print(winner.index, winner.value),
        Err(error) => print(describeError(error))
    }
    // Up to five tries, 2 ms apart, then 4 ms, 8 ms
    print(await retry(5, 2ms, fun(n: Int): Future<Result<String, String>> { return attempt(n); }));
    return 0;
}

pond().then(fun(done: Result<Int, Error>) {
    match (done) {
        Ok(_) => {},
        Err(error) => print(error.message)
    }
});
```

```output
Ok([frog, toad, newt])
1 quick
Ok(caught a fly on try 3)
```

- `all` (the values in order, or the first failure), `settleAll` (every outcome), `settled` (one outcome),
  `first` (the first to complete and its position), `withTimeout`, `mapLimited` (a Semaphore keeps at most n
  running), `retry` (a doubling delay between tries).
- `first` and `withTimeout` leave losing work running. Use `settleAll` to wait for every result.
- This example runs on the VM and typed IL. The C tier refuses async code.
  Threads (`Worker.spawn`, `WorkerChannel`) also run on the VM only. A generic parallel map takes its function as a
  `worker fun` parameter (spec §10.6); std.parallel is one (`parallel.map`, `range`, `sum`, `all`, spec §10.6.1).
