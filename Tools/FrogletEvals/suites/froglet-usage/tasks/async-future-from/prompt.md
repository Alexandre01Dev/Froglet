# Wrap a callback API in a Future

`Future.from(fun(complete) { ... })` makes a pending Future and hands you its completer: call `complete(Ok(value))` or `complete(Err(error))` exactly once, now or later. Completing it twice is the run-time error FLET2031.

Output:
```text
40 -10
```

Not: `complete(Ok(result)) and then complete(Ok(0))` — the run fails with `FLET2032: A Future failed and nothing awaited it: FLET2031: This Future is already complete; its completer can complete it only once.`.

Keywords: Future.from, new Promise, promisify, CompletableFuture, TaskCompletionSource, suspendCoroutine, callback to future
