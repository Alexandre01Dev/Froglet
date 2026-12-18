# Start an async task in the background and carry on

`task().detach()` starts an async function without waiting for it: the code after it runs at once, and the task's code after its first `await` runs later. A detached task that fails still fails the run.

Output:
```text
[saving, button released]
[saving, button released, saved]
```

Not: `await saveInBackground(log)` — prints `[saving]` instead of `[saving, button released]`.

Keywords: detach, fire and forget, background task, launch, asyncio.create_task, Task.Run, unawaited, spawn
