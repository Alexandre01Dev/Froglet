# Cancel a parallel call with a token

`parallel.cancelToken()` makes a token; a call given `cancel: token` stops between two elements once `parallel.cancel(token)` is called and fails with the error `Cancelled`. `parallel.isCancelled(token)` tells whether it was.

Signatures:
```froglet
module std.parallel
export record CancelToken
export fun cancelToken(): CancelToken
export fun cancel(token: CancelToken)
export fun isCancelled(token: CancelToken): Bool
```

Output:
```text
done [2, 4, 6]
Cancelled, cancelled: true
```

Not: `the same without try/catch` — the run fails with `FLET2032: A Future failed and nothing awaited it: Cancelled: parallel.map was cancelled.`.

Keywords: cancel, CancelToken, cancellation token, CancellationToken, AbortController, Cancelled, stop, std.parallel
