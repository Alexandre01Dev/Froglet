# Run several async calls at once and wait for all of them

`await Future.all([a(), b(), c()])` starts nothing itself: the calls already started, and it waits for all of them and gives their values in the order of the list. Awaiting each call in turn waits for one before starting the next.

Output:
```text
[3, 6, 4]
together: true
```

Not: `[await fetchPrice(...), await fetchPrice(...), await fetchPrice(...)]` — prints `together: false` instead of `together: true`.

Keywords: Future.all, Promise.all, asyncio.gather, Task.WhenAll, awaitAll, concurrently, parallel requests, join
