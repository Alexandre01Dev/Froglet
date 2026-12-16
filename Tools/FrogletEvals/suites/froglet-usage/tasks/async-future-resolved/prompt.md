# Return a Future without an async function

A plain function declared to return `Future<T>` hands back `Future.resolved(value)` for an answer it already has, or the Future of an async call; `Future.failed(Error(...))` is a Future that fails. Callers await either the same way.

Output:
```text
<h1>home</h1> <h1>about</h1>
NoPage
```

Not: `if (cache[name] != null) { return Future.resolved(cache[name]) }` — the run fails with `FLET2032: A Future failed and nothing awaited it: FLET2502: Map does not contain key 'about'.`.

Keywords: Future.resolved, Future.failed, Promise.resolve, Promise.reject, completedFuture, Task.FromResult, cache
