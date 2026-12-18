# Handle the error of a task you do not await

A Future that fails while nothing observes it fails the run with FLET2032, even after `.detach()`. Observe it with `then` and look at the `Err`.

Output:
```text
dropped: no network for level-start
```

Not: `sendAnalytics(action).detach()` — the run fails with `FLET2032: A Future failed and nothing awaited it: Offline: no network for level-start`.

Keywords: unhandled rejection, FLET2032, detach, then, Err, fire and forget, error handling, Future
