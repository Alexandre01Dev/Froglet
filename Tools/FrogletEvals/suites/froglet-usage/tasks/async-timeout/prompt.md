# Give up on a slow async call after a timeout

Race the call against a timer that completes with a fallback value: `Future.any` takes the first value to arrive, and ignores a Future that fails while another may still succeed, so a timer that throws never wins. The slow call is not stopped: it runs to its end, unobserved.

Output:
```text
timed out
waited less than 150ms: true
```

Not: `Future.any([slowLookup(), failAfter(50ms)]) with a timer that throws` — prints `found` instead of `timed out`.

Keywords: timeout, Promise.race, asyncio.wait_for, withTimeout, Task.WhenAny, deadline, Future.any, race
