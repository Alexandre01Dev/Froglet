# Cancel a pending sleep so it never completes

`sleep(d)` returns a Future you can keep; `timer.cancel()` stops it (it never completes and no longer holds the run) and returns true, or false when it was already done. Only `sleep` timers can be cancelled today.

Output:
```text
cancelled true, again false, log []
```

Not: `the same without timer.cancel()` — prints `cancelled false, again false, log [reminder]` instead of `cancelled true, again false, log []`.

Keywords: cancel, clearTimeout, Future.cancel, cancel timer, Job.cancel, CancellationToken, sleep, timer
