# Wait for a while inside an async function

`await sleep(250ms)` suspends the function for that long on the host clock; `now()` reads the clock as a Duration, so `now() - started` is the time spent. Durations are written with a unit: `250ms`, `2s`.

Output:
```text
waited at least 60ms: true
```

Not: `sleep(60ms) without await` — prints `waited at least 60ms: false` instead of `waited at least 60ms: true`.

Keywords: sleep, delay, wait, setTimeout, asyncio.sleep, Thread.sleep, Task.Delay, now, Duration, timer
