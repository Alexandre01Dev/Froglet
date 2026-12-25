# Futures that stop

An async function can be stopped while it waits: its own cleanup runs, and the work behind it ends with it.

```bash
frog run Examples/Froglet/futures/main.flet
```

- `Future.withTimeout(future, limit)` gives the value if it comes in time, else the error `TimedOut`, and cancels the work.
- `future.cancel()` makes the `await` the function is at fail with the error `Cancelled`. Its `defer`, `finally`, `using`
  and `catch` run as for any other error.

`expected.txt` is what it prints. The rules are in FROGLET_SPEC.md §10.1 and §10.3; `Future.all` and `Future.any` are in
[workers](../workers/README.md).
