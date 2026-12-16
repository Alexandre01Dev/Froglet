# React to a Future's result with then

`future.then(callback)` calls the callback with a `Result`, `Ok(value)` or `Err(error)`, after the current code has run; match it to get the value.

Output:
```text
asked for 21
got 42
```

Not: `double(n).then(fun(value) { print("got", value) })` — prints `got Ok(42)` instead of `got 42`.

Keywords: then, callback, Result, Ok, Err, Promise.then, CompletableFuture.thenAccept, continuation, Future
